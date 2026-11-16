using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// AI servislerini (Laya'yı yükleyen Python gateway + AI Commander'ın Llama/Ollama sunucusu) oyun açılınca otomatik
    /// ayağa kaldıran kalıcı singleton (DontDestroyOnLoad). MainMenu sahnesinde "AI_ServiceLauncher" objesinde hazır bulunur
    /// (Tools/RTS/Setup Vs AI Lobby UI kurar); Game sahnesi doğrudan açılırsa <see cref="EnsureInstance"/> ile oluşur.
    ///
    ///  - Yapılandırma: StreamingAssets/ai_services.json (<see cref="AiServicesConfig"/>); yoksa varsayılanlar.
    ///  - Loglar: Application.persistentDataPath/Logs (ai_gateway.log, ollama.log).
    ///  - Durum C# event ile yayınlanır (<see cref="StateChanged"/>; ana iş parçacığında): Starting / Ready / Degraded / Failed.
    ///  - Çıkış (Application.quitting ve Editor'de Play çıkışı): servis YALNIZCA bu örnek başlattıysa kapatılır;
    ///    Editor'de "keepRunningInEditor" açıksa (varsayılan) açık bırakılır (model her Play'de yeniden yüklenmez).
    /// Unity hiçbir anahtar / token görmez veya loglamaz: gateway .env dosyasını kendisi okur; kapatma token'ı yalnızca bellekte.
    /// </summary>
    public class AiServiceLauncher : MonoBehaviour
    {
        public static AiServiceLauncher Instance { get; private set; }

        /// <summary>Durum değiştiğinde (ana iş parçacığında) tetiklenir.</summary>
        public event Action<AiServiceState> StateChanged;

        [Tooltip("Editor'de Play modundan çıkınca servisleri kapatma (ai_services.json'daki keepRunningInEditor ile birleşir).")]
        [SerializeField] private bool keepRunningInEditor = true;
        [SerializeField] private bool autoStartOnAwake = true;

        private AiServiceLauncherCore core;
        private AiServicesConfig config;
        private CancellationTokenSource cts;
        private AiServiceState lastPublished = AiServiceState.Idle;
        private float nextMonitorTime;
        private bool monitoring;

        public AiServiceState State => core != null ? core.State : AiServiceState.Idle;
        public string LayaStatus => core != null ? core.LayaStatus : "unknown";
        public string LlmStatus => core != null ? core.LlmStatus : "unknown";
        public string Device => core != null ? core.Device : "none";
        public string Message => core != null ? core.Message : string.Empty;
        public string LogPath => core != null ? core.GatewayLogPath : string.Empty;
        public bool StartedByThisInstance => core != null && (core.StartedGateway || core.StartedLlm);

        /// <summary>Laya (bot kararları / injection katmanı) kullanılabilir mi?</summary>
        public bool LayaUsable => LayaStatus == "ready" && (State == AiServiceState.Ready || State == AiServiceState.Degraded);
        /// <summary>Llama (AI Commander) kullanılabilir mi?</summary>
        public bool LlmUsable => LlmStatus == "ready" && (State == AiServiceState.Ready || State == AiServiceState.Degraded);

        /// <summary>Örnek yoksa oluşturur (Game sahnesi doğrudan açıldığında).</summary>
        public static AiServiceLauncher EnsureInstance()
        {
            if (Instance != null) return Instance;
            AiServiceLauncher existing = FindAnyObjectByType<AiServiceLauncher>();
            if (existing != null) return existing;
            return new GameObject("AI_ServiceLauncher").AddComponent<AiServiceLauncher>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject); // ikinci sahne yüklemesinde gelen kopya
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Application.quitting += HandleQuitting;
            if (autoStartOnAwake) StartServices();
        }

        private void OnDestroy()
        {
            Application.quitting -= HandleQuitting;
            if (Instance == this) Instance = null;
        }

        /// <summary>Yapılandırmayı okur ve başlatma görevini başlatır (zaten çalışıyorsa bir şey yapmaz).</summary>
        public void StartServices()
        {
            if (core != null && (core.State == AiServiceState.Starting)) return;
            config = LoadConfig();
            string logDir = Path.Combine(Application.persistentDataPath, "Logs");
            WindowsAiProcessRunner runner = new WindowsAiProcessRunner { ParentProcessId = System.Diagnostics.Process.GetCurrentProcess().Id };
            HttpAiHealthProbe http = new HttpAiHealthProbe();
            core = new AiServiceLauncherCore(config, http, runner, http, null, msg => Debug.Log(msg))
            {
                BaseDirectories = BaseDirectories(),
                LogDirectory = logDir,
                TokenDirectory = Application.temporaryCachePath,
            };
            cts?.Cancel();
            cts = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            Task.Run(async () =>
            {
                try { await core.RunAsync(token).ConfigureAwait(false); }
                catch (OperationCanceledException) { /* çıkış */ }
                catch (Exception e) { Debug.LogWarning("[AiServiceLauncher] " + e.Message); }
            });
            monitoring = true;
            nextMonitorTime = Time.realtimeSinceStartup + Mathf.Max(2f, config.monitorIntervalSeconds);
        }

        private void Update()
        {
            if (core == null) return;
            AiServiceState s = core.State;
            if (s != lastPublished)
            {
                lastPublished = s;
                if (s == AiServiceState.Failed) Debug.LogWarning($"[AiServiceLauncher] {core.Message}");
                StateChanged?.Invoke(s); // ana iş parçacığında
            }

            // Hazır olduktan sonra düşük sıklıkta durum kontrolü (Laya sonradan yüklenirse Degraded → Ready vb.)
            if (monitoring && s != AiServiceState.Starting && Time.realtimeSinceStartup >= nextMonitorTime)
            {
                nextMonitorTime = Time.realtimeSinceStartup + Mathf.Max(2f, config.monitorIntervalSeconds);
                CancellationToken token = cts != null ? cts.Token : CancellationToken.None;
                Task.Run(async () =>
                {
                    try { await core.RefreshAsync(token).ConfigureAwait(false); } catch (Exception) { /* sonraki kontrol */ }
                });
            }
        }

        private void HandleQuitting()
        {
            monitoring = false;
            cts?.Cancel();
            if (core == null || !StartedByThisInstance) return; // başkasının başlattığı servise dokunma
            bool keep = Application.isEditor && keepRunningInEditor && (config == null || config.keepRunningInEditor);
            if (keep)
            {
                Debug.Log("[AiServiceLauncher] Editor: AI services stay running after Play (keepRunningInEditor).");
                return;
            }
            core.StopStartedServices();
        }

        /// <summary>Göreli yolların baz klasörleri: Editor → repo kökü (Assets/../..), Build → exe klasörü ve bir üstü.</summary>
        private static string[] BaseDirectories()
        {
            string data = Application.dataPath;
            if (Application.isEditor)
                return new[] { Path.GetFullPath(Path.Combine(data, "..", "..")), Path.GetFullPath(Path.Combine(data, "..")) };
            return new[] { Path.GetFullPath(Path.Combine(data, "..")), Path.GetFullPath(Path.Combine(data, "..", "..")) };
        }

        private static AiServicesConfig LoadConfig()
        {
            string path = Path.Combine(Application.streamingAssetsPath, "ai_services.json");
            try
            {
                if (File.Exists(path))
                {
                    AiServicesConfig cfg = JsonUtility.FromJson<AiServicesConfig>(File.ReadAllText(path));
                    if (cfg != null && cfg.gateway != null) return cfg;
                }
                Debug.LogWarning($"[AiServiceLauncher] {path} not found or invalid; using defaults.");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[AiServiceLauncher] {path} could not be read ({e.Message}); using defaults.");
            }
            return new AiServicesConfig();
        }
    }
}
