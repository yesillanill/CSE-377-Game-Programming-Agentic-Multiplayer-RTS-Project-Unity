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
    /// otomatik hedef bulma (auto-acquire - yalnızca görünür düşmanlar) ve okçu mermi çizgisi
    /// görselini yöneten sınıf (FAZ 5, Kural 4 & Kural 9).
    /// </summary>
    [RequireComponent(typeof(Unit))]
    [RequireComponent(typeof(UnitMovement))]
    public class UnitCombat : MonoBehaviourPun
    {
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
            if (unit == null || !unit.IsAlive || !unit.IsMine)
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
            if (unit == null || !unit.IsMine || target == null || !target.IsAlive)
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

        private bool HasValidVisibleTarget()
        {
            if (targetUnit != null)
            {
                if (!targetUnit.IsAlive || targetUnit.OwnerId == unit.OwnerId)
                    return false;
                // Hedef bir binanın içine girdi (madendeki işçi): saldırı bırakılır
                if (targetUnit.IsHiddenInBuilding)
                    return false;
                if (VisibilityService.Instance != null && !VisibilityService.Instance.IsCellVisible(targetUnit.GridCell))
                    return false;
                return true;
            }

            if (targetBuilding != null)
            {
                if (!targetBuilding.IsAlive || targetBuilding.OwnerId == unit.OwnerId)
                    return false;
                if (VisibilityService.Instance != null && !VisibilityService.Instance.IsBuildingFootprintVisible(targetBuilding))
                    return false;
                return true;
            }

            return false;
        }

        private void TickCombatEngagement()
        {
            Vector2 targetPos = GetTargetClosestWorldPosition();
            float dist = Vector2.Distance(transform.position, targetPos);
            float range = unit.Data != null ? Mathf.Max(1.0f, unit.Data.attackRange) : 1.2f;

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

                if (attackCooldownTimer <= 0f)
                {
                    float cooldown = unit.Data != null ? Mathf.Max(0.25f, unit.Data.attackCooldown) : 1.0f;
                    attackCooldownTimer = cooldown;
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

            // Okçu ise yerel mermi/çizgi görsel efekti oluştur (senkron gerekmez - FAZ 5)
            if (unit.Data != null && unit.Data.unitType == UnitType.Archer)
            {
                SpawnProjectileLineEffect(transform.position, targetWorldPos);
            }

            // Kural 4: Hasar isteğini hedefin sahibine RPC ile yolla
            if (targetUnit != null && targetUnit.IsAlive)
            {
                targetUnit.RequestDamageFromAttacker(finalDamage);
            }
            else if (targetBuilding != null && targetBuilding.IsAlive)
            {
                targetBuilding.RequestDamageFromAttacker(finalDamage);
            }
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

        private static Material sharedArrowMaterial;

        private static Material GetSharedArrowMaterial()
        {
            if (sharedArrowMaterial == null)
            {
                Shader spriteShader = Shader.Find("Sprites/Default");
                if (spriteShader != null)
                {
                    sharedArrowMaterial = new Material(spriteShader) { name = "ArcherArrowEffect (Shared)" };
                }
            }
            return sharedArrowMaterial;
        }

        private void SpawnProjectileLineEffect(Vector2 from, Vector2 to)
        {
            GameObject lineGo = new GameObject("ArcherArrowEffect");
            LineRenderer lr = lineGo.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.SetPosition(0, new Vector3(from.x, from.y + 0.3f, 0f));
            lr.SetPosition(1, new Vector3(to.x, to.y + 0.2f, 0f));
            lr.startWidth = 0.08f;
            lr.endWidth = 0.03f;
            lr.sortingLayerName = "UI-World";
            lr.sortingOrder = 25;

            // Her atışta yeni Material oluşturmak (ve hiç yok etmemek) bellek sızıntısıydı; tek paylaşılan materyal kullanılır
            Material arrowMaterial = GetSharedArrowMaterial();
            if (arrowMaterial != null)
            {
                lr.sharedMaterial = arrowMaterial;
            }
            lr.startColor = new Color(1f, 0.92f, 0.45f, 1f);
            lr.endColor = new Color(1f, 0.65f, 0.2f, 0.9f);

            Destroy(lineGo, 0.15f);
        }
    }
}
