using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Bina istatistiklerini, hücre boyutunu (footprint) ve üretim listesini tutan ScriptableObject (Kural 2).
    /// </summary>
    [CreateAssetMenu(fileName = "NewBuildingData", menuName = "RTS/Building Data")]
    public class BuildingData : ScriptableObject
    {
        [Header("Kimlik ve Görsel")]
        [Tooltip("Mod/tema sisteminden bağımsız sabit bina kimliği (ör. towncenter, house, barracks, stable)")]
        public string id = "towncenter";
        public BuildingType buildingType = BuildingType.TownCenter;
        public string buildingName = "Town Center";

        /// <summary>
        /// Tema eşleştirmesinde kullanılan normalize edilmiş sabit bina kimliği (ör. "towncenter").
        /// </summary>
        public string Id => !string.IsNullOrWhiteSpace(id)
            ? id.Trim().ToLowerInvariant()
            : buildingType.ToString().ToLowerInvariant();
        [Tooltip("Gerçek sprite sonradan kolayca atanabilir (Kural 12)")]
        public Sprite sprite;
        [Tooltip("Resources/Buildings altındaki prefab yolu")]
        public string resourcePrefabPath = "Buildings/TownCenter";

        [Header("Maliyet ve İnşa")]
        public int woodCost = 0;
        public int foodCost = 0;
        public int goldCost = 0;
        public float constructionTime = 10f;
        public Vector2Int footprint = new Vector2Int(3, 3);

        [Header("İstatistikler ve Kapasite")]
        public int maxHealth = 800;
        public int populationBonus = PlayerState.TownCenterPopulationCap;
        public int visionRadius = 8;
        public bool isResourceDropOff = true;

        [Header("Üretim ve Araştırma Yetenekleri")]
        public UnitType[] trainableUnits = new UnitType[0];
        public TechType[] researchableTechs = new TechType[0];
    }
}

