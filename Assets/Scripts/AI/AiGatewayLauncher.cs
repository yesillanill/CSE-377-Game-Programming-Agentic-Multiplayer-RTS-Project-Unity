using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace RTS.AI
{
    /// <summary>
    /// Oyun başladığında AI Komutan'ın yerel bileşenlerini otomatik ayağa kaldırır (Game sahnesinde AI_Systems objesinde):
    ///  1. Ollama (http://127.0.0.1:11434) kapalıysa "ollama serve" gizli olarak başlatılır.
    ///  2. AI Gateway (http://127.0.0.1:8765/health) kapalıysa ai/start_gateway.bat gizli olarak çalıştırılır
    ///     (ilk çalıştırmada ai/.venv kurulumu ve RAG indeksi de bu betikte yapılır), hazır olana kadar beklenir.
    /// Zaten çalışan bileşenler yeniden başlatılmaz. Başlatılan gateway Unity sürecinin PID'sini izler (RTS_PARENT_PID):
    /// build kapanınca veya editör kapanınca kendini kapatır; editörde Play modları arasında açık kalır.
    /// Yalnızca sabit yerel yollar çalıştırılır; oyuncu girdisi hiçbir komuta eklenmez.
    /// </summary>
    public class AiGatewayLauncher : MonoBehaviour
    {
        public enum State { Idle, Checking, Starting, Ready, Failed }

        public static AiGatewayLauncher Instance { get; private set; }

        /// <summary>(yeni durum, İngilizce açıklama — arayüz Loc.T ile çevirir)</summary>
        public event Action<State, string> StateChanged;

        [SerializeField] private bool autoStart = true;
        [SerializeField] private string ollamaUrl = "http://127.0.0.1:11434";
        [SerializeField] private string modelName = "llama3.1:8b";
        [Tooltip("ai klasörü; boşsa Unity projesinin yanındaki ../ai, build'de exe yanındaki ai veya ../ai aranır.")]
        [SerializeField] private string aiFolderOverride = string.Empty;
        [SerializeField, Range(10, 900)] private int startupTimeoutSeconds = 600;

        public State Current { get; private set; } = State.Idle;
        public string LastMessage { get; private set; } = string.Empty;

        // Oyunun başlattığı gateway süreci (yalnızca erken çıkışı fark etmek için)
        private static System.Diagnostics.Process startedGateway;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            if (autoStart) EnsureRunning();
        }

        /// <summary>Durumu kontrol eder, gerekiyorsa başlatır. Zaten kontrol / başlatma sürüyorsa bir şey yapmaz.</summary>
        public void EnsureRunning()
        {
            if (Current == State.Checking || Current == State.Starting) return;
            StartCoroutine(EnsureRoutine());
        }

        private void SetState(State s, string message)
        {
            Current = s;
            LastMessage = message ?? string.Empty;
            if (s == State.Failed) Debug.LogWarning("[AiGatewayLauncher] " + message);
            else Debug.Log($"[AiGatewayLauncher] {s}: {message}");
            StateChanged?.Invoke(s, LastMessage);
        }

        private string GatewayUrl => AiGatewayClient.Instance != null ? AiGatewayClient.Instance.GatewayUrl : "http://127.0.0.1:8765";

        private IEnumerator EnsureRoutine()
        {
            SetState(State.Checking, "Checking the AI Commander...");

            bool gatewayUp = false;
            string health = null;
            yield return Get(GatewayUrl.TrimEnd('/') + "/health", 3, text => { gatewayUp = true; health = text; });
            if (gatewayUp && HealthIsReady(health, out string problem))
            {
                SetState(State.Ready, "AI Commander is ready.");
                yield break;
            }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            // ---- 1) Ollama
            bool ollamaUp = false;
            yield return Get(ollamaUrl.TrimEnd('/') + "/api/tags", 3, _ => ollamaUp = true);
            if (!ollamaUp)
            {
                SetState(State.Starting, "Starting the local language model (Ollama)...");
                string ollama = FindOllama();
                if (ollama == null)
                {
                    SetState(State.Failed, "Ollama is not installed. Install it from ollama.com and run: ollama pull " + modelName);
                    yield break;
                }
                StartHidden(ollama, "serve", Path.GetDirectoryName(ollama));
                for (int i = 0; i < 30 && !ollamaUp; i++)
                {
                    yield return new WaitForSecondsRealtime(1f);
                    yield return Get(ollamaUrl.TrimEnd('/') + "/api/tags", 2, _ => ollamaUp = true);
                }
                if (!ollamaUp)
                {
                    SetState(State.Failed, "Ollama could not be started.");
                    yield break;
                }
            }

            // ---- 2) AI Gateway
            if (!gatewayUp)
            {
                string aiDir = FindAiFolder();
                if (aiDir == null)
                {
                    SetState(State.Failed, "The ai folder (AI gateway) was not found next to the game.");
                    yield break;
                }
                bool firstRun = !File.Exists(Path.Combine(aiDir, ".venv", "Scripts", "python.exe"));
                SetState(State.Starting, firstRun
                    ? "Installing the AI Commander (first run, this can take a few minutes)..."
                    : "Starting the AI Commander...");
                if (!StartGateway(aiDir))
                {
                    SetState(State.Failed, "The AI gateway could not be started.");
                    yield break;
                }

                float deadline = Time.realtimeSinceStartup + startupTimeoutSeconds;
                while (!gatewayUp && Time.realtimeSinceStartup < deadline)
                {
                    yield return new WaitForSecondsRealtime(1.5f);
                    if (startedGateway != null && SafeHasExited(startedGateway)) break;
                    yield return Get(GatewayUrl.TrimEnd('/') + "/health", 2, text => { gatewayUp = true; health = text; });
                }
                if (!gatewayUp)
                {
                    SetState(State.Failed, "The AI gateway did not start. See ai/logs/gateway_console.log.");
                    yield break;
                }
            }
#else
            if (!gatewayUp)
            {
                SetState(State.Failed, "AI gateway is not running. Start it with ai/start_gateway.bat.");
                yield break;
            }
#endif
            // Gateway açık; modelin yüklü olduğunu da doğrula
            yield return Get(GatewayUrl.TrimEnd('/') + "/health", 5, text => health = text);
            if (HealthIsReady(health, out problem)) SetState(State.Ready, "AI Commander is ready.");
            else SetState(State.Failed, problem);
        }

        /// <summary>/health yanıtından Ollama erişimi ve modelin yüklü olduğu kontrol edilir.</summary>
        private bool HealthIsReady(string json, out string problem)
        {
            problem = null;
            if (string.IsNullOrEmpty(json))
            {
                problem = "AI gateway is not running. Start it with ai/start_gateway.bat.";
                return false;
            }
            string compact = json.Replace(" ", string.Empty);
            if (compact.Contains("\"reachable\":false"))
            {
                problem = "The local language model (Ollama) is not running.";
                return false;
            }
            if (compact.Contains("\"model_installed\":false"))
            {
                problem = "The AI model is missing. Run once in a terminal: ollama pull " + modelName;
                return false;
            }
            return true;
        }

        private static IEnumerator Get(string url, int timeoutSeconds, Action<string> onOk)
        {
            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.timeout = timeoutSeconds;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success) onOk?.Invoke(req.downloadHandler.text);
            }
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private string FindAiFolder()
        {
            string[] candidates =
            {
                aiFolderOverride,
                Environment.GetEnvironmentVariable("RTS_AI_DIR"),
                // Editör: <repo>/UnityRTS/Assets → <repo>/ai ; Build: <oyun>_Data → <oyun klasörü>/ai veya bir üstü
                Path.Combine(Application.dataPath, "..", "..", "ai"),
                Path.Combine(Application.dataPath, "..", "ai"),
            };
            foreach (string c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                string full = Path.GetFullPath(c);
                if (File.Exists(Path.Combine(full, "start_gateway.bat")) && File.Exists(Path.Combine(full, "gateway", "app.py")))
                    return full;
            }
            return null;
        }

        private static string FindOllama()
        {
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe");
            if (File.Exists(local)) return local;
            string pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (string dir in pathVar.Split(Path.PathSeparator))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim(), "ollama.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { /* geçersiz PATH girdisi */ }
            }
            return null;
        }

        private static System.Diagnostics.Process StartHidden(string file, string args, string workDir)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(file, args)
                {
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.EnvironmentVariables["RTS_NO_PAUSE"] = "1";
                psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                // Gateway bu PID'yi izler ve oyun / editör kapanınca (çökme dahil) kendini kapatır
                psi.EnvironmentVariables["RTS_PARENT_PID"] = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
                return System.Diagnostics.Process.Start(psi);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[AiGatewayLauncher] Could not start {file}: {e.Message}");
                return null;
            }
        }

        private static bool StartGateway(string aiDir)
        {
            Directory.CreateDirectory(Path.Combine(aiDir, "logs"));
            string cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            // Konsol çıktısı ai/logs/gateway_console.log dosyasına yazılır (pencere açılmaz)
            // Tam yol kullanılır: bazı ortamlarda cmd geçerli klasördeki betikleri aramaz (NoDefaultCurrentDirectoryInExePath)
            string bat = Path.Combine(aiDir, "start_gateway.bat");
            string log = Path.Combine(aiDir, "logs", "gateway_console.log");
            startedGateway = StartHidden(cmd, $"/c \"\"{bat}\" > \"{log}\" 2>&1\"", aiDir);
            return startedGateway != null;
        }

        private static bool SafeHasExited(System.Diagnostics.Process p)
        {
            try { return p.HasExited; } catch { return true; }
        }
#endif
    }
}
