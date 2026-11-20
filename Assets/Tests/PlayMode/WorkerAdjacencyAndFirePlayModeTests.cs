#if RTS_PLAYMODE_TESTS
// İşçilerin binanın DİBİNDEN çalışması (inşa / tamir / yıkım / yangın söndürme) ve çok binalı yangın (aynı anda tutuşma,
// sıçrama, işçilerin yanan binalara dağılması) için uçtan uca oynanış testleri. Gerçek Game sahnesi ve bileşenleri kullanılır.
// RTS_PLAYMODE_TESTS define'ı yalnızca test kopyasında açıktır (bkz. GameplayPlayModeTests.cs başlığı).
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Photon.Pun;
using RTS.Bot;
using RTS.Buildings;
using RTS.Core;
using RTS.Disasters;
using RTS.Networking;
using RTS.Resources;
using RTS.Units;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RTS.Tests
{
    [TestFixture]
    public class WorkerAdjacencyAndFirePlayModeTests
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
        private static IEnumerator LoadGame(bool vsAi)
        {
            Time.timeScale = 1f;
            if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable
                {
                    { TeamContext.MatchTypePropertyKey, vsAi ? TeamContext.MatchTypeVsAI : "Normal" }
                });
            }
            SceneManager.LoadScene("Game");
            yield return null;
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
                GameBootstrap.Instance != null && Building.GetBuildingsByOwner(LocalId).Count > 0 &&
                Unit.GetUnitsByOwner(LocalId).Count >= 5 &&
                (!vsAi || Building.GetBuildingsByOwner(TeamContext.BotTeam).Count > 0), 30f, "initial spawn");
            // Rastgele felaketler kapalı: testler yangını kendisi (StartFireAt) başlatır; Update çalışmaya devam eder
            Time.timeScale = TimeScale;
        }

        /// <summary>Rastgele felaket zamanlayıcısını çok ileri atar (StartFireAt ile başlatılan yangın yine işler).</summary>
        private static void SuppressRandomDisasters()
        {
            DisasterManager dm = DisasterManager.Instance;
            if (dm == null) return;
            var f = typeof(DisasterManager).GetField("teams", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (f?.GetValue(dm) is System.Collections.IList teams)
                foreach (object t in teams)
                    t.GetType().GetField("NextDisasterTimer")?.SetValue(t, 1e6f);
            dm.BeginMatch();
            if (f?.GetValue(dm) is System.Collections.IList teams2)
                foreach (object t in teams2)
                    t.GetType().GetField("NextDisasterTimer")?.SetValue(t, 1e6f);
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

        private static Building OwnBuilding(int owner, BuildingType type)
        {
            foreach (Building b in Building.GetBuildingsByOwner(owner))
                if (b != null && b.IsAlive && b.Data != null && b.Data.buildingType == type) return b;
            return null;
        }

        private static List<Unit> Workers(int owner)
        {
            List<Unit> list = new List<Unit>();
            foreach (Unit u in Unit.GetUnitsByOwner(owner))
                if (u != null && u.IsAlive && u.Data != null && u.Data.unitType == UnitType.Worker) list.Add(u);
            return list;
        }

        private static bool Adjacent(Unit u, Building b) => BuildingAdjacency.IsAdjacent(u.GridCell, b.BottomLeftCell, b.Footprint);

        /// <summary>Takımın işçileriyle üssün yanına bina kurar; inşaat boyunca inşa eden her işçinin binanın dibinde olduğunu doğrular.</summary>
        private static IEnumerator BuildNearBase(int owner, BuildingType type, Vector2Int? avoidNear, Action<Building> done, int workers = 99)
        {
            ResourceManager.Instance.ForTeam(owner).Add(400, 0, 300);
            List<Unit> crew = Workers(owner);
            if (crew.Count > workers) crew.RemoveRange(workers, crew.Count - workers);
            Building tc = OwnBuilding(owner, BuildingType.TownCenter);
            Vector2Int center = tc.BottomLeftCell + tc.Footprint / 2;
            HashSet<Building> before = new HashSet<Building>(Building.GetBuildingsByOwner(owner));
            bool placed = false;
            using (owner == LocalId ? null : GameCommands.ActAs(owner))
            {
                for (int radius = 4; radius <= 12 && !placed; radius++)
                    for (int dx = -radius; dx <= radius && !placed; dx++)
                        for (int dy = -radius; dy <= radius && !placed; dy++)
                        {
                            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;
                            placed = GameCommands.RequestBuild(crew, type, new Vector2Int(center.x + dx, center.y + dy), silent: true).Ok;
                        }
            }
            Assert.IsTrue(placed, $"{type} placed");

            Building built = null;
            int constructingSamples = 0;
            yield return WaitFor(() =>
            {
                foreach (Unit u in Workers(owner))
                {
                    WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                    if (wg == null || !wg.IsConstructing) continue;
                    constructingSamples++;
                    Assert.IsTrue(Adjacent(u, wg.ConstructionTarget),
                        $"{u.name} constructs from {u.GridCell}, not next to the site at {wg.ConstructionTarget.BottomLeftCell}");
                }
                foreach (Building b in Building.GetBuildingsByOwner(owner))
                    if (b != null && !before.Contains(b) && b.Data != null && b.Data.buildingType == type && b.IsConstructed) { built = b; return true; }
                return false;
            }, 240f, $"{type} construction completed");
            Assert.Greater(constructingSamples, 0, "someone constructed");
            done(built);
        }

        // ------------------------------------------------------------------------------------------ binanın dibi
        [UnityTest]
        public IEnumerator Construction_EveryBuilderStandsNextToTheSite()
        {
            yield return LoadGame(vsAi: false);
            SuppressRandomDisasters();
            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, null, b => house = b);
            Assert.IsNotNull(house);
        }

        [UnityTest]
        public IEnumerator RepairAndDemolish_TheWorkerWorksFromAnAdjacentCell()
        {
            yield return LoadGame(vsAi: false);
            SuppressRandomDisasters();
            ResourceManager.Instance.ForTeam(LocalId).Add(400, 0, 300);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            tc.RequestDamageFromAttacker(tc.CurrentHealth / 2);
            Assert.IsTrue(GameCommands.RequestRepair(tc).Ok);
            WorkerGatherer repairer = tc.MaintenanceWorker;
            int samples = 0;
            yield return WaitFor(() =>
            {
                if (tc.IsMaintenanceWorkerWorking)
                {
                    samples++;
                    Assert.IsTrue(Adjacent(repairer.GetComponent<Unit>(), tc), $"repairs from {repairer.GetComponent<Unit>().GridCell}");
                }
                return !tc.HasMaintenanceJob;
            }, 90f, "repair finished");
            Assert.Greater(samples, 0);
            Assert.AreEqual(tc.MaxHealth, tc.CurrentHealth);

            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, null, b => house = b);
            Assert.IsTrue(GameCommands.RequestDemolish(house).Ok);
            WorkerGatherer demolisher = house.MaintenanceWorker;
            samples = 0;
            Vector2Int bl = house.BottomLeftCell, fp = house.Footprint;
            yield return WaitFor(() =>
            {
                if (house != null && house.IsMaintenanceWorkerWorking)
                {
                    samples++;
                    Assert.IsTrue(BuildingAdjacency.IsAdjacent(demolisher.GetComponent<Unit>().GridCell, bl, fp), "demolishes from an adjacent cell");
                }
                return house == null;
            }, 60f, "house demolished");
            Assert.Greater(samples, 0);
        }

        // ------------------------------------------------------------------------------------------ çok binalı yangın
        [UnityTest]
        public IEnumerator TwoBuildingsBurnAtOnce_WorkersSplitUp_AndFightFromAdjacentCells()
        {
            yield return LoadGame(vsAi: false);
            SuppressRandomDisasters();
            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, null, b => house = b);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);

            List<int> startedTeams = new List<int>();
            int ended = 0;
            Action<int, DisasterType, Vector2Int, string> onStart = (t, type, c, d) => { if (type == DisasterType.Fire) startedTeams.Add(t); };
            Action<int, DisasterType, int, string> onEnd = (t, type, lost, d) => { if (type == DisasterType.Fire && t == LocalId) ended++; };
            DisasterManager.DisasterStarted += onStart;
            DisasterManager.DisasterEnded += onEnd;
            try
            {
                Assert.IsTrue(DisasterManager.Instance.StartFireAt(LocalId, tc, house), "fire in two buildings");
                Assert.IsTrue(tc.IsOnFire && house.IsOnFire, "both burn at the same time");
                Assert.AreEqual(2, startedTeams.Count, "one DisasterStarted per burning building");
                CollectionAssert.AreEquivalent(new[] { tc, house }, DisasterManager.Instance.GetBurningBuildings(LocalId));

                // Every worker fights a fire; each burning building has at least one worker
                HashSet<Building> targets = new HashSet<Building>();
                foreach (Unit u in Workers(LocalId))
                {
                    WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                    Assert.IsTrue(wg.IsFirefighting, $"{u.name} runs to a fire");
                    targets.Add(wg.FirefightingTarget);
                }
                CollectionAssert.AreEquivalent(new[] { tc, house }, targets, "workers are split over both fires");

                int extinguishSamples = 0;
                yield return WaitFor(() =>
                {
                    foreach (Unit u in Workers(LocalId))
                    {
                        WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                        if (!wg.IsExtinguishing) continue;
                        extinguishSamples++;
                        Assert.IsTrue(Adjacent(u, wg.FirefightingTarget), $"{u.name} extinguishes from {u.GridCell}, not next to the fire");
                    }
                    return !tc.IsOnFire && !house.IsOnFire;
                }, 120f, "both fires out");
                Assert.Greater(extinguishSamples, 0);
                yield return null;
                Assert.AreEqual(1, ended, "one fire disaster ends once, after the last building is out");
                Assert.IsFalse(DisasterManager.Instance.IsFireActive);
                yield return WaitFor(() => Workers(LocalId).TrueForAll(u => !u.GetComponent<WorkerGatherer>().IsFirefighting), 5f, "firefighters free");
            }
            finally
            {
                DisasterManager.DisasterStarted -= onStart;
                DisasterManager.DisasterEnded -= onEnd;
            }
        }

        [UnityTest]
        public IEnumerator UnattendedFire_SpreadsToANearbyBuilding()
        {
            yield return LoadGame(vsAi: false);
            SuppressRandomDisasters();
            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, null, b => house = b);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            Assert.IsTrue(FireRules.AreNear(house.BottomLeftCell, house.Footprint, tc.BottomLeftCell, tc.Footprint),
                "the house was built next to the Town Center");

            // Nobody can fight the fire
            foreach (Unit u in Workers(LocalId)) u.KillByDisaster();
            yield return null;

            bool spread = false;
            for (int attempt = 0; attempt < 3 && !spread; attempt++)
            {
                yield return WaitFor(() => !DisasterManager.Instance.IsFireActive, 120f, "previous fire over");
                Assert.IsTrue(DisasterManager.Instance.StartFireAt(LocalId, house));
                float until = Time.time + 55f;
                while (Time.time < until && DisasterManager.Instance.IsFireActive)
                {
                    if (DisasterManager.Instance.GetBurningBuildings(LocalId).Count > 1) { spread = true; break; }
                    yield return null;
                }
            }
            Assert.IsTrue(spread, "an unattended fire jumped to a nearby building");
            Assert.LessOrEqual(DisasterManager.Instance.GetBurningBuildings(LocalId).Count, FireRules.MaxBurningBuildings);
        }

        [UnityTest]
        public IEnumerator RandomFires_AlsoHitOtherBuildings_NotOnlyTheTownCenter()
        {
            yield return LoadGame(vsAi: false);
            SuppressRandomDisasters();
            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, null, b => house = b);
            Building house2 = null;
            yield return BuildNearBase(LocalId, BuildingType.House, null, b => house2 = b);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);

            int nonTc = 0, fires = 0;
            for (int i = 0; i < 6; i++)
            {
                yield return WaitFor(() => !DisasterManager.Instance.IsFireActive, 120f, "fire over");
                Assert.IsTrue(DisasterManager.Instance.StartNow(LocalId, DisasterType.Fire));
                foreach (Building b in DisasterManager.Instance.GetBurningBuildings(LocalId))
                {
                    fires++;
                    if (b != tc) nonTc++;
                }
            }
            Assert.Greater(nonTc, 0, $"{nonTc}/{fires} burning buildings were not the Town Center");
        }

        // ------------------------------------------------------------------------------------------ VsAI botu
        [UnityTest]
        public IEnumerator VsAi_BotCoversEveryBurningBuilding()
        {
            yield return LoadGame(vsAi: true);
            SuppressRandomDisasters();
            foreach (BotController bc in UnityEngine.Object.FindObjectsByType<BotController>(FindObjectsSortMode.None)) bc.enabled = false;
            int bot = TeamContext.BotTeam;
            Building house = null;
            yield return BuildNearBase(bot, BuildingType.House, null, b => house = b);
            Building tc = OwnBuilding(bot, BuildingType.TownCenter);

            Assert.IsTrue(DisasterManager.Instance.StartFireAt(bot, tc, house));
            // Pull every bot worker onto the Town Center fire: the bot rule layer must send someone to the house
            List<Unit> workers = Workers(bot);
            foreach (Unit u in workers) u.GetComponent<WorkerGatherer>().StartFirefighting(tc);
            BotRuleLayer rules = new BotRuleLayer(bot, new BotWorldScanner(bot));
            List<Unit> units = new List<Unit>(Unit.GetUnitsByOwner(bot));
            Assert.IsTrue(rules.RespondToFire(units), "bot reacted");
            Assert.IsTrue(workers.Exists(u => u.GetComponent<WorkerGatherer>().FirefightingTarget == house), "a worker goes to the house");
            Assert.IsTrue(workers.Exists(u => u.GetComponent<WorkerGatherer>().FirefightingTarget == tc), "the Town Center keeps a crew");
            Assert.IsFalse(rules.RespondToFire(units), "nothing more to do: every fire has a crew");
            yield return WaitFor(() => !tc.IsOnFire && !house.IsOnFire, 120f, "bot fires out");
        }
    }
}
#endif
