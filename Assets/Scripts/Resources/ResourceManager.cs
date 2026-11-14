using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using UnityEngine;

namespace RTS.Resources
{
    /// <summary>
    /// Yerel oyuncunun kaynak ekonomisini (Odun, Yemek, Altın) ve nüfus durumunu (Current/Cap)
    /// yöneten yetkili sınıf (FAZ 3, Kural 4 & Kural 6).
    /// UI güncellemeleri yalnızca C# event'leri (OnResourcesChanged, OnPopulationChanged) üzerinden yapılır.
    /// </summary>
    public class ResourceManager : MonoBehaviour
    {
        public static ResourceManager Instance { get; private set; }

        [Header("Başlangıç Kaynakları")]
        [SerializeField] private int startingWood = 200;
        [SerializeField] private int startingFood = 200;
        [SerializeField] private int startingGold = 100;

        [Header("Veri Katalogları (ScriptableObject - Kural 2)")]
        [SerializeField] private UnitData[] unitCatalog = Array.Empty<UnitData>();
        [SerializeField] private BuildingData[] buildingCatalog = Array.Empty<BuildingData>();
        [SerializeField] private TechData[] techCatalog = Array.Empty<TechData>();

        private int wood;
        private int food;
        private int gold;
        private int currentPopulation;
        private int maxPopulation;

        public int Wood => wood;
        public int Food => food;
        public int Gold => gold;
        public int CurrentPopulation => currentPopulation;
        public int MaxPopulation => maxPopulation;

        /// <summary>
        /// Kaynak miktarları değiştiğinde tetiklenir: (wood, food, gold).
        /// </summary>
        public event Action<int, int, int> OnResourcesChanged;

        /// <summary>
        /// Nüfus veya nüfus kapasitesi değiştiğinde tetiklenir: (currentPop, maxPop).
        /// </summary>
        public event Action<int, int> OnPopulationChanged;

        /// <summary>Sahne kataloğunda bulunmayan BuildingData asset'lerinin aranacağı Resources klasörü.</summary>
        public const string ExtraBuildingDataResourcesPath = "BuildingData";

        private readonly Dictionary<UnitType, UnitData> unitMap = new Dictionary<UnitType, UnitData>();
        private readonly Dictionary<BuildingType, BuildingData> buildingMap = new Dictionary<BuildingType, BuildingData>();
        private readonly Dictionary<TechType, TechData> techMap = new Dictionary<TechType, TechData>();

        public static int LocalPlayerActorNumber
        {
            get
            {
                if (PhotonNetwork.InRoom && PhotonNetwork.LocalPlayer != null && PhotonNetwork.LocalPlayer.ActorNumber > 0)
                    return PhotonNetwork.LocalPlayer.ActorNumber;
                return 1;
            }
        }

        private void Awake()
        {
            Instance = this;
            RebuildCatalogDictionaries();
            ResetEconomy();
        }

        private void Start()
        {
            NotifyAll();
        }

        public void SetCatalogs(UnitData[] units, BuildingData[] buildings, TechData[] techs)
        {
            unitCatalog = units ?? Array.Empty<UnitData>();
            buildingCatalog = buildings ?? Array.Empty<BuildingData>();
            techCatalog = techs ?? Array.Empty<TechData>();
            RebuildCatalogDictionaries();
        }

        private void RebuildCatalogDictionaries()
        {
            unitMap.Clear();
            buildingMap.Clear();
            techMap.Clear();

            if (unitCatalog != null)
            {
                for (int i = 0; i < unitCatalog.Length; i++)
                {
                    if (unitCatalog[i] != null)
                        unitMap[unitCatalog[i].unitType] = unitCatalog[i];
                }
            }

            if (buildingCatalog != null)
            {
                for (int i = 0; i < buildingCatalog.Length; i++)
                {
                    if (buildingCatalog[i] != null)
                        buildingMap[buildingCatalog[i].buildingType] = buildingCatalog[i];
                }
            }

            // Sahnedeki katalogda olmayan binalar (ör. sonradan eklenen Blacksmith / Tech Lab)
            // Resources/BuildingData klasöründen tamamlanır; böylece sahneyi yeniden kurmak gerekmez.
            BuildingData[] extraBuildings = UnityEngine.Resources.LoadAll<BuildingData>(ExtraBuildingDataResourcesPath);
            for (int i = 0; i < extraBuildings.Length; i++)
            {
                BuildingData extra = extraBuildings[i];
                if (extra != null && !buildingMap.ContainsKey(extra.buildingType))
                    buildingMap[extra.buildingType] = extra;
            }

            if (techCatalog != null)
            {
                for (int i = 0; i < techCatalog.Length; i++)
                {
                    if (techCatalog[i] != null)
                        techMap[techCatalog[i].techType] = techCatalog[i];
                }
            }
        }

        public UnitData GetUnitData(UnitType type)
        {
            if (unitMap.Count == 0) RebuildCatalogDictionaries();
            return unitMap.TryGetValue(type, out UnitData data) ? data : null;
        }

        public BuildingData GetBuildingData(BuildingType type)
        {
            if (buildingMap.Count == 0) RebuildCatalogDictionaries();
            return buildingMap.TryGetValue(type, out BuildingData data) ? data : null;
        }

        public TechData GetTechData(TechType type)
        {
            if (techMap.Count == 0) RebuildCatalogDictionaries();
            return techMap.TryGetValue(type, out TechData data) ? data : null;
        }

        public IReadOnlyList<UnitData> AllUnits => unitCatalog;
        public IReadOnlyList<BuildingData> AllBuildings => buildingCatalog;
        public IReadOnlyList<TechData> AllTechs => techCatalog;

        public void ResetEconomy()
        {
            wood = startingWood;
            food = startingFood;
            gold = startingGold;
            currentPopulation = 0;
            maxPopulation = 0;
            NotifyAll();
        }

        public bool CanAfford(int woodCost, int foodCost, int goldCost)
        {
            return wood >= woodCost && food >= foodCost && gold >= goldCost;
        }

        public bool Spend(int woodCost, int foodCost, int goldCost)
        {
            if (!CanAfford(woodCost, foodCost, goldCost))
                return false;

            wood -= woodCost;
            food -= foodCost;
            gold -= goldCost;
            OnResourcesChanged?.Invoke(wood, food, gold);
            return true;
        }

        public void Add(ResourceType type, int amount)
        {
            if (amount <= 0) return;

            switch (type)
            {
                case ResourceType.Wood: wood += amount; break;
                case ResourceType.Food: food += amount; break;
                case ResourceType.Gold: gold += amount; break;
            }

            OnResourcesChanged?.Invoke(wood, food, gold);
        }

        public void Add(int addWood, int addFood, int addGold)
        {
            wood += Mathf.Max(0, addWood);
            food += Mathf.Max(0, addFood);
            gold += Mathf.Max(0, addGold);
            OnResourcesChanged?.Invoke(wood, food, gold);
        }

        public int GetAmount(ResourceType type)
        {
            switch (type)
            {
                case ResourceType.Wood: return wood;
                case ResourceType.Food: return food;
                case ResourceType.Gold: return gold;
                default: return 0;
            }
        }

        /// <summary>
        /// Kaynaktan en fazla 'amount' kadar siler (eldekinden fazlası silinmez) ve gerçekten silinen miktarı döndürür.
        /// Felaketlerde (yangın) kaynak kaybı için kullanılır.
        /// </summary>
        public int RemoveUpTo(ResourceType type, int amount)
        {
            if (amount <= 0) return 0;

            int removed;
            switch (type)
            {
                case ResourceType.Wood: removed = Mathf.Min(amount, wood); wood -= removed; break;
                case ResourceType.Food: removed = Mathf.Min(amount, food); food -= removed; break;
                case ResourceType.Gold: removed = Mathf.Min(amount, gold); gold -= removed; break;
                default: return 0;
            }

            if (removed > 0)
            {
                OnResourcesChanged?.Invoke(wood, food, gold);
            }
            return removed;
        }

        public void AddPopulation(int delta)
        {
            currentPopulation = Mathf.Max(0, currentPopulation + delta);
            OnPopulationChanged?.Invoke(currentPopulation, maxPopulation);
        }

        public void AddPopulationCap(int delta)
        {
            maxPopulation = Mathf.Max(0, maxPopulation + delta);
            OnPopulationChanged?.Invoke(currentPopulation, maxPopulation);
        }

        public void NotifyAll()
        {
            OnResourcesChanged?.Invoke(wood, food, gold);
            OnPopulationChanged?.Invoke(currentPopulation, maxPopulation);
        }

        /// <summary>
        /// GameActionValidator için yerel oyuncunun anlık PlayerState DTO'sunu üretir (FAZ 4).
        /// </summary>
        public PlayerState BuildLocalPlayerState(int queuedPopulation = 0)
        {
            int localId = LocalPlayerActorNumber;
            PlayerState state = PlayerState.CreateWithDefaultCatalog(localId);

            // ScriptableObject katalog verilerini DTO'ya aktar (Kural 2)
            foreach (KeyValuePair<UnitType, UnitData> kvp in unitMap)
            {
                UnitData u = kvp.Value;
                state.KnownUnits[kvp.Key] = new UnitSpec
                {
                    UnitType = u.unitType,
                    WoodCost = u.woodCost,
                    FoodCost = u.foodCost,
                    GoldCost = u.goldCost,
                    PopulationCost = u.populationCost,
                    RequiredBuilding = u.trainedAt
                };
            }

            foreach (KeyValuePair<BuildingType, BuildingData> kvp in buildingMap)
            {
                BuildingData b = kvp.Value;
                state.KnownBuildings[kvp.Key] = new BuildingSpec
                {
                    BuildingType = b.buildingType,
                    WoodCost = b.woodCost,
                    FoodCost = b.foodCost,
                    GoldCost = b.goldCost,
                    Footprint = b.footprint
                };
            }

            foreach (KeyValuePair<TechType, TechData> kvp in techMap)
            {
                TechData t = kvp.Value;
                state.KnownTechs[kvp.Key] = new TechSpec
                {
                    TechType = t.techType,
                    WoodCost = t.woodCost,
                    FoodCost = t.foodCost,
                    GoldCost = t.goldCost,
                    AllowedBuildings = t.researchedAt,
                    Prerequisites = t.prerequisites
                };
            }

            // Silah / zırh yükseltmeleri koddan (UpgradeCatalog) gelir; eski asset kayıtlarının üzerine yazılır
            UpgradeCatalog.RegisterAll(state.KnownTechs);

            state.Wood = wood;
            state.Food = food;
            state.Gold = gold;
            state.CurrentPopulation = currentPopulation + queuedPopulation;
            state.MaxPopulation = maxPopulation;

            if (GridManager.Instance != null)
            {
                state.MapSize = GridManager.Instance.MapSize;
                state.IsCellWalkable = c => GridManager.Instance.IsWalkable(c);
            }

            if (RTS.Fog.VisibilityService.Instance != null)
            {
                state.IsCellVisible = c => RTS.Fog.VisibilityService.Instance.IsCellVisible(c);
                state.IsCellExplored = c => RTS.Fog.VisibilityService.Instance.GetCellFogState(c) != FogState.Hidden;
            }

            // Tamamlanmış oyuncu binalarını ekle
            IReadOnlyList<RTS.Buildings.Building> ownBuildings = RTS.Buildings.Building.GetBuildingsByOwner(localId);
            for (int i = 0; i < ownBuildings.Count; i++)
            {
                RTS.Buildings.Building b = ownBuildings[i];
                if (b != null && b.IsAlive && b.IsConstructed && b.Data != null)
                {
                    state.CompletedBuildings.Add(b.Data.buildingType);
                }
            }

            // Araştırılmış teknolojileri ekle
            if (RTS.Combat.ResearchManager.Instance != null)
            {
                foreach (TechType tech in RTS.Combat.ResearchManager.Instance.GetResearchedTechs(localId))
                {
                    state.ResearchedTechs.Add(tech);
                }
            }

            return state;
        }
    }
}

