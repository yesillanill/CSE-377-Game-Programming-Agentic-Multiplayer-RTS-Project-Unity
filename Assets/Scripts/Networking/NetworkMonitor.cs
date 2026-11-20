using System;
using System.Collections;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.Networking;

namespace RTS.Networking
{
    /// <summary>
    /// İnternet bağlantısının gelip gitmesini anlık yakalayan kalıcı servis (DontDestroyOnLoad). MainMenu ve Game sahnelerinin
    /// kökünde "NetworkMonitor" objesi hazır bulunur; ilk kopya kalıcı olur, sonrakiler kendini siler.
    /// Sahnede yoksa yedek olarak <see cref="EnsureInstance"/> çalışma zamanında oluşturur.
    /// Üç sinyal birleştirilir:
    ///  1) <see cref="Application.internetReachability"/>: ağ bağdaştırıcısı / Wi-Fi kapanınca aynı karede "yok" der.
    ///  2) Photon bağlıyken sunucudan gelen trafik: PUN saniyede bir ping atar; <see cref="PhotonSilenceSeconds"/> boyunca
    ///     hiçbir paket gelmezse bağlantı kopmuş sayılır (Photon'un kendi 10 sn'lik zaman aşımını beklemeden).
    ///  3) Photon bağlı değilken kısa bir HTTP yoklaması (<see cref="ProbeUrl"/>, 204 döner, kullanıcı verisi gönderilmez).
    /// Durum değiştiğinde <see cref="InternetChanged"/> tetiklenir (LobbyManager, ConnectionLossHandler dinler).
    /// </summary>
    public class NetworkMonitor : MonoBehaviour
    {
        public static NetworkMonitor Instance { get; private set; }

        /// <summary>İnternet durumu değişti: true = bağlı, false = kopuk.</summary>
        public static event Action<bool> InternetChanged;

        public const string ProbeUrl = "https://www.gstatic.com/generate_204";
        public const float ProbeIntervalSeconds = 1.5f;
        public const int ProbeTimeoutSeconds = 2;
        public const int ProbeFailuresToGoOffline = 2;
        public const float PhotonSilenceSeconds = 3f;

        private bool online = true;
        private int probeFailures;
        private bool probeRunning;
        private float nextProbeTime;

        /// <summary>İnternet şu anda var mı? (Servis yoksa yalnızca işletim sisteminin bildirdiği duruma bakılır.)</summary>
        public static bool IsInternetAvailable =>
            Instance != null ? Instance.online : Application.internetReachability != NetworkReachability.NotReachable;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            EnsureInstance();
        }

        public const string SceneObjectName = "NetworkMonitor";

        public static NetworkMonitor EnsureInstance()
        {
            if (Instance != null) return Instance;
            return new GameObject(SceneObjectName).AddComponent<NetworkMonitor>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            if (transform.parent != null) transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);
            online = Application.internetReachability != NetworkReachability.NotReachable;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            // 1) Bağdaştırıcı / Wi-Fi kapandı: anında çevrimdışı
            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                probeFailures = ProbeFailuresToGoOffline;
                SetOnline(false);
                return;
            }

            // 2) Photon sunucusuna bağlıyız: sunucudan gelen trafik kesildiyse çevrimdışı, akıyorsa çevrimiçi
            if (IsPhotonSessionActive())
            {
                bool silent = IsPhotonSilent(PhotonSilenceSeconds);
                if (silent) probeFailures = ProbeFailuresToGoOffline;
                else probeFailures = 0;
                SetOnline(!silent);
                return;
            }

            // Photon'a bağlanılıyor / AI'a karşı çevrimdışı maç: karar Photon'a bırakılır, yoklama yapılmaz
            if (IsPhotonConnecting() || (PhotonNetwork.OfflineMode && PhotonNetwork.InRoom)) return;

            // 3) Photon bağlı değil: periyodik HTTP yoklaması
            if (!probeRunning && Time.unscaledTime >= nextProbeTime)
            {
                StartCoroutine(Probe());
            }
        }

        private IEnumerator Probe()
        {
            probeRunning = true;
            bool success;
            using (UnityWebRequest req = UnityWebRequest.Head(ProbeUrl))
            {
                req.timeout = ProbeTimeoutSeconds;
                yield return req.SendWebRequest();
                success = req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 400;
            }
            probeRunning = false;
            nextProbeTime = Time.unscaledTime + ProbeIntervalSeconds;

            // Yoklama sürerken Photon bağlandıysa / bağdaştırıcı kapandıysa karar Update'te verilir
            if (IsPhotonSessionActive() || IsPhotonConnecting() ||
                Application.internetReachability == NetworkReachability.NotReachable) yield break;

            if (success)
            {
                probeFailures = 0;
                SetOnline(true);
            }
            else if (++probeFailures >= ProbeFailuresToGoOffline)
            {
                SetOnline(false);
            }
        }

        private void SetOnline(bool value)
        {
            if (online == value) return;
            online = value;
            Debug.Log($"[NetworkMonitor] İnternet bağlantısı {(value ? "geldi" : "kesildi")}.");
            InternetChanged?.Invoke(value);
        }

        /// <summary>Photon sunucusuyla kurulu (çevrimdışı mod olmayan) bir oturum var mı? Bağlanma / sunucu değiştirme sırasında false.</summary>
        public static bool IsPhotonSessionActive()
        {
            if (PhotonNetwork.OfflineMode || PhotonNetwork.NetworkingClient == null) return false;
            ClientState s = PhotonNetwork.NetworkClientState;
            return s == ClientState.ConnectedToMasterServer || s == ClientState.JoinedLobby || s == ClientState.Joined;
        }

        /// <summary>Photon sunucusuna bağlanılıyor (bağlantı başladı ama oturum henüz kurulmadı)?</summary>
        private static bool IsPhotonConnecting()
        {
            return !PhotonNetwork.OfflineMode && PhotonNetwork.IsConnected && !IsPhotonSessionActive();
        }

        /// <summary>Photon oturumu açıkken sunucudan <paramref name="seconds"/> saniyedir hiçbir paket gelmedi mi?</summary>
        public static bool IsPhotonSilent(float seconds)
        {
            if (!IsPhotonSessionActive()) return false;
            var peer = PhotonNetwork.NetworkingClient.LoadBalancingPeer;
            if (peer == null) return false;
            return ConnectionLossRules.IsSilent(peer.ConnectionTime, peer.TimestampOfLastSocketReceive, seconds);
        }
    }

    /// <summary>Bağlantı kaybı kararlarının saf (test edilebilir) kuralları.</summary>
    public static class ConnectionLossRules
    {
        /// <summary>Oyun sırasında internet kesilince maça dönmek için verilen süre (sn).</summary>
        public const float ReconnectCountdownSeconds = 10f;

        /// <summary>
        /// Son paketten bu yana geçen süre eşiği aştı mı? Photon zamanları milisaniye cinsinden int'tir ve ~24.9 günde
        /// taşar; fark taşmaya dayanıklı (unchecked) hesaplanır.
        /// </summary>
        public static bool IsSilent(int nowMs, int lastReceiveMs, float thresholdSeconds)
        {
            int elapsed = unchecked(nowMs - lastReceiveMs);
            return elapsed > (int)(thresholdSeconds * 1000f);
        }

        /// <summary>Geri sayımda gösterilecek tam saniye (10, 9, ... 1, 0).</summary>
        public static int SecondsLeft(float deadline, float now)
        {
            return Mathf.Max(0, Mathf.CeilToInt(deadline - now));
        }
    }
}
