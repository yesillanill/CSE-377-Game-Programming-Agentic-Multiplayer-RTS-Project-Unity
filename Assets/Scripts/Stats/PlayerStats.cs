using System;
using System.IO;
using UnityEngine;

namespace RTS.Stats
{
    /// <summary>
    /// Oyuncunun yerel (bu cihazda saklanan) kariyer istatistikleri.
    /// JsonUtility ile serileştirilir; alan eklemek geriye dönük uyumludur (eksik alanlar 0 okunur).
    /// </summary>
    [Serializable]
    public class PlayerStatsData
    {
        public int version = 1;

        // Maçlar
        public int matchesPlayed;
        public int matchesWon;
        public int matchesLost;
        public int currentWinStreak;
        public int bestWinStreak;
        public float totalPlayTimeSeconds;

        // Birimler
        public int unitsTrained;
        public int enemyUnitsDestroyed;
        public int unitsLost;

        // Binalar
        public int buildingsBuilt;
        public int enemyBuildingsDestroyed;
        public int buildingsLost;

        // Ekonomi
        public long woodGathered;
        public long foodGathered;
        public long goldGathered;

        // Teknoloji
        public int techsResearched;

        public string lastPlayedUtc = string.Empty;

        /// <summary>Kazanma yüzdesi (0-100). Hiç maç yoksa 0.</summary>
        public float WinRatePercent => matchesPlayed > 0 ? matchesWon * 100f / matchesPlayed : 0f;

        public long TotalResourcesGathered => woodGathered + foodGathered + goldGathered;
    }

    /// <summary>
    /// <see cref="PlayerStatsData"/> verisini Application.persistentDataPath altındaki JSON dosyasında tutan servis.
    /// Değişiklikler bellekte birikir; maç sonunda, oyun sahnesinden çıkarken ve uygulama kapanırken diske yazılır.
    /// </summary>
    public static class PlayerStats
    {
        public const string FileName = "player_stats.json";

        private static PlayerStatsData data;
        private static bool dirty;
        private static string filePathOverride;

        /// <summary>İstatistikler değiştiğinde (kayıt sonrası veya sıfırlamada) tetiklenir.</summary>
        public static event Action OnStatsChanged;

        public static string FilePath =>
            !string.IsNullOrEmpty(filePathOverride)
                ? filePathOverride
                : Path.Combine(Application.persistentDataPath, FileName);

        public static PlayerStatsData Data
        {
            get
            {
                if (data == null) Load();
                return data;
            }
        }

        public static bool IsDirty => dirty;

        /// <summary>Testler için dosya yolunu değiştirir (null verilirse varsayılana döner) ve önbelleği temizler.</summary>
        public static void SetFilePathOverride(string path)
        {
            filePathOverride = path;
            data = null;
            dirty = false;
        }

        public static void Load()
        {
            data = null;
            try
            {
                string path = FilePath;
                if (File.Exists(path))
                {
                    data = JsonUtility.FromJson<PlayerStatsData>(File.ReadAllText(path));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PlayerStats] İstatistik dosyası okunamadı, sıfırdan başlanıyor: {e.Message}");
                data = null;
            }

            if (data == null) data = new PlayerStatsData();
            dirty = false;
        }

        /// <summary>Bekleyen değişiklik varsa diske yazar (önce geçici dosyaya yazıp sonra değiştirir).</summary>
        public static void Save(bool force = false)
        {
            if (data == null || (!dirty && !force)) return;

            try
            {
                string path = FilePath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(data, true));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                dirty = false;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PlayerStats] İstatistikler kaydedilemedi: {e.Message}");
            }
        }

        public static void ResetAll()
        {
            data = new PlayerStatsData();
            dirty = true;
            Save();
            OnStatsChanged?.Invoke();
        }

        // ---------------------------------------------------------------------
        // Kayıt metotları
        // ---------------------------------------------------------------------
        public static void RecordMatchResult(bool won, float durationSeconds)
        {
            PlayerStatsData d = Data;
            d.matchesPlayed++;
            if (won)
            {
                d.matchesWon++;
                d.currentWinStreak++;
                d.bestWinStreak = Mathf.Max(d.bestWinStreak, d.currentWinStreak);
            }
            else
            {
                d.matchesLost++;
                d.currentWinStreak = 0;
            }
            AddPlayTime(durationSeconds);
            Changed();
        }

        public static void AddPlayTime(float seconds)
        {
            if (seconds <= 0f) return;
            Data.totalPlayTimeSeconds += seconds;
            Data.lastPlayedUtc = DateTime.UtcNow.ToString("o");
            dirty = true;
        }

        public static void RecordUnitTrained() { Data.unitsTrained++; Changed(); }
        public static void RecordEnemyUnitDestroyed() { Data.enemyUnitsDestroyed++; Changed(); }
        public static void RecordUnitLost() { Data.unitsLost++; Changed(); }
        public static void RecordBuildingBuilt() { Data.buildingsBuilt++; Changed(); }
        public static void RecordEnemyBuildingDestroyed() { Data.enemyBuildingsDestroyed++; Changed(); }
        public static void RecordBuildingLost() { Data.buildingsLost++; Changed(); }
        public static void RecordTechResearched() { Data.techsResearched++; Changed(); }

        public static void RecordResourceGathered(RTS.Core.ResourceType type, int amount)
        {
            if (amount <= 0) return;
            switch (type)
            {
                case RTS.Core.ResourceType.Wood: Data.woodGathered += amount; break;
                case RTS.Core.ResourceType.Food: Data.foodGathered += amount; break;
                case RTS.Core.ResourceType.Gold: Data.goldGathered += amount; break;
                default: return;
            }
            Changed();
        }

        private static void Changed()
        {
            dirty = true;
            OnStatsChanged?.Invoke();
        }

        // ---------------------------------------------------------------------
        // Biçimlendirme yardımcıları (UI)
        // ---------------------------------------------------------------------
        public static string FormatDuration(float seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(Mathf.Max(0f, seconds));
            if (t.TotalHours >= 1d) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
            if (t.TotalMinutes >= 1d) return $"{t.Minutes}m {t.Seconds:00}s";
            return $"{t.Seconds}s";
        }

        public static string FormatNumber(long value)
        {
            return value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
