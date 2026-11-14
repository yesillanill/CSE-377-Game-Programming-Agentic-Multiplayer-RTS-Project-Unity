using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Duvar (BuildingType.Wall) kuralları. Saf C# olduğu için GameActionValidator, UpgradeCatalog ve EditMode testleri kullanır.
    ///
    /// Malzeme kademeleri (0 = başlangıç, yükseltmeler Blacksmith / Tech Lab'da araştırılır):
    ///   Medieval: Wood → Stone → Brick
    ///   Sci-Fi  : Cement → Iron → Obsidian
    /// Her kademe duvarın canını artırır. Araştırma bitince var olan tüm duvarlar can ve görünüş olarak yükseltilir,
    /// yeni kurulan duvarlar da güncel kademede başlar. Kademe ne olursa olsun duvar maliyeti aynıdır.
    /// Gerçek maliyet WallData.asset (BuildingData) içindedir; buradaki değerler varsayılan katalog içindir.
    /// </summary>
    public static class WallRules
    {
        public const string BuildingId = "wall";
        public const string DisplayNameDefault = "Wall";

        /// <summary>Tek bir duvar parçasının (1x1) odun maliyeti; yükseltme kademesinden bağımsızdır.</summary>
        public const int DefaultWoodCost = 10;
        public const float DefaultConstructionTime = 5f;

        /// <summary>Başlangıç kademesi dahil en yüksek kademe indeksi (0..MaxLevel).</summary>
        public const int MaxLevel = 2;
        public const int TierCount = MaxLevel + 1;

        public static readonly Vector2Int Footprint = new Vector2Int(1, 1);

        private static readonly string[] MedievalMaterials = { "Wood", "Stone", "Brick" };
        private static readonly string[] SciFiMaterials = { "Cement", "Iron", "Obsidian" };

        /// <summary>Kademeye göre duvar canı (Medieval). Sci-Fi birimleri daha güçlü olduğu için Sci-Fi canları 1.5 katıdır.</summary>
        private static readonly int[] MedievalMaxHealth = { 300, 600, 1000 };
        private static readonly int[] SciFiMaxHealth = { 450, 900, 1500 };

        public static int ClampLevel(int level)
        {
            return Mathf.Clamp(level, 0, MaxLevel);
        }

        public static int GetMaxHealth(GameMode mode, int level)
        {
            int[] table = mode == GameMode.SciFi ? SciFiMaxHealth : MedievalMaxHealth;
            return table[ClampLevel(level)];
        }

        public static string GetMaterialName(GameMode mode, int level)
        {
            string[] table = mode == GameMode.SciFi ? SciFiMaterials : MedievalMaterials;
            return table[ClampLevel(level)];
        }

        /// <summary>Örn. "Stone Wall", "Obsidian Wall".</summary>
        public static string GetWallName(GameMode mode, int level)
        {
            return GetMaterialName(mode, level) + " " + DisplayNameDefault;
        }

        /// <summary>
        /// Kademe yükselince duvarın yeni canı. Tamamlanmış duvar aldığı hasarı korur (can, azami can farkı kadar artar);
        /// inşa halindeki duvarın canı yeni azami cana oranla ölçeklenir.
        /// </summary>
        public static int ComputeUpgradedHealth(int currentHealth, int oldMax, int newMax, bool constructed)
        {
            if (newMax <= 0) return 0;
            if (currentHealth <= 0) return 0;

            int result;
            if (constructed)
            {
                result = currentHealth + (newMax - oldMax);
            }
            else
            {
                float ratio = oldMax > 0 ? (float)currentHealth / oldMax : 1f;
                result = Mathf.RoundToInt(ratio * newMax);
            }
            return Mathf.Clamp(result, 1, newMax);
        }
    }
}
