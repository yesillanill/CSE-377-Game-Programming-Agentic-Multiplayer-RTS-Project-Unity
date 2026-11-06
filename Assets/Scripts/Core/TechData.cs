using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Teknoloji araştırması verilerini tutan ScriptableObject (Kural 2).
    /// </summary>
    [CreateAssetMenu(fileName = "NewTechData", menuName = "RTS/Tech Data")]
    public class TechData : ScriptableObject
    {
        [Header("Kimlik ve Görsel")]
        public TechType techType = TechType.IronWeapons;
        public string techName = "Iron Weapons";
        public Sprite icon;

        [Header("Maliyet ve Süre")]
        public int woodCost = 0;
        public int foodCost = 50;
        public int goldCost = 100;
        public float researchTime = 20f;

        [Header("Koşullar ve Etkiler")]
        public BuildingType[] researchedAt = new BuildingType[] { BuildingType.Barracks, BuildingType.TownCenter };
        public TechType[] prerequisites = new TechType[0];
        [Tooltip("Piyade (Spearman, Archer; Worker hariç) hasar artış oranı (0.20 = +%20)")]
        public float infantryDamageBonusMultiplier = 0.20f;
    }
}

