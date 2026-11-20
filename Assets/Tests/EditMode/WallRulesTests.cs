#if UNITY_EDITOR
using NUnit.Framework;
using RTS.Core;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// Duvar (BuildingType.Wall) malzeme kademeleri, yükseltme hattı ve kurulum maliyeti için EditMode testleri.
    /// </summary>
    [TestFixture]
    public class WallRulesTests
    {
        [Test]
        public void Wall_Is1x1_AndCostsWoodOnly()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            BuildingSpec spec = state.KnownBuildings[BuildingType.Wall];

            Assert.AreEqual(WallRules.DefaultWoodCost, spec.WoodCost);
            Assert.AreEqual(0, spec.FoodCost);
            Assert.AreEqual(0, spec.GoldCost);
            Assert.AreEqual(new Vector2Int(1, 1), spec.Footprint);
        }

        [Test]
        public void WallCost_IsSameAfterUpgrades()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            BuildingSpec before = state.KnownBuildings[BuildingType.Wall];

            state.ResearchedTechs.Add(TechType.WallUpgrade1);
            state.ResearchedTechs.Add(TechType.WallUpgrade2);
            BuildingSpec after = state.KnownBuildings[BuildingType.Wall];

            Assert.AreEqual(before.WoodCost, after.WoodCost);
            Assert.AreEqual(before.GoldCost, after.GoldCost);
        }

        [Test]
        public void MaterialNames_FollowModeTiers()
        {
            Assert.AreEqual("Wood", WallRules.GetMaterialName(GameMode.Medieval, 0));
            Assert.AreEqual("Stone", WallRules.GetMaterialName(GameMode.Medieval, 1));
            Assert.AreEqual("Brick", WallRules.GetMaterialName(GameMode.Medieval, 2));

            Assert.AreEqual("Cement", WallRules.GetMaterialName(GameMode.SciFi, 0));
            Assert.AreEqual("Iron", WallRules.GetMaterialName(GameMode.SciFi, 1));
            Assert.AreEqual("Obsidian", WallRules.GetMaterialName(GameMode.SciFi, 2));

            Assert.AreEqual("Stone", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Wall, 1));
            Assert.AreEqual("Obsidian", UpgradeCatalog.GetMaterialName(GameMode.SciFi, UpgradeLine.Wall, 2));
        }

        [Test]
        public void MaxHealth_IncreasesWithEveryTier()
        {
            foreach (GameMode mode in new[] { GameMode.Medieval, GameMode.SciFi })
            {
                for (int level = 1; level <= WallRules.MaxLevel; level++)
                {
                    Assert.Greater(WallRules.GetMaxHealth(mode, level), WallRules.GetMaxHealth(mode, level - 1),
                        $"{mode} kademe {level} canı bir öncekinden yüksek olmalı.");
                }
            }
        }

        [Test]
        public void UpgradedHealth_KeepsDamage_WhenConstructed()
        {
            // 300 canlı duvar 100 hasar almış (200), 600 canlı kademeye geçince 500 olmalı
            Assert.AreEqual(500, WallRules.ComputeUpgradedHealth(200, 300, 600, constructed: true));
            // Hasarsız duvar yeni azami cana çıkar
            Assert.AreEqual(600, WallRules.ComputeUpgradedHealth(300, 300, 600, constructed: true));
            // İnşa halindeki duvar oranla ölçeklenir (%20 → %20)
            Assert.AreEqual(120, WallRules.ComputeUpgradedHealth(60, 300, 600, constructed: false));
            // Yıkılmış duvar diriltilmez
            Assert.AreEqual(0, WallRules.ComputeUpgradedHealth(0, 300, 600, constructed: true));
        }

        [Test]
        public void WallUpgradeLine_IsResearchedAtResearchBuilding_InOrder()
        {
            Assert.AreEqual(WallRules.MaxLevel, UpgradeCatalog.GetMaxLevel(UpgradeLine.Wall));
            Assert.AreEqual(TechType.WallUpgrade1, UpgradeCatalog.GetTech(UpgradeLine.Wall, 1));
            Assert.AreEqual(TechType.WallUpgrade2, UpgradeCatalog.GetTech(UpgradeLine.Wall, 2));
            Assert.AreEqual(TechType.None, UpgradeCatalog.GetTech(UpgradeLine.Wall, 3));

            Assert.IsTrue(UpgradeCatalog.TryGetTier(TechType.WallUpgrade2, out UpgradeLine line, out int level));
            Assert.AreEqual(UpgradeLine.Wall, line);
            Assert.AreEqual(2, level);

            Assert.AreEqual(TechType.None, UpgradeCatalog.GetPrerequisite(TechType.WallUpgrade1));
            Assert.AreEqual(TechType.WallUpgrade1, UpgradeCatalog.GetPrerequisite(TechType.WallUpgrade2));

            TechSpec spec = UpgradeCatalog.CreateTechSpec(TechType.WallUpgrade1);
            CollectionAssert.Contains(spec.AllowedBuildings, BuildingType.Blacksmith);
        }

        [Test]
        public void ValidateResearch_WallUpgrade2_RequiresWallUpgrade1()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.Wood = 1000;
            state.Food = 1000;
            state.Gold = 1000;

            Assert.IsFalse(GameActionValidator.ValidateResearch(state, TechType.WallUpgrade2, BuildingType.Blacksmith, false).Ok);
            Assert.IsTrue(GameActionValidator.ValidateResearch(state, TechType.WallUpgrade1, BuildingType.Blacksmith, false).Ok);
            Assert.IsFalse(GameActionValidator.ValidateResearch(state, TechType.WallUpgrade1, BuildingType.Barracks, false).Ok);

            state.ResearchedTechs.Add(TechType.WallUpgrade1);
            Assert.IsTrue(GameActionValidator.ValidateResearch(state, TechType.WallUpgrade2, BuildingType.Blacksmith, false).Ok);
        }
    }
}
#endif
