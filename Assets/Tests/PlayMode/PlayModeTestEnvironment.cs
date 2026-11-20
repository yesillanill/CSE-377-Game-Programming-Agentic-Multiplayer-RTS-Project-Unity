#if RTS_PLAYMODE_TESTS
// Test oturumu ortamı: PlayMode testleri gerçek maçlar oynatır (kazanma / kaybetme, birim eğitimi, inşaat...) ve
// PlayerStatsTracker bunları oyuncunun GERÇEK istatistik dosyasına (persistentDataPath/player_stats.json) yazıyordu.
// Bu SetUpFixture, RTS.Tests ad alanındaki tüm testler boyunca istatistikleri geçici bir dosyaya yönlendirir.
using System.IO;
using NUnit.Framework;
using RTS.Stats;

namespace RTS.Tests
{
    [SetUpFixture]
    public class PlayModeTestEnvironment
    {
        private string statsPath;

        [OneTimeSetUp]
        public void RedirectPlayerStats()
        {
            statsPath = Path.Combine(Path.GetTempPath(), "rts_playmode_stats_" + System.Guid.NewGuid().ToString("N") + ".json");
            PlayerStats.SetFilePathOverride(statsPath);
        }

        [OneTimeTearDown]
        public void CleanUpPlayerStats()
        {
            // Yönlendirme bilerek GERİ ALINMAZ: son testin sahnesi kapanırken (sceneUnloaded / quitting) PlayerStatsTracker
            // oynama süresini yine kaydeder; yol null'a dönseydi bu kayıt gerçek dosyaya giderdi. Batchmode'da süreç burada
            // kapanır, editörde Play modundan çıkınca domain reload statik yolu zaten sıfırlar.
            if (!string.IsNullOrEmpty(statsPath) && File.Exists(statsPath)) File.Delete(statsPath);
        }
    }
}
#endif
