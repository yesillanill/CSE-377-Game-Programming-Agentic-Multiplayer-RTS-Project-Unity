using System;
using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Unity 6 ve Photon PUN 2 ile çalışan, ana menü lobi sistemini yöneten ana sınıftır.
/// Ana panel, lobi oda listesi ve oda bekleme paneli arasındaki tüm geçişleri,
/// oda oluşturma, listeleme ve oyunu senkronize başlatma akışlarını kontrol eder.
/// </summary>
public class LobbyManager : MonoBehaviourPunCallbacks
{
    [Header("Paneller")]
    [Tooltip("Giriş ekranı (Oyuncu adı ve Oyna butonunun bulunduğu panel)")]
    [SerializeField] private GameObject mainPanel;

    [Tooltip("Lobi ekranı (Oda oluşturma ve mevcut oda listesinin bulunduğu panel)")]
    [SerializeField] private GameObject lobbyPanel;

    [Tooltip("Oda bekleme ekranı (Katılan oyuncuların ve Başlat butonunun bulunduğu panel)")]
    [SerializeField] private GameObject roomPanel;

    [Header("Metinler (TextMeshPro)")]
    [Tooltip("Hata durumlarını bildiren durum metni")]
    [SerializeField] private TMP_Text statusText;

    [Tooltip("Oda ekranında odanın adını gösteren metin")]
    [SerializeField] private TMP_Text roomNameText;

    [Tooltip("1. Oyuncunun (Oda Lideri) adını gösteren metin")]
    [SerializeField] private TMP_Text player1Text;

    [Tooltip("2. Oyuncunun adını veya bekleme durumunu gösteren metin")]
    [SerializeField] private TMP_Text player2Text;

    [Tooltip("Listede aktif oda bulunmadığında gösterilen bilgi metni")]
    [SerializeField] private TMP_Text noRoomsText;

    [Header("Girdi Alanları")]
    [Tooltip("Oyuncunun adını girdiği input alanı")]
    [SerializeField] private TMP_InputField playerNameInput;

    [Tooltip("Oluşturulacak odanın adının girildiği input alanı")]
    [SerializeField] private TMP_InputField roomNameInput;

    [Header("Butonlar")]
    [Tooltip("Yeni oda oluşturan buton")]
    [SerializeField] private Button createButton;

    [Tooltip("Oyunu başlatan buton (Sadece oda liderinde görünür ve oda dolunca aktifleşir)")]
    [SerializeField] private Button startGameButton;

    [Header("Oda Listesi Prefab ve Container")]
    [Tooltip("Oda satır prefablarının ekleneceği dikey scroll/grid container Transform'u")]
    [SerializeField] private Transform roomListContent;

    [Tooltip("Her bir oda için instantiate edilecek RoomListItem prefabı")]
    [SerializeField] private GameObject roomListItemPrefab;

    /// <summary>
    /// Photon'dan parça parça gelen oda listesi güncellemelerini hafızada tutan sözlük (Cache).
    /// Key: Oda Adı, Value: RoomInfo nesnesi
    /// </summary>
    private readonly Dictionary<string, RoomInfo> cachedRoomList = new Dictionary<string, RoomInfo>();

    #region Unity Yaşam Döngüsü (Lifecycle)

    private void Awake()
    {
        // Master Client sahne yüklediğinde (PhotonNetwork.LoadLevel),
        // odadaki tüm istemcilerin (client) aynı sahneyi otomatik yüklemesini sağlar.
        PhotonNetwork.AutomaticallySyncScene = true;
    }

    private void Start()
    {
        // Başlangıç panellerini ayarla: Sadece mainPanel açık olsun
        ShowPanel(mainPanel);
        ClearStatus();

        // Kaydedilmiş oyuncu adı varsa yükle, yoksa rastgele bir ad belirle
        if (playerNameInput != null)
        {
            string savedName = PlayerPrefs.GetString("PlayerName", string.Empty);
            if (string.IsNullOrWhiteSpace(savedName))
            {
                savedName = "Player_" + UnityEngine.Random.Range(1000, 9999);
            }
            playerNameInput.text = savedName;
            PhotonNetwork.NickName = savedName;

            // Oyuncu lobi ekranında adını değiştirdiğinde anında PhotonNetwork.NickName'i güncelle
            playerNameInput.onValueChanged.RemoveAllListeners();
            playerNameInput.onValueChanged.AddListener(OnPlayerNameChanged);
        }

        // Buton dinleyicilerini bağla
        if (createButton != null)
        {
            createButton.onClick.RemoveListener(OnCreateRoomClicked);
            createButton.onClick.AddListener(OnCreateRoomClicked);
        }

        if (startGameButton != null)
        {
            startGameButton.onClick.RemoveListener(OnStartGameClicked);
            startGameButton.onClick.AddListener(OnStartGameClicked);
        }
    }

    #endregion

    #region UI ve Panel Yönetimi

    /// <summary>
    /// Verilen paneli aktif yapar, diğer iki paneli pasif hale getirir.
    /// </summary>
    private void ShowPanel(GameObject panelToShow)
    {
        if (mainPanel != null) mainPanel.SetActive(panelToShow == mainPanel);
        if (lobbyPanel != null) lobbyPanel.SetActive(panelToShow == lobbyPanel);
        if (roomPanel != null) roomPanel.SetActive(panelToShow == roomPanel);
    }

    /// <summary>
    /// Hata mesajını statusText üzerinde gösterir.
    /// </summary>
    private void SetErrorStatus(string message)
    {
        if (statusText != null)
        {
            statusText.text = message;
        }
        Debug.LogWarning($"[LobbyManager] {message}");
    }

    /// <summary>
    /// Alt kısımdaki durum yazısını temizler.
    /// </summary>
    private void ClearStatus()
    {
        if (statusText != null)
        {
            statusText.text = string.Empty;
        }
    }

    /// <summary>
    /// Oyuncu adı input alanı değiştirildiğinde Photon NickName bilgisini günceller.
    /// </summary>
    private void OnPlayerNameChanged(string newName)
    {
        string trimmed = newName != null ? newName.Trim() : string.Empty;
        if (!string.IsNullOrEmpty(trimmed))
        {
            PhotonNetwork.NickName = trimmed;
            PlayerPrefs.SetString("PlayerName", trimmed);
        }
    }

    /// <summary>
    /// Oyuncu adı inputundaki değeri kontrol eder, boşsa rastgele isim atayıp PhotonNetwork.NickName'e kaydeder.
    /// </summary>
    private void SyncPlayerNickName()
    {
        string nickName = playerNameInput != null ? playerNameInput.text.Trim() : string.Empty;

        if (string.IsNullOrEmpty(nickName))
        {
            nickName = "Player_" + UnityEngine.Random.Range(1000, 9999);
            if (playerNameInput != null)
            {
                playerNameInput.text = nickName;
            }
        }

        PhotonNetwork.NickName = nickName;
        PlayerPrefs.SetString("PlayerName", nickName);
        PlayerPrefs.Save();
    }

    #endregion

    #region Kullanıcı Etkileşim Metodları (UI Actions)

    /// <summary>
    /// Ana menüdeki 'Oyna / Start' butonuna tıklandığında çağrılır.
    /// Oyuncu takma adını belirler ve Photon sunucusuna bağlantı başlatır.
    /// </summary>
    public void OnPlayClicked()
    {
        ClearStatus();
        SyncPlayerNickName();

        // Eğer zaten bağlı değilsek Photon Cloud'a bağlan
        if (!PhotonNetwork.IsConnected)
        {
            PhotonNetwork.ConnectUsingSettings();
        }
        else if (PhotonNetwork.IsConnectedAndReady)
        {
            // Zaten bağlıysak doğrudan lobiye katıl
            PhotonNetwork.JoinLobby();
        }
    }

    /// <summary>
    /// 'Oda Kur' butonuna basıldığında çağrılır.
    /// 2 kişilik yeni bir RTS oda oturumu başlatır.
    /// </summary>
    public void OnCreateRoomClicked()
    {
        if (!PhotonNetwork.IsConnectedAndReady)
        {
            return;
        }

        ClearStatus();
        SyncPlayerNickName();

        string roomName = roomNameInput != null ? roomNameInput.text.Trim() : string.Empty;

        // Oda adı girilmemişse rastgele benzersiz bir oda adı üret
        if (string.IsNullOrEmpty(roomName))
        {
            roomName = "Room_" + UnityEngine.Random.Range(1000, 9999);
        }

        // 2D RTS oyunu için 2 kişilik oda ayarları (Maksimum 2 oyuncu)
        RoomOptions roomOptions = new RoomOptions
        {
            MaxPlayers = 2,
            IsOpen = true,
            IsVisible = true
        };

        PhotonNetwork.CreateRoom(roomName, roomOptions);
    }

    /// <summary>
    /// Oda listesinde bir satırdaki 'Katıl' butonuna basıldığında çağrılır.
    /// </summary>
    /// <param name="roomName">Katılınacak odanın adı</param>
    public void JoinRoomFromList(string roomName)
    {
        if (!PhotonNetwork.IsConnectedAndReady)
        {
            return;
        }

        ClearStatus();
        SyncPlayerNickName();
        PhotonNetwork.JoinRoom(roomName);
    }

    /// <summary>
    /// Oda Lideri (Master Client) 'Oyunu Başlat' butonuna bastığında çağrılır.
    /// Odayı yeni girişlere kapatır ve oyun sahnesini senkronize yükler.
    /// </summary>
    public void OnStartGameClicked()
    {
        if (!PhotonNetwork.IsMasterClient)
        {
            return;
        }

        if (PhotonNetwork.CurrentRoom == null || PhotonNetwork.CurrentRoom.PlayerCount != 2)
        {
            return;
        }

        ClearStatus();

        // Oyun başladığı için odayı dışarıdan katılmalara kapat ve listeden gizle
        PhotonNetwork.CurrentRoom.IsOpen = false;
        PhotonNetwork.CurrentRoom.IsVisible = false;

        // Build Settings'de "Game" sahnesi varsa onu, yoksa "MedievelScene" sahnesini yükle
        string sceneToLoad = Application.CanStreamedLevelBeLoaded("Game") ? "Game" : "MedievelScene";

        // AutomaticallySyncScene = true olduğu için tüm oyuncular bu sahneye senkron geçer
        PhotonNetwork.LoadLevel(sceneToLoad);
    }

    /// <summary>
    /// Lobiden ana menüye dönmek için 'Geri' butonuna tıklandığında çağrılır.
    /// </summary>
    public void OnBackClicked()
    {
        ClearStatus();

        if (PhotonNetwork.InLobby)
        {
            PhotonNetwork.LeaveLobby();
        }
        else if (PhotonNetwork.IsConnected)
        {
            PhotonNetwork.Disconnect();
        }
        else
        {
            ShowPanel(mainPanel);
        }
    }

    /// <summary>
    /// Odadayken lobiye dönmek için 'Ayrıl' butonuna tıklandığında çağrılır.
    /// </summary>
    public void OnLeaveRoomClicked()
    {
        ClearStatus();

        if (PhotonNetwork.InRoom)
        {
            PhotonNetwork.LeaveRoom();
        }
    }

    #endregion

    #region Photon PUN Callback Metodları

    /// <summary>
    /// Photon Master Sunucusuna (Cloud) başarıyla bağlanıldığında ve işlemler için hazır olunduğunda tetiklenir.
    /// Not: Bir odadan çıkıldığında (LeaveRoom) da tekrar Master sunucusuna dönüldüğü için çağrılır.
    /// </summary>
    public override void OnConnectedToMaster()
    {
        ClearStatus();
        PhotonNetwork.JoinLobby();
    }

    /// <summary>
    /// Oyuncu varsayılan Photon lobisine (TypedLobby.Default) başarıyla katıldığında tetiklenir.
    /// </summary>
    public override void OnJoinedLobby()
    {
        ClearStatus();
        ShowPanel(lobbyPanel);

        // Eski oda önbelleğini sıfırla ve UI listesini temizle
        cachedRoomList.Clear();
        ClearRoomListUI();

        if (noRoomsText != null)
        {
            noRoomsText.text = "No active rooms found. Create a new room!";
            noRoomsText.gameObject.SetActive(true);
        }
    }

    /// <summary>
    /// Lobiden çıkış tamamlandığında tetiklenir (PhotonNetwork.LeaveLobby çağrısı sonrası).
    /// </summary>
    public override void OnLeftLobby()
    {
        ClearStatus();
        cachedRoomList.Clear();
        ClearRoomListUI();
        ShowPanel(mainPanel);
    }

    /// <summary>
    /// Lobideyken oda listesinde bir değişiklik olduğunda (yeni oda açılması, oda silinmesi,
    /// oyuncu sayısı değişimi vb.) Photon tarafından periyodik olarak tetiklenir.
    /// </summary>
    /// <param name="roomList">Değişikliğe uğrayan odaların listesi (Tüm odalar değil, sadece güncellenenler gelir)</param>
    public override void OnRoomListUpdate(List<RoomInfo> roomList)
    {
        // 1. Önbelleği (Dictionary) gelen bilgilere göre güncelle
        foreach (RoomInfo room in roomList)
        {
            // Eğer oda silinmişse, kapatılmışsa, gizlenmişse veya 2 kişilik oda dolmuşsa sözlükten kaldır
            if (room.RemovedFromList || !room.IsOpen || !room.IsVisible || room.PlayerCount >= room.MaxPlayers)
            {
                if (cachedRoomList.ContainsKey(room.Name))
                {
                    cachedRoomList.Remove(room.Name);
                }
            }
            else
            {
                // Geçerli ve müsait odayı sözlüğe ekle veya güncelle
                cachedRoomList[room.Name] = room;
            }
        }

        // 2. Güncel sözlük verisine göre UI listesini yeniden oluştur
        UpdateRoomListView();
    }

    /// <summary>
    /// Oyuncu bir odaya başarıyla katıldığında (kendisi oluşturduğunda veya var olan odaya girdiğinde) tetiklenir.
    /// </summary>
    public override void OnJoinedRoom()
    {
        ClearStatus();
        ShowPanel(roomPanel);

        if (roomNameInput != null)
        {
            roomNameInput.text = string.Empty;
        }

        UpdateRoomUI();
        UpdateStartGameButton();
    }

    /// <summary>
    /// Biz zaten odadayken başka bir oyuncu odaya katıldığında tetiklenir.
    /// </summary>
    /// <param name="newPlayer">Odaya yeni giren oyuncu</param>
    public override void OnPlayerEnteredRoom(Player newPlayer)
    {
        UpdateRoomUI();
        UpdateStartGameButton();
    }

    /// <summary>
    /// Odadaki diğer oyunculardan biri odadan ayrıldığında tetiklenir.
    /// </summary>
    /// <param name="otherPlayer">Odadan çıkan oyuncu</param>
    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        UpdateRoomUI();
        UpdateStartGameButton();
    }

    /// <summary>
    /// Mevcut oda lideri (Master Client) odadan çıktığında veya liderlik el değiştirdiğinde tetiklenir.
    /// </summary>
    /// <param name="newMasterClient">Yeni oda lideri olan oyuncu</param>
    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        UpdateRoomUI();
        UpdateStartGameButton();
    }

    /// <summary>
    /// Oyuncu mevcut odadan başarıyla ayrıldığında (PhotonNetwork.LeaveRoom sonrası) tetiklenir.
    /// </summary>
    public override void OnLeftRoom()
    {
        ClearStatus();
        ShowPanel(lobbyPanel);
        ClearRoomListUI();
        UpdateRoomListView();
    }

    /// <summary>
    /// Oda oluşturma işlemi başarısız olduğunda (Örn: Aynı isimde oda zaten varsa) tetiklenir.
    /// </summary>
    public override void OnCreateRoomFailed(short returnCode, string message)
    {
        SetErrorStatus($"Create Room Failed: {message} ({returnCode})");
    }

    /// <summary>
    /// Belirtilen odaya katılma işlemi başarısız olduğunda (Örn: Oda az önce dolduysa veya kapandıysa) tetiklenir.
    /// </summary>
    public override void OnJoinRoomFailed(short returnCode, string message)
    {
        SetErrorStatus($"Join Room Failed: {message} ({returnCode})");
    }

    /// <summary>
    /// İnternet bağlantısı koptuğunda veya sunucu ile iletişim kesildiğinde tetiklenir.
    /// </summary>
    public override void OnDisconnected(DisconnectCause cause)
    {
        if (cause != DisconnectCause.DisconnectByClientLogic && cause != DisconnectCause.None)
        {
            SetErrorStatus($"Disconnected: {cause}");
        }
        else
        {
            ClearStatus();
        }

        cachedRoomList.Clear();
        ClearRoomListUI();
        ShowPanel(mainPanel);
    }

    #endregion

    #region Yardımcı Metotlar (Helpers)

    /// <summary>
    /// cachedRoomList içerisindeki geçerli odaları okuyup ekrandaki ScrollView içerisine satır olarak basar.
    /// </summary>
    private void UpdateRoomListView()
    {
        ClearRoomListUI();

        bool hasRooms = cachedRoomList.Count > 0;

        if (noRoomsText != null)
        {
            noRoomsText.text = "No active rooms found. Create a new room!";
            noRoomsText.gameObject.SetActive(!hasRooms);
        }

        if (!hasRooms || roomListContent == null || roomListItemPrefab == null)
        {
            return;
        }

        foreach (KeyValuePair<string, RoomInfo> entry in cachedRoomList)
        {
            RoomInfo info = entry.Value;

            GameObject itemGO = Instantiate(roomListItemPrefab, roomListContent);
            RoomListItem item = itemGO.GetComponent<RoomListItem>();

            if (item != null)
            {
                item.Setup(info.Name, info.PlayerCount, info.MaxPlayers, JoinRoomFromList);
            }
        }
    }

    /// <summary>
    /// Oda listesi alanındaki mevcut tüm satır GameObject'lerini temizler.
    /// </summary>
    private void ClearRoomListUI()
    {
        if (roomListContent == null) return;

        foreach (Transform child in roomListContent)
        {
            Destroy(child.gameObject);
        }
    }

    /// <summary>
    /// Oda panelindeki oda adı ve oyuncu isim slotlarını (Player 1 / Player 2) günceller.
    /// </summary>
    private void UpdateRoomUI()
    {
        if (PhotonNetwork.CurrentRoom == null) return;

        // Oda adını göster
        if (roomNameText != null)
        {
            roomNameText.text = $"Room: {PhotonNetwork.CurrentRoom.Name}";
        }

        // Oyuncu listesini al
        Player[] players = PhotonNetwork.PlayerList;

        // 1. Oyuncu (Slot 1)
        if (player1Text != null)
        {
            if (players.Length > 0 && players[0] != null)
            {
                string tag = players[0].IsMasterClient ? " (Host)" : "";
                player1Text.text = $"Player 1: {players[0].NickName}{tag}";
            }
            else
            {
                player1Text.text = "Player 1: Empty";
            }
        }

        // 2. Oyuncu (Slot 2)
        if (player2Text != null)
        {
            if (players.Length > 1 && players[1] != null)
            {
                string tag = players[1].IsMasterClient ? " (Host)" : "";
                player2Text.text = $"Player 2: {players[1].NickName}{tag}";
            }
            else
            {
                player2Text.text = "Player 2: Waiting for player...";
            }
        }
    }

    /// <summary>
    /// Oyunu Başlat butonunun görünürlük ve tıklanabilirlik durumunu günceller.
    /// - Yalnızca Master Client (Oda Lideri) olan oyuncuda görünür.
    /// - Yalnızca odada tam 2 oyuncu varken tıklanabilir (aktif) hale gelir.
    /// </summary>
    private void UpdateStartGameButton()
    {
        if (startGameButton == null) return;

        bool isMaster = PhotonNetwork.IsMasterClient;
        bool isFull = PhotonNetwork.CurrentRoom != null && PhotonNetwork.CurrentRoom.PlayerCount == 2;

        // Sadece oda liderinde göster
        startGameButton.gameObject.SetActive(isMaster);

        // 2 oyuncu olunca tıklanabilir yap
        startGameButton.interactable = isMaster && isFull;
    }

    #endregion
}
