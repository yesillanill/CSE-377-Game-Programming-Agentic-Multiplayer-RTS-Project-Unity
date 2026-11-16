using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
using RTS.Units;
using UnityEngine;

namespace RTS.Buildings
{
    /// <summary>Kuledeki askerin durumu (tüm client'lara RPC ile yayılır).</summary>
    public enum TowerGarrisonState : byte
    {
        /// <summary>Kuleye asker atanmamış; kule ateş etmez.</summary>
        None = 0,
        /// <summary>Asker atandı, kuleye yürüyor.</summary>
        Assigned = 1,
        /// <summary>Asker kulede görevde; kule menzildeki düşmanlara ateş eder.</summary>
        Manned = 2
    }

    /// <summary>
    /// Savunma kulesi (BuildingType.DefenseTower) davranışı.
    ///  - Medieval: taş kulenin üstünde duran okçu, gelen düşmanın yönüne dönerek (sağa / sola) ok atar.
    ///  - Sci-Fi: silah ve silahtan sorumlu asker birlikte düşmana döner ve kalın roket ateşler; roketler arasında
    ///    bekleme (dolum) süresi vardır.
    /// Kuleye tek asker görevlendirilir / görevden alınır; asker yokken kule ateş etmez.
    ///
    /// Ağ modeli: Hedef seçimi, atış zamanlaması ve hasar yalnızca kulenin sahibinin client'ında çalışır (Kural 4: hasar
    /// RequestDamageFromAttacker ile hedefin sahibine gider). Asker durumu, nişan hedefi ve atışlar diğer client'lara
    /// Building'in PhotonView'ı üzerinden RPC ile yayılır; böylece rakip de kulenin dönüp ateş ettiğini görür.
    ///
    /// Tüm görsel parçalar (okçu, silah pivotu, operatör, namlu noktaları, menzil halkası) prefab'da hazır bulunur;
    /// mermiler sahnedeki ProjectilePool'dan alınır. Çalışma zamanında obje oluşturulmaz.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Building))]
    public class DefenseTower : MonoBehaviourPun
    {
        [Header("Medieval: Taş Kule + Okçu (prefab'da hazır)")]
        [Tooltip("Kulenin üstünde duran asker görseli (görevlendirilen birimin sprite'ı atanır, düşmana göre sağa/sola döner).")]
        [SerializeField] private SpriteRenderer medievalSoldier;
        [Tooltip("Okların çıktığı nokta (okçunun elleri).")]
        [SerializeField] private Transform medievalMuzzle;

        [Header("Sci-Fi: Platform + Dönen Silah + Operatör (prefab'da hazır)")]
        [Tooltip("Silah ve operatörü birlikte döndüren pivot.")]
        [SerializeField] private Transform sciFiTurretPivot;
        [Tooltip("Silahın arkasında duran, silahtan sorumlu asker görseli.")]
        [SerializeField] private SpriteRenderer sciFiOperator;
        [Tooltip("Roketlerin çıktığı namlu ucu (pivotun alt objesi).")]
        [SerializeField] private Transform sciFiMuzzle;
        [Tooltip("Silah sprite'ının ileri yönü için açı ofseti (namlu yukarı bakıyorsa -90).")]
        [SerializeField] private float sciFiGunForwardAngleOffset = -90f;

        [Header("Ortak")]
        [Tooltip("Kule seçiliyken gösterilen menzil halkası (kök objenin alt objesi; bileşik görselin dışında).")]
        [SerializeField] private SpriteRenderer rangeIndicator;
        [SerializeField, Min(30f)] private float turretTurnSpeed = 300f;
        [Tooltip("Silah hedefe bu açı içinde dönmüşse ateş edebilir (Sci-Fi).")]
        [SerializeField, Range(1f, 45f)] private float fireAngleTolerance = 10f;

        private const float AcquireInterval = 0.25f;
        private const float RepathInterval = 0.5f;
        private const float FirstShotDelay = 0.4f;

        private static readonly List<DefenseTower> allTowers = new List<DefenseTower>();

        /// <summary>Bir kulenin asker durumu değiştiğinde (tüm client'larda) tetiklenir.</summary>
        public static event Action<DefenseTower> OnTowerStateChanged;

        private Building building;

        // Yalnızca sahibin client'ında anlamlı
        private Unit assignedUnit;
        private Vector2Int approachCell;
        private float repathTimer;
        private bool soldierInside;
        private Vector2Int insideBottomLeft;
        private Vector2Int insideFootprint;
        private float cooldownTimer;
        private float acquireTimer;

        // Tüm client'larda
        private TowerGarrisonState garrisonState = TowerGarrisonState.None;
        private int garrisonViewId;
        private Unit aimTarget;
        private Vector2 lastAimPoint;
        private bool hasAimPoint;
        private float pivotAngle;
        private bool hasPivotAngle;

        private float medievalSoldierWorldHeight = 0.7f;
        private float sciFiOperatorWorldHeight = 0.55f;
        private Sprite defaultMedievalSoldierSprite;
        private Sprite defaultSciFiOperatorSprite;

        public static IReadOnlyList<DefenseTower> All => allTowers;

        public Building Building => building;
        public bool IsMine => building != null && building.IsMine;
        /// <summary>Bu client kuleyi simüle eder mi (garnizon, ateş)? Çok oyunculu: IsMine; VsAI: bot kuleleri de.</summary>
        public bool HasAuthority => building != null && building.HasAuthority;
        public int OwnerId => building != null ? building.OwnerId : -1;

        /// <summary>Kule kurulmuş ve ayakta mı? (İnşa halindeki kuleye asker atanamaz.)</summary>
        public bool IsOperational => building != null && building.IsAlive && building.IsConstructed;

        public TowerGarrisonState GarrisonState => garrisonState;
        public bool HasSoldier => garrisonState != TowerGarrisonState.None;
        public bool IsManned => garrisonState == TowerGarrisonState.Manned;
        public int GarrisonCount => HasSoldier ? 1 : 0;

        /// <summary>Görevlendirilen asker (yalnızca sahibin client'ında anlamlıdır).</summary>
        public Unit AssignedUnit => assignedUnit;

        /// <summary>Sıradaki atışa kalan süre (saniye, yalnızca sahibin client'ında anlamlıdır).</summary>
        public float SecondsUntilReady => Mathf.Max(0f, cooldownTimer);

        private bool IsNetworked => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.ViewID != 0;

        private static GameMode CurrentMode => GameModeController.CurrentModeType;

        private void Awake()
        {
            building = GetComponent<Building>();

            if (medievalSoldier != null)
            {
                defaultMedievalSoldierSprite = medievalSoldier.sprite;
                medievalSoldierWorldHeight = MeasureWorldHeight(medievalSoldier, medievalSoldierWorldHeight);
                medievalSoldier.gameObject.SetActive(false);
            }

            if (sciFiOperator != null)
            {
                defaultSciFiOperatorSprite = sciFiOperator.sprite;
                sciFiOperatorWorldHeight = MeasureWorldHeight(sciFiOperator, sciFiOperatorWorldHeight);
                sciFiOperator.gameObject.SetActive(false);
            }

            if (rangeIndicator != null)
            {
                rangeIndicator.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (!allTowers.Contains(this)) allTowers.Add(this);
        }

        private void Start()
        {
            // Menzil halkası aktif moddaki menzile göre ölçeklenir
            if (rangeIndicator != null && rangeIndicator.sprite != null)
            {
                float diameter = DefenseTowerRules.AttackRange * 2f;
                Vector2 size = rangeIndicator.sprite.bounds.size;
                rangeIndicator.transform.localScale = new Vector3(
                    diameter / Mathf.Max(0.01f, size.x),
                    diameter / Mathf.Max(0.01f, size.y),
                    1f);
            }

            if (sciFiTurretPivot != null)
            {
                pivotAngle = UnitMovement.NormalizeAngle180(sciFiTurretPivot.localEulerAngles.z);
                hasPivotAngle = true;
            }
        }

        private void OnDisable()
        {
            allTowers.Remove(this);
        }

        private void OnDestroy()
        {
            allTowers.Remove(this);

            // Kule yıkıldı: içindeki asker kulenin yanına çıkar (yalnızca sahibin client'ı birimi yönetir)
            Unit soldier = assignedUnit;
            bool wasInside = soldierInside;
            assignedUnit = null;
            soldierInside = false;
            if (soldier != null && soldier.IsAlive && soldier.HasAuthority)
            {
                if (wasInside)
                {
                    ExitTower(soldier);
                }
                else if (soldier.State == UnitState.Moving)
                {
                    UnitMovement mv = soldier.GetComponent<UnitMovement>();
                    if (mv != null) mv.StopMoving(setIdleState: true);
                }
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (HasAuthority)
            {
                TickGarrisonOwner(dt);
                TickCombatOwner(dt);
            }

            TickAimVisual(dt);
            UpdateRangeIndicator();
        }

        // =====================================================================
        // Asker görevlendirme / kaldırma (yalnızca sahibin client'ı)
        // =====================================================================

        /// <summary>Birim bu kuleye görevlendirilebilir mi? (Kendi kurulmuş kulemiz, uygun asker türü ve boş kule.)</summary>
        public bool CanAcceptSoldier(Unit soldier, out string reason)
        {
            reason = null;
            if (soldier == null || !soldier.IsAlive || !soldier.HasAuthority || soldier.Data == null)
            {
                reason = "Invalid soldier.";
                return false;
            }
            if (!HasAuthority)
            {
                reason = "You can only manage your own towers.";
                return false;
            }
            if (!IsOperational)
            {
                reason = $"The {DefenseTowerRules.DisplayName} is not finished yet.";
                return false;
            }
            if (soldier.OwnerId != OwnerId)
            {
                reason = "Invalid soldier.";
                return false;
            }
            if (!DefenseTowerRules.CanGarrison(soldier.Data.unitType))
            {
                reason = DefenseTowerRules.GetGarrisonRestrictionMessage(CurrentMode);
                return false;
            }

            ValidateAssignedUnit();
            if (assignedUnit != null && assignedUnit != soldier)
            {
                reason = $"This {DefenseTowerRules.DisplayName} already has a soldier ({DefenseTowerRules.MaxGarrison}/{DefenseTowerRules.MaxGarrison}).";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Askeri kuleye görevlendirir: asker kulenin yanına yürür, varınca kuleye çıkar (görünmez birim, kule üstünde görseli belirir).
        /// Asker başka bir kuleye atanmışsa oradan alınır.
        /// </summary>
        public bool AssignSoldier(Unit soldier)
        {
            if (!CanAcceptSoldier(soldier, out _)) return false;
            if (assignedUnit == soldier) return true;

            DefenseTower other = FindTowerAssignedTo(soldier);
            if (other != null && other != this)
            {
                other.RemoveSoldier();
            }

            assignedUnit = soldier;
            soldierInside = false;

            UnitCombat combat = soldier.GetComponent<UnitCombat>();
            if (combat != null) combat.ClearTarget();

            SendSoldierToTower();
            SetGarrisonState(TowerGarrisonState.Assigned, GetViewId(soldier));
            return true;
        }

        /// <summary>Oyuncu "Remove Soldier" dedi: asker kuleden iner (veya yoldaysa durur) ve kulenin yanında boşta bekler.</summary>
        public bool RemoveSoldier()
        {
            if (!HasAuthority) return false;
            ValidateAssignedUnit();

            Unit soldier = assignedUnit;
            if (soldier == null) return false;

            bool wasInside = soldierInside;
            ClearAssignment();

            if (wasInside)
            {
                ExitTower(soldier);
            }
            else
            {
                UnitMovement mv = soldier.GetComponent<UnitMovement>();
                if (mv != null) mv.StopMoving(setIdleState: false);
                soldier.SetState(UnitState.Idle);
            }
            return true;
        }

        private void ClearAssignment()
        {
            assignedUnit = null;
            soldierInside = false;
            SetAimTarget(null);
            SetGarrisonState(TowerGarrisonState.None, 0);
        }

        /// <summary>Asker öldüyse veya oyuncu ona başka bir emir verdiyse ataması kendiliğinden düşer.</summary>
        private void ValidateAssignedUnit()
        {
            if (assignedUnit == null)
            {
                if (garrisonState != TowerGarrisonState.None)
                {
                    ClearAssignment();
                }
                return;
            }

            if (!assignedUnit.IsAlive || !IsOperational)
            {
                Unit soldier = assignedUnit;
                bool wasInside = soldierInside;
                ClearAssignment();
                if (wasInside && soldier != null && soldier.IsAlive) ExitTower(soldier);
            }
        }

        private void TickGarrisonOwner(float dt)
        {
            ValidateAssignedUnit();
            if (assignedUnit == null) return;

            if (garrisonState == TowerGarrisonState.Assigned)
            {
                TickSoldierWalking(dt);
            }
            else if (garrisonState == TowerGarrisonState.Manned)
            {
                // Güvenlik: asker bir sebeple kulenin dışındaysa tekrar içeri alınır
                if (!soldierInside || !assignedUnit.IsHiddenInBuilding)
                {
                    EnterTower(assignedUnit);
                }
                else if (assignedUnit.State != UnitState.Garrisoned)
                {
                    assignedUnit.SetState(UnitState.Garrisoned);
                }
            }
        }

        private void TickSoldierWalking(float dt)
        {
            Unit soldier = assignedUnit;
            UnitMovement mv = soldier.GetComponent<UnitMovement>();

            // Varış: asker kulenin yanına ulaştı (oyuncu emri kontrolünden önce; yol sonunda otomatik hedef alsa bile kuleye çıkar)
            Vector2Int fp = building.Footprint;
            float reachDist = Mathf.Max(fp.x, fp.y) * 0.5f + 1.25f;
            float dist = Vector2.Distance(soldier.transform.position, transform.position);
            if (dist <= reachDist && !building.ContainsCell(soldier.GridCell))
            {
                EnterTower(soldier);
                return;
            }

            // Oyuncu askere başka bir emir verdi (yürü / saldır): görevlendirme iptal
            bool redirected = mv != null && mv.CurrentTargetCell != approachCell;
            if (redirected || soldier.State == UnitState.Attacking || soldier.State == UnitState.Gathering ||
                soldier.State == UnitState.Building)
            {
                ClearAssignment();
                return;
            }

            if (mv == null || !mv.IsMoving)
            {
                repathTimer -= dt;
                if (repathTimer <= 0f)
                {
                    SendSoldierToTower();
                }
            }
        }

        private void SendSoldierToTower()
        {
            repathTimer = RepathInterval;
            Unit soldier = assignedUnit;
            if (soldier == null || building == null) return;

            UnitMovement mv = soldier.GetComponent<UnitMovement>();
            if (mv == null) return;

            mv.MoveToFootprintNeighbor(building.BottomLeftCell, building.Footprint, changeUnitStateToMoving: false);
            approachCell = mv.CurrentTargetCell;
            soldier.SetState(mv.IsMoving ? UnitState.Moving : UnitState.Idle);
        }

        /// <summary>Asker kuleye çıkar: birim gizlenir (seçilemez / hedeflenemez), kule görselinde asker belirir.</summary>
        private void EnterTower(Unit soldier)
        {
            if (soldier == null || building == null) return;

            UnitCombat combat = soldier.GetComponent<UnitCombat>();
            if (combat != null) combat.ClearTarget();

            UnitMovement mv = soldier.GetComponent<UnitMovement>();
            if (mv != null) mv.PlaceAt(transform.position);

            insideBottomLeft = building.BottomLeftCell;
            insideFootprint = building.Footprint;
            soldierInside = true;

            soldier.SetHiddenInBuilding(true);
            soldier.SetState(UnitState.Garrisoned);

            if (garrisonState != TowerGarrisonState.Manned)
            {
                cooldownTimer = Mathf.Max(cooldownTimer, FirstShotDelay);
                SetGarrisonState(TowerGarrisonState.Manned, GetViewId(soldier));
            }
        }

        /// <summary>
        /// Asker kuleden iner: kulenin önündeki (doluysa en yakın boş) hücrede tekrar görünür olur.
        /// Kule yıkılmış olsa bile kayıtlı footprint kullanılır.
        /// </summary>
        private void ExitTower(Unit soldier)
        {
            if (soldier == null) return;

            Vector2Int bl = insideBottomLeft;
            Vector2Int fp = insideFootprint;
            if (fp.x <= 0 || fp.y <= 0)
            {
                bl = building != null ? building.BottomLeftCell : soldier.GridCell;
                fp = building != null ? building.Footprint : DefenseTowerRules.DefaultFootprint;
            }

            Vector2Int front = new Vector2Int(bl.x + fp.x / 2, bl.y - 1);
            GridManager grid = GridManager.Instance;
            Vector2Int exitCell = grid != null ? grid.GetNearestWalkableAroundFootprint(bl, fp, front) : front;
            Vector2 exitWorld = grid != null ? grid.CellToWorld(exitCell) : new Vector2(exitCell.x + 0.5f, exitCell.y + 0.5f);

            UnitMovement mv = soldier.GetComponent<UnitMovement>();
            if (mv != null) mv.PlaceAt(exitWorld);

            if (soldier.IsAlive)
            {
                soldier.SetHiddenInBuilding(false);
                soldier.SetState(UnitState.Idle);
            }
        }

        // =====================================================================
        // Savaş (yalnızca sahibin client'ı)
        // =====================================================================

        private void TickCombatOwner(float dt)
        {
            if (cooldownTimer > 0f) cooldownTimer -= dt;

            if (!IsManned || !IsOperational)
            {
                if (aimTarget != null) SetAimTarget(null);
                return;
            }

            float range = DefenseTowerRules.AttackRange;
            if (aimTarget != null && !IsValidTarget(aimTarget, range))
            {
                SetAimTarget(null);
            }

            if (aimTarget == null)
            {
                acquireTimer -= dt;
                if (acquireTimer > 0f) return;
                acquireTimer = AcquireInterval;

                Unit found = FindNearestEnemyInRange(range);
                if (found == null) return;
                SetAimTarget(found);
            }

            if (cooldownTimer > 0f) return;
            if (!IsAimedAt(aimTarget.transform.position)) return;

            Fire(aimTarget);
        }

        private bool IsValidTarget(Unit target, float range)
        {
            if (target == null || !target.IsAlive || target.IsHiddenInBuilding || target.OwnerId == OwnerId)
                return false;

            // Hedef kulenin SAHİBİNE görünür olmalı (çok oyunculu: yerel ızgara; VsAI botu: kendi ızgarası)
            if (VisibilityService.Instance != null && !VisibilityService.Instance.IsCellVisible(OwnerId, target.GridCell))
                return false;

            float r = range + 0.25f;
            return ((Vector2)target.transform.position - (Vector2)transform.position).sqrMagnitude <= r * r;
        }

        /// <summary>Kulenin menzilindeki en yakın görünür düşman birimi (Kural 9: yalnızca VisibilityService üzerinden).</summary>
        private Unit FindNearestEnemyInRange(float range)
        {
            if (VisibilityService.Instance == null) return null;

            List<Unit> enemies = VisibilityService.Instance.GetVisibleEnemyUnits(OwnerId);
            Unit best = null;
            float bestDistSq = float.MaxValue;
            Vector2 from = transform.position;

            for (int i = 0; i < enemies.Count; i++)
            {
                Unit e = enemies[i];
                if (!IsValidTarget(e, range)) continue;

                float dSq = ((Vector2)e.transform.position - from).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = e;
                }
            }
            return best;
        }

        private void Fire(Unit target)
        {
            cooldownTimer = DefenseTowerRules.AttackCooldown;

            Vector2 from = GetMuzzlePosition();
            Vector2 to = target.transform.position;
            int damage = DefenseTowerRules.AttackDamage;
            Unit capturedTarget = target;

            // Hasar mermi hedefe ulaşınca hedefin sahibine RPC ile istenir (Kural 4)
            ProjectilePool.Launch(GetProjectileKind(), from, to, target.transform, () =>
            {
                if (capturedTarget != null && capturedTarget.IsAlive && !capturedTarget.IsHiddenInBuilding)
                {
                    capturedTarget.RequestDamageFromAttacker(damage);
                }
            });

            lastAimPoint = to;
            hasAimPoint = true;

            if (IsNetworked && photonView.IsMine)
            {
                photonView.RPC(nameof(RPC_TowerFire), RpcTarget.Others, GetViewId(target), to);
            }
        }

        private ProjectileKind GetProjectileKind()
        {
            return CurrentMode == GameMode.SciFi ? ProjectileKind.TurretRocket : ProjectileKind.Arrow;
        }

        private Vector2 GetMuzzlePosition()
        {
            Transform muzzle = CurrentMode == GameMode.SciFi ? sciFiMuzzle : medievalMuzzle;
            return muzzle != null ? (Vector2)muzzle.position : (Vector2)transform.position + new Vector2(0f, 0.8f);
        }

        // =====================================================================
        // Nişan görseli (tüm client'lar)
        // =====================================================================

        private Vector2 GetAimOrigin()
        {
            if (CurrentMode == GameMode.SciFi && sciFiTurretPivot != null) return sciFiTurretPivot.position;
            if (medievalSoldier != null) return medievalSoldier.transform.position;
            return transform.position;
        }

        private bool TryGetAimPoint(out Vector2 point)
        {
            if (aimTarget != null && aimTarget.IsAlive && !aimTarget.IsHiddenInBuilding)
            {
                point = aimTarget.transform.position;
                return true;
            }

            point = lastAimPoint;
            return hasAimPoint;
        }

        private void TickAimVisual(float dt)
        {
            if (garrisonState != TowerGarrisonState.Manned) return;
            if (!TryGetAimPoint(out Vector2 aimPoint)) return;

            Vector2 dir = aimPoint - GetAimOrigin();
            if (dir.sqrMagnitude < 0.0001f) return;

            if (CurrentMode == GameMode.SciFi)
            {
                if (sciFiTurretPivot == null) return;
                float desired = UnitMovement.CalculateTargetFacingAngle(dir, sciFiGunForwardAngleOffset);
                if (!hasPivotAngle)
                {
                    pivotAngle = desired;
                    hasPivotAngle = true;
                }
                pivotAngle = UnitMovement.StepFacingAngle(pivotAngle, desired, turretTurnSpeed, dt);
                sciFiTurretPivot.localRotation = Quaternion.Euler(0f, 0f, pivotAngle);
            }
            else if (medievalSoldier != null && Mathf.Abs(dir.x) > 0.02f)
            {
                // Okçu, sprite'ı sağa bakacak şekilde çizilmiş birimlerle aynı kuralla döner (FlipX)
                medievalSoldier.flipX = dir.x < 0f;
            }
        }

        private bool IsAimedAt(Vector2 point)
        {
            if (CurrentMode != GameMode.SciFi || sciFiTurretPivot == null) return true;

            Vector2 dir = point - GetAimOrigin();
            if (dir.sqrMagnitude < 0.0001f) return true;

            float desired = UnitMovement.CalculateTargetFacingAngle(dir, sciFiGunForwardAngleOffset);
            return hasPivotAngle && Mathf.Abs(Mathf.DeltaAngle(pivotAngle, desired)) <= fireAngleTolerance;
        }

        private void UpdateRangeIndicator()
        {
            if (rangeIndicator == null || building == null) return;
            bool show = building.IsSelected && IsMine && IsOperational && building.IsVisibleInFog;
            if (rangeIndicator.gameObject.activeSelf != show)
            {
                rangeIndicator.gameObject.SetActive(show);
            }
        }

        // =====================================================================
        // Ağ senkronizasyonu
        // =====================================================================

        private void SetGarrisonState(TowerGarrisonState state, int soldierViewId)
        {
            if (garrisonState == state && garrisonViewId == soldierViewId) return;

            // Sahibin client'ında hemen uygulanır, diğerlerine RPC ile yayılır
            ApplyGarrisonState(state, soldierViewId);

            if (IsNetworked && photonView.IsMine)
            {
                photonView.RPC(nameof(RPC_SetTowerGarrison), RpcTarget.Others, (byte)state, soldierViewId);
            }
        }

        /// <summary>[PunRPC] Kulenin sahibi tarafından tetiklenir ve diğer client'larda (RpcTarget.Others) çalışır.</summary>
        [PunRPC]
        private void RPC_SetTowerGarrison(byte state, int soldierViewId)
        {
            ApplyGarrisonState((TowerGarrisonState)state, soldierViewId);
        }

        private void SetAimTarget(Unit target)
        {
            if (aimTarget == target) return;
            aimTarget = target;

            if (IsNetworked && photonView.IsMine)
            {
                photonView.RPC(nameof(RPC_SetTowerAim), RpcTarget.Others, GetViewId(target));
            }
        }

        /// <summary>[PunRPC] Kulenin sahibi nişan aldığı hedefi değiştirdiğinde diğer client'larda çalışır (0 = hedef yok).</summary>
        [PunRPC]
        private void RPC_SetTowerAim(int targetViewId)
        {
            aimTarget = FindUnitByViewId(targetViewId);
        }

        /// <summary>
        /// [PunRPC] Kulenin sahibi ateş ettiğinde diğer client'larda çalışır: kule hedefe döner ve yalnızca görsel mermi uçar
        /// (hasar sahibin client'ında uygulanır).
        /// </summary>
        [PunRPC]
        private void RPC_TowerFire(int targetViewId, Vector2 targetPos)
        {
            Unit target = FindUnitByViewId(targetViewId);
            if (target != null) aimTarget = target;
            lastAimPoint = targetPos;
            hasAimPoint = true;

            if (building != null && !building.IsVisibleInFog) return;
            ProjectilePool.Launch(GetProjectileKind(), GetMuzzlePosition(), targetPos, target != null ? target.transform : null, null);
        }

        private void ApplyGarrisonState(TowerGarrisonState state, int soldierViewId)
        {
            bool changed = garrisonState != state || garrisonViewId != soldierViewId;
            garrisonState = state;
            garrisonViewId = soldierViewId;

            if (state != TowerGarrisonState.Manned)
            {
                aimTarget = null;
                hasAimPoint = false;
            }

            UpdateGarrisonVisual();
            if (changed)
            {
                OnTowerStateChanged?.Invoke(this);
            }
        }

        /// <summary>Kuledeki asker görselini (aktif moda göre okçu veya silah operatörü) açar / kapatır ve sprite'ını atar.</summary>
        private void UpdateGarrisonVisual()
        {
            bool manned = garrisonState == TowerGarrisonState.Manned;
            bool sciFi = CurrentMode == GameMode.SciFi;
            Sprite soldierSprite = manned ? ResolveSoldierSprite() : null;

            if (medievalSoldier != null)
            {
                bool show = manned && !sciFi;
                if (show)
                {
                    ApplySoldierSprite(medievalSoldier, soldierSprite != null ? soldierSprite : defaultMedievalSoldierSprite, medievalSoldierWorldHeight);
                }
                if (medievalSoldier.gameObject.activeSelf != show) medievalSoldier.gameObject.SetActive(show);
            }

            if (sciFiOperator != null)
            {
                bool show = manned && sciFi;
                if (show)
                {
                    ApplySoldierSprite(sciFiOperator, soldierSprite != null ? soldierSprite : defaultSciFiOperatorSprite, sciFiOperatorWorldHeight);
                }
                if (sciFiOperator.gameObject.activeSelf != show) sciFiOperator.gameObject.SetActive(show);
            }
        }

        private Sprite ResolveSoldierSprite()
        {
            Unit soldier = assignedUnit != null ? assignedUnit : FindUnitByViewId(garrisonViewId);
            if (soldier == null) return null;
            if (soldier.MainSpriteRenderer != null && soldier.MainSpriteRenderer.sprite != null)
                return soldier.MainSpriteRenderer.sprite;
            return soldier.Icon;
        }

        private static void ApplySoldierSprite(SpriteRenderer sr, Sprite sprite, float worldHeight)
        {
            if (sr == null || sprite == null) return;
            sr.sprite = sprite;

            // Farklı piksel/birim oranlarındaki sprite'lar aynı dünya yüksekliğinde görünsün
            float h = sprite.bounds.size.y;
            if (h > 0.0001f)
            {
                float k = worldHeight / h;
                sr.transform.localScale = new Vector3(k, k, 1f);
            }
        }

        private static float MeasureWorldHeight(SpriteRenderer sr, float fallback)
        {
            if (sr == null || sr.sprite == null) return fallback;
            float h = sr.sprite.bounds.size.y * Mathf.Abs(sr.transform.localScale.y);
            return h > 0.01f ? h : fallback;
        }

        private static int GetViewId(Unit u)
        {
            if (u == null || u.photonView == null) return 0;
            return u.photonView.ViewID;
        }

        private Unit FindUnitByViewId(int viewId)
        {
            if (viewId == 0) return null;
            if (assignedUnit != null && GetViewId(assignedUnit) == viewId) return assignedUnit;
            PhotonView pv = PhotonView.Find(viewId);
            return pv != null ? pv.GetComponent<Unit>() : null;
        }

        /// <summary>Editör kurulum aracı (RTSDefenseTowerSetupTools) prefab'ı oluştururken alt obje referanslarını bağlar.</summary>
        public void SetupPrefabReferences(
            SpriteRenderer medievalSoldierRenderer,
            Transform medievalMuzzlePoint,
            Transform sciFiPivot,
            SpriteRenderer sciFiOperatorRenderer,
            Transform sciFiMuzzlePoint,
            float sciFiGunAngleOffset,
            SpriteRenderer rangeRing)
        {
            medievalSoldier = medievalSoldierRenderer;
            medievalMuzzle = medievalMuzzlePoint;
            sciFiTurretPivot = sciFiPivot;
            sciFiOperator = sciFiOperatorRenderer;
            sciFiMuzzle = sciFiMuzzlePoint;
            sciFiGunForwardAngleOffset = sciFiGunAngleOffset;
            rangeIndicator = rangeRing;
        }

        // =====================================================================
        // Sorgular
        // =====================================================================

        public static DefenseTower FromBuilding(Building b)
        {
            return b != null ? b.GetComponent<DefenseTower>() : null;
        }

        /// <summary>Birimin görevlendirildiği kule (yalnızca sahibin client'ında anlamlıdır; yoksa null).</summary>
        public static DefenseTower FindTowerAssignedTo(Unit u)
        {
            if (u == null) return null;
            for (int i = 0; i < allTowers.Count; i++)
            {
                DefenseTower t = allTowers[i];
                if (t != null && t.assignedUnit == u) return t;
            }
            return null;
        }

        /// <summary>Asker için HUD durum metni (ör. "Going to the Archer Tower").</summary>
        public string GetSoldierStatusText()
        {
            string towerName = DefenseTowerRules.DisplayName;
            switch (garrisonState)
            {
                case TowerGarrisonState.Assigned: return $"Going to the {towerName}";
                case TowerGarrisonState.Manned: return $"Guarding the {towerName}";
                default: return string.Empty;
            }
        }

        /// <summary>
        /// Kuleye atanacak en uygun yerel askeri bulur: önce boşta olanlar, yoksa en yakın (saldırmayan / başka kuleye
        /// atanmamış) uygun asker. Bulunamazsa null.
        /// </summary>
        public Unit FindBestSoldierToAssign()
        {
            if (building == null) return null;

            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(OwnerId);
            Vector2 from = building.transform.position;

            Unit bestIdle = null;
            float bestIdleDist = float.MaxValue;
            Unit bestBusy = null;
            float bestBusyDist = float.MaxValue;

            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || !u.HasAuthority || u.IsHiddenInBuilding || u.Data == null) continue;
                if (!DefenseTowerRules.CanGarrison(u.Data.unitType)) continue;
                if (FindTowerAssignedTo(u) != null) continue;

                float dSq = ((Vector2)u.transform.position - from).sqrMagnitude;
                if (u.State == UnitState.Idle)
                {
                    if (dSq < bestIdleDist)
                    {
                        bestIdleDist = dSq;
                        bestIdle = u;
                    }
                }
                else if (dSq < bestBusyDist)
                {
                    bestBusyDist = dSq;
                    bestBusy = u;
                }
            }

            return bestIdle != null ? bestIdle : bestBusy;
        }
    }
}
