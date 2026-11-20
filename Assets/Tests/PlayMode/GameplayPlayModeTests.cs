#if RTS_PLAYMODE_TESTS
// Gerçek oynanış entegrasyon testleri: Game sahnesi yüklenir (GameBootstrap offline oda kurar) ve çekirdek döngüler
// oyuncunun komut yolundan (GameCommands → GameActionValidator) uçtan uca doğrulanır:
//   açılış spawn'ı → kaynak toplama → inşaat → birim eğitimi → sis (fog) → savaş → kazanma koşulu.
//
// Bu dosya RTS_PLAYMODE_TESTS scripting define'ı olmadan derlenmez: ana projede playModeTestRunnerEnabled kapalıdır ve
// Assembly-CSharp, UnityEngine.TestRunner'ı referans almaz. Testler, Assets + ProjectSettings'in kopyalandığı ve
// ProjectSettings.asset'te hem playModeTestRunnerEnabled: 1 hem de Standalone define'larına RTS_PLAYMODE_TESTS
// eklendiği ayrı bir test projesinde şu komutla koşar:
//   Unity.exe -batchmode -projectPath <kopya> -runTests -testPlatform PlayMode -testResults <xml> -logFile <log>
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Photon.Pun;
using RTS.Buildings;
using RTS.Core;
using RTS.Fog;
using RTS.Networking;
using RTS.Resources;
using RTS.Units;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RTS.Tests
{
    [TestFixture]
    public class GameplayPlayModeTests
    {
        private const float TimeScale = 10f;

        private static int LocalId => ResourceManager.LocalPlayerActorNumber;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            yield break;
        }

        // ------------------------------------------------------------------------------------------ yardımcılar
        /// <summary>Game sahnesini istenen maç türüyle yükler ve açılış spawn'ı tamamlanana kadar bekler.</summary>
        private static IEnumerator LoadGame(bool vsAi)
        {
            Time.timeScale = 1f;
            // Önceki test offline odayı kurduysa maç türü oda özelliğiyle seçilir (GameBootstrap okur)
            if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable
                {
                    { TeamContext.MatchTypePropertyKey, vsAi ? TeamContext.MatchTypeVsAI : "Normal" }
                });
            }
            SceneManager.LoadScene("Game");
            yield return null; // Awake/Start

            // İlk yüklemede oda özelliği yoktu: GameBootstrap test odasını Inspector varsayılanıyla (offlineTestVsAI)
            // kurdu. Maç türü istenenden farklıysa özelliği yazıp sahneyi bir kez daha kur.
            if (TeamContext.IsVsAI != vsAi && PhotonNetwork.InRoom)
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable
                {
                    { TeamContext.MatchTypePropertyKey, vsAi ? TeamContext.MatchTypeVsAI : "Normal" }
                });
                SceneManager.LoadScene("Game");
                yield return null;
            }

            yield return WaitFor(() =>
                GameBootstrap.Instance != null &&
                Building.GetBuildingsByOwner(LocalId).Count > 0 &&
                Unit.GetUnitsByOwner(LocalId).Count >= 5 &&
                (!vsAi || Building.GetBuildingsByOwner(TeamContext.BotTeam).Count > 0),
                30f, "initial spawn (TownCenter + 3 Worker + 2 Spearman)");
            Time.timeScale = TimeScale;
        }

        private static IEnumerator WaitFor(Func<bool> condition, float gameSeconds, string what)
        {
            float deadline = Time.time + gameSeconds;
            float realDeadline = Time.realtimeSinceStartup + Mathf.Max(30f, gameSeconds * 2f);
            while (!condition())
            {
                if (Time.time > deadline || Time.realtimeSinceStartup > realDeadline)
                    Assert.Fail($"Timed out waiting for: {what}");
                yield return null;
            }
        }

        private static Building OwnTownCenter(int owner)
        {
            foreach (Building b in Building.GetBuildingsByOwner(owner))
                if (b != null && b.IsAlive && b.Data != null && b.Data.buildingType == BuildingType.TownCenter) return b;
            return null;
        }

        private static List<Unit> OwnUnits(int owner, UnitType type)
        {
            List<Unit> list = new List<Unit>();
            foreach (Unit u in Unit.GetUnitsByOwner(owner))
                if (u != null && u.IsAlive && u.Data != null && u.Data.unitType == type) list.Add(u);
            return list;
        }

        private static ResourceNode NearestNode(ResourceType type, Vector2 near)
        {
            ResourceNode best = null;
            float bestSq = float.MaxValue;
            foreach (KeyValuePair<int, ResourceNode> kv in ResourceSpawner.Instance.ActiveNodes)
            {
                ResourceNode n = kv.Value;
                if (n == null || n.IsDepleted || n.ResourceType != type) continue;
                float sq = ((Vector2)n.transform.position - near).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = n; }
            }
            return best;
        }

        // ------------------------------------------------------------------------------------------ 1) açılış
        [UnityTest]
        public IEnumerator Bootstrap_Offline_SpawnsBaseUnitsResourcesAndManagers()
        {
            yield return LoadGame(vsAi: false);

            Building tc = OwnTownCenter(LocalId);
            Assert.IsNotNull(tc, "TownCenter spawned");
            Assert.IsTrue(tc.IsConstructed, "TownCenter starts constructed");
            Assert.AreEqual(3, OwnUnits(LocalId, UnitType.Worker).Count, "3 starting Workers");
            Assert.AreEqual(2, OwnUnits(LocalId, UnitType.Spearman).Count, "2 starting Spearmen");

            ResourceManager rm = ResourceManager.Instance;
            Assert.IsNotNull(rm);
            Assert.AreEqual(5, rm.CurrentPopulation, "population = 3 Workers + 2 Spearmen");
            Assert.Greater(rm.MaxPopulation, 0, "population cap from TownCenter");
            Assert.Greater(rm.Wood + rm.Food + rm.Gold, 0, "starting resources");

            Assert.IsNotNull(GridManager.Instance, "GridManager");
            Assert.IsNotNull(VisibilityService.Instance, "VisibilityService");
            Assert.IsNotNull(MatchManager.Instance, "MatchManager");
            Assert.IsFalse(MatchManager.Instance.IsMatchEnded, "match running");
            Assert.Greater(ResourceSpawner.Instance.ActiveNodes.Count, 0, "resource nodes spawned from the shared seed");
        }

        // ------------------------------------------------------------------------------------------ 2) toplama
        [UnityTest]
        public IEnumerator Worker_GatherOrder_DepositsWoodIntoEconomy()
        {
            yield return LoadGame(vsAi: false);
            ResourceManager rm = ResourceManager.Instance;
            int woodBefore = rm.Wood;

            List<Unit> workers = OwnUnits(LocalId, UnitType.Worker);
            Building tc = OwnTownCenter(LocalId);
            ResourceNode wood = NearestNode(ResourceType.Wood, tc.transform.position);
            Assert.IsNotNull(wood, "a wood node exists near the base");

            ValidationResult r = GameCommands.RequestGather(workers, wood);
            Assert.IsTrue(r.Ok, "gather order accepted: " + r.Reason);

            // İşçi düğüme yürür, toplar, şehir merkezine bırakır → takım ekonomisindeki odun artar
            yield return WaitFor(() => rm.Wood > woodBefore, 120f, "first wood deposit");
            Assert.Greater(rm.Wood, woodBefore);
        }

        // ------------------------------------------------------------------------------------------ 3) inşaat
        [UnityTest]
        public IEnumerator Build_House_SpendsWoodAndRaisesPopulationCap()
        {
            yield return LoadGame(vsAi: false);
            ResourceManager rm = ResourceManager.Instance;
            int woodBefore = rm.Wood;
            int capBefore = rm.MaxPopulation;
            int housesBefore = 0;
            foreach (Building b in Building.GetBuildingsByOwner(LocalId))
                if (b.Data != null && b.Data.buildingType == BuildingType.House) housesBefore++;

            List<Unit> workers = OwnUnits(LocalId, UnitType.Worker);
            Building tc = OwnTownCenter(LocalId);
            Vector2Int center = tc.BottomLeftCell + tc.Footprint / 2;

            // Üssün çevresinde validator'ın kabul ettiği ilk hücreye kur (reddedilen deneme durum değiştirmez)
            bool placed = false;
            for (int radius = 3; radius <= 12 && !placed; radius++)
            {
                for (int dx = -radius; dx <= radius && !placed; dx++)
                {
                    for (int dy = -radius; dy <= radius && !placed; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;
                        placed = GameCommands.RequestBuild(workers, BuildingType.House,
                            new Vector2Int(center.x + dx, center.y + dy), silent: true).Ok;
                    }
                }
            }
            Assert.IsTrue(placed, "a build site near the base was accepted");
            Assert.Less(rm.Wood, woodBefore, "wood cost paid on placement");

            yield return WaitFor(() =>
            {
                int built = 0;
                foreach (Building b in Building.GetBuildingsByOwner(LocalId))
                    if (b.Data != null && b.Data.buildingType == BuildingType.House && b.IsConstructed) built++;
                return built > housesBefore;
            }, 180f, "house construction completed by the workers");
            Assert.Greater(rm.MaxPopulation, capBefore, "population cap raised by the finished House");
        }

        // ------------------------------------------------------------------------------------------ 3b) AI planında iki inşaat
        /// <summary>
        /// Onaylanan AI planında art arda iki BUILD: ikinci madde birincinin işçilerini çekmemeli; iki bina da tamamlanır.
        /// (Hata: tüm işçiler toplarken 1. madde iki işçiyi alıyor, 2. madde "meşgul" listesinden aynı iki işçiyi geri
        /// alıyordu; ilk şantiye işçisiz yarım kalıyordu.)
        /// </summary>
        [UnityTest]
        public IEnumerator AiPlan_TwoBuildActions_BothBuildingsComplete()
        {
            yield return LoadGame(vsAi: false);
            int housesBefore = 0;
            foreach (Building b in Building.GetBuildingsByOwner(LocalId))
                if (b.Data != null && b.Data.buildingType == BuildingType.House) housesBefore++;

            // Tüm işçiler meşgul (odun topluyor): boşta işçi yok
            List<Unit> workers = OwnUnits(LocalId, UnitType.Worker);
            Building tc = OwnTownCenter(LocalId);
            ResourceNode wood = NearestNode(ResourceType.Wood, tc.transform.position);
            Assert.IsTrue(GameCommands.RequestGather(workers, wood).Ok, "gather order accepted");
            yield return null;

            RTS.AI.AiAction House() => new RTS.AI.AiAction { action_type = "BUILD", building_type = "House", reason = "test" };
            RTS.AI.AiPlanSession session = new RTS.AI.AiPlanSession("playmode-two-builds",
                new List<RTS.AI.AiAction> { House(), House() }, "test", _ => { });
            RTS.AI.GameCommandsAiGateway gateway = new RTS.AI.GameCommandsAiGateway();
            Assert.IsTrue(session.Begin(new List<bool> { true, true }, true));

            yield return WaitFor(() =>
            {
                session.Step(gateway, Time.time);
                int built = 0;
                foreach (Building b in Building.GetBuildingsByOwner(LocalId))
                    if (b.Data != null && b.Data.buildingType == BuildingType.House && b.IsConstructed) built++;
                return !session.IsRunning && built >= housesBefore + 2;
            }, 240f, "both planned houses constructed");

            Assert.AreEqual(RTS.AI.AiPlanItemStatus.Applied, session.Results[0].Status, session.Results[0].Reason);
            Assert.AreEqual(RTS.AI.AiPlanItemStatus.Applied, session.Results[1].Status, session.Results[1].Reason);
        }

        /// <summary>
        /// AI planının başlattığı inşaat yarım kalırsa (inşaatçılar başka işe çekildi / öldü) en yakın boştaki TEK işçi
        /// kendiliğinden şantiyeye gider ve binayı bitirir (Building.TickAbandonedConstruction).
        /// </summary>
        [UnityTest]
        public IEnumerator AiPlan_AbandonedConstruction_ExactlyOneIdleWorkerResumesIt()
        {
            yield return LoadGame(vsAi: false);
            if (RTS.Disasters.DisasterManager.Instance != null) RTS.Disasters.DisasterManager.Instance.enabled = false;

            RTS.AI.AiPlanSession session = new RTS.AI.AiPlanSession("playmode-abandoned-build",
                new List<RTS.AI.AiAction> { new RTS.AI.AiAction { action_type = "BUILD", building_type = "House", reason = "test" } },
                "test", _ => { });
            Assert.IsTrue(session.Begin(new List<bool> { true }, true));
            Assert.IsTrue(session.Step(new RTS.AI.GameCommandsAiGateway(), Time.time), "single item applied at once");
            Assert.AreEqual(RTS.AI.AiPlanItemStatus.Applied, session.Results[0].Status, session.Results[0].Reason);

            Building house = null;
            foreach (Building b in Building.GetBuildingsByOwner(LocalId))
                if (b.Data != null && b.Data.buildingType == BuildingType.House && !b.IsConstructed) house = b;
            Assert.IsNotNull(house, "planned house site");

            List<Unit> Builders()
            {
                List<Unit> list = new List<Unit>();
                foreach (Unit u in OwnUnits(LocalId, UnitType.Worker))
                    if (u.GetComponent<WorkerGatherer>().ConstructionTarget == house) list.Add(u);
                return list;
            }

            yield return WaitFor(() => house.ConstructionProgress > 0.05f, 60f, "construction started");

            // İnşaatı yarıda bırak: inşaatçılar oyuncu emriyle şehir merkezinin yanına yürür (iş iptal olur)
            List<Unit> builders = Builders();
            Assert.Greater(builders.Count, 0);
            Assert.IsTrue(GameCommands.RequestMove(builders, OwnTownCenter(LocalId).transform.position).Ok);
            yield return null;
            Assert.AreEqual(0, Builders().Count, "site abandoned");
            float progressWhenAbandoned = house.ConstructionProgress;
            Assert.Less(progressWhenAbandoned, 1f);

            yield return WaitFor(() => Builders().Count > 0, 30f, "an idle worker resumes the abandoned construction");
            float until = Time.time + 3f;
            while (Time.time < until && !house.IsConstructed)
            {
                Assert.LessOrEqual(Builders().Count, 1, "only ONE idle worker is sent");
                yield return null;
            }

            yield return WaitFor(() => house.IsConstructed, 180f, "abandoned house completed");
            Assert.Greater(house.ConstructionProgress, progressWhenAbandoned);
        }

        /// <summary>BUILD'den sonraki REPAIR maddesi tamir işçisini şantiyedeki işçilerden almaz.</summary>
        [UnityTest]
        public IEnumerator AiPlan_BuildThenRepair_RepairDoesNotTakeBuilders()
        {
            yield return LoadGame(vsAi: false);
            Building tc = OwnTownCenter(LocalId);
            List<Unit> workers = OwnUnits(LocalId, UnitType.Worker);
            Assert.IsTrue(GameCommands.RequestGather(workers, NearestNode(ResourceType.Wood, tc.transform.position)).Ok);
            yield return null;
            tc.RequestDamageFromAttacker(Mathf.Max(1, tc.MaxHealth / 10));
            yield return null;

            RTS.AI.AiPlanSession session = new RTS.AI.AiPlanSession("playmode-build-repair", new List<RTS.AI.AiAction>
            {
                new RTS.AI.AiAction { action_type = "BUILD", building_type = "House", reason = "test" },
                new RTS.AI.AiAction { action_type = "REPAIR", building_type = "TownCenter", reason = "test" },
            }, "test", _ => { });
            Assert.IsTrue(session.Begin(new List<bool> { true, true }, true));
            session.Step(new RTS.AI.GameCommandsAiGateway(), Time.time);

            Assert.AreEqual(RTS.AI.AiPlanItemStatus.Applied, session.Results[0].Status, session.Results[0].Reason);
            Assert.AreEqual(RTS.AI.AiPlanItemStatus.Applied, session.Results[1].Status, session.Results[1].Reason);
            int builders = 0, repairers = 0;
            foreach (Unit w in workers)
            {
                WorkerGatherer wg = w.GetComponent<WorkerGatherer>();
                if (wg.ConstructionTarget != null) builders++;
                if (wg.IsDoingMaintenance) repairers++;
                Assert.IsFalse(wg.ConstructionTarget != null && wg.IsDoingMaintenance);
            }
            Assert.AreEqual(2, builders, "both House builders stay on the construction site");
            Assert.AreEqual(1, repairers, "the third worker repairs the Town Center");
        }

        /// <summary>ATTACK'tan sonraki MOVE_GROUP saldıran askeri geri çekmez; yalnızca kalan askerleri taşır.</summary>
        [UnityTest]
        public IEnumerator AiPlan_AttackThenMoveGroup_AttackerKeepsAttacking()
        {
            yield return LoadGame(vsAi: true);
            VisibilityService vis = VisibilityService.Instance;
            Building enemyTc = OwnTownCenter(TeamContext.BotTeam);
            List<Unit> army = OwnUnits(LocalId, UnitType.Spearman);
            Assert.GreaterOrEqual(army.Count, 2, "two starting Spearmen");
            Assert.IsTrue(GameCommands.RequestMove(army, enemyTc.transform.position).Ok);

            ISelectable target = null;
            yield return WaitFor(() =>
            {
                foreach (Unit e in vis.GetVisibleEnemyUnits(LocalId))
                    if (e != null && e.IsAlive) { target = e; return true; }
                foreach (Building b in vis.GetVisibleEnemyBuildings(LocalId))
                    if (b != null && b.IsAlive) { target = b; return true; }
                return false;
            }, 240f, "an enemy becomes visible");
            army.RemoveAll(u => u == null || !u.IsAlive);
            Assume.That(army.Count >= 2, "both Spearmen survived the approach");

            string enemyZone = RTS.AI.AiSnapshotBuilder.RegionOf(target.GridCell);
            string homeZone = RTS.AI.AiSnapshotBuilder.RegionOf(OwnTownCenter(LocalId).GridCell);
            RTS.AI.AiPlanSession session = new RTS.AI.AiPlanSession("playmode-attack-move", new List<RTS.AI.AiAction>
            {
                new RTS.AI.AiAction { action_type = "ATTACK", target_zone = enemyZone, count = 1, reason = "test" },
                new RTS.AI.AiAction { action_type = "MOVE_GROUP", target_zone = homeZone, reason = "test" },
            }, "test", _ => { });
            Assert.IsTrue(session.Begin(new List<bool> { true, true }, true));
            session.Step(new RTS.AI.GameCommandsAiGateway(), Time.time);

            Assert.AreEqual(RTS.AI.AiPlanItemStatus.Applied, session.Results[0].Status, session.Results[0].Reason);
            Assert.AreEqual(RTS.AI.AiPlanItemStatus.Applied, session.Results[1].Status, session.Results[1].Reason);
            int attacking = 0, moving = 0;
            foreach (Unit u in army)
            {
                if (u.State == UnitState.Attacking) attacking++;
                else if (u.State == UnitState.Moving) moving++;
            }
            Assert.AreEqual(1, attacking, "the ATTACK item's Spearman keeps attacking");
            Assert.AreEqual(army.Count - 1, moving, "MOVE_GROUP moves only the remaining Spearmen");
        }

        // ------------------------------------------------------------------------------------------ 4) eğitim
        [UnityTest]
        public IEnumerator Train_Worker_AtTownCenter_SpendsFoodAndSpawnsUnit()
        {
            yield return LoadGame(vsAi: false);
            ResourceManager rm = ResourceManager.Instance;
            int foodBefore = rm.Food;
            int workersBefore = OwnUnits(LocalId, UnitType.Worker).Count;
            int popBefore = rm.CurrentPopulation;

            Building tc = OwnTownCenter(LocalId);
            ValidationResult r = GameCommands.RequestTrainUnit(tc, UnitType.Worker, 1);
            Assert.IsTrue(r.Ok, "train order accepted: " + r.Reason);
            Assert.Less(rm.Food, foodBefore, "food cost paid when queued");
            Assert.AreEqual(1, tc.TrainingQueue.Count, "unit entered the training queue");

            yield return WaitFor(() => OwnUnits(LocalId, UnitType.Worker).Count > workersBefore, 120f, "worker trained");
            Assert.AreEqual(popBefore + 1, rm.CurrentPopulation, "population grew with the new unit");
        }

        // ------------------------------------------------------------------------------------------ 5) sis (fog)
        [UnityTest]
        public IEnumerator FogOfWar_EnemyTownCenter_IsHiddenAtMatchStart()
        {
            yield return LoadGame(vsAi: true);

            Building enemyTc = OwnTownCenter(TeamContext.BotTeam);
            Assert.IsNotNull(enemyTc, "VsAI bot base spawned");
            Assert.AreEqual(FogState.Hidden, VisibilityService.Instance.GetCellFogState(LocalId, enemyTc.GridCell),
                "enemy base cell starts under fog for the local player");
            Assert.AreEqual(0, VisibilityService.Instance.GetVisibleEnemyBuildings(LocalId).Count,
                "no enemy building visible before scouting");
            // Simetri: bot da insan üssünü göremez
            Building ownTc = OwnTownCenter(LocalId);
            Assert.AreEqual(FogState.Hidden, VisibilityService.Instance.GetCellFogState(TeamContext.BotTeam, ownTc.GridCell),
                "local base cell starts under fog for the bot team");
        }

        // ------------------------------------------------------------------------------------------ 6) savaş
        [UnityTest]
        public IEnumerator Combat_MoveToEnemyBase_AttackVisibleTarget_DealsDamage()
        {
            yield return LoadGame(vsAi: true);
            VisibilityService vis = VisibilityService.Instance;
            Building enemyTc = OwnTownCenter(TeamContext.BotTeam);
            List<Unit> army = OwnUnits(LocalId, UnitType.Spearman);
            Assert.GreaterOrEqual(army.Count, 1, "starting army exists");

            // Görünmeyen hedefe doğrudan saldırı yolu yoktur: önce ordu düşman üssüne doğru yürütülür (keşif)
            ValidationResult move = GameCommands.RequestMove(army, enemyTc.transform.position);
            Assert.IsTrue(move.Ok, "move order accepted: " + move.Reason);

            ISelectable target = null;
            yield return WaitFor(() =>
            {
                foreach (Unit e in vis.GetVisibleEnemyUnits(LocalId))
                    if (e != null && e.IsAlive) { target = e; return true; }
                foreach (Building b in vis.GetVisibleEnemyBuildings(LocalId))
                    if (b != null && b.IsAlive) { target = b; return true; }
                return false;
            }, 240f, "an enemy becomes visible while approaching the bot base");

            int healthBefore = target is Unit tu ? tu.CurrentHealth : ((Building)target).CurrentHealth;
            army.RemoveAll(u => u == null || !u.IsAlive);
            Assert.GreaterOrEqual(army.Count, 1, "at least one attacker survived the approach");
            ValidationResult attack = GameCommands.RequestAttack(new List<Unit>(army), target);
            Assert.IsTrue(attack.Ok, "attack order on a visible target accepted: " + attack.Reason);

            yield return WaitFor(() =>
            {
                if (target is Unit u2) return !u2.IsAlive || u2.CurrentHealth < healthBefore;
                Building b2 = (Building)target;
                return !b2.IsAlive || b2.CurrentHealth < healthBefore;
            }, 240f, "the attacked enemy takes damage");
        }

        // ------------------------------------------------------------------------------------------ 7) kazanma koşulu
        [UnityTest]
        public IEnumerator WinCondition_DestroyingEnemyTownCenter_EndsMatchWithLocalVictory()
        {
            yield return LoadGame(vsAi: true);
            MatchManager mm = MatchManager.Instance;
            Building enemyTc = OwnTownCenter(TeamContext.BotTeam);
            Assert.IsFalse(mm.IsMatchEnded);

            // Savaş hasar yolu (RequestDamageFromAttacker) yıkıma kadar uygulanır; yıkım MatchManager'ı tetikler
            float realDeadline = Time.realtimeSinceStartup + 30f;
            while (enemyTc != null && enemyTc.IsAlive)
            {
                enemyTc.RequestDamageFromAttacker(200);
                if (Time.realtimeSinceStartup > realDeadline) Assert.Fail("enemy TownCenter did not die");
                yield return null;
            }

            yield return WaitFor(() => mm.IsMatchEnded, 30f, "match end after the TownCenter fell");
            Assert.AreEqual(LocalId, mm.WinnerActorNumber, "local player wins when the enemy TownCenter is destroyed");
            Assert.IsTrue(GameCommands.CommandsLocked, "game commands are locked after the match ends");
        }
    }
}
#endif
