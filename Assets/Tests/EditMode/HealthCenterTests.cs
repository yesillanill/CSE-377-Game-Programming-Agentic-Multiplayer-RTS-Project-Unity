#if UNITY_EDITOR
using NUnit.Framework;
using RTS.AI;
using RTS.Bot;
using RTS.Buildings;
using RTS.Core;
using RTS.Localization;
using RTS.Units;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// Sağlık merkezi (BuildingType.HealthCenter; Medieval: Health Center, Sci-Fi: Med Bay) için EditMode testleri:
    /// eşik / "meşgul" kuralları, iyileşme eğrisi, kapasite, validator kataloğu, VsAI bot politikası (build_next),
    /// AI Commander plan şeması, Türkçe metinler ve editör aracının ürettiği prefab / tema girişleri.
    /// </summary>
    [TestFixture]
    public class HealthCenterTests
    {
        // ============================================================== eşik ve "aktif iş" kuralları
        [Test]
        public void Threshold_IsStrictlyBelowThirtyPercent()
        {
            Assert.IsTrue(HealthCenterRules.IsBelowThreshold(29, 100));
            Assert.IsFalse(HealthCenterRules.IsBelowThreshold(30, 100), "exactly 30% is not below the threshold");
            Assert.IsFalse(HealthCenterRules.IsBelowThreshold(100, 100));
            Assert.IsTrue(HealthCenterRules.IsBelowThreshold(11, 40));
            Assert.IsFalse(HealthCenterRules.IsBelowThreshold(12, 40));
            Assert.IsFalse(HealthCenterRules.IsBelowThreshold(0, 100), "dead units never seek healing");
            Assert.IsFalse(HealthCenterRules.IsBelowThreshold(5, 0));
        }

        [Test]
        public void AutoSeek_OnlyForIdleUnitsWithoutAJob_AfterTheGracePeriod()
        {
            float ok = HealthCenterRules.IdleGraceSeconds + 0.01f;
            Assert.IsTrue(HealthCenterRules.CanAutoSeek(UnitState.Idle, false, false, false, false, ok));

            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Idle, false, false, false, false, 0.1f), "grace period");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Gathering, false, false, false, false, ok), "gathering");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Building, false, false, false, false, ok), "building / fire fighting");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Attacking, false, false, false, false, ok), "fighting");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Moving, true, false, false, false, ok), "walking on an order");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Garrisoned, false, false, true, true, ok), "tower duty");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Healing, false, false, true, false, ok), "already healing");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Idle, false, true, false, false, ok), "worker with a farm / mine job");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Idle, false, false, false, true, ok), "assigned to a tower");
            Assert.IsFalse(HealthCenterRules.CanAutoSeek(UnitState.Idle, false, false, true, false, ok), "inside a building");
        }

        [Test]
        public void HealthAt_RisesLinearlyToMaxWithinHealSeconds()
        {
            Assert.AreEqual(20, HealthCenterRules.HealthAt(20, 100, 0f));
            Assert.AreEqual(60, HealthCenterRules.HealthAt(20, 100, HealthCenterRules.HealSeconds * 0.5f));
            Assert.AreEqual(100, HealthCenterRules.HealthAt(20, 100, HealthCenterRules.HealSeconds));
            Assert.AreEqual(100, HealthCenterRules.HealthAt(20, 100, HealthCenterRules.HealSeconds * 3f), "never above max");
            Assert.AreEqual(0, HealthCenterRules.HealthAt(5, 0, 1f));
            for (float t = 0f; t <= HealthCenterRules.HealSeconds; t += 0.25f)
            {
                Assert.GreaterOrEqual(HealthCenterRules.HealthAt(20, 100, t + 0.25f), HealthCenterRules.HealthAt(20, 100, t), "monotonic");
            }
        }

        [Test]
        public void Capacity_CountsUnitsInsideAndOnTheWay()
        {
            Assert.IsTrue(HealthCenterRules.HasRoom(0, 0));
            Assert.IsTrue(HealthCenterRules.HasRoom(HealthCenterRules.Capacity - 1, 0));
            Assert.IsFalse(HealthCenterRules.HasRoom(HealthCenterRules.Capacity - 1, 1));
            Assert.IsFalse(HealthCenterRules.HasRoom(HealthCenterRules.Capacity, 0));
        }

        [Test]
        public void DisplayNames_PerMode()
        {
            Assert.AreEqual("Health Center", HealthCenterRules.GetDefaultDisplayName(GameMode.Medieval));
            Assert.AreEqual("Med Bay", HealthCenterRules.GetDefaultDisplayName(GameMode.SciFi));
        }

        // ============================================================== validator kataloğu
        [Test]
        public void DefaultCatalog_HasHealthCenterWithWoodAndGoldCost()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            BuildingSpec spec = state.KnownBuildings[BuildingType.HealthCenter];
            Assert.AreEqual(HealthCenterRules.DefaultWoodCost, spec.WoodCost);
            Assert.AreEqual(HealthCenterRules.DefaultFoodCost, spec.FoodCost);
            Assert.AreEqual(HealthCenterRules.DefaultGoldCost, spec.GoldCost);
            Assert.AreEqual(HealthCenterRules.DefaultFootprint, spec.Footprint);
        }

        [Test]
        public void ValidateBuild_HealthCenter_NeedsWoodAndGold()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.Wood = HealthCenterRules.DefaultWoodCost;
            state.Food = 0;
            state.Gold = HealthCenterRules.DefaultGoldCost;
            Assert.IsTrue(GameActionValidator.ValidateBuild(state, BuildingType.HealthCenter, new Vector2Int(10, 10), 1).Ok);

            state.Gold = HealthCenterRules.DefaultGoldCost - 1;
            Assert.IsFalse(GameActionValidator.ValidateBuild(state, BuildingType.HealthCenter, new Vector2Int(10, 10), 1).Ok);

            state.Gold = HealthCenterRules.DefaultGoldCost;
            state.Wood = HealthCenterRules.DefaultWoodCost - 1;
            Assert.IsFalse(GameActionValidator.ValidateBuild(state, BuildingType.HealthCenter, new Vector2Int(10, 10), 1).Ok);
        }

        // ============================================================== VsAI bot (Laya build_next + heuristic)
        private static BotWorldView ArmyView(int wounded)
        {
            return new BotWorldView
            {
                Workers = 8, Spearmen = 3, Archers = 2, Wood = 200, Food = 200, Gold = 100, Population = 13, PopulationCap = 25,
                TownCenters = 1, BarracksCount = 1, BarracksReady = true, WoundedUnits = wounded,
            };
        }

        [Test]
        public void Bot_BuildsHealthCenter_WhenTheArmyHasWoundedUnits()
        {
            Assert.Contains("health_center", BotPolicy.Builds);
            Assert.AreEqual("health_center", BotBuildPlanner.Plan(ArmyView(3), new BotConfig(), null, 0f));
            Assert.AreNotEqual("health_center", BotBuildPlanner.Plan(ArmyView(0), new BotConfig(), null, 0f), "healthy army, no attacks");
        }

        [Test]
        public void Bot_HealthCenterCandidate_NeedsReadyBarracks_OnlyOne_AndResources()
        {
            BotWorldView noBarracks = ArmyView(3);
            noBarracks.BarracksCount = 0; noBarracks.BarracksReady = false;
            CollectionAssert.DoesNotContain(BotPolicy.CandidateBuilds(noBarracks, new BotConfig()), "health_center");

            BotWorldView exists = ArmyView(3);
            exists.HealthCenters = 1;
            CollectionAssert.DoesNotContain(BotPolicy.CandidateBuilds(exists, new BotConfig()), "health_center");

            BotWorldView poor = ArmyView(3);
            poor.Gold = HealthCenterRules.DefaultGoldCost - 1;
            CollectionAssert.DoesNotContain(BotPolicy.CandidateBuilds(poor, new BotConfig()), "health_center");

            BotWorldView blocked = ArmyView(3);
            blocked.AllowedBuild = new System.Collections.Generic.List<string> { "none", "house" };
            CollectionAssert.DoesNotContain(BotPolicy.CandidateBuilds(blocked, new BotConfig()), "health_center");
        }

        [Test]
        public void Bot_RebuildsALostHealthCenter_AndReadsItFromTheRequest()
        {
            BotWorldView v = ArmyView(0);
            v.LostBuildings.Add("HealthCenter");
            Assert.AreEqual("health_center", BotBuildPlanner.Plan(v, new BotConfig(), null, 0f));

            BotDecideRequestDto r = new BotDecideRequestDto
            {
                wounded_units = 4,
                own_buildings = new[] { new BotBuildingCountDto { type = "HealthCenter", count = 1 } },
            };
            BotWorldView parsed = BotPolicy.ViewFromRequest(r);
            Assert.AreEqual(4, parsed.WoundedUnits);
            Assert.AreEqual(1, parsed.HealthCenters);
            StringAssert.Contains("\"wounded_units\":4", JsonUtility.ToJson(r), "field name matches ai/decision/bot_decider.py");
        }

        // ============================================================== AI Commander (Llama) plan şeması + snapshot
        [Test]
        public void AiPlanSchema_AcceptsBuildAndAttackOnHealthCenter()
        {
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "BUILD", building_type = "HealthCenter", reason = "heal" }));
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction
            {
                action_type = "ATTACK", target_zone = "North", target_type = "HealthCenter", count = 3, reason = "r"
            }));
            Assert.AreEqual(BuildingType.HealthCenter, AiPlanSchema.ToBuildingType("HealthCenter"));
        }

        [Test]
        public void AiSnapshot_UnitGroupSerializesWoundedAndHealing()
        {
            string json = JsonUtility.ToJson(new AiUnitGroup { type = "Spearman", count = 5, wounded = 2, healing = 1 });
            StringAssert.Contains("\"wounded\":2", json);
            StringAssert.Contains("\"healing\":1", json, "field names match ai/mcp_server/session.py UnitGroup");
        }

        // ============================================================== metinler
        [Test]
        public void Turkish_TextsExist()
        {
            GameLanguage previous = Loc.Current;
            Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
            try
            {
                Assert.AreEqual("Sağlık Merkezi", Loc.T("Health Center"));
                Assert.AreEqual("Revir", Loc.T("Med Bay"));
                Assert.AreEqual("İyileşmeye gidiyor: Revir", Loc.F("Going to the {0} to heal", Loc.T("Med Bay")));
                Assert.AreEqual("Sağlık Merkezi dolu (4/4).", Loc.T("The Health Center is full (4/4)."));
            }
            finally
            {
                Loc.SetLanguageWithoutSaving(previous);
            }
        }

        // ============================================================== editör aracının ürettiği asset'ler
        [Test]
        public void SetupTool_PrefabDataThemesAndUnitPrefabsAreReady()
        {
            BuildingData data = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Resources/BuildingData/HealthCenterData.asset");
            Assert.IsNotNull(data, "HealthCenterData.asset (Tools/RTS/Setup Health Centers)");
            Assert.AreEqual(BuildingType.HealthCenter, data.buildingType);
            Assert.AreEqual("Buildings/HealthCenter", data.resourcePrefabPath);

            GameObject prefab = UnityEngine.Resources.Load<GameObject>(data.resourcePrefabPath);
            Assert.IsNotNull(prefab, "Resources/Buildings/HealthCenter.prefab");
            Assert.IsNotNull(prefab.GetComponent<Building>());
            Assert.IsNotNull(prefab.GetComponent<HealthCenter>());
            Assert.IsNotNull(prefab.GetComponent<Photon.Pun.PhotonView>());

            foreach (string unit in new[] { "Worker", "Spearman", "Archer", "Cavalry" })
            {
                GameObject u = UnityEngine.Resources.Load<GameObject>("Units/" + unit);
                Assert.IsNotNull(u, unit);
                Assert.IsNotNull(u.GetComponent<UnitHealSeeker>(), unit + " prefab has UnitHealSeeker");
            }

            foreach (string path in new[] { "Modes/MedievalThemeData", "Modes/SciFiThemeData" })
            {
                ThemeData theme = UnityEngine.Resources.Load<ThemeData>(path);
                Assert.IsNotNull(theme, path);
                Assert.IsTrue(theme.TryGetBuildingVisual(HealthCenterRules.BuildingId, BuildingType.HealthCenter, out BuildingVisual v), path);
                Assert.IsNotNull(v.sprite, path + " sprite");
                string expected = theme.mode == GameMode.SciFi ? "scifiStructure_15" : "medievalStructure_04";
                StringAssert.Contains(expected, UnityEditor.AssetDatabase.GetAssetPath(v.sprite), path);
            }
        }
    }
}
#endif
