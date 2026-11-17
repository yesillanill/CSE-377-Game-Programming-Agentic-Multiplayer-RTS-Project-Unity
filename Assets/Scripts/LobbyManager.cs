using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RTS.AI;
using RTS.Core;
using RTS.Localization;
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

    [Header("Oda Kodu ve Gizlilik (boş bırakılırsa isimle otomatik bulunur)")]
    [Tooltip("Oda kurulurken Public / Private seçimi yapılan açılır liste")]
    [SerializeField] private TMP_Dropdown visibilityDropdown;

    [Tooltip("Kodla katılmak için 4 haneli oda kodunun girildiği input alanı")]
    [SerializeField] private TMP_InputField roomCodeInput;

    [Tooltip("Girilen oda koduyla odaya katılan buton")]
    [SerializeField] private Button joinByCodeButton;

    [Tooltip("Oda ekranında odanın kodunu ve Public/Private durumunu gösteren metin")]
    [SerializeField] private TMP_Text roomCodeText;

    [Header("AI Plan Uygulama Ayarı (Bekleme Odası)")]
    [Tooltip("RoomPanel'deki 'AI planlarını uygulamaya izin ver' toggle'ı (Tools/RTS/Setup AI Plan Approval kurar)")]
    [SerializeField] private Toggle aiExecToggle;
    [SerializeField] private TMP_Text aiExecLabel;
    [SerializeField] private TMP_Text aiExecHint;

    [Header("AI'a Karşı Oyna (VsAI; boş bırakılırsa isimle otomatik bulunur)")]
    [Tooltip("VsAI alanındaki mod açılır listesi (Medieval / Sci-Fi)")]
    [SerializeField] private TMP_Dropdown vsAiModeDropdown;
    [SerializeField] private Button vsAiStartButton;

    /// <summary>
    /// AI servis durumu satırı ("AI hazır (GPU)", "AI başlatılamadı - log: ...", "bot basit modda" uyarısı). Ayrı bir açıklama
    /// satırı yoktur: lobinin mevcut StatusText'inde, gösterilen bir hata yokken görünür.
    /// </summary>
    private string aiStatusLine;
    private Color aiStatusColor = Color.white;

    /// <summary>VsAI başlatılıyor: Photon bağlantısı kesilip offline oda kurulana kadar seçilen mod burada tutulur.</summary>
    private GameMode? vsAiPendingMode;

    /// <summary>
    /// Master Client'ın yetkili "aiExec" değeri (yalnızca bu istemci odanın sahibiyken dolu). Photon oda özelliklerini
    /// sunucu tarafında oyuncuya göre kısıtlamaz: herhangi bir istemci SetCustomProperties ile "aiExec" yazabilir.
    /// Bu yüzden sahip, kendi yazmadığı her değişikliği bu değere geri çeker (bkz. EnforceHostAiExecValue).
    /// </summary>
    private bool? hostAiExecValue;

    /// <summary>
    /// Oyuncu "Oyna" ile oyun başlatma (lobi) ekranına geçti ve "Geri" ile çıkmadı. Bağlantı kurulamazsa / koparsa
    /// lobi ekranı açık kalır: AI'a karşı oyun çevrimdışı da oynanır, oyuncuya karşı oyun (oda kur / katıl) kapanır.
    /// </summary>
    private bool lobbyScreenRequested;

    /// <summary>Lobi bağlantı durumu satırı (İngilizce anahtar; null = çevrimiçi lobideyiz).</summary>
    private string connectionStatusLine;
    private bool connectionStatusIsWarning;

    private const string ConnectingMessage = "Connecting to the server...";
    private const string OfflineLobbyMessage = "Offline: online play is unavailable. You can still play against the AI.";
    private const string PvpRequiresConnectionMessage = "Playing against another player requires a connection to the server.";

    /// <summary>Oyuncuya karşı oyun (oda kur / katıl / listele) yalnızca çevrimiçi lobide açıktır.</summary>
    private static bool IsInOnlineLobby => PhotonNetwork.InLobby && !PhotonNetwork.OfflineMode;

    /// <summary>Oda kodunun hane sayısı. Photon oda adı (Room.Name) doğrudan bu koddur.</summary>
    public const int RoomCodeLength = 4;

    /// <summary>Odanın kullanıcıya görünen adı (Photon oda adı oda kodu olduğu için ayrı tutulur).</summary>
    public const string RoomDisplayNamePropertyKey = "rn";

    /// <summary>Odanın private olup olmadığı (oyun başlayınca IsVisible kapandığı için ayrıca saklanır).</summary>
    public const string RoomPrivatePropertyKey = "pv";

    /// <summary>Üretilen kod başka bir odada kullanılıyorsa yeni kodla en fazla bu kadar deneme yapılır.</summary>
    private const int MaxCreateAttempts = 10;

    private const int VisibilityPublicIndex = 0;
    private const int VisibilityPrivateIndex = 1;

    /// <summary>Kod çakışmasında yeniden denemek için bekleyen oda oluşturma isteği.</summary>
    private sealed class PendingRoomCreation
    {
        public string CustomName;
        public GameMode Mode;
        public bool IsPrivate;
        public int Attempts;
    }

    private PendingRoomCreation pendingCreation;

    /// <summary>Son katılma denemesindeki oda kodu (hata mesajında göstermek için).</summary>
    private string lastJoinAttemptCode;

    /// <summary>
    /// Photon'dan parça parça gelen oda listesi güncellemelerini hafızada tutan sözlük (Cache).
    /// Key: Oda Adı, Value: RoomInfo nesnesi
    /// </summary>
    private readonly Dictionary<string, RoomInfo> cachedRoomList = new Dictionary<string, RoomInfo>();

    private readonly List<GameMode> dropdownModes = new List<GameMode>();

    public TMP_Dropdown ModeDropdown => modeDropdown;
    public TMP_Text RoomModeText => roomModeText;

    #region Unity Yaşam Döngüsü (Lifecycle)

    /// <summary>Ekranda gösterilen son durum / hata mesajının İngilizce hali (dil değişince yeniden çevrilir).</summary>
    private string lastStatusMessage;

    public override void OnEnable()
    {
        base.OnEnable();
        Loc.LanguageChanged -= HandleLanguageChanged;
        Loc.LanguageChanged += HandleLanguageChanged;
        RTS.Networking.NetworkMonitor.EnsureInstance();
        RTS.Networking.NetworkMonitor.InternetChanged -= HandleInternetChanged;
        RTS.Networking.NetworkMonitor.InternetChanged += HandleInternetChanged;
    }

    public override void OnDisable()
    {
        Loc.LanguageChanged -= HandleLanguageChanged;
        RTS.Networking.NetworkMonitor.InternetChanged -= HandleInternetChanged;
        if (AiServiceLauncher.Instance != null) AiServiceLauncher.Instance.StateChanged -= HandleAiServiceState;
        base.OnDisable();
    }

    /// <summary>Dil değiştiğinde kodla yazılan lobi / oda metinlerini etkin dilde yeniden yazar.</summary>
    private void HandleLanguageChanged()
    {
        if (statusText != null && !string.IsNullOrEmpty(lastStatusMessage))
        {
            statusText.text = Loc.T(lastStatusMessage);
        }

        if (noRoomsText != null)
        {
            noRoomsText.text = Loc.T(CurrentNoRoomsMessage);
        }

        RefreshVsAiStatus();

        if (PhotonNetwork.InRoom)
        {
            UpdateRoomUI();
        }
    }

    private const string NoRoomsMessage = "No active rooms found. Create a new room!";

    /// <summary>Oda listesi boşken gösterilen metin: çevrimdışıyken oyuncuya karşı oyunun bağlantı gerektirdiği yazar.</summary>
    private static string CurrentNoRoomsMessage => IsInOnlineLobby ? NoRoomsMessage : PvpRequiresConnectionMessage;

    private void Awake()
    {
        // Master Client sahne yüklediğinde (PhotonNetwork.LoadLevel),
        // odadaki tüm istemcilerin (client) aynı sahneyi otomatik yüklemesini sağlar.
        PhotonNetwork.AutomaticallySyncScene = true;
        EnsureRoomAccessUI();
        AutoBindModeUIReferences();
        AutoBindRoomAccessUIReferences();
    }

    private void Start()
    {
        AutoBindModeUIReferences();
        AutoBindRoomAccessUIReferences();
        PopulateModeDropdown();
        PopulateVisibilityDropdown();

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

        if (aiExecToggle != null)
        {
            aiExecToggle.onValueChanged.RemoveListener(OnAiExecToggleChanged);
            aiExecToggle.onValueChanged.AddListener(OnAiExecToggleChanged);
        }

        if (joinByCodeButton != null)
        {
            joinByCodeButton.onClick.RemoveListener(OnJoinByCodeClicked);
            joinByCodeButton.onClick.AddListener(OnJoinByCodeClicked);
        }

        if (vsAiStartButton != null)
        {
            vsAiStartButton.onClick.RemoveListener(OnVsAiStartClicked);
            vsAiStartButton.onClick.AddListener(OnVsAiStartClicked);
        }

        // AI servis durumu (AiServiceLauncher MainMenu'de hazır; yoksa oluşturulur). Çok oyunculu akış bundan bağımsızdır.
        AiServiceLauncher launcher = AiServiceLauncher.EnsureInstance();
        launcher.StateChanged -= HandleAiServiceState;
        launcher.StateChanged += HandleAiServiceState;
        RefreshVsAiStatus();
        RefreshOnlineControls();

        if (roomCodeInput != null)
        {
            roomCodeInput.characterValidation = TMP_InputField.CharacterValidation.Digit;
            roomCodeInput.characterLimit = RoomCodeLength;
            roomCodeInput.onSubmit.RemoveListener(OnRoomCodeSubmitted);
            roomCodeInput.onSubmit.AddListener(OnRoomCodeSubmitted);
        }
    }

    #endregion

    #region Oda Kodu ve Public / Private Yardımcıları

    /// <summary>
    /// Sahne, editör aracıyla (Tools/RTS/Apply UI Theme To Scenes) henüz yeniden temalanmadıysa
    /// Public/Private açılır listesi, kodla katılma satırı ve oda kodu rozeti çalışma zamanında oluşturulur.
    /// </summary>
    private void EnsureRoomAccessUI()
    {
        bool lobbyMissing = lobbyPanel != null &&
            (FindDeepChild(lobbyPanel.transform, MainMenuStyler.VisibilityDropdownName) == null ||
             FindDeepChild(lobbyPanel.transform, MainMenuStyler.JoinCodeGroupName) == null ||
             FindDeepChild(lobbyPanel.transform, MainMenuStyler.VsAiGroupName) == null);
        bool roomMissing = roomPanel != null &&
            (FindDeepChild(roomPanel.transform, MainMenuStyler.RoomCodeTextName) == null ||
             FindDeepChild(roomPanel.transform, MainMenuStyler.ModeBadgeName) != null ||
             FindDeepChild(roomPanel.transform, MainMenuStyler.RoomCodeBadgeName) != null);

        if (!lobbyMissing && !roomMissing) return;

        GameObject anyPanel = lobbyPanel != null ? lobbyPanel : roomPanel;
        Canvas canvas = anyPanel.GetComponentInParent<Canvas>(true);
        Transform canvasRoot = canvas != null ? canvas.rootCanvas.transform : anyPanel.transform.parent;
        MainMenuStyler.ApplyLobbyAndRoomPanels(canvasRoot);
    }

    private void AutoBindRoomAccessUIReferences()
    {
        if (roomPanel != null && aiExecToggle == null)
        {
            Transform t = FindDeepChild(roomPanel.transform, MainMenuStyler.AiExecToggleName);
            if (t != null) aiExecToggle = t.GetComponent<Toggle>();
            Transform l = FindDeepChild(roomPanel.transform, MainMenuStyler.AiExecLabelName);
            if (l != null) aiExecLabel = l.GetComponent<TMP_Text>();
            Transform h = FindDeepChild(roomPanel.transform, MainMenuStyler.AiExecHintName);
            if (h != null) aiExecHint = h.GetComponent<TMP_Text>();
        }

        if (lobbyPanel != null)
        {
            if (visibilityDropdown == null)
            {
                Transform t = FindDeepChild(lobbyPanel.transform, MainMenuStyler.VisibilityDropdownName);
                if (t != null) visibilityDropdown = t.GetComponent<TMP_Dropdown>();
            }

            if (roomCodeInput == null)
            {
                Transform t = FindDeepChild(lobbyPanel.transform, MainMenuStyler.RoomCodeInputName);
                if (t != null) roomCodeInput = t.GetComponent<TMP_InputField>();
            }

            if (joinByCodeButton == null)
            {
                Transform t = FindDeepChild(lobbyPanel.transform, MainMenuStyler.JoinCodeButtonName);
                if (t != null) joinByCodeButton = t.GetComponent<Button>();
            }
        }

        if (roomCodeText == null && roomPanel != null)
        {
            Transform t = FindDeepChild(roomPanel.transform, MainMenuStyler.RoomCodeTextName);
            if (t != null) roomCodeText = t.GetComponent<TMP_Text>();
        }

        if (lobbyPanel != null)
        {
            if (vsAiModeDropdown == null)
            {
                Transform t = FindDeepChild(lobbyPanel.transform, MainMenuStyler.VsAiModeDropdownName);
                if (t != null) vsAiModeDropdown = t.GetComponent<TMP_Dropdown>();
            }
            if (vsAiStartButton == null)
            {
                Transform t = FindDeepChild(lobbyPanel.transform, MainMenuStyler.VsAiStartButtonName);
                if (t != null) vsAiStartButton = t.GetComponent<Button>();
            }
        }
    }

    private void PopulateVisibilityDropdown()
    {
        if (visibilityDropdown == null) return;

        // Seçenekler İngilizce anahtarlarla tutulur, etkin dilde gösterilir (dil değişince anında yenilenir)
        LocalizedDropdown.SetOptions(visibilityDropdown, MainMenuStyler.VisibilityOptionKeys, VisibilityPublicIndex);
    }

    /// <summary>Oda kurulumunda "Private" seçili mi? (Açılır liste yoksa oda Public kurulur.)</summary>
    public bool IsPrivateSelected()
    {
        return visibilityDropdown != null && visibilityDropdown.value == VisibilityPrivateIndex;
    }

    /// <summary>0000-9999 aralığında 4 haneli rastgele oda kodu üretir.</summary>
    public static string GenerateRoomCode()
    {
        int max = 1;
        for (int i = 0; i < RoomCodeLength; i++) max *= 10;
        return UnityEngine.Random.Range(0, max).ToString("D" + RoomCodeLength);
    }

    /// <summary>Girilen metinden boşluk ve '#' karakterlerini temizler (Örn: " #4821 " → "4821").</summary>
    public static string NormalizeRoomCode(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return input.Replace(" ", string.Empty).Replace("#", string.Empty).Trim();
    }

    /// <summary>Kodun tam olarak 4 adet 0-9 rakamından oluşup oluşmadığını kontrol eder.</summary>
    public static bool IsValidRoomCode(string code)
    {
        if (code == null || code.Length != RoomCodeLength) return false;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] < '0' || code[i] > '9') return false;
        }
        return true;
    }

    /// <summary>Oda özelliklerinden görünen oda adını okur; yoksa (eski odalar) Photon oda adını döndürür.</summary>
    public static string GetRoomDisplayName(Hashtable customProperties, string fallback)
    {
        if (customProperties != null &&
            customProperties.TryGetValue(RoomDisplayNamePropertyKey, out object raw) &&
            raw is string name && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }
        return fallback;
    }

    private static bool IsRoomPrivate(Room room)
    {
        if (room == null) return false;
        if (room.CustomProperties != null &&
            room.CustomProperties.TryGetValue(RoomPrivatePropertyKey, out object raw) &&
            raw is bool isPrivate)
        {
            return isPrivate;
        }
        return !room.IsVisible;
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
            // Stil aracı mod metnini oda kartına ("RoomCard", oda adının altı; eski sürümlerde "ModeBadge" rozeti) taşır;
            // kurulum aracı tekrar çalıştırıldığında panelin köküne ikinci bir "RoomModeText" eklenmiş olabilir.
            // Stillendirilmiş metni kullan, kopyaları gizle (aksi halde kopya oda adının üstüne biner).
            TMP_Text badgeText = null;
            List<TMP_Text> candidates = new List<TMP_Text>();
            foreach (TMP_Text t in roomPanel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t == null || t.name != MainMenuStyler.RoomModeTextName) continue;
                candidates.Add(t);
                Transform parent = t.transform.parent;
                if (badgeText == null && parent != null &&
                    (parent.name == "RoomCard" || parent.name == MainMenuStyler.ModeBadgeName))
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
            // Mod adları (Medieval / Sci-Fi) İngilizce anahtar olarak tutulur ve etkin dilde gösterilir
            LocalizedDropdown.SetOptions(modeDropdown, optionLabels, defaultIndex);
        }

        // VsAI alanı aynı listeyi (GameModeRegistry) ve aynı sırayı kullanır
        if (vsAiModeDropdown != null)
        {
            LocalizedDropdown.SetOptions(vsAiModeDropdown, optionLabels, defaultIndex);
        }
    }

    /// <summary>VsAI alanında seçilen oyun modu.</summary>
    public GameMode GetSelectedVsAiMode()
    {
        if (dropdownModes.Count == 0) PopulateModeDropdown();
        if (vsAiModeDropdown != null && vsAiModeDropdown.value >= 0 && vsAiModeDropdown.value < dropdownModes.Count)
            return dropdownModes[vsAiModeDropdown.value];
        return GameMode.Medieval;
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
    /// Private odalar IsVisible = false ile kurulur: lobi listesinde görünmez, sadece oda koduyla katılınabilir.
    /// </summary>
    /// <summary>
    /// Bağlantısı kopan oyuncunun odada yeri tutulan süre (ms). Yerel geri sayım (10 sn) sunucu kopmayı fark etmeden
    /// başlar; sunucu tarafındaki süre bundan uzun tutulur ki geri sayım bitmeden dönen oyuncu odaya yeniden katılabilsin.
    /// </summary>
    public const int PlayerReconnectTtlMs = 20000;

    public static RoomOptions BuildRoomOptions(GameMode selectedMode, byte maxPlayers = 2, bool isPrivate = false, string displayName = null)
    {
        string modePropertyValue = GameModeRegistry.ToPropertyValue(selectedMode);
        Hashtable customProps = new Hashtable
        {
            { GameModeRegistry.RoomModePropertyKey, modePropertyValue },
            { RoomPrivatePropertyKey, isPrivate },
            // AI plan uygulama varsayılan KAPALI; yalnızca Master Client bekleme odasında açabilir
            { AiRoomSettings.ExecPropertyKey, false }
        };

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            customProps[RoomDisplayNamePropertyKey] = displayName.Trim();
        }

        return new RoomOptions
        {
            MaxPlayers = maxPlayers,
            IsOpen = true,
            IsVisible = !isPrivate,
            // Oyun sırasında internet kesilirse oyuncu odadan hemen atılmaz, "inactive" olur ve bu süre içinde
            // ReconnectAndRejoin ile maça döner (ConnectionLossHandler: 10 sn geri sayım). Nesneler (birim/bina)
            // kopma anında silinmez; geri dönüşte önbellekten tekrar oluşturulmaz (PhotonNetwork yerel yaması).
            PlayerTtl = PlayerReconnectTtlMs,
            CleanupCacheOnLeave = false,
            CustomRoomProperties = customProps,
            // "aiExec" lobi listesinde de görünsün (RoomListItem'daki "AI uygulama: Açık/Kapalı" göstergesi)
            CustomRoomPropertiesForLobby = new[] { GameModeRegistry.RoomModePropertyKey, RoomDisplayNamePropertyKey, AiRoomSettings.ExecPropertyKey }
        };
    }

    /// <summary>
    /// VsAI offline odasının özellikleri: mode = seçilen mod, aiExec = true (sabit, değiştirilemez), matchType = "VsAI".
    /// </summary>
    public static RoomOptions BuildVsAiRoomOptions(GameMode selectedMode)
    {
        return new RoomOptions
        {
            MaxPlayers = 1,
            IsOpen = false,
            IsVisible = false,
            CustomRoomProperties = new Hashtable
            {
                { GameModeRegistry.RoomModePropertyKey, GameModeRegistry.ToPropertyValue(selectedMode) },
                { AiRoomSettings.ExecPropertyKey, true },
                { TeamContext.MatchTypePropertyKey, TeamContext.MatchTypeVsAI },
            }
        };
    }

    #endregion

    #region AI'a Karşı Oyna (VsAI)

    private void HandleAiServiceState(AiServiceState _)
    {
        RefreshVsAiStatus();
    }

    /// <summary>
    /// Lobi AI durum göstergesi ve "Başlat" butonu:
    ///  Starting → "Preparing AI...", buton pasif | Ready → "AI ready (GPU/CPU)" | Degraded → "AI partially ready"
    ///  Failed → "AI could not start - log: ..." (buton açık; bot basit modda oynar uyarısı). Laya yükleniyorken buton pasif.
    /// </summary>
    private void RefreshVsAiStatus()
    {
        AiServiceLauncher s = AiServiceLauncher.Instance;
        AiServiceState state = s != null ? s.State : AiServiceState.Starting;
        string status;
        Color color;
        bool canStart;
        bool simpleModeWarning = false;
        switch (state)
        {
            case AiServiceState.Ready:
                // AI hazırken lobide durum yazısı gösterilmez (yalnızca hazırlık / sorun durumları yazılır)
                status = string.Empty;
                color = UITheme.Success;
                canStart = true;
                break;
            case AiServiceState.Degraded:
                status = Loc.T("AI partially ready");
                color = UITheme.Warning;
                canStart = s.LayaStatus != "loading";
                simpleModeWarning = s.LayaStatus != "ready";
                break;
            case AiServiceState.Failed:
                status = Loc.F("AI could not start - log: {0}", s != null ? s.LogPath : "-");
                color = UITheme.Danger;
                canStart = true; // yine başlatılabilir: bot kural katmanıyla (basit mod) oynar
                simpleModeWarning = true;
                break;
            default:
                status = Loc.T("Preparing AI...");
                color = UITheme.TextMuted;
                canStart = false;
                break;
        }

        // Durum + (gerekirse) "bot basit modda" uyarısı lobinin StatusText'inde (ayrı açıklama satırı yok)
        aiStatusLine = simpleModeWarning
            ? $"{status}  ·  {Loc.T("The AI service is not available: the bot will play in simple mode.")}"
            : status;
        aiStatusColor = color;
        ShowAiStatusIfNoError();
        if (vsAiStartButton != null) vsAiStartButton.interactable = canStart && vsAiPendingMode == null;
    }

    /// <summary>
    /// StatusText'te bir hata gösterilmiyorsa bağlantı durumunu (bağlanılıyor / çevrimdışı) ve AI durum satırını gösterir
    /// (hata her zaman önceliklidir).
    /// </summary>
    private void ShowAiStatusIfNoError()
    {
        if (statusText == null || !string.IsNullOrEmpty(lastStatusMessage)) return;
        bool lobbyVisible = lobbyPanel != null && lobbyPanel.activeInHierarchy;

        string line = aiStatusLine ?? string.Empty;
        if (!string.IsNullOrEmpty(connectionStatusLine))
        {
            string connection = Loc.T(connectionStatusLine);
            line = string.IsNullOrEmpty(line) ? connection : $"{connection}  ·  {line}";
        }

        Loc.SetText(statusText, lobbyVisible ? line : string.Empty);
        statusText.color = connectionStatusIsWarning && !string.IsNullOrEmpty(connectionStatusLine) ? UITheme.Warning : aiStatusColor;
    }

    /// <summary>Lobi bağlantı durumu satırını ayarlar (null: çevrimiçi lobideyiz, satır gösterilmez).</summary>
    private void SetConnectionStatus(string message, bool isWarning = false)
    {
        connectionStatusLine = message;
        connectionStatusIsWarning = isWarning;
        ShowAiStatusIfNoError();
    }

    /// <summary>
    /// Oyuncuya karşı oyun kontrolleri (oda kur, kodla katıl, oda adı / mod / gizlilik) yalnızca çevrimiçi lobide etkindir.
    /// AI'a karşı oyun alanı bağlantıdan bağımsızdır (RefreshVsAiStatus yönetir).
    /// </summary>
    private void RefreshOnlineControls()
    {
        bool online = IsInOnlineLobby;
        if (createButton != null) createButton.interactable = online;
        if (joinByCodeButton != null) joinByCodeButton.interactable = online;
        if (roomCodeInput != null) roomCodeInput.interactable = online;
        if (roomNameInput != null) roomNameInput.interactable = online;
        if (modeDropdown != null) modeDropdown.interactable = online;
        if (visibilityDropdown != null) visibilityDropdown.interactable = online;

        if (noRoomsText != null && cachedRoomList.Count == 0)
        {
            noRoomsText.text = Loc.T(CurrentNoRoomsMessage);
            noRoomsText.gameObject.SetActive(true);
        }
    }

    /// <summary>
    /// NetworkMonitor: internet geldi / gitti (anlık). Lobi (veya bekleme odası) ekranındayken:
    ///  - kesildi → Photon bağlantısı kapatılır, lobi hemen çevrimdışı moda geçer (yalnızca AI'a karşı oyun);
    ///  - geldi → sunucuya kendiliğinden yeniden bağlanılır, lobiye girilince oyuncuya karşı oyun açılır.
    /// AI'a karşı oyun başlatılırken (offline oda kurulurken) yok sayılır.
    /// </summary>
    private void HandleInternetChanged(bool online)
    {
        if (!lobbyScreenRequested || vsAiPendingMode != null || PhotonNetwork.OfflineMode) return;

        if (!online)
        {
            pendingCreation = null;
            lastJoinAttemptCode = null;
            ClearStatus();
            ShowOfflineLobby();
            if (PhotonNetwork.IsConnected)
            {
                PhotonNetwork.Disconnect(); // OnDisconnected lobiyi çevrimdışı modda tutar
            }
            return;
        }

        if (!PhotonNetwork.IsConnected)
        {
            ClearStatus();
            if (PhotonNetwork.ConnectUsingSettings())
            {
                SetConnectionStatus(ConnectingMessage);
            }
            else
            {
                ShowOfflineLobby();
            }
        }
    }

    /// <summary>Lobi ekranı bağlantı olmadan açık: AI'a karşı oyun oynanabilir, oyuncuya karşı oyun kapalı.</summary>
    private void ShowOfflineLobby()
    {
        cachedRoomList.Clear();
        ClearRoomListUI();
        ShowPanel(lobbyPanel);
        RefreshOnlineControls();
        SetConnectionStatus(OfflineLobbyMessage, isWarning: true);
    }

    /// <summary>
    /// "AI'a Karşı Oyna > Başlat": Photon bağlantısı varsa kesilir, PhotonNetwork.OfflineMode = true yapılır, offline oda
    /// (mode, aiExec = true, matchType = VsAI) kurulur ve Game sahnesi yüklenir. Maç bitince "Ana Menü" offline modu kapatır
    /// (MatchManager.OnLeftRoom) ve normal lobi akışına dönülür.
    /// </summary>
    public void OnVsAiStartClicked()
    {
        if (vsAiPendingMode != null) return;
        ClearStatus();
        SyncPlayerNickName();
        vsAiPendingMode = GetSelectedVsAiMode();
        if (vsAiStartButton != null) vsAiStartButton.interactable = false;

        AiServiceLauncher s = AiServiceLauncher.Instance;
        if (s != null && !s.LayaUsable)
        {
            Debug.LogWarning("[LobbyManager] VsAI: AI servisi hazır değil; bot basit modda (kural katmanı) oynayacak.");
        }

        if (PhotonNetwork.IsConnected && !PhotonNetwork.OfflineMode)
        {
            // OfflineMode bağlıyken açılamaz: önce bağlantıyı kes, OnDisconnected'ta offline odaya geç
            PhotonNetwork.Disconnect();
            return;
        }
        BeginOfflineVsAiRoom();
    }

    private void BeginOfflineVsAiRoom()
    {
        if (vsAiPendingMode == null) return;
        if (PhotonNetwork.OfflineMode)
        {
            CreateVsAiRoom(); // zaten offline (ör. önceki VsAI'dan dönüş sırasında)
            return;
        }
        // Setter OnConnectedToMaster'ı eşzamanlı tetikler → oda orada kurulur
        PhotonNetwork.OfflineMode = true;
    }

    private void CreateVsAiRoom()
    {
        if (vsAiPendingMode == null || PhotonNetwork.InRoom) return;
        if (!PhotonNetwork.CreateRoom("VsAI_" + UnityEngine.Random.Range(1000, 9999), BuildVsAiRoomOptions(vsAiPendingMode.Value)))
        {
            FailVsAi("Could not start the game against the AI.");
        }
    }

    private void FailVsAi(string message)
    {
        vsAiPendingMode = null;
        if (PhotonNetwork.OfflineMode && !PhotonNetwork.InRoom) PhotonNetwork.OfflineMode = false;
        SetErrorStatus(message);
        RefreshVsAiStatus();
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

        // AI / bağlantı durum satırı yalnızca lobi ekranında görünür: ana menüye (veya odaya) geçince
        // önceki panelden kalan "AI ready (GPU)" yazısı temizlenir, lobiye dönünce geri gelir.
        ShowAiStatusIfNoError();
    }

    /// <summary>
    /// Hata mesajını statusText üzerinde gösterir.
    /// </summary>
    private void SetErrorStatus(string message)
    {
        // Mesaj İngilizce saklanır; ekranda etkin dilde gösterilir ve dil değişince yeniden çevrilir
        lastStatusMessage = message;
        if (statusText != null)
        {
            statusText.text = Loc.T(message);
        }
        Debug.LogWarning($"[LobbyManager] {message}");
    }

    /// <summary>
    /// Alt kısımdaki durum yazısını temizler.
    /// </summary>
    private void ClearStatus()
    {
        lastStatusMessage = null;
        if (statusText != null)
        {
            statusText.text = string.Empty;
        }
        ShowAiStatusIfNoError(); // lobi açıksa AI durum satırı geri gelir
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
    /// Oyun başlatma (lobi) ekranını bağlantıyı beklemeden açar: AI'a karşı oyun çevrimdışı da oynanabilir.
    /// Oyuncuya karşı oyun için arka planda Photon sunucusuna bağlanılır; bağlantı kurulamazsa lobi çevrimdışı kalır.
    /// </summary>
    public void OnPlayClicked()
    {
        ClearStatus();
        SyncPlayerNickName();

        lobbyScreenRequested = true;
        ShowPanel(lobbyPanel);
        RefreshOnlineControls();

        if (IsInOnlineLobby)
        {
            SetConnectionStatus(null);
        }
        else if (PhotonNetwork.IsConnectedAndReady && !PhotonNetwork.OfflineMode)
        {
            // Zaten bağlıysak doğrudan lobiye katıl
            SetConnectionStatus(ConnectingMessage);
            PhotonNetwork.JoinLobby();
        }
        else if (PhotonNetwork.IsConnected && !PhotonNetwork.OfflineMode)
        {
            SetConnectionStatus(ConnectingMessage); // bağlantı zaten kuruluyor → OnJoinedLobby / OnDisconnected
        }
        else if (!RTS.Networking.NetworkMonitor.IsInternetAvailable ||
                 !PhotonNetwork.ConnectUsingSettings())
        {
            // İnternet yok veya bağlantı başlatılamadı: yalnızca AI'a karşı oyun
            ShowOfflineLobby();
        }
        else
        {
            SetConnectionStatus(ConnectingMessage);
        }
    }

    /// <summary>
    /// 'Oda Kur' butonuna basıldığında çağrılır.
    /// Seçilen oyun modu (Medieval / Sci-Fi) ve gizlilikle (Public / Private) 2 kişilik yeni bir oda kurar.
    /// Photon oda adı 4 haneli benzersiz oda kodudur; kullanıcının girdiği ad oda özelliği olarak saklanır.
    /// </summary>
    public void OnCreateRoomClicked()
    {
        if (!IsInOnlineLobby)
        {
            SetErrorStatus(PvpRequiresConnectionMessage);
            return;
        }

        if (!PhotonNetwork.IsConnectedAndReady || pendingCreation != null)
        {
            return;
        }

        ClearStatus();
        SyncPlayerNickName();

        pendingCreation = new PendingRoomCreation
        {
            CustomName = roomNameInput != null ? roomNameInput.text.Trim() : string.Empty,
            Mode = GetSelectedGameMode(),
            IsPrivate = IsPrivateSelected(),
            Attempts = 0
        };

        TryCreatePendingRoom();
    }

    /// <summary>
    /// Bekleyen oda oluşturma isteği için yeni bir kod üretip odayı kurmayı dener.
    /// Kod çakışırsa OnCreateRoomFailed içinden tekrar çağrılır.
    /// </summary>
    private void TryCreatePendingRoom()
    {
        if (pendingCreation == null) return;

        pendingCreation.Attempts++;
        string code = GenerateRoomCode();

        // Oda adı girilmemişse oda koduna göre bir ad ver
        string displayName = string.IsNullOrEmpty(pendingCreation.CustomName)
            ? Loc.F("Room {0}", code)
            : pendingCreation.CustomName;

        RoomOptions roomOptions = BuildRoomOptions(pendingCreation.Mode, 2, pendingCreation.IsPrivate, displayName);

        if (!PhotonNetwork.CreateRoom(code, roomOptions))
        {
            pendingCreation = null;
            SetErrorStatus("Could not create the room. Please try again.");
        }
    }

    /// <summary>
    /// Oda listesinde bir satırdaki 'Katıl' butonuna basıldığında çağrılır.
    /// </summary>
    /// <param name="roomName">Katılınacak odanın Photon adı (oda kodu)</param>
    public void JoinRoomFromList(string roomName)
    {
        if (!PhotonNetwork.IsConnectedAndReady)
        {
            return;
        }

        ClearStatus();
        SyncPlayerNickName();
        lastJoinAttemptCode = roomName;
        PhotonNetwork.JoinRoom(roomName);
    }

    /// <summary>
    /// 'Join' (Kodla Katıl) butonuna basıldığında çağrılır.
    /// Girilen 4 haneli kodla odaya katılır; Public ve Private odaların ikisi de bu yolla bulunabilir.
    /// </summary>
    public void OnJoinByCodeClicked()
    {
        if (!IsInOnlineLobby)
        {
            SetErrorStatus(PvpRequiresConnectionMessage);
            return;
        }

        if (!PhotonNetwork.IsConnectedAndReady)
        {
            return;
        }

        ClearStatus();

        string code = NormalizeRoomCode(roomCodeInput != null ? roomCodeInput.text : string.Empty);
        if (!IsValidRoomCode(code))
        {
            SetErrorStatus($"Room code must be exactly {RoomCodeLength} digits.");
            return;
        }

        SyncPlayerNickName();
        lastJoinAttemptCode = code;

        if (!PhotonNetwork.JoinRoom(code))
        {
            SetErrorStatus("Could not join the room. Please try again.");
        }
    }

    private void OnRoomCodeSubmitted(string _)
    {
        OnJoinByCodeClicked();
    }

    /// <summary>
    /// Oda Lideri (Master Client) 'Oyunu Başlat' butonuna bastığında çağrılır.
    /// Odayı yeni girişlere kapatır ve oyun sahnesini senkronize yükler.
    /// </summary>
    #region AI Plan Uygulama Ayarı (oda özelliği "aiExec")

    /// <summary>
    /// Ayarı yalnızca oda sahibi (Master Client) ve yalnızca oyun başlamadan (oda açıkken) değiştirebilir.
    /// "Başlat"a basılınca OnStartGameClicked odayı kapatır (IsOpen = false) → ayar kilitlenir; oyun sahnesinde
    /// GameBootstrap değeri bir kez okuyup AiRoomSettings.LockForMatch ile sabitler.
    /// </summary>
    public static bool CanEditAiExecSetting()
    {
        return PhotonNetwork.InRoom && PhotonNetwork.IsMasterClient &&
               PhotonNetwork.CurrentRoom != null && PhotonNetwork.CurrentRoom.IsOpen;
    }

    /// <summary>Toggle değişti: yetkili değilse değişiklik geri alınır; yetkiliyse oda özelliği yazılır.</summary>
    private void OnAiExecToggleChanged(bool value)
    {
        if (!CanEditAiExecSetting())
        {
            // Salt okunur: diğer oyuncu veya oyun başlamış → görünen değeri oda özelliğine geri çek
            RefreshAiExecToggle();
            return;
        }

        // Yazan: Master Client. Okuyan: odadaki herkes (OnRoomPropertiesUpdate) ve lobi listesi.
        hostAiExecValue = value;
        PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { AiRoomSettings.ExecPropertyKey, value } });
    }

    /// <summary>
    /// Bu istemci odanın sahibiyse yetkili değeri odadaki güncel değerden alır; değilse yetkiyi bırakır.
    /// Odaya girişte ve sahiplik (Master Client) değiştiğinde çağrılır.
    /// </summary>
    private void SyncHostAiExecAuthority()
    {
        hostAiExecValue = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && PhotonNetwork.IsMasterClient &&
                          PhotonNetwork.CurrentRoom != null
            ? AiRoomSettings.ReadFromRoom(PhotonNetwork.CurrentRoom.CustomProperties)
            : (bool?)null;
    }

    /// <summary>
    /// Sahip tarafında çalışır: "aiExec" sahibin yazdığı değerden farklıysa (katılımcı yazdıysa) değer geri yazılır.
    /// Katılımcının değişikliği böylece hiçbir zaman maça taşınmaz.
    /// </summary>
    private void EnforceHostAiExecValue(Hashtable propertiesThatChanged)
    {
        if (!hostAiExecValue.HasValue || !PhotonNetwork.IsMasterClient || PhotonNetwork.CurrentRoom == null) return;
        if (propertiesThatChanged == null || !propertiesThatChanged.ContainsKey(AiRoomSettings.ExecPropertyKey)) return;
        if (AiRoomSettings.ReadFromRoom(propertiesThatChanged) == hostAiExecValue.Value) return;

        Debug.LogWarning("[LobbyManager] 'aiExec' oda sahibi dışında değiştirildi; sahibin değeri geri yazılıyor.");
        PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { AiRoomSettings.ExecPropertyKey, hostAiExecValue.Value } });
    }

    /// <summary>Toggle'ı oda özelliğine göre (bildirim tetiklemeden) günceller; yetki durumuna göre kilitler.</summary>
    private void RefreshAiExecToggle()
    {
        if (aiExecToggle == null || PhotonNetwork.CurrentRoom == null) return;

        bool enabled = AiRoomSettings.ReadFromRoom(PhotonNetwork.CurrentRoom.CustomProperties);
        bool editable = CanEditAiExecSetting();
        aiExecToggle.SetIsOnWithoutNotify(enabled);
        aiExecToggle.interactable = editable;
        // Salt okunur kopyada kutucuk tıklamayı hiç almaz (yalnızca görüntü)
        if (aiExecToggle.targetGraphic != null) aiExecToggle.targetGraphic.raycastTarget = editable;

        if (aiExecLabel != null) Loc.SetText(aiExecLabel, Loc.T("Allow applying AI plans"));
        if (aiExecHint != null)
        {
            aiExecHint.gameObject.SetActive(!editable);
            Loc.SetText(aiExecHint, Loc.T("Only the room host can change this."));
        }
    }

    #endregion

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

        // AI plan uygulama ayarı: sahne yüklenmeden önce sahibin değeri son kez yazılır. Photon olayları sıralı
        // iletildiği için diğer istemci GameBootstrap'te değeri kilitlerken bu (yetkili) değeri okur.
        if (hostAiExecValue.HasValue)
        {
            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { AiRoomSettings.ExecPropertyKey, hostAiExecValue.Value } });
        }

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
        lobbyScreenRequested = false;
        connectionStatusLine = null;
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
            PhotonNetwork.LeaveRoom(false); // bilinçli çıkış: oda yeri tutulmaz (PlayerTtl)
        }
    }

    #endregion

    #region Photon PUN Callback Metodları

    public override void OnConnectedToMaster()
    {
        ClearStatus();
        if (vsAiPendingMode != null && PhotonNetwork.OfflineMode)
        {
            CreateVsAiRoom(); // VsAI: offline "master"a bağlanıldı → offline odayı kur (lobiye girilmez)
            return;
        }
        PhotonNetwork.JoinLobby();
    }

    public override void OnJoinedLobby()
    {
        lobbyScreenRequested = true;
        connectionStatusLine = null;
        ClearStatus();
        ShowPanel(lobbyPanel);

        // Eski oda önbelleğini sıfırla ve UI listesini temizle
        cachedRoomList.Clear();
        ClearRoomListUI();

        // Çevrimiçi lobi: oyuncuya karşı oyun kontrolleri açılır (boş liste metni de burada yazılır)
        RefreshOnlineControls();
    }

    public override void OnLeftLobby()
    {
        pendingCreation = null;
        lobbyScreenRequested = false;
        connectionStatusLine = null;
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
        if (vsAiPendingMode != null && PhotonNetwork.OfflineMode)
        {
            // VsAI offline odası hazır → Game sahnesi (bekleme odası paneli gösterilmez)
            string scene = Application.CanStreamedLevelBeLoaded("Game") ? "Game" : "MedievelScene";
            PhotonNetwork.LoadLevel(scene);
            return;
        }

        pendingCreation = null;
        lastJoinAttemptCode = null;
        SyncHostAiExecAuthority();
        ClearStatus();
        ShowPanel(roomPanel);

        if (roomNameInput != null)
        {
            roomNameInput.text = string.Empty;
        }

        if (roomCodeInput != null)
        {
            roomCodeInput.text = string.Empty;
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
        SyncHostAiExecAuthority(); // yeni sahip ayarın kontrolünü odadaki güncel değerle devralır
        UpdateRoomUI();
        UpdateStartGameButton();
    }

    public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
    {
        EnforceHostAiExecValue(propertiesThatChanged);

        if (propertiesThatChanged != null &&
            (propertiesThatChanged.ContainsKey(GameModeRegistry.RoomModePropertyKey) ||
             propertiesThatChanged.ContainsKey(RoomDisplayNamePropertyKey) ||
             propertiesThatChanged.ContainsKey(RoomPrivatePropertyKey) ||
             propertiesThatChanged.ContainsKey(AiRoomSettings.ExecPropertyKey)))
        {
            UpdateRoomUI();
        }
    }

    public override void OnLeftRoom()
    {
        hostAiExecValue = null;
        ClearStatus();
        ShowPanel(lobbyPanel);
        ClearRoomListUI();
        UpdateRoomListView();
        RefreshOnlineControls();
    }

    public override void OnCreateRoomFailed(short returnCode, string message)
    {
        if (vsAiPendingMode != null)
        {
            FailVsAi($"Create Room Failed: {message} ({returnCode})");
            return;
        }

        // Üretilen kod başka bir odada kullanılıyorsa yeni bir kodla tekrar dene
        if (returnCode == ErrorCode.GameIdAlreadyExists &&
            pendingCreation != null &&
            pendingCreation.Attempts < MaxCreateAttempts)
        {
            TryCreatePendingRoom();
            return;
        }

        pendingCreation = null;
        SetErrorStatus($"Create Room Failed: {message} ({returnCode})");
    }

    public override void OnJoinRoomFailed(short returnCode, string message)
    {
        string code = lastJoinAttemptCode;
        lastJoinAttemptCode = null;

        switch (returnCode)
        {
            case ErrorCode.GameDoesNotExist:
                SetErrorStatus(string.IsNullOrEmpty(code)
                    ? "Room not found."
                    : $"No room found with code {code}.");
                break;
            case ErrorCode.GameFull:
                SetErrorStatus("This room is full.");
                break;
            case ErrorCode.GameClosed:
                SetErrorStatus("This room is closed (the game has already started).");
                break;
            default:
                SetErrorStatus($"Join Room Failed: {message} ({returnCode})");
                break;
        }
    }

    public override void OnDisconnected(DisconnectCause cause)
    {
        pendingCreation = null;
        lastJoinAttemptCode = null;

        // VsAI başlatılırken bilinçli olarak bağlantı kesildi → offline odaya geç
        if (vsAiPendingMode != null && !PhotonNetwork.OfflineMode)
        {
            cachedRoomList.Clear();
            ClearRoomListUI();
            BeginOfflineVsAiRoom();
            return;
        }

        // Oyuncu lobi ekranındaysa (bağlantı kurulamadı / koptu) ana menüye atılmaz: lobi çevrimdışı kalır,
        // AI'a karşı oyun oynanabilir; oyuncuya karşı oyun bağlantı gerektirdiği için kapanır.
        if (lobbyScreenRequested)
        {
            Debug.LogWarning($"[LobbyManager] Photon bağlantısı yok ({cause}): lobi çevrimdışı modda (yalnızca AI'a karşı oyun).");
            ClearStatus();
            ShowOfflineLobby();
            return;
        }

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
            noRoomsText.text = Loc.T(CurrentNoRoomsMessage);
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
                string displayName = GetRoomDisplayName(info.CustomProperties, info.Name);
                item.Setup(displayName, info.Name, info.PlayerCount, info.MaxPlayers, JoinRoomFromList, modeDisplayName);
                // Lobi listesinde "aiExec" yoksa (eski oda) Kapalı varsayılır
                item.SetAiExecution(AiRoomSettings.ReadFromRoom(info.CustomProperties));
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

        Room room = PhotonNetwork.CurrentRoom;

        // Oda adını göster (üstündeki "GAME ROOM" etiketi bağlamı verdiği için ön ek kullanılmaz)
        if (roomNameText != null)
        {
            string displayName = GetRoomDisplayName(room.CustomProperties, room.Name);
            roomNameText.text = $"<noparse>{displayName}</noparse>";
        }

        // Oda kodunu ve Public/Private durumunu göster (Photon oda adı = oda kodu)
        if (roomCodeText != null)
        {
            string visibilityLabel = Loc.T(IsRoomPrivate(room) ? "Private" : "Public");
            Loc.SetText(roomCodeText, $"{Loc.T("Code:")} <noparse>{room.Name}</noparse>  ·  {visibilityLabel}");
        }

        // Seçilen oyun modunu göster ("mode" yoksa varsayılan Medieval)
        if (roomModeText != null)
        {
            string modeDisplayName = GameModeRegistry.GetDisplayNameFromRoomProperties(
                PhotonNetwork.CurrentRoom.CustomProperties,
                GameMode.Medieval);
            Loc.SetText(roomModeText, Loc.F("Mode: {0}", Loc.T(modeDisplayName)));
        }

        // AI plan uygulama ayarı (yalnızca Master Client ve oyun başlamadan düzenlenebilir)
        RefreshAiExecToggle();

        // Oyuncu listesini al
        Player[] players = PhotonNetwork.PlayerList;

        // 1. ve 2. Oyuncu slotları
        if (player1Text != null)
        {
            player1Text.text = FormatPlayerSlot(1, players.Length > 0 ? players[0] : null, Loc.T("Empty"));
        }

        if (player2Text != null)
        {
            player2Text.text = FormatPlayerSlot(2, players.Length > 1 ? players[1] : null, Loc.T("Waiting for player..."));
        }
    }

    /// <summary>
    /// Oyuncu slotu için iki satırlı zengin metin üretir: üstte soluk "PLAYER N" etiketi,
    /// altta oyuncu adı ve HOST / YOU rozetleri.
    /// </summary>
    private static string FormatPlayerSlot(int slotIndex, Player player, string emptyLabel)
    {
        string muted = ColorUtility.ToHtmlStringRGB(UITheme.TextMuted);
        string header = $"<size=65%><b><color=#{muted}>{Loc.F("PLAYER {0}", slotIndex)}</color></b></size>";

        if (player == null)
        {
            return $"{header}\n<i><color=#{muted}>{emptyLabel}</color></i>";
        }

        string badges = string.Empty;
        if (player.IsMasterClient)
        {
            badges += $"   <size=65%><b><color=#{ColorUtility.ToHtmlStringRGB(UITheme.Gold)}>{Loc.T("HOST")}</color></b></size>";
        }
        if (player.IsLocal)
        {
            badges += $"   <size=65%><b><color=#{ColorUtility.ToHtmlStringRGB(UITheme.TextSecondary)}>{Loc.T("YOU")}</color></b></size>";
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
