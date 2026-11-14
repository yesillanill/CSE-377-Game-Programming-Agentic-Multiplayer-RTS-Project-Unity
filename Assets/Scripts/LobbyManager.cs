using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RTS.Core;
using RTS.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Unity 6 ve Photon PUN 2 ile çalışan, ana menü lobi sistemini yöneten ana sınıftır.
/// Ana panel, lobi oda listesi ve oda bekleme paneli arasındaki tüm geçişleri,
/// oda oluşturma (oyun modu seçimi dahil), listeleme ve oyunu senkronize başlatma akışlarını kontrol eder.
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

    [Tooltip("Oda ekranında seçilen oyun modunu gösteren metin (Örn: Mode: Sci-Fi)")]
    [SerializeField] private TMP_Text roomModeText;

    [Tooltip("1. Oyuncunun (Oda Lideri) adını gösteren metin")]
    [SerializeField] private TMP_Text player1Text;

    [Tooltip("2. Oyuncunun adını veya bekleme durumunu gösteren metin")]
    [SerializeField] private TMP_Text player2Text;

    [Tooltip("Listede aktif oda bulunmadığında gösterilen bilgi metni")]
    [SerializeField] private TMP_Text noRoomsText;

    [Header("Girdi Alanları ve Mod Seçimi")]
    [Tooltip("Oyuncunun adını girdiği input alanı")]
    [SerializeField] private TMP_InputField playerNameInput;

    [Tooltip("Oluşturulacak odanın adının girildiği input alanı")]
    [SerializeField] private TMP_InputField roomNameInput;

    [Tooltip("Oda kurulurken seçilecek oyun modu açılır listesi (Medieval / Sci-Fi)")]
    [SerializeField] private TMP_Dropdown modeDropdown;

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

    private readonly List<GameMode> dropdownModes = new List<GameMode>();

    public TMP_Dropdown ModeDropdown => modeDropdown;
    public TMP_Text RoomModeText => roomModeText;

    #region Unity Yaşam Döngüsü (Lifecycle)

    private void Awake()
    {
        // Master Client sahne yüklediğinde (PhotonNetwork.LoadLevel),
        // odadaki tüm istemcilerin (client) aynı sahneyi otomatik yüklemesini sağlar.
        PhotonNetwork.AutomaticallySyncScene = true;
        AutoBindModeUIReferences();
    }

    private void Start()
    {
        AutoBindModeUIReferences();
        PopulateModeDropdown();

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

    #region Oyun Modu (Medieval / Sci-Fi) Seçim Yardımcıları

    public void ConfigureModeReferences(TMP_Dropdown dropdown, TMP_Text roomModeTxt)
    {
        modeDropdown = dropdown;
        roomModeText = roomModeTxt;
        PopulateModeDropdown();
    }

    private void AutoBindModeUIReferences()
    {
        if (modeDropdown == null && lobbyPanel != null)
        {
            Transform found = FindDeepChild(lobbyPanel.transform, "ModeDropdown");
            if (found != null)
            {
                modeDropdown = found.GetComponent<TMP_Dropdown>();
            }
        }

        if (roomPanel != null)
        {
            // Stil aracı mod metnini "ModeBadge" rozetinin içine taşır; kurulum aracı tekrar çalıştırıldığında
            // panelin köküne ikinci bir "RoomModeText" eklenmiş olabilir. Görünen rozet metnini kullan,
            // kopyaları gizle (aksi halde kopya oda adının üstüne biner ve rozet hep varsayılan modu gösterir).
            TMP_Text badgeText = null;
            List<TMP_Text> candidates = new List<TMP_Text>();
            foreach (TMP_Text t in roomPanel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t == null || t.name != "RoomModeText") continue;
                candidates.Add(t);
                if (badgeText == null && t.transform.parent != null && t.transform.parent.name == "ModeBadge")
                {
                    badgeText = t;
                }
            }

            if (badgeText != null)
            {
                roomModeText = badgeText;
            }
            else if (roomModeText == null && candidates.Count > 0)
            {
                roomModeText = candidates[0];
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i] != roomModeText)
                {
                    candidates[i].gameObject.SetActive(false);
                }
            }
        }
    }

    public void PopulateModeDropdown()
    {
        dropdownModes.Clear();
        IReadOnlyList<GameModeData> modes = GameModeRegistry.GetAll();
        List<string> optionLabels = new List<string>();
        int defaultIndex = 0;

        for (int i = 0; i < modes.Count; i++)
        {
            GameModeData data = modes[i];
            if (data == null) continue;

            if (data.mode == GameMode.Medieval)
            {
                defaultIndex = dropdownModes.Count;
            }

            dropdownModes.Add(data.mode);
            string label = !string.IsNullOrWhiteSpace(data.displayName) ? data.displayName : data.mode.ToString();
            optionLabels.Add(label);
        }

        if (dropdownModes.Count == 0)
        {
            dropdownModes.Add(GameMode.Medieval);
            dropdownModes.Add(GameMode.SciFi);
            optionLabels.Add("Medieval");
            optionLabels.Add("Sci-Fi");
            defaultIndex = 0;
        }

        if (modeDropdown != null)
        {
            modeDropdown.ClearOptions();
            modeDropdown.AddOptions(optionLabels);
            modeDropdown.SetValueWithoutNotify(defaultIndex);
            modeDropdown.RefreshShownValue();
        }
    }

    public GameMode GetSelectedGameMode()
    {
        if (dropdownModes.Count == 0)
        {
            PopulateModeDropdown();
        }

        if (modeDropdown != null)
        {
            int idx = modeDropdown.value;
            if (idx >= 0 && idx < dropdownModes.Count)
            {
                return dropdownModes[idx];
            }
        }

        return GameMode.Medieval;
    }

    /// <summary>
    /// Seçilen oyun modunu CustomRoomProperties["mode"] ve CustomRoomPropertiesForLobby içine yazarak
    /// 2 kişilik Photon RoomOptions nesnesi üretir.
    /// </summary>
    public static RoomOptions BuildRoomOptions(GameMode selectedMode, byte maxPlayers = 2)
    {
        string modePropertyValue = GameModeRegistry.ToPropertyValue(selectedMode);
        Hashtable customProps = new Hashtable
        {
            { GameModeRegistry.RoomModePropertyKey, modePropertyValue }
        };

        return new RoomOptions
        {
            MaxPlayers = maxPlayers,
            IsOpen = true,
            IsVisible = true,
            CustomRoomProperties = customProps,
            CustomRoomPropertiesForLobby = new[] { GameModeRegistry.RoomModePropertyKey }
        };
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
    /// Seçilen oyun moduyla (Medieval / Sci-Fi) 2 kişilik yeni bir RTS oda oturumu başlatır.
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

        GameMode selectedMode = GetSelectedGameMode();
        RoomOptions roomOptions = BuildRoomOptions(selectedMode, 2);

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

    public override void OnConnectedToMaster()
    {
        ClearStatus();
        PhotonNetwork.JoinLobby();
    }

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

    public override void OnLeftLobby()
    {
        ClearStatus();
        cachedRoomList.Clear();
        ClearRoomListUI();
        ShowPanel(mainPanel);
    }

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

    public override void OnPlayerEnteredRoom(Player newPlayer)
    {
        UpdateRoomUI();
        UpdateStartGameButton();
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        UpdateRoomUI();
        UpdateStartGameButton();
    }

    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        UpdateRoomUI();
        UpdateStartGameButton();
    }

    public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
    {
        if (propertiesThatChanged != null && propertiesThatChanged.ContainsKey(GameModeRegistry.RoomModePropertyKey))
        {
            UpdateRoomUI();
        }
    }

    public override void OnLeftRoom()
    {
        ClearStatus();
        ShowPanel(lobbyPanel);
        ClearRoomListUI();
        UpdateRoomListView();
    }

    public override void OnCreateRoomFailed(short returnCode, string message)
    {
        SetErrorStatus($"Create Room Failed: {message} ({returnCode})");
    }

    public override void OnJoinRoomFailed(short returnCode, string message)
    {
        SetErrorStatus($"Join Room Failed: {message} ({returnCode})");
    }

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
    /// RoomInfo.CustomProperties["mode"] anahtarını okuyarak her satırda odanın oyun modunu gösterir.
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
                string modeDisplayName = GameModeRegistry.GetDisplayNameFromRoomProperties(info.CustomProperties, GameMode.Medieval);
                item.Setup(info.Name, info.PlayerCount, info.MaxPlayers, JoinRoomFromList, modeDisplayName);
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
    /// Oda panelindeki oda adı, oyun modu (RoomModeText) ve oyuncu isim slotlarını (Player 1 / Player 2) günceller.
    /// </summary>
    private void UpdateRoomUI()
    {
        if (PhotonNetwork.CurrentRoom == null) return;

        // Oda adını göster (üstündeki "GAME ROOM" etiketi bağlamı verdiği için ön ek kullanılmaz)
        if (roomNameText != null)
        {
            roomNameText.text = $"<noparse>{PhotonNetwork.CurrentRoom.Name}</noparse>";
        }

        // Seçilen oyun modunu göster ("mode" yoksa varsayılan Medieval)
        if (roomModeText != null)
        {
            string modeDisplayName = GameModeRegistry.GetDisplayNameFromRoomProperties(
                PhotonNetwork.CurrentRoom.CustomProperties,
                GameMode.Medieval);
            roomModeText.text = $"Mode: {modeDisplayName}";
        }

        // Oyuncu listesini al
        Player[] players = PhotonNetwork.PlayerList;

        // 1. ve 2. Oyuncu slotları
        if (player1Text != null)
        {
            player1Text.text = FormatPlayerSlot(1, players.Length > 0 ? players[0] : null, "Empty");
        }

        if (player2Text != null)
        {
            player2Text.text = FormatPlayerSlot(2, players.Length > 1 ? players[1] : null, "Waiting for player...");
        }
    }

    /// <summary>
    /// Oyuncu slotu için iki satırlı zengin metin üretir: üstte soluk "PLAYER N" etiketi,
    /// altta oyuncu adı ve HOST / YOU rozetleri.
    /// </summary>
    private static string FormatPlayerSlot(int slotIndex, Player player, string emptyLabel)
    {
        string muted = ColorUtility.ToHtmlStringRGB(UITheme.TextMuted);
        string header = $"<size=65%><b><color=#{muted}>PLAYER {slotIndex}</color></b></size>";

        if (player == null)
        {
            return $"{header}\n<i><color=#{muted}>{emptyLabel}</color></i>";
        }

        string badges = string.Empty;
        if (player.IsMasterClient)
        {
            badges += $"   <size=65%><b><color=#{ColorUtility.ToHtmlStringRGB(UITheme.Gold)}>HOST</color></b></size>";
        }
        if (player.IsLocal)
        {
            badges += $"   <size=65%><b><color=#{ColorUtility.ToHtmlStringRGB(UITheme.TextSecondary)}>YOU</color></b></size>";
        }

        return $"{header}\n<b><noparse>{player.NickName}</noparse></b>{badges}";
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

    private static Transform FindDeepChild(Transform parent, string targetName)
    {
        if (parent == null) return null;
        if (parent.name == targetName) return parent;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform found = FindDeepChild(parent.GetChild(i), targetName);
            if (found != null) return found;
        }
        return null;
    }

    #endregion
}
