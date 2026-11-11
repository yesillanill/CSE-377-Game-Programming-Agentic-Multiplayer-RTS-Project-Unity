using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Teknoloji araştırması verilerini tutan ScriptableObject (Kural 2).
    /// Not: Silah ve zırh yükseltmeleri (TechType.WeaponUpgrade* / ArmorUpgrade*) bu asset'leri kullanmaz;
    /// değerleri <see cref="UpgradeCatalog"/> içinde tanımlıdır.
    /// </summary>
    [CreateAssetMenu(fileName = "NewTechData", menuName = "RTS/Tech Data")]
    public class TechData : ScriptableObject
    {
        [Header("Kimlik ve Görsel")]
        public TechType techType = TechType.None;
        public string techName = "New Tech";
        public Sprite icon;

        [Header("Maliyet ve Süre")]
        public int woodCost = 0;
        public int foodCost = 50;
        public int goldCost = 100;
        public float researchTime = 20f;

        [Header("Koşullar ve Etkiler")]
        public BuildingType[] researchedAt = new BuildingType[] { BuildingType.Blacksmith };
        public TechType[] prerequisites = new TechType[0];
        [Tooltip("Eski (kullanılmayan) piyade hasar bonusu alanı. Yükseltme etkileri UpgradeCatalog içindedir.")]
        public float infantryDamageBonusMultiplier = 0.20f;
    }
}

