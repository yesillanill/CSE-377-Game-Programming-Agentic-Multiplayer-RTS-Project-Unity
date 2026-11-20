using System;
using System.Collections.Generic;
using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Doğrulama sonucunu tutan saf C# veri yapısı (Kural 3).
    /// </summary>
    public struct ValidationResult
    {
        public bool Ok;
        public string Reason;

        public static ValidationResult Success() => new ValidationResult { Ok = true, Reason = string.Empty };
        public static ValidationResult Fail(string reason) => new ValidationResult { Ok = false, Reason = reason };
    }

    /// <summary>
    /// Birim maliyet ve gereksinim özeti (Unity objesi olmadan da test edilebilmesi için).
    /// </summary>
    [Serializable]
    public class UnitSpec
    {
        public UnitType UnitType;
        public int WoodCost;
        public int FoodCost;
        public int GoldCost;
        public int PopulationCost = 1;
        public BuildingType RequiredBuilding;
    }

    /// <summary>
    /// Bina maliyet ve boyut özeti.
    /// </summary>
    [Serializable]
    public class BuildingSpec
    {
        public BuildingType BuildingType;
        public int WoodCost;
        public int FoodCost;
        public int GoldCost;
        public Vector2Int Footprint = new Vector2Int(2, 2);
    }

    /// <summary>
    /// Teknoloji maliyet ve önkoşul özeti.
    /// </summary>
    [Serializable]
    public class TechSpec
    {
        public TechType TechType;
        public int WoodCost;
        public int FoodCost;
        public int GoldCost;
        public BuildingType[] AllowedBuildings = Array.Empty<BuildingType>();
        public TechType[] Prerequisites = Array.Empty<TechType>();
    }

    /// <summary>
    /// Oyuncunun anlık ekonomik, askeri ve teknolojik durumunu temsil eden saf C# DTO (FAZ 4).
    /// MonoBehaviour'dan bağımsız olduğu için NUnit testlerinde doğrudan örneklenebilir.
    /// </summary>
    public class PlayerState
    {
        /// <summary>
        /// Town Center'ın sağladığı temel nüfus (birim) sınırı. Oyunda aynı anda bulunabilecek birim sayısı bu değerle başlar
        /// (TownCenterData.populationBonus); her House +5 ekler.
        /// </summary>
        public const int TownCenterPopulationCap = 25;

        public int PlayerId = 1;
        public int Wood = 200;
        public int Food = 200;
        public int Gold = 100;
        public int CurrentPopulation = 0;
        public int MaxPopulation = TownCenterPopulationCap;
        public Vector2Int MapSize = new Vector2Int(64, 64);

        // Tamamlanmış binaların türleri
        public HashSet<BuildingType> CompletedBuildings = new HashSet<BuildingType>();

        // Birim sayıları
        public Dictionary<UnitType, int> UnitCounts = new Dictionary<UnitType, int>();

        // Araştırılmış teknolojiler
        public HashSet<TechType> ResearchedTechs = new HashSet<TechType>();

        // Tanımlı birim, bina ve teknoloji tabloları
        public Dictionary<UnitType, UnitSpec> KnownUnits = new Dictionary<UnitType, UnitSpec>();
        public Dictionary<BuildingType, BuildingSpec> KnownBuildings = new Dictionary<BuildingType, BuildingSpec>();
        public Dictionary<TechType, TechSpec> KnownTechs = new Dictionary<TechType, TechSpec>();

        // Hücre yürünebilirlik ve görünürlük delegeleri (varsayılan: harita sınırları içi geçerli)
        public Func<Vector2Int, bool> IsCellWalkable;
        public Func<Vector2Int, bool> IsCellVisible;

        // Hücre Fog of War'da en az bir kez keşfedilmiş mi? (null ise kontrol yapılmaz)
        public Func<Vector2Int, bool> IsCellExplored;

        /// <summary>
        /// Standart oyun tablolarıyla (Worker, Spearman, Archer, Cavalry, TownCenter, House, Barracks, Stable, silah/zırh yükseltmeleri)
        /// varsayılan bir PlayerState oluşturur.
        /// </summary>
        public static PlayerState CreateWithDefaultCatalog(int playerId = 1)
        {
            PlayerState state = new PlayerState { PlayerId = playerId };

            state.KnownUnits[UnitType.Worker] = new UnitSpec
            {
                UnitType = UnitType.Worker, WoodCost = 0, FoodCost = 50, GoldCost = 0,
                PopulationCost = 1, RequiredBuilding = BuildingType.TownCenter
            };
            state.KnownUnits[UnitType.Spearman] = new UnitSpec
            {
                UnitType = UnitType.Spearman, WoodCost = 0, FoodCost = 60, GoldCost = 20,
                PopulationCost = 1, RequiredBuilding = BuildingType.Barracks
            };
            state.KnownUnits[UnitType.Archer] = new UnitSpec
            {
                UnitType = UnitType.Archer, WoodCost = 30, FoodCost = 40, GoldCost = 0,
                PopulationCost = 1, RequiredBuilding = BuildingType.Barracks
            };
            state.KnownUnits[UnitType.Cavalry] = new UnitSpec
            {
                UnitType = UnitType.Cavalry, WoodCost = 0, FoodCost = 80, GoldCost = 40,
                PopulationCost = 1, RequiredBuilding = BuildingType.Stable
            };

            state.KnownBuildings[BuildingType.TownCenter] = new BuildingSpec
            {
                BuildingType = BuildingType.TownCenter, WoodCost = 0, FoodCost = 0, GoldCost = 0,
                Footprint = new Vector2Int(3, 3)
            };
            state.KnownBuildings[BuildingType.House] = new BuildingSpec
            {
                BuildingType = BuildingType.House, WoodCost = 30, FoodCost = 0, GoldCost = 0,
                Footprint = new Vector2Int(2, 2)
            };
            state.KnownBuildings[BuildingType.Barracks] = new BuildingSpec
            {
                BuildingType = BuildingType.Barracks, WoodCost = 100, FoodCost = 0, GoldCost = 0,
                Footprint = new Vector2Int(3, 3)
            };
            state.KnownBuildings[BuildingType.Stable] = new BuildingSpec
            {
                BuildingType = BuildingType.Stable, WoodCost = 120, FoodCost = 0, GoldCost = 20,
                Footprint = new Vector2Int(3, 3)
            };
            state.KnownBuildings[BuildingType.Blacksmith] = new BuildingSpec
            {
                BuildingType = BuildingType.Blacksmith, WoodCost = 120, FoodCost = 0, GoldCost = 40,
                Footprint = new Vector2Int(3, 3)
            };
            // Maden yalnızca altınla kurulur (bkz. MineData.asset)
            state.KnownBuildings[BuildingType.Mine] = new BuildingSpec
            {
                BuildingType = BuildingType.Mine, WoodCost = 0, FoodCost = 0, GoldCost = MineRules.DefaultGoldCost,
                Footprint = new Vector2Int(2, 2)
            };
            // Savunma kulesi yalnızca altınla kurulur (bkz. TowerData.asset)
            state.KnownBuildings[BuildingType.DefenseTower] = new BuildingSpec
            {
                BuildingType = BuildingType.DefenseTower, WoodCost = 0, FoodCost = 0, GoldCost = DefenseTowerRules.DefaultGoldCost,
                Footprint = DefenseTowerRules.DefaultFootprint
            };
            // Duvar (1x1): maliyeti malzeme kademesinden bağımsızdır (bkz. WallData.asset)
            state.KnownBuildings[BuildingType.Wall] = new BuildingSpec
            {
                BuildingType = BuildingType.Wall, WoodCost = WallRules.DefaultWoodCost, FoodCost = 0, GoldCost = 0,
                Footprint = WallRules.Footprint
            };

            // Sağlık merkezi: yaralı birimler (%30 altı) kendiliğinden gelip iyileşir (bkz. HealthCenterData.asset)
            state.KnownBuildings[BuildingType.HealthCenter] = new BuildingSpec
            {
                BuildingType = BuildingType.HealthCenter, WoodCost = HealthCenterRules.DefaultWoodCost,
                FoodCost = HealthCenterRules.DefaultFoodCost, GoldCost = HealthCenterRules.DefaultGoldCost,
                Footprint = HealthCenterRules.DefaultFootprint
            };

            // Silah (3 kademe) ve zırh (4 kademe) yükseltmeleri
            UpgradeCatalog.RegisterAll(state.KnownTechs);

            state.IsCellWalkable = cell =>
                cell.x >= 0 && cell.x < state.MapSize.x &&
                cell.y >= 0 && cell.y < state.MapSize.y;

            state.IsCellVisible = _ => true;
            return state;
        }
    }

    /// <summary>
    /// Tüm oyun aksiyonlarını çalıştırmadan önce kurallara göre doğrulayan saf C# statik sınıf (Kural 3 & FAZ 4).
    /// </summary>
    public static class GameActionValidator
    {
        public const int MinTrainCount = 1;
        public const int MaxTrainCount = 20;

        /// <summary>Uyarı mesajlarında aktif modun birim adı (Sci-Fi: Cavalry → Tank).</summary>
        private static string UnitName(UnitType unitType)
        {
            ThemeData theme = GameModeController.CurrentTheme;
            return theme != null ? theme.GetUnitDisplayName(unitType, unitType.ToString()) : unitType.ToString();
        }

        /// <summary>Uyarı mesajlarında aktif modun teknoloji adı (ör. "Iron Weapons").</summary>
        private static string TechName(TechType techType)
        {
            string name = UpgradeCatalog.GetTechDisplayName(GameModeController.CurrentModeType, techType);
            return string.IsNullOrWhiteSpace(name) ? techType.ToString() : name;
        }

        /// <summary>Uyarı mesajlarında aktif modun bina adı (Sci-Fi: Stable → Vehicle Bay).</summary>
        private static string BuildingName(BuildingType buildingType)
        {
            ThemeData theme = GameModeController.CurrentTheme;
            return theme != null ? theme.GetBuildingDisplayName(buildingType, buildingType.ToString()) : buildingType.ToString();
        }

        /// <summary>
        /// Birim eğitimi (TRAIN_UNIT) isteğini doğrular:
        /// - Bilinmeyen birim türü
        /// - Sayı aralığı (1-20)
        /// - Seçili/ilgili binanın tamamlanmış olması ve birimle uyumlu olması
        /// - Oyuncunun gerekli binaya sahip olması
        /// - Kaynak yeterliliği
        /// - Nüfus kapasitesi
        /// </summary>
        public static ValidationResult ValidateTrainUnit(
            PlayerState state,
            UnitType unitType,
            int count,
            BuildingType producerBuildingType = BuildingType.None,
            bool isProducerConstructed = true,
            int producerOwnerId = -1)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (producerOwnerId != -1 && producerOwnerId != state.PlayerId)
                return ValidationResult.Fail("This building does not belong to you.");

            if (unitType == UnitType.None || !state.KnownUnits.TryGetValue(unitType, out UnitSpec spec))
                return ValidationResult.Fail($"Unknown unit type: {unitType}");

            if (count < MinTrainCount || count > MaxTrainCount)
                return ValidationResult.Fail($"Invalid train count ({count}). Must be between 1 and {MaxTrainCount}.");

            if (!isProducerConstructed)
                return ValidationResult.Fail("Building construction is not finished yet.");

            if (producerBuildingType != BuildingType.None && producerBuildingType != spec.RequiredBuilding)
                return ValidationResult.Fail($"{UnitName(unitType)} can only be trained at {BuildingName(spec.RequiredBuilding)}.");

            if (!state.CompletedBuildings.Contains(spec.RequiredBuilding))
                return ValidationResult.Fail($"Required building ({BuildingName(spec.RequiredBuilding)}) is missing or not completed.");

            int totalWood = spec.WoodCost * count;
            int totalFood = spec.FoodCost * count;
            int totalGold = spec.GoldCost * count;

            if (state.Wood < totalWood || state.Food < totalFood || state.Gold < totalGold)
                return ValidationResult.Fail($"Not enough resources! Required: {totalWood} Wood, {totalFood} Food, {totalGold} Gold.");

            int neededPop = spec.PopulationCost * count;
            if (state.CurrentPopulation + neededPop > state.MaxPopulation)
                return ValidationResult.Fail($"Population limit reached! ({state.CurrentPopulation}/{state.MaxPopulation})");

            return ValidationResult.Success();
        }

        /// <summary>
        /// Bina inşa (BUILD) isteğini doğrular:
        /// - Bilinmeyen bina türü
        /// - Kaynak yeterliliği
        /// - Hedef footprint hücrelerinin harita içinde ve yürünebilir/boş olması
        /// </summary>
        public static ValidationResult ValidateBuild(
            PlayerState state,
            BuildingType buildingType,
            Vector2Int originCell,
            int workerOwnerId = -1)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (workerOwnerId != -1 && workerOwnerId != state.PlayerId)
                return ValidationResult.Fail("Selected worker does not belong to you.");

            if (buildingType == BuildingType.None || !state.KnownBuildings.TryGetValue(buildingType, out BuildingSpec spec))
                return ValidationResult.Fail($"Unknown building type: {buildingType}");

            if (state.Wood < spec.WoodCost || state.Food < spec.FoodCost || state.Gold < spec.GoldCost)
                return ValidationResult.Fail($"Not enough resources to build! Required: {spec.WoodCost} Wood, {spec.FoodCost} Food, {spec.GoldCost} Gold.");

            for (int dx = 0; dx < spec.Footprint.x; dx++)
            {
                for (int dy = 0; dy < spec.Footprint.y; dy++)
                {
                    Vector2Int cell = new Vector2Int(originCell.x + dx, originCell.y + dy);
                    if (cell.x < 0 || cell.x >= state.MapSize.x || cell.y < 0 || cell.y >= state.MapSize.y)
                        return ValidationResult.Fail("Building cannot be placed outside map bounds.");

                    if (state.IsCellWalkable != null && !state.IsCellWalkable(cell))
                        return ValidationResult.Fail($"Target cell ({cell.x},{cell.y}) is blocked for construction.");

                    if (state.IsCellExplored != null && !state.IsCellExplored(cell))
                        return ValidationResult.Fail("You cannot build in unexplored territory.");
                }
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// Hareket (MOVE) isteğini doğrular:
        /// - En az 1 birim seçili ve oyuncuya ait olmalı
        /// - Hedef hücre harita sınırları içinde olmalı
        /// </summary>
        public static ValidationResult ValidateMove(
            PlayerState state,
            int unitCount,
            bool allOwnedByPlayer,
            Vector2Int targetCell)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (unitCount <= 0)
                return ValidationResult.Fail("No units selected to move.");

            if (!allOwnedByPlayer)
                return ValidationResult.Fail("You can only command your own units.");

            if (targetCell.x < 0 || targetCell.x >= state.MapSize.x ||
                targetCell.y < 0 || targetCell.y >= state.MapSize.y)
            {
                return ValidationResult.Fail("Target cell is outside map bounds.");
            }

            return ValidationResult.Success();
        }

        /// <summary>
        /// Teknoloji araştırması (RESEARCH) isteğini doğrular:
        /// - Bilinmeyen teknoloji
        /// - Zaten araştırılmış mı?
        /// - Doğru binada mı araştırılıyor?
        /// - Önkoşul teknolojiler tamam mı?
        /// - Kaynak yeterli mi?
        /// </summary>
        public static ValidationResult ValidateResearch(
            PlayerState state,
            TechType techType,
            BuildingType researcherBuildingType = BuildingType.None,
            bool isAlreadyResearching = false)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (techType == TechType.None || !state.KnownTechs.TryGetValue(techType, out TechSpec spec))
                return ValidationResult.Fail($"Unknown technology: {techType}");

            if (state.ResearchedTechs.Contains(techType))
                return ValidationResult.Fail($"{TechName(techType)} is already researched.");

            if (isAlreadyResearching)
                return ValidationResult.Fail("Another research is already in progress.");

            if (researcherBuildingType != BuildingType.None && spec.AllowedBuildings != null && spec.AllowedBuildings.Length > 0)
            {
                bool allowed = false;
                for (int i = 0; i < spec.AllowedBuildings.Length; i++)
                {
                    if (spec.AllowedBuildings[i] == researcherBuildingType)
                    {
                        allowed = true;
                        break;
                    }
                }
                if (!allowed)
                    return ValidationResult.Fail($"{TechName(techType)} cannot be researched at {BuildingName(researcherBuildingType)}.");
            }

            if (spec.Prerequisites != null)
            {
                for (int i = 0; i < spec.Prerequisites.Length; i++)
                {
                    TechType pre = spec.Prerequisites[i];
                    if (!state.ResearchedTechs.Contains(pre))
                        return ValidationResult.Fail($"Missing prerequisite technology: {pre}");
                }
            }

            if (state.Wood < spec.WoodCost || state.Food < spec.FoodCost || state.Gold < spec.GoldCost)
                return ValidationResult.Fail($"Not enough resources for research! Required: {spec.WoodCost} Wood, {spec.FoodCost} Food, {spec.GoldCost} Gold.");

            return ValidationResult.Success();
        }

        /// <summary>
        /// Yer seçilmeden önce bina inşasının ön doğrulaması (AI planı): bina türü bilinmeli ve kaynak yetmeli.
        /// Yerleşim kuralları (harita sınırı, yürünebilirlik, keşif) yer bulunduğunda <see cref="ValidateBuild"/> ile ayrıca kontrol edilir.
        /// </summary>
        public static ValidationResult ValidateBuildCost(PlayerState state, BuildingType buildingType)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (buildingType == BuildingType.None || !state.KnownBuildings.TryGetValue(buildingType, out BuildingSpec spec))
                return ValidationResult.Fail($"Unknown building type: {buildingType}");

            if (state.Wood < spec.WoodCost || state.Food < spec.FoodCost || state.Gold < spec.GoldCost)
                return ValidationResult.Fail($"Not enough resources to build! Required: {spec.WoodCost} Wood, {spec.FoodCost} Food, {spec.GoldCost} Gold.");

            return ValidationResult.Success();
        }

        /// <summary>
        /// Araştırma binası seçilmeden yapılan ön doğrulama (AI planı): teknolojiyi araştırabilecek TAMAMLANMIŞ bir bina
        /// olmalı; ardından <see cref="ValidateResearch"/> kuralları (önkoşul, kaynak, eşzamanlı araştırma) uygulanır.
        /// </summary>
        public static ValidationResult ValidateResearchAnywhere(PlayerState state, TechType techType, bool isAlreadyResearching)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (techType == TechType.None || !state.KnownTechs.TryGetValue(techType, out TechSpec spec))
                return ValidationResult.Fail($"Unknown technology: {techType}");

            BuildingType researcher = BuildingType.None;
            if (spec.AllowedBuildings != null)
            {
                for (int i = 0; i < spec.AllowedBuildings.Length; i++)
                {
                    if (state.CompletedBuildings.Contains(spec.AllowedBuildings[i]))
                    {
                        researcher = spec.AllowedBuildings[i];
                        break;
                    }
                }
            }

            if (researcher == BuildingType.None)
            {
                BuildingType needed = spec.AllowedBuildings != null && spec.AllowedBuildings.Length > 0
                    ? spec.AllowedBuildings[0]
                    : BuildingType.Blacksmith;
                return ValidationResult.Fail($"Required building ({BuildingName(needed)}) is missing or not completed.");
            }

            return ValidateResearch(state, techType, researcher, isAlreadyResearching);
        }

        /// <summary>
        /// AI planındaki ATTACK maddesinin doğrulaması (dünya bilgisi çağıran tarafından verilir):
        /// - Sayı 1-20 aralığında olmalı
        /// - Saldıran tür savaşçı olmalı (işçi saldırı planına dahil edilemez)
        /// - Hedef VisibilityService'e göre ŞU AN görünür olmalı (fog-of-war güvenliği; sis altındaki hedefe saldırı önerilemez)
        /// - Oyuncunun yeterli sayıda savaşçı birimi olmalı
        /// - Ardından mevcut <see cref="ValidateAttack"/> kuralları (sahiplik, hedef canlı / düşman, hücre görünürlüğü)
        /// </summary>
        public static ValidationResult ValidateAttackOrder(
            PlayerState state,
            int requestedCount,
            bool attackerTypeIsCombat,
            int availableCombatUnits,
            bool targetVisible,
            int targetOwnerId,
            Vector2Int targetCell,
            bool targetAlive = true)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (requestedCount < MinTrainCount || requestedCount > MaxTrainCount)
                return ValidationResult.Fail($"Invalid unit count ({requestedCount}). Must be between {MinTrainCount} and {MaxTrainCount}.");

            if (!attackerTypeIsCombat)
                return ValidationResult.Fail("Only combat units can attack.");

            if (!targetVisible)
                return ValidationResult.Fail("Target is not visible.");

            if (availableCombatUnits < requestedCount)
                return ValidationResult.Fail($"Not enough combat units (have {availableCombatUnits}, need {requestedCount}).");

            return ValidateAttack(state, requestedCount, true, targetOwnerId, targetCell, targetAlive);
        }

        /// <summary>
        /// AI planındaki GATHER maddesinin doğrulaması:
        /// - Sayı 1-20 aralığında olmalı
        /// - O türde keşfedilmiş (Explored / Visible) ve tükenmemiş bir kaynak düğümü olmalı
        /// - Yeterli sayıda BOŞTA işçi olmalı (çalışan işçiler AI planıyla işinden alınmaz)
        /// - Ardından mevcut <see cref="ValidateGather"/> kuralları
        /// </summary>
        public static ValidationResult ValidateGatherOrder(
            PlayerState state,
            ResourceType resourceType,
            int requestedWorkers,
            int idleWorkers,
            bool exploredSourceExists)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (requestedWorkers < MinTrainCount || requestedWorkers > MaxTrainCount)
                return ValidationResult.Fail($"Invalid unit count ({requestedWorkers}). Must be between {MinTrainCount} and {MaxTrainCount}.");

            if (!exploredSourceExists)
                return ValidationResult.Fail($"No explored {resourceType} source found.");

            if (idleWorkers < requestedWorkers)
                return ValidationResult.Fail($"Not enough idle workers (have {idleWorkers}, need {requestedWorkers}).");

            return ValidateGather(state, requestedWorkers, true, true);
        }

        /// <summary>
        /// Kaynak toplama (GATHER) isteğini doğrular.
        /// </summary>
        public static ValidationResult ValidateGather(
            PlayerState state,
            int workerCount,
            bool allOwnedByPlayer,
            bool nodeHasRemainingResource)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (workerCount <= 0)
                return ValidationResult.Fail("Select a Worker to gather resources.");

            if (!allOwnedByPlayer)
                return ValidationResult.Fail("You can only command your own workers.");

            if (!nodeHasRemainingResource)
                return ValidationResult.Fail("This resource node is depleted.");

            return ValidationResult.Success();
        }

        /// <summary>
        /// Saldırı (ATTACK) isteğini doğrular (Kural 3 & FAZ 6 hedef görünürlük kontrolü dahil).
        /// </summary>
        public static ValidationResult ValidateAttack(
            PlayerState state,
            int attackerCount,
            bool allOwnedByPlayer,
            int targetOwnerId,
            Vector2Int targetCell,
            bool targetAlive = true)
        {
            if (state == null)
                return ValidationResult.Fail("Player state not found.");

            if (attackerCount <= 0)
                return ValidationResult.Fail("No units selected to attack.");

            if (!allOwnedByPlayer)
                return ValidationResult.Fail("You can only issue attack commands to your own units.");

            if (!targetAlive)
                return ValidationResult.Fail("Target is already destroyed.");

            if (targetOwnerId == state.PlayerId)
                return ValidationResult.Fail("You cannot attack your own units or buildings.");

            if (state.IsCellVisible != null && !state.IsCellVisible(targetCell))
                return ValidationResult.Fail("Target is hidden in the Fog of War!");

            return ValidationResult.Success();
        }
    }
}

