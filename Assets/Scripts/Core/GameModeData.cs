using UnityEngine;

namespace RTS.Core
{
    [CreateAssetMenu(fileName = "GameModeData", menuName = "RTS/Game Mode Data")]
    public class GameModeData : ScriptableObject
    {
        [Header("Identity")]
        public GameMode mode = GameMode.Medieval;
        public string displayName = "Medieval";

        [Header("Periodic Resource Spawn Settings")]
        [Min(1f)]
        [Tooltip("Interval in seconds between periodic resource spawn ticks (Medieval=15s, Sci-Fi=30s).")]
        public float spawnIntervalSeconds = 15f;

        [Min(0)]
        [Tooltip("Number of resource nodes spawned per periodic tick by Master Client (Medieval=2, Sci-Fi=1).")]
        public int spawnAmountPerTick = 2;

        [Min(1)]
        [Tooltip("Maximum active resource nodes allowed on the map at once (Medieval=150, Sci-Fi=90).")]
        public int maxActiveNodes = 150;

        [Header("Initial Map Resource Counts")]
        [Min(0)] public int initialWoodNodes = 120;
        [Min(0)] public int initialFoodNodes = 20;
        [Min(0)] public int initialGoldNodes = 10;

        [Header("Guaranteed Starting Base Resource Counts")]
        [Min(0)] public int guaranteedWoodNodes = 8;
        [Min(0)] public int guaranteedFoodNodes = 3;
        [Min(0)] public int guaranteedGoldNodes = 1;

        [Header("Unit Stat Scaling")]
        [Min(0.1f)]
        [Tooltip("Multiplier applied to every unit's UnitData.maxHealth in this mode (Medieval=1.0, Sci-Fi=1.5).")]
        public float unitHealthMultiplier = 1f;

        [Min(0.1f)]
        [Tooltip("Multiplier applied to every unit's UnitData.attackDamage in this mode (Medieval=1.0, Sci-Fi=1.5).")]
        public float unitDamageMultiplier = 1f;

        [Header("Farming")]
        [Min(0)]
        [Tooltip("Wood cost of a single farm plot cell.")]
        public int farmPlotWoodCost = 10;

        [Min(0)]
        [Tooltip("Food unit 'x' used by farming: planting wheat costs 1x food and harvesting gives 3x food (net profit 2x). " +
                 "0 = use the regular per-gather food amount (ResourceNode.AmountPerGather).")]
        public int farmFoodUnit = 0;

        [Min(5f)]
        [Tooltip("Seconds wheat needs to grow from seed to harvestable.")]
        public float wheatGrowSeconds = 45f;

        [Header("Mining")]
        [Min(1)]
        [Tooltip("Gold produced by a mine each production cycle while its assigned worker is working there.")]
        public int mineGoldPerCycle = 10;

        [Min(1f)]
        [Tooltip("Seconds between two gold payouts of a working mine.")]
        public float mineCycleSeconds = 10f;

        [Header("Defense Tower (0 = mode default, see DefenseTowerRules)")]
        [Min(0)]
        [Tooltip("Damage of one tower shot (Medieval arrow / Sci-Fi rocket). 0 = mode default.")]
        public int towerAttackDamage = 0;

        [Min(0f)]
        [Tooltip("Tower attack range in world units. 0 = mode default.")]
        public float towerAttackRange = 0f;

        [Min(0f)]
        [Tooltip("Seconds between two tower shots (rocket reload time in Sci-Fi). 0 = mode default.")]
        public float towerAttackCooldown = 0f;

        [Header("Sci-Fi Tank Rockets (0 = mode default, see DefenseTowerRules)")]
        [Min(0f)]
        [Tooltip("Attack range of tanks firing rockets (Sci-Fi only). 0 = mode default.")]
        public float tankRocketRange = 0f;

        [Min(0f)]
        [Tooltip("Seconds between two tank rockets so tanks cannot fire back to back (Sci-Fi only). 0 = mode default.")]
        public float tankRocketCooldown = 0f;

        [Min(0f)]
        [Tooltip("Damage multiplier of a tank rocket compared to the tank's base attack (Sci-Fi only). 0 = mode default.")]
        public float tankRocketDamageMultiplier = 0f;

        [Header("Visual Theme")]
        public ThemeData theme;

        public void ApplyDefaultsForMode(GameMode targetMode)
        {
            mode = targetMode;
            if (targetMode == GameMode.SciFi)
            {
                displayName = "Sci-Fi";
                spawnIntervalSeconds = 30f;
                spawnAmountPerTick = 1;
                maxActiveNodes = 90;
                initialWoodNodes = 72;
                initialFoodNodes = 12;
                initialGoldNodes = 6;
                guaranteedWoodNodes = 5;
                guaranteedFoodNodes = 2;
                guaranteedGoldNodes = 1;
                unitHealthMultiplier = 1.5f;
                unitDamageMultiplier = 1.5f;
                farmPlotWoodCost = 10;
                farmFoodUnit = 0;
                wheatGrowSeconds = 45f;
                mineGoldPerCycle = 10;
                mineCycleSeconds = 10f;
            }
            else
            {
                displayName = "Medieval";
                spawnIntervalSeconds = 15f;
                spawnAmountPerTick = 2;
                maxActiveNodes = 150;
                initialWoodNodes = 120;
                initialFoodNodes = 20;
                initialGoldNodes = 10;
                guaranteedWoodNodes = 8;
                guaranteedFoodNodes = 3;
                guaranteedGoldNodes = 1;
                unitHealthMultiplier = 1f;
                unitDamageMultiplier = 1f;
                farmPlotWoodCost = 10;
                farmFoodUnit = 0;
                wheatGrowSeconds = 45f;
                mineGoldPerCycle = 10;
                mineCycleSeconds = 10f;
            }
        }

        public static ThemeData CreateDefaultTheme(GameMode targetMode)
        {
            ThemeData themeData = CreateInstance<ThemeData>();
            themeData.mode = targetMode;
            themeData.themeName = targetMode == GameMode.SciFi ? "Sci-Fi" : "Medieval";

            if (targetMode == GameMode.SciFi)
            {
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "worker",
                    unitType = UnitType.Worker,
                    displayName = "Engineer",
                    spriteScale = 1f,
                    facingMode = FacingMode.FlipX,
                    spriteForwardAngleOffset = 0f
                });
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "spearman",
                    unitType = UnitType.Spearman,
                    displayName = "Marine",
                    spriteScale = 1f,
                    facingMode = FacingMode.FlipX,
                    spriteForwardAngleOffset = 0f
                });
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "archer",
                    unitType = UnitType.Archer,
                    displayName = "Sniper",
                    spriteScale = 1f,
                    facingMode = FacingMode.FlipX,
                    spriteForwardAngleOffset = 0f
                });
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "cavalry",
                    unitType = UnitType.Cavalry,
                    displayName = "Tank",
                    spriteScale = 1f,
                    facingMode = FacingMode.RotateToMovement,
                    spriteForwardAngleOffset = 0f
                });

                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "towncenter",
                    buildingType = BuildingType.TownCenter,
                    displayName = "Command Center",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "house",
                    buildingType = BuildingType.House,
                    displayName = "Habitat",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "barracks",
                    buildingType = BuildingType.Barracks,
                    displayName = "Armory",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "stable",
                    buildingType = BuildingType.Stable,
                    displayName = "Vehicle Bay",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "blacksmith",
                    buildingType = BuildingType.Blacksmith,
                    displayName = "Tech Lab",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "mine",
                    buildingType = BuildingType.Mine,
                    displayName = "Gold Refinery",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = DefenseTowerRules.BuildingId,
                    buildingType = BuildingType.DefenseTower,
                    displayName = DefenseTowerRules.SciFiDisplayName,
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = WallRules.BuildingId,
                    buildingType = BuildingType.Wall,
                    displayName = WallRules.DisplayNameDefault,
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = HealthCenterRules.BuildingId,
                    buildingType = BuildingType.HealthCenter,
                    displayName = HealthCenterRules.SciFiDisplayName,
                    spriteScale = 1f
                });
            }
            else
            {
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "worker",
                    unitType = UnitType.Worker,
                    displayName = "Worker",
                    spriteScale = 1f,
                    facingMode = FacingMode.FlipX,
                    spriteForwardAngleOffset = 0f
                });
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "spearman",
                    unitType = UnitType.Spearman,
                    displayName = "Spearman",
                    spriteScale = 1f,
                    facingMode = FacingMode.FlipX,
                    spriteForwardAngleOffset = 0f
                });
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "archer",
                    unitType = UnitType.Archer,
                    displayName = "Archer",
                    spriteScale = 1f,
                    facingMode = FacingMode.FlipX,
                    spriteForwardAngleOffset = 0f
                });
                themeData.unitVisuals.Add(new UnitVisual
                {
                    unitId = "cavalry",
                    unitType = UnitType.Cavalry,
                    displayName = "Cavalry",
                    spriteScale = 1f,
                    facingMode = FacingMode.FlipX,
                    spriteForwardAngleOffset = 0f
                });

                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "towncenter",
                    buildingType = BuildingType.TownCenter,
                    displayName = "Town Center",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "house",
                    buildingType = BuildingType.House,
                    displayName = "House",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "barracks",
                    buildingType = BuildingType.Barracks,
                    displayName = "Barracks",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "stable",
                    buildingType = BuildingType.Stable,
                    displayName = "Stable",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "blacksmith",
                    buildingType = BuildingType.Blacksmith,
                    displayName = "Blacksmith",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = "mine",
                    buildingType = BuildingType.Mine,
                    displayName = "Mine",
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = DefenseTowerRules.BuildingId,
                    buildingType = BuildingType.DefenseTower,
                    displayName = DefenseTowerRules.MedievalDisplayName,
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = WallRules.BuildingId,
                    buildingType = BuildingType.Wall,
                    displayName = WallRules.DisplayNameDefault,
                    spriteScale = 1f
                });
                themeData.buildingVisuals.Add(new BuildingVisual
                {
                    buildingId = HealthCenterRules.BuildingId,
                    buildingType = BuildingType.HealthCenter,
                    displayName = HealthCenterRules.MedievalDisplayName,
                    spriteScale = 1f
                });
            }

            themeData.resourceNodeVisuals.Add(new ResourceNodeVisual
            {
                resourceType = ResourceType.Wood,
                displayName = "Wood",
                spriteScale = 1f
            });
            themeData.resourceNodeVisuals.Add(new ResourceNodeVisual
            {
                resourceType = ResourceType.Food,
                displayName = "Food",
                spriteScale = 1f
            });
            themeData.resourceNodeVisuals.Add(new ResourceNodeVisual
            {
                resourceType = ResourceType.Gold,
                displayName = "Gold",
                spriteScale = 1f
            });

            return themeData;
        }

        public static GameModeData CreateRuntimeFallback(GameMode targetMode)
        {
            GameModeData data = CreateInstance<GameModeData>();
            data.name = targetMode + "ModeData_RuntimeFallback";
            data.ApplyDefaultsForMode(targetMode);
            data.theme = CreateDefaultTheme(targetMode);
            return data;
        }
    }
}

