using Photon.Pun;
using RTS.Buildings;
using RTS.Resources;
using RTS.Units;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RTS.Stats
{
    /// <summary>
    /// Oyun içi olayları dinleyerek yerel oyuncunun istatistiklerini <see cref="PlayerStats"/>'a işler.
    /// - Ölen / yıkılan birim ve binalar (yalnızca canı 0'a inenler; sahne kapanırken yok olanlar sayılmaz)
    /// - Tamamlanan binalar, maç sonucu ve maç süresi
    /// Eğitilen birim, toplanan kaynak ve araştırılan teknoloji ilgili sınıflardan doğrudan kaydedilir.
    /// Sonucu belli olmadan çevrimiçi maçtan ayrılmak (veya oyunu kapatmak) yenilgi olarak sayılır.
    /// </summary>
    public static class PlayerStatsTracker
    {
        private const float AutoSaveIntervalSeconds = 30f;

        private static bool matchActive;
        private static bool matchResultRecorded;
        private static bool matchIsOnline;
        private static float matchStartTime;
        private static Scene matchScene;
        private static float lastAutoSaveTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            // Domain Reload kapalıyken statik durum Play oturumları arasında korunur; temiz başla
            matchActive = false;
            matchResultRecorded = false;
            PlayerStats.Load();

            Unit.OnUnitDied -= HandleUnitDied;
            Unit.OnUnitDied += HandleUnitDied;
            Building.OnBuildingCompleted -= HandleBuildingCompleted;
            Building.OnBuildingCompleted += HandleBuildingCompleted;
            Building.OnBuildingDestroyed -= HandleBuildingDestroyed;
            Building.OnBuildingDestroyed += HandleBuildingDestroyed;

            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
            SceneManager.sceneUnloaded += HandleSceneUnloaded;
            Application.quitting -= HandleQuitting;
            Application.quitting += HandleQuitting;
        }

        private static int LocalId => ResourceManager.LocalPlayerActorNumber;

        // ---------------------------------------------------------------------
        // Maç yaşam döngüsü
        // ---------------------------------------------------------------------
        /// <summary>MatchManager.Awake tarafından çağrılır: yeni maçın başladığını işaretler.</summary>
        public static void NotifyMatchStarted(Scene scene)
        {
            if (matchActive && matchScene == scene) return;

            matchActive = true;
            matchResultRecorded = false;
            matchIsOnline = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode;
            matchStartTime = Time.unscaledTime;
            lastAutoSaveTime = Time.unscaledTime;
            matchScene = scene;
        }

        /// <summary>MatchManager maç sonucunu yayınladığında çağrılır (VICTORY / DEFEAT).</summary>
        public static void NotifyMatchEnded(bool isLocalWinner)
        {
            if (!matchActive || matchResultRecorded) return;

            matchResultRecorded = true;
            PlayerStats.RecordMatchResult(isLocalWinner, Time.unscaledTime - matchStartTime);
            PlayerStats.Save();
        }

        private static void HandleSceneUnloaded(Scene scene)
        {
            if (!matchActive || scene != matchScene) return;
            FinishMatchWithoutResult();
        }

        private static void HandleQuitting()
        {
            if (matchActive) FinishMatchWithoutResult();
            PlayerStats.Save();
        }

        /// <summary>Maç sonucu belli olmadan çıkıldığında: süre eklenir, çevrimiçi maçsa yenilgi sayılır.</summary>
        private static void FinishMatchWithoutResult()
        {
            if (!matchResultRecorded)
            {
                float duration = Time.unscaledTime - matchStartTime;
                if (matchIsOnline)
                {
                    PlayerStats.RecordMatchResult(false, duration);
                }
                else
                {
                    PlayerStats.AddPlayTime(duration);
                }
                matchResultRecorded = true;
            }

            matchActive = false;
            PlayerStats.Save();
        }

        /// <summary>Uzun maçlarda çökme/elektrik kesintisine karşı periyodik kayıt (birim/kaynak olaylarında tetiklenir).</summary>
        private static void MaybeAutoSave()
        {
            if (Time.unscaledTime - lastAutoSaveTime < AutoSaveIntervalSeconds) return;
            lastAutoSaveTime = Time.unscaledTime;
            PlayerStats.Save();
        }

        // ---------------------------------------------------------------------
        // Birim / bina olayları
        // ---------------------------------------------------------------------
        private static void HandleUnitDied(Unit unit)
        {
            // Sahne kapanırken yok olan birimlerin canı > 0 olur; yalnızca gerçekten ölenler sayılır
            if (!matchActive || unit == null || unit.IsAlive || unit.OwnerId <= 0) return;

            if (unit.OwnerId == LocalId) PlayerStats.RecordUnitLost();
            else PlayerStats.RecordEnemyUnitDestroyed();
            MaybeAutoSave();
        }

        private static void HandleBuildingCompleted(Building building)
        {
            if (!matchActive || building == null || building.OwnerId != LocalId) return;
            PlayerStats.RecordBuildingBuilt();
            MaybeAutoSave();
        }

        private static void HandleBuildingDestroyed(Building building)
        {
            if (!matchActive || building == null || building.IsAlive || building.OwnerId <= 0) return;

            if (building.OwnerId == LocalId) PlayerStats.RecordBuildingLost();
            else PlayerStats.RecordEnemyBuildingDestroyed();
            MaybeAutoSave();
        }

        // ---------------------------------------------------------------------
        // Doğrudan çağrılan kayıtlar (Building / WorkerGatherer / ResearchManager)
        // ---------------------------------------------------------------------
        public static void NotifyUnitTrained(int ownerId)
        {
            if (ownerId != LocalId) return;
            PlayerStats.RecordUnitTrained();
            MaybeAutoSave();
        }

        public static void NotifyResourceGathered(RTS.Core.ResourceType type, int amount)
        {
            PlayerStats.RecordResourceGathered(type, amount);
            MaybeAutoSave();
        }

        public static void NotifyTechResearched(int playerId)
        {
            if (playerId != LocalId) return;
            PlayerStats.RecordTechResearched();
        }
    }
}
