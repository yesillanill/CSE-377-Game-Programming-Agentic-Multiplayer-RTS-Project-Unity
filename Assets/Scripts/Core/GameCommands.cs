using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Buildings;
using RTS.Combat;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Tüm oyun aksiyonlarının geçtiği tek statik kapı (Kural 3):
    /// RequestMove, RequestAttack, RequestGather, RequestBuild, RequestTrainUnit, RequestResearch,
    /// maden işçisi ve savunma kulesi askeri komutları.
    /// UI ve girdi sistemleri doğrudan birim/bina metotlarını çağırmaz, yalnızca bu sınıfı kullanır.
    /// Her istek önce GameActionValidator ile doğrulanır; reddedilirse loglanır ve HUD'a olay fırlatılır (FAZ 4).
    ///
    /// Takım (VsAI): komutlar varsayılan olarak yerel oyuncu adına verilir (çok oyunculu davranış değişmez).
    /// VsAI botu komutlarını <c>using (GameCommands.ActAs(TeamContext.BotTeam)) { ... }</c> kapsamında verir; bu kapsamda
    /// sahiplik kontrolleri, PlayerState (kaynak, nüfus, sis) ve harcama botun takımına göre yapılır. Bot da insanla
    /// AYNI doğrulayıcıdan (GameActionValidator) geçer. Bot retleri HUD'a değil <see cref="OnTeamActionRejected"/>'a gider.
    /// </summary>
    public static class GameCommands
    {
        /// <summary>
        /// Bir komut doğrulamadan geçemediğinde HUD'da kısa uyarı göstermek için tetiklenir (yalnızca yerel oyuncu).
        /// </summary>
        public static event Action<string> OnActionRejected;

        /// <summary>Yerel olmayan takım (VsAI botu) adına verilen bir komut reddedildiğinde: (takım, neden).</summary>
        public static event Action<int, string> OnTeamActionRejected;

        // ActAs kapsamında komutu veren takım (0 = yerel oyuncu)
        private static int actingTeamOverride = 0;

        /// <summary>Şu an komutu veren takım (varsayılan: yerel oyuncu).</summary>
        public static int ActingTeam => actingTeamOverride > 0 ? actingTeamOverride : ResourceManager.LocalPlayerActorNumber;

        private static bool IsActingLocal => actingTeamOverride <= 0 || actingTeamOverride == ResourceManager.LocalPlayerActorNumber;

        /// <summary>
        /// Komutları başka bir takım adına vermek için kapsam açar (yalnızca VsAI bot takımı veya yerel oyuncu).
        /// Kapsam kapanınca önceki takım geri yüklenir. Ana iş parçacığında, senkron kullanılır.
        /// </summary>
        public static IDisposable ActAs(int team)
        {
            if (team != ResourceManager.LocalPlayerActorNumber && !TeamContext.IsBotTeam(team))
                throw new InvalidOperationException($"GameCommands.ActAs({team}): only the local player or the VsAI bot team can issue commands.");
            int previous = actingTeamOverride;
            actingTeamOverride = team;
            return new ActingScope(previous);
        }

        private sealed class ActingScope : IDisposable
        {
            private readonly int previous;
            private bool disposed;
            public ActingScope(int previous) { this.previous = previous; }
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                actingTeamOverride = previous;
            }
        }

        /// <summary>Birim komutu veren takıma mı ait? Yerel oyuncu için eski IsMine kontrolü aynen kullanılır.</summary>
        private static bool Owns(Unit u)
        {
            if (u == null) return false;
            return IsActingLocal ? u.IsMine : u.OwnerId == ActingTeam;
        }

        private static bool Owns(Building b)
        {
            if (b == null) return false;
            return IsActingLocal ? b.IsMine : b.OwnerId == ActingTeam;
        }

        private static bool OwnsBuilding(Building b) => Owns(b);

        /// <summary>Komutu veren takımın ekonomisi (yerel oyuncu: eski ResourceManager API'si ile aynı nesne).</summary>
        private static TeamEconomy ActingEconomy =>
            ResourceManager.Instance != null ? ResourceManager.Instance.ForTeam(ActingTeam) : null;

        public static bool CommandsLocked { get; set; } = false;

        private static bool CheckMatchLock()
        {
            if (CommandsLocked || (RTS.Networking.MatchManager.Instance != null && RTS.Networking.MatchManager.Instance.IsMatchEnded))
            {
                Reject("Match has ended, commands are locked.");
                return true;
            }
            return false;
        }

        private static ValidationResult Reject(string reason)
        {
            if (!IsActingLocal)
            {
                // Bot retleri oyuncunun HUD'ına düşmez; bot karar logu (BotDecisionLog) bunları kaydeder
                OnTeamActionRejected?.Invoke(ActingTeam, reason);
                return ValidationResult.Fail(reason);
            }
            Debug.LogWarning($"[GameCommands] Command Rejected: {reason}");
            OnActionRejected?.Invoke(reason);
            return ValidationResult.Fail(reason);
        }

        public const string FirefightingBusyMessage = "Workers are busy fighting the fire!";

        /// <summary>
        /// Yangın söndüren işçileri komut listesinden çıkarır (yangın bitene kadar başka iş alamazlar).
        /// Liste tamamen yangıncılardan oluşuyorsa true döner ve uyarı gösterilir.
        /// </summary>
        private static bool FilterOutFirefighters(ref List<Unit> units)
        {
            if (units == null || units.Count == 0) return false;

            List<Unit> available = null;
            for (int i = 0; i < units.Count; i++)
            {
                if (WorkerGatherer.IsUnitFirefighting(units[i]))
                {
                    if (available == null)
                    {
                        available = new List<Unit>(units.Count);
                        for (int k = 0; k < i; k++) available.Add(units[k]);
                    }
                }
                else if (available != null)
                {
                    available.Add(units[i]);
                }
            }

            if (available == null) return false; // Yangın söndüren yok

            if (available.Count == 0)
            {
                Reject(FirefightingBusyMessage);
                return true;
            }

            units = available;
            return false;
        }

        private static PlayerState GetCurrentPlayerState(int extraQueuedPop = 0)
        {
            if (ResourceManager.Instance != null)
            {
                return ResourceManager.Instance.BuildPlayerState(ActingTeam, extraQueuedPop);
            }
            return PlayerState.CreateWithDefaultCatalog(ActingTeam);
        }

        /// <summary>
        /// 1. HAREKET KOMUTU (RequestMove):
        /// Seçili birimleri spiral formasyonla hedef dünya konumuna/hücresine dağıtır (FAZ 2).
        /// </summary>
        public static ValidationResult RequestMove(List<Unit> units, Vector2 targetWorldPos)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (units == null || units.Count == 0)
                return Reject("No units selected to move.");
            if (FilterOutFirefighters(ref units)) return ValidationResult.Fail(FirefightingBusyMessage);

            PlayerState state = GetCurrentPlayerState();
            bool allOwned = true;
            for (int i = 0; i < units.Count; i++)
            {
                if (!Owns(units[i]))
                {
                    allOwned = false;
                    break;
                }
            }

            Vector2Int centerCell = GridManager.Instance != null
                ? GridManager.Instance.WorldToCell(targetWorldPos)
                : new Vector2Int(Mathf.FloorToInt(targetWorldPos.x), Mathf.FloorToInt(targetWorldPos.y));

            ValidationResult validation = GameActionValidator.ValidateMove(state, units.Count, allOwned, centerCell);
            if (!validation.Ok)
                return Reject(validation.Reason);

            List<Vector2Int> formationCells = UnitMovement.ComputeSpiralFormationCells(centerCell, units.Count);

            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive) continue;

                // Aktif toplama veya saldırı görevini temizle
                WorkerGatherer gatherer = u.GetComponent<WorkerGatherer>();
                if (gatherer != null)
                {
                    gatherer.CancelJobs();
                    gatherer.NotifyPlayerMoveCommand();
                }

                UnitCombat combat = u.GetComponent<UnitCombat>();
                if (combat != null) combat.ClearTarget();

                UnitMovement mv = u.GetComponent<UnitMovement>();
                if (mv != null)
                {
                    mv.MoveToCell(formationCells[i], changeUnitStateToMoving: true, reserveCell: true);
                }
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 2. SALDIRI KOMUTU (RequestAttack):
        /// Seçili birimleri görünür bir düşman birim veya binasına saldırmaya yönlendirir (FAZ 5 & FAZ 6).
        /// </summary>
        public static ValidationResult RequestAttack(List<Unit> attackers, ISelectable target)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (attackers == null || attackers.Count == 0)
                return Reject("No units selected to attack.");
            if (target == null)
                return Reject("Invalid attack target.");
            if (FilterOutFirefighters(ref attackers)) return ValidationResult.Fail(FirefightingBusyMessage);

            PlayerState state = GetCurrentPlayerState();
            bool allOwned = true;
            for (int i = 0; i < attackers.Count; i++)
            {
                if (!Owns(attackers[i]))
                {
                    allOwned = false;
                    break;
                }
            }

            ValidationResult validation = GameActionValidator.ValidateAttack(
                state,
                attackers.Count,
                allOwned,
                target.OwnerId,
                GetVisibilityCheckCell(target),
                target.IsAlive);

            if (!validation.Ok)
                return Reject(validation.Reason);

            // Savunma kulesi: yalnızca izin verilen birim (Medieval: Archer, Sci-Fi: Tank) saldırır;
            // diğer seçili birimler emir almaz ve HUD'da uyarı gösterilir
            List<Unit> blocked = null;
            if (target is Building targetBuilding && targetBuilding.Data != null &&
                targetBuilding.Data.buildingType == BuildingType.DefenseTower)
            {
                List<Unit> allowed = new List<Unit>(attackers.Count);
                for (int i = 0; i < attackers.Count; i++)
                {
                    Unit u = attackers[i];
                    if (u == null || !u.IsAlive) continue;
                    if (UnitCombat.CanUnitAttackBuilding(u, targetBuilding))
                    {
                        allowed.Add(u);
                    }
                    else
                    {
                        if (blocked == null) blocked = new List<Unit>();
                        blocked.Add(u);
                    }
                }

                if (allowed.Count == 0)
                    return Reject(DefenseTowerRules.GetAttackRestrictionMessage(GameModeController.CurrentModeType));

                attackers = allowed;
            }

            for (int i = 0; i < attackers.Count; i++)
            {
                Unit u = attackers[i];
                if (u == null || !u.IsAlive) continue;

                UnitCombat combat = u.GetComponent<UnitCombat>();
                if (combat != null)
                {
                    combat.SetAttackTarget(target);
                }
            }

            if (blocked != null && blocked.Count > 0)
            {
                OnActionRejected?.Invoke(DefenseTowerRules.GetAttackRestrictionMessage(GameModeController.CurrentModeType));
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 3. KAYNAK TOPLAMA KOMUTU (RequestGather):
        /// Seçili işçileri (Worker) belirtilen kaynak düğümünden toplamaya yönlendirir (FAZ 3).
        /// </summary>
        public static ValidationResult RequestGather(List<Unit> workers, ResourceNode node)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (workers == null || workers.Count == 0)
                return Reject("No Worker selected to gather resources.");
            if (node == null)
                return Reject("Invalid resource node.");
            if (FilterOutFirefighters(ref workers)) return ValidationResult.Fail(FirefightingBusyMessage);

            List<WorkerGatherer> gatherers = new List<WorkerGatherer>();
            bool allOwned = true;
            for (int i = 0; i < workers.Count; i++)
            {
                Unit u = workers[i];
                if (u == null) continue;
                if (!Owns(u))
                {
                    allOwned = false;
                    break;
                }
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null) gatherers.Add(wg);
            }

            PlayerState state = GetCurrentPlayerState();
            ValidationResult validation = GameActionValidator.ValidateGather(
                state,
                gatherers.Count,
                allOwned,
                !node.IsDepleted);

            if (!validation.Ok)
                return Reject(validation.Reason);

            for (int i = 0; i < gatherers.Count; i++)
            {
                gatherers[i].StartGathering(node);
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4. BİNA İNŞA KOMUTU (RequestBuild):
        /// Doğrulamadan geçerse maliyeti düşer, binayı inşa halinde (isConstructed=false) oluşturur ve
        /// seçili Worker'ları binayı inşa etmeye gönderir (FAZ 4).
        /// assignWorkers = false iken işçiler binaya gönderilmez (sürükleyerek duvar çizerken yalnızca ilk parçaya gönderilir;
        /// işçiler bitirdikleri duvardan yakındaki inşa halindeki duvara kendiliğinden geçer).
        /// silent = true iken reddedilen hücreler için HUD uyarısı gösterilmez.
        /// </summary>
        public static ValidationResult RequestBuild(List<Unit> workers, BuildingType buildingType, Vector2Int originCell,
            bool assignWorkers = true, bool silent = false)
        {
            ValidationResult Fail(string reason) => silent ? ValidationResult.Fail(reason) : Reject(reason);

            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (workers == null || workers.Count == 0)
                return Fail("At least one Worker must be selected to build.");
            // Kaynak harcanmadan önce: yalnızca yangın söndüren işçiler seçiliyse bina kurulmaz
            if (FilterOutFirefighters(ref workers)) return ValidationResult.Fail(FirefightingBusyMessage);

            int workerOwner = workers[0] != null ? workers[0].OwnerId : -1;
            PlayerState state = GetCurrentPlayerState();

            ValidationResult validation = GameActionValidator.ValidateBuild(state, buildingType, originCell, workerOwner);
            if (!validation.Ok)
                return Fail(validation.Reason);

            BuildingData bData = ResourceManager.Instance != null ? ResourceManager.Instance.GetBuildingData(buildingType) : null;
            int woodCost = bData != null ? bData.woodCost : state.KnownBuildings[buildingType].WoodCost;
            int foodCost = bData != null ? bData.foodCost : state.KnownBuildings[buildingType].FoodCost;
            int goldCost = bData != null ? bData.goldCost : state.KnownBuildings[buildingType].GoldCost;
            Vector2Int footprint = bData != null ? bData.footprint : state.KnownBuildings[buildingType].Footprint;

            // Görünür düşman birimlerinin üzerine bina kurulamaz (kendi birimlerimiz bina doğunca dışarı yürütülür)
            if (HasVisibleEnemyUnitInArea(originCell, footprint, ActingTeam))
            {
                return Fail("Enemy units are in the way.");
            }

            // Tarlalar yürünebilir zemin olduğu için ızgara kontrolü onları yakalamaz; binalar tarlanın üstüne kurulamaz
            if (RTS.Farming.FarmManager.Instance != null && RTS.Farming.FarmManager.Instance.IsAnyPlotInArea(originCell, footprint))
            {
                return Fail("Cannot build on farmland.");
            }

            if (ActingEconomy != null && !ActingEconomy.Spend(woodCost, foodCost, goldCost))
            {
                return Fail("Not enough resources to build.");
            }

            // Binanın dünya merkezini hesapla
            Vector2 worldCenter = new Vector2(
                originCell.x + footprint.x * 0.5f,
                originCell.y + footprint.y * 0.5f);

            string prefabPath = bData != null && !string.IsNullOrEmpty(bData.resourcePrefabPath)
                ? bData.resourcePrefabPath
                : $"Buildings/{buildingType}";

            int localOwnerId = ActingTeam; // bina komutu veren takıma ait olur (yerel oyuncu veya VsAI botu)
            GameObject buildingGo = null;

            if (PhotonNetwork.InRoom)
            {
                buildingGo = PhotonNetwork.Instantiate(
                    prefabPath,
                    new Vector3(worldCenter.x, worldCenter.y, 0f),
                    Quaternion.identity,
                    0,
                    new object[] { localOwnerId, false, originCell.x, originCell.y });
            }
            else
            {
                GameObject prefab = UnityEngine.Resources.Load<GameObject>(prefabPath);
                if (prefab != null)
                {
                    buildingGo = UnityEngine.Object.Instantiate(prefab, new Vector3(worldCenter.x, worldCenter.y, 0f), Quaternion.identity);
                    Building bComp = buildingGo.GetComponent<Building>();
                    if (bComp != null)
                        bComp.InitializeForTest(bData, localOwnerId, originCell, constructed: false);
                }
            }

            if (buildingGo != null)
            {
                Building newBuilding = buildingGo.GetComponent<Building>();
                if (newBuilding != null && assignWorkers)
                {
                    RequestAssistBuild(workers, newBuilding);
                }
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4b. TARLA YERLEŞTİRME KOMUTU (RequestPlaceFarm):
        /// Hücreye odun karşılığında 1x1 tarla koyar (inşaat süresi yoktur). Yan yana konan tarlalar görsel olarak birleşir.
        /// silent = true iken (sürükleyerek tarla döşeme) reddedilen hücreler için HUD uyarısı gösterilmez.
        /// </summary>
        public static ValidationResult RequestPlaceFarm(Vector2Int cell, bool silent = false)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");

            RTS.Farming.FarmManager farms = RTS.Farming.FarmManager.Instance;
            if (farms == null)
                return silent ? ValidationResult.Fail("Farming unavailable.") : Reject("Farming is not available.");

            // Aynı kurallar her takım için: sınır, engel, mevcut tarla, takımın KENDİ keşif durumu
            if (!farms.CanPlaceFarmAt(ActingTeam, cell, out string reason))
                return silent ? ValidationResult.Fail(reason) : Reject(reason);

            int woodCost = RTS.Farming.FarmManager.PlotWoodCost;
            if (ActingEconomy != null && !ActingEconomy.Spend(woodCost, 0, 0))
            {
                const string msg = "Not enough wood for a farm.";
                return silent ? ValidationResult.Fail(msg) : Reject(msg);
            }

            farms.PlaceFarmFor(ActingTeam, cell);
            return ValidationResult.Success();
        }

        /// <summary>
        /// 4c. TARLA İŞİ KOMUTU (RequestFarmWork):
        /// Seçili işçileri tıklanan kendi tarlasında (ve yakınındaki tarlalarda) ekim / hasat yapmaya gönderir.
        /// Yapılacak iş bulunamayan işçiler tarlanın yanına yürür; tarlada iş çıkınca otomatik çalışırlar.
        /// </summary>
        public static ValidationResult RequestFarmWork(List<Unit> workers, RTS.Farming.FarmPlot plot)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (workers == null || workers.Count == 0)
                return Reject("No Worker selected to farm.");
            if (plot == null || RTS.Farming.FarmManager.Instance == null)
                return Reject("Invalid farm.");
            if (IsActingLocal ? !plot.IsMine : plot.OwnerId != ActingTeam)
                return Reject("You can only work on your own farms.");
            if (FilterOutFirefighters(ref workers)) return ValidationResult.Fail(FirefightingBusyMessage);

            List<Unit> idleOnes = new List<Unit>();
            bool clickedPlotTaken = false;
            for (int i = 0; i < workers.Count; i++)
            {
                Unit u = workers[i];
                if (u == null || !u.IsAlive || !Owns(u)) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg == null) continue;

                wg.CancelJobs();
                wg.NotifyPlayerMoveCommand();

                RTS.Farming.FarmPlot job = null;
                if (!clickedPlotTaken && RTS.Farming.FarmManager.PlotNeedsWork(plot) && !plot.IsReservedByOther(wg))
                {
                    job = plot;
                    clickedPlotTaken = true;
                }
                else
                {
                    job = RTS.Farming.FarmManager.Instance.FindFarmJob(u.OwnerId, plot.transform.position, 8f, wg);
                }

                if (job != null)
                {
                    wg.StartFarmWork(job);
                }
                else
                {
                    idleOnes.Add(u);
                }
            }

            if (idleOnes.Count > 0)
            {
                RequestMove(idleOnes, plot.transform.position);
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4d. MADEN İŞÇİSİ KOMUTU (RequestMineWork):
        /// Seçili işçilerden birini (sağ tıklanan) kendi madenine atar. Madende en fazla bir işçi çalışabilir;
        /// atanamayan diğer seçili birimler madenin yanına yürür.
        /// </summary>
        public static ValidationResult RequestMineWork(List<Unit> workers, Mine mine)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (workers == null || workers.Count == 0)
                return Reject("No Worker selected to work in the mine.");
            ValidationResult mineCheck = ValidateOwnOperationalMine(mine);
            if (!mineCheck.Ok) return mineCheck;
            if (FilterOutFirefighters(ref workers)) return ValidationResult.Fail(FirefightingBusyMessage);

            // Seçimde bu madende zaten çalışan işçi varsa başka işçi atanmaz
            WorkerGatherer chosen = null;
            for (int i = 0; i < workers.Count && chosen == null; i++)
            {
                WorkerGatherer wg = GetOwnWorkerGatherer(workers[i]);
                if (wg != null && wg.IsTargetingMine(mine)) chosen = wg;
            }

            if (chosen == null)
            {
                if (mine.HasWorker && mine.AssignedWorker != null)
                    return Reject($"This {MineRules.DisplayName} already has a worker ({MineRules.MaxWorkers}/{MineRules.MaxWorkers}).");

                // Madene en yakın seçili işçi atanır
                float bestDistSq = float.MaxValue;
                Vector2 minePos = mine.transform.position;
                for (int i = 0; i < workers.Count; i++)
                {
                    WorkerGatherer wg = GetOwnWorkerGatherer(workers[i]);
                    if (wg == null) continue;
                    float dSq = ((Vector2)wg.transform.position - minePos).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        chosen = wg;
                    }
                }

                if (chosen == null)
                    return Reject("No selected Worker can work in the mine.");

                chosen.NotifyPlayerMoveCommand();
                if (!chosen.StartMineWork(mine))
                    return Reject($"The worker could not be assigned to the {MineRules.DisplayName}.");
            }

            // Diğer seçili birimler madenin yanına yürür (iş bırakılır)
            List<Unit> others = new List<Unit>();
            for (int i = 0; i < workers.Count; i++)
            {
                Unit u = workers[i];
                if (u != null && u.IsAlive && Owns(u) && u.GetComponent<WorkerGatherer>() != chosen) others.Add(u);
            }
            if (others.Count > 0)
            {
                RequestMove(others, mine.transform.position);
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4e. MADENE İŞÇİ ATA (RequestAssignWorkerToMine):
        /// Maden seçiliyken "Assign Worker" butonu: en yakın boştaki (yoksa en yakın) işçiyi madene gönderir.
        /// </summary>
        public static ValidationResult RequestAssignWorkerToMine(Mine mine)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            ValidationResult mineCheck = ValidateOwnOperationalMine(mine);
            if (!mineCheck.Ok) return mineCheck;

            if (mine.HasWorker && mine.AssignedWorker != null)
                return Reject($"This {MineRules.DisplayName} already has a worker ({MineRules.MaxWorkers}/{MineRules.MaxWorkers}).");

            WorkerGatherer worker = mine.FindBestWorkerToAssign();
            if (worker == null)
                return Reject("No available Worker to assign.");

            worker.NotifyPlayerMoveCommand();
            if (!worker.StartMineWork(mine))
                return Reject($"The worker could not be assigned to the {MineRules.DisplayName}.");

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4f. MADENDEN İŞÇİ ÇIKAR (RequestRemoveMineWorker):
        /// Atanan işçi madenden çıkarılır (üretim durur), işçi girişin önünde boşta bekler.
        /// </summary>
        public static ValidationResult RequestRemoveMineWorker(Mine mine)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (mine == null || mine.Building == null)
                return Reject("Invalid mine.");
            if (!OwnsBuilding(mine.Building))
                return Reject("You can only manage your own mines.");
            if (!mine.HasWorker || mine.AssignedWorker == null)
                return Reject($"There is no worker in this {MineRules.DisplayName}.");

            if (!mine.RemoveWorker())
                return Reject("The worker could not be removed.");

            return ValidationResult.Success();
        }

        private static ValidationResult ValidateOwnOperationalMine(Mine mine)
        {
            if (mine == null || mine.Building == null || !mine.Building.IsAlive)
                return Reject("Invalid mine.");
            if (!OwnsBuilding(mine.Building))
                return Reject("You can only work in your own mines.");
            if (!mine.Building.IsConstructed)
                return Reject($"The {MineRules.DisplayName} is not finished yet.");
            return ValidationResult.Success();
        }

        /// <summary>
        /// 4g. KULEYE ASKER GÖREVLENDİR (RequestGarrisonTower):
        /// Sağ tıkla kendi kulemize tıklandığında seçili uygun askerlerden kuleye en yakını görevlendirilir
        /// (Medieval: Archer, Sci-Fi: Marine / Sniper). Kulede zaten asker varsa reddedilir; diğer seçili birimler kulenin yanına yürür.
        /// </summary>
        public static ValidationResult RequestGarrisonTower(List<Unit> units, DefenseTower tower)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (units == null || units.Count == 0)
                return Reject("No soldier selected.");
            ValidationResult towerCheck = ValidateOwnOperationalTower(tower);
            if (!towerCheck.Ok) return towerCheck;

            // Seçimde bu kuleye zaten giden asker varsa yeni asker atanmaz
            Unit chosen = null;
            for (int i = 0; i < units.Count && chosen == null; i++)
            {
                Unit u = units[i];
                if (u != null && u.IsAlive && Owns(u) && tower.AssignedUnit == u) chosen = u;
            }

            if (chosen == null)
            {
                if (tower.HasSoldier && tower.AssignedUnit != null)
                    return Reject($"This {DefenseTowerRules.DisplayName} already has a soldier ({DefenseTowerRules.MaxGarrison}/{DefenseTowerRules.MaxGarrison}).");

                float bestDistSq = float.MaxValue;
                Vector2 towerPos = tower.transform.position;
                for (int i = 0; i < units.Count; i++)
                {
                    Unit u = units[i];
                    if (u == null || !u.IsAlive || !Owns(u) || u.Data == null) continue;
                    if (!DefenseTowerRules.CanGarrison(u.Data.unitType)) continue;
                    float dSq = ((Vector2)u.transform.position - towerPos).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        chosen = u;
                    }
                }

                if (chosen == null)
                    return Reject(DefenseTowerRules.GetGarrisonRestrictionMessage(GameModeController.CurrentModeType));

                if (!tower.CanAcceptSoldier(chosen, out string reason))
                    return Reject(reason);
                if (!tower.AssignSoldier(chosen))
                    return Reject($"The soldier could not be assigned to the {DefenseTowerRules.DisplayName}.");
            }

            // Diğer seçili birimler kulenin yanına yürür
            List<Unit> others = new List<Unit>();
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u != null && u.IsAlive && Owns(u) && u != chosen) others.Add(u);
            }
            if (others.Count > 0)
            {
                RequestMove(others, tower.transform.position);
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4h. KULEYE ASKER ATA (RequestAssignSoldierToTower):
        /// Kule seçiliyken "Assign Soldier" butonu: en yakın boştaki (yoksa en yakın) uygun askeri kuleye gönderir.
        /// </summary>
        public static ValidationResult RequestAssignSoldierToTower(DefenseTower tower)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            ValidationResult towerCheck = ValidateOwnOperationalTower(tower);
            if (!towerCheck.Ok) return towerCheck;

            if (tower.HasSoldier && tower.AssignedUnit != null)
                return Reject($"This {DefenseTowerRules.DisplayName} already has a soldier ({DefenseTowerRules.MaxGarrison}/{DefenseTowerRules.MaxGarrison}).");

            Unit soldier = tower.FindBestSoldierToAssign();
            if (soldier == null)
                return Reject($"No available {DefenseTowerRules.GetGarrisonUnitLabel(GameModeController.CurrentModeType)} to assign.");

            if (!tower.CanAcceptSoldier(soldier, out string reason))
                return Reject(reason);
            if (!tower.AssignSoldier(soldier))
                return Reject($"The soldier could not be assigned to the {DefenseTowerRules.DisplayName}.");

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4i. KULEDEN ASKERİ GÖREVDEN AL (RequestRemoveTowerSoldier):
        /// Asker kuleden iner (kule ateş etmeyi bırakır) ve kulenin önünde boşta bekler.
        /// </summary>
        public static ValidationResult RequestRemoveTowerSoldier(DefenseTower tower)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (tower == null || tower.Building == null)
                return Reject("Invalid tower.");
            if (!OwnsBuilding(tower.Building))
                return Reject("You can only manage your own towers.");
            if (!tower.HasSoldier || tower.AssignedUnit == null)
                return Reject($"There is no soldier in this {DefenseTowerRules.DisplayName}.");

            if (!tower.RemoveSoldier())
                return Reject("The soldier could not be removed.");

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4i. SAĞLIK MERKEZİNDE İYİLEŞ (RequestHeal):
        /// Sağ tıkla kendi sağlık merkezimize tıklandığında seçili YARALI birimler (eşiğe bakılmaksızın) merkeze gider,
        /// içeri girip tam canla çıkar. Merkezin yeri dolarsa kalanlar ve tam canlı birimler binanın yanına yürür.
        /// (Canı %30'un altına düşen boştaki birimler bunu zaten kendiliğinden yapar: UnitHealSeeker.)
        /// </summary>
        public static ValidationResult RequestHeal(List<Unit> units, HealthCenter center)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (units == null || units.Count == 0)
                return Reject("No unit selected.");
            if (center == null || center.Building == null || !center.Building.IsAlive)
                return Reject("Invalid building.");
            if (!OwnsBuilding(center.Building))
                return Reject($"You can only use your own {HealthCenterRules.DisplayName}.");
            if (!center.Building.IsConstructed)
                return Reject($"The {HealthCenterRules.DisplayName} is not finished yet.");

            int sent = 0;
            bool anyWounded = false;
            List<Unit> others = new List<Unit>();
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || !Owns(u)) continue;
                UnitHealSeeker seeker = u.GetComponent<UnitHealSeeker>();
                bool wounded = u.CurrentHealth < u.MaxHealth;
                anyWounded |= wounded;
                if (wounded && seeker != null && seeker.RequestHealAt(center)) sent++;
                else others.Add(u);
            }

            if (others.Count > 0)
            {
                RequestMove(others, center.transform.position);
            }

            if (sent == 0 && anyWounded)
                return Reject($"The {HealthCenterRules.DisplayName} is full ({HealthCenterRules.Capacity}/{HealthCenterRules.Capacity}).");
            return ValidationResult.Success();
        }

        // =====================================================================
        // 4j-4l. BAKIM: TAMİR / YIKIM / İPTAL (BuildingMaintenanceRules; her iş için tek işçi)
        // =====================================================================

        /// <summary>
        /// 4j. BİNA TAMİRİ (RequestRepair):
        /// Hasarlı kendi tamamlanmış binamızı tamir eder. Tamir ücreti (eksik can oranıyla orantılı) hemen ödenir; seçili
        /// işçilerden binaya en yakını (seçim yoksa / uygun değilse en yakın boştaki işçi) gidip iş süresi boyunca çalışır.
        /// İş yarıda kalırsa yapılmamış kısmın ücreti iade edilir.
        /// </summary>
        public static ValidationResult RequestRepair(Building building, List<Unit> workers = null)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (building == null || !building.IsAlive)
                return Reject("Invalid building.");
            if (!OwnsBuilding(building))
                return Reject("You can only repair your own buildings.");

            ResourceCost cost = building.RepairCost;
            TeamEconomy eco = ActingEconomy;
            PlayerState state = GetCurrentPlayerState();
            string error = BuildingMaintenanceRules.ValidateRepair(building.IsAlive, building.IsConstructed, building.IsOnFire,
                building.MaintenanceJob, building.CurrentHealth, building.MaxHealth, cost, state.Wood, state.Food, state.Gold);
            if (error != null) return Reject(error);

            WorkerGatherer worker = PickMaintenanceWorker(building, workers);
            if (worker == null)
                return Reject("No available Worker to repair.");

            if (eco != null && !eco.Spend(cost.Wood, cost.Food, cost.Gold))
                return Reject("Not enough resources to repair!");

            worker.NotifyPlayerMoveCommand();
            if (!worker.StartMaintenance(building, BuildingMaintenanceJob.Repair, cost))
            {
                if (eco != null) eco.Add(cost.Wood, cost.Food, cost.Gold);
                return Reject("The worker could not start the repair.");
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 4k. BİNA YIKIMI (RequestDemolish):
        /// Town Center dışındaki kendi tamamlanmış binamızı yıkar: bir işçi gidip iş süresi boyunca çalışır, bitince
        /// kurulum maliyetinin %50'si iade edilir ve bina kaldırılır. İş bitmeden iptal edilirse bina olduğu gibi kalır.
        /// </summary>
        public static ValidationResult RequestDemolish(Building building, List<Unit> workers = null)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (building == null || !building.IsAlive)
                return Reject("Invalid building.");
            if (!OwnsBuilding(building))
                return Reject("You can only demolish your own buildings.");

            BuildingType type = building.Data != null ? building.Data.buildingType : BuildingType.None;
            string error = BuildingMaintenanceRules.ValidateDemolish(type, building.IsAlive, building.IsConstructed,
                building.IsOnFire, building.MaintenanceJob, building.TrainingQueue.Count);
            if (error != null) return Reject(error);

            WorkerGatherer worker = PickMaintenanceWorker(building, workers);
            if (worker == null)
                return Reject("No available Worker to demolish.");

            worker.NotifyPlayerMoveCommand();
            if (!worker.StartMaintenance(building, BuildingMaintenanceJob.Demolish, new ResourceCost(0, 0, 0)))
                return Reject("The worker could not start the demolition.");

            return ValidationResult.Success();
        }

        /// <summary>4l. BAKIM İPTALİ: yürüyen tamir (kalan ücret iade) veya yıkım (bina kalır) iptal edilir; işçi boşta kalır.</summary>
        public static ValidationResult RequestCancelMaintenance(Building building)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (building == null || !building.IsAlive)
                return Reject("Invalid building.");
            if (!OwnsBuilding(building))
                return Reject("You can only manage your own buildings.");
            if (!building.HasMaintenanceJob)
                return Reject("No repair or demolition is in progress.");

            building.CancelMaintenance();
            return ValidationResult.Success();
        }

        /// <summary>
        /// Bakım işçisi seçimi: verilen (seçili) işçilerden binaya en yakın uygun olan; uygun yoksa komutu veren takımın en
        /// yakın boştaki, o da yoksa en yakın meşgul işçisi. Yangın söndüren, madende çalışan, başka bakım işi yapan,
        /// iyileşmeye giden ve binanın içindeki işçiler seçilmez.
        /// </summary>
        public static WorkerGatherer PickMaintenanceWorker(Building building, List<Unit> preferred = null)
        {
            if (building == null) return null;
            Vector2 from = building.transform.position;

            WorkerGatherer Best(IEnumerable<Unit> pool, bool idleOnly)
            {
                WorkerGatherer best = null;
                float bestDistSq = float.MaxValue;
                foreach (Unit u in pool)
                {
                    WorkerGatherer wg = GetOwnWorkerGatherer(u);
                    if (wg == null || !u.HasAuthority || wg.IsMining || wg.IsDoingMaintenance || u.IsHiddenInBuilding) continue;
                    if (UnitHealSeeker.IsUnitBusyHealing(u)) continue;
                    if (idleOnly && u.State != UnitState.Idle) continue;
                    float dSq = ((Vector2)u.transform.position - from).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        best = wg;
                    }
                }
                return best;
            }

            if (preferred != null && preferred.Count > 0)
            {
                WorkerGatherer chosen = Best(preferred, idleOnly: false);
                if (chosen != null) return chosen;
            }

            IReadOnlyList<Unit> own = Unit.GetUnitsByOwner(ActingTeam);
            return Best(own, idleOnly: true) ?? Best(own, idleOnly: false);
        }

        private static ValidationResult ValidateOwnOperationalTower(DefenseTower tower)
        {
            if (tower == null || tower.Building == null || !tower.Building.IsAlive)
                return Reject("Invalid tower.");
            if (!OwnsBuilding(tower.Building))
                return Reject("You can only manage your own towers.");
            if (!tower.Building.IsConstructed)
                return Reject($"The {DefenseTowerRules.DisplayName} is not finished yet.");
            return ValidationResult.Success();
        }

        private static WorkerGatherer GetOwnWorkerGatherer(Unit u)
        {
            if (u == null || !u.IsAlive || !Owns(u)) return null;
            WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
            return wg != null && !wg.IsFirefighting ? wg : null;
        }

        /// <summary>
        /// Saldırı doğrulamasında sis kontrolü için kullanılacak hücre.
        /// Binalarda yalnızca sol-alt hücreye bakmak, kısmen görünen binalara saldırıyı reddediyordu;
        /// footprint'in görünen herhangi bir hücresi kullanılır (UnitCombat ile aynı kural).
        /// </summary>
        private static Vector2Int GetVisibilityCheckCell(ISelectable target)
        {
            if (target is Building b && RTS.Fog.VisibilityService.Instance != null)
            {
                Vector2Int bl = b.BottomLeftCell;
                Vector2Int fp = b.Footprint;
                for (int dx = 0; dx < fp.x; dx++)
                {
                    for (int dy = 0; dy < fp.y; dy++)
                    {
                        Vector2Int c = new Vector2Int(bl.x + dx, bl.y + dy);
                        if (RTS.Fog.VisibilityService.Instance.IsCellVisible(ActingTeam, c))
                            return c;
                    }
                }
            }
            return target.GridCell;
        }

        /// <summary>
        /// Verilen footprint alanında yerel oyuncunun gördüğü bir düşman birimi var mı?
        /// </summary>
        public static bool HasVisibleEnemyUnitInArea(Vector2Int originCell, Vector2Int footprint)
        {
            return HasVisibleEnemyUnitInArea(originCell, footprint, ResourceManager.LocalPlayerActorNumber);
        }

        /// <summary>Verilen takımın GÖRDÜĞÜ bir düşman birimi footprint alanında mı?</summary>
        public static bool HasVisibleEnemyUnitInArea(Vector2Int originCell, Vector2Int footprint, int viewerTeam)
        {
            if (RTS.Fog.VisibilityService.Instance == null)
                return false;

            List<Unit> enemies = RTS.Fog.VisibilityService.Instance.GetVisibleEnemyUnits(viewerTeam);
            for (int i = 0; i < enemies.Count; i++)
            {
                Unit e = enemies[i];
                if (e == null || !e.IsAlive) continue;
                Vector2Int c = e.GridCell;
                if (c.x >= originCell.x && c.x < originCell.x + footprint.x &&
                    c.y >= originCell.y && c.y < originCell.y + footprint.y)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Sağ tıkla kendi tamamlanmamış binasına tıkladığında seçili işçileri inşaata yönlendirir (FAZ 2 & FAZ 4).
        /// </summary>
        public static ValidationResult RequestAssistBuild(List<Unit> workers, Building unfinishedBuilding)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (unfinishedBuilding == null || !unfinishedBuilding.IsAlive)
                return Reject("Invalid building.");
            if (!Owns(unfinishedBuilding))
                return Reject("You can only construct your own buildings.");
            if (unfinishedBuilding.IsConstructed)
                return Reject("This building is already constructed.");
            if (FilterOutFirefighters(ref workers)) return ValidationResult.Fail(FirefightingBusyMessage);

            int sentCount = 0;
            for (int i = 0; i < workers.Count; i++)
            {
                Unit u = workers[i];
                if (u == null || !u.IsAlive || !Owns(u)) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null)
                {
                    wg.StartBuilding(unfinishedBuilding);
                    sentCount++;
                }
            }

            if (sentCount == 0)
                return Reject("No selected Worker found to construct.");

            return ValidationResult.Success();
        }

        /// <summary>
        /// 5. BİRİM EĞİTİM KOMUTU (RequestTrainUnit):
        /// Seçili binada birim üretimini doğrular, kaynağı düşer ve üretim kuyruğuna ekler (FAZ 4).
        /// </summary>
        public static ValidationResult RequestTrainUnit(Building producerBuilding, UnitType unitType, int count = 1)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (producerBuilding == null)
                return Reject("No building selected for training.");
            if (!IsActingLocal && !Owns(producerBuilding))
                return Reject("This building does not belong to you.");
            if (producerBuilding.IsBeingDemolished)
                return Reject("This building is being demolished.");

            if (producerBuilding.TrainingQueue.Count + count > Building.MaxTrainingQueueSize)
            {
                return Reject($"Training queue is full! (Max {Building.MaxTrainingQueueSize})");
            }

            // Oyuncunun TÜM binalarının kuyruklarında bekleyen birimlerin nüfus yükünü hesaba kat
            // (yalnızca seçili binaya bakmak, farklı binalarda nüfus sınırının aşılmasına izin veriyordu)
            int queuedPop = Building.GetQueuedPopulation(producerBuilding.OwnerId);
            PlayerState state = GetCurrentPlayerState(queuedPop);

            BuildingType bType = producerBuilding.Data != null ? producerBuilding.Data.buildingType : BuildingType.None;
            ValidationResult validation = GameActionValidator.ValidateTrainUnit(
                state,
                unitType,
                count,
                bType,
                producerBuilding.IsConstructed,
                producerBuilding.OwnerId);

            if (!validation.Ok)
                return Reject(validation.Reason);

            UnitSpec spec = state.KnownUnits[unitType];
            int totalWood = spec.WoodCost * count;
            int totalFood = spec.FoodCost * count;
            int totalGold = spec.GoldCost * count;

            if (ActingEconomy != null && !ActingEconomy.Spend(totalWood, totalFood, totalGold))
            {
                return Reject("Not enough resources!");
            }

            for (int i = 0; i < count; i++)
            {
                producerBuilding.EnqueueUnitTraining(unitType);
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// 6. TEKNOLOJİ ARAŞTIRMA KOMUTU (RequestResearch):
        /// Seçili binada teknoloji araştırmasını doğrular, maliyeti düşer ve ResearchManager'ı başlatır (FAZ 5).
        /// </summary>
        public static ValidationResult RequestResearch(Building researcherBuilding, TechType techType)
        {
            if (CheckMatchLock()) return ValidationResult.Fail("Match ended.");
            if (researcherBuilding == null)
                return Reject("No building selected for research.");
            if (!Owns(researcherBuilding) || !researcherBuilding.IsConstructed)
                return Reject("Building must belong to you and be completed.");
            if (researcherBuilding.IsBeingDemolished)
                return Reject("This building is being demolished.");

            PlayerState state = GetCurrentPlayerState();
            BuildingType bType = researcherBuilding.Data != null ? researcherBuilding.Data.buildingType : BuildingType.None;
            bool alreadyResearching = ResearchManager.Instance != null && ResearchManager.Instance.IsResearchingFor(ActingTeam);

            ValidationResult validation = GameActionValidator.ValidateResearch(
                state,
                techType,
                bType,
                alreadyResearching);

            if (!validation.Ok)
                return Reject(validation.Reason);

            TechSpec spec = state.KnownTechs[techType];
            if (ActingEconomy != null && !ActingEconomy.Spend(spec.WoodCost, spec.FoodCost, spec.GoldCost))
            {
                return Reject("Not enough resources for research!");
            }

            if (ResearchManager.Instance != null)
            {
                ResearchManager.Instance.StartResearchForTeam(ActingTeam, techType, researcherBuilding, spec.WoodCost, spec.FoodCost, spec.GoldCost);
            }

            return ValidationResult.Success();
        }
    }
}

