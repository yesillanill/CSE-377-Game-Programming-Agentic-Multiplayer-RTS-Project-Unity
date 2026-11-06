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
        public BuildingType buildingType = BuildingType.TownCenter;
        public string buildingName = "Town Center";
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
        public int populationBonus = 10;
        public int visionRadius = 8;
        public bool isResourceDropOff = true;

        [Header("Üretim ve Araştırma Yetenekleri")]
        public UnitType[] trainableUnits = new UnitType[0];
        public TechType[] researchableTechs = new TechType[0];
    }
}

