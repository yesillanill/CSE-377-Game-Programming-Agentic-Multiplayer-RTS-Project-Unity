using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Maden (BuildingType.Mine) kuralları: kurulum maliyeti varsayılanı, kapasite ve moda göre altın üretim ayarları.
    /// Saf C# olduğu için GameActionValidator ve testler tarafından da kullanılabilir.
    /// Gerçek kurulum maliyeti MineData.asset (BuildingData) içindedir; buradaki değer yalnızca varsayılan katalog içindir.
    /// </summary>
    public static class MineRules
    {
        /// <summary>Madenin altın cinsinden varsayılan kurulum maliyeti (odun / besin gerekmez).</summary>
        public const int DefaultGoldCost = 75;

        /// <summary>Bir madende aynı anda çalışabilecek işçi sayısı.</summary>
        public const int MaxWorkers = 1;

        public const int DefaultGoldPerCycle = 10;
        public const float DefaultCycleSeconds = 10f;

        /// <summary>İşçi çalışırken her üretim turunda kazanılan altın (aktif GameModeData'dan).</summary>
        public static int GoldPerCycle
        {
            get
            {
                GameModeData data = GameModeController.CurrentModeData;
                return data != null && data.mineGoldPerCycle > 0 ? data.mineGoldPerCycle : DefaultGoldPerCycle;
            }
        }

        /// <summary>İki altın ödemesi arasındaki süre (saniye, aktif GameModeData'dan).</summary>
        public static float CycleSeconds
        {
            get
            {
                GameModeData data = GameModeController.CurrentModeData;
                return data != null && data.mineCycleSeconds >= 1f ? data.mineCycleSeconds : DefaultCycleSeconds;
            }
        }

        /// <summary>Madenin aktif moddaki adı (Medieval: Mine, Sci-Fi: Gold Refinery).</summary>
        public static string DisplayName
        {
            get
            {
                ThemeData theme = GameModeController.CurrentTheme;
                string fallback = GameModeController.CurrentModeType == GameMode.SciFi ? "Gold Refinery" : "Mine";
                return theme != null ? theme.GetBuildingDisplayName(BuildingType.Mine, fallback) : fallback;
            }
        }

        /// <summary>Üretim turundaki ilerlemeyi 0-1 aralığında döndürür.</summary>
        public static float Progress01(float elapsedSeconds)
        {
            return Mathf.Clamp01(elapsedSeconds / Mathf.Max(1f, CycleSeconds));
        }
    }
}
