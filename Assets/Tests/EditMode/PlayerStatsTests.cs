#if UNITY_EDITOR
using System.IO;
using NUnit.Framework;
using RTS.Core;
using RTS.Stats;
using RTS.UI;

namespace RTS.Tests
{
    /// <summary>
    /// Yerel oyuncu istatistikleri (PlayerStats) için EditMode testleri.
    /// Gerçek kullanıcı dosyasına dokunmamak için geçici bir dosya yolu kullanılır.
    /// </summary>
    [TestFixture]
    public class PlayerStatsTests
    {
        private string tempPath;
        private string previousOverride; // ör. PlayModeTestEnvironment'ın oturum yolu; null = varsayılan (gerçek) dosya

        [SetUp]
        public void SetUp()
        {
            string current = PlayerStats.FilePath;
            string realPath = Path.Combine(UnityEngine.Application.persistentDataPath, PlayerStats.FileName);
            previousOverride = current == realPath ? null : current;
            tempPath = Path.Combine(Path.GetTempPath(), "rts_stats_test_" + System.Guid.NewGuid().ToString("N") + ".json");
            PlayerStats.SetFilePathOverride(tempPath);
        }

        [TearDown]
        public void TearDown()
        {
            // null'a değil ÖNCEKİ yola döner: aynı test koşusunda sonra gelen PlayMode testleri gerçek dosyaya yazmasın
            PlayerStats.SetFilePathOverride(previousOverride);
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }

        [Test]
        public void NewProfile_StartsAtZero_WinRateIsZero()
        {
            PlayerStatsData d = PlayerStats.Data;
            Assert.AreEqual(0, d.matchesPlayed);
            Assert.AreEqual(0f, d.WinRatePercent);
            Assert.AreEqual("-", StatisticsMenuController.GetValueText(d, "WinRate"));
        }

        [Test]
        public void RecordMatchResult_UpdatesCountsStreakAndWinRate()
        {
            PlayerStats.RecordMatchResult(true, 60f);
            PlayerStats.RecordMatchResult(true, 60f);
            PlayerStats.RecordMatchResult(false, 30f);
            PlayerStats.RecordMatchResult(true, 30f);

            PlayerStatsData d = PlayerStats.Data;
            Assert.AreEqual(4, d.matchesPlayed);
            Assert.AreEqual(3, d.matchesWon);
            Assert.AreEqual(1, d.matchesLost);
            Assert.AreEqual(1, d.currentWinStreak);
            Assert.AreEqual(2, d.bestWinStreak);
            Assert.AreEqual(75f, d.WinRatePercent, 0.001f);
            Assert.AreEqual(180f, d.totalPlayTimeSeconds, 0.001f);
            Assert.AreEqual("75%", StatisticsMenuController.GetValueText(d, "WinRate"));
        }

        [Test]
        public void SaveAndLoad_RoundTripsAllCounters()
        {
            PlayerStats.RecordUnitTrained();
            PlayerStats.RecordEnemyUnitDestroyed();
            PlayerStats.RecordBuildingBuilt();
            PlayerStats.RecordResourceGathered(ResourceType.Wood, 120);
            PlayerStats.RecordResourceGathered(ResourceType.Food, 30);
            PlayerStats.RecordResourceGathered(ResourceType.Gold, 5);
            PlayerStats.RecordResourceGathered(ResourceType.Gold, -10); // yok sayılmalı
            PlayerStats.Save();

            Assert.IsTrue(File.Exists(tempPath));
            PlayerStats.Load();

            PlayerStatsData d = PlayerStats.Data;
            Assert.AreEqual(1, d.unitsTrained);
            Assert.AreEqual(1, d.enemyUnitsDestroyed);
            Assert.AreEqual(1, d.buildingsBuilt);
            Assert.AreEqual(120, d.woodGathered);
            Assert.AreEqual(30, d.foodGathered);
            Assert.AreEqual(5, d.goldGathered);
            Assert.AreEqual(155, d.TotalResourcesGathered);
        }

        [Test]
        public void CorruptFile_FallsBackToEmptyProfile()
        {
            File.WriteAllText(tempPath, "{ this is not json");
            PlayerStats.Load();
            Assert.IsNotNull(PlayerStats.Data);
            Assert.AreEqual(0, PlayerStats.Data.matchesPlayed);
        }

        [Test]
        public void ResetAll_ClearsAndPersists()
        {
            PlayerStats.RecordMatchResult(true, 10f);
            PlayerStats.ResetAll();
            PlayerStats.Load();
            Assert.AreEqual(0, PlayerStats.Data.matchesPlayed);
            Assert.AreEqual(0, PlayerStats.Data.bestWinStreak);
        }

        [Test]
        public void FormatDuration_UsesHoursMinutesSeconds()
        {
            Assert.AreEqual("45s", PlayerStats.FormatDuration(45f));
            Assert.AreEqual("2m 05s", PlayerStats.FormatDuration(125f));
            Assert.AreEqual("1h 01m", PlayerStats.FormatDuration(3660f));
        }
    }
}
#endif
