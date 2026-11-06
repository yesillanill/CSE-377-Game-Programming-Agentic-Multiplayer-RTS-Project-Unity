using System;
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
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class MatchManager : MonoBehaviourPunCallbacks
    {
        public static MatchManager Instance { get; private set; }

        private bool isMatchEnded = false;
        private int winnerActorNumber = -1;
        private bool leavingToMainMenu = false;

        /// <summary>
        /// Maç sona erdiğinde tetiklenir: (isLocalPlayerWinner, resultTitleText).
        /// </summary>
        public event Action<bool, string> OnMatchEnded;

        public bool IsMatchEnded => isMatchEnded;
        public int WinnerActorNumber => winnerActorNumber;

        private void Awake()
        {
            Instance = this;
            isMatchEnded = false;
            GameCommands.CommandsLocked = false;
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
            int winningOwner = (defeatedOwner == 1) ? 2 : 1;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
            {
                if (PhotonNetwork.IsMasterClient)
                {
                    photonView.RPC(nameof(RPC_BroadcastMatchResult), RpcTarget.All, winningOwner, "Town Center destroyed!");
                }
                else
                {
                    photonView.RPC(nameof(RPC_ReportTownCenterDestroyedToMaster), RpcTarget.MasterClient, defeatedOwner);
                }
            }
            else
            {
                RPC_BroadcastMatchResult(winningOwner, "Town Center destroyed!");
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

            int winningOwner = (defeatedActorNumber == 1) ? 2 : 1;
            photonView.RPC(nameof(RPC_BroadcastMatchResult), RpcTarget.All, winningOwner, "Town Center destroyed!");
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
            winnerActorNumber = winningActorNumber;
            GameCommands.CommandsLocked = true;

            int localActor = ResourceManager.LocalPlayerActorNumber;
            bool isLocalWinner = (localActor == winningActorNumber);
            string title = isLocalWinner ? "VICTORY!" : "DEFEAT!";

            Debug.Log($"[MatchManager] Match Ended! Winner={winningActorNumber}, LocalResult={title} ({reason})");
            OnMatchEnded?.Invoke(isLocalWinner, title);
        }

        /// <summary>
        /// Photon callback: Rakip oyuncu odadan ayrıldığında kalan tüm client'larda otomatik tetiklenir.
        /// Kalan oyuncu hükmen ZAFER alır (FAZ 5).
        /// </summary>
        public override void OnPlayerLeftRoom(Player otherPlayer)
        {
            if (isMatchEnded) return;

            int remainingWinner = ResourceManager.LocalPlayerActorNumber;
            if (PhotonNetwork.IsMasterClient && PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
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
        /// Master Client sahneyi yeniden yükleyerek maçı sıfırlar.
        /// </summary>
        public void OnPlayAgainClicked()
        {
            GameCommands.CommandsLocked = false;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
            {
                if (PhotonNetwork.IsMasterClient)
                {
                    RestartMatchAsMaster();
                }
                else
                {
                    photonView.RPC(nameof(RPC_RequestPlayAgainOnMaster), RpcTarget.MasterClient);
                }
            }
            else
            {
                SceneManager.LoadScene(SceneManager.GetActiveScene().name);
            }
        }

        /// <summary>
        /// [PunRPC] Master Client olmayan oyuncu "Tekrar Oyna"ya bastığında Master Client üzerinde çalışır.
        /// </summary>
        [PunRPC]
        private void RPC_RequestPlayAgainOnMaster()
        {
            if (PhotonNetwork.IsMasterClient)
            {
                RestartMatchAsMaster();
            }
        }

        private void RestartMatchAsMaster()
        {
            if (!PhotonNetwork.IsMasterClient) return;

            int newSeed = Environment.TickCount ^ UnityEngine.Random.Range(1000, 999999);
            if (PhotonNetwork.CurrentRoom != null)
            {
                ExitGames.Client.Photon.Hashtable props = new ExitGames.Client.Photon.Hashtable
                {
                    { GameBootstrap.MapSeedPropertyKey, newSeed }
                };
                PhotonNetwork.CurrentRoom.SetCustomProperties(props);
            }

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

            if (PhotonNetwork.InRoom)
            {
                PhotonNetwork.LeaveRoom();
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

