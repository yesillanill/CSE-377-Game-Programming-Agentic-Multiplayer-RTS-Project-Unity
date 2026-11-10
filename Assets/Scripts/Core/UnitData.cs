using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Birim istatistiklerini ve üretim maliyetlerini tutan ScriptableObject (Kural 2).
    /// </summary>
    [CreateAssetMenu(fileName = "NewUnitData", menuName = "RTS/Unit Data")]
    public class UnitData : ScriptableObject
    {
        [Header("Kimlik ve Görsel")]
        [Tooltip("Mod/tema sisteminden bağımsız sabit birim kimliği (ör. worker, spearman, archer, cavalry)")]
        public string id = "worker";
        public UnitType unitType = UnitType.Worker;
        public string unitName = "Worker";

        /// <summary>
        /// Tema eşleştirmesinde kullanılan normalize edilmiş sabit birim kimliği (ör. "cavalry").
        /// </summary>
        public string Id => !string.IsNullOrWhiteSpace(id)
            ? id.Trim().ToLowerInvariant()
            : unitType.ToString().ToLowerInvariant();
        [Tooltip("Oyuncu 1 (Mavi Takım) ve varsayılan birim görseli (Assets/Art/Medieval/Unit)")]
        public Sprite sprite;
        [Tooltip("Oyuncu 2 (Kırmızı Takım) birim görseli (Assets/Art/Medieval/Unit)")]
        public Sprite redTeamSprite;
        [Tooltip("Resources/Units altındaki prefab adı")]
        public string resourcePrefabPath = "Units/Worker";

        [Header("Maliyet ve Üretim")]
        public int woodCost = 0;
        public int foodCost = 50;
        public int goldCost = 0;
        public int populationCost = 1;
        public float trainingTime = 5f;
        public BuildingType trainedAt = BuildingType.TownCenter;

        [Header("Savaş ve Hareket İstatistikleri")]
        public int maxHealth = 40;
        public int attackDamage = 3;
        public float moveSpeed = 2.5f;
        public float attackRange = 1.0f;
        public float attackCooldown = 1.0f;
        public int visionRadius = 5;

        [Header("Counter (Anti-Birim) ve Teknoloji")]
        public bool hasCounterBonus = false;
        public UnitType strongAgainst = UnitType.None;
        public float counterMultiplier = 2.0f;
        [Tooltip("Iron Weapons araştırmasından +%20 hasar bonusu alır mı? (Spearman ve Archer: true, Worker: false)")]
        public bool isInfantry = false;

        [Header("İşçi Özellikleri")]
        public bool canGatherAndBuild = false;
        public int gatherCapacity = 10;
        public int gatherAmountPerTick = 2;
        public float gatherTickInterval = 1.0f;
    }
}

