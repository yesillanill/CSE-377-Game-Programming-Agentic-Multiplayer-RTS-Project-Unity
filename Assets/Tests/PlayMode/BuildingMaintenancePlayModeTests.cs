#if RTS_PLAYMODE_TESTS
// Bina tamiri / yıkımı ve yangın hasarı uçtan uca oynanış testleri: Game sahnesi yüklenir, komutlar oyuncunun komut
// yolundan (GameCommands.RequestRepair / RequestDemolish / RequestBuild) verilir ve gerçek bileşenlerle (Building,
// WorkerGatherer, UnitMovement, DisasterManager, BotController) doğrulanır.
// RTS_PLAYMODE_TESTS define'ı yalnızca test kopyasında açıktır (bkz. GameplayPlayModeTests.cs başlığı).
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Photon.Pun;
using RTS.AI;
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
    public class BuildingMaintenancePlayModeTests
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
        private static IEnumerator LoadGame(bool vsAi, bool disasters = false)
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
                GameBootstrap.Instance != null &&
                Building.GetBuildingsByOwner(LocalId).Count > 0 &&
                Unit.GetUnitsByOwner(LocalId).Count >= 5 &&
                (!vsAi || Building.GetBuildingsByOwner(TeamContext.BotTeam).Count > 0),
                30f, "initial spawn");

            // Rastgele felaketler (yangın / salgın) sonuçları bozmasın; yangın testi kendi yangınını başlatır
            if (!disasters && DisasterManager.Instance != null) DisasterManager.Instance.enabled = false;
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

        private static Building OwnBuilding(int owner, BuildingType type)
        {
            foreach (Building b in Building.GetBuildingsByOwner(owner))
                if (b != null && b.IsAlive && b.Data != null && b.Data.buildingType == type) return b;
            return null;
        }

        private static List<Unit> OwnUnits(int owner, UnitType type)
        {
            List<Unit> list = new List<Unit>();
            foreach (Unit u in Unit.GetUnitsByOwner(owner))
                if (u != null && u.IsAlive && u.Data != null && u.Data.unitType == type) list.Add(u);
            return list;
        }

        private static List<WorkerGatherer> MaintenanceWorkers(int owner)
        {
            List<WorkerGatherer> list = new List<WorkerGatherer>();
            foreach (Unit u in OwnUnits(owner, UnitType.Worker))
            {
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null && wg.IsDoingMaintenance) list.Add(wg);
            }
            return list;
        }

        private static (int w, int f, int g) Stock(int owner)
        {
            TeamEconomy eco = ResourceManager.Instance.ForTeam(owner);
            return (eco.Wood, eco.Food, eco.Gold);
        }

        /// <summary>Takımın işçileriyle üssün yanına verilen binayı kurar ve inşaatın bitmesini bekler.</summary>
        private static IEnumerator BuildNearBase(int owner, BuildingType type, Action<Building> done)
        {
            ResourceManager.Instance.ForTeam(owner).Add(400, 0, 300);
            List<Unit> workers = OwnUnits(owner, UnitType.Worker);
            Building tc = OwnBuilding(owner, BuildingType.TownCenter);
            Assert.IsNotNull(tc, "town center");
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
                            placed = GameCommands.RequestBuild(workers, type, new Vector2Int(center.x + dx, center.y + dy), silent: true).Ok;
                        }
            }
            Assert.IsTrue(placed, $"a {type} site near the base was accepted");

            Building built = null;
            yield return WaitFor(() =>
            {
                foreach (Building b in Building.GetBuildingsByOwner(owner))
                    if (b != null && !before.Contains(b) && b.Data != null && b.Data.buildingType == type && b.IsConstructed) { built = b; return true; }
                return false;
            }, 240f, $"{type} construction completed");

            // İnşaatçılar boşa çıksın (bakım işçisi seçimi en yakın BOŞ işçiyi tercih eder)
            yield return WaitFor(() => MaintenanceWorkers(owner).Count == 0, 5f, "no maintenance job yet");
            done(built);
        }

        /// <summary>
        /// Bina kaldırılana kadar bekler ve iadeyi YALNIZCA yıkımın bittiği karedeki stok farkı olarak ölçer (diğer işçiler
        /// bu sırada topladıkları kaynağı Town Center'a bırakabilir; uzun bir aralıkta ölçmek testi rastgele bozardı).
        /// </summary>
        private static IEnumerator WaitForDemolition(Building b, int owner, float gameSeconds, Action<(int w, int f, int g), ResourceCost> done)
        {
            // İade yıkım karesinin Update'inde eklenir, bina o karenin SONUNDA kaldırılır: fark olay anında, bir önceki
            // karede (coroutine Update'ten sonra çalışır) alınan stoka göre hesaplanır.
            ResourceCost evRefund = new ResourceCost(-1, -1, -1);
            (int w, int f, int g) prev = Stock(owner);
            (int w, int f, int g) delta = (0, 0, 0);
            Action<Building, ResourceCost> h = (bb, r) =>
            {
                if (bb != b) return;
                evRefund = r;
                var now = Stock(owner);
                delta = (now.w - prev.w, now.f - prev.f, now.g - prev.g);
            };
            Building.OnDemolished += h;
            try
            {
                float deadline = Time.time + gameSeconds;
                while (b != null)
                {
                    if (Time.time > deadline) Assert.Fail("Timed out waiting for the demolition");
                    prev = Stock(owner);
                    yield return null;
                }
                done(delta, evRefund);
            }
            finally
            {
                Building.OnDemolished -= h;
            }
        }

        /// <summary>Binanın canını azami canın verilen oranına düşürür (gerçek hasar yolu: RequestDamageFromAttacker).</summary>
        private static void Damage(Building b, float fraction)
        {
            int target = Mathf.Max(1, Mathf.FloorToInt(b.MaxHealth * fraction));
            b.RequestDamageFromAttacker(b.CurrentHealth - target);
            Assert.AreEqual(target, b.CurrentHealth, "damaged");
        }

        // ------------------------------------------------------------------------------------------ yıkım
        [UnityTest]
        public IEnumerator Demolish_OneWorkerWorksForTheJobTime_ThenRefundsHalfAndRemovesTheBuilding()
        {
            yield return LoadGame(vsAi: false);
            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, b => house = b);
            int popCapBefore = ResourceManager.Instance.ForTeam(LocalId).MaxPopulation;
            ResourceCost refund = house.DemolishRefund;
            Assert.AreEqual(new ResourceCost(house.Data.woodCost / 2, house.Data.foodCost / 2, house.Data.goldCost / 2), refund);

            var stock = Stock(LocalId);
            Assert.IsTrue(GameCommands.RequestDemolish(house).Ok);
            Assert.IsTrue(house.IsBeingDemolished);
            List<WorkerGatherer> crew = MaintenanceWorkers(LocalId);
            Assert.AreEqual(BuildingMaintenanceRules.WorkersPerJob, crew.Count, "exactly one worker");
            Assert.AreSame(crew[0], house.MaintenanceWorker);
            Assert.AreEqual(UnitState.Building, crew[0].GetComponent<Unit>().State);

            // Training / research are blocked meanwhile; a second job is rejected
            Assert.IsFalse(GameCommands.RequestRepair(house).Ok);
            Assert.IsFalse(GameCommands.RequestDemolish(house).Ok);

            yield return WaitFor(() => house.IsMaintenanceWorkerWorking, 60f, "worker reached the house");
            float started = Time.time;
            Assert.IsTrue(house != null && house.IsAlive, "the building stays until the job ends");

            WorkerGatherer worker = crew[0];
            (int w, int f, int g) gained = default;
            ResourceCost evRefund = default;
            yield return WaitForDemolition(house, LocalId, 30f, (d, r) => { gained = d; evRefund = r; });
            float took = Time.time - started;
            float expected = BuildingMaintenanceRules.GetDemolishSeconds(8f);
            Assert.That(took, Is.InRange(expected - 0.5f, expected + 1.5f), "demolition takes the job time");

            Assert.AreEqual(refund, evRefund, "OnDemolished reports the 50% refund");
            Assert.AreEqual((refund.Wood, refund.Food, refund.Gold), gained, "50% refund added to the economy");
            Assert.Less(ResourceManager.Instance.ForTeam(LocalId).MaxPopulation, popCapBefore, "house population bonus removed");
            Assert.IsFalse(worker.IsDoingMaintenance, "worker is free again");
        }

        [UnityTest]
        public IEnumerator Demolish_TownCenterIsRejected_AndCancelKeepsTheBuilding()
        {
            yield return LoadGame(vsAi: false);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            ValidationResult r = GameCommands.RequestDemolish(tc);
            Assert.IsFalse(r.Ok);
            Assert.AreEqual("The Town Center cannot be demolished.", r.Reason);
            Assert.IsFalse(tc.HasMaintenanceJob);
            Assert.AreEqual(0, MaintenanceWorkers(LocalId).Count, "no worker was sent");

            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, b => house = b);
            bool demolished = false;
            Action<Building, ResourceCost> h = (bb, r) => demolished |= bb == house;
            Building.OnDemolished += h;
            Assert.IsTrue(GameCommands.RequestDemolish(house).Ok);
            yield return WaitFor(() => house.IsMaintenanceWorkerWorking, 60f, "worker reached the house");
            yield return WaitFor(() => house.MaintenanceProgress > 0.3f, 10f, "demolition progress");
            var stock = Stock(LocalId);
            Assert.IsTrue(GameCommands.RequestCancelMaintenance(house).Ok);
            Assert.AreEqual(stock, Stock(LocalId), "no refund for a cancelled demolition");
            Assert.IsFalse(house.HasMaintenanceJob);
            Assert.AreEqual(0, MaintenanceWorkers(LocalId).Count, "worker released");
            yield return new WaitForSeconds(BuildingMaintenanceRules.MaxDemolishSeconds);
            Building.OnDemolished -= h;
            Assert.IsTrue(house != null && house.IsAlive, "cancelled demolition keeps the building");
            Assert.IsFalse(demolished, "never demolished after the cancel");
        }

        // ------------------------------------------------------------------------------------------ tamir
        [UnityTest]
        public IEnumerator Repair_PaysTheCostUpFront_OneWorkerRestoresFullHealth()
        {
            yield return LoadGame(vsAi: false);
            ResourceManager.Instance.ForTeam(LocalId).Add(300, 0, 200);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            Assert.IsFalse(GameCommands.RequestRepair(tc).Ok, "a building at full health cannot be repaired");

            Damage(tc, 0.5f);
            ResourceCost cost = tc.RepairCost;
            Assert.AreEqual(BuildingMaintenanceRules.GetRepairCost(new ResourceCost(0, 0, 0), tc.CurrentHealth, tc.MaxHealth), cost);
            Assert.Greater(cost.Total, 0, "the Town Center is not repaired for free");

            var stock = Stock(LocalId);
            Assert.IsTrue(GameCommands.RequestRepair(tc).Ok);
            var paid = Stock(LocalId);
            Assert.AreEqual((stock.w - cost.Wood, stock.f - cost.Food, stock.g - cost.Gold), paid, "cost paid when the repair starts");
            Assert.AreEqual(1, MaintenanceWorkers(LocalId).Count, "exactly one worker");

            int startHp = tc.CurrentHealth;
            yield return WaitFor(() => tc.IsMaintenanceWorkerWorking, 60f, "worker reached the Town Center");
            float started = Time.time;
            Assert.AreEqual(startHp, tc.CurrentHealth, 1, "health starts rising only when the worker works");
            yield return WaitFor(() => tc.CurrentHealth > startHp && tc.CurrentHealth < tc.MaxHealth, 10f, "health rises gradually");
            yield return WaitFor(() => !tc.HasMaintenanceJob, 30f, "repair finished");
            float took = Time.time - started;
            float expected = BuildingMaintenanceRules.GetRepairSeconds(tc.Data.constructionTime, startHp, tc.MaxHealth);
            Assert.That(took, Is.InRange(expected - 0.5f, expected + 1.5f), "repair takes the job time");
            Assert.AreEqual(tc.MaxHealth, tc.CurrentHealth, "full health");
            Assert.AreEqual(0, MaintenanceWorkers(LocalId).Count);
        }

        [UnityTest]
        public IEnumerator Repair_InterruptedByAnotherOrder_RefundsTheUnusedPart()
        {
            yield return LoadGame(vsAi: false);
            ResourceManager.Instance.ForTeam(LocalId).Add(300, 0, 200);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            Damage(tc, 0.1f);
            ResourceCost cost = tc.RepairCost;
            var stock = Stock(LocalId);

            Assert.IsTrue(GameCommands.RequestRepair(tc).Ok);
            Assert.AreEqual((stock.w - cost.Wood, stock.f - cost.Food, stock.g - cost.Gold), Stock(LocalId), "paid up front");
            WorkerGatherer worker = MaintenanceWorkers(LocalId)[0];
            yield return WaitFor(() => tc.IsMaintenanceWorkerWorking && tc.MaintenanceProgress > 0.3f, 60f, "repair 30% done");
            int hpAtCancel = tc.CurrentHealth;
            float progressAtCancel = tc.MaintenanceProgress;
            var beforeCancel = Stock(LocalId);

            // The player sends the worker away: the job is cancelled and the unused part of the cost is refunded
            Vector2 away = (Vector2)worker.transform.position + new Vector2(4f, 4f);
            Assert.IsTrue(GameCommands.RequestMove(new List<Unit> { worker.GetComponent<Unit>() }, away).Ok);
            yield return null;
            Assert.IsFalse(tc.HasMaintenanceJob, "job cancelled");
            Assert.IsFalse(worker.IsDoingMaintenance);

            var after = Stock(LocalId);
            int refundedWood = after.w - beforeCancel.w, refundedGold = after.g - beforeCancel.g;
            ResourceCost expectedMax = BuildingMaintenanceRules.GetRepairCancelRefund(cost, progressAtCancel);
            Assert.That(refundedWood, Is.InRange(1, expectedMax.Wood), "the unused part of the wood came back");
            Assert.That(refundedGold, Is.InRange(0, expectedMax.Gold));
            Assert.Less(refundedWood, cost.Wood, "the worked part is not refunded");
            Assert.Greater(hpAtCancel, Mathf.FloorToInt(tc.MaxHealth * 0.1f), "health was partly restored");
            Assert.Less(tc.CurrentHealth, tc.MaxHealth);
            yield return new WaitForSeconds(2f);
            Assert.AreEqual(hpAtCancel, tc.CurrentHealth, 1, "no more healing after the cancel");
        }

        [UnityTest]
        public IEnumerator RightClickRepair_SendsTheNearestSelectedWorker()
        {
            yield return LoadGame(vsAi: false);
            ResourceManager.Instance.ForTeam(LocalId).Add(300, 0, 200);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            Damage(tc, 0.6f);
            List<Unit> workers = OwnUnits(LocalId, UnitType.Worker);
            SelectionManager.Instance.SelectUnits(workers);
            CommandInput.Instance.ExecuteContextualCommandAtWorldPoint(tc.transform.position);
            Assert.IsTrue(tc.IsBeingRepaired, "right-click on the damaged own building = repair");
            Assert.AreEqual(1, MaintenanceWorkers(LocalId).Count, "only one of the selected workers goes");
            yield return WaitFor(() => tc.CurrentHealth == tc.MaxHealth, 60f, "repaired");
        }

        // ------------------------------------------------------------------------------------------ yangın
        [UnityTest]
        public IEnumerator Fire_DamagesTheBuildingButNotBelowAQuarter_AndBlocksRepairUntilItIsOut()
        {
            yield return LoadGame(vsAi: false, disasters: true);
            ResourceManager.Instance.ForTeam(LocalId).Add(500, 500, 500);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            // Only the Town Center can catch fire here; it starts just above the floor so the floor is reached
            Damage(tc, 0.3f);
            Assert.IsTrue(DisasterManager.Instance.StartNow(LocalId, DisasterType.Fire), "fire started");
            yield return null;
            Building burning = null;
            foreach (Building b in Building.GetBuildingsByOwner(LocalId))
                if (b != null && b.IsOnFire) burning = b;
            Assert.IsNotNull(burning);
            int hpBefore = burning.CurrentHealth;
            int floor = BuildingMaintenanceRules.FireHealthFloor(burning.MaxHealth);

            yield return new WaitForSeconds(1f);
            Assert.Less(burning.CurrentHealth, hpBefore, "fire damages the building");
            ValidationResult r = GameCommands.RequestRepair(burning);
            Assert.IsFalse(r.Ok);
            Assert.AreEqual("Put out the fire first.", r.Reason);
            Assert.IsFalse(GameCommands.RequestDemolish(burning).Ok, "cannot demolish a burning building");

            int lowest = burning.CurrentHealth;
            yield return WaitFor(() =>
            {
                lowest = Mathf.Min(lowest, burning.CurrentHealth);
                return !burning.IsOnFire;
            }, 120f, "fire is out");
            Assert.GreaterOrEqual(lowest, floor, "fire never goes below 25% HP");
            Assert.AreEqual(floor, burning.CurrentHealth, burning == tc ? 0 : burning.MaxHealth, "fire stopped at the floor");
            Assert.IsTrue(burning.IsAlive);

            yield return WaitFor(() => MaintenanceWorkers(LocalId).Count == 0 && !WorkerGatherer.IsUnitFirefighting(OwnUnits(LocalId, UnitType.Worker)[0]), 10f, "firefighters free");
            Assert.IsTrue(GameCommands.RequestRepair(burning).Ok, "repair after the fire");
            yield return WaitFor(() => burning.CurrentHealth == burning.MaxHealth, 90f, "repaired after the fire");
        }

        [UnityTest]
        public IEnumerator Fire_DoesNotDamageUnburnedBuildings()
        {
            yield return LoadGame(vsAi: false);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            tc.ApplyFireDamage(10f);
            Assert.AreEqual(tc.MaxHealth, tc.CurrentHealth, "no fire, no damage");
        }

        // ------------------------------------------------------------------------------------------ AI Commander
        [UnityTest]
        public IEnumerator CommanderPlan_RepairAndDemolish_GoThroughThePlayerCommandPath()
        {
            yield return LoadGame(vsAi: false);
            ResourceManager.Instance.ForTeam(LocalId).Add(300, 0, 200);
            Building house = null;
            yield return BuildNearBase(LocalId, BuildingType.House, b => house = b);
            Building tc = OwnBuilding(LocalId, BuildingType.TownCenter);
            Damage(tc, 0.5f);

            AiSafeSnapshot snap = AiSnapshotBuilder.Build();
            AiBuildingGroup tcGroup = Array.Find(snap.own_buildings, g => g.type == "TownCenter");
            Assert.AreEqual(1, tcGroup.damaged);
            Assert.AreEqual(50, tcGroup.min_hp_pct);
            Assert.AreEqual(tc.RepairCost.Wood, tcGroup.repair_cost.wood);
            StringAssert.Contains("\"repair_cost\":{\"wood\":", JsonUtility.ToJson(snap));

            AiPlanExecutor.ActionResult repair = AiPlanExecutor.ExecuteOne(new AiAction { action_type = "REPAIR", building_type = "TownCenter" });
            Assert.IsTrue(repair.Ok, repair.Message);
            Assert.IsTrue(tc.IsBeingRepaired);
            AiPlanExecutor.ActionResult noTc = AiPlanExecutor.ExecuteOne(new AiAction { action_type = "DEMOLISH", building_type = "TownCenter" });
            Assert.IsFalse(noTc.Ok);

            var stock = Stock(LocalId);
            AiPlanExecutor.ActionResult demolish = AiPlanExecutor.ExecuteOne(new AiAction { action_type = "DEMOLISH", building_type = "House" });
            Assert.IsTrue(demolish.Ok, demolish.Message);
            Assert.AreEqual(2, MaintenanceWorkers(LocalId).Count, "one worker per job");
            ResourceCost refund = house.DemolishRefund;
            (int w, int f, int g) gained = default;
            yield return WaitForDemolition(house, LocalId, 90f, (d, r) => gained = d);
            Assert.AreEqual(refund.Wood, gained.w, "plan demolition refunds 50%");
            yield return WaitFor(() => !tc.HasMaintenanceJob, 90f, "repair finished");
            Assert.AreEqual(tc.MaxHealth, tc.CurrentHealth);
        }

        // ------------------------------------------------------------------------------------------ VsAI botu
        [UnityTest]
        public IEnumerator VsAi_BotRepairsItsDamagedTownCenter()
        {
            yield return LoadGame(vsAi: true);
            int bot = TeamContext.BotTeam;
            ResourceManager.Instance.ForTeam(bot).Add(500, 500, 500);
            Building botTc = OwnBuilding(bot, BuildingType.TownCenter);
            Assert.IsNotNull(botTc);
            Damage(botTc, 0.4f);   // below the bot's 60% repair threshold
            yield return WaitFor(() => botTc.IsBeingRepaired || botTc.CurrentHealth == botTc.MaxHealth, 120f, "bot starts a repair");
            Assert.AreEqual(1, MaintenanceWorkers(bot).Count, "the bot also uses exactly one worker");
            yield return WaitFor(() => botTc.CurrentHealth == botTc.MaxHealth, 120f, "bot repaired its Town Center");
        }
    }
}
#endif
