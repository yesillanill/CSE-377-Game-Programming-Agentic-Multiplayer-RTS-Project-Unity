using System;
using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using RTS.Buildings;
using RTS.Core;
using RTS.Resources;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RTS.Networking
{
    /// <summary>
    /// Maç kazanma/kaybetme koşullarını (TownCenter yıkılması veya rakibin oyundan ayrılması)
    /// Master Client yetkisiyle takip eden ve sonucu RPC ile tüm oyunculara yayan sınıf (FAZ 5 & Kural 4).
    /// Maç sonrası "Play Again" (rövanş) yalnızca odadaki iki oyuncu da onay verdiğinde başlar.
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class MatchManager : MonoBehaviourPunCallbacks
    {
        public static MatchManager Instance { get; private set; }

        private bool isMatchEnded = false;
        private int winnerActorNumber = -1;
        private bool leavingToMainMenu = false;
        private bool restartRequested = false;

        // Rövanş oyu veren oyuncuların ActorNumber listesi
        private readonly HashSet<int> rematchVotes = new HashSet<int>();

        /// <summary>
        /// Maç sona erdiğinde tetiklenir: (isLocalPlayerWinner, resultTitleText).
        /// </summary>
        public event Action<bool, string> OnMatchEnded;

        /// <summary>
        /// Rövanş oyları veya rövanş yapılabilirlik durumu değiştiğinde tetiklenir: (oyVerenSayısı, gerekenSayı).
        /// </summary>
        public event Action<int, int> OnRematchStateChanged;

        public bool IsMatchEnded => isMatchEnded;
        public int WinnerActorNumber => winnerActorNumber;

        private static bool IsOnlineRoom => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode;

        /// <summary>Maç sonu sebepleri (internet kesintisi): bu sebeplerle biten maçta rövanş yapılamaz.</summary>
        public const string ConnectionLostReason = "Connection lost.";
        public const string OpponentConnectionLostReason = "Opponent's connection was lost.";

        private bool endedByConnectionLoss = false;

        /// <summary>Maç bir oyuncunun internet bağlantısı kopup 10 sn içinde dönmemesiyle mi bitti?</summary>
        public bool EndedByConnectionLoss => endedByConnectionLoss;

        /// <summary>Rövanş mümkün mü? Online odada rakip ayrıldıysa veya maç bağlantı kopmasıyla bittiyse rövanş yapılamaz.</summary>
        public bool CanRematch =>
            !endedByConnectionLoss &&
            (!IsOnlineRoom || (PhotonNetwork.CurrentRoom != null && PhotonNetwork.CurrentRoom.PlayerCount >= 2));

        public bool HasLocalPlayerVotedRematch =>
            IsOnlineRoom && PhotonNetwork.LocalPlayer != null && rematchVotes.Contains(PhotonNetwork.LocalPlayer.ActorNumber);

        public int RematchVoteCount => rematchVotes.Count;

        public int RematchVotesNeeded =>
            IsOnlineRoom && PhotonNetwork.CurrentRoom != null ? Mathf.Max(2, (int)PhotonNetwork.CurrentRoom.PlayerCount) : 1;

        private void Awake()
        {
            Instance = this;
            isMatchEnded = false;
            GameCommands.CommandsLocked = false;
            RTS.Stats.PlayerStatsTracker.NotifyMatchStarted(gameObject.scene);

            // Çevrimiçi maçta internet kesintisi geri sayımı (sahneye editör aracıyla eklenir; yoksa burada eklenir)
            if (GetComponent<ConnectionLossHandler>() == null)
            {
                gameObject.AddComponent<ConnectionLossHandler>();
            }
        }

        /// <summary>
        /// ConnectionLossHandler: 10 sn geri sayım bitti (kendi bağlantımız dönmedi → rakip kazanır, ya da rakip dönmedi → biz kazanırız).
        /// Odaya hâlâ bağlıysak sonuç herkese yayılır; bağlantı yoksa yalnızca yerelde uygulanır (rakip kendi geri sayımıyla aynı sonuca varır).
        /// </summary>
        public void DeclareConnectionLossResult(int winningActorNumber, string reason)
        {
            if (isMatchEnded) return;
            endedByConnectionLoss = true;

            if (IsOnlineRoom && PhotonNetwork.NetworkClientState == ClientState.Joined)
            {
                photonView.RPC(nameof(RPC_BroadcastMatchResult), RpcTarget.All, winningActorNumber, reason);
                PhotonNetwork.SendAllOutgoingCommands();
            }
            else
            {
                RPC_BroadcastMatchResult(winningActorNumber, reason);
            }
        }

        /// <summary>
        /// Bir bina yıkıldığında Building bileşeni tarafından çağrılır.
        /// Yıkılan bina TownCenter ise Master Client maç sonucunu tüm odaya RPC ile yayar (Kural 4).
        /// </summary>
        public void NotifyBuildingDestroyed(Building destroyedBuilding)
        {
            if (isMatchEnded || destroyedBuilding == null || destroyedBuilding.Data == null)
                return;

            if (destroyedBuilding.Data.buildingType != BuildingType.TownCenter)
                return;

            int defeatedOwner = destroyedBuilding.OwnerId;

            if (IsOnlineRoom)
            {
                if (PhotonNetwork.IsMasterClient)
                {
                    BroadcastDefeat(defeatedOwner, "Town Center destroyed!");
                }
                else
                {
                    photonView.RPC(nameof(RPC_ReportTownCenterDestroyedToMaster), RpcTarget.MasterClient, defeatedOwner);
                }
            }
            else
            {
                RPC_BroadcastMatchResult(PlayerSlots.GetOpponentActor(defeatedOwner), "Town Center destroyed!");
            }
        }

        /// <summary>
        /// [PunRPC] Yalnızca Master Client üzerinde çalışır.
        /// TownCenter sahibi client'tan gelen yıkım bilgisini alır ve tüm odaya sonucu yayar.
        /// </summary>
        [PunRPC]
        private void RPC_ReportTownCenterDestroyedToMaster(int defeatedActorNumber)
        {
            if (!PhotonNetwork.IsMasterClient || isMatchEnded)
                return;

            BroadcastDefeat(defeatedActorNumber, "Town Center destroyed!");
        }

        private void BroadcastDefeat(int defeatedActorNumber, string reason)
        {
            // Kazanan, yenilen oyuncunun rakibidir (ActorNumber'lar 1/2 olmak zorunda değildir)
            int winningOwner = PlayerSlots.GetOpponentActor(defeatedActorNumber);
            photonView.RPC(nameof(RPC_BroadcastMatchResult), RpcTarget.All, winningOwner, reason);
        }

        /// <summary>
        /// [PunRPC] Master Client tarafından tetiklenir ve odadaki TÜM client'larda (RpcTarget.All) çalışır.
        /// Oyun komutlarını kilitler ve VICTORY / DEFEAT sonucunu UI'a bildirir (FAZ 5).
        /// </summary>
        [PunRPC]
        private void RPC_BroadcastMatchResult(int winningActorNumber, string reason)
        {
            if (isMatchEnded) return;

            isMatchEnded = true;
            if (reason == ConnectionLostReason || reason == OpponentConnectionLostReason) endedByConnectionLoss = true;
            winnerActorNumber = winningActorNumber;
            GameCommands.CommandsLocked = true;
            rematchVotes.Clear();

            int localActor = ResourceManager.LocalPlayerActorNumber;
            bool isLocalWinner = (localActor == winningActorNumber);
            string title = isLocalWinner ? "VICTORY!" : "DEFEAT!";

            Debug.Log($"[MatchManager] Match Ended! Winner={winningActorNumber}, LocalResult={title} ({reason})");
            RTS.Stats.PlayerStatsTracker.NotifyMatchEnded(isLocalWinner);
            OnMatchEnded?.Invoke(isLocalWinner, title);
            OnRematchStateChanged?.Invoke(rematchVotes.Count, RematchVotesNeeded);
        }

        /// <summary>
        /// Photon callback: Bir oyuncu odadan ayrıldığında kalan tüm client'larda otomatik tetiklenir.
        /// Maç sürüyorsa kalan oyuncu hükmen ZAFER alır (FAZ 5); maç bittiyse rövanş artık mümkün değildir.
        /// </summary>
        public override void OnPlayerLeftRoom(Player otherPlayer)
        {
            if (isMatchEnded)
            {
                if (otherPlayer != null) rematchVotes.Remove(otherPlayer.ActorNumber);
                OnRematchStateChanged?.Invoke(rematchVotes.Count, RematchVotesNeeded);
                return;
            }

            // Rakibin interneti koptu ama odada yeri tutuluyor (PlayerTtl): ConnectionLossHandler 10 sn geri dönmesini bekler
            if (otherPlayer != null && otherPlayer.IsInactive)
            {
                return;
            }

            int remainingWinner = ResourceManager.LocalPlayerActorNumber;
            if (PhotonNetwork.IsMasterClient && IsOnlineRoom)
            {
                photonView.RPC(nameof(RPC_BroadcastMatchResult), RpcTarget.All, remainingWinner, "Opponent left the match.");
            }
            else
            {
                RPC_BroadcastMatchResult(remainingWinner, "Opponent left the match.");
            }
        }

        /// <summary>
        /// MatchResultPanel üzerindeki "Tekrar Oyna" butonuna basıldığında çağrılır (FAZ 5).
        /// Online: oyuncunun rövanş oyu tüm odaya iletilir; iki oyuncu da onaylayınca Master maçı yeniden başlatır.
        /// Çevrimdışı: sahne yeni bir seed ile hemen yeniden yüklenir.
        /// </summary>
        public void OnPlayAgainClicked()
        {
            if (endedByConnectionLoss) return; // bağlantı kopmasıyla biten maçta rövanş yok


            if (IsOnlineRoom)
            {
                if (!CanRematch)
                {
                    OnRematchStateChanged?.Invoke(rematchVotes.Count, RematchVotesNeeded);
                    return;
                }

                if (HasLocalPlayerVotedRematch)
                    return;

                photonView.RPC(nameof(RPC_VoteRematch), RpcTarget.All, PhotonNetwork.LocalPlayer.ActorNumber);
                return;
            }

            GameCommands.CommandsLocked = false;

            // Çevrimdışı: aynı haritanın tekrar açılmaması için yeni seed (offline odada özellik anında güncellenir)
            int newSeed = GenerateSeed();
            GameBootstrap.SetPendingMasterSeed(newSeed);
            if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable
                {
                    { GameBootstrap.MapSeedPropertyKey, newSeed }
                });
            }

            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        /// <summary>
        /// [PunRPC] Bir oyuncu rövanş istediğinde tüm client'larda çalışır.
        /// Odadaki herkes oy verdiğinde Master Client maçı yeniden başlatır.
        /// </summary>
        [PunRPC]
        private void RPC_VoteRematch(int voterActorNumber)
        {
            if (!isMatchEnded) return;

            rematchVotes.Add(voterActorNumber);
            int needed = RematchVotesNeeded;
            OnRematchStateChanged?.Invoke(rematchVotes.Count, needed);

            if (PhotonNetwork.IsMasterClient && CanRematch && rematchVotes.Count >= needed)
            {
                RestartMatchAsMaster();
            }
        }

        private static int GenerateSeed()
        {
            int seed = Environment.TickCount ^ UnityEngine.Random.Range(1000, 999999);
            return seed == 0 ? 20260377 : seed;
        }

        private void RestartMatchAsMaster()
        {
            if (!PhotonNetwork.IsMasterClient || restartRequested) return;
            restartRequested = true;

            int newSeed = GenerateSeed();

            // Master yeni sahnede bu seed'i doğrudan kullanır; diğer client oda özelliğinden okur
            GameBootstrap.SetPendingMasterSeed(newSeed);
            if (PhotonNetwork.CurrentRoom != null)
            {
                ExitGames.Client.Photon.Hashtable props = new ExitGames.Client.Photon.Hashtable
                {
                    { GameBootstrap.MapSeedPropertyKey, newSeed }
                };
                PhotonNetwork.CurrentRoom.SetCustomProperties(props);
            }

            GameCommands.CommandsLocked = false;
            PhotonNetwork.DestroyAll();
            string activeScene = SceneManager.GetActiveScene().name;
            PhotonNetwork.LoadLevel(activeScene);
        }

        /// <summary>
        /// MatchResultPanel veya PausePanel üzerindeki "Ana Menü" / "Exit" butonuna basıldığında çağrılır (FAZ 5).
        /// </summary>
        public void OnMainMenuClicked()
        {
            if (leavingToMainMenu) return;
            leavingToMainMenu = true;
            GameCommands.CommandsLocked = false;
            GameBootstrap.ClearPendingMasterSeed();

            if (PhotonNetwork.InRoom)
            {
                PhotonNetwork.LeaveRoom(false); // bilinçli çıkış: rakip hemen kazanır (PlayerTtl beklenmez)
            }
            else
            {
                LoadMainMenuScene();
            }
        }

        /// <summary>
        /// Photon callback: Odadan çıkış tamamlandığında yerel client'ta tetiklenir.
        /// </summary>
        public override void OnLeftRoom()
        {
            GameBootstrap.ClearPendingMasterSeed();
            if (PhotonNetwork.OfflineMode)
            {
                PhotonNetwork.OfflineMode = false;
            }
            LoadMainMenuScene();
        }

        private void LoadMainMenuScene()
        {
            SceneManager.LoadScene("MainMenu");
        }
    }
}
