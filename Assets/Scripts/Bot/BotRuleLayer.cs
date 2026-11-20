using System.Collections.Generic;
using RTS.AI;
using RTS.Buildings;
using RTS.Core;
using RTS.Disasters;
using RTS.Farming;
using RTS.Fog;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Bot
{
    /// <summary>
    /// VsAI botunun kural katmanı (BotController her 0.5 sn'de Tick çağırır). Harmanlanmış ve süzülmüş kararı SOMUT,
    /// DETERMİNİSTİK komutlara çevirir. Her komut <c>GameCommands.ActAs(botTeam)</c> kapsamında verilir →
    /// GameActionValidator → GameCommands (insanla AYNI yol, aynı maliyet ve yerleşim kuralları; hile yok).
    ///  - Ekonomi: boştaki işçi kalmaz; işçiler toplama / tarla / maden / inşaat arasında dengelenir (economy_focus).
    ///  - Tarla: yemek açığında üssün yanına tarla bloğu; ekim / hasat / yeniden ekim WorkerGatherer'ın tarla mekaniğiyle.
    ///  - Maden: altın açığında botun KEŞFETTİĞİ boş zemine maden kurulur ve bir işçi atanır.
    ///  - Kule: tehdit yönünde (son saldırı / görülen düşman) veya maden / tarla yanına; bitince uygun asker görevlendirilir.
    ///  - Duvar: BotWallPlanner (kapılı yay, pathfinding doğrulamalı, kaynak yolları açık) — yalnızca ekonomi yeterliyken.
    ///  - Saldırı: güç karşılaştırması (BotPolicy.ShouldAttack); düşman gücü bilinmiyorsa yalnızca hızlı bir birimle keşif.
    ///  - Felaket: yangında işçiler oyun mekaniğiyle söndürmeye koşar; bot, yanan binaya en az bir işçi gittiğini garanti eder,
    ///    yanıp yıkılan binayı yeniden kurar (heuristic: BUILDING_LOST), salgın kayıplarını yeniden üretimle telafi eder.
    /// </summary>
    public class BotRuleLayer
    {
        private readonly int team;
        private readonly BotWorldScanner scanner;
        private readonly Dictionary<Unit, int> lastHealth = new Dictionary<Unit, int>();
        private float nextAttackOrderTime, nextBuildTime, nextResearchTime, nextScoutTime, nextFarmTime;
        private Unit scout;
        private readonly Queue<Vector2Int> pendingWallCells = new Queue<Vector2Int>();
        private int defenseSpent, totalSpent;

        /// <summary>Bu döngüde uygulanan komutlar ve validator retleri (BotDecisionLog için; okununca temizlenir).</summary>
        public readonly List<string> AppliedCommands = new List<string>();
        public readonly List<string> Rejections = new List<string>();

        public BotConfig Config = new BotConfig();
        /// <summary>Laya'nın build_next olasılıkları (BotBuildPlanner harmanı için; yoksa null → yalnızca heuristic).</summary>
        public Dictionary<string, float> LayaBuildOptions;
        public float LayaWeight;

        public BotRuleLayer(int team, BotWorldScanner scanner)
        {
            this.team = team;
            this.scanner = scanner;
        }

        public void Tick(BotDecision decision, BotWorldView view)
        {
            if (GameCommands.CommandsLocked) return;
            using (GameCommands.ActAs(team))
            {
                List<Unit> units = OwnUnits();
                Building tc = FindOwnBuilding(BuildingType.TownCenter, constructedOnly: true);

                RespondToAttacks(units);
                RespondToFire(units);
                StaffMinesAndTowers(view);
                AssignIdleWorkers(units, view, decision);
                QueueTraining(decision, view);
                BuildWallSegments(units);
                ConsiderBuilding(decision, view, units, tc);
                ConsiderMaintenance(decision);
                ConsiderResearch(decision, view);
                DirectArmy(decision, view, units, tc);
            }
        }

        // ------------------------------------------------------------------------------------------ yardımcılar
        private List<Unit> OwnUnits()
        {
            List<Unit> list = new List<Unit>();
            foreach (Unit u in Unit.GetUnitsByOwner(team))
                // Sağlık merkezinde / merkeze giden yaralı birimlere emir verilmez (iyileşme yolculuğu bozulmasın)
                if (u != null && u.IsAlive && u.Data != null && !u.IsHiddenInBuilding && !UnitHealSeeker.IsUnitBusyHealing(u)) list.Add(u);
            return list;
        }

        private static bool IsWorker(Unit u) => u.Data.unitType == UnitType.Worker || u.Data.canGatherAndBuild;

        private Building FindOwnBuilding(BuildingType type, bool constructedOnly)
        {
            foreach (Building b in Building.GetBuildingsByOwner(team))
                if (b != null && b.IsAlive && b.Data != null && b.Data.buildingType == type && (!constructedOnly || b.IsConstructed)) return b;
            return null;
        }

        private void Track(ValidationResult r, string what)
        {
            if (r.Ok) AppliedCommands.Add(what);
            else Rejections.Add(what + ": " + r.Reason);
        }

        private static (int w, int f, int g) CostOf(BuildingType t)
        {
            BuildingData d = ResourceManager.Instance != null ? ResourceManager.Instance.GetBuildingData(t) : null;
            return d != null ? (d.woodCost, d.foodCost, d.goldCost) : (0, 0, 0);
        }

        /// <summary>Takımın sis ızgarasına göre hücre keşfedilmiş mi (bot yalnızca kendi keşfettiğini kullanır).</summary>
        private bool Explored(Vector2Int c) =>
            VisibilityService.Instance == null || VisibilityService.Instance.GetCellFogState(team, c) != FogState.Hidden;

        // ------------------------------------------------------------------------------------------ 1) saldırıya karşılık
        private void RespondToAttacks(List<Unit> units)
        {
            VisibilityService vis = VisibilityService.Instance;
            foreach (Unit u in units)
            {
                bool damaged = lastHealth.TryGetValue(u, out int prev) && u.CurrentHealth < prev;
                lastHealth[u] = u.CurrentHealth;
                if (!damaged || vis == null) continue;
                if (DisasterManager.Instance != null && DisasterManager.Instance.IsPlagueActiveFor(team) && u.CurrentHealth <= 0) continue;

                scanner.RecordEvent("UNDER_ATTACK", u.GridCell);
                Unit attacker = NearestVisibleEnemy(u.transform.position, 8f);
                if (attacker == null) continue;
                List<Unit> defenders = new List<Unit>();
                foreach (Unit d in units)
                {
                    if (IsWorker(d) || d.State == UnitState.Attacking || d.State == UnitState.Garrisoned || d.State == UnitState.Healing) continue;
                    if (((Vector2)d.transform.position - (Vector2)u.transform.position).sqrMagnitude <= 12f * 12f) defenders.Add(d);
                }
                if (defenders.Count > 0) Track(GameCommands.RequestAttack(defenders, attacker), $"RETALIATE {defenders.Count}->{attacker.Data?.unitType}");
            }
            List<Unit> dead = null;
            foreach (Unit k in lastHealth.Keys) if (k == null || !k.IsAlive) (dead ??= new List<Unit>()).Add(k);
            if (dead != null) foreach (Unit k in dead) { if (k != null) scanner.RecordEvent("UNIT_LOST", k.GridCell); lastHealth.Remove(k); }
        }

        private Unit NearestVisibleEnemy(Vector2 from, float maxDist)
        {
            if (VisibilityService.Instance == null) return null;
            Unit best = null;
            float bestSq = maxDist * maxDist;
            foreach (Unit e in VisibilityService.Instance.GetVisibleEnemyUnits(team))
            {
                if (e == null || !e.IsAlive) continue;
                float sq = ((Vector2)e.transform.position - from).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = e; }
            }
            return best;
        }

        // ------------------------------------------------------------------------------------------ 2) felaket tepkisi
        /// <summary>
        /// Yangın: oyun mekaniği takımın işçilerini otomatik olarak yanan binalara dağıtır. Bot, aynı anda birden fazla bina
        /// yanarken başına hiçbir işçi gitmeyen HER yanan bina için (ör. işçiler madendeydi) en yakın, başka bir yangınla
        /// uğraşmayan işçiyi gönderir; o yoksa en kalabalık yangından bir işçi alır. Hasar sonradan tamirle giderilir
        /// (maintenance kararı); yıkılan bina BUILDING_LOST olayıyla heuristic'te yeniden inşa önceliği alır.
        /// </summary>
        public bool RespondToFire(List<Unit> units)
        {
            List<Building> burning = DisasterManager.Instance != null
                ? DisasterManager.Instance.GetBurningBuildings(team)
                : new List<Building>();
            if (burning.Count == 0) return false;

            Dictionary<Building, int> crews = new Dictionary<Building, int>();
            foreach (Unit u in units)
            {
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                Building t = wg != null ? wg.FirefightingTarget : null;
                if (t != null) crews[t] = (crews.TryGetValue(t, out int n) ? n : 0) + 1;
            }

            bool sent = false;
            foreach (Building fire in burning)
            {
                if (fire == null || !fire.IsAlive || crews.ContainsKey(fire)) continue; // en az bir işçi söndürüyor

                Unit best = null;
                float bestSq = float.MaxValue;
                bool bestIsFree = false;
                foreach (Unit u in units)
                {
                    if (!IsWorker(u)) continue;
                    WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                    if (wg == null) continue;
                    Building current = wg.FirefightingTarget;
                    bool free = current == null;
                    // Başka bir yangından ancak o yangında birden fazla işçi varsa işçi alınır
                    if (!free && (!crews.TryGetValue(current, out int c) || c < 2)) continue;
                    float sq = ((Vector2)u.transform.position - (Vector2)fire.transform.position).sqrMagnitude;
                    if ((free && !bestIsFree) || ((free == bestIsFree) && sq < bestSq))
                    {
                        bestSq = sq; best = u; bestIsFree = free;
                    }
                }
                if (best == null) continue;

                WorkerGatherer g = best.GetComponent<WorkerGatherer>();
                Building previous = g.FirefightingTarget;
                if (previous != null) crews[previous]--;
                g.StartFirefighting(fire);
                crews[fire] = 1;
                AppliedCommands.Add($"EXTINGUISH {fire.Data?.buildingType}");
                sent = true;
            }
            return sent;
        }

        // ------------------------------------------------------------------------------------------ 3) ekonomi
        private void StaffMinesAndTowers(BotWorldView view)
        {
            foreach (Building b in Building.GetBuildingsByOwner(team))
            {
                if (b == null || !b.IsAlive || !b.IsConstructed || b.Data == null) continue;
                if (b.Data.buildingType == BuildingType.Mine)
                {
                    Mine m = b.GetComponent<Mine>();
                    if (m != null && !m.HasWorker && view.Workers >= 4)
                        Track(GameCommands.RequestAssignWorkerToMine(m), "MINE_WORKER");
                }
                else if (b.Data.buildingType == BuildingType.DefenseTower)
                {
                    DefenseTower t = b.GetComponent<DefenseTower>();
                    if (t != null && !t.HasSoldier && t.FindBestSoldierToAssign() != null)
                        Track(GameCommands.RequestAssignSoldierToTower(t), "TOWER_SOLDIER");
                }
            }
        }

        private void AssignIdleWorkers(List<Unit> units, BotWorldView view, BotDecision d)
        {
            FarmManager farms = FarmManager.Instance;
            foreach (Unit u in units)
            {
                if (!IsWorker(u) || u.State != UnitState.Idle) continue;
                // Yaralı işçi (kabul eden bir sağlık merkezi varsa) iyileşmeye gidecek: 0.5 sn'lik turda yeniden işe verilmez
                if (UnitHealSeeker.WantsToHeal(u)) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg == null || wg.IsFirefighting) continue;

                // Önce tarla işi (ekim / hasat / yeniden ekim): yemek odağında veya tarlada iş bekliyorsa
                if (farms != null && (d.EconomyFocus == "food" || view.Food < 150))
                {
                    FarmPlot plot = farms.FindFarmJob(team, u.transform.position, 25f, wg);
                    if (plot != null)
                    {
                        Track(GameCommands.RequestFarmWork(new List<Unit> { u }, plot), "FARM_WORK");
                        continue;
                    }
                }

                ResourceType wanted = FocusToResource(d.EconomyFocus, view);
                ResourceNode node = FindExploredNode(wanted, u.transform.position) ?? FindAnyExploredNode(u.transform.position);
                if (node == null) continue;
                Track(GameCommands.RequestGather(new List<Unit> { u }, node), $"GATHER {node.ResourceType}");
                if (node.ResourceType == ResourceType.Wood) view.Wood += 60;
                else if (node.ResourceType == ResourceType.Food) view.Food += 60;
                else view.Gold += 60;
            }
        }

        /// <summary>economy_focus kararı → toplanacak kaynak (stok açığı yine öncelikli).</summary>
        public static ResourceType FocusToResource(string focus, BotWorldView v)
        {
            if (focus == "wood") return ResourceType.Wood;
            if (focus == "gold") return ResourceType.Gold;
            if (focus == "food") return ResourceType.Food;
            return NeededResource(v);
        }

        /// <summary>En az stoklu kaynak (altın daha az ağırlıklı).</summary>
        public static ResourceType NeededResource(BotWorldView v)
        {
            float wood = v.Wood, food = v.Food, gold = v.Gold * 1.6f;
            if (food <= wood && food <= gold) return ResourceType.Food;
            if (wood <= gold) return ResourceType.Wood;
            return ResourceType.Gold;
        }

        /// <summary>Botun KENDİ ızgarasında keşfedilmiş (Explored/Visible), tükenmemiş en yakın kaynak.</summary>
        private ResourceNode FindExploredNode(ResourceType type, Vector2 near)
        {
            if (ResourceSpawner.Instance == null || ResourceSpawner.Instance.ActiveNodes == null) return null;
            ResourceNode best = null;
            float bestSq = float.MaxValue;
            foreach (KeyValuePair<int, ResourceNode> kv in ResourceSpawner.Instance.ActiveNodes)
            {
                ResourceNode n = kv.Value;
                if (n == null || n.IsDepleted || n.ResourceType != type || !Explored(n.GridCell)) continue;
                float sq = ((Vector2)n.transform.position - near).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = n; }
            }
            return best;
        }

        private ResourceNode FindAnyExploredNode(Vector2 near)
        {
            ResourceNode best = null;
            float bestSq = float.MaxValue;
            foreach (ResourceType t in new[] { ResourceType.Food, ResourceType.Wood, ResourceType.Gold })
            {
                ResourceNode n = FindExploredNode(t, near);
                if (n == null) continue;
                float sq = ((Vector2)n.transform.position - near).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = n; }
            }
            return best;
        }

        // ------------------------------------------------------------------------------------------ 4) eğitim
        private void QueueTraining(BotDecision d, BotWorldView view)
        {
            if (view.Population + view.QueuedPopulation >= view.PopulationCap) return;
            bool needGarrison = NeedsGarrisonSoldier();
            foreach (Building b in Building.GetBuildingsByOwner(team))
            {
                if (b == null || !b.IsAlive || !b.IsConstructed || b.Data == null || b.TrainingQueue.Count > 0) continue;
                UnitType? type = null;
                switch (b.Data.buildingType)
                {
                    case BuildingType.TownCenter:
                        if (view.Workers < 6 || (d.NextUnit == "worker" && view.Workers < 18) || (d.Strategy == "economy" && view.Workers < 18))
                            type = UnitType.Worker;
                        break;
                    case BuildingType.Barracks:
                        if (needGarrison) type = DefenseTowerRules.CanGarrison(UnitType.Archer) ? UnitType.Archer : UnitType.Spearman;
                        else if (view.Workers >= 6)
                            type = d.NextUnit == "archer" ? UnitType.Archer : d.NextUnit == "spearman" ? UnitType.Spearman
                                : (view.Spearmen <= view.Archers ? UnitType.Spearman : UnitType.Archer);
                        break;
                    case BuildingType.Stable:
                        if (d.NextUnit == "cavalry" || d.Strategy == "attack") type = UnitType.Cavalry;
                        break;
                }
                if (type == null) continue;
                // Kaynak yetmiyorsa komut hiç verilmez: validator zaten reddederdi, ama her 0.5 sn'lik turda tekrarlanan
                // retler bot günlüğünü ve "validator reddi" metriğini anlamsız kayıtlarla dolduruyordu
                if (!CanAffordUnit(type.Value)) continue;
                ValidationResult r = GameCommands.RequestTrainUnit(b, type.Value, 1);
                Track(r, $"TRAIN {type.Value}@{b.Data.buildingType}");
                if (r.Ok) view.QueuedPopulation++;
            }
        }

        /// <summary>Botun GÜNCEL takım ekonomisi bu birimin maliyetini karşılıyor mu (view tahmini değil, gerçek stok).</summary>
        private bool CanAffordUnit(UnitType type)
        {
            ResourceManager rm = ResourceManager.Instance;
            UnitData data = rm != null ? rm.GetUnitData(type) : null;
            if (rm == null || data == null) return true; // bilinmiyorsa karar validator'ındır
            return rm.ForTeam(team).CanAfford(data.woodCost, data.foodCost, data.goldCost);
        }

        private bool NeedsGarrisonSoldier()
        {
            foreach (Building b in Building.GetBuildingsByOwner(team))
            {
                if (b == null || !b.IsConstructed || b.Data == null || b.Data.buildingType != BuildingType.DefenseTower) continue;
                DefenseTower t = b.GetComponent<DefenseTower>();
                if (t != null && !t.HasSoldier && t.FindBestSoldierToAssign() == null) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------ 5) inşa (BotBuildPlanner)
        // ------------------------------------------------------------------------------------------ bakım (tamir / yıkım)
        /// <summary>
        /// Karar "repair" ise canı %60'ın altındaki en hasarlı binayı, "demolish" ise canı %25'in altındaki (Town Center
        /// olmayan) en hasarlı binayı oyuncuyla aynı yoldan (GameCommands.RequestRepair / RequestDemolish) bir işçiye verir.
        /// Aynı anda en fazla bir bakım işi yürütülür; doğrulama ve ödeme GameCommands'ta yapılır.
        /// </summary>
        private void ConsiderMaintenance(BotDecision d)
        {
            if (d == null || d.Maintenance == "none" || string.IsNullOrEmpty(d.Maintenance)) return;
            bool repair = d.Maintenance == "repair";
            int threshold = repair ? BotPolicy.RepairBelowPercent : BotPolicy.CriticalBelowPercent;

            Building best = null;
            float bestRatio = float.MaxValue;
            foreach (Building b in Building.GetBuildingsByOwner(team))
            {
                if (b == null || !b.IsAlive || b.Data == null) continue;
                if (b.HasMaintenanceJob) return; // bir iş zaten sürüyor
                if (!b.IsConstructed || b.IsOnFire || !b.IsDamaged) continue;
                if ((long)b.CurrentHealth * 100L >= (long)b.MaxHealth * threshold) continue;
                if (!repair && (!BuildingMaintenanceRules.CanDemolishType(b.Data.buildingType) || b.TrainingQueue.Count > 0)) continue;
                float ratio = b.CurrentHealth / (float)Mathf.Max(1, b.MaxHealth);
                if (ratio < bestRatio) { bestRatio = ratio; best = b; }
            }
            if (best == null) return;

            ValidationResult r = repair ? GameCommands.RequestRepair(best) : GameCommands.RequestDemolish(best);
            Track(r, (repair ? "repair " : "demolish ") + best.Data.buildingType);
        }

        private void ConsiderBuilding(BotDecision d, BotWorldView view, List<Unit> units, Building tc)
        {
            if (tc == null || Time.timeSinceLevelLoad < nextBuildTime) return;

            string choice = BotBuildPlanner.Plan(view, Config, LayaBuildOptions, LayaWeight, defenseSpent, totalSpent);
            if (choice == "none" && d.Strategy == "tech" && !view.HasBlacksmith && !view.BlacksmithPending && view.HasBarracks)
                choice = "blacksmith";
            if (choice == "none") return;

            Vector2Int center = tc.BottomLeftCell + tc.Footprint / 2;
            switch (choice)
            {
                case "farm": PlaceFarms(center, 4); return;
                case "wall": PlanWall(center, units); return;
            }

            BuildingType type = choice == "house" ? BuildingType.House : choice == "mine" ? BuildingType.Mine
                : choice == "barracks" ? BuildingType.Barracks : choice == "stable" ? BuildingType.Stable
                : choice == "tower" ? BuildingType.DefenseTower : choice == "health_center" ? BuildingType.HealthCenter
                : BuildingType.Blacksmith;

            PlayerState state = ResourceManager.Instance != null ? ResourceManager.Instance.BuildPlayerState(team) : null;
            if (state == null || !state.KnownBuildings.TryGetValue(type, out BuildingSpec spec)) return;
            if (!GameActionValidator.ValidateBuildCost(state, type).Ok) return; // parası yoksa bekle

            Vector2Int anchor = center;
            if (type == BuildingType.DefenseTower) anchor = BotBuildPlanner.TowerAnchor(center, ThreatDirection(center), ProtectedEconomyCell(), 5);

            bool CanPlace(Vector2Int cell) =>
                GridManager.Instance != null && GridManager.Instance.IsAreaWalkable(cell - Vector2Int.one, spec.Footprint + new Vector2Int(2, 2)) &&
                !GameCommands.HasVisibleEnemyUnitInArea(cell, spec.Footprint, team) &&
                (FarmManager.Instance == null || !FarmManager.Instance.IsAnyPlotInArea(cell, spec.Footprint)) &&
                GameActionValidator.ValidateBuild(state, type, cell, team).Ok; // keşif: botun KENDİ ızgarası (BuildPlayerState)

            if (!BotBuildPlanner.FindSite(anchor, spec.Footprint, type == BuildingType.DefenseTower ? 0 : 3, 14, CanPlace, out Vector2Int origin))
            {
                nextBuildTime = Time.timeSinceLevelLoad + 5f;
                Rejections.Add($"BUILD {type}: no free site");
                return;
            }

            Unit builder = NearestBuilder(units, new Vector2(origin.x + spec.Footprint.x * 0.5f, origin.y + spec.Footprint.y * 0.5f));
            if (builder == null) return;
            ValidationResult r = GameCommands.RequestBuild(new List<Unit> { builder }, type, origin);
            Track(r, $"BUILD {type}@{origin.x},{origin.y}");
            if (r.Ok)
            {
                int cost = spec.WoodCost + spec.FoodCost + spec.GoldCost;
                totalSpent += cost;
                if (type == BuildingType.DefenseTower) defenseSpent += cost;
            }
            nextBuildTime = Time.timeSinceLevelLoad + (r.Ok ? 3f : 6f);
        }

        private Unit NearestBuilder(List<Unit> units, Vector2 site)
        {
            Unit builder = null;
            float bestSq = float.MaxValue;
            foreach (Unit u in units)
            {
                if (!IsWorker(u) || u.State == UnitState.Building || WorkerGatherer.IsUnitFirefighting(u)) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null && wg.IsMining) continue;
                float sq = ((Vector2)u.transform.position - site).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; builder = u; }
            }
            return builder;
        }

        /// <summary>Tehdit yönü: son saldırı → son görülen düşman → harita merkezi (botun bildikleri; gizli bilgi yok).</summary>
        private Vector2 ThreatDirection(Vector2Int center)
        {
            if (scanner.LastAttackCell.HasValue) return scanner.LastAttackCell.Value - center;
            if (scanner.LastSeenEnemyPosition.HasValue) return scanner.LastSeenEnemyPosition.Value - (Vector2)center;
            Vector2Int map = GridManager.Instance != null ? GridManager.Instance.MapSize : new Vector2Int(64, 64);
            return (Vector2)(map / 2 - center);
        }

        /// <summary>Korunacak ekonomi binası (önce maden, sonra tarla).</summary>
        private Vector2Int? ProtectedEconomyCell()
        {
            Building mine = FindOwnBuilding(BuildingType.Mine, true);
            if (mine != null) return mine.GridCell;
            if (FarmManager.Instance != null)
                foreach (KeyValuePair<Vector2Int, FarmPlot> kv in FarmManager.Instance.Plots)
                    if (kv.Value != null && kv.Value.OwnerId == team) return kv.Key;
            return null;
        }

        /// <summary>Üssün yanına (botun keşfettiği açık zemine) bitişik tarla bloğu kurar; işçiler tarlayı WorkerGatherer mekaniğiyle işler.</summary>
        private void PlaceFarms(Vector2Int center, int count)
        {
            if (FarmManager.Instance == null || Time.timeSinceLevelLoad < nextFarmTime) return;
            nextFarmTime = Time.timeSinceLevelLoad + 4f;
            int placed = 0;
            for (int radius = 4; radius <= 9 && placed < count; radius++)
            {
                for (int dx = -radius; dx <= radius && placed < count; dx++)
                {
                    for (int dy = -radius; dy <= radius && placed < count; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;
                        Vector2Int cell = new Vector2Int(center.x + dx, center.y + dy);
                        if (!FarmManager.Instance.CanPlaceFarmAt(team, cell, out _)) continue;
                        if (GameCommands.HasVisibleEnemyUnitInArea(cell, Vector2Int.one, team)) continue;
                        ValidationResult r = GameCommands.RequestPlaceFarm(cell, silent: true);
                        if (!r.Ok) { if (placed == 0) Rejections.Add("FARM: " + r.Reason); return; }
                        placed++;
                        totalSpent += FarmManager.PlotWoodCost;
                    }
                }
            }
            if (placed > 0) AppliedCommands.Add($"FARM x{placed}");
            nextBuildTime = Time.timeSinceLevelLoad + 3f;
        }

        /// <summary>Duvar hattını planlar (BotWallPlanner) ve segmentleri sıraya koyar; kaynak yolları açık kalır.</summary>
        private void PlanWall(Vector2Int center, List<Unit> units)
        {
            if (pendingWallCells.Count > 0 || GridManager.Instance == null) return;
            // İşçilerin kaynak yolları (TC → keşfedilmiş en yakın kaynaklar) duvar olmaz
            HashSet<Vector2Int> keepOpen = new HashSet<Vector2Int>();
            foreach (ResourceType t in new[] { ResourceType.Food, ResourceType.Wood, ResourceType.Gold })
            {
                ResourceNode n = FindExploredNode(t, GridManager.Instance.CellToWorld(center));
                if (n == null) continue;
                foreach (Vector2Int c in Pathfinder.FindPath(center, n.GridCell)) keepOpen.Add(c);
            }
            List<Vector2Int> cells = BotWallPlanner.Plan(GridManager.Instance, center, ThreatDirection(center), 7,
                Config.MaxWallSegments, Explored, keepOpen);
            if (cells.Count == 0) { Rejections.Add("WALL: no safe line with an exit"); nextBuildTime = Time.timeSinceLevelLoad + 20f; return; }
            foreach (Vector2Int c in cells) pendingWallCells.Enqueue(c);
            AppliedCommands.Add($"WALL_PLAN {cells.Count}");
            nextBuildTime = Time.timeSinceLevelLoad + 3f;
        }

        /// <summary>Sıradaki duvar segmentlerini kurar (her tick en fazla 3; aynı RequestBuild kuralları).</summary>
        private void BuildWallSegments(List<Unit> units)
        {
            if (pendingWallCells.Count == 0) return;
            int built = 0;
            Unit builder = null;
            while (pendingWallCells.Count > 0 && built < 3)
            {
                Vector2Int cell = pendingWallCells.Peek();
                builder ??= NearestBuilder(units, GridManager.Instance != null ? GridManager.Instance.CellToWorld(cell) : (Vector2)cell);
                if (builder == null) return;
                ValidationResult r = GameCommands.RequestBuild(new List<Unit> { builder }, BuildingType.Wall, cell, assignWorkers: built == 0, silent: true);
                pendingWallCells.Dequeue();
                if (r.Ok)
                {
                    built++;
                    var c = CostOf(BuildingType.Wall);
                    defenseSpent += c.w + c.f + c.g;
                    totalSpent += c.w + c.f + c.g;
                }
                else if (r.Reason != null && r.Reason.Contains("resources")) { pendingWallCells.Clear(); Rejections.Add("WALL: " + r.Reason); return; }
            }
            if (built > 0) AppliedCommands.Add($"WALL x{built}");
        }

        // ------------------------------------------------------------------------------------------ 6) araştırma
        private void ConsiderResearch(BotDecision d, BotWorldView view)
        {
            if (d.Strategy != "tech" || !view.HasBlacksmith || Time.timeSinceLevelLoad < nextResearchTime) return;
            RTS.Combat.ResearchManager rm = RTS.Combat.ResearchManager.Instance;
            if (rm == null || rm.IsResearchingFor(team)) return;
            Building lab = null;
            foreach (Building b in Building.GetBuildingsByOwner(team))
                if (b != null && b.IsAlive && b.IsConstructed && b.Data != null && UpgradeCatalog.IsResearchBuilding(b.Data.buildingType)) { lab = b; break; }
            if (lab == null) return;

            int weapon = rm.GetUpgradeLevel(team, UpgradeLine.Weapon);
            int armor = rm.GetUpgradeLevel(team, UpgradeLine.Armor);
            UpgradeLine line = weapon <= armor ? UpgradeLine.Weapon : UpgradeLine.Armor;
            int level = line == UpgradeLine.Weapon ? weapon : armor;
            if (level >= UpgradeCatalog.GetMaxLevel(line))
            {
                line = line == UpgradeLine.Weapon ? UpgradeLine.Armor : UpgradeLine.Weapon;
                level = line == UpgradeLine.Weapon ? weapon : armor;
                if (level >= UpgradeCatalog.GetMaxLevel(line)) return;
            }
            TechType tech = UpgradeCatalog.GetTech(line, level + 1);
            ValidationResult r = GameCommands.RequestResearch(lab, tech);
            Track(r, $"RESEARCH {tech}");
            nextResearchTime = Time.timeSinceLevelLoad + (r.Ok ? 2f : 8f);
        }

        // ------------------------------------------------------------------------------------------ 7) ordu
        private void DirectArmy(BotDecision d, BotWorldView view, List<Unit> units, Building tc)
        {
            List<Unit> idleArmy = new List<Unit>();
            foreach (Unit u in units)
                if (!IsWorker(u) && u.State == UnitState.Idle && u != scout && DefenseTower.FindTowerAssignedTo(u) == null) idleArmy.Add(u);

            // Keşif: görünür düşman yoksa tek bir HIZLI birim botun kendi ızgarasında keşfedilmemiş bölgeye gider
            if (BotPolicy.ShouldScout(view, Config) && Time.timeSinceLevelLoad >= nextScoutTime) SendScout(units);

            if (Time.timeSinceLevelLoad < nextAttackOrderTime || idleArmy.Count == 0) return;

            if (d.Strategy == "attack" && BotPolicy.ShouldAttack(view, Config))
            {
                ISelectable target = string.IsNullOrEmpty(d.TargetZone) ? null : FindVisibleTargetInZone(d.TargetZone);
                if (target != null)
                {
                    Track(GameCommands.RequestAttack(idleArmy, target), $"ATTACK {idleArmy.Count}->{d.TargetZone}");
                    nextAttackOrderTime = Time.timeSinceLevelLoad + 4f;
                    return;
                }
            }

            // defend / economy / tech veya güç yetersiz: ordu üssün yakınında toplanır
            if (tc != null && GridManager.Instance != null)
            {
                Vector2 home = tc.transform.position;
                List<Unit> far = new List<Unit>();
                foreach (Unit u in idleArmy)
                    if (((Vector2)u.transform.position - home).sqrMagnitude > 9f * 9f) far.Add(u);
                if (far.Count > 0)
                {
                    Vector2Int rally = GridManager.Instance.GetNearestWalkable(GridManager.Instance.WorldToCell(home + new Vector2(0f, -4f)));
                    Track(GameCommands.RequestMove(far, GridManager.Instance.CellToWorld(rally)), $"RALLY {far.Count}");
                    nextAttackOrderTime = Time.timeSinceLevelLoad + 5f;
                }
            }
        }

        /// <summary>En hızlı savaşçıyı (süvari / tank öncelikli) keşfedilmemiş en yakın bölgeye gönderir. Döndürür: gönderildi mi.</summary>
        public bool SendScout(List<Unit> units)
        {
            if (scout != null && scout.IsAlive && scout.State == UnitState.Moving) return false;
            Unit best = null;
            float bestSpeed = -1f;
            foreach (Unit u in units)
            {
                if (IsWorker(u) || DefenseTower.FindTowerAssignedTo(u) != null) continue;
                float speed = u.Data.unitType == UnitType.Cavalry ? 2f : 1f; // süvari / tank en hızlı
                if (speed > bestSpeed) { bestSpeed = speed; best = u; }
            }
            if (best == null) return false;
            Vector2Int? target = NearestUnexploredZoneCenter(best.GridCell);
            if (!target.HasValue || GridManager.Instance == null) return false;
            Vector2Int cell = GridManager.Instance.GetNearestWalkable(target.Value);
            ValidationResult r = GameCommands.RequestMove(new List<Unit> { best }, GridManager.Instance.CellToWorld(cell));
            Track(r, $"SCOUT {best.Data.unitType}->{AiSnapshotBuilder.RegionOf(cell)}");
            if (r.Ok) scout = best;
            nextScoutTime = Time.timeSinceLevelLoad + 10f;
            return r.Ok;
        }

        /// <summary>Bölgede BOTUN GÖRDÜĞÜ düşman birim (önce) veya bina; bölge merkezine en yakını.</summary>
        private ISelectable FindVisibleTargetInZone(string zone)
        {
            VisibilityService vis = VisibilityService.Instance;
            if (vis == null) return null;
            Vector2Int center = AiPlanExecutor.ZoneCenterCell(zone);
            ISelectable best = null;
            float bestSq = float.MaxValue;
            foreach (Unit u in vis.GetVisibleEnemyUnits(team))
            {
                if (u == null || !u.IsAlive || AiSnapshotBuilder.RegionOf(u.GridCell) != zone) continue;
                float sq = (u.GridCell - center).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = u; }
            }
            if (best != null) return best;
            foreach (Building b in vis.GetVisibleEnemyBuildings(team))
            {
                if (b == null || !b.IsAlive || AiSnapshotBuilder.RegionOf(b.GridCell) != zone) continue;
                float sq = (b.GridCell - center).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = b; }
            }
            return best;
        }

        private Vector2Int? NearestUnexploredZoneCenter(Vector2Int from)
        {
            string[] zones = { "NorthWest", "North", "NorthEast", "West", "Center", "East", "SouthWest", "South", "SouthEast" };
            Vector2Int? best = null;
            float bestSq = float.MaxValue;
            foreach (string z in zones)
            {
                Vector2Int c = AiPlanExecutor.ZoneCenterCell(z);
                if (Explored(c)) continue;
                float sq = (c - from).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = c; }
            }
            return best;
        }
    }
}
