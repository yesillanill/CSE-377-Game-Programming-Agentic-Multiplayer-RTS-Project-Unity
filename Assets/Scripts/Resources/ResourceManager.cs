using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using UnityEngine;

namespace RTS.Resources
{
    /// <summary>
    /// Tek bir takımın kaynak (Odun, Yemek, Altın) ve nüfus durumu. Yerel oyuncunun ekonomisi ResourceManager'ın
    /// eski API'si (Wood, Spend, Add, ...) üzerinden kullanılır; VsAI botu kendi <see cref="TeamEconomy"/> nesnesini
    /// <see cref="ResourceManager.ForTeam"/> ile alır. UI yalnızca yerel ekonominin event'lerini dinler.
    /// </summary>
    public class TeamEconomy
    {
        public readonly int TeamId;
        private int wood, food, gold, currentPopulation, maxPopulation;

        public event Action<int, int, int> OnResourcesChanged;
        public event Action<int, int> OnPopulationChanged;

        public TeamEconomy(int teamId, int startWood, int startFood, int startGold)
        {
            TeamId = teamId;
            Reset(startWood, startFood, startGold);
        }

        public int Wood => wood;
        public int Food => food;
        public int Gold => gold;
        public int CurrentPopulation => currentPopulation;
        public int MaxPopulation => maxPopulation;

        public void Reset(int startWood, int startFood, int startGold)
        {
            wood = startWood; food = startFood; gold = startGold;
            currentPopulation = 0; maxPopulation = 0;
            NotifyAll();
        }

        public bool CanAfford(int w, int f, int g) => wood >= w && food >= f && gold >= g;

        public bool Spend(int w, int f, int g)
        {
            if (!CanAfford(w, f, g)) return false;
            wood -= w; food -= f; gold -= g;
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

        public void Add(int w, int f, int g)
        {
            wood += Mathf.Max(0, w); food += Mathf.Max(0, f); gold += Mathf.Max(0, g);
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
            if (removed > 0) OnResourcesChanged?.Invoke(wood, food, gold);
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
    }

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

        // Yerel oyuncunun ekonomisi (HUD bunu gösterir). Diğer takımlar (VsAI botu) otherTeams içinde tutulur.
        private TeamEconomy local;
        private readonly Dictionary<int, TeamEconomy> otherTeams = new Dictionary<int, TeamEconomy>();

        public int Wood => Local.Wood;
        public int Food => Local.Food;
        public int Gold => Local.Gold;
        public int CurrentPopulation => Local.CurrentPopulation;
        public int MaxPopulation => Local.MaxPopulation;

        /// <summary>Yerel (insan) oyuncunun ekonomisi. Event'leri ResourceManager'ın eski event'lerine aktarılır.</summary>
        public TeamEconomy Local
        {
            get
            {
                if (local == null)
                {
                    local = new TeamEconomy(LocalPlayerActorNumber, startingWood, startingFood, startingGold);
                    local.OnResourcesChanged += (w, f, g) => OnResourcesChanged?.Invoke(w, f, g);
                    local.OnPopulationChanged += (c, m) => OnPopulationChanged?.Invoke(c, m);
                }
                return local;
            }
        }

        /// <summary>
        /// Takımın ekonomisi: yerel oyuncu için <see cref="Local"/>, diğer takımlar (VsAI botu) için ayrı bir
        /// ekonomi (ilk istekte başlangıç kaynaklarıyla oluşturulur). Çok oyunculu modda yalnızca yerel ekonomi kullanılır.
        /// </summary>
        public TeamEconomy ForTeam(int teamId)
        {
            if (teamId <= 0 || teamId == LocalPlayerActorNumber) return Local;
            if (!otherTeams.TryGetValue(teamId, out TeamEconomy eco))
            {
                eco = new TeamEconomy(teamId, startingWood, startingFood, startingGold);
                otherTeams[teamId] = eco;
            }
            return eco;
        }

        /// <summary>
        /// Bir objenin (birim/bina) ekonomisi. isMine = objenin IsMine değeri: yerel oyuncunun objesi her zaman yerel
        /// ekonomiye yazar (çok oyunculu davranış birebir korunur); diğerleri sahip takımın ekonomisine.
        /// </summary>
        public TeamEconomy EconomyFor(int ownerId, bool isMine)
        {
            return isMine ? Local : ForTeam(ownerId);
        }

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

        /// <summary>EditMode testleri için: örneği tekil yapar ve başlangıç kaynaklarını ayarlar.</summary>
        public void ConfigureForTests(int w, int f, int g)
        {
            Instance = this;
            startingWood = w; startingFood = f; startingGold = g;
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
            otherTeams.Clear();
            Local.Reset(startingWood, startingFood, startingGold);
        }

        // ---- Yerel oyuncunun ekonomisi (eski API; HUD ve oyuncu komutları bunları kullanır) ----
        public bool CanAfford(int woodCost, int foodCost, int goldCost) => Local.CanAfford(woodCost, foodCost, goldCost);

        public bool Spend(int woodCost, int foodCost, int goldCost) => Local.Spend(woodCost, foodCost, goldCost);

        public void Add(ResourceType type, int amount) => Local.Add(type, amount);

        public void Add(int addWood, int addFood, int addGold) => Local.Add(addWood, addFood, addGold);

        public int GetAmount(ResourceType type) => Local.GetAmount(type);

        /// <summary>
        /// Kaynaktan en fazla 'amount' kadar siler (eldekinden fazlası silinmez) ve gerçekten silinen miktarı döndürür.
        /// Felaketlerde (yangın) kaynak kaybı için kullanılır.
        /// </summary>
        public int RemoveUpTo(ResourceType type, int amount) => Local.RemoveUpTo(type, amount);

        public void AddPopulation(int delta) => Local.AddPopulation(delta);

        public void AddPopulationCap(int delta) => Local.AddPopulationCap(delta);

        public void NotifyAll() => Local.NotifyAll();

        /// <summary>
        /// GameActionValidator için yerel oyuncunun anlık PlayerState DTO'sunu üretir (FAZ 4).
        /// </summary>
        public PlayerState BuildLocalPlayerState(int queuedPopulation = 0)
        {
            return BuildPlayerState(LocalPlayerActorNumber, queuedPopulation);
        }

        /// <summary>
        /// Verilen takımın PlayerState'i (VsAI botu da GameActionValidator'dan bununla geçer). Görünürlük / keşif
        /// delegeleri o takımın KENDİ sis ızgarasını kullanır: bot, insanın keşfettiği yerleri bilemez.
        /// </summary>
        public PlayerState BuildPlayerState(int teamId, int queuedPopulation = 0)
        {
            int localId = teamId;
            TeamEconomy eco = ForTeam(teamId);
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

            state.Wood = eco.Wood;
            state.Food = eco.Food;
            state.Gold = eco.Gold;
            state.CurrentPopulation = eco.CurrentPopulation + queuedPopulation;
            state.MaxPopulation = eco.MaxPopulation;

            if (GridManager.Instance != null)
            {
                state.MapSize = GridManager.Instance.MapSize;
                state.IsCellWalkable = c => GridManager.Instance.IsWalkable(c);
            }

            if (RTS.Fog.VisibilityService.Instance != null)
            {
                state.IsCellVisible = c => RTS.Fog.VisibilityService.Instance.IsCellVisible(localId, c);
                state.IsCellExplored = c => RTS.Fog.VisibilityService.Instance.GetCellFogState(localId, c) != FogState.Hidden;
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

