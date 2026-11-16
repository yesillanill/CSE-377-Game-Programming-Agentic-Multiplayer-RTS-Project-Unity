using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Buildings;
using RTS.Core;
using RTS.Fog;
using RTS.Units;
using UnityEngine;

namespace RTS.Combat
{
    /// <summary>
    /// Birimlerin saldırı, menzil takibi, 2x Counter çarpanı, silah kademesi bonusu,
    /// otomatik hedef bulma (auto-acquire - yalnızca görünür düşmanlar) ve mermi görsellerini yöneten sınıf
    /// (FAZ 5, Kural 4 & Kural 9).
    ///  - Okçular ok atar, Sci-Fi Sniper'ları enerji mermisi (ProjectilePool'daki hazır prefab'lar; hasar mermi hedefe ulaşınca uygulanır).
    ///  - Sci-Fi tankları önce namluyu hedefe çevirir, sonra ince roket ateşler; roketler arasında bekleme süresi vardır
    ///    (DefenseTowerRules.TankRocketCooldown). Roket rakip client'ta da görünür (RPC ile yalnızca görsel).
    ///  - Savunma kulesine yalnızca izin verilen birim saldırabilir (Medieval: Archer, Sci-Fi: Tank).
    /// </summary>
    [RequireComponent(typeof(Unit))]
    [RequireComponent(typeof(UnitMovement))]
    public class UnitCombat : MonoBehaviourPun
    {
        /// <summary>Tank namlusu hedefe bu açı içinde dönmüşse roket ateşleyebilir.</summary>
        private const float RocketAimToleranceDegrees = 12f;

        private Unit unit;
        private UnitMovement movement;

        private Unit targetUnit;
        private Building targetBuilding;
        private float attackCooldownTimer = 0f;
        private float autoAcquireCheckTimer = 0.25f;
        private float repathTimer = 0.35f;

        private void Awake()
        {
            unit = GetComponent<Unit>();
            movement = GetComponent<UnitMovement>();
        }

        private void Update()
        {
            if (unit == null || !unit.IsAlive || !unit.HasAuthority)
                return;

            if (attackCooldownTimer > 0f)
            {
                attackCooldownTimer -= Time.deltaTime;
            }

            // Birim hareket, toplama veya inşa modundaysa (Attacking veya Idle değilse) saldırıyı durdur
            if (unit.State != UnitState.Attacking && unit.State != UnitState.Idle)
            {
                targetUnit = null;
                targetBuilding = null;
                return;
            }

            if (HasValidVisibleTarget())
            {
                TickCombatEngagement();
            }
            else
            {
                if (unit.State == UnitState.Attacking)
                {
                    targetUnit = null;
                    targetBuilding = null;
                    unit.SetState(UnitState.Idle);
                }

                // Hedef öldüğünde veya birim Idle durumdayken çevredeki en yakın görünür düşmanı otomatik hedefle
                autoAcquireCheckTimer -= Time.deltaTime;
                if (autoAcquireCheckTimer <= 0f)
                {
                    autoAcquireCheckTimer = 0.25f;
                    TryAutoAcquireNearestVisibleEnemy();
                }
            }
        }

        /// <summary>
        /// GameCommands.RequestAttack tarafından çağrılır.
        /// </summary>
        public void SetAttackTarget(ISelectable target)
        {
            if (unit == null || !unit.HasAuthority || target == null || !target.IsAlive)
                return;

            // Savunma kulesine yalnızca izin verilen birim saldırabilir (Medieval: Archer, Sci-Fi: Tank)
            if (target is Building targetAsBuilding && !CanAttackBuilding(targetAsBuilding))
                return;

            WorkerGatherer gatherer = GetComponent<WorkerGatherer>();
            if (gatherer != null)
            {
                // Yangın söndüren işçi yangın bitene kadar saldırıya geçmez
                if (gatherer.IsFirefighting) return;
                gatherer.CancelJobs();
            }

            targetUnit = target as Unit;
            targetBuilding = target as Building;
            unit.SetState(UnitState.Attacking);
            repathTimer = 0f;
        }

        public void ClearTarget()
        {
            targetUnit = null;
            targetBuilding = null;
        }

        /// <summary>Bu birim verilen binaya saldırabilir mi? (Savunma kulesi kısıtı; diğer binalar serbest.)</summary>
        public bool CanAttackBuilding(Building b)
        {
            return CanUnitAttackBuilding(unit, b);
        }

        public static bool CanUnitAttackBuilding(Unit attacker, Building b)
        {
            if (b == null || b.Data == null) return true;
            UnitType attackerType = attacker != null && attacker.Data != null ? attacker.Data.unitType : UnitType.None;
            return DefenseTowerRules.CanUnitAttackBuilding(attackerType, b.Data.buildingType);
        }

        /// <summary>Sci-Fi tankı mı? (Saldırısı bekleme süreli roket atışıdır.)</summary>
        private bool IsRocketTank => unit != null && DefenseTowerRules.IsRocketTank(unit.Data);

        private float GetAttackRange()
        {
            if (IsRocketTank) return DefenseTowerRules.TankRocketRange;
            return unit.Data != null ? Mathf.Max(1.0f, unit.Data.attackRange) : 1.2f;
        }

        private float GetAttackCooldown()
        {
            if (IsRocketTank) return DefenseTowerRules.TankRocketCooldown;
            return unit.Data != null ? Mathf.Max(0.25f, unit.Data.attackCooldown) : 1.0f;
        }

        private bool HasValidVisibleTarget()
        {
            if (targetUnit != null)
            {
                if (!targetUnit.IsAlive || targetUnit.OwnerId == unit.OwnerId)
                    return false;
                // Hedef bir binanın içine girdi (madendeki işçi): saldırı bırakılır
                if (targetUnit.IsHiddenInBuilding)
                    return false;
                // Hedef SALDIRANIN takımına görünür olmalı (VsAI'da bot kendi ızgarasına bakar; çok oyunculuda yerel ızgara)
                if (VisibilityService.Instance != null && !VisibilityService.Instance.IsCellVisible(unit.OwnerId, targetUnit.GridCell))
                    return false;
                return true;
            }

            if (targetBuilding != null)
            {
                if (!targetBuilding.IsAlive || targetBuilding.OwnerId == unit.OwnerId)
                    return false;
                if (!CanAttackBuilding(targetBuilding))
                    return false;
                if (VisibilityService.Instance != null && !VisibilityService.Instance.IsBuildingFootprintVisible(unit.OwnerId, targetBuilding))
                    return false;
                return true;
            }

            return false;
        }

        private void TickCombatEngagement()
        {
            Vector2 targetPos = GetTargetClosestWorldPosition();
            float dist = Vector2.Distance(transform.position, targetPos);
            float range = GetAttackRange();

            // Yakın dövüş birimleri için collider yarıçap payı ekle
            float effectiveRange = range + 0.35f;

            if (dist <= effectiveRange)
            {
                if (movement.IsMoving)
                {
                    movement.StopMoving(setIdleState: false);
                }

                // Hedefe doğru yüzünü dön (FlipX veya RotateToMovement moduna göre)
                Vector2 dirToTarget = targetPos - (Vector2)transform.position;
                if (movement != null && dirToTarget.sqrMagnitude > 0.0025f)
                {
                    movement.FaceTowards(dirToTarget);
                }

                // Tank namlusu hedefe dönmeden roket ateşlemez (bekleme süresi de dolmuş olmalı)
                bool aimed = !IsRocketTank || movement == null || movement.IsFacingWithin(dirToTarget, RocketAimToleranceDegrees);

                if (attackCooldownTimer <= 0f && aimed)
                {
                    attackCooldownTimer = GetAttackCooldown();
                    PerformAttack(targetPos);
                }
            }
            else
            {
                repathTimer -= Time.deltaTime;
                if (repathTimer <= 0f || !movement.IsMoving)
                {
                    repathTimer = 0.4f;
                    if (targetBuilding != null && GridManager.Instance != null)
                    {
                        Vector2Int standCell = GridManager.Instance.GetNearestWalkableAroundFootprint(
                            targetBuilding.BottomLeftCell, targetBuilding.Footprint, unit.GridCell);
                        movement.MoveToCell(standCell, changeUnitStateToMoving: false, reserveCell: true);
                    }
                    else
                    {
                        movement.MoveToWorldPosition(targetPos, changeUnitStateToMoving: false, reserveCell: false);
                    }
                }
            }
        }

        private void PerformAttack(Vector2 targetWorldPos)
        {
            UnitType defenderType = (targetUnit != null && targetUnit.Data != null)
                ? targetUnit.Data.unitType
                : UnitType.None;

            // Saldıranın sahibi (bu client) kendi silah kademesini uygular; zırh hedefin sahibinde uygulanır
            float weaponMultiplier = ResearchManager.Instance != null
                ? ResearchManager.Instance.GetDamageMultiplier(unit.OwnerId, unit.Data)
                : 1f;

            int finalDamage = CalculateFinalDamage(unit.Data, defenderType, weaponMultiplier);

            Unit hitUnit = targetUnit;
            Building hitBuilding = targetBuilding;

            // Sci-Fi tankı: ince roket (hasar roket hedefe ulaşınca, rakip client roketi RPC ile görür)
            if (IsRocketTank)
            {
                int rocketDamage = Mathf.Max(1, Mathf.RoundToInt(finalDamage * DefenseTowerRules.TankRocketDamageMultiplier));
                Vector2 muzzle = GetRocketMuzzlePosition(targetWorldPos);
                ProjectilePool.Launch(ProjectileKind.TankRocket, muzzle, targetWorldPos,
                    hitUnit != null ? hitUnit.transform : null,
                    () => ApplyDamage(hitUnit, hitBuilding, rocketDamage));

                if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.ViewID != 0)
                {
                    int targetViewId = hitUnit != null && hitUnit.photonView != null ? hitUnit.photonView.ViewID : 0;
                    photonView.RPC(nameof(RPC_PlayTankRocket), RpcTarget.Others, targetViewId, targetWorldPos);
                }
                return;
            }

            // Okçu: hazır ok (Sci-Fi Sniper'da enerji mermisi) prefab'ı havuzdan fırlatılır
            // (yerel görsel; hasar mermi hedefe ulaşınca - Kural 4)
            if (unit.Data != null && unit.Data.unitType == UnitType.Archer)
            {
                Vector2 from = (Vector2)transform.position + new Vector2(0f, 0.3f);
                ProjectileKind kind = GameModeController.CurrentModeType == GameMode.SciFi ? ProjectileKind.Bolt : ProjectileKind.Arrow;
                ProjectilePool.Launch(kind, from, targetWorldPos,
                    hitUnit != null ? hitUnit.transform : null,
                    () => ApplyDamage(hitUnit, hitBuilding, finalDamage));
                return;
            }

            // Yakın dövüş: hasar anında uygulanır
            ApplyDamage(hitUnit, hitBuilding, finalDamage);
        }

        /// <summary>Kural 4: Hasar isteğini hedefin sahibine RPC ile yollar (hedef bu arada öldüyse / gizlendiyse yollanmaz).</summary>
        private static void ApplyDamage(Unit hitUnit, Building hitBuilding, int damage)
        {
            if (hitUnit != null)
            {
                if (hitUnit.IsAlive && !hitUnit.IsHiddenInBuilding)
                {
                    hitUnit.RequestDamageFromAttacker(damage);
                }
            }
            else if (hitBuilding != null && hitBuilding.IsAlive)
            {
                hitBuilding.RequestDamageFromAttacker(damage);
            }
        }

        /// <summary>Roketin çıktığı nokta: tankın baktığı yönde, gövdenin önü.</summary>
        private Vector2 GetRocketMuzzlePosition(Vector2 targetWorldPos)
        {
            Vector2 pos = transform.position;
            Vector2 dir = targetWorldPos - pos;
            if (dir.sqrMagnitude < 0.0001f && movement != null) dir = movement.GetFacingDirection();
            return pos + (dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector2.right) * 0.45f;
        }

        /// <summary>
        /// [PunRPC] Tankın sahibi roket ateşlediğinde diğer client'larda (RpcTarget.Others) çalışır:
        /// tank hedefe döner ve yalnızca görsel roket uçar (hasar sahibin client'ında uygulanır).
        /// </summary>
        [PunRPC]
        private void RPC_PlayTankRocket(int targetViewId, Vector2 targetWorldPos)
        {
            if (unit == null || !unit.IsAlive) return;

            Vector2 dir = targetWorldPos - (Vector2)transform.position;
            if (movement != null && dir.sqrMagnitude > 0.0025f)
            {
                movement.FaceTowards(dir);
            }

            // Sisin içindeki tankın roketi gösterilmez (yerini ele vermesin)
            if (!unit.IsVisibleInFog) return;

            Transform homing = null;
            if (targetViewId != 0)
            {
                PhotonView pv = PhotonView.Find(targetViewId);
                if (pv != null) homing = pv.transform;
            }

            ProjectilePool.Launch(ProjectileKind.TankRocket, GetRocketMuzzlePosition(targetWorldPos), targetWorldPos, homing, null);
        }

        /// <summary>
        /// Hasar hesaplama metodu:
        /// - Temel hasar (UnitData.attackDamage × oyun modu saldırı çarpanı; Sci-Fi birimleri daha güçlü)
        /// - Counter çarpanı (2x: Spearman > Cavalry, Cavalry > Archer, Archer > Spearman)
        /// - Silah kademesi çarpanı (UpgradeCatalog; Worker hariç askeri birimler)
        /// Zırh azaltması hedefin sahibinde (Unit.RPC_RequestDamageOnOwner) uygulanır.
        /// </summary>
        public static int CalculateFinalDamage(UnitData attackerData, UnitType defenderUnitType, float weaponMultiplier)
        {
            if (attackerData == null)
                return 1;

            return CalculateFinalDamagePure(
                attackerData.unitType,
                UnitStatScaling.GetBaseDamage(attackerData),
                attackerData.hasCounterBonus,
                attackerData.strongAgainst,
                attackerData.counterMultiplier,
                defenderUnitType,
                weaponMultiplier);
        }

        public static int CalculateFinalDamagePure(
            UnitType attackerType,
            float baseDamage,
            bool hasCounterBonus,
            UnitType strongAgainst,
            float counterMultiplier,
            UnitType defenderUnitType,
            float weaponMultiplier = 1f)
        {
            float dmg = baseDamage;

            // 1. Counter (Anti-birim) çarpanı (2x)
            if (defenderUnitType != UnitType.None)
            {
                bool isCounter = (hasCounterBonus && strongAgainst == defenderUnitType) ||
                                 (attackerType == UnitType.Spearman && defenderUnitType == UnitType.Cavalry) ||
                                 (attackerType == UnitType.Cavalry && defenderUnitType == UnitType.Archer) ||
                                 (attackerType == UnitType.Archer && defenderUnitType == UnitType.Spearman);

                if (isCounter)
                {
                    float mult = counterMultiplier > 1f ? counterMultiplier : 2.0f;
                    dmg *= mult;
                }
            }

            // 2. Silah kademesi (Wood/Copper/Iron/Gold veya Platinum/Meteorite/Obsidian/Titanium) — Worker hariç
            if (UpgradeCatalog.AppliesTo(attackerType) && weaponMultiplier > 0f)
            {
                dmg *= weaponMultiplier;
            }

            return Mathf.Max(1, Mathf.RoundToInt(dmg));
        }

        /// <summary>
        /// Kural 9 & FAZ 5: VisibilityService üzerinden yalnızca GÖRÜNÜR düşmanları sorgulayarak
        /// görüş alanı içindeki en yakın düşmanı otomatik hedefler.
        /// </summary>
        private void TryAutoAcquireNearestVisibleEnemy()
        {
            if (VisibilityService.Instance == null || unit == null)
                return;

            // İşçiler (Worker) otomatik saldırıya geçmesin, yalnızca oyuncu sağ tıkladığında saldırsın
            if (unit.Data != null && unit.Data.unitType == UnitType.Worker)
                return;

            float maxAcquireDist = unit.Data != null ? Mathf.Max(5f, unit.Data.visionRadius) : 7f;
            float bestDistSq = maxAcquireDist * maxAcquireDist;

            Unit nearestEnemyUnit = null;
            List<Unit> visibleEnemies = VisibilityService.Instance.GetVisibleEnemyUnits(unit.OwnerId);
            for (int i = 0; i < visibleEnemies.Count; i++)
            {
                Unit enemy = visibleEnemies[i];
                if (enemy == null || !enemy.IsAlive) continue;

                float dSq = ((Vector2)enemy.transform.position - (Vector2)transform.position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearestEnemyUnit = enemy;
                }
            }

            if (nearestEnemyUnit != null)
            {
                SetAttackTarget(nearestEnemyUnit);
                return;
            }

            Building nearestEnemyBuilding = null;
            List<Building> visibleBuildings = VisibilityService.Instance.GetVisibleEnemyBuildings(unit.OwnerId);
            for (int i = 0; i < visibleBuildings.Count; i++)
            {
                Building b = visibleBuildings[i];
                if (b == null || !b.IsAlive) continue;
                // Saldıramayacağı savunma kulesini hedef almaz (Medieval: yalnızca Archer, Sci-Fi: yalnızca Tank)
                if (!CanAttackBuilding(b)) continue;

                float dSq = ((Vector2)b.transform.position - (Vector2)transform.position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearestEnemyBuilding = b;
                }
            }

            if (nearestEnemyBuilding != null)
            {
                SetAttackTarget(nearestEnemyBuilding);
            }
        }

        private Vector2 GetTargetClosestWorldPosition()
        {
            if (targetUnit != null)
                return targetUnit.transform.position;

            if (targetBuilding != null)
            {
                Vector2 center = targetBuilding.transform.position;
                Vector2 halfSize = new Vector2(targetBuilding.Footprint.x * 0.5f, targetBuilding.Footprint.y * 0.5f);
                Vector2 myPos = transform.position;
                return new Vector2(
                    Mathf.Clamp(myPos.x, center.x - halfSize.x, center.x + halfSize.x),
                    Mathf.Clamp(myPos.y, center.y - halfSize.y, center.y + halfSize.y));
            }

            return transform.position;
        }
    }
}
