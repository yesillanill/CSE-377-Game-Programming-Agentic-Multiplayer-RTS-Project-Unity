#if UNITY_EDITOR
using NUnit.Framework;
using RTS.Core;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// Maden (BuildingType.Mine) kurulum doğrulaması ve moda göre üretim ayarları için EditMode testleri.
    /// </summary>
    [TestFixture]
    public class MineRulesTests
    {
        [Test]
        public void Mine_IsBuiltWithGoldOnly()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            BuildingSpec spec = state.KnownBuildings[BuildingType.Mine];

            Assert.AreEqual(0, spec.WoodCost);
            Assert.AreEqual(0, spec.FoodCost);
            Assert.AreEqual(MineRules.DefaultGoldCost, spec.GoldCost);
            Assert.AreEqual(new Vector2Int(2, 2), spec.Footprint);
        }

        [Test]
        public void ValidateBuild_Mine_RequiresGoldButNoWood()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.Wood = 0;
            state.Food = 0;
            state.Gold = MineRules.DefaultGoldCost;

            Assert.IsTrue(GameActionValidator.ValidateBuild(state, BuildingType.Mine, new Vector2Int(10, 10), 1).Ok);

            state.Gold = MineRules.DefaultGoldCost - 1;
            Assert.IsFalse(GameActionValidator.ValidateBuild(state, BuildingType.Mine, new Vector2Int(10, 10), 1).Ok);
        }

        [Test]
        public void GameModeData_MiningDefaults_AreSetForBothModes()
        {
            foreach (GameMode mode in new[] { GameMode.Medieval, GameMode.SciFi })
            {
                GameModeData data = ScriptableObject.CreateInstance<GameModeData>();
                data.ApplyDefaultsForMode(mode);
                Assert.Greater(data.mineGoldPerCycle, 0, $"{mode} mineGoldPerCycle");
                Assert.GreaterOrEqual(data.mineCycleSeconds, 1f, $"{mode} mineCycleSeconds");
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void DefaultThemes_ContainModeSpecificMineNames()
        {
            ThemeData medieval = GameModeData.CreateDefaultTheme(GameMode.Medieval);
            ThemeData sciFi = GameModeData.CreateDefaultTheme(GameMode.SciFi);

            Assert.AreEqual("Mine", medieval.GetBuildingDisplayName(BuildingType.Mine, "?"));
            Assert.AreEqual("Gold Refinery", sciFi.GetBuildingDisplayName(BuildingType.Mine, "?"));

            Object.DestroyImmediate(medieval);
            Object.DestroyImmediate(sciFi);
        }

        [Test]
        public void Progress01_IsClampedToCycle()
        {
            Assert.AreEqual(0f, MineRules.Progress01(-5f));
            Assert.AreEqual(1f, MineRules.Progress01(MineRules.CycleSeconds * 3f));
        }
    }
}
#endif
