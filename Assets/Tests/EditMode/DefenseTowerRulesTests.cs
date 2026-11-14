#if UNITY_EDITOR
using NUnit.Framework;
using RTS.Core;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// Savunma kulesi (BuildingType.DefenseTower), Sci-Fi tank roketleri ve nüfus sınırı kuralları için EditMode testleri.
    /// </summary>
    [TestFixture]
    public class DefenseTowerRulesTests
    {
        [Test]
        public void Tower_IsBuiltWithGoldOnly()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            BuildingSpec spec = state.KnownBuildings[BuildingType.DefenseTower];

            Assert.AreEqual(0, spec.WoodCost);
            Assert.AreEqual(0, spec.FoodCost);
            Assert.AreEqual(DefenseTowerRules.DefaultGoldCost, spec.GoldCost);
            Assert.AreEqual(DefenseTowerRules.DefaultFootprint, spec.Footprint);
        }

        [Test]
        public void ValidateBuild_Tower_RequiresGoldButNoWood()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.Wood = 0;
            state.Food = 0;
            state.Gold = DefenseTowerRules.DefaultGoldCost;

            Assert.IsTrue(GameActionValidator.ValidateBuild(state, BuildingType.DefenseTower, new Vector2Int(10, 10), 1).Ok);

            state.Gold = DefenseTowerRules.DefaultGoldCost - 1;
            Assert.IsFalse(GameActionValidator.ValidateBuild(state, BuildingType.DefenseTower, new Vector2Int(10, 10), 1).Ok);
        }

        [Test]
        public void Medieval_OnlyArchersCanAttackTower()
        {
            Assert.IsTrue(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Archer, BuildingType.DefenseTower, GameMode.Medieval));
            Assert.IsFalse(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Spearman, BuildingType.DefenseTower, GameMode.Medieval));
            Assert.IsFalse(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Cavalry, BuildingType.DefenseTower, GameMode.Medieval));
            Assert.IsFalse(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Worker, BuildingType.DefenseTower, GameMode.Medieval));
        }

        [Test]
        public void SciFi_OnlyTanksCanAttackTurret()
        {
            Assert.IsTrue(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Cavalry, BuildingType.DefenseTower, GameMode.SciFi));
            Assert.IsFalse(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Archer, BuildingType.DefenseTower, GameMode.SciFi));
            Assert.IsFalse(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Spearman, BuildingType.DefenseTower, GameMode.SciFi));
            Assert.IsFalse(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Worker, BuildingType.DefenseTower, GameMode.SciFi));
        }

        [Test]
        public void OtherBuildings_CanBeAttackedByAnyUnit()
        {
            foreach (GameMode mode in new[] { GameMode.Medieval, GameMode.SciFi })
            {
                Assert.IsTrue(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Spearman, BuildingType.TownCenter, mode));
                Assert.IsTrue(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Worker, BuildingType.Mine, mode));
                Assert.IsTrue(DefenseTowerRules.CanUnitAttackBuilding(UnitType.Cavalry, BuildingType.House, mode));
            }
        }

        [Test]
        public void Garrison_MedievalArcherOnly_SciFiInfantry()
        {
            Assert.IsTrue(DefenseTowerRules.CanGarrison(UnitType.Archer, GameMode.Medieval));
            Assert.IsFalse(DefenseTowerRules.CanGarrison(UnitType.Spearman, GameMode.Medieval));
            Assert.IsFalse(DefenseTowerRules.CanGarrison(UnitType.Cavalry, GameMode.Medieval));
            Assert.IsFalse(DefenseTowerRules.CanGarrison(UnitType.Worker, GameMode.Medieval));

            Assert.IsTrue(DefenseTowerRules.CanGarrison(UnitType.Archer, GameMode.SciFi));
            Assert.IsTrue(DefenseTowerRules.CanGarrison(UnitType.Spearman, GameMode.SciFi));
            Assert.IsFalse(DefenseTowerRules.CanGarrison(UnitType.Cavalry, GameMode.SciFi));
            Assert.IsFalse(DefenseTowerRules.CanGarrison(UnitType.Worker, GameMode.SciFi));
        }

        [Test]
        public void RocketTank_OnlyCavalryInSciFi()
        {
            Assert.IsTrue(DefenseTowerRules.IsRocketTank(UnitType.Cavalry, GameMode.SciFi));
            Assert.IsFalse(DefenseTowerRules.IsRocketTank(UnitType.Cavalry, GameMode.Medieval));
            Assert.IsFalse(DefenseTowerRules.IsRocketTank(UnitType.Archer, GameMode.SciFi));
        }

        [Test]
        public void TowerAndTankDefaults_HaveCooldowns()
        {
            Assert.Greater(DefenseTowerRules.GetAttackCooldown(GameMode.SciFi), 1f, "Roket taretinin dolum süresi olmalı.");
            Assert.Greater(DefenseTowerRules.GetAttackCooldown(GameMode.Medieval), 0.5f);
            Assert.Greater(DefenseTowerRules.GetTankRocketCooldown(), 1f, "Tank roketleri art arda ateşlenmemeli.");
            Assert.Greater(DefenseTowerRules.GetTankRocketRange(), 1.5f, "Tank roketi uzaktan ateşlenmeli.");
        }

        [Test]
        public void ModeDataOverrides_AreUsed_ZeroFallsBackToDefaults()
        {
            GameModeData data = ScriptableObject.CreateInstance<GameModeData>();
            try
            {
                Assert.AreEqual(DefenseTowerRules.SciFiDefaultDamage, DefenseTowerRules.GetAttackDamage(GameMode.SciFi, data));
                Assert.AreEqual(DefenseTowerRules.MedievalDefaultRange, DefenseTowerRules.GetAttackRange(GameMode.Medieval, data));
                Assert.AreEqual(DefenseTowerRules.DefaultTankRocketCooldown, DefenseTowerRules.GetTankRocketCooldown(data));

                data.towerAttackDamage = 7;
                data.towerAttackRange = 4f;
                data.towerAttackCooldown = 5f;
                data.tankRocketCooldown = 4f;
                data.tankRocketRange = 3f;
                data.tankRocketDamageMultiplier = 1.5f;

                Assert.AreEqual(7, DefenseTowerRules.GetAttackDamage(GameMode.SciFi, data));
                Assert.AreEqual(4f, DefenseTowerRules.GetAttackRange(GameMode.Medieval, data));
                Assert.AreEqual(5f, DefenseTowerRules.GetAttackCooldown(GameMode.SciFi, data));
                Assert.AreEqual(4f, DefenseTowerRules.GetTankRocketCooldown(data));
                Assert.AreEqual(3f, DefenseTowerRules.GetTankRocketRange(data));
                Assert.AreEqual(1.5f, DefenseTowerRules.GetTankRocketDamageMultiplier(data));
            }
            finally
            {
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void PopulationCap_StartsAt25()
        {
            Assert.AreEqual(25, PlayerState.TownCenterPopulationCap);
            Assert.AreEqual(25, new PlayerState().MaxPopulation);

            BuildingData townCenter = ScriptableObject.CreateInstance<BuildingData>();
            try
            {
                Assert.AreEqual(25, townCenter.populationBonus);
            }
            finally
            {
                Object.DestroyImmediate(townCenter);
            }
        }
    }
}
#endif
