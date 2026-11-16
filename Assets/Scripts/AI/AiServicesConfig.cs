using System;
using System.IO;

namespace RTS.AI
{
    /// <summary>
    /// StreamingAssets/ai_services.json — AI servislerinin (gateway + Llama/Ollama) otomatik başlatma ayarları.
    /// Göreli yollar: Editor'de repo kökü (Application.dataPath/../..), build'de exe klasörü (Application.dataPath/..)
    /// baz alınarak çözülür; bulunamazsa bir üst klasör de denenir. Gizli anahtar / token bu dosyada TUTULMAZ
    /// (gateway kendi .env dosyasını okur).
    /// </summary>
    [Serializable]
    public class AiServiceEntry
    {
        public string name = "service";
        public bool autoStart = true;
        public string host = "127.0.0.1";
        public int port = 8765;
        public string healthPath = "/health";
        /// <summary>Çalıştırılacak program (göreli yol, mutlak yol veya PATH'teki ad, ör. "ollama").</summary>
        public string executable = string.Empty;
        public string arguments = string.Empty;
        public string workingDirectory = string.Empty;
        /// <summary>Doluysa launcher tek kullanımlık kapatma token'ını bu argümanla geçici bir dosya yolu olarak verir.</summary>
        public string shutdownTokenArgument = string.Empty;
        public string shutdownPath = string.Empty;
        public float startupTimeoutSeconds = 60f;
        public float pollIntervalSeconds = 0.5f;
        public string logFileName = "service.log";

        public string HealthUrl => $"http://{host}:{port}{healthPath}";
        public string BaseUrl => $"http://{host}:{port}";
    }

    [Serializable]
    public class AiServicesConfig
    {
        public AiServiceEntry gateway = new AiServiceEntry
        {
            name = "gateway", port = 8765, healthPath = "/health",
            executable = "ai/.venv/Scripts/python.exe", arguments = "-m gateway", workingDirectory = "ai",
            shutdownTokenArgument = "--shutdown-token-file", shutdownPath = "/shutdown",
            startupTimeoutSeconds = 60f, pollIntervalSeconds = 0.5f, logFileName = "ai_gateway.log"
        };

        public AiServiceEntry llm = new AiServiceEntry
        {
            name = "llm", port = 11434, healthPath = "/api/tags", executable = "ollama", arguments = "serve",
            startupTimeoutSeconds = 30f, pollIntervalSeconds = 0.5f, logFileName = "ollama.log"
        };

        /// <summary>Editor'de Play modundan çıkınca servisleri açık bırak (model yeniden yüklenmesin). Build'de etkisizdir.</summary>
        public bool keepRunningInEditor = true;

        /// <summary>Hazır olduktan sonra durum kontrol aralığı (sn); ör. Laya sonradan yüklenirse Degraded → Ready.</summary>
        public float monitorIntervalSeconds = 10f;

        /// <summary>Göreli yolu baz klasör(ler)e göre mutlak yola çevirir. Bulunamazsa null.</summary>
        public static string ResolvePath(string path, string[] baseDirs, bool mustExist)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = path.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(path)) return !mustExist || File.Exists(path) || Directory.Exists(path) ? Path.GetFullPath(path) : null;
            foreach (string b in baseDirs)
            {
                if (string.IsNullOrEmpty(b)) continue;
                string full = Path.GetFullPath(Path.Combine(b, path));
                if (!mustExist || File.Exists(full) || Directory.Exists(full)) return full;
            }
            return null;
        }

        /// <summary>"ollama" gibi bir program adını PATH ve bilinen kurulum yerlerinde arar.</summary>
        public static string FindOnPath(string exe)
        {
            if (string.IsNullOrWhiteSpace(exe)) return null;
            string name = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : exe + ".exe";
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", name);
            if (File.Exists(local)) return local;
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim(), name);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { /* geçersiz PATH girdisi */ }
            }
            return null;
        }
    }
}
