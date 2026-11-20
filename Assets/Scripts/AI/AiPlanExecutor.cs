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
    /// Oyuncunun ONAYLADIĞI (ve aiExec açık odada seçtiği) AI plan maddelerini yürütür (Tutorial 5, adım 5-6).
    /// Her aksiyon, oyuncunun butonla verdiği komutlarla AYNI yoldan geçer: GameCommands → GameActionValidator →
    /// (çevrimiçiyse) Photon. Onay anında güncel durum yeniden doğrulanır; plan oluşturulduktan sonra kaynaklar
    /// harcanmışsa veya bina yıkılmışsa aksiyon reddedilir. Ret edilen planda bu sınıf hiç çağrılmaz.
    ///
    /// Denetim (Bölüm 5): bu sınıfta LLM (Llama) çağrısı YOKTUR; her adım deterministiktir: bölge adı → hücre tablosu
    /// (<see cref="ZoneCenterCell"/>), hedefe en yakın uygun savaşçılar, şehir merkezi çevresindeki validator'dan geçen en
    /// yakın inşa yeri, en yakın keşfedilmiş kaynak. Tek belirsiz seçim (hedef türü boş ATTACK'ta birden çok görünür grup)
    /// plan kartı gösterilirken Laya'ya önceden sorulur (<see cref="AiPlanTargetResolver"/>); ipucu yoksa deterministik varsayılan.
    /// </summary>
    public static class AiPlanExecutor
    {
        public struct ActionResult
        {
            public bool Ok;
            public string Message; // İngilizce; arayüzde Loc.T ile çevrilir
        }

        /// <summary>
        /// Tek bir plan maddesini oyuncunun komut yolundan uygular (AiPlanSession sıralı doğrulamadan sonra çağırır).
        /// GameCommands her komutta GameActionValidator'ı güncel duruma karşı yeniden çalıştırır.
        /// </summary>
        public static ActionResult ExecuteOne(AiAction a)
        {
            string schemaError = AiPlanSchema.ValidateAction(a);
            if (schemaError != null) return Fail(schemaError);

            switch (a.action_type)
            {
                case "TRAIN_UNIT": return Train(AiPlanSchema.ToUnitType(a.unit_type), a.count);
                case "BUILD":
                    return a.building_type == AiPlanSchema.FarmBuildingId ? BuildFarm() : Build(AiPlanSchema.ToBuildingType(a.building_type));
                case "RESEARCH": return Research(a.tech_line);
                case "MOVE_GROUP": return MoveGroup(a.target_zone, a.unit_type);
                case "ATTACK": return Attack(a.target_zone, a.target_type, a.unit_type, a.count, AiPlanTargetResolver.GetHint(a));
                case "GATHER": return Gather(a.resource_type, a.count);
                case "REPAIR": return Maintain(BuildingMaintenanceJob.Repair, AiPlanSchema.ToBuildingType(a.building_type));
                case "DEMOLISH": return Maintain(BuildingMaintenanceJob.Demolish, AiPlanSchema.ToBuildingType(a.building_type));
                default: return Fail($"Unknown action type '{a.action_type}'.");
            }
        }

        private static ActionResult Ok(string msg) => new ActionResult { Ok = true, Message = msg };
        private static ActionResult Fail(string msg) => new ActionResult { Ok = false, Message = msg };

        // ------------------------------------------------------------------------------------------ plan maddeleri arası birim sahipliği
        /// <summary>
        /// Önceki bir plan maddesinin birime verdiği görev. Sonraki maddeler bu birimleri ÇEKMEZ (Attack) veya yalnızca son
        /// çare olarak kullanır (Work): aksi halde ikinci madde birincinin birimlerini alıp birinci görevi yarım bırakırdı
        /// (ör. ikinci ATTACK birinci saldırının askerlerini, MOVE_GROUP saldıran askerleri geri çekerdi).
        /// </summary>
        public enum UnitClaim { Attack, Work }

        private static readonly Dictionary<Unit, UnitClaim> claims = new Dictionary<Unit, UnitClaim>();
        private static readonly List<Unit> staleClaims = new List<Unit>();

        private static void Claim(IEnumerable<Unit> units, UnitClaim kind)
        {
            staleClaims.Clear();
            foreach (KeyValuePair<Unit, UnitClaim> kv in claims)
                if (kv.Key == null || !kv.Key.IsAlive) staleClaims.Add(kv.Key);
            for (int i = 0; i < staleClaims.Count; i++) claims.Remove(staleClaims[i]);

            foreach (Unit u in units)
                if (u != null) claims[u] = kind;
        }

        /// <summary>
        /// Birim önceki bir plan maddesinin verdiği <paramref name="kind"/> görevini HÂLÂ yapıyor mu? Görev bittiyse (hedef
        /// öldü → Idle, oyuncu başka emir verdi...) sahiplik kendiliğinden düşer ve birim yeniden kullanılabilir.
        /// </summary>
        public static bool IsClaimed(Unit u, UnitClaim kind)
        {
            if (u == null || !claims.TryGetValue(u, out UnitClaim k) || k != kind) return false;
            if (!IsClaimStillActive(kind, u.IsAlive, u.State))
            {
                claims.Remove(u);
                return false;
            }
            return true;
        }

        /// <summary>Sahiplik geçerli mi: saldırı görevi birim saldırırken, iş görevi (toplama / tarla) birim çalışırken sürer.</summary>
        public static bool IsClaimStillActive(UnitClaim kind, bool alive, UnitState state)
        {
            if (!alive) return false;
            return kind == UnitClaim.Attack ? state == UnitState.Attacking : state == UnitState.Gathering;
        }

        /// <summary>
        /// İşçi seçim önceliği (küçük olan önce): 0 boştaki, 1 başka işteki (oyuncunun verdiği toplama vb.),
        /// 2 önceki plan maddesinin işe gönderdiği işçi (yalnızca başka işçi yoksa alınır).
        /// </summary>
        public static int WorkerTier(bool idle, bool claimedByEarlierItem)
        {
            if (idle) return 0;
            return claimedByEarlierItem ? 2 : 1;
        }

        /// <summary>Yeni bir inşaat / bakım işi için uygun işçi adayları (inşa eden, bakım yapan, yangın söndüren hariç).</summary>
        private static List<Unit> FreeWorkers(int localId, bool excludeMining, out bool anyWorker)
        {
            anyWorker = false;
            List<Unit> list = new List<Unit>();
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.IsHiddenInBuilding || UnitHealSeeker.IsUnitBusyHealing(u) || u.Data == null) continue;
                bool isWorker = u.Data.canGatherAndBuild || u.Data.unitType == UnitType.Worker;
                if (!isWorker) continue;
                anyWorker = true;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg == null) continue;
                if (!IsFreeForNewConstruction(wg.ConstructionTarget != null, wg.IsDoingMaintenance, wg.IsFirefighting)) continue;
                if (excludeMining && wg.IsMining) continue;
                list.Add(u);
            }
            return list;
        }

        private static int TierOf(Unit u) => WorkerTier(u.State == UnitState.Idle, IsClaimed(u, UnitClaim.Work));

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

            // İnşaat / bakım işindeki işçiler alınmaz (önceki BUILD maddesinin işçileri şantiyesinde kalır); hepsi meşgulse
            // madde bekler ve bir işçi boşa çıkınca uygulanır
            List<Unit> workers = PickWorkers(localId, 2, out bool anyWorker);
            if (workers.Count == 0)
                return Fail(anyWorker ? NoFreeBuilderMessage : "At least one Worker must be selected to build.");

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

        /// <summary>
        /// Tarla: şehir merkezi çevresinde, oyuncunun tarla yerleştirme kurallarına (FarmManager.CanPlaceFarmAt: sınır, açık zemin,
        /// keşfedilmiş, tarla yok) uyan en yakın hücreye GameCommands.RequestPlaceFarm ile tek tarla kurar; boşta bir işçi tarlaya gider.
        /// </summary>
        private static ActionResult BuildFarm()
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            RTS.Farming.FarmManager farms = RTS.Farming.FarmManager.Instance;
            if (farms == null) return Fail("Farming is not available.");
            Building tc = null;
            foreach (Building b in Building.GetBuildingsByOwner(localId))
                if (b != null && b.IsAlive && b.Data != null && b.Data.buildingType == BuildingType.TownCenter) { tc = b; break; }
            if (tc == null) return Fail("No free place to build near your base.");
            Vector2Int center = tc.GridCell + tc.Footprint / 2;
            for (int radius = 3; radius <= 10; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;
                        Vector2Int cell = new Vector2Int(center.x + dx, center.y + dy);
                        if (!farms.CanPlaceFarmAt(cell, out _) || GameCommands.HasVisibleEnemyUnitInArea(cell, Vector2Int.one)) continue;
                        ValidationResult r = GameCommands.RequestPlaceFarm(cell);
                        if (!r.Ok) return Fail(r.Reason);
                        List<Unit> idle = IdleWorkers();
                        if (idle.Count > 0 && farms.TryGetPlot(cell, out RTS.Farming.FarmPlot plot) &&
                            GameCommands.RequestFarmWork(new List<Unit> { idle[0] }, plot).Ok)
                            Claim(new[] { idle[0] }, UnitClaim.Work);
                        return Ok($"Construction started: {RTS.Farming.FarmManager.FarmDisplayName}.");
                    }
                }
            }
            return Fail("No free place to build near your base.");
        }

        /// <summary>Tüm işçiler başka bir inşaat / bakım işindeyken BUILD maddesinin (geçici, bekleyen) ret nedeni.</summary>
        public const string NoFreeBuilderMessage = "No available Worker to build.";

        /// <summary>MOVE_GROUP'un tüm uygun askerleri önceki bir ATTACK maddesinin saldırısındayken (geçici, bekleyen) ret nedeni.</summary>
        public const string UnitsBusyAttackingMessage = "Combat units are busy with an earlier attack.";

        /// <summary>
        /// İşçi yeni bir AI inşaatına alınabilir mi? Başka bir binayı inşa etmeye giden / inşa eden, tamir / yıkım yapan veya
        /// yangın söndüren işçi alınmaz: aksi halde plandaki ikinci BUILD birincinin işçilerini çeker ve ilk şantiye
        /// işçisiz yarım kalırdı. Toplayan işçiler alınabilir (oyuncunun inşa komutundaki gibi).
        /// </summary>
        public static bool IsFreeForNewConstruction(bool hasConstructionTarget, bool doingMaintenance, bool firefighting)
        {
            return !hasConstructionTarget && !doingMaintenance && !firefighting;
        }

        private static List<Unit> PickWorkers(int localId, int max, out bool anyWorker)
        {
            List<Unit> free = FreeWorkers(localId, false, out anyWorker);
            // Öncelik: boştaki → oyuncunun işindeki → önceki plan maddesinin işe gönderdiği (sıra içinde liste sırası korunur)
            List<Unit> picked = new List<Unit>(max);
            for (int tier = 0; tier <= 2 && picked.Count < max; tier++)
            {
                for (int i = 0; i < free.Count && picked.Count < max; i++)
                    if (TierOf(free[i]) == tier) picked.Add(free[i]);
            }
            return picked;
        }

        /// <summary>
        /// Tamir / yıkım işçisi: önceliği en yüksek kademedeki (<see cref="WorkerTier"/>) işçilerden binaya en yakını.
        /// İnşaattaki, başka bakım işindeki, yangın söndüren ve madende çalışan işçiler alınmaz; uygun işçi yoksa null.
        /// </summary>
        private static Unit PickMaintenanceWorker(Building building)
        {
            List<Unit> free = FreeWorkers(ResourceManager.LocalPlayerActorNumber, true, out _);
            Vector2 from = building.transform.position;
            Unit best = null;
            int bestTier = int.MaxValue;
            float bestSq = float.MaxValue;
            for (int i = 0; i < free.Count; i++)
            {
                Unit u = free[i];
                if (!u.HasAuthority) continue;
                int tier = TierOf(u);
                float sq = ((Vector2)u.transform.position - from).sqrMagnitude;
                if (tier < bestTier || (tier == bestTier && sq < bestSq))
                {
                    best = u;
                    bestTier = tier;
                    bestSq = sq;
                }
            }
            return best;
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

        // ------------------------------------------------------------------------------------------ REPAIR / DEMOLISH
        /// <summary>
        /// Türün bakım hedefi: tamamlanmış, yanmayan, bakım işi olmayan kendi binaları arasından EN hasarlısı (deterministik;
        /// eşitlikte listedeki ilk). Repair'de bina hasarlı olmalı; Demolish'te Town Center olamaz ve eğitim kuyruğu boş olmalı.
        /// İşi yapacak uygun işçi yoksa null (reason dolu).
        /// </summary>
        public static Building FindMaintenanceTarget(BuildingMaintenanceJob job, BuildingType type, out string reason)
        {
            return FindMaintenanceTarget(job, type, out reason, out _);
        }

        /// <summary>
        /// <paramref name="candidate"/>: işçi durumundan bağımsız olarak seçilecek bina (işçi yoksa / meşgulse de doldurulur;
        /// plan doğrulaması tamir ücretini işçiden ÖNCE kontrol eder). Takımın hiç işçisi yoksa neden kalıcıdır
        /// ("You have no Worker..."); işçiler başka işte meşgulse geçicidir ("No available Worker...").
        /// </summary>
        public static Building FindMaintenanceTarget(BuildingMaintenanceJob job, BuildingType type, out string reason, out Building candidate)
        {
            reason = null;
            candidate = null;
            if (job == BuildingMaintenanceJob.Demolish && !BuildingMaintenanceRules.CanDemolishType(type))
            {
                reason = type == BuildingType.TownCenter ? "The Town Center cannot be demolished." : "This building cannot be demolished.";
                return null;
            }

            int localId = ResourceManager.LocalPlayerActorNumber;
            Building best = null;
            float bestRatio = float.MaxValue;
            string firstProblem = null;
            bool anyOfType = false;
            foreach (Building b in Building.GetBuildingsByOwner(localId))
            {
                if (b == null || !b.IsAlive || b.Data == null || b.Data.buildingType != type) continue;
                anyOfType = true;
                string problem = job == BuildingMaintenanceJob.Repair
                    ? BuildingMaintenanceRules.ValidateRepair(true, b.IsConstructed, b.IsOnFire, b.MaintenanceJob, b.CurrentHealth,
                        b.MaxHealth, new ResourceCost(0, 0, 0), 0, 0, 0)
                    : BuildingMaintenanceRules.ValidateDemolish(type, true, b.IsConstructed, b.IsOnFire, b.MaintenanceJob, b.TrainingQueue.Count);
                if (problem != null)
                {
                    if (firstProblem == null) firstProblem = problem;
                    continue;
                }
                float ratio = b.MaxHealth > 0 ? b.CurrentHealth / (float)b.MaxHealth : 1f;
                if (ratio < bestRatio)
                {
                    bestRatio = ratio;
                    best = b;
                }
            }

            if (best == null)
            {
                reason = !anyOfType ? $"You have no {type}." : (firstProblem ?? "Invalid building.");
                return null;
            }

            candidate = best;
            if (PickMaintenanceWorker(best) == null)
            {
                FreeWorkers(ResourceManager.LocalPlayerActorNumber, true, out bool anyWorker);
                string what = job == BuildingMaintenanceJob.Repair ? "repair" : "demolish";
                reason = anyWorker ? $"No available Worker to {what}." : $"You have no Worker to {what}.";
                return null;
            }
            return best;
        }

        /// <summary>Bakım maddesini oyuncunun Tamir / Yık butonuyla aynı yoldan (GameCommands) uygular.</summary>
        private static ActionResult Maintain(BuildingMaintenanceJob job, BuildingType type)
        {
            Building target = FindMaintenanceTarget(job, type, out string reason);
            if (target == null) return Fail(reason);

            // İşçi burada seçilir ve komuta "seçili işçi" olarak verilir: GameCommands'ın kendi seçimi inşaattaki işçiyi alabilirdi
            List<Unit> worker = new List<Unit> { PickMaintenanceWorker(target) };
            ValidationResult r = job == BuildingMaintenanceJob.Repair
                ? GameCommands.RequestRepair(target, worker)
                : GameCommands.RequestDemolish(target, worker);
            if (!r.Ok) return Fail(r.Reason);
            return Ok(job == BuildingMaintenanceJob.Repair ? $"Repair started: {type}." : $"Demolition started: {type}.");
        }

        // ------------------------------------------------------------------------------------------ MOVE_GROUP
        private static ActionResult MoveGroup(string zone, string unitTypeName)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            UnitType filter = string.IsNullOrEmpty(unitTypeName) ? UnitType.None : AiPlanSchema.ToUnitType(unitTypeName);
            if (filter == UnitType.Worker) return Fail("Workers are not moved by the AI Commander.");

            List<Unit> group = new List<Unit>();
            int attacking = 0;
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.IsHiddenInBuilding || UnitHealSeeker.IsUnitBusyHealing(u) || u.Data == null) continue;
                if (u.Data.unitType == UnitType.Worker || u.Data.canGatherAndBuild) continue;
                if (filter != UnitType.None && u.Data.unitType != filter) continue;
                if (DefenseTower.FindTowerAssignedTo(u) != null) continue; // kule görevindeki askerler yerinde kalır
                // Önceki maddenin saldırısındaki askerler saldırıdan çekilmez; saldırı bitince bu madde onları da taşır
                if (IsClaimed(u, UnitClaim.Attack)) { attacking++; continue; }
                group.Add(u);
            }
            if (group.Count == 0) return Fail(attacking > 0 ? UnitsBusyAttackingMessage : "No units selected to move.");

            Vector2Int cell = ZoneCenterCell(zone);
            if (GridManager.Instance != null) cell = GridManager.Instance.GetNearestWalkable(cell);
            Vector2 world = GridManager.Instance != null ? GridManager.Instance.CellToWorld(cell) : (Vector2)cell;

            ValidationResult r = GameCommands.RequestMove(group, world);
            return r.Ok ? Ok($"Moving {group.Count} units to {zone}.") : Fail(r.Reason);
        }

        // ------------------------------------------------------------------------------------------ ATTACK
        /// <summary>
        /// Görünür hedefe saldırı: hedef VisibilityService'in ŞU AN görünür dediği düşman birim / binalardan seçilir
        /// (sis altındaki hiçbir şey aday olamaz); hedefe en yakın savaşçılar GameCommands.RequestAttack ile gönderilir.
        /// </summary>
        private static ActionResult Attack(string zone, string targetType, string unitTypeName, int count, string resolvedHint = null)
        {
            ISelectable target = null;
            // Hedef türü boşsa ve Laya (plan kartı gösterilirken) bir grup seçtiyse onu dene; hâlâ görünür olmalı
            if (string.IsNullOrEmpty(targetType) && !string.IsNullOrEmpty(resolvedHint))
                target = FindVisibleTarget(zone, resolvedHint);
            if (target == null) target = FindVisibleTarget(zone, targetType); // deterministik varsayılan
            if (target == null) return Fail("Target is not visible.");

            UnitType filter = string.IsNullOrEmpty(unitTypeName) ? UnitType.None : AiPlanSchema.ToUnitType(unitTypeName);
            List<Unit> army = CombatUnits(filter);
            if (army.Count < count) return Fail($"Not enough combat units (have {army.Count}, need {count}).");

            Vector2 targetPos = target.WorldPosition;
            army.Sort((x, y) => ((Vector2)x.transform.position - targetPos).sqrMagnitude
                .CompareTo(((Vector2)y.transform.position - targetPos).sqrMagnitude));
            army.RemoveRange(count, army.Count - count);

            ValidationResult r = GameCommands.RequestAttack(army, target);
            if (!r.Ok) return Fail(r.Reason);
            Claim(army, UnitClaim.Attack); // sonraki ATTACK / MOVE_GROUP maddeleri bu askerleri saldırıdan çekmez
            return Ok($"{army.Count} units attacking {target.DisplayName} in {zone}.");
        }

        /// <summary>
        /// Yerel oyuncunun kullanılabilir savaşçıları (işçi, binadaki ve kule görevindeki birimler ile önceki bir plan
        /// maddesinin saldırısında olan birimler hariç; saldırı bitince yeniden sayılırlar).
        /// </summary>
        public static List<Unit> CombatUnits(UnitType filter) => CombatUnits(filter, includeBusyAttacking: false);

        /// <summary><paramref name="includeBusyAttacking"/> = true: önceki plan maddesinin saldırısındakiler de sayılır.</summary>
        public static List<Unit> CombatUnits(UnitType filter, bool includeBusyAttacking)
        {
            List<Unit> list = new List<Unit>();
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(ResourceManager.LocalPlayerActorNumber);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.IsHiddenInBuilding || UnitHealSeeker.IsUnitBusyHealing(u) || u.Data == null) continue;
                if (!AiPlanSchema.IsCombatUnit(u.Data.unitType) || u.Data.canGatherAndBuild) continue;
                if (filter != UnitType.None && u.Data.unitType != filter) continue;
                if (DefenseTower.FindTowerAssignedTo(u) != null) continue;
                if (!includeBusyAttacking && IsClaimed(u, UnitClaim.Attack)) continue;
                list.Add(u);
            }
            return list;
        }

        /// <summary>
        /// Bölgedeki, türü eşleşen ve VisibilityService'e göre şu an görünür düşman birim / bina (bölge merkezine en yakın).
        /// targetType boşsa önce birimler, sonra binalar aranır. Görünür değilse null.
        /// </summary>
        public static ISelectable FindVisibleTarget(string zone, string targetType)
        {
            RTS.Fog.VisibilityService vis = RTS.Fog.VisibilityService.Instance;
            if (vis == null || string.IsNullOrEmpty(zone)) return null;
            int localId = ResourceManager.LocalPlayerActorNumber;
            Vector2Int center = ZoneCenterCell(zone);
            ISelectable best = null;
            float bestDist = float.MaxValue;

            void Consider(ISelectable s, string typeName)
            {
                if (s == null || !s.IsAlive || s.OwnerId == localId) return;
                if (!string.IsNullOrEmpty(targetType) && typeName != targetType) return;
                if (AiSnapshotBuilder.RegionOf(s.GridCell) != zone) return;
                float d = (s.GridCell - center).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = s; }
            }

            foreach (Unit u in vis.GetVisibleEnemyUnits(localId))
                Consider(u, u != null && u.Data != null ? u.Data.unitType.ToString() : string.Empty);
            if (best == null || !string.IsNullOrEmpty(targetType))
            {
                foreach (Building b in vis.GetVisibleEnemyBuildings(localId))
                    Consider(b, b != null && b.Data != null ? b.Data.buildingType.ToString() : string.Empty);
            }
            return best;
        }

        // ------------------------------------------------------------------------------------------ GATHER
        /// <summary>Boştaki işçileri, o türden keşfedilmiş en yakın kaynak düğümüne GameCommands.RequestGather ile gönderir.</summary>
        private static ActionResult Gather(string resourceName, int count)
        {
            if (!AiPlanSchema.TryToResourceType(resourceName, out ResourceType type)) return Fail($"Unknown resource type '{resourceName}'.");
            List<Unit> idle = IdleWorkers();
            if (idle.Count < count) return Fail($"Not enough idle workers (have {idle.Count}, need {count}).");
            idle.RemoveRange(count, idle.Count - count);

            Vector2 centroid = Vector2.zero;
            foreach (Unit u in idle) centroid += (Vector2)u.transform.position;
            centroid /= Mathf.Max(1, idle.Count);

            ResourceNode node = FindExploredNode(type, centroid);
            if (node == null) return Fail($"No explored {type} source found.");

            ValidationResult r = GameCommands.RequestGather(idle, node);
            if (!r.Ok) return Fail(r.Reason);
            Claim(idle, UnitClaim.Work); // sonraki BUILD / tamir bu işçileri ancak başka işçi yoksa alır
            return Ok($"{idle.Count} workers gathering {type}.");
        }

        /// <summary>Yerel oyuncunun boştaki işçileri (yangın söndüren / binadakiler hariç).</summary>
        public static List<Unit> IdleWorkers()
        {
            List<Unit> list = new List<Unit>();
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(ResourceManager.LocalPlayerActorNumber);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.IsHiddenInBuilding || UnitHealSeeker.IsUnitBusyHealing(u) || u.Data == null) continue;
                bool isWorker = u.Data.canGatherAndBuild || u.Data.unitType == UnitType.Worker;
                if (!isWorker || u.State != UnitState.Idle || WorkerGatherer.IsUnitFirefighting(u)) continue;
                list.Add(u);
            }
            return list;
        }

        /// <summary>
        /// Boştaki işçiler + işi kendiliğinden bitecek işçiler (inşaat, tamir / yıkım, yangın söndürme, iyileşme). Toplama /
        /// tarla / maden gibi süresiz işlerdeki işçiler sayılmaz: onlar beklemekle boşa çıkmaz.
        /// </summary>
        public static int CountWorkersFreeSoon()
        {
            int n = 0;
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(ResourceManager.LocalPlayerActorNumber);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.Data == null) continue;
                if (!(u.Data.canGatherAndBuild || u.Data.unitType == UnitType.Worker)) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                bool idle = u.State == UnitState.Idle && !u.IsHiddenInBuilding && (wg == null || !wg.IsFirefighting);
                bool finiteJob = wg != null && (wg.ConstructionTarget != null || wg.IsDoingMaintenance || wg.IsFirefighting);
                if (idle || finiteJob || UnitHealSeeker.IsUnitBusyHealing(u)) n++;
            }
            return n;
        }

        /// <summary>Bu türde inşa halinde (bitmemiş) kendi binamız var mı?</summary>
        public static bool HasBuildingUnderConstruction(BuildingType type)
        {
            foreach (Building b in Building.GetBuildingsByOwner(ResourceManager.LocalPlayerActorNumber))
                if (b != null && b.IsAlive && !b.IsConstructed && b.Data != null && b.Data.buildingType == type) return true;
            return false;
        }

        /// <summary>Keşfedilmiş (Explored / Visible) ve tükenmemiş en yakın kaynak düğümü; yoksa null.</summary>
        public static ResourceNode FindExploredNode(ResourceType type, Vector2 near)
        {
            if (ResourceSpawner.Instance == null || ResourceSpawner.Instance.ActiveNodes == null) return null;
            ResourceNode best = null;
            float bestDist = float.MaxValue;
            foreach (KeyValuePair<int, ResourceNode> kvp in ResourceSpawner.Instance.ActiveNodes)
            {
                ResourceNode n = kvp.Value;
                if (n == null || n.ResourceType != type || n.IsDepleted || !n.IsRevealed) continue;
                float d = ((Vector2)n.transform.position - near).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = n; }
            }
            return best;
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
