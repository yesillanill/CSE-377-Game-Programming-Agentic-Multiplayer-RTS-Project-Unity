using Photon.Pun;
using Photon.Realtime;
using RTS.Core;
using RTS.UI;
using UnityEngine;

namespace RTS.Networking
{
    /// <summary>
    /// Başka bir oyuncuya karşı (çevrimiçi) maçta internet kesintisini yönetir. AI'a karşı / çevrimdışı maçta devre dışıdır.
    ///  - Kendi bağlantımız koptu (NetworkMonitor anında yakalar): oyun duraklar, "Ağa bağlanılmaya çalışılıyor... 10" geri sayımı.
    ///    İnternet geri gelirse (Photon hâlâ bağlıysa doğrudan, koptuysa ReconnectAndRejoin ile) oyun kaldığı yerden sürer;
    ///    10 sn içinde gelmezse maç yenilgiyle biter (rakip kazanır).
    ///  - Rakibin bağlantısı koptu (Photon: oyuncu "inactive"): oyun duraklar, "Rakibin bağlantısı koptu... 10" geri sayımı.
    ///    Rakip dönerse oyun sürer, dönmezse maçı biz kazanırız.
    /// Oyun duraklatması Time.timeScale = 0 ile yapılır (iki tarafta da simülasyon donar, komutlar kilitlenir).
    /// </summary>
    public class ConnectionLossHandler : MonoBehaviourPunCallbacks
    {
        private enum LossState { None, LocalLost, OpponentLost }

        public const string LocalLostTitle = "Trying to connect to the network...";
        public const string LocalLostHint = "If the connection is not restored, the opponent wins the match.";
        public const string OpponentLostTitle = "Opponent lost connection. Waiting for them to reconnect...";
        public const string OpponentLostHint = "If the opponent does not return, you win the match.";

        private const float ReconnectRetrySeconds = 2f;

        private LossState state = LossState.None;
        private float deadline;
        private float nextReconnectAttempt;
        private int lostOpponentActor = -1;

        private bool isOnlinePvpMatch;
        private bool pausedByUs;
        private float timeScaleBeforePause = 1f;
        private bool commandsLockedBeforePause;
        private ConnectionLostOverlay overlay;

        public bool IsWaitingForConnection => state != LossState.None;

        private void Start()
        {
            // Maç başında çevrimiçi bir odadaysak ve maç VsAI değilse (VsAI her zaman OfflineMode'da çalışır)
            isOnlinePvpMatch = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && !TeamContext.IsVsAI;
        }

        public override void OnJoinedRoom()
        {
            // GameBootstrap odaya Game sahnesinde katıldıysa (Start'tan sonra) da maç türünü belirle
            if (state == LossState.None && !PhotonNetwork.OfflineMode && !TeamContext.IsVsAI) isOnlinePvpMatch = true;

            // ReconnectAndRejoin tamamlandı: oyun kaldığı yerden sürer
            if (state == LossState.LocalLost)
            {
                Debug.Log("[ConnectionLossHandler] Odaya yeniden katılındı; maç devam ediyor.");
                EndLoss();
            }
        }

        private void OnDisable()
        {
            if (pausedByUs) ResumeGame();
        }

        private void Update()
        {
            if (!isOnlinePvpMatch) return;

            // Oyuncu bilinçli olarak odadan çıkıyor (Ana Menü / Çıkış): bu bir bağlantı kopması değildir
            if (state == LossState.None && PhotonNetwork.NetworkClientState == ClientState.Leaving)
            {
                isOnlinePvpMatch = false;
                return;
            }

            MatchManager match = MatchManager.Instance;
            if (match != null && match.IsMatchEnded)
            {
                if (state != LossState.None) EndLoss();
                return;
            }

            switch (state)
            {
                case LossState.None:
                    if (IsLocalConnectionLost()) BeginLoss(LossState.LocalLost);
                    break;

                case LossState.LocalLost:
                    TickLocalLost();
                    break;

                case LossState.OpponentLost:
                    // Rakibi beklerken kendi bağlantımız da koparsa kendi geri sayımımıza geçilir
                    if (IsLocalConnectionLost())
                    {
                        EndLoss();
                        BeginLoss(LossState.LocalLost);
                        break;
                    }
                    UpdateCountdown();
                    if (Time.unscaledTime >= deadline)
                    {
                        Debug.Log("[ConnectionLossHandler] Rakip süresinde dönmedi: maçı kazandık.");
                        EndLoss();
                        if (match != null) match.DeclareConnectionLossResult(ResourceManagerLocalActor(), MatchManager.OpponentConnectionLostReason);
                    }
                    break;
            }
        }

        // =====================================================================
        // Kendi bağlantımız
        // =====================================================================

        /// <summary>Photon oturumu kopuk / sessiz ya da işletim sistemi ağ yok diyor mu?</summary>
        private static bool IsLocalConnectionLost()
        {
            // NetworkMonitor ile aynı sinyaller doğrudan okunur (monitörün bu karedeki Update sırası beklenmez)
            if (Application.internetReachability == NetworkReachability.NotReachable) return true;
            ClientState s = PhotonNetwork.NetworkClientState;
            if (s == ClientState.Disconnected || s == ClientState.Disconnecting) return true; // Photon bağlantısı düştü
            return s == ClientState.Joined && NetworkMonitor.IsPhotonSilent(NetworkMonitor.PhotonSilenceSeconds);
        }

        /// <summary>Odadayız ve sunucudan trafik akıyor: oyun devam edebilir.</summary>
        private static bool IsLocalConnectionHealthy()
        {
            return Application.internetReachability != NetworkReachability.NotReachable &&
                   PhotonNetwork.NetworkClientState == ClientState.Joined &&
                   !NetworkMonitor.IsPhotonSilent(1.5f);
        }

        private void TickLocalLost()
        {
            UpdateCountdown();

            // Kısa kesinti: Photon bağlantısı hiç düşmedi, trafik yeniden akıyor
            if (IsLocalConnectionHealthy())
            {
                Debug.Log("[ConnectionLossHandler] Bağlantı geri geldi; maç devam ediyor.");
                EndLoss();
                return;
            }

            // Photon bağlantısı düştü: internet varsa odaya yeniden katılmayı dene
            bool internetBack = Application.internetReachability != NetworkReachability.NotReachable;
            if (internetBack && PhotonNetwork.NetworkClientState == ClientState.Disconnected &&
                Time.unscaledTime >= nextReconnectAttempt)
            {
                nextReconnectAttempt = Time.unscaledTime + ReconnectRetrySeconds;
                bool started = PhotonNetwork.ReconnectAndRejoin();
                Debug.Log($"[ConnectionLossHandler] ReconnectAndRejoin başlatıldı: {started}");
            }

            if (Time.unscaledTime >= deadline)
            {
                Debug.Log("[ConnectionLossHandler] Bağlantı 10 sn içinde kurulamadı: maç yenilgiyle bitti.");
                EndLoss();
                MatchManager match = MatchManager.Instance;
                int me = ResourceManagerLocalActor();
                if (match != null) match.DeclareConnectionLossResult(PlayerSlots.GetOpponentActor(me), MatchManager.ConnectionLostReason);

                // Yenilgi kesinleşti: yeniden bağlanma denemeleri bırakılır (rakip zaten kazandı sayılır)
                if (PhotonNetwork.IsConnected && !PhotonNetwork.OfflineMode)
                {
                    PhotonNetwork.Disconnect();
                }
            }
        }

        // =====================================================================
        // Rakibin bağlantısı (Photon: inactive oyuncu)
        // =====================================================================

        public override void OnPlayerLeftRoom(Player otherPlayer)
        {
            if (!isOnlinePvpMatch || otherPlayer == null) return;
            if (MatchManager.Instance != null && MatchManager.Instance.IsMatchEnded) return;

            if (otherPlayer.IsInactive)
            {
                // Rakip bağlantısını kaybetti ama odada yeri tutuluyor: geri dönmesini bekle
                if (state == LossState.None)
                {
                    lostOpponentActor = otherPlayer.ActorNumber;
                    BeginLoss(LossState.OpponentLost);
                }
            }
            else if (state == LossState.OpponentLost && otherPlayer.ActorNumber == lostOpponentActor)
            {
                // Rakip kalıcı olarak ayrıldı: MatchManager.OnPlayerLeftRoom zaferi ilan eder
                EndLoss();
            }
        }

        public override void OnPlayerEnteredRoom(Player newPlayer)
        {
            if (state == LossState.OpponentLost && newPlayer != null && newPlayer.ActorNumber == lostOpponentActor)
            {
                Debug.Log("[ConnectionLossHandler] Rakip maça geri döndü; maç devam ediyor.");
                EndLoss();
            }
        }

        // =====================================================================
        // Duraklatma ve pencere
        // =====================================================================

        private void BeginLoss(LossState newState)
        {
            state = newState;
            deadline = Time.unscaledTime + ConnectionLossRules.ReconnectCountdownSeconds;
            nextReconnectAttempt = Time.unscaledTime;
            PauseGame();

            if (overlay == null) overlay = ConnectionLostOverlay.FindOrBuild();
            if (overlay != null)
            {
                bool local = newState == LossState.LocalLost;
                overlay.Show(local ? LocalLostTitle : OpponentLostTitle, local ? LocalLostHint : OpponentLostHint,
                    ConnectionLossRules.SecondsLeft(deadline, Time.unscaledTime));
            }
            Debug.Log($"[ConnectionLossHandler] {newState}: {ConnectionLossRules.ReconnectCountdownSeconds} sn geri sayım başladı.");
        }

        private void EndLoss()
        {
            state = LossState.None;
            lostOpponentActor = -1;
            if (overlay != null) overlay.Hide();
            ResumeGame();
        }

        private void UpdateCountdown()
        {
            if (overlay != null) overlay.SetSeconds(ConnectionLossRules.SecondsLeft(deadline, Time.unscaledTime));
        }

        private void PauseGame()
        {
            if (pausedByUs) return;
            pausedByUs = true;
            timeScaleBeforePause = Time.timeScale > 0f ? Time.timeScale : 1f;
            commandsLockedBeforePause = GameCommands.CommandsLocked;
            Time.timeScale = 0f;
            GameCommands.CommandsLocked = true;
        }

        private void ResumeGame()
        {
            if (!pausedByUs) return;
            pausedByUs = false;
            Time.timeScale = timeScaleBeforePause;

            // Maç bu arada bittiyse komutlar kilitli kalır (MatchManager kilitledi)
            bool matchEnded = MatchManager.Instance != null && MatchManager.Instance.IsMatchEnded;
            GameCommands.CommandsLocked = matchEnded || commandsLockedBeforePause;
        }

        private static int ResourceManagerLocalActor() => RTS.Resources.ResourceManager.LocalPlayerActorNumber;
    }
}
