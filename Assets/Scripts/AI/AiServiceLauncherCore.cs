using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RTS.AI
{
    public enum AiServiceState { Idle, Starting, Ready, Degraded, Failed }

    /// <summary>GET /health (gateway) veya /api/tags (Ollama) sonucu.</summary>
    public struct AiHealthResult
    {
        public bool Reachable;
        public string Body;
    }

    /// <summary>Gateway /health JSON'u (JsonUtility; arka plan iş parçacığında da kullanılabilir).</summary>
    [Serializable]
    public class AiGatewayHealthDto
    {
        public string status;
        public string laya;    // loading | ready | failed
        public string llm;     // ready | unreachable
        public string device;  // cuda | cpu | none
        public string laya_error;
    }

    // ---- Test edilebilirlik için soyutlamalar (gerçekleri aşağıda; testler sahte nesne kullanır) ----
    public interface IAiHealthProbe { Task<AiHealthResult> ProbeAsync(string url, CancellationToken ct); }

    public interface IAiRunningProcess
    {
        int Id { get; }
        bool HasExited { get; }
        void KillTree();
        bool WaitForExit(int milliseconds);
    }

    public interface IAiProcessRunner
    {
        /// <summary>Programı penceresiz başlatır; stdout/stderr logPath dosyasına yazılır.</summary>
        IAiRunningProcess Start(string exe, string args, string workDir, string logPath);
    }

    public interface IAiShutdownClient { Task<bool> RequestShutdownAsync(string url, string token, CancellationToken ct); }

    /// <summary>
    /// AI servis başlatıcısının Unity'den bağımsız çekirdeği (NUnit ile sahte probe / process ile test edilir).
    ///  1. /health yoklanır; cevap varsa servis zaten çalışıyordur → yeniden başlatılmaz, "başlatan ben değilim" işaretlenir
    ///     (aynı bilgisayardaki ikinci oyun örneği mevcut gateway'i kullanır; port çakışması olmaz).
    ///  2. Cevap yoksa process penceresiz başlatılır, /health hazır olana kadar pollInterval aralıklarla yoklanır
    ///     (toplam startupTimeout; ilk açılışta Laya model indirmesi uzun sürebilir → yapılandırılabilir).
    ///  3. Durum: Starting / Ready (Laya + LLM hazır) / Degraded (yalnızca biri) / Failed.
    ///  4. Kapatma: YALNIZCA bu örnek başlattıysa (önce POST /shutdown + token, olmazsa process ağacı sonlandırılır).
    /// Tüm await'ler ConfigureAwait(false): çekirdek Unity ana iş parçacığına bağlı değildir; MonoBehaviour durumu Update'te okur.
    /// </summary>
    public class AiServiceLauncherCore
    {
        private readonly AiServicesConfig config;
        private readonly IAiHealthProbe probe;
        private readonly IAiProcessRunner runner;
        private readonly IAiShutdownClient shutdownClient;
        private readonly Func<TimeSpan, CancellationToken, Task> delay;
        private readonly Action<string> log;

        // Çözülmüş yollar (MonoBehaviour ana iş parçacığında hesaplar)
        public string[] BaseDirectories = Array.Empty<string>();
        public string LogDirectory = Path.GetTempPath();
        public string TokenDirectory = Path.GetTempPath();
        public int ParentProcessId;

        private volatile AiServiceState state = AiServiceState.Idle;
        public AiServiceState State => state;
        public string LayaStatus { get; private set; } = "unknown";
        public string LlmStatus { get; private set; } = "unknown";
        public string Device { get; private set; } = "none";
        public string Message { get; private set; } = string.Empty;
        public string GatewayLogPath { get; private set; } = string.Empty;

        public bool StartedGateway => gatewayProcess != null;
        public bool StartedLlm => llmProcess != null;
        public int ProcessesStarted { get; private set; }

        private IAiRunningProcess gatewayProcess;
        private IAiRunningProcess llmProcess;
        private string shutdownToken; // yalnızca bellekte; asla loglanmaz

        public AiServiceLauncherCore(AiServicesConfig config, IAiHealthProbe probe, IAiProcessRunner runner,
            IAiShutdownClient shutdownClient = null, Func<TimeSpan, CancellationToken, Task> delay = null, Action<string> log = null)
        {
            this.config = config ?? new AiServicesConfig();
            this.probe = probe;
            this.runner = runner;
            this.shutdownClient = shutdownClient;
            this.delay = delay ?? ((t, ct) => Task.Delay(t, ct));
            this.log = log ?? (_ => { });
        }

        private void SetState(AiServiceState s, string message)
        {
            Message = message ?? string.Empty;
            state = s;
            log($"[AiServiceLauncher] {s}: {Message}");
        }

        /// <summary>Servisleri kontrol eder, gerekiyorsa başlatır ve hazır olana kadar bekler.</summary>
        public async Task<AiServiceState> RunAsync(CancellationToken ct)
        {
            SetState(AiServiceState.Starting, "Checking AI services...");

            // ---- LLM (Ollama) ----
            AiServiceEntry llm = config.llm;
            if (llm != null && llm.autoStart && !(await probe.ProbeAsync(llm.HealthUrl, ct).ConfigureAwait(false)).Reachable)
            {
                string exe = AiServicesConfig.ResolvePath(llm.executable, BaseDirectories, true) ?? AiServicesConfig.FindOnPath(llm.executable);
                if (exe == null)
                {
                    log($"[AiServiceLauncher] LLM executable '{llm.executable}' not found (install Ollama or fix ai_services.json).");
                }
                else
                {
                    llmProcess = runner.Start(exe, llm.arguments, Path.GetDirectoryName(exe), Path.Combine(LogDirectory, llm.logFileName));
                    if (llmProcess != null) ProcessesStarted++;
                }
            }

            // ---- Gateway ----
            AiServiceEntry gw = config.gateway;
            AiHealthResult first = await probe.ProbeAsync(gw.HealthUrl, ct).ConfigureAwait(false);
            GatewayLogPath = Path.Combine(LogDirectory, gw.logFileName);
            if (!first.Reachable)
            {
                if (!gw.autoStart)
                {
                    SetState(AiServiceState.Failed, "AI gateway is not running and autoStart is off.");
                    return state;
                }
                string exe = AiServicesConfig.ResolvePath(gw.executable, BaseDirectories, true);
                string workDir = AiServicesConfig.ResolvePath(gw.workingDirectory, BaseDirectories, true);
                if (exe == null || workDir == null)
                {
                    SetState(AiServiceState.Failed, $"AI gateway path not found: executable='{gw.executable}', workingDirectory='{gw.workingDirectory}' " +
                                                    $"(bases: {string.Join("; ", BaseDirectories)}). Check StreamingAssets/ai_services.json.");
                    return state;
                }
                string args = gw.arguments ?? string.Empty;
                if (!string.IsNullOrEmpty(gw.shutdownTokenArgument))
                {
                    string tokenFile = WriteTokenFile();
                    if (tokenFile != null) args += $" {gw.shutdownTokenArgument} \"{tokenFile}\"";
                }
                SetState(AiServiceState.Starting, "Starting the AI gateway...");
                gatewayProcess = runner.Start(exe, args, workDir, GatewayLogPath);
                if (gatewayProcess == null)
                {
                    SetState(AiServiceState.Failed, "The AI gateway process could not be started. Log: " + GatewayLogPath);
                    return state;
                }
                ProcessesStarted++;
            }
            else
            {
                log("[AiServiceLauncher] AI gateway is already running (started by another instance or by hand); it will not be restarted or stopped by this game.");
            }

            // ---- Hazır olana kadar yokla ----
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(1f, gw.startupTimeoutSeconds));
            TimeSpan interval = TimeSpan.FromSeconds(Math.Max(0.05f, gw.pollIntervalSeconds));
            AiGatewayHealthDto last = null;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                AiHealthResult h = first.Reachable ? first : await probe.ProbeAsync(gw.HealthUrl, ct).ConfigureAwait(false);
                first = default;
                if (h.Reachable)
                {
                    last = ParseHealth(h.Body);
                    ApplyHealth(last);
                    if (last != null && last.laya != "loading") break; // ready veya failed: karar verilebilir
                }
                else if (gatewayProcess != null && gatewayProcess.HasExited)
                {
                    SetState(AiServiceState.Failed, "The AI gateway exited during startup. Log: " + GatewayLogPath);
                    return state;
                }
                if (DateTime.UtcNow >= deadline) break;
                await delay(interval, ct).ConfigureAwait(false);
            }

            if (last == null)
            {
                SetState(AiServiceState.Failed, "The AI gateway did not answer within the startup timeout. Log: " + GatewayLogPath);
                return state;
            }
            EvaluateState();
            return state;
        }

        /// <summary>Hazır olduktan sonra periyodik kontrol (ör. Laya sonradan yüklenirse Degraded → Ready).</summary>
        public async Task RefreshAsync(CancellationToken ct)
        {
            AiHealthResult h = await probe.ProbeAsync(config.gateway.HealthUrl, ct).ConfigureAwait(false);
            if (!h.Reachable)
            {
                LayaStatus = "failed"; LlmStatus = "unreachable";
                // Zaten Failed ise (ör. "path not found") asıl hata mesajını "stopped responding" ile ezme.
                if (state != AiServiceState.Failed)
                    SetState(AiServiceState.Failed, "The AI gateway stopped responding. Log: " + GatewayLogPath);
                return;
            }
            ApplyHealth(ParseHealth(h.Body));
            EvaluateState();
        }

        private void ApplyHealth(AiGatewayHealthDto dto)
        {
            if (dto == null) return;
            LayaStatus = string.IsNullOrEmpty(dto.laya) ? "unknown" : dto.laya;
            LlmStatus = string.IsNullOrEmpty(dto.llm) ? "unknown" : dto.llm;
            Device = string.IsNullOrEmpty(dto.device) ? "none" : dto.device;
        }

        private void EvaluateState()
        {
            bool laya = LayaStatus == "ready";
            bool llm = LlmStatus == "ready";
            if (laya && llm) SetState(AiServiceState.Ready, $"AI ready ({Device}).");
            else if (laya || llm) SetState(AiServiceState.Degraded, $"AI partially ready (laya={LayaStatus}, llm={LlmStatus}).");
            else SetState(AiServiceState.Failed, $"AI services are not available (laya={LayaStatus}, llm={LlmStatus}). Log: {GatewayLogPath}");
        }

        public static AiGatewayHealthDto ParseHealth(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { return UnityEngine.JsonUtility.FromJson<AiGatewayHealthDto>(json); }
            catch (Exception) { return null; }
        }

        private string WriteTokenFile()
        {
            try
            {
                byte[] bytes = new byte[24];
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                StringBuilder sb = new StringBuilder("sd_");
                foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                shutdownToken = sb.ToString();
                Directory.CreateDirectory(TokenDirectory);
                string path = Path.Combine(TokenDirectory, "rts_gw_" + Guid.NewGuid().ToString("N") + ".tok");
                File.WriteAllText(path, shutdownToken); // gateway okuyup hemen siler
                return path;
            }
            catch (Exception e)
            {
                log("[AiServiceLauncher] Shutdown token file could not be written: " + e.Message);
                shutdownToken = null;
                return null;
            }
        }

        /// <summary>
        /// Çıkışta çağrılır: YALNIZCA bu örneğin başlattığı servisler kapatılır. Önce POST /shutdown (token), olmazsa
        /// process ağacı sonlandırılır. Başkasının başlattığı servise dokunulmaz.
        /// </summary>
        public void StopStartedServices(int waitMilliseconds = 2500)
        {
            if (gatewayProcess != null && !gatewayProcess.HasExited)
            {
                bool graceful = false;
                if (shutdownClient != null && !string.IsNullOrEmpty(shutdownToken) && !string.IsNullOrEmpty(config.gateway.shutdownPath))
                {
                    try
                    {
                        using (CancellationTokenSource cts = new CancellationTokenSource(1500))
                            graceful = shutdownClient.RequestShutdownAsync(config.gateway.BaseUrl + config.gateway.shutdownPath, shutdownToken, cts.Token)
                                .ConfigureAwait(false).GetAwaiter().GetResult();
                    }
                    catch (Exception) { graceful = false; }
                }
                if (!graceful || !gatewayProcess.WaitForExit(waitMilliseconds)) gatewayProcess.KillTree();
                log("[AiServiceLauncher] AI gateway stopped (started by this game).");
            }
            gatewayProcess = null;
            if (llmProcess != null && !llmProcess.HasExited)
            {
                llmProcess.KillTree();
                log("[AiServiceLauncher] LLM server stopped (started by this game).");
            }
            llmProcess = null;
            shutdownToken = null;
        }
    }

    // ============================================================================================================
    // Gerçek uygulamalar (Windows)
    // ============================================================================================================

    public class HttpAiHealthProbe : IAiHealthProbe, IAiShutdownClient
    {
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        public async Task<AiHealthResult> ProbeAsync(string url, CancellationToken ct)
        {
            try
            {
                using (HttpResponseMessage r = await Client.GetAsync(url, ct).ConfigureAwait(false))
                {
                    if (!r.IsSuccessStatusCode) return new AiHealthResult();
                    return new AiHealthResult { Reachable = true, Body = await r.Content.ReadAsStringAsync().ConfigureAwait(false) };
                }
            }
            catch (Exception) { return new AiHealthResult(); }
        }

        public async Task<bool> RequestShutdownAsync(string url, string token, CancellationToken ct)
        {
            try
            {
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Headers.Add("X-RTS-Shutdown-Token", token);
                    using (HttpResponseMessage r = await Client.SendAsync(req, ct).ConfigureAwait(false)) return r.IsSuccessStatusCode;
                }
            }
            catch (Exception) { return false; }
        }
    }

    public class WindowsAiProcessRunner : IAiProcessRunner
    {
        public int ParentProcessId;

        public IAiRunningProcess Start(string exe, string args, string workDir, string logPath)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath) ?? ".");
                // cmd.exe yönlendirmesi: çıktı doğrudan dosyaya gider (Unity boru okumaz → domain reload'da bile süreç bloklanmaz)
                string cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
                ProcessStartInfo psi = new ProcessStartInfo(cmd, $"/c \"\"{exe}\" {args} > \"{logPath}\" 2>&1\"")
                {
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                psi.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
                // Gateway bu PID'yi izler ve oyun / editör kapanınca (çökme dahil) kendini kapatır
                if (ParentProcessId > 0) psi.EnvironmentVariables["RTS_PARENT_PID"] = ParentProcessId.ToString();
                Process p = Process.Start(psi);
                return p != null ? new RunningProcess(p) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private sealed class RunningProcess : IAiRunningProcess
        {
            private readonly Process p;
            public RunningProcess(Process p) { this.p = p; }
            public int Id { get { try { return p.Id; } catch { return -1; } } }
            public bool HasExited { get { try { return p.HasExited; } catch { return true; } } }
            public bool WaitForExit(int ms) { try { return p.WaitForExit(ms); } catch { return true; } }

            /// <summary>cmd.exe + alt süreçleri (python / ollama) birlikte sonlandırır.</summary>
            public void KillTree()
            {
                try
                {
                    ProcessStartInfo kill = new ProcessStartInfo("taskkill", $"/PID {p.Id} /T /F")
                    {
                        UseShellExecute = false, CreateNoWindow = true
                    };
                    using (Process k = Process.Start(kill)) k?.WaitForExit(3000);
                }
                catch (Exception) { try { p.Kill(); } catch { /* zaten kapanmış */ } }
            }
        }
    }
}
