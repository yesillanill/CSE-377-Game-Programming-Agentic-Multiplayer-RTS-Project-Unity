using System;
using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Buildings;
using RTS.Core;
using RTS.Farming;
using RTS.Localization;
using RTS.Resources;
using TMPro;
using UnityEngine;

namespace RTS.Units
{
    /// <summary>
    /// İşçi (Worker) biriminin kaynak toplama döngüsünü (Gather -> TownCenter Deposit -> Loop),
    /// kaynağa yaklaştığında otomatik toplama davranışını ve bina inşa etme (Build) görevlerini yürüten sınıf (FAZ 3 & FAZ 4).
    /// Toplanan kaynak işçinin üzerinde taşınır ve Town Center'a bırakıldığında oyuncunun ekonomisine eklenir.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    [RequireComponent(typeof(UnitMovement))]
    public class WorkerGatherer : MonoBehaviourPun
    {
        private enum GatherStage
        {
            None,
            MovingToNode,
            HarvestingAtNode,
            MovingToDropOff,
            MovingToBuildSite,
            ConstructingBuilding,
            MovingToFire,
            ExtinguishingFire,
            MovingToFarm,
            WorkingFarm,
            MovingToMine,
            WorkingMine,
            MovingToMaintenance,
            DoingMaintenance
        }

        private Unit unit;
        private UnitMovement movement;

        private GatherStage stage = GatherStage.None;
        private ResourceNode targetNode;
        private ResourceType activeResourceType = ResourceType.Wood;
        /// <summary>Şu an toplanan (aktif) kaynak türünden taşınan miktar.</summary>
        private int carriedAmount = 0;
        /// <summary>
        /// İşçi farklı türde bir kaynağa geçtiğinde önceki türden taşıdığı (henüz bırakılmamış) yük burada tutulur;
        /// Town Center'a varıldığında tüm türler birlikte bırakılır. Toplam taşıma kapasitesi tüm türler için ortaktır.
        /// İndeks: (int)ResourceType.
        /// </summary>
        private readonly int[] carriedOtherTypes = new int[3];
        private float gatherTimer = 0f;
        private float repathTimer = 0f;
        private float autoGatherCheckTimer = 0.2f;
        private bool hasReceivedMoveOrGatherCommand = false;
        private Vector2 lastNodePosition;

        private Building targetBuildingToConstruct;

        // Bakım (tamir / yıkım): işin durumu binada (Building.MaintenanceJob), işçi yalnızca gidip çalışır
        private Building targetMaintenanceBuilding;

        // Tarım: işçinin ekmek / biçmek için gittiği tarla
        private FarmPlot targetFarm;
        private float farmWorkTimer = 0f;
        private float idleTimeForAutoFarm = 0f;
        private bool returnToFarmingAfterDropOff = false;

        /// <summary>Boşta kalan işçinin kendiliğinden tarlaya gitmeden önce beklediği süre (oyuncunun komutlarıyla çakışmasın).</summary>
        private const float AutoFarmIdleDelay = 1.0f;

        // Maden: işçinin atandığı (ve içinde çalıştığı) maden
        private Mine targetMine;
        private bool isInsideMine;
        private Vector2Int insideMineBottomLeft;
        private Vector2Int insideMineFootprint;

        // Yangın söndürme: işçi o anki işini bırakır, yangın bitince bu işe geri döner
        private Building targetBurningBuilding;
        private ResourceNode resumeNodeAfterFire;
        private Building resumeConstructionAfterFire;
        private Mine resumeMineAfterFire;

        // Toplama "çalışma" animasyonu yalnızca görsel alt objeye uygulanır (collider / can barı / seçim halkası etkilenmez)
        private Transform pulseTarget;
        private Vector3 pulseBaseScale = Vector3.one;
        private bool pulseActive = false;

        public event Action<WorkerGatherer> OnGatherStateChanged;

        // Bir kaynağı aynı anda yalnızca bir işçi toplar (ResourceNode rezervasyonu + Master Client koruması).
        // Kaynak başkası tarafından toplanıyorsa işçi bu yarıçaptaki aynı türden boş kaynağa geçer; yoksa sırasını bekler.
        private const float AlternativeNodeRadius = 6.5f;
        private const float BusyNodeRecheckInterval = 0.5f;
        /// <summary>Master Client'ın cevaplamadığı (kaynak başka client'ın işçisince toplanıyor) ardışık toplama isteği sınırı.</summary>
        private const int MaxUnansweredHarvestRequests = 3;
        private float busyNodeRecheckTimer = 0f;
        private int unansweredHarvestRequests = 0;

        private const float HarvestContactDistance = 0.35f;
        private const float HarvestReachThreshold = 0.45f;
        private const float FinalApproachDistance = 1.55f;
        private const float DropOffExtraReach = 1.85f;

        /// <summary>İşçinin taşıdığı toplam kaynak miktarı (tüm türler).</summary>
        public int CarriedAmount => TotalCarried;
        public int MaxCapacity => MaxCarryCapacity;
        public ResourceType ActiveResourceType => activeResourceType;
        public bool IsActivelyGathering => stage == GatherStage.MovingToNode ||
                                           stage == GatherStage.HarvestingAtNode ||
                                           stage == GatherStage.MovingToDropOff;
        public bool IsFirefighting => stage == GatherStage.MovingToFire || stage == GatherStage.ExtinguishingFire;
        public bool IsFarming => stage == GatherStage.MovingToFarm || stage == GatherStage.WorkingFarm;

        /// <summary>HUD için tarla işinin kısa açıklaması (ör. "Planting wheat", "Harvesting wheat").</summary>
        public string FarmingStatusText
        {
            get
            {
                if (!IsFarming || targetFarm == null) return string.Empty;
                bool harvest = targetFarm.IsRipe;
                if (stage == GatherStage.MovingToFarm)
                    return harvest ? "Going to harvest wheat" : "Going to plant wheat";
                return harvest ? "Harvesting wheat" : "Planting wheat";
            }
        }

        /// <summary>İşçi şu anda verilen tarla için mi çalışıyor? (FarmPlot rezervasyon geçerliliği için.)</summary>
        public bool IsTargetingFarm(FarmPlot plot)
        {
            return plot != null && targetFarm == plot && IsFarming && unit != null && unit.IsAlive;
        }

        /// <summary>İşçi şu anda verilen kaynak düğümüne gidiyor / onu topluyor mu? (ResourceNode rezervasyon geçerliliği için.)</summary>
        public bool IsTargetingNode(ResourceNode node)
        {
            return node != null && targetNode == node && unit != null && unit.IsAlive &&
                   (stage == GatherStage.MovingToNode || stage == GatherStage.HarvestingAtNode);
        }

        /// <summary>İşçi bir madene atanmış mı (yolda veya girişte çalışıyor)?</summary>
        public bool IsMining => stage == GatherStage.MovingToMine || stage == GatherStage.WorkingMine;

        /// <summary>
        /// İşçinin aktif bir işi var mı (toplama, bırakma, inşa, yangın söndürme, tarla veya maden)?
        /// Sağlık merkezine kendiliğinden gitme kararı (UnitHealSeeker) yalnızca işi olmayan işçiler için verilir.
        /// </summary>
        public bool HasActiveJob => stage != GatherStage.None;

        /// <summary>İşçi maden girişine ulaşmış ve çalışıyor mu?</summary>
        public bool IsWorkingInMine => stage == GatherStage.WorkingMine;

        /// <summary>İşçinin atandığı maden (yoksa null).</summary>
        public Mine AssignedMine => IsMining ? targetMine : null;

        /// <summary>İşçi şu anda verilen maden için mi çalışıyor? (Mine atama geçerliliği için.)</summary>
        public bool IsTargetingMine(Mine mine)
        {
            return mine != null && targetMine == mine && IsMining && unit != null && unit.IsAlive;
        }

        /// <summary>HUD için maden işinin kısa açıklaması.</summary>
        public string MiningStatusText
        {
            get
            {
                if (!IsMining || targetMine == null) return string.Empty;
                string mineName = MineRules.DisplayName;
                return stage == GatherStage.MovingToMine ? $"Going to the {mineName}" : $"Mining gold at the {mineName}";
            }
        }
        public bool IsExtinguishing => stage == GatherStage.ExtinguishingFire;

        /// <summary>İşçi şantiyenin dibinde inşaat yapıyor mu? (Yolda değil.)</summary>
        public bool IsConstructing => stage == GatherStage.ConstructingBuilding && targetBuildingToConstruct != null;

        /// <summary>İnşa etmeye gittiği / inşa ettiği bina (yoksa null).</summary>
        public Building ConstructionTarget =>
            stage == GatherStage.MovingToBuildSite || stage == GatherStage.ConstructingBuilding ? targetBuildingToConstruct : null;

        /// <summary>Yangın söndüren işçinin yangın bitince döneceği şantiye (yangınla uğraşmıyorsa null).</summary>
        public Building ResumeConstructionAfterFire => IsFirefighting ? resumeConstructionAfterFire : null;

        /// <summary>
        /// Yarım kalan inşaata kendiliğinden gönderilebilecek BOŞTAKİ işçi mi? (Hiç işi yok, yürümüyor, yangın söndürmüyor,
        /// binanın içinde değil, iyileşmeye gitmiyor / gitmesi gerekmiyor.)
        /// </summary>
        public bool IsIdleForAutoConstruction =>
            unit != null && unit.IsAlive && unit.HasAuthority && unit.State == UnitState.Idle && stage == GatherStage.None &&
            movement != null && !movement.IsMoving && !unit.IsHiddenInBuilding && !UnitHealSeeker.WantsToHeal(unit);

        /// <summary>
        /// Yarım kalan inşaat: şantiyeye gidecek / onu inşa eden hiçbir işçi yoksa (inşaatçı öldü, oyuncu işçiyi başka işe
        /// verdi...) takımın binaya EN YAKIN boştaki TEK işçisi gönderilir. Yanan şantiye, yangın bitince oraya dönecek
        /// işçisi olan şantiye ve (duvarlarda) yakında duvar ören işçi varken bir segment atlanır (o işçi zincirle gelir).
        /// Gönderildiyse true. Binayı simüle eden client'ta Building tarafından çağrılır.
        /// </summary>
        /// <summary>Şantiyeye giden / onu inşa eden ya da yangın bitince ona dönecek bir işçi var mı?</summary>
        public static bool HasBuilderOrWillReturn(Building site)
        {
            if (site == null) return false;
            IReadOnlyList<Unit> own = Unit.GetUnitsByOwner(site.OwnerId);
            for (int i = 0; i < own.Count; i++)
            {
                Unit u = own[i];
                if (u == null || !u.IsAlive) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null && (wg.ConstructionTarget == site || wg.ResumeConstructionAfterFire == site)) return true;
            }
            return false;
        }

        public static bool TryResumeAbandonedConstruction(Building site)
        {
            if (site == null || !site.IsAlive || site.IsConstructed || site.IsOnFire || !site.HasAuthority) return false;

            bool isWall = site.Data != null && site.Data.buildingType == BuildingType.Wall;
            Vector2 sitePos = site.transform.position;
            WorkerGatherer best = null;
            float bestSq = float.MaxValue;
            IReadOnlyList<Unit> own = Unit.GetUnitsByOwner(site.OwnerId);
            for (int i = 0; i < own.Count; i++)
            {
                Unit u = own[i];
                if (u == null || !u.IsAlive) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg == null) continue;

                Building target = wg.ConstructionTarget;
                if (target == site || wg.ResumeConstructionAfterFire == site) return false; // şantiyenin işçisi var
                if (isWall && target != null && target.Data != null && target.Data.buildingType == BuildingType.Wall &&
                    ((Vector2)target.transform.position - sitePos).sqrMagnitude <= WallChainRadius * WallChainRadius)
                    return false; // yakındaki duvarı ören işçi bitirince bu segmente geçer

                if (!wg.IsIdleForAutoConstruction) continue;
                float sq = ((Vector2)u.transform.position - sitePos).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = wg;
                }
            }

            if (best == null) return false;
            best.StartBuilding(site);
            return best.ConstructionTarget == site;
        }

        /// <summary>Söndürmeye gittiği / söndürdüğü bina (yangınla uğraşmıyorsa null).</summary>
        public Building FirefightingTarget => IsFirefighting ? targetBurningBuilding : null;

        /// <summary>Birim yangın söndürmekle meşgul bir işçi mi? (Bu sırada oyuncu komutu alamaz.)</summary>
        public static bool IsUnitFirefighting(Unit u)
        {
            if (u == null) return false;
            WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
            return wg != null && wg.IsFirefighting;
        }

        private int MaxCarryCapacity => 30;

        /// <summary>Aktif tür dışındaki türlerden taşınan toplam miktar.</summary>
        private int CarriedOtherTotal
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < carriedOtherTypes.Length; i++) sum += carriedOtherTypes[i];
                return sum;
            }
        }

        /// <summary>Taşınan toplam miktar (aktif tür + diğer türler).</summary>
        private int TotalCarried => carriedAmount + CarriedOtherTotal;

        /// <summary>Verilen türden taşınan miktar (HUD / testler için).</summary>
        public int GetCarriedAmount(ResourceType type)
        {
            return type == activeResourceType ? carriedAmount : carriedOtherTypes[(int)type];
        }

        /// <summary>
        /// Aktif kaynak türünü değiştirir. Önceki türden taşınan yük kaybolmaz: Town Center'a bırakılana kadar saklanır.
        /// Yeni türden daha önce saklanmış yük varsa aktif yüke geri alınır.
        /// </summary>
        private void SwitchCarriedType(ResourceType newType)
        {
            if (activeResourceType == newType) return;

            if (carriedAmount > 0)
            {
                carriedOtherTypes[(int)activeResourceType] += carriedAmount;
            }

            carriedAmount = carriedOtherTypes[(int)newType];
            carriedOtherTypes[(int)newType] = 0;
            activeResourceType = newType;
        }

        private int HarvestPerTick => ResourceNode.AmountPerGather;

        private float HarvestInterval => unit != null && unit.Data != null && unit.Data.gatherTickInterval > 0.05f
            ? unit.Data.gatherTickInterval
            : 0.8f;

        private void Awake()
        {
            unit = GetComponent<Unit>();
            movement = GetComponent<UnitMovement>();
        }

        private void Update()
        {
            if (unit == null || !unit.IsAlive || !unit.HasAuthority)
                return;

            // Yangın söndüren işçi yangın bitene kadar başka işe geçemez: durum dışarıdan değiştirildiyse geri al
            if (IsFirefighting && unit.State != UnitState.Building)
            {
                unit.SetState(UnitState.Building);
            }

            // Eğer birim dışarıdan başka bir duruma (Moving/Idle/Attacking) geçirildiyse aktif toplama/inşayı iptal et
            if (stage != GatherStage.None &&
                unit.State != UnitState.Gathering &&
                unit.State != UnitState.Building)
            {
                ResetVisualScale();
                stage = GatherStage.None;
                targetNode = null;
                targetBuildingToConstruct = null;
                ClearFarmTarget();
                ClearMineTarget();
                ClearFirefightingState();
                ClearMaintenanceTarget();
                OnGatherStateChanged?.Invoke(this);
            }

            if (stage == GatherStage.None)
            {
                ResetVisualScale();

                // Oyuncu işçiyi bir kaynağın yanına yürüttüğünde (veya işçi kaynağın dibinde Idle kaldığında)
                // otomatik olarak o kaynağı toplamaya başla; yakında kaynak yoksa boş tarlaya ekim / olgun buğday hasadı yap
                // Canı eşiğin altındaki boştaki işçi, kendisini kabul edecek bir sağlık merkezi varsa kendiliğinden yeni iş
                // almaz: aksi halde UnitHealSeeker'ın boşta bekleme süresi dolmadan yakındaki kaynağa geri dönüyor ve
                // "boştaki yaralı birim merkeze gider" kuralı hiç işlemiyordu. Merkez yoksa / doluysa çalışmaya devam eder.
                if (unit.State == UnitState.Idle && !movement.IsMoving && !UnitHealSeeker.WantsToHeal(unit))
                {
                    idleTimeForAutoFarm += Time.deltaTime;
                    autoGatherCheckTimer -= Time.deltaTime;
                    if (autoGatherCheckTimer <= 0f)
                    {
                        autoGatherCheckTimer = 0.2f;
                        TryAutoAcquireNearbyResource();

                        if (stage == GatherStage.None && idleTimeForAutoFarm >= AutoFarmIdleDelay)
                        {
                            TryAutoAcquireFarmJob(FarmManager.IdleAutoFarmRadius);
                        }
                    }
                }
                else
                {
                    idleTimeForAutoFarm = 0f;
                }
                return;
            }

            idleTimeForAutoFarm = 0f;

            if (stage != GatherStage.HarvestingAtNode && stage != GatherStage.ExtinguishingFire &&
                stage != GatherStage.WorkingFarm && stage != GatherStage.WorkingMine && stage != GatherStage.DoingMaintenance)
            {
                ResetVisualScale();
            }

            switch (stage)
            {
                case GatherStage.MovingToNode:
                    TickMovingToNode();
                    break;
                case GatherStage.HarvestingAtNode:
                    TickHarvestingAtNode();
                    break;
                case GatherStage.MovingToDropOff:
                    TickMovingToDropOff();
                    break;
                case GatherStage.MovingToBuildSite:
                    TickMovingToBuildSite();
                    break;
                case GatherStage.ConstructingBuilding:
                    TickConstructingBuilding();
                    break;
                case GatherStage.MovingToFire:
                    TickMovingToFire();
                    break;
                case GatherStage.ExtinguishingFire:
                    TickExtinguishingFire();
                    break;
                case GatherStage.MovingToFarm:
                    TickMovingToFarm();
                    break;
                case GatherStage.WorkingFarm:
                    TickWorkingFarm();
                    break;
                case GatherStage.MovingToMine:
                    TickMovingToMine();
                    break;
                case GatherStage.WorkingMine:
                    TickWorkingMine();
                    break;
                case GatherStage.MovingToMaintenance:
                    TickMovingToMaintenance();
                    break;
                case GatherStage.DoingMaintenance:
                    TickDoingMaintenance();
                    break;
            }
        }

        private void OnDisable()
        {
            ResetVisualScale();
            ClearFarmTarget();
            ClearMineTarget(exitBuilding: false);
            ClearMaintenanceTarget();
        }

        /// <summary>
        /// Oyuncu işçiye hareket komutu verdiğinde çağrılır; işçi hedefe vardığında yakınında kaynak varsa otomatik toplar.
        /// </summary>
        public void NotifyPlayerMoveCommand()
        {
            hasReceivedMoveOrGatherCommand = true;
            autoGatherCheckTimer = 0.1f;
        }

        private void TryAutoAcquireNearbyResource()
        {
            if (ResourceSpawner.Instance == null)
                return;

            // Oyuncu henüz hiçbir komut vermediyse yalnızca çok yakındaki (1.35 birim) kaynağa tutun,
            // oyuncu işçiyi hareket ettirdiyse 2.0 birim yarıçap içindeki en yakın görünür kaynağı otomatik hedefle ve dibine gir.
            float maxAutoRadius = hasReceivedMoveOrGatherCommand ? 2.0f : 1.35f;
            float bestDistSq = maxAutoRadius * maxAutoRadius;
            ResourceNode nearestNode = null;
            Vector2 myPos = transform.position;

            foreach (KeyValuePair<int, ResourceNode> kvp in ResourceSpawner.Instance.ActiveNodes)
            {
                ResourceNode node = kvp.Value;
                // Başka bir işçinin topladığı kaynağa kendiliğinden girilmez
                if (node == null || node.IsDepleted || node.IsReservedByOther(this) || !IsNodeExploredForOwner(node))
                    continue;

                float dSq = ((Vector2)node.transform.position - myPos).sqrMagnitude;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    nearestNode = node;
                }
            }

            if (nearestNode != null)
            {
                StartGathering(nearestNode);
            }
        }

        /// <summary>
        /// GameCommands.RequestGather veya otomatik yakın kaynak algılama tarafından çağrılır.
        /// İşçi kaynağın tam dibine (HarvestReachThreshold <= 0.45f) girene kadar yürür, sonra toplamaya başlar.
        /// </summary>
        public void StartGathering(ResourceNode node)
        {
            if (unit == null || !unit.HasAuthority || node == null || node.IsDepleted || IsFirefighting)
                return;

            hasReceivedMoveOrGatherCommand = true;
            ClearFirefightingState();
            ClearFarmTarget();
            ClearMineTarget();
            ClearMaintenanceTarget();

            // Zaten aynı düğümü topluyorsak zamanlayıcıyı sıfırlama
            if (targetNode == node && (stage == GatherStage.HarvestingAtNode || stage == GatherStage.MovingToNode))
            {
                unit.SetState(UnitState.Gathering);
                if (stage == GatherStage.MovingToNode && !movement.IsMoving)
                {
                    float d = Vector2.Distance(transform.position, node.transform.position);
                    if (d <= HarvestReachThreshold)
                    {
                        stage = GatherStage.HarvestingAtNode;
                    }
                    else if (d > FinalApproachDistance)
                    {
                        MoveAdjacentToNode(node);
                    }
                }
                return;
            }

            // Kaynağı başka bir işçi topluyorsa (ör. birden fazla işçi aynı kaynağa gönderildi) yakındaki aynı türden
            // boş kaynağa geç; boş kaynak yoksa bu kaynağa gidip sırasını bekler (TickHarvestingAtNode).
            if (node.IsReservedByOther(this))
            {
                ResourceNode freeNode = FindFreeNodeNear(node.ResourceType, node.transform.position, AlternativeNodeRadius, node);
                if (freeNode != null)
                {
                    node = freeNode;
                }
            }

            // Farklı türde kaynak toplanmaya başlanırsa önceki türden taşınan yük kaybolmaz; Town Center'da birlikte bırakılır
            SwitchCarriedType(node.ResourceType);

            targetBuildingToConstruct = null;
            targetNode = node;
            node.TryReserve(this);
            unansweredHarvestRequests = 0;
            busyNodeRecheckTimer = BusyNodeRecheckInterval;
            lastNodePosition = node.transform.position;
            unit.SetState(UnitState.Gathering);

            // Taşıma kapasitesi doluysa önce Town Center'a bırak
            if (TotalCarried >= MaxCarryCapacity && SendToNearestTownCenter())
            {
                OnGatherStateChanged?.Invoke(this);
                return;
            }

            float dist = Vector2.Distance(transform.position, node.transform.position);
            if (dist <= HarvestReachThreshold)
            {
                movement.StopMoving(setIdleState: false);
                gatherTimer = 0.25f;
                stage = GatherStage.HarvestingAtNode;
            }
            else
            {
                if (dist > FinalApproachDistance)
                {
                    MoveAdjacentToNode(node);
                }
                else
                {
                    movement.StopMoving(setIdleState: false);
                }
                stage = GatherStage.MovingToNode;
            }

            OnGatherStateChanged?.Invoke(this);
        }

        /// <summary>
        /// GameCommands.RequestBuild tarafından çağrılır.
        /// </summary>
        public void StartBuilding(Building building)
        {
            if (unit == null || !unit.HasAuthority || building == null || !building.IsAlive || building.IsConstructed || IsFirefighting)
                return;

            hasReceivedMoveOrGatherCommand = true;
            ResetVisualScale();
            ClearFirefightingState();
            ClearFarmTarget();
            ClearMineTarget();
            ClearMaintenanceTarget();
            targetNode = null;
            targetBuildingToConstruct = building;

            repathTimer = 0.45f;
            movement.MoveToBuildingSide(building.BottomLeftCell, building.Footprint);
            stage = GatherStage.MovingToBuildSite;
            unit.SetState(UnitState.Building);
        }

        public void CancelJobs()
        {
            // Yangın söndürme oyuncu / otomatik saldırı tarafından iptal edilemez; yangın bitince kendiliğinden biter
            if (IsFirefighting) return;

            ResetVisualScale();
            stage = GatherStage.None;
            targetNode = null;
            targetBuildingToConstruct = null;
            ClearFarmTarget();
            ClearMineTarget();
            ClearFirefightingState();
            ClearMaintenanceTarget();
            idleTimeForAutoFarm = 0f;
            OnGatherStateChanged?.Invoke(this);
        }

        // =====================================================================
        // Bakım (tamir / yıkım): tek işçi binanın yanına gider ve iş süresi boyunca çalışır
        // =====================================================================

        /// <summary>İşçi bir binayı tamir etmeye / yıkmaya gidiyor ya da çalışıyor mu?</summary>
        public bool IsDoingMaintenance => (stage == GatherStage.MovingToMaintenance || stage == GatherStage.DoingMaintenance) &&
                                          targetMaintenanceBuilding != null;

        /// <summary>İşçi binanın yanında tamir / yıkım işini yapıyor mu? (false: yolda.)</summary>
        public bool IsWorkingOnMaintenance => stage == GatherStage.DoingMaintenance && targetMaintenanceBuilding != null;

        /// <summary>Tamir / yıkım yapılan bina (yoksa null).</summary>
        public Building MaintenanceBuilding => IsDoingMaintenance ? targetMaintenanceBuilding : null;

        /// <summary>İşçi verilen binanın bakım işinde mi? (Building'in iş geçerliliği kontrolü için.)</summary>
        public bool IsTargetingMaintenance(Building building)
        {
            return building != null && targetMaintenanceBuilding == building && IsDoingMaintenance && unit != null && unit.IsAlive;
        }

        /// <summary>Birim bakım işi yapan bir işçi mi?</summary>
        public static bool IsUnitDoingMaintenance(Unit u)
        {
            if (u == null) return false;
            WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
            return wg != null && wg.IsDoingMaintenance;
        }

        /// <summary>HUD için bakım işinin kısa açıklaması (İngilizce anahtar; Loc.T ile çevrilir).</summary>
        public string MaintenanceStatusKey
        {
            get
            {
                Building b = MaintenanceBuilding;
                if (b == null) return string.Empty;
                bool repair = b.MaintenanceJob == BuildingMaintenanceJob.Repair;
                if (stage == GatherStage.MovingToMaintenance)
                    return repair ? "Going to repair {0}" : "Going to demolish {0}";
                return repair ? "Repairing {0}" : "Demolishing {0}";
            }
        }

        /// <summary>
        /// İşçiyi binanın tamir / yıkım işine gönderir (GameCommands.RequestRepair / RequestDemolish; doğrulama ve ödeme
        /// orada yapılır). İşçi önceki işini bırakır. Bina işi kabul etmezse false döner (çağıran ücreti iade eder).
        /// </summary>
        public bool StartMaintenance(Building building, BuildingMaintenanceJob job, ResourceCost paidRepairCost)
        {
            if (unit == null || !unit.HasAuthority || !unit.IsAlive || building == null || !building.IsAlive || IsFirefighting)
                return false;
            if (building.OwnerId != unit.OwnerId || job == BuildingMaintenanceJob.None)
                return false;

            hasReceivedMoveOrGatherCommand = true;
            ResetVisualScale();
            ClearFirefightingState();
            ClearFarmTarget();
            ClearMineTarget();
            ClearMaintenanceTarget();
            targetNode = null;
            targetBuildingToConstruct = null;

            if (!building.BeginMaintenance(job, this, paidRepairCost))
            {
                stage = GatherStage.None;
                unit.SetState(UnitState.Idle);
                OnGatherStateChanged?.Invoke(this);
                return false;
            }

            targetMaintenanceBuilding = building;
            repathTimer = 0.45f;
            movement.MoveToBuildingSide(building.BottomLeftCell, building.Footprint);
            stage = GatherStage.MovingToMaintenance;
            unit.SetState(UnitState.Building);
            OnGatherStateChanged?.Invoke(this);
            return true;
        }

        /// <summary>Bakım işini bırakır; bina işi iptal eder (tamirde yapılmamış kısmın ücreti iade edilir).</summary>
        private void ClearMaintenanceTarget()
        {
            if (targetMaintenanceBuilding == null) return;
            Building b = targetMaintenanceBuilding;
            targetMaintenanceBuilding = null;
            if (b != null) b.CancelMaintenance(this);
        }

        /// <summary>Bina bakım işini bitirdi / iptal etti / yıkıldı: işçi boşta kalır (Building çağırır).</summary>
        public void NotifyMaintenanceEnded(Building building)
        {
            if (building == null || targetMaintenanceBuilding != building) return;
            targetMaintenanceBuilding = null;
            if (stage == GatherStage.MovingToMaintenance || stage == GatherStage.DoingMaintenance)
            {
                ResetVisualScale();
                stage = GatherStage.None;
                if (movement != null) movement.StopMoving(setIdleState: false);
                if (unit != null && unit.IsAlive) unit.SetState(UnitState.Idle);
                idleTimeForAutoFarm = 0f;
                OnGatherStateChanged?.Invoke(this);
            }
        }

        private bool IsMaintenanceTargetValid()
        {
            Building b = targetMaintenanceBuilding;
            return b != null && b.IsAlive && b.HasMaintenanceJob && b.MaintenanceWorker == this;
        }

        private void AbandonMaintenance()
        {
            ResetVisualScale();
            ClearMaintenanceTarget();
            stage = GatherStage.None;
            unit.SetState(UnitState.Idle);
            OnGatherStateChanged?.Invoke(this);
        }

        private void TickMovingToMaintenance()
        {
            if (!IsMaintenanceTargetValid())
            {
                AbandonMaintenance();
                return;
            }

            Building b = targetMaintenanceBuilding;

            // Tamir / yıkım yalnızca binanın dibinden (bitişik hücreden) yapılır
            if (HasReachedBuildingSide(b))
            {
                stage = GatherStage.DoingMaintenance;
                b.NotifyMaintenanceWorkerArrived(this);
                OnGatherStateChanged?.Invoke(this);
            }
        }

        private void TickDoingMaintenance()
        {
            if (!IsMaintenanceTargetValid())
            {
                AbandonMaintenance();
                return;
            }

            Building b = targetMaintenanceBuilding;
            Vector2 toBuilding = (Vector2)b.transform.position - (Vector2)transform.position;
            if (movement != null && toBuilding.sqrMagnitude > 0.0025f)
            {
                movement.FaceTowards(toBuilding);
            }

            ApplyWorkPulse();

            // İş bitince bina NotifyMaintenanceEnded ile işçiyi boşa çıkarır (yıkımda bina kaldırılır)
            if (b.AddMaintenanceWork(this, Time.deltaTime) && targetMaintenanceBuilding != null)
            {
                NotifyMaintenanceEnded(targetMaintenanceBuilding);
            }
        }

        // =====================================================================
        // Maden (Mine): işçi madenin girişinde çalışır, çalıştığı sürece maden altın üretir
        // =====================================================================

        /// <summary>
        /// İşçiyi verilen madene atar ve girişine yürütür (GameCommands.RequestMineWork / RequestAssignWorkerToMine).
        /// Madende başka işçi varsa veya maden henüz kurulmadıysa false döner.
        /// </summary>
        public bool StartMineWork(Mine mine)
        {
            if (unit == null || !unit.HasAuthority || !unit.IsAlive || mine == null || IsFirefighting)
                return false;
            if (mine.OwnerId != unit.OwnerId || !mine.CanAcceptWorker(this))
                return false;

            // Zaten bu madende çalışıyorsa bir şey yapma
            if (IsTargetingMine(mine))
                return true;

            hasReceivedMoveOrGatherCommand = true;
            ResetVisualScale();
            ClearFirefightingState();
            ClearFarmTarget();
            ClearMineTarget();
            ClearMaintenanceTarget();
            targetNode = null;
            targetBuildingToConstruct = null;

            if (!mine.TryReserve(this))
                return false;

            targetMine = mine;
            repathTimer = 0.45f;
            MoveToMineEntrance(mine);
            stage = GatherStage.MovingToMine;
            unit.SetState(UnitState.Gathering);
            OnGatherStateChanged?.Invoke(this);
            return true;
        }

        /// <summary>İşçiyi madenden çıkarır (madenin "Remove Worker" butonu): işçi girişin önünde boşta kalır.</summary>
        public void StopMineWork()
        {
            if (!IsMining && targetMine == null) return;

            ResetVisualScale();
            ClearMineTarget();
            stage = GatherStage.None;
            if (movement != null) movement.StopMoving(setIdleState: false);
            if (unit != null) unit.SetState(UnitState.Idle);
            idleTimeForAutoFarm = 0f;
            OnGatherStateChanged?.Invoke(this);
        }

        /// <summary>Maden yıkıldığında Mine tarafından çağrılır.</summary>
        public void NotifyMineLost(Mine mine)
        {
            if (mine == null) return;
            if (resumeMineAfterFire == mine) resumeMineAfterFire = null;
            if (targetMine != mine) return;

            targetMine = null;
            ExitMine(); // Maden yıkıldı: içerideki işçi girişin önüne çıkar
            if (IsMining)
            {
                ResetVisualScale();
                stage = GatherStage.None;
                if (unit != null && unit.IsAlive) unit.SetState(UnitState.Idle);
                OnGatherStateChanged?.Invoke(this);
            }
        }

        /// <summary>
        /// Maden atamasını bırakır. exitBuilding = true iken işçi madenin içindeyse girişin önüne çıkar
        /// (birim yok edilirken false: ağ mesajı / taşıma yapılmaz).
        /// </summary>
        private void ClearMineTarget(bool exitBuilding = true)
        {
            if (exitBuilding) ExitMine();
            else isInsideMine = false;

            if (targetMine == null) return;
            Mine mine = targetMine;
            targetMine = null;
            mine.Release(this);
        }

        private bool IsMineTargetValid()
        {
            return targetMine != null && targetMine.IsOperational && targetMine.AssignedWorker == this;
        }

        /// <summary>İşçiyi madenin girişinin (alt kenarın ortası) önündeki hücreye, doluysa en yakın komşu hücreye yürütür.</summary>
        private void MoveToMineEntrance(Mine mine)
        {
            Building b = mine != null ? mine.Building : null;
            if (b == null || movement == null) return;

            Vector2Int bl = b.BottomLeftCell;
            Vector2Int fp = b.Footprint;
            Vector2Int entrance = new Vector2Int(bl.x + fp.x / 2, bl.y - 1);

            GridManager grid = GridManager.Instance;
            if (grid != null && grid.IsInBounds(entrance) && grid.IsWalkable(entrance))
            {
                movement.MoveToCell(entrance, changeUnitStateToMoving: false, reserveCell: true);
            }
            else
            {
                movement.MoveToFootprintNeighbor(bl, fp, changeUnitStateToMoving: false);
            }
        }

        /// <summary>Maden geçersizleşti (yıkıldı, işçi çıkarıldı): işçi boşta kalır, üzerinde yük varsa bırakmaya gider.</summary>
        private void AbandonMine()
        {
            ResetVisualScale();
            ClearMineTarget();
            stage = GatherStage.None;

            if (TotalCarried > 0 && SendToNearestTownCenter())
                return;

            unit.SetState(UnitState.Idle);
            OnGatherStateChanged?.Invoke(this);
        }

        private void TickMovingToMine()
        {
            if (!IsMineTargetValid())
            {
                AbandonMine();
                return;
            }

            Building b = targetMine.Building;

            // İşçi madenin footprint'i içindeyse önce dışarı çıksın
            if (b.ContainsCell(unit.GridCell))
            {
                if (!movement.IsMoving)
                {
                    movement.MoveToFootprintNeighbor(b.BottomLeftCell, b.Footprint, changeUnitStateToMoving: false);
                }
                return;
            }

            float reachDist = Mathf.Max(b.Footprint.x, b.Footprint.y) * 0.5f + 1.25f;
            float dist = Vector2.Distance(transform.position, b.transform.position);

            if (dist <= reachDist || HasArrivedAtAssignedCellNear(dist, reachDist))
            {
                movement.StopMoving(setIdleState: false);
                stage = GatherStage.WorkingMine;
                EnterMine(targetMine);
                targetMine.NotifyWorkerArrived(this);
                OnGatherStateChanged?.Invoke(this);
                return;
            }

            if (!movement.IsMoving)
            {
                repathTimer -= Time.deltaTime;
                if (repathTimer <= 0f)
                {
                    repathTimer = 0.45f;
                    MoveToMineEntrance(targetMine);
                }
            }
        }

        private void TickWorkingMine()
        {
            if (!IsMineTargetValid())
            {
                AbandonMine();
                return;
            }

            // İşçi madenin içinde (görünmez) çalışır; altın üretimini Mine bileşeni yapar.
            // Güvenlik: bir sebeple içeride değilse tekrar içeri gir.
            if (!isInsideMine)
            {
                EnterMine(targetMine);
            }
        }

        /// <summary>
        /// İşçi madenin girişine ulaştı: madenin içine girer (tüm client'larda gizlenir, seçilemez / hedeflenemez).
        /// Hücre rezervasyonu bırakılır, böylece giriş önü başka birimlere açık kalır.
        /// </summary>
        private void EnterMine(Mine mine)
        {
            Building b = mine != null ? mine.Building : null;
            if (b == null || unit == null || movement == null) return;

            ResetVisualScale();
            insideMineBottomLeft = b.BottomLeftCell;
            insideMineFootprint = b.Footprint;
            isInsideMine = true;

            movement.PlaceAt(b.transform.position);
            unit.SetHiddenInBuilding(true);
        }

        /// <summary>
        /// İşçi madenden çıkar: girişin önündeki (doluysa en yakın boş) hücrede tekrar görünür olur.
        /// Maden yıkılmış olsa bile kayıtlı footprint kullanılır.
        /// </summary>
        private void ExitMine()
        {
            if (!isInsideMine) return;
            isInsideMine = false;
            if (unit == null || movement == null) return;

            Vector2Int bl = insideMineBottomLeft;
            Vector2Int fp = insideMineFootprint;
            Vector2Int entrance = new Vector2Int(bl.x + fp.x / 2, bl.y - 1);

            GridManager grid = GridManager.Instance;
            Vector2Int exitCell = grid != null ? grid.GetNearestWalkableAroundFootprint(bl, fp, entrance) : entrance;
            Vector2 exitWorld = grid != null ? grid.CellToWorld(exitCell) : new Vector2(exitCell.x + 0.5f, exitCell.y + 0.5f);

            movement.PlaceAt(exitWorld);
            if (unit.IsAlive)
            {
                unit.SetHiddenInBuilding(false);
            }
        }

        // =====================================================================
        // Tarım (FarmManager): boş tarlaya buğday ekme ve olgun buğdayı biçme
        // =====================================================================

        /// <summary>
        /// Yakındaki kendi tarlalarından birinde yapılacak iş (önce hasat, besin yetiyorsa ekim) varsa işçiyi oraya gönderir.
        /// </summary>
        private bool TryAutoAcquireFarmJob(float radius)
        {
            if (FarmManager.Instance == null || unit == null) return false;

            FarmPlot plot = FarmManager.Instance.FindFarmJob(unit.OwnerId, transform.position, radius, this);
            if (plot == null) return false;

            StartFarmWork(plot);
            return IsFarming;
        }

        /// <summary>
        /// İşçiyi verilen tarlada ekim / hasat yapmaya gönderir (otomatik veya GameCommands.RequestFarmWork ile).
        /// </summary>
        public void StartFarmWork(FarmPlot plot)
        {
            if (unit == null || !unit.HasAuthority || !unit.IsAlive || plot == null || plot.OwnerId != unit.OwnerId || IsFirefighting)
                return;

            ResetVisualScale();
            ClearFirefightingState();
            ClearFarmTarget();
            ClearMineTarget();
            ClearMaintenanceTarget();
            targetNode = null;
            targetBuildingToConstruct = null;
            returnToFarmingAfterDropOff = false;

            targetFarm = plot;
            plot.Reserve(this);

            repathTimer = 0.45f;
            movement.MoveToCell(plot.Cell, changeUnitStateToMoving: false, reserveCell: true);
            stage = GatherStage.MovingToFarm;
            unit.SetState(UnitState.Gathering);
            OnGatherStateChanged?.Invoke(this);
        }

        private void ClearFarmTarget()
        {
            // Başka bir işe geçen (veya oyuncunun yönlendirdiği) işçi, bıraktığı hasattan sonra tarlaya dönmesin
            returnToFarmingAfterDropOff = false;

            if (targetFarm != null)
            {
                targetFarm.ReleaseReservation(this);
                targetFarm = null;
            }
        }

        /// <summary>Hedef tarla geçersizleşti / işi bitti: sıradaki tarla işine geç, yoksa boşta bekle.</summary>
        private void ContinueFarmingOrIdle()
        {
            ResetVisualScale();
            ClearFarmTarget();
            stage = GatherStage.None;

            if (TryAutoAcquireFarmJob(FarmManager.ContinueFarmRadius))
                return;

            if (TotalCarried > 0 && SendToNearestTownCenter())
                return;

            unit.SetState(UnitState.Idle);
            OnGatherStateChanged?.Invoke(this);
        }

        private bool IsFarmTargetValid()
        {
            return targetFarm != null && FarmManager.Instance != null &&
                   FarmManager.Instance.TryGetPlot(targetFarm.Cell, out FarmPlot current) && current == targetFarm;
        }

        private void TickMovingToFarm()
        {
            if (!IsFarmTargetValid() || !FarmManager.PlotNeedsWork(targetFarm))
            {
                ContinueFarmingOrIdle();
                return;
            }

            Vector2 plotPos = targetFarm.transform.position;
            float dist = Vector2.Distance(transform.position, plotPos);

            // Tarla hücresine (veya dolu ise hemen yanına) ulaşınca çalışmaya başla
            if (dist <= 0.6f || (!movement.IsMoving && dist <= 1.6f))
            {
                movement.StopMoving(setIdleState: false);
                farmWorkTimer = targetFarm.IsRipe ? FarmManager.HarvestWorkSeconds : FarmManager.PlantWorkSeconds;
                stage = GatherStage.WorkingFarm;
                OnGatherStateChanged?.Invoke(this);
                return;
            }

            if (!movement.IsMoving)
            {
                repathTimer -= Time.deltaTime;
                if (repathTimer <= 0f)
                {
                    repathTimer = 0.45f;
                    movement.MoveToCell(targetFarm.Cell, changeUnitStateToMoving: false, reserveCell: true);
                }
            }
        }

        private void TickWorkingFarm()
        {
            if (!IsFarmTargetValid() || !FarmManager.PlotNeedsWork(targetFarm))
            {
                ContinueFarmingOrIdle();
                return;
            }

            Vector2 toPlot = (Vector2)targetFarm.transform.position - (Vector2)transform.position;
            if (movement != null && toPlot.sqrMagnitude > 0.0025f)
            {
                movement.FaceTowards(toPlot);
            }

            ApplyWorkPulse();

            farmWorkTimer -= Time.deltaTime;
            if (farmWorkTimer > 0f) return;

            ResetVisualScale();
            FarmPlot plot = targetFarm;

            if (plot.IsRipe)
            {
                if (FarmManager.Instance.HarvestPlot(plot))
                {
                    // Buğday da özünde besindir: işçi taşır ve Town Center'a bırakınca ekonomiye eklenir
                    // (başka türden taşınan yük kaybolmaz, birlikte bırakılır)
                    SwitchCarriedType(ResourceType.Food);
                    carriedAmount += FarmManager.HarvestFoodYield;

                    ClearFarmTarget();
                    targetNode = null;
                    if (SendToNearestTownCenter())
                    {
                        returnToFarmingAfterDropOff = true;
                        return;
                    }
                }

                ContinueFarmingOrIdle();
                return;
            }

            if (plot.IsEmpty)
            {
                // Ekim 1x besin harcar; besin yetmiyorsa tarla boş kalır
                if (ResourceManager.Instance == null ||
                    ResourceManager.Instance.EconomyFor(unit.OwnerId, unit.IsMine).Spend(0, FarmManager.SeedFoodCost, 0))
                {
                    FarmManager.Instance.PlantPlot(plot);
                }
            }

            ContinueFarmingOrIdle();
        }

        // =====================================================================
        // Yangın söndürme (DisasterManager)
        // =====================================================================

        /// <summary>
        /// DisasterManager tarafından çağrılır: işçi o anki işini (toplama / inşa) bırakır, yanan binaya koşar
        /// ve yangın sönene kadar söndürür. Yangın bitince önceki işine geri döner.
        /// </summary>
        public void StartFirefighting(Building burningBuilding)
        {
            if (unit == null || !unit.HasAuthority || !unit.IsAlive || burningBuilding == null ||
                !burningBuilding.IsAlive || !burningBuilding.IsOnFire)
                return;

            if (IsFirefighting && targetBurningBuilding == burningBuilding)
                return;

            // Yangın bitince dönülecek işi hatırla (taşınan yük korunur)
            if (!IsFirefighting)
            {
                resumeNodeAfterFire = targetNode;
                resumeConstructionAfterFire = targetBuildingToConstruct;
                resumeMineAfterFire = IsMining ? targetMine : null;
            }

            ResetVisualScale();
            ClearFarmTarget();
            // Yangın sırasında maden boşalır (üretim durur); yangın bitince işçi madene geri döner
            ClearMineTarget();
            // Tamir / yıkım işi bırakılır (tamirde yapılmamış kısmın ücreti iade edilir)
            ClearMaintenanceTarget();
            targetNode = null;
            targetBuildingToConstruct = null;
            targetBurningBuilding = burningBuilding;

            repathTimer = 0.45f;
            movement.MoveToBuildingSide(burningBuilding.BottomLeftCell, burningBuilding.Footprint);
            stage = GatherStage.MovingToFire;
            unit.SetState(UnitState.Building);
            OnGatherStateChanged?.Invoke(this);
        }

        private void ClearFirefightingState()
        {
            targetBurningBuilding = null;
            resumeNodeAfterFire = null;
            resumeConstructionAfterFire = null;
            resumeMineAfterFire = null;
        }

        private void TickMovingToFire()
        {
            Building b = targetBurningBuilding;
            if (b == null || !b.IsAlive || !b.IsOnFire)
            {
                FinishFirefighting();
                return;
            }

            // Söndürme yalnızca yanan binanın dibinden (bitişik hücreden) yapılır
            if (HasReachedBuildingSide(b))
            {
                stage = GatherStage.ExtinguishingFire;
                OnGatherStateChanged?.Invoke(this);
            }
        }

        private void TickExtinguishingFire()
        {
            Building b = targetBurningBuilding;
            if (b == null || !b.IsAlive || !b.IsOnFire)
            {
                ResetVisualScale();
                FinishFirefighting();
                return;
            }

            Vector2 toBuilding = (Vector2)b.transform.position - (Vector2)transform.position;
            if (movement != null && toBuilding.sqrMagnitude > 0.0025f)
            {
                movement.FaceTowards(toBuilding);
            }

            ApplyWorkPulse();
            b.ReportExtinguishWork();
        }

        /// <summary>Yangın söndü (veya bina yıkıldı): işçi yangından önceki işine geri döner.</summary>
        private void FinishFirefighting()
        {
            // Takımın başka yanan binası varsa en yakınına geç; önceki iş (resume*) yangın tamamen bitince sürdürülür
            Building next = RTS.Disasters.DisasterManager.Instance != null
                ? RTS.Disasters.DisasterManager.Instance.FindNearestBurningBuilding(unit.OwnerId, transform.position, targetBurningBuilding)
                : null;
            if (next != null)
            {
                ResetVisualScale();
                targetBurningBuilding = next;
                repathTimer = 0.45f;
                movement.MoveToBuildingSide(next.BottomLeftCell, next.Footprint);
                stage = GatherStage.MovingToFire;
                unit.SetState(UnitState.Building);
                OnGatherStateChanged?.Invoke(this);
                return;
            }

            ResourceNode node = resumeNodeAfterFire;
            Building construction = resumeConstructionAfterFire;
            Mine mine = resumeMineAfterFire;
            ClearFirefightingState();
            stage = GatherStage.None;

            // Madene dönüş: maden hâlâ ayaktaysa ve bu arada başka işçi atanmadıysa
            if (mine != null && StartMineWork(mine))
            {
                return;
            }

            if (node != null && !node.IsDepleted)
            {
                StartGathering(node);
                return;
            }

            if (construction != null && construction.IsAlive && !construction.IsConstructed)
            {
                StartBuilding(construction);
                return;
            }

            if (TotalCarried > 0 && SendToNearestTownCenter())
            {
                return;
            }

            unit.SetState(UnitState.Idle);
            OnGatherStateChanged?.Invoke(this);
        }

        /// <summary>
        /// ResourceSpawner.RPC_SyncNodeAmount tarafından Master Client onayı geldiğinde çağrılır.
        /// Toplanan miktar işçinin taşıdığı yüke eklenir; kapasite dolduğunda işçi Town Center'a bırakma turuna gider.
        /// Kaynak, ekonomiye Town Center'a bırakıldığında eklenir (DepositCarriedResources).
        /// </summary>
        public void OnHarvestConfirmed(int harvestedAmount)
        {
            if (harvestedAmount <= 0) return;
            unansweredHarvestRequests = 0;

            int activeLimit = Mathf.Max(carriedAmount, MaxCarryCapacity - CarriedOtherTotal);
            carriedAmount = Mathf.Min(activeLimit, carriedAmount + harvestedAmount);
            OnGatherStateChanged?.Invoke(this);

            // Yangın söndürürken gecikmeli gelen toplama onayı işçiyi yangından koparmasın
            if (TotalCarried >= MaxCarryCapacity && !IsFirefighting)
            {
                ResetVisualScale();
                SendToNearestTownCenter();
            }
        }

        /// <summary>
        /// Taşınan kaynağı oyuncunun ekonomisine ekler (Town Center'a ulaşıldığında).
        /// </summary>
        private void DepositCarriedResources()
        {
            if (TotalCarried <= 0) return;

            // Aktif türün yükünü de diğer türlerle aynı listeye al ve hepsini birlikte bırak
            carriedOtherTypes[(int)activeResourceType] += carriedAmount;
            carriedAmount = 0;

            int popupIndex = 0;
            for (int i = 0; i < carriedOtherTypes.Length; i++)
            {
                int amount = carriedOtherTypes[i];
                if (amount <= 0) continue;
                carriedOtherTypes[i] = 0;

                ResourceType type = (ResourceType)i;
                if (ResourceManager.Instance != null)
                {
                    // Kaynak, işçinin takım ekonomisine yatar (VsAI botu kendi ekonomisini doldurur)
                    ResourceManager.Instance.EconomyFor(unit.OwnerId, unit.IsMine).Add(type, amount);
                }
                if (unit.IsMine)
                {
                    // İstatistik ve "+10" yazısı yalnızca yerel oyuncunun kendi toplaması için
                    RTS.Stats.PlayerStatsTracker.NotifyResourceGathered(type, amount);
                    SpawnFloatingGatherText(amount, type, popupIndex++);
                }
            }
            OnGatherStateChanged?.Invoke(this);
        }

        /// <summary>
        /// Kaynak düğümü işçinin takımı için keşfedilmiş mi? Yerel oyuncu: düğümün kendi sis durumu (eski davranış).
        /// VsAI botu: botun KENDİ sis ızgarası (insanın keşfettiği kaynaklar bota açılmaz).
        /// </summary>
        private bool IsNodeExploredForOwner(ResourceNode node)
        {
            if (node == null) return false;
            if (unit == null || unit.IsMine || RTS.Fog.VisibilityService.Instance == null) return node.IsRevealed;
            return RTS.Fog.VisibilityService.Instance.GetCellFogState(unit.OwnerId, node.GridCell) != FogState.Hidden;
        }

        private void TickMovingToNode()
        {
            if (targetNode == null || targetNode.IsDepleted)
            {
                HandleDepletedNode();
                return;
            }

            lastNodePosition = targetNode.transform.position;
            Vector2 nodePos = targetNode.transform.position;
            float dist = Vector2.Distance(transform.position, nodePos);

            // İşçi kaynağın tam dibine (<= 0.45f) ulaştığında toplamaya başla
            if (dist <= HarvestReachThreshold)
            {
                movement.StopMoving(setIdleState: false);
                gatherTimer = 0.25f;
                stage = GatherStage.HarvestingAtNode;
                OnGatherStateChanged?.Invoke(this);
                return;
            }

            // Komşu hücreye yaklaştıysa (<= 1.55f) veya A* yolu bittiyse kaynağın tam dibine (0.35f) kadar doğrudan yürü.
            // Doğrudan yürüme yalnızca engelsiz hücrelerden geçiyorsa yapılır (duvar / bina içinden geçilmez).
            if (dist <= FinalApproachDistance || (!movement.IsMoving && dist <= 2.6f))
            {
                Vector2 contactPos = GetCloseContactPosition(nodePos);
                float speed = unit != null && unit.Data != null ? unit.Data.moveSpeed : 2.5f;
                Vector2 nextPos = Vector2.MoveTowards(transform.position, contactPos, speed * Time.deltaTime);

                if (IsDirectApproachStepAllowed(nextPos))
                {
                    if (movement.IsMoving)
                    {
                        movement.StopMoving(setIdleState: false);
                    }

                    if (movement != null && (nodePos - (Vector2)transform.position).sqrMagnitude > 0.0004f)
                    {
                        movement.FaceTowards(nodePos - (Vector2)transform.position);
                    }

                    transform.position = new Vector3(nextPos.x, nextPos.y, 0f);
                    return;
                }

                // Doğrudan yol engelli: A* ile kaynağın komşu hücresine git
                if (movement.IsMoving)
                {
                    return;
                }
            }

            if (!movement.IsMoving)
            {
                repathTimer -= Time.deltaTime;
                if (repathTimer <= 0f)
                {
                    repathTimer = 0.45f;
                    MoveAdjacentToNode(targetNode);
                }
            }
        }

        /// <summary>
        /// Doğrudan yaklaşma adımı engelli bir hücreye (kaynak düğümünün kendi hücresi hariç) girmiyor mu?
        /// </summary>
        private bool IsDirectApproachStepAllowed(Vector2 nextPos)
        {
            if (GridManager.Instance == null || targetNode == null)
                return true;

            Vector2Int nextCell = GridManager.Instance.WorldToCell(nextPos);
            if (nextCell == targetNode.GridCell || nextCell == unit.GridCell)
                return true;

            return GridManager.Instance.IsWalkable(nextCell);
        }

        private Vector2 GetCloseContactPosition(Vector2 nodePos)
        {
            Vector2 diff = (Vector2)transform.position - nodePos;
            if (diff.sqrMagnitude < 0.001f)
            {
                int idOffset = photonView != null ? (photonView.ViewID % 6) : (GetHashCode() & 7);
                float angleRad = idOffset * 60f * Mathf.Deg2Rad;
                diff = new Vector2(Mathf.Cos(angleRad), Mathf.Sin(angleRad));
            }
            else
            {
                diff.Normalize();
            }

            return nodePos + diff * HarvestContactDistance;
        }

        private void TickHarvestingAtNode()
        {
            if (TotalCarried >= MaxCarryCapacity)
            {
                ResetVisualScale();
                SendToNearestTownCenter();
                return;
            }

            if (targetNode == null || targetNode.IsDepleted)
            {
                ResetVisualScale();
                HandleDepletedNode();
                return;
            }

            lastNodePosition = targetNode.transform.position;

            // Kaynağı şu anda başka bir işçi topluyor: aynı kaynak aynı anda iki kez toplanmaz.
            // İşçi sırasını bekler; bu sırada yakında aynı türden boş bir kaynak çıkarsa ona geçer.
            if (!targetNode.TryReserve(this))
            {
                ResetVisualScale();
                gatherTimer = Mathf.Max(gatherTimer, 0.25f);
                busyNodeRecheckTimer -= Time.deltaTime;
                if (busyNodeRecheckTimer <= 0f)
                {
                    busyNodeRecheckTimer = BusyNodeRecheckInterval;
                    ResourceNode freeNode = FindFreeNodeNear(targetNode.ResourceType, targetNode.transform.position, AlternativeNodeRadius, targetNode);
                    if (freeNode != null)
                    {
                        StartGathering(freeNode);
                    }
                }
                return;
            }

            // Kaynağa doğru dön ve toplama animasyonu (hafif çalışma salınımı) uygula
            if (movement != null && ((Vector2)targetNode.transform.position - (Vector2)transform.position).sqrMagnitude > 0.0025f)
            {
                movement.FaceTowards((Vector2)targetNode.transform.position - (Vector2)transform.position);
            }

            ApplyWorkPulse();

            gatherTimer -= Time.deltaTime;
            if (gatherTimer <= 0f)
            {
                gatherTimer = HarvestInterval;
                int spaceLeft = MaxCarryCapacity - TotalCarried;
                int request = Mathf.Min(HarvestPerTick, spaceLeft);

                if (ResourceSpawner.Instance != null && request > 0 && photonView != null && photonView.ViewID > 0)
                {
                    // Master Client art arda cevap vermediyse kaynağı başka bir client'ın işçisi topluyordur:
                    // yakında boş kaynak varsa ona geç (yoksa istek göndermeye devam ederek sırasını bekle)
                    if (unansweredHarvestRequests >= MaxUnansweredHarvestRequests)
                    {
                        unansweredHarvestRequests = 0;
                        ResourceNode freeNode = FindFreeNodeNear(targetNode.ResourceType, targetNode.transform.position, AlternativeNodeRadius, targetNode);
                        if (freeNode != null)
                        {
                            ResetVisualScale();
                            StartGathering(freeNode);
                            return;
                        }
                    }

                    unansweredHarvestRequests++;
                    ResourceSpawner.Instance.RequestHarvestFromNode(targetNode.NodeId, request, photonView.ViewID);
                }
                else if (request > 0 && targetNode != null)
                {
                    int actual = Mathf.Min(request, targetNode.RemainingAmount);
                    targetNode.SetRemainingAmount(targetNode.RemainingAmount - actual);
                    OnHarvestConfirmed(actual);
                }
            }
        }

        private void TickMovingToDropOff()
        {
            Building tc = Building.FindNearestTownCenter(unit.OwnerId, transform.position);
            if (tc == null)
            {
                // Bırakılacak Town Center kalmadı: yükü koru ve dur
                StopAllGatheringIdle();
                return;
            }

            float maxHalfExtent = Mathf.Max(tc.Footprint.x, tc.Footprint.y) * 0.5f + DropOffExtraReach;
            float dist = Vector2.Distance(transform.position, tc.transform.position);

            if (dist <= maxHalfExtent || HasArrivedAtAssignedCellNear(dist, maxHalfExtent))
            {
                movement.StopMoving(setIdleState: false);
                bool wasFarmHarvest = returnToFarmingAfterDropOff;
                returnToFarmingAfterDropOff = false;
                DepositCarriedResources();

                // Buğday hasadını bırakan işçi sıradaki tarla işine (hasat / ekim) devam eder
                if (wasFarmHarvest && targetNode == null)
                {
                    if (!TryAutoAcquireFarmJob(FarmManager.ContinueFarmRadius))
                    {
                        StopAllGatheringIdle();
                    }
                    return;
                }

                // Aynı düğüme geri dön, tükendiyse yakındaki aynı tür kaynağa git
                if (targetNode != null && !targetNode.IsDepleted)
                {
                    MoveAdjacentToNode(targetNode);
                    stage = GatherStage.MovingToNode;
                }
                else
                {
                    HandleDepletedNode();
                }
                return;
            }

            // Yol bitti ama Town Center'a ulaşılamadı: uzaktan "bırakma" yapmak yerine yeniden yol bul
            if (!movement.IsMoving)
            {
                repathTimer -= Time.deltaTime;
                if (repathTimer <= 0f)
                {
                    repathTimer = 0.45f;
                    movement.MoveToFootprintNeighbor(tc.BottomLeftCell, tc.Footprint, changeUnitStateToMoving: false);
                }
            }
        }

        private void TickMovingToBuildSite()
        {
            if (targetBuildingToConstruct == null || !targetBuildingToConstruct.IsAlive)
            {
                targetBuildingToConstruct = null;
                stage = GatherStage.None;
                unit.SetState(UnitState.Idle);
                return;
            }

            if (targetBuildingToConstruct.IsConstructed)
            {
                Building finished = targetBuildingToConstruct;
                targetBuildingToConstruct = null;
                stage = GatherStage.None;
                unit.SetState(UnitState.Idle);
                TryContinueToNearbyWall(finished);
                return;
            }

            // İnşaat yalnızca şantiyenin dibinden (bitişik hücreden) yapılır; binanın içinde / uzakta kalan işçi oraya yürür
            if (HasReachedBuildingSide(targetBuildingToConstruct))
            {
                stage = GatherStage.ConstructingBuilding;
            }
        }

        /// <summary>
        /// İşçi binanın DİBİNE (footprint'e bitişik bir hücreye) ulaşıp durdu mu? İnşa, tamir, yıkım ve yangın söndürme
        /// yalnızca buradan yapılır (uzaktan değil). Bitişik hücrede değilse (yol bitti, binanın içinde kaldı, bitişik
        /// hücrelerin hepsi doluydu) kısa aralıklarla boş bir bitişik hücreye yeniden yol aranır.
        /// </summary>
        private bool HasReachedBuildingSide(Building b)
        {
            if (b == null || movement.IsMoving) return false;
            if (BuildingAdjacency.IsAdjacent(unit.GridCell, b.BottomLeftCell, b.Footprint)) return true;

            repathTimer -= Time.deltaTime;
            if (repathTimer <= 0f)
            {
                repathTimer = 0.45f;
                movement.MoveToBuildingSide(b.BottomLeftCell, b.Footprint);
            }
            return false;
        }

        /// <summary>
        /// Kalabalıkta işçiye binanın 2. veya 3. çevre halkasındaki bir hücre atanabilir (UnitMovement.FindAndReserveAroundFootprint).
        /// İşçi atandığı hücreye vardıysa ve binaya makul yakınlıktaysa (en fazla 3 halka ötede) ulaşmış sayılır;
        /// aksi halde her yeniden yol aramada aynı hücre seçileceği için sonsuza dek beklerdi.
        /// </summary>
        private bool HasArrivedAtAssignedCellNear(float distanceToBuilding, float baseReach)
        {
            return !movement.IsMoving &&
                   unit.GridCell == movement.CurrentTargetCell &&
                   distanceToBuilding <= baseReach + 3f;
        }

        private void TickConstructingBuilding()
        {
            if (targetBuildingToConstruct == null || !targetBuildingToConstruct.IsAlive || targetBuildingToConstruct.IsConstructed)
            {
                Building finished = targetBuildingToConstruct;
                targetBuildingToConstruct = null;
                stage = GatherStage.None;
                unit.SetState(UnitState.Idle);
                TryContinueToNearbyWall(finished);
                return;
            }

            targetBuildingToConstruct.AddConstructionWork(Time.deltaTime);
        }

        /// <summary>Bitirilen duvarın yakınında inşa bekleyen kendi duvarlarını arama yarıçapı (dünya birimi).</summary>
        private const float WallChainRadius = 8f;

        /// <summary>
        /// İşçi bir duvarı bitirdiyse (veya duvar başkası tarafından bitirildiyse) yakındaki en yakın inşa halindeki kendi duvarına geçer.
        /// Sürükleyerek çizilen duvar hattı böylece tek komutla baştan sona inşa edilir.
        /// </summary>
        private bool TryContinueToNearbyWall(Building finished)
        {
            if (finished == null || finished.Data == null || finished.Data.buildingType != BuildingType.Wall) return false;
            if (unit == null || !unit.IsAlive || !unit.HasAuthority) return false;

            IReadOnlyList<Building> own = Building.GetBuildingsByOwner(unit.OwnerId);
            Vector2 from = transform.position;
            Building best = null;
            float bestDistSq = WallChainRadius * WallChainRadius;

            for (int i = 0; i < own.Count; i++)
            {
                Building b = own[i];
                if (b == null || b == finished || !b.IsAlive || b.IsConstructed || b.Data == null) continue;
                if (b.Data.buildingType != BuildingType.Wall) continue;

                float dSq = ((Vector2)b.transform.position - from).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = b;
                }
            }

            if (best == null) return false;
            StartBuilding(best);
            return true;
        }

        /// <summary>
        /// İşçiyi en yakın Town Center'a bırakma turuna gönderir. Town Center yoksa false döner.
        /// </summary>
        private bool SendToNearestTownCenter()
        {
            Building tc = Building.FindNearestTownCenter(unit.OwnerId, transform.position);
            if (tc == null)
            {
                StopAllGatheringIdle();
                return false;
            }

            repathTimer = 0.45f;
            movement.MoveToFootprintNeighbor(tc.BottomLeftCell, tc.Footprint, changeUnitStateToMoving: false);
            stage = GatherStage.MovingToDropOff;
            unit.SetState(UnitState.Gathering);
            OnGatherStateChanged?.Invoke(this);
            return true;
        }

        private void StopAllGatheringIdle()
        {
            ResetVisualScale();
            stage = GatherStage.None;
            targetNode = null;
            unit.SetState(UnitState.Idle);
            OnGatherStateChanged?.Invoke(this);
        }

        private void HandleDepletedNode()
        {
            // Üzerinde kaynak varsa önce Town Center'a bırak; bıraktıktan sonra buraya geri dönülür
            if (TotalCarried > 0 && Building.FindNearestTownCenter(unit.OwnerId, transform.position) != null)
            {
                targetNode = null;
                SendToNearestTownCenter();
                return;
            }

            // Yakındaki (keşfedilmiş ve başka işçinin toplamadığı) aynı türden kaynağa geç
            ResourceNode replacement = FindFreeNodeNear(activeResourceType, lastNodePosition, AlternativeNodeRadius, null);
            if (replacement != null)
            {
                StartGathering(replacement);
                return;
            }

            targetNode = null;
            stage = GatherStage.None;
            unit.SetState(UnitState.Idle);
            OnGatherStateChanged?.Invoke(this);
        }

        /// <summary>
        /// Verilen noktaya en yakın, işçinin takımı için keşfedilmiş, tükenmemiş ve başka bir işçinin toplamadığı
        /// aynı türden kaynak düğümü (yoksa null).
        /// </summary>
        private ResourceNode FindFreeNodeNear(ResourceType type, Vector2 near, float radius, ResourceNode exclude)
        {
            if (ResourceSpawner.Instance == null) return null;

            ResourceNode best = null;
            float bestDistSq = radius * radius;
            foreach (KeyValuePair<int, ResourceNode> kvp in ResourceSpawner.Instance.ActiveNodes)
            {
                ResourceNode n = kvp.Value;
                if (n == null || n == exclude || n.IsDepleted || n.ResourceType != type) continue;
                if (n.IsReservedByOther(this) || !IsNodeExploredForOwner(n)) continue;

                float dSq = ((Vector2)n.transform.position - near).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = n;
                }
            }
            return best;
        }

        private void MoveAdjacentToNode(ResourceNode node)
        {
            repathTimer = 0.45f;
            movement.MoveToFootprintNeighbor(node.GridCell, Vector2Int.one, changeUnitStateToMoving: false);
        }

        private void ApplyWorkPulse()
        {
            if (!pulseActive)
            {
                pulseTarget = ResolvePulseTarget();
                if (pulseTarget == null) return;
                pulseBaseScale = pulseTarget.localScale;
                pulseActive = true;
            }

            if (pulseTarget == null)
            {
                pulseActive = false;
                return;
            }

            float pulse = 1.0f + 0.07f * Mathf.Sin(Time.time * 14f);
            pulseTarget.localScale = new Vector3(pulseBaseScale.x * pulse, pulseBaseScale.y * (2.0f - pulse), pulseBaseScale.z);
        }

        /// <summary>
        /// Salınımın uygulanacağı görsel alt obje (kök obje değil). Görsel alt obje yoksa animasyon uygulanmaz.
        /// </summary>
        private Transform ResolvePulseTarget()
        {
            if (unit == null) return null;
            if (unit.VisualTransform != null && unit.VisualTransform != transform) return unit.VisualTransform;
            if (unit.MainSpriteRenderer != null && unit.MainSpriteRenderer.transform != transform) return unit.MainSpriteRenderer.transform;
            return null;
        }

        private void ResetVisualScale()
        {
            if (pulseActive)
            {
                if (pulseTarget != null)
                {
                    pulseTarget.localScale = pulseBaseScale;
                }
                pulseActive = false;
            }
        }

        private void SpawnFloatingGatherText(int amount, ResourceType type, int stackIndex = 0)
        {
            GameObject popupGo = new GameObject("GatherPopupText");
            // Birden fazla tür birlikte bırakıldığında yazılar üst üste binmesin
            popupGo.transform.position = transform.position + new Vector3(0f, 0.75f + stackIndex * 0.45f, 0f);

            TextMeshPro tmp = popupGo.AddComponent<TextMeshPro>();
            tmp.text = $"+{amount} {Loc.T(type.ToString())}";
            tmp.fontSize = 3.2f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.sortingOrder = 40;
            MeshRenderer mr = popupGo.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sortingLayerName = "UI-World";
                mr.sortingOrder = 40;
            }

            switch (type)
            {
                case ResourceType.Wood:
                    tmp.color = new Color(0.55f, 0.95f, 0.45f, 1f);
                    break;
                case ResourceType.Food:
                    tmp.color = new Color(1f, 0.65f, 0.35f, 1f);
                    break;
                case ResourceType.Gold:
                    tmp.color = new Color(1f, 0.92f, 0.25f, 1f);
                    break;
            }

            // Animasyon işçi üzerinde değil kalıcı bir yöneticide çalışır; işçi ölürse yazı sahnede asılı kalmaz.
            // Her durumda yazı en geç süre sonunda yok edilir.
            Destroy(popupGo, 1.0f);
            MonoBehaviour host = ResourceManager.Instance != null ? (MonoBehaviour)ResourceManager.Instance : this;
            host.StartCoroutine(AnimateFloatingPopup(popupGo.transform, tmp));
        }

        private static IEnumerator AnimateFloatingPopup(Transform tr, TextMeshPro tmp)
        {
            float duration = 0.65f;
            float elapsed = 0f;
            Vector3 startPos = tr != null ? tr.position : Vector3.zero;
            Color baseColor = tmp != null ? tmp.color : Color.white;

            while (elapsed < duration && tr != null && tmp != null)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                tr.position = startPos + new Vector3(0f, t * 0.65f, 0f);
                tmp.color = new Color(baseColor.r, baseColor.g, baseColor.b, 1f - t);
                yield return null;
            }

            if (tr != null)
            {
                Destroy(tr.gameObject);
            }
        }
    }
}
