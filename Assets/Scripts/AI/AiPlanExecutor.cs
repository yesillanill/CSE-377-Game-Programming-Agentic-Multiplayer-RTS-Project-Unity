using System.Collections.Generic;
using RTS.Buildings;
using RTS.Combat;
using RTS.Core;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// Oyuncunun ONAYLADIĞI bir AI planını yürütür (Tutorial 5, adım 5-6).
    /// Her aksiyon, oyuncunun butonla verdiği komutlarla AYNI yoldan geçer: GameCommands → GameActionValidator →
    /// (çevrimiçiyse) Photon. Onay anında güncel durum yeniden doğrulanır; plan oluşturulduktan sonra kaynaklar
    /// harcanmışsa veya bina yıkılmışsa aksiyon reddedilir. Ret edilen planda bu sınıf hiç çağrılmaz.
    /// </summary>
    public static class AiPlanExecutor
    {
        public struct ActionResult
        {
            public bool Ok;
            public string Message; // İngilizce; arayüzde Loc.T ile çevrilir
        }

        public static List<ActionResult> Execute(IList<AiAction> actions)
        {
            List<ActionResult> results = new List<ActionResult>();
            if (actions == null) return results;
            for (int i = 0; i < actions.Count; i++)
            {
                AiAction a = actions[i];
                string schemaError = AiPlanSchema.ValidateAction(a);
                if (schemaError != null)
                {
                    results.Add(Fail(schemaError));
                    continue;
                }

                switch (a.action_type)
                {
                    case "TRAIN_UNIT": results.Add(Train(AiPlanSchema.ToUnitType(a.unit_type), a.count)); break;
                    case "BUILD": results.Add(Build(AiPlanSchema.ToBuildingType(a.building_type))); break;
                    case "RESEARCH": results.Add(Research(a.tech_line)); break;
                    case "MOVE_GROUP": results.Add(MoveGroup(a.target_zone, a.unit_type)); break;
                }
            }
            return results;
        }

        private static ActionResult Ok(string msg) => new ActionResult { Ok = true, Message = msg };
        private static ActionResult Fail(string msg) => new ActionResult { Ok = false, Message = msg };

        private static PlayerState CurrentState(int extraQueuedPop = 0)
        {
            return ResourceManager.Instance != null
                ? ResourceManager.Instance.BuildLocalPlayerState(extraQueuedPop)
                : PlayerState.CreateWithDefaultCatalog(ResourceManager.LocalPlayerActorNumber);
        }

        // ------------------------------------------------------------------------------------------ TRAIN_UNIT
        private static ActionResult Train(UnitType type, int count)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            List<Building> producers = new List<Building>();
            IReadOnlyList<Building> own = Building.GetBuildingsByOwner(localId);
            for (int i = 0; i < own.Count; i++)
            {
                Building b = own[i];
                if (b == null || !b.IsAlive || !b.IsConstructed || b.Data == null || b.Data.trainableUnits == null) continue;
                if (System.Array.IndexOf(b.Data.trainableUnits, type) >= 0) producers.Add(b);
            }

            if (producers.Count == 0)
            {
                // Uygun bina yok: ret nedeni doğrudan GameActionValidator'dan alınır
                ValidationResult v = GameActionValidator.ValidateTrainUnit(CurrentState(Building.GetQueuedPopulation(localId)), type, count);
                return Fail(v.Ok ? "No building can train this unit." : v.Reason);
            }

            // Önce tüm adet için kaynak / nüfus doğrulaması (kısmi eğitim yapılmaz)
            ValidationResult all = GameActionValidator.ValidateTrainUnit(
                CurrentState(Building.GetQueuedPopulation(localId)), type, count, producers[0].Data.buildingType, true, localId);
            if (!all.Ok) return Fail(all.Reason);

            int remaining = count;
            producers.Sort((x, y) => x.TrainingQueue.Count.CompareTo(y.TrainingQueue.Count));
            for (int i = 0; i < producers.Count && remaining > 0; i++)
            {
                int space = Building.MaxTrainingQueueSize - producers[i].TrainingQueue.Count;
                int n = Mathf.Min(space, remaining);
                if (n <= 0) continue;
                ValidationResult r = GameCommands.RequestTrainUnit(producers[i], type, n);
                if (!r.Ok) return Fail(r.Reason);
                remaining -= n;
            }

            int queued = count - remaining;
            if (queued == 0) return Fail($"Training queue is full! (Max {Building.MaxTrainingQueueSize})");
            return remaining > 0
                ? Ok($"Queued {queued} of {count} {type} (training queues are full).")
                : Ok($"Queued {count} {type}.");
        }

        // ------------------------------------------------------------------------------------------ RESEARCH
        private static ActionResult Research(string lineName)
        {
            if (!AiPlanSchema.TryToUpgradeLine(lineName, out UpgradeLine line)) return Fail("Unknown upgrade line.");
            int localId = ResourceManager.LocalPlayerActorNumber;
            ResearchManager rm = ResearchManager.Instance;
            int level = rm != null ? rm.GetUpgradeLevel(localId, line) : 0;
            if (level >= UpgradeCatalog.GetMaxLevel(line)) return Fail($"{UpgradeCatalog.GetLineName(line)} are already at the maximum tier.");
            TechType tech = UpgradeCatalog.GetTech(line, level + 1);

            Building lab = null;
            IReadOnlyList<Building> own = Building.GetBuildingsByOwner(localId);
            for (int i = 0; i < own.Count && lab == null; i++)
            {
                Building b = own[i];
                if (b != null && b.IsAlive && b.IsConstructed && b.Data != null && UpgradeCatalog.IsResearchBuilding(b.Data.buildingType))
                    lab = b;
            }

            if (lab == null)
            {
                ValidationResult v = GameActionValidator.ValidateResearch(CurrentState(), tech, BuildingType.None, rm != null && rm.IsResearching);
                return Fail(v.Ok ? "Required building (Blacksmith) is missing or not completed." : v.Reason);
            }

            ValidationResult r = GameCommands.RequestResearch(lab, tech);
            return r.Ok ? Ok($"Started research: {UpgradeCatalog.GetTechDisplayName(GameModeController.CurrentModeType, tech)}.") : Fail(r.Reason);
        }

        // ------------------------------------------------------------------------------------------ BUILD
        private static ActionResult Build(BuildingType type)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            PlayerState state = CurrentState();
            if (!state.KnownBuildings.TryGetValue(type, out BuildingSpec spec)) return Fail($"Unknown building type: {type}");

            // Önce kaynak kontrolü (yer aramadan): GameActionValidator kaynak hatasını verir
            if (state.Wood < spec.WoodCost || state.Food < spec.FoodCost || state.Gold < spec.GoldCost)
                return Fail($"Not enough resources to build! Required: {spec.WoodCost} Wood, {spec.FoodCost} Food, {spec.GoldCost} Gold.");

            List<Unit> workers = PickWorkers(localId, 2);
            if (workers.Count == 0) return Fail("At least one Worker must be selected to build.");

            Building tc = null;
            IReadOnlyList<Building> own = Building.GetBuildingsByOwner(localId);
            for (int i = 0; i < own.Count && tc == null; i++)
            {
                if (own[i] != null && own[i].IsAlive && own[i].Data != null && own[i].Data.buildingType == BuildingType.TownCenter) tc = own[i];
            }
            Vector2Int center = tc != null ? tc.GridCell + tc.Footprint / 2 : workers[0].GridCell;

            if (!TryFindBuildSite(state, type, spec.Footprint, center, localId, out Vector2Int origin))
                return Fail("No free place to build near your base.");

            ValidationResult r = GameCommands.RequestBuild(workers, type, origin);
            return r.Ok ? Ok($"Construction started: {type}.") : Fail(r.Reason);
        }

        private static List<Unit> PickWorkers(int localId, int max)
        {
            List<Unit> idle = new List<Unit>();
            List<Unit> busy = new List<Unit>();
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.IsHiddenInBuilding || u.Data == null) continue;
                bool isWorker = u.Data.canGatherAndBuild || u.Data.unitType == UnitType.Worker;
                if (!isWorker || WorkerGatherer.IsUnitFirefighting(u)) continue;
                (u.State == UnitState.Idle ? idle : busy).Add(u);
            }
            idle.AddRange(busy);
            if (idle.Count > max) idle.RemoveRange(max, idle.Count - max);
            return idle;
        }

        /// <summary>Şehir merkezinin etrafında, 1 hücre boşluk bırakan ve validator'dan geçen en yakın yeri arar.</summary>
        private static bool TryFindBuildSite(PlayerState state, BuildingType type, Vector2Int footprint, Vector2Int center, int ownerId, out Vector2Int origin)
        {
            origin = center;
            GridManager grid = GridManager.Instance;
            if (grid == null) return false;

            for (int radius = 3; radius <= 16; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue; // yalnızca halka
                        Vector2Int cell = new Vector2Int(center.x + dx, center.y + dy);
                        Vector2Int padded = cell - Vector2Int.one;
                        if (!grid.IsAreaWalkable(padded, footprint + new Vector2Int(2, 2))) continue;
                        if (GameCommands.HasVisibleEnemyUnitInArea(cell, footprint)) continue;
                        if (RTS.Farming.FarmManager.Instance != null && RTS.Farming.FarmManager.Instance.IsAnyPlotInArea(cell, footprint)) continue;
                        if (!GameActionValidator.ValidateBuild(state, type, cell, ownerId).Ok) continue;
                        origin = cell;
                        return true;
                    }
                }
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------ MOVE_GROUP
        private static ActionResult MoveGroup(string zone, string unitTypeName)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            UnitType filter = string.IsNullOrEmpty(unitTypeName) ? UnitType.None : AiPlanSchema.ToUnitType(unitTypeName);
            if (filter == UnitType.Worker) return Fail("Workers are not moved by the AI Commander.");

            List<Unit> group = new List<Unit>();
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.IsHiddenInBuilding || u.Data == null) continue;
                if (u.Data.unitType == UnitType.Worker || u.Data.canGatherAndBuild) continue;
                if (filter != UnitType.None && u.Data.unitType != filter) continue;
                if (DefenseTower.FindTowerAssignedTo(u) != null) continue; // kule görevindeki askerler yerinde kalır
                group.Add(u);
            }
            if (group.Count == 0) return Fail("No units selected to move.");

            Vector2Int cell = ZoneCenterCell(zone);
            if (GridManager.Instance != null) cell = GridManager.Instance.GetNearestWalkable(cell);
            Vector2 world = GridManager.Instance != null ? GridManager.Instance.CellToWorld(cell) : (Vector2)cell;

            ValidationResult r = GameCommands.RequestMove(group, world);
            return r.Ok ? Ok($"Moving {group.Count} units to {zone}.") : Fail(r.Reason);
        }

        /// <summary>VisibilityService.ComputeRegionName'in tersi: 3x3 bölgenin merkez hücresi.</summary>
        public static Vector2Int ZoneCenterCell(string zone, Vector2Int? mapSizeOverride = null)
        {
            Vector2Int size = mapSizeOverride ?? (GridManager.Instance != null ? GridManager.Instance.MapSize : new Vector2Int(64, 64));
            int col = 1, row = 1;
            if (zone.Contains("West")) col = 0;
            else if (zone.Contains("East")) col = 2;
            if (zone.StartsWith("South")) row = 0;
            else if (zone.StartsWith("North")) row = 2;
            return new Vector2Int(Mathf.FloorToInt((col + 0.5f) * size.x / 3f), Mathf.FloorToInt((row + 0.5f) * size.y / 3f));
        }
    }
}
