using System;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
using RTS.Resources;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RTS.Networking
{
    /// <summary>
    /// Oyun sahnesinin başlangıç akışını yöneten sınıf (FAZ 1, FAZ 3, Kural 7 & Kural 11).
    /// - Sahne doğrudan Editor'de tek başına açıldıysa (Photon bağlı değilse) otomatik olarak
    ///   PhotonNetwork.OfflineMode = true açar ve test odası kurar (Kural 11).
    /// - Master Client ortak int seed üretip oda Custom Property ("MapSeed") ile tüm client'lara dağıtır (Kural 7).
    /// - Seed hazır olunca önce ResourceSpawner, ardından PlayerSpawner çalıştırılır.
    /// </summary>
    public class GameBootstrap : MonoBehaviourPunCallbacks
    {
        public const string MapSeedPropertyKey = "MapSeed";

        public static GameBootstrap Instance { get; private set; }

        [Header("Referanslar")]
        [SerializeField] private GameModeController modeController;
        [SerializeField] private PlayerSpawner playerSpawner;
        [SerializeField] private ResourceSpawner resourceSpawner;
        [SerializeField] private RTS.Weather.RainManager rainManager;

        [Header("Test Ayarları")]
        [SerializeField] private int fallbackDeterministicSeed = 20260377;

        [Tooltip("Offline / test modunda (sahne doğrudan açılınca) AI planlarının onaylı uygulanmasına izin verilsin mi? " +
                 "Online odada bu değer yok sayılır; değer odanın 'aiExec' özelliğinden okunur. VsAI maçında her zaman açıktır.")]
        [SerializeField] private bool offlineTestAiExecution = true;

        [Tooltip("Sahne doğrudan açıldığında (lobi olmadan) VsAI modunda başlat: bot rakip + aiExec açık. Varsayılan açık: " +
                 "lobisiz açılan tek kişilik maçta başka rakip yoktur. Normal akışta VsAI lobideki 'AI'a Karşı Oyna' " +
                 "alanından gelir (oda özelliği matchType=VsAI). Rakipsiz düz offline test için kapatın.")]
        [SerializeField] private bool offlineTestVsAI = true;

        private bool matchInitialized = false;

        /// <summary>
        /// "Play Again" ile yeniden başlatılan maçta Master Client'ın kullanacağı yeni seed.
        /// Online odada SetCustomProperties yerel önbelleği sunucu yanıtı gelene kadar güncellemediği için
        /// Master yeni sahnede eski "MapSeed" değerini okuyup rakipten farklı bir harita üretebilirdi.
        /// </summary>
        private static int? pendingMasterSeed;

        public static void SetPendingMasterSeed(int seed)
        {
            pendingMasterSeed = seed;
        }

        public static void ClearPendingMasterSeed()
        {
            pendingMasterSeed = null;
        }

        private void Awake()
        {
            Instance = this;
            GameCommands.CommandsLocked = false;
            PlayerSlots.Reset();
            // Yeni maç sahnesi: AI plan uygulama ayarı maç kurulunca (LockAiExecutionSetting) yeniden okunup kilitlenir
            RTS.AI.AiRoomSettings.ResetForNewMatch();
            // Maç türü (normal / VsAI) da maç kurulurken oda özelliğinden yeniden okunur
            TeamContext.ResetForNewMatch();

            if (modeController == null) modeController = FindAnyObjectByType<GameModeController>();
            if (modeController == null) modeController = gameObject.AddComponent<GameModeController>();
            if (playerSpawner == null) playerSpawner = FindAnyObjectByType<PlayerSpawner>();
            if (resourceSpawner == null) resourceSpawner = FindAnyObjectByType<ResourceSpawner>();
        }

        private void Start()
        {
            // Kural 11: Sahne doğrudan açıldıysa ve Photon'a bağlı değilsek OfflineMode aktif et
            if (!PhotonNetwork.IsConnected)
            {
                Debug.Log("[GameBootstrap] Photon bağlantısı yok -> OfflineMode etkinleştiriliyor (Kural 11).");
                PhotonNetwork.OfflineMode = true;
                Hashtable testProps = new Hashtable { { RTS.AI.AiRoomSettings.ExecPropertyKey, offlineTestAiExecution } };
                if (offlineTestVsAI) testProps[TeamContext.MatchTypePropertyKey] = TeamContext.MatchTypeVsAI;
                PhotonNetwork.CreateRoom("OfflineTestRoom", new RoomOptions
                {
                    MaxPlayers = 2,
                    // Offline testte AI plan uygulama ayarı Inspector'daki test alanından gelir
                    CustomRoomProperties = testProps
                });
                return;
            }

            if (PhotonNetwork.InRoom)
            {
                EnsureSeedAndInitialize();
            }
            else if (PhotonNetwork.IsConnectedAndReady)
            {
                PhotonNetwork.JoinOrCreateRoom("DebugRoom", new RoomOptions { MaxPlayers = 2 }, TypedLobby.Default);
            }
        }

        /// <summary>
        /// Photon callback: OfflineMode veya doğrudan oda kurulumu tamamlandığında yerel client'ta çalışır.
        /// </summary>
        public override void OnJoinedRoom()
        {
            Debug.Log($"[GameBootstrap] Odaya katılındı. ActorNumber={PhotonNetwork.LocalPlayer.ActorNumber}, OfflineMode={PhotonNetwork.OfflineMode}");
            EnsureSeedAndInitialize();
        }

        /// <summary>
        /// Photon callback: Master Client oda özelliklerine "MapSeed" yazdığında odadaki tüm client'larda tetiklenir.
        /// </summary>
        public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
        {
            if (propertiesThatChanged != null && propertiesThatChanged.ContainsKey(MapSeedPropertyKey))
            {
                TryInitializeWithRoomSeed();
            }
        }

        /// <summary>
        /// AI plan uygulama ayarını bu maç için BİR KEZ okuyup kilitler. Online: odanın "aiExec" özelliği (lobide
        /// Master Client yazdı, oyun başlarken oda kapandı). Offline: Inspector test değeri. Kilitlendikten sonra
        /// oda özelliği değişse bile maç boyunca aynı değer kullanılır (AiRoomSettings.LockForMatch).
        /// </summary>
        private void LockAiExecutionSetting()
        {
            Hashtable props = PhotonNetwork.CurrentRoom != null ? PhotonNetwork.CurrentRoom.CustomProperties : null;

            // Maç türü: VsAI yalnızca offline odada geçerlidir (TeamContext.LockForMatch çevrimiçi odada reddeder)
            TeamContext.LockForMatch(TeamContext.ReadIsVsAI(props), PhotonNetwork.OfflineMode);

            RTS.AI.AiRoomSettings.LockForMatch(ResolveAiExecution(TeamContext.IsVsAI, PhotonNetwork.OfflineMode, offlineTestAiExecution, props));
        }

        /// <summary>
        /// Maçın aiExec değeri (saf; NUnit ile test edilir): VsAI → her zaman true (oda özelliğinden bağımsız, değiştirilemez);
        /// offline test → Inspector değeri veya oda özelliği; çevrimiçi → yalnızca oda özelliği (çok oyunculu davranış aynı).
        /// </summary>
        public static bool ResolveAiExecution(bool isVsAi, bool offline, bool offlineTestFlag, Hashtable roomProps)
        {
            if (isVsAi) return true;
            if (offline) return offlineTestFlag || RTS.AI.AiRoomSettings.ReadFromRoom(roomProps);
            return RTS.AI.AiRoomSettings.ReadFromRoom(roomProps);
        }

        private void EnsureSeedAndInitialize()
        {
            if (matchInitialized) return;
            LockAiExecutionSetting();

            // Play Again: Master yeni seed'i doğrudan kullanır (yerel oda önbelleği henüz eski değeri tutuyor olabilir)
            if (pendingMasterSeed.HasValue && (PhotonNetwork.IsMasterClient || PhotonNetwork.OfflineMode))
            {
                int restartSeed = pendingMasterSeed.Value;
                pendingMasterSeed = null;
                InitializeWorld(restartSeed);
                return;
            }

            if (PhotonNetwork.CurrentRoom != null &&
                PhotonNetwork.CurrentRoom.CustomProperties != null &&
                PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(MapSeedPropertyKey, out object existingSeedObj) &&
                existingSeedObj is int)
            {
                TryInitializeWithRoomSeed();
                return;
            }

            // Kural 7: Master Client ortak int seed üretir ve oda Custom Property ile dağıtır
            if (PhotonNetwork.IsMasterClient || PhotonNetwork.OfflineMode)
            {
                int generatedSeed = Environment.TickCount ^ fallbackDeterministicSeed;
                if (generatedSeed == 0) generatedSeed = fallbackDeterministicSeed;

                if (PhotonNetwork.CurrentRoom != null)
                {
                    Hashtable props = new Hashtable { { MapSeedPropertyKey, generatedSeed } };
                    PhotonNetwork.CurrentRoom.SetCustomProperties(props);
                }

                InitializeWorld(generatedSeed);
            }
        }

        private void TryInitializeWithRoomSeed()
        {
            if (matchInitialized || PhotonNetwork.CurrentRoom == null) return;

            if (PhotonNetwork.CurrentRoom.CustomProperties != null &&
                PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(MapSeedPropertyKey, out object seedObj) &&
                seedObj is int roomSeed)
            {
                InitializeWorld(roomSeed);
            }
        }

        private void InitializeWorld(int seed)
        {
            if (matchInitialized) return;
            matchInitialized = true;

            if (modeController == null) modeController = FindAnyObjectByType<GameModeController>();
            if (modeController == null) modeController = gameObject.AddComponent<GameModeController>();
            modeController.EnsureInitialized();

            if (playerSpawner == null) playerSpawner = FindAnyObjectByType<PlayerSpawner>();
            if (resourceSpawner == null) resourceSpawner = FindAnyObjectByType<ResourceSpawner>();

            Vector2Int p1Cell = playerSpawner != null ? playerSpawner.GetStartCell(1) : new Vector2Int(8, 8);
            Vector2Int p2Cell = playerSpawner != null ? playerSpawner.GetStartCell(2) : new Vector2Int(55, 55);

            // 1. Önce aktif mod ayarlarını ve ortak seed'i kullanarak kaynak düğümlerini oluştur
            if (resourceSpawner != null)
            {
                resourceSpawner.ApplyModeSettings(modeController.ActiveMode);
                resourceSpawner.SpawnResourcesWithSeed(seed, p1Cell, p2Cell);
            }

            // 2. Ardından yerel oyuncunun TownCenter + 3 Worker + 2 Spearman birimlerini doğur
            if (playerSpawner != null)
            {
                playerSpawner.SpawnLocalPlayerInitialEntities();
            }

            // 2b. VsAI: bot takımı ikinci başlangıç noktasında doğar, kendi sis ızgarası açılır ve bot başlar
            if (TeamContext.IsVsAI)
            {
                if (VisibilityService.Instance != null)
                {
                    VisibilityService.Instance.RegisterViewerTeam(TeamContext.BotTeam);
                }
                if (playerSpawner != null)
                {
                    playerSpawner.SpawnTeamInitialEntities(TeamContext.BotTeam, 2, isLocalPlayer: false);
                }
                RTS.Bot.BotController bot = FindAnyObjectByType<RTS.Bot.BotController>();
                if (bot == null)
                {
                    Debug.LogWarning("[GameBootstrap] Sahnede BotController yok (Tools/RTS/Setup Vs AI Lobby UI); çalışma zamanında ekleniyor.");
                    bot = new GameObject("VsAI_Systems").AddComponent<RTS.Bot.BotController>();
                }
                bot.BeginMatch(TeamContext.BotTeam);
            }

            // 3. Rastgele felaket (yangın / salgın) zamanlayıcısını başlat (DisasterManager sahnede hazır bulunur)
            RTS.Disasters.DisasterManager disasterManager = RTS.Disasters.DisasterManager.Instance != null
                ? RTS.Disasters.DisasterManager.Instance
                : FindAnyObjectByType<RTS.Disasters.DisasterManager>();
            if (disasterManager != null)
            {
                disasterManager.BeginMatch();
            }
            else
            {
                Debug.LogWarning("[GameBootstrap] Sahnede DisasterManager bulunamadı; yangın / salgın felaketleri devre dışı.");
            }

            // 4. Görsel yağmur döngüsünü başlat (oynanışa etkisi yok; takvim ortak seed'den üretilir, iki oyuncu aynı anda görür).
            //    RainManager Game sahnesinde (WeatherSystem) hazır bulunur; yoksa yedek olarak eklenir.
            if (rainManager == null) rainManager = RTS.Weather.RainManager.Instance;
            if (rainManager == null) rainManager = FindAnyObjectByType<RTS.Weather.RainManager>();
            if (rainManager == null)
            {
                Debug.LogWarning("[GameBootstrap] Sahnede RainManager bulunamadı; çalışma zamanında ekleniyor.");
                rainManager = gameObject.AddComponent<RTS.Weather.RainManager>();
            }
            rainManager.BeginMatch(seed);

            // 5. Görünürlük servisini hemen bir kez çalıştır
            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.RecalculateVisibility(ResourceManager.LocalPlayerActorNumber);
            }
        }

        /// <summary>
        /// Sahne yüklendiğinde yöneticiler hiyerarşide yoksa çalışma zamanında otomatik oluşturan fallback mekanizması.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoEnsureRuntimeSystems()
        {
            Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (activeScene.name != "Game" && activeScene.name != "MedievelScene")
            {
                return;
            }

            if (Instance != null) return;

            Debug.Log("[GameBootstrap] Sahnede RTS yöneticileri tespit edilemedi; çalışma zamanında otomatik oluşturuluyor...");
            GameObject root = new GameObject("RTS_RuntimeSystems");

            // 0. GameModeController
            GameModeController gmc = root.AddComponent<GameModeController>();

            // 1. GridManager
            Grid grid = FindAnyObjectByType<Grid>();
            if (grid != null)
            {
                GridManager gm = root.AddComponent<GridManager>();
                Transform groundTr = grid.transform.Find("Ground");
                Transform obstaclesTr = grid.transform.Find("Obstacles");
                UnityEngine.Tilemaps.Tilemap groundTm = groundTr != null ? groundTr.GetComponent<UnityEngine.Tilemaps.Tilemap>() : null;
                UnityEngine.Tilemaps.Tilemap obstaclesTm = obstaclesTr != null ? obstaclesTr.GetComponent<UnityEngine.Tilemaps.Tilemap>() : null;
                gm.SetTilemaps(groundTm, obstaclesTm);
            }

            // 2. CameraController
            Camera mainCam = Camera.main;
            if (mainCam != null && mainCam.GetComponent<CameraController>() == null)
            {
                mainCam.gameObject.AddComponent<CameraController>();
            }

            // 3. SelectionManager
            SelectionManager selMgr = root.AddComponent<SelectionManager>();
            GameObject hudCanvas = GameObject.Find("HUD_Canvas");
            if (hudCanvas != null)
            {
                Transform selBoxTr = hudCanvas.transform.Find("SelectionBox");
                if (selBoxTr == null)
                {
                    GameObject sbGo = new GameObject("SelectionBox", typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
                    sbGo.transform.SetParent(hudCanvas.transform, false);
                    UnityEngine.UI.Image img = sbGo.GetComponent<UnityEngine.UI.Image>();
                    img.color = new Color(0.25f, 0.85f, 0.35f, 0.25f);
                    img.raycastTarget = false;
                    sbGo.SetActive(false);
                    selBoxTr = sbGo.transform;
                }
                selMgr.SetSelectionBoxReferences(selBoxTr as RectTransform, hudCanvas.GetComponent<Canvas>());
            }

            // 4. CommandInput
            root.AddComponent<CommandInput>();

            // 5. Start Points & PlayerSpawner
            Transform p1 = GameObject.Find("StartPoint_P1")?.transform;
            if (p1 == null)
            {
                p1 = new GameObject("StartPoint_P1").transform;
                p1.position = new Vector3(8.5f, 8.5f, 0f);
            }
            Transform p2 = GameObject.Find("StartPoint_P2")?.transform;
            if (p2 == null)
            {
                p2 = new GameObject("StartPoint_P2").transform;
                p2.position = new Vector3(55.5f, 55.5f, 0f);
            }
            PlayerSpawner spawner = root.AddComponent<PlayerSpawner>();
            spawner.SetStartPoints(p1, p2);

            // 6. ResourceSpawner
            PhotonView resPv = root.AddComponent<PhotonView>();
            resPv.ViewID = 901;
            ResourceSpawner resSpawner = root.AddComponent<ResourceSpawner>();

            // 7. ResourceManager
            root.AddComponent<ResourceManager>();

            // 8. ResearchManager
            root.AddComponent<ResearchManager>();

            // 9. VisibilityService
            root.AddComponent<VisibilityService>();

            // 10. FogOfWarRenderer
            GameObject fogGo = new GameObject("FogOfWarRenderer", typeof(SpriteRenderer), typeof(FogOfWarRenderer));
            SpriteRenderer fogSr = fogGo.GetComponent<SpriteRenderer>();
            fogSr.sortingLayerName = "FogOfWar";
            fogSr.sortingOrder = 100;

            // 11. MatchManager
            PhotonView matchPv = root.AddComponent<PhotonView>();
            matchPv.ViewID = 902;
            root.AddComponent<MatchManager>();

            // 12. HUDController
            if (hudCanvas != null)
            {
                RTS.UI.HUDController hud = hudCanvas.GetComponent<RTS.UI.HUDController>();
                if (hud == null) hud = hudCanvas.AddComponent<RTS.UI.HUDController>();
                hud.AutoBindHUDByNames();
            }

            // 13. GameBootstrap
            GameBootstrap bootstrap = root.AddComponent<GameBootstrap>();
            bootstrap.playerSpawner = spawner;
            bootstrap.resourceSpawner = resSpawner;
        }
    }
}
