using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Sağlık merkezi (BuildingType.HealthCenter) kuralları. Saf C# olduğu için GameActionValidator, UnitHealSeeker,
    /// HealthCenter, HUD ve EditMode testleri tarafından ortak kullanılır.
    ///
    /// Oynanış:
    ///  - Canı <see cref="LowHealthThreshold"/> oranının ALTINA düşen ve o an aktif bir işle (kaynak toplama, inşa,
    ///    yangın söndürme, tarla / maden işi, savaş, kule görevi) uğraşmayan kendi birimlerimiz en yakın uygun sağlık
    ///    merkezine kendiliğinden yürür.
    ///  - Binaya varan birim içeri girer (haritada görünmez, seçilemez, hedeflenemez), <see cref="HealSeconds"/> boyunca
    ///    canı kademeli olarak dolar ve tam canla binanın önünde tekrar belirir.
    ///  - Bir merkezde aynı anda en fazla <see cref="Capacity"/> birim (içeride + yolda) bulunabilir.
    /// Gerçek kurulum maliyeti HealthCenterData.asset (BuildingData) içindedir; buradaki değer yalnızca varsayılan katalog içindir.
    /// </summary>
    public static class HealthCenterRules
    {
        public const string BuildingId = "healthcenter";
        public const string MedievalDisplayName = "Health Center";
        public const string SciFiDisplayName = "Med Bay";

        public const int DefaultWoodCost = 100;
        public const int DefaultFoodCost = 0;
        public const int DefaultGoldCost = 50;

        public static readonly Vector2Int DefaultFootprint = new Vector2Int(3, 3);

        /// <summary>Can yüzdesi bu değerin ALTINA inince birim kendiliğinden iyileşmeye gider (%30).</summary>
        public const int LowHealthThresholdPercent = 30;

        /// <summary>Aynı eşik oran olarak (0.30; HUD metinleri için). Karşılaştırma tam sayıyla yapılır.</summary>
        public const float LowHealthThreshold = LowHealthThresholdPercent / 100f;

        /// <summary>Birimin merkezin içinde kaldığı süre (saniye); bu sürede canı tamamen dolar.</summary>
        public const float HealSeconds = 5f;

        /// <summary>Bir merkezde aynı anda bulunabilecek (içeride + yolda) birim sayısı.</summary>
        public const int Capacity = 4;

        /// <summary>
        /// Birim bu kadar süre kesintisiz boşta kalmadan iyileşmeye gönderilmez. Böylece savaşan birimin otomatik hedef
        /// bulma (0.25 sn) ve işçinin otomatik iş bulma (0.2 sn) kararları önce verilir; boşta kalan işçinin
        /// kendiliğinden tarlaya gitmesinden (1 sn) önce davranılır.
        /// </summary>
        public const float IdleGraceSeconds = 0.6f;

        /// <summary>Uygun merkez bulunamadığında (yok / dolu / yapım halinde) yeniden deneme aralığı.</summary>
        public const float RetrySeconds = 2f;

        /// <summary>Can bu oranın altında mı? (Ölü birim ve geçersiz azami can için false.)</summary>
        public static bool IsBelowThreshold(int currentHealth, int maxHealth)
        {
            if (currentHealth <= 0 || maxHealth <= 0) return false;
            // Tam sayı karşılaştırması: 0.30f aslında 0.3000000119 olduğundan float çarpım tam %30'u "altında" sayıyordu
            return (long)currentHealth * 100L < (long)maxHealth * LowHealthThresholdPercent;
        }

        /// <summary>
        /// Birim şu an kendiliğinden iyileşmeye gidebilir mi? Yalnızca boşta duran (yürümeyen, işi olmayan, binada
        /// olmayan, kuleye atanmamış) ve bunu en az <see cref="IdleGraceSeconds"/> süredir yapan birimler gider.
        /// </summary>
        public static bool CanAutoSeek(UnitState state, bool isMoving, bool hasWorkerJob, bool isHiddenInBuilding,
            bool isAssignedToTower, float idleSeconds)
        {
            if (state != UnitState.Idle || isMoving || hasWorkerJob || isHiddenInBuilding || isAssignedToTower) return false;
            return idleSeconds >= IdleGraceSeconds;
        }

        /// <summary>
        /// İyileşme anında birimin olması gereken can: başlangıç canından azami cana <see cref="HealSeconds"/> içinde
        /// doğrusal artar (en az başlangıç canı, en fazla azami can).
        /// </summary>
        public static int HealthAt(int startHealth, int maxHealth, float elapsedSeconds)
        {
            if (maxHealth <= 0) return 0;
            startHealth = Mathf.Clamp(startHealth, 0, maxHealth);
            float t = Mathf.Clamp01(elapsedSeconds / Mathf.Max(0.01f, HealSeconds));
            return Mathf.Clamp(Mathf.CeilToInt(Mathf.Lerp(startHealth, maxHealth, t)), startHealth, maxHealth);
        }

        /// <summary>Merkezde yer var mı? (içeride + yolda olanlar sayılır)</summary>
        public static bool HasRoom(int occupants, int reserved) => occupants + reserved < Capacity;

        public static string GetDefaultDisplayName(GameMode mode) => mode == GameMode.SciFi ? SciFiDisplayName : MedievalDisplayName;

        /// <summary>Merkezin aktif moddaki adı (Medieval: Health Center, Sci-Fi: Med Bay).</summary>
        public static string DisplayName
        {
            get
            {
                ThemeData theme = GameModeController.CurrentTheme;
                string fallback = GetDefaultDisplayName(GameModeController.CurrentModeType);
                return theme != null ? theme.GetBuildingDisplayName(BuildingType.HealthCenter, fallback) : fallback;
            }
        }
    }
}
