#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using RTS.AI;
using RTS.Bot;
using RTS.Core;
using RTS.Localization;

namespace RTS.Tests
{
    /// <summary>
    /// Bina tamiri / yıkımı ve yangın hasarı (BuildingMaintenanceRules) için EditMode testleri: iade ve tamir ücreti
    /// yuvarlaması, süreler, iptal iadesi, yangın tabanı, ret nedenleri, AI Commander plan şeması / doğrulaması,
    /// VsAI bot politikası (maintenance sorusu) ve Türkçe metinler.
    /// </summary>
    [TestFixture]
    public class BuildingMaintenanceTests
    {
        private static ResourceCost Cost(int w, int f, int g) => new ResourceCost(w, f, g);

        // ============================================================== yıkım
        [Test]
        public void Demolish_TownCenterIsTheOnlyProtectedBuilding()
        {
            Assert.IsFalse(BuildingMaintenanceRules.CanDemolishType(BuildingType.TownCenter));
            Assert.IsFalse(BuildingMaintenanceRules.CanDemolishType(BuildingType.None));
            foreach (BuildingType t in new[] { BuildingType.House, BuildingType.Barracks, BuildingType.Stable, BuildingType.Blacksmith,
                         BuildingType.Mine, BuildingType.DefenseTower, BuildingType.Wall, BuildingType.HealthCenter })
                Assert.IsTrue(BuildingMaintenanceRules.CanDemolishType(t), t.ToString());
        }

        [Test]
        public void Demolish_RefundsHalfOfEachResource_RoundedDown()
        {
            Assert.AreEqual(Cost(15, 0, 0), BuildingMaintenanceRules.GetDemolishRefund(Cost(30, 0, 0)));     // House
            Assert.AreEqual(Cost(60, 0, 10), BuildingMaintenanceRules.GetDemolishRefund(Cost(120, 0, 20)));  // Stable
            Assert.AreEqual(Cost(0, 0, 37), BuildingMaintenanceRules.GetDemolishRefund(Cost(0, 0, 75)));     // Mine: 37.5 -> 37
            Assert.AreEqual(Cost(5, 0, 0), BuildingMaintenanceRules.GetDemolishRefund(Cost(10, 0, 0)));      // Wall
            Assert.AreEqual(Cost(0, 0, 0), BuildingMaintenanceRules.GetDemolishRefund(Cost(1, 1, 1)));
            Assert.AreEqual(Cost(0, 0, 0), BuildingMaintenanceRules.GetDemolishRefund(Cost(-10, 0, 0)), "negative costs never pay out");
        }

        [Test]
        public void Demolish_TakesHalfTheConstructionTime_ClampedToTwoToEightSeconds()
        {
            Assert.AreEqual(4f, BuildingMaintenanceRules.GetDemolishSeconds(8f), 1e-4);    // House
            Assert.AreEqual(6f, BuildingMaintenanceRules.GetDemolishSeconds(12f), 1e-4);   // Barracks
            Assert.AreEqual(8f, BuildingMaintenanceRules.GetDemolishSeconds(18f), 1e-4);   // Tower: 9 -> 8
            Assert.AreEqual(2.5f, BuildingMaintenanceRules.GetDemolishSeconds(5f), 1e-4);  // Wall
            Assert.AreEqual(2f, BuildingMaintenanceRules.GetDemolishSeconds(0f), 1e-4);
        }

        [Test]
        public void Demolish_ValidationReasons()
        {
            string Check(BuildingType t, bool alive = true, bool done = true, bool fire = false,
                BuildingMaintenanceJob job = BuildingMaintenanceJob.None, int queue = 0) =>
                BuildingMaintenanceRules.ValidateDemolish(t, alive, done, fire, job, queue);

            Assert.IsNull(Check(BuildingType.House));
            Assert.AreEqual("The Town Center cannot be demolished.", Check(BuildingType.TownCenter));
            Assert.AreEqual("The building is not finished yet.", Check(BuildingType.House, done: false));
            Assert.AreEqual("Put out the fire first.", Check(BuildingType.House, fire: true));
            Assert.AreEqual("This building is already being demolished.", Check(BuildingType.House, job: BuildingMaintenanceJob.Demolish));
            Assert.AreEqual("This building is being repaired.", Check(BuildingType.House, job: BuildingMaintenanceJob.Repair));
            Assert.AreEqual("Empty the training queue first.", Check(BuildingType.Barracks, queue: 1));
            Assert.AreEqual("Invalid building.", Check(BuildingType.House, alive: false));
        }

        // ============================================================== tamir
        [Test]
        public void Repair_CostIsHalfTheBuildCostScaledByMissingHealth_RoundedUp()
        {
            Assert.AreEqual(Cost(25, 0, 0), BuildingMaintenanceRules.GetRepairCost(Cost(100, 0, 0), 200, 400));   // Barracks at 50%
            Assert.AreEqual(Cost(50, 0, 0), BuildingMaintenanceRules.GetRepairCost(Cost(100, 0, 0), 1, 400),
                "almost destroyed: 49.875 -> 50 = half of the build cost");
            Assert.AreEqual(Cost(1, 0, 0), BuildingMaintenanceRules.GetRepairCost(Cost(100, 0, 0), 399, 400), "1 HP missing still costs 1 wood");
            Assert.AreEqual(Cost(0, 0, 0), BuildingMaintenanceRules.GetRepairCost(Cost(100, 0, 0), 400, 400), "not damaged = free");
            Assert.AreEqual(Cost(30, 0, 5), BuildingMaintenanceRules.GetRepairCost(Cost(120, 0, 20), 225, 450));   // Stable at 50%: 30 + 5
        }

        [Test]
        public void Repair_TownCenterWithoutBuildCost_UsesTheFallbackValue()
        {
            // 200 wood / 50 gold value, 50% missing, half price: 50 wood, 12.5 -> 13 gold
            Assert.AreEqual(Cost(50, 0, 13), BuildingMaintenanceRules.GetRepairCost(Cost(0, 0, 0), 400, 800));
            Assert.AreEqual(Cost(0, 0, 0), BuildingMaintenanceRules.GetRepairCost(Cost(0, 0, 0), 800, 800));
        }

        [Test]
        public void Repair_TimeScalesWithMissingHealth_AtLeastTwoSeconds()
        {
            Assert.AreEqual(9f, BuildingMaintenanceRules.GetRepairSeconds(12f, 0, 400), 1e-4);    // fully missing: 12 * 0.75
            Assert.AreEqual(4.5f, BuildingMaintenanceRules.GetRepairSeconds(12f, 200, 400), 1e-4);
            Assert.AreEqual(2f, BuildingMaintenanceRules.GetRepairSeconds(12f, 390, 400), 1e-4);  // minimum
        }

        [Test]
        public void Repair_CancelRefundsTheUnusedPart_AndHealthFollowsProgress()
        {
            Assert.AreEqual(Cost(30, 0, 7), BuildingMaintenanceRules.GetRepairCancelRefund(Cost(40, 0, 10), 0.25f));
            Assert.AreEqual(Cost(40, 0, 10), BuildingMaintenanceRules.GetRepairCancelRefund(Cost(40, 0, 10), 0f), "worker never arrived");
            Assert.AreEqual(Cost(0, 0, 0), BuildingMaintenanceRules.GetRepairCancelRefund(Cost(40, 0, 10), 1f));
            Assert.AreEqual(Cost(40, 0, 10), BuildingMaintenanceRules.GetRepairCancelRefund(Cost(40, 0, 10), -3f), "clamped");

            Assert.AreEqual(0, BuildingMaintenanceRules.RepairHealthApplied(200, 0f));
            Assert.AreEqual(99, BuildingMaintenanceRules.RepairHealthApplied(199, 0.5f), "rounded down while running");
            Assert.AreEqual(199, BuildingMaintenanceRules.RepairHealthApplied(199, 1f), "all of it at the end");
            Assert.AreEqual(0, BuildingMaintenanceRules.RepairHealthApplied(0, 0.5f));
        }

        [Test]
        public void Repair_ValidationReasons()
        {
            string Check(bool done = true, bool fire = false, BuildingMaintenanceJob job = BuildingMaintenanceJob.None,
                int hp = 100, int max = 400, int wood = 500) =>
                BuildingMaintenanceRules.ValidateRepair(true, done, fire, job, hp, max, Cost(40, 0, 10), wood, 0, 100);

            Assert.IsNull(Check());
            Assert.AreEqual("The building is not finished yet.", Check(done: false));
            Assert.AreEqual("Put out the fire first.", Check(fire: true));
            Assert.AreEqual("This building is already being repaired.", Check(job: BuildingMaintenanceJob.Repair));
            Assert.AreEqual("This building is being demolished.", Check(job: BuildingMaintenanceJob.Demolish));
            Assert.AreEqual("This building is not damaged.", Check(hp: 400));
            StringAssert.StartsWith("Not enough resources to repair! Required: 40 Wood, 0 Food, 10 Gold.", Check(wood: 39));
        }

        // ============================================================== yangın hasarı
        [Test]
        public void Fire_DamagesUpToSeventyFivePercent_NeverBelowTheFloor()
        {
            Assert.AreEqual(200, BuildingMaintenanceRules.FireHealthFloor(800));
            Assert.AreEqual(38, BuildingMaintenanceRules.FireHealthFloor(150), "25% of 150 = 37.5 -> 38");
            Assert.AreEqual(1, BuildingMaintenanceRules.FireHealthFloor(2));
            Assert.AreEqual(6f, BuildingMaintenanceRules.FireDamageFor(400, 1f), 1e-4, "1.5% of max HP per second");
            Assert.AreEqual(72f, BuildingMaintenanceRules.FireDamageFor(400, 12f), 1e-4, "an extinguished fire (12 s) costs 18%");

            Assert.AreEqual(394, BuildingMaintenanceRules.HealthAfterFire(400, 400, 6));
            Assert.AreEqual(100, BuildingMaintenanceRules.HealthAfterFire(103, 400, 50), "stops at the 25% floor");
            Assert.AreEqual(80, BuildingMaintenanceRules.HealthAfterFire(80, 400, 50), "already below the floor (attack): no fire damage");
            Assert.AreEqual(0, BuildingMaintenanceRules.HealthAfterFire(0, 400, 50));
            Assert.AreEqual(300, BuildingMaintenanceRules.HealthAfterFire(300, 400, 0));
        }

        // ============================================================== AI Commander plan şeması / doğrulaması
        [Test]
        public void PlanSchema_AcceptsRepairAndDemolish_ButNeverDemolishesTheTownCenter()
        {
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "REPAIR", building_type = "TownCenter" }));
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "DEMOLISH", building_type = "House" }));
            Assert.AreEqual("The Town Center cannot be demolished.",
                AiPlanSchema.ValidateAction(new AiAction { action_type = "DEMOLISH", building_type = "TownCenter" }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "REPAIR", building_type = "Farm" }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "DEMOLISH", building_type = "" }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "BUILD", building_type = "TownCenter" }),
                "BUILD still rejects the Town Center");
            CollectionAssert.Contains(AiPlanSchema.ActionTypes, "REPAIR");
            CollectionAssert.Contains(AiPlanSchema.ActionTypes, "DEMOLISH");
        }

        private sealed class MaintenanceGateway : IAiActionGateway, IAiMaintenanceGateway
        {
            public AiMaintenanceTarget Target;
            public BuildingMaintenanceJob AskedJob;
            public BuildingType AskedType;
            public PlayerState CurrentState() => PlayerState.CreateWithDefaultCatalog(1);
            public bool IsResearching => false;
            public ValidationResult Execute(AiAction action) => ValidationResult.Success();
            public int CountCombatUnits(UnitType filter) => 0;
            public bool TryFindVisibleTarget(string zone, string targetType, out AiTargetInfo target) { target = default; return false; }
            public int CountIdleWorkers() => 0;
            public bool HasExploredResource(ResourceType type) => false;
            public AiMaintenanceTarget FindMaintenanceTarget(BuildingMaintenanceJob job, BuildingType type)
            {
                AskedJob = job;
                AskedType = type;
                return Target;
            }
        }

        private sealed class OldGateway : IAiActionGateway
        {
            public PlayerState CurrentState() => PlayerState.CreateWithDefaultCatalog(1);
            public bool IsResearching => false;
            public ValidationResult Execute(AiAction action) => ValidationResult.Success();
            public int CountCombatUnits(UnitType filter) => 0;
            public bool TryFindVisibleTarget(string zone, string targetType, out AiTargetInfo target) { target = default; return false; }
            public int CountIdleWorkers() => 0;
            public bool HasExploredResource(ResourceType type) => false;
        }

        [Test]
        public void PlanValidation_UsesTheMaintenanceTarget_AndChecksTheRepairCost()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.Wood = 50; state.Gold = 10;
            MaintenanceGateway gw = new MaintenanceGateway { Target = new AiMaintenanceTarget { Found = true, RepairCost = Cost(40, 0, 10) } };
            AiAction repair = new AiAction { action_type = "REPAIR", building_type = "TownCenter" };

            Assert.IsTrue(AiActionRules.Validate(repair, state, false, gw).Ok);
            Assert.AreEqual(BuildingMaintenanceJob.Repair, gw.AskedJob);
            Assert.AreEqual(BuildingType.TownCenter, gw.AskedType);

            state.Gold = 9;
            ValidationResult poor = AiActionRules.Validate(repair, state, false, gw);
            Assert.IsFalse(poor.Ok);
            Assert.IsTrue(AiPlanSession.IsShortage(poor.Reason), "not enough resources waits for them (shortage limit)");

            // Ücret, işçi durumundan ÖNCE kontrol edilir: işçi meşgul olsa da önce kaynak (yetersizlik) beklenir
            gw.Target = new AiMaintenanceTarget { Found = false, Reason = "No available Worker to repair.", RepairCost = Cost(40, 0, 10) };
            ValidationResult poorAndBusy = AiActionRules.Validate(repair, state, false, gw);
            StringAssert.StartsWith("Not enough resources to repair", poorAndBusy.Reason);
            state.Gold = 10;
            Assert.AreEqual("No available Worker to repair.", AiActionRules.Validate(repair, state, false, gw).Reason,
                "affordable but every worker busy: waits for one");
            state.Gold = 9;
            gw.Target = new AiMaintenanceTarget { Found = true, RepairCost = Cost(40, 0, 10) };

            gw.Target = new AiMaintenanceTarget { Found = false, Reason = "No available Worker to demolish." };
            ValidationResult noWorker = AiActionRules.Validate(new AiAction { action_type = "DEMOLISH", building_type = "House" }, state, false, gw);
            Assert.AreEqual("No available Worker to demolish.", noWorker.Reason);
            Assert.AreEqual(BuildingMaintenanceJob.Demolish, gw.AskedJob);
            Assert.IsTrue(AiPlanSession.IsTransientFailure(noWorker.Reason));
            Assert.IsFalse(AiPlanSession.IsTransientFailure("The Town Center cannot be demolished."));

            Assert.IsFalse(AiActionRules.Validate(repair, state, false, new OldGateway()).Ok, "gateways without maintenance support reject");
        }

        // ============================================================== VsAI bot politikası
        private static BotWorldView View(int damaged = 0, int critical = 0, int repairWood = 25, int attacks = 0, int enemies = 0)
        {
            BotWorldView v = new BotWorldView
            {
                Wood = 300, Food = 300, Gold = 150, Population = 16, PopulationCap = 30, Workers = 10, Spearmen = 4, Archers = 2,
                TownCenters = 1, BarracksCount = 1, BarracksReady = true,
                DamagedBuildings = damaged, CriticalBuildings = critical, RepairWood = repairWood, RecentAttacks = attacks,
            };
            if (enemies > 0)
            {
                v.EnemyUnits["Cavalry"] = enemies;
                v.VisibleEnemyUnits = enemies;
                v.EnemySeen = true;
                v.ZoneTotals["West"] = enemies;
                v.VisibleEnemyZones.Add("West");
                v.DominantVisibleEnemyType = "Cavalry";
            }
            return v;
        }

        [Test]
        public void Bot_CandidateMaintenance_FollowsDamageCostAndAllowedList()
        {
            CollectionAssert.AreEqual(new[] { "none" }, BotPolicy.CandidateMaintenance(View()));
            CollectionAssert.AreEqual(new[] { "none", "repair" }, BotPolicy.CandidateMaintenance(View(damaged: 1)));
            CollectionAssert.AreEqual(new[] { "none" }, BotPolicy.CandidateMaintenance(View(damaged: 1, repairWood: 999)), "unaffordable");
            CollectionAssert.AreEqual(new[] { "none", "repair", "demolish" }, BotPolicy.CandidateMaintenance(View(damaged: 2, critical: 1)));
            BotWorldView blocked = View(damaged: 2, critical: 1);
            blocked.AllowedMaintenance = new List<string> { "none", "repair" };
            CollectionAssert.AreEqual(new[] { "none", "repair" }, BotPolicy.CandidateMaintenance(blocked));
        }

        [Test]
        public void Bot_RepairsWhenCalm_DemolishesCriticalBuildingsOnlyUnderHeavyAttack()
        {
            BotConfig cfg = new BotConfig();
            Assert.AreEqual("none", BotPolicy.Decide(View(), cfg, null, 0f).Maintenance);
            Assert.AreEqual("repair", BotPolicy.Decide(View(damaged: 1), cfg, null, 0f).Maintenance);
            Assert.AreEqual("repair", BotPolicy.Decide(View(damaged: 2, critical: 1), cfg, null, 0f).Maintenance, "calm: repair instead");
            BotDecision siege = BotPolicy.Decide(View(damaged: 2, critical: 1, attacks: 2, enemies: 6), cfg, null, 0f);
            Assert.AreEqual("high", siege.ThreatLevel);
            Assert.AreEqual("demolish", siege.Maintenance);
        }

        [Test]
        public void Bot_LayaBlendCanOverrideTheMaintenanceHeuristic()
        {
            var laya = new Dictionary<string, Dictionary<string, float>>
            {
                { "maintenance", new Dictionary<string, float> { { "none", 0.95f }, { "repair", 0.05f } } },
            };
            Assert.AreEqual("none", BotPolicy.Decide(View(damaged: 1), new BotConfig(), laya, 0.4f).Maintenance);
            laya["maintenance"] = new Dictionary<string, float> { { "none", 0.7f }, { "repair", 0.25f }, { "demolish", 0.05f } };
            Assert.AreEqual("repair", BotPolicy.Decide(View(damaged: 1), new BotConfig(), laya, 0.4f).Maintenance);
        }

        [Test]
        public void Bot_RequestCarriesTheMaintenanceFields()
        {
            BotDecideRequestDto r = new BotDecideRequestDto
            {
                damaged_buildings = 2, critical_buildings = 1,
                repair_cost = new BotResourcesDto { wood = 40, food = 0, gold = 5 },
                allowed_maintenance = new[] { "none", "repair" },
            };
            BotWorldView v = BotPolicy.ViewFromRequest(r);
            Assert.AreEqual((2, 1, 40, 5), (v.DamagedBuildings, v.CriticalBuildings, v.RepairWood, v.RepairGold));
            CollectionAssert.AreEqual(new[] { "none", "repair" }, v.AllowedMaintenance);
            string json = UnityEngine.JsonUtility.ToJson(r);
            StringAssert.Contains("\"damaged_buildings\":2", json);
            StringAssert.Contains("\"repair_cost\":{\"wood\":40", json);
        }

        // ============================================================== Türkçe metinler
        [Test]
        public void Turkish_AllNewTextsAreTranslated()
        {
            string[] keys =
            {
                "Repair", "Demolish", "Cancel Repair", "Cancel Demolition", "Repairing", "Being demolished", "Working", "No refund",
                "Going to repair {0}", "Going to demolish {0}", "Repairing {0}", "Demolishing {0}", "{0} demolished: +{1} refunded",
                "The Town Center cannot be demolished.", "Put out the fire first.", "Empty the training queue first.",
                "This building is not damaged.", "No available Worker to repair.", "No available Worker to demolish.",
                "Not enough resources to repair! Required: {0} Wood, {1} Food, {2} Gold.", "Repair the most damaged {0}",
                "Demolish a {0} (50% refund)", "Repair started: {0}.", "Demolition started: {0}.", "You have no {0}.",
            };
            foreach (string k in keys)
                Assert.IsTrue(LocalizationTable.Turkish.ContainsKey(k), k);

            Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
            try
            {
                Assert.AreEqual("Tamir için yeterli kaynak yok! Gerekli: 40 Odun, 0 Yiyecek, 10 Altın.",
                    Loc.T("Not enough resources to repair! Required: 40 Wood, 0 Food, 10 Gold."));
                Assert.AreEqual("Önce yangını söndür.", Loc.T("Put out the fire first."));
            }
            finally
            {
                Loc.SetLanguageWithoutSaving(GameLanguage.English);
            }
        }
    }
}
#endif
