using Photon.Pun;
using RTS.Audio;
using RTS.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Hem MainMenu sahnesindeki Settings butonunu hem de oyun içi PausePanel üzerindeki
    /// Settings butonunu yöneten, Full Screen (Tam Ekran) / Windowed (Pencere Modu) geçişlerini,
    /// müzik ses seviyesi / aç-kapa, ekran parlaklığı ve dil (English / Türkçe) ayarlarını uygulayan
    /// ve PlayerPrefs ile kaydeden kontrolcü. Dil değişikliği oyun sürerken de anında uygulanır.
    /// Sahne yüklendiğinde eksik SettingsPanel objesini otomatik oluşturur veya var olanı bağlar.
    /// </summary>
    public class SettingsMenuController : MonoBehaviour
    {
        public const string FullScreenPrefKey = "RTS_FullScreen";

        [Header("Referanslar")]
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private GameObject parentMenuPanel;
        [SerializeField] private Button openSettingsButton;
        [SerializeField] private TMP_Dropdown displayModeDropdown;
        [SerializeField] private Button fullscreenButton;
        [SerializeField] private Button windowedButton;
        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text modeStatusText;
        [SerializeField] private TMP_Text fullscreenButtonText;
        [SerializeField] private TMP_Text windowedButtonText;

        [Header("Müzik / Parlaklık")]
        [SerializeField] private Slider musicVolumeSlider;
        [SerializeField] private TMP_Text musicVolumeValueText;
        [SerializeField] private Button musicToggleButton;
        [SerializeField] private Slider brightnessSlider;
        [SerializeField] private TMP_Text brightnessValueText;
        [SerializeField] private Button brightnessResetButton;

        [Header("Dil")]
        [SerializeField] private Button languageEnglishButton;
        [SerializeField] private Button languageTurkishButton;

        [Header("Pencere Modu Varsayılan Çözünürlük")]
        [SerializeField] private int windowedWidth = 1280;
        [SerializeField] private int windowedHeight = 720;

        private bool isFullScreenState;

        private static readonly Color ActiveButtonColor = new Color(0.22f, 0.45f, 0.78f, 1f);
        private static readonly Color InactiveButtonColor = new Color(0.18f, 0.20f, 0.25f, 1f);

        /// <summary>
        /// Oyun başladığında ve her sahne yüklendiğinde (MainMenu veya Game/MedievelScene)
        /// Settings butonlarını otomatik bulup SettingsPanel ile ilişkilendirir.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInitializeOnLoad()
        {
            ApplySavedDisplayModeOnStartup();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsureForCurrentScene();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureForCurrentScene();
        }

        private static void ApplySavedDisplayModeOnStartup()
        {
            bool savedFullScreen = PlayerPrefs.GetInt(FullScreenPrefKey, Screen.fullScreen ? 1 : 0) == 1;
            ApplyScreenMode(savedFullScreen, 1280, 720);
        }

        /// <summary>
        /// Aktif sahnedeki Canvas / HUD_Canvas altında SettingsButton ve SettingsPanel kurulumunu garanti eder.
        /// </summary>
        public static void EnsureForCurrentScene()
        {
            SettingsMenuController existing = FindAnyObjectByType<SettingsMenuController>();
            if (existing != null)
            {
                existing.InitializeUI();
                return;
            }

            // 1. Oyun sahnesi: HUD_Canvas -> PausePanel -> SettingsButton
            GameObject hudCanvas = GameObject.Find("HUD_Canvas");
            if (hudCanvas != null)
            {
                Transform pausePanelTr = FindDeepChild(hudCanvas.transform, "PausePanel");
                if (pausePanelTr != null)
                {
                    SettingsMenuController ctrl = hudCanvas.GetComponent<SettingsMenuController>();
                    if (ctrl == null) ctrl = hudCanvas.AddComponent<SettingsMenuController>();

                    Transform settingsBtnTr = FindDeepChild(pausePanelTr, "SettingsButton");
                    ctrl.parentMenuPanel = pausePanelTr.gameObject;
                    if (settingsBtnTr != null)
                    {
                        ctrl.openSettingsButton = settingsBtnTr.GetComponent<Button>();
                    }

                    // PausePanel içindeki LeaveMatchButton bağlı değilse onu da bağla
                    WirePausePanelExtraButtons(pausePanelTr);

                    ctrl.InitializeUI();
                    return;
                }
            }

            // 2. MainMenu sahnesi: Canvas -> MainPanel -> SettingsButton
            GameObject mainCanvas = GameObject.Find("Canvas");
            if (mainCanvas != null)
            {
                Transform mainPanelTr = FindDeepChild(mainCanvas.transform, "MainPanel");
                Transform settingsBtnTr = mainPanelTr != null
                    ? FindDeepChild(mainPanelTr, "SettingsButton")
                    : FindDeepChild(mainCanvas.transform, "SettingsButton");

                if (settingsBtnTr != null)
                {
                    SettingsMenuController ctrl = mainCanvas.GetComponent<SettingsMenuController>();
                    if (ctrl == null) ctrl = mainCanvas.AddComponent<SettingsMenuController>();

                    ctrl.parentMenuPanel = mainPanelTr != null ? mainPanelTr.gameObject : null;
                    ctrl.openSettingsButton = settingsBtnTr.GetComponent<Button>();
                    ctrl.InitializeUI();
                }
            }
        }

        private void Awake()
        {
            isFullScreenState = PlayerPrefs.GetInt(FullScreenPrefKey, Screen.fullScreen ? 1 : 0) == 1;
        }

        private void OnEnable()
        {
            Loc.LanguageChanged -= HandleLanguageChanged;
            Loc.LanguageChanged += HandleLanguageChanged;
        }

        private void OnDisable()
        {
            Loc.LanguageChanged -= HandleLanguageChanged;
        }

        private void Start()
        {
            InitializeUI();
        }

        private void HandleLanguageChanged()
        {
            RefreshUIState();
        }

        /// <summary>
        /// SettingsPanel yoksa oluşturur, buton referanslarını ve tıklama olaylarını bağlar.
        /// </summary>
        public void InitializeUI()
        {
            isFullScreenState = PlayerPrefs.GetInt(FullScreenPrefKey, Screen.fullScreen ? 1 : 0) == 1;

            if (parentMenuPanel == null)
            {
                Transform pauseTr = FindDeepChild(transform, "PausePanel");
                if (pauseTr != null)
                {
                    parentMenuPanel = pauseTr.gameObject;
                    WirePausePanelExtraButtons(pauseTr);
                }
                else
                {
                    Transform mainTr = FindDeepChild(transform, "MainPanel");
                    if (mainTr != null) parentMenuPanel = mainTr.gameObject;
                }
            }

            if (openSettingsButton == null)
            {
                Transform btnTr = parentMenuPanel != null
                    ? FindDeepChild(parentMenuPanel.transform, "SettingsButton")
                    : FindDeepChild(transform, "SettingsButton");
                if (btnTr != null) openSettingsButton = btnTr.GetComponent<Button>();
            }

            if (settingsPanel == null)
            {
                Transform existingPanel = FindDeepChild(transform, "SettingsPanel");
                if (existingPanel != null)
                {
                    settingsPanel = existingPanel.gameObject;
                }
                else
                {
                    settingsPanel = BuildSettingsPanelHierarchy(transform);
                }
            }

            EnsureAudioVideoControls();
            BindChildReferences();

            if (openSettingsButton != null)
            {
                openSettingsButton.onClick.RemoveListener(OpenSettings);
                openSettingsButton.onClick.AddListener(OpenSettings);
            }

            if (displayModeDropdown != null)
            {
                displayModeDropdown.onValueChanged.RemoveListener(OnDropdownValueChanged);
                displayModeDropdown.onValueChanged.AddListener(OnDropdownValueChanged);
            }

            if (fullscreenButton != null)
            {
                fullscreenButton.onClick.RemoveListener(SetFullScreenMode);
                fullscreenButton.onClick.AddListener(SetFullScreenMode);
            }

            if (windowedButton != null)
            {
                windowedButton.onClick.RemoveListener(SetWindowedMode);
                windowedButton.onClick.AddListener(SetWindowedMode);
            }

            if (backButton != null)
            {
                backButton.onClick.RemoveListener(CloseSettings);
                backButton.onClick.AddListener(CloseSettings);
            }

            if (musicVolumeSlider != null)
            {
                musicVolumeSlider.minValue = 0f;
                musicVolumeSlider.maxValue = 1f;
                musicVolumeSlider.onValueChanged.RemoveListener(OnMusicVolumeChanged);
                musicVolumeSlider.onValueChanged.AddListener(OnMusicVolumeChanged);
            }

            if (musicToggleButton != null)
            {
                musicToggleButton.onClick.RemoveListener(ToggleMusic);
                musicToggleButton.onClick.AddListener(ToggleMusic);
            }

            if (brightnessSlider != null)
            {
                brightnessSlider.minValue = ScreenBrightness.MinBrightness;
                brightnessSlider.maxValue = ScreenBrightness.MaxBrightness;
                brightnessSlider.onValueChanged.RemoveListener(OnBrightnessChanged);
                brightnessSlider.onValueChanged.AddListener(OnBrightnessChanged);
            }

            if (brightnessResetButton != null)
            {
                brightnessResetButton.onClick.RemoveListener(ResetBrightness);
                brightnessResetButton.onClick.AddListener(ResetBrightness);
            }

            if (languageEnglishButton != null)
            {
                languageEnglishButton.onClick.RemoveListener(SetLanguageEnglish);
                languageEnglishButton.onClick.AddListener(SetLanguageEnglish);
            }

            if (languageTurkishButton != null)
            {
                languageTurkishButton.onClick.RemoveListener(SetLanguageTurkish);
                languageTurkishButton.onClick.AddListener(SetLanguageTurkish);
            }

            if (settingsPanel != null)
            {
                settingsPanel.SetActive(false);
            }

            RefreshUIState();
        }

        private void BindChildReferences()
        {
            if (settingsPanel == null) return;

            Transform root = settingsPanel.transform;

            // "Display Mode: ..." durum metni artık kullanılmıyor (açılır liste aynı bilgiyi gösterir).
            // Eski sahnelerde kalmışsa gizlenir; kontrolcü ona yazmaz.
            modeStatusText = null;
            Transform legacyStatus = FindDeepChild(root, "ModeStatusText");
            if (legacyStatus != null) legacyStatus.gameObject.SetActive(false);

            if (displayModeDropdown == null)
            {
                Transform t = FindDeepChild(root, "DisplayModeDropdown");
                if (t != null)
                {
                    displayModeDropdown = t.GetComponent<TMP_Dropdown>();
                }
                else
                {
                    TMP_Text anyText = root.GetComponentInChildren<TMP_Text>(true);
                    TMP_FontAsset font = anyText != null ? anyText.font : null;
                    displayModeDropdown = CreateDisplayModeDropdown(root, font);
                }
            }

            if (displayModeDropdown != null)
            {
                // Seçenekler İngilizce anahtarlarla tutulur ve etkin dilde gösterilir (dil değişince anında yenilenir)
                LocalizedDropdown.SetOptions(displayModeDropdown, DisplayModeOptionKeys, isFullScreenState ? 0 : 1);
            }

            if (fullscreenButton == null)
            {
                Transform t = FindDeepChild(root, "FullscreenButton");
                if (t != null) fullscreenButton = t.GetComponent<Button>();
            }

            if (fullscreenButton != null)
            {
                fullscreenButton.gameObject.SetActive(false);
            }

            if (fullscreenButtonText == null && fullscreenButton != null)
            {
                fullscreenButtonText = fullscreenButton.GetComponentInChildren<TMP_Text>(true);
            }

            if (windowedButton == null)
            {
                Transform t = FindDeepChild(root, "WindowedButton");
                if (t != null) windowedButton = t.GetComponent<Button>();
            }

            if (windowedButton != null)
            {
                windowedButton.gameObject.SetActive(false);
            }

            if (windowedButtonText == null && windowedButton != null)
            {
                windowedButtonText = windowedButton.GetComponentInChildren<TMP_Text>(true);
            }

            if (backButton == null)
            {
                Transform t = FindDeepChild(root, "SettingsBackButton");
                if (t != null) backButton = t.GetComponent<Button>();
            }

            if (musicVolumeSlider == null) musicVolumeSlider = FindComponentDeep<Slider>(root, MainMenuStyler.MusicVolumeSliderName);
            if (musicVolumeValueText == null) musicVolumeValueText = FindComponentDeep<TMP_Text>(root, MainMenuStyler.MusicVolumeValueName);
            if (musicToggleButton == null) musicToggleButton = FindComponentDeep<Button>(root, MainMenuStyler.MusicToggleButtonName);
            if (brightnessSlider == null) brightnessSlider = FindComponentDeep<Slider>(root, MainMenuStyler.BrightnessSliderName);
            if (brightnessValueText == null) brightnessValueText = FindComponentDeep<TMP_Text>(root, MainMenuStyler.BrightnessValueName);
            if (brightnessResetButton == null) brightnessResetButton = FindComponentDeep<Button>(root, MainMenuStyler.BrightnessResetButtonName);
            if (languageEnglishButton == null) languageEnglishButton = FindComponentDeep<Button>(root, MainMenuStyler.LanguageEnglishButtonName);
            if (languageTurkishButton == null) languageTurkishButton = FindComponentDeep<Button>(root, MainMenuStyler.LanguageTurkishButtonName);
        }

        /// <summary>Görüntü modu açılır listesinin İngilizce seçenek anahtarları (0: Full Screen, 1: Windowed).</summary>
        public static readonly string[] DisplayModeOptionKeys = { "Full Screen", "Windowed" };

        /// <summary>
        /// Sahnedeki SettingsPanel, müzik / parlaklık kontrolleri eklenmeden önce kaydedildiyse
        /// (ya da panel çalışma zamanında yeni oluşturulduysa) paneli yeni düzene göre stillendirip kontrolleri ekler.
        /// UI tema editör aracı tekrar çalıştırıldığında bu kontroller sahneye kalıcı olarak kaydedilir.
        /// </summary>
        private void EnsureAudioVideoControls()
        {
            if (settingsPanel == null) return;

            Transform root = settingsPanel.transform;
            bool hasControls = FindDeepChild(root, MainMenuStyler.MusicVolumeSliderName) != null
                && FindDeepChild(root, MainMenuStyler.BrightnessSliderName) != null
                && FindDeepChild(root, MainMenuStyler.LanguageEnglishButtonName) != null
                && FindDeepChild(root, MainMenuStyler.LanguageTurkishButtonName) != null;
            if (hasControls) return;

            // Sahne, dil seçimi eklenmeden önce kaydedildiyse (editör aracı henüz çalıştırılmadıysa) yedek olarak
            // çalışma zamanında kurulur. Normalde bu kontroller sahnede hazır bulunur.
            Debug.LogWarning("[SettingsMenuController] SettingsPanel sahnede eksik kontrollerle kayıtlı; çalışma zamanında tamamlanıyor. " +
                             "Kalıcı hale getirmek için Tools/RTS/Apply UI Theme To Scenes çalıştırın.");

            TMP_Text anyText = root.GetComponentInChildren<TMP_Text>(true);
            TMP_FontAsset font = anyText != null ? anyText.font : TMP_Settings.defaultFontAsset;
            MainMenuStyler.StyleSettingsPanel(root as RectTransform, font);
        }

        // =====================================================================
        // Müzik
        // =====================================================================
        private void OnMusicVolumeChanged(float value)
        {
            MusicManager.SetVolume(value);
            // Müzik kapalıyken kaydırıcı hareket ettirilirse müziği tekrar aç
            if (value > 0.001f && !MusicManager.MusicEnabled)
            {
                MusicManager.SetMusicEnabled(true);
            }
            RefreshAudioVideoState();
        }

        /// <summary>Müziği tamamen açar / kapatır.</summary>
        public void ToggleMusic()
        {
            bool enable = !MusicManager.MusicEnabled;
            MusicManager.SetMusicEnabled(enable);
            if (enable && MusicManager.Volume <= 0.001f)
            {
                MusicManager.SetVolume(MusicManager.DefaultVolume);
            }

            if (musicToggleButton != null) UIStyler.ReleaseSelection(musicToggleButton.gameObject);
            RefreshAudioVideoState();
        }

        // =====================================================================
        // Parlaklık
        // =====================================================================
        private void OnBrightnessChanged(float value)
        {
            ScreenBrightness.SetBrightness(value);
            RefreshAudioVideoState();
        }

        public void ResetBrightness()
        {
            ScreenBrightness.SetBrightness(ScreenBrightness.DefaultBrightness);
            if (brightnessResetButton != null) UIStyler.ReleaseSelection(brightnessResetButton.gameObject);
            RefreshAudioVideoState();
        }

        private void RefreshAudioVideoState()
        {
            bool musicOn = MusicManager.MusicEnabled;
            float volume = MusicManager.Volume;

            if (musicVolumeSlider != null)
            {
                musicVolumeSlider.SetValueWithoutNotify(volume);
            }

            if (musicVolumeValueText != null)
            {
                Loc.SetText(musicVolumeValueText, musicOn && volume > 0.001f
                    ? Mathf.RoundToInt(volume * 100f) + "%"
                    : Loc.T("Off"));
            }

            if (musicToggleButton != null)
            {
                TMP_Text label = musicToggleButton.GetComponentInChildren<TMP_Text>(true);
                if (label != null) Loc.SetText(label, Loc.T(musicOn ? "On" : "Off"));
            }

            float brightness = ScreenBrightness.Brightness;
            if (brightnessSlider != null)
            {
                brightnessSlider.SetValueWithoutNotify(brightness);
            }

            if (brightnessValueText != null)
            {
                brightnessValueText.text = Mathf.RoundToInt(brightness * 100f) + "%";
            }

            if (brightnessResetButton != null)
            {
                brightnessResetButton.interactable = !Mathf.Approximately(brightness, ScreenBrightness.DefaultBrightness);
            }
        }

        private void OnDropdownValueChanged(int index)
        {
            // index 0: Full Screen, index 1: Windowed
            SetDisplayMode(index == 0);
        }

        /// <summary>
        /// Settings butonuna basıldığında SettingsPanel'i açar.
        /// </summary>
        public void OpenSettings()
        {
            if (settingsPanel == null)
            {
                InitializeUI();
            }

            // Eğer PausePanel içindeysek PausePanel'i geçici gizle, Back'e basınca geri açacağız
            if (parentMenuPanel != null && parentMenuPanel.name == "PausePanel")
            {
                parentMenuPanel.SetActive(false);
            }

            if (settingsPanel != null)
            {
                settingsPanel.transform.SetAsLastSibling();
                settingsPanel.SetActive(true);
            }

            RefreshUIState();
        }

        /// <summary>
        /// Settings panelindeki Back butonuna basıldığında paneli kapatır ve önceki menüye döner.
        /// </summary>
        public void CloseSettings()
        {
            if (settingsPanel != null)
            {
                settingsPanel.SetActive(false);
            }

            if (parentMenuPanel != null)
            {
                parentMenuPanel.SetActive(true);
            }
        }

        /// <summary>
        /// Oyunu Tam Ekran (Full Screen) moduna geçirir.
        /// </summary>
        public void SetFullScreenMode()
        {
            SetDisplayMode(true);
        }

        /// <summary>
        /// Oyunu Pencere (Windowed) moduna geçirir.
        /// </summary>
        public void SetWindowedMode()
        {
            SetDisplayMode(false);
        }

        /// <summary>
        /// Tam ekran / Pencere modunu değiştirir, PlayerPrefs'e kaydeder ve UI'ı günceller.
        /// </summary>
        public void SetDisplayMode(bool fullScreen)
        {
            isFullScreenState = fullScreen;
            PlayerPrefs.SetInt(FullScreenPrefKey, fullScreen ? 1 : 0);
            PlayerPrefs.Save();

            ApplyScreenMode(fullScreen, windowedWidth, windowedHeight);
            RefreshUIState();
        }

        private static void ApplyScreenMode(bool fullScreen, int winWidth, int winHeight)
        {
            if (fullScreen)
            {
                int w = Screen.currentResolution.width > 0 ? Screen.currentResolution.width : 1920;
                int h = Screen.currentResolution.height > 0 ? Screen.currentResolution.height : 1080;
                Screen.fullScreenMode = FullScreenMode.FullScreenWindow;
                Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
                Screen.fullScreen = true;
            }
            else
            {
                int w = winWidth > 0 ? winWidth : 1280;
                int h = winHeight > 0 ? winHeight : 720;
                Screen.fullScreenMode = FullScreenMode.Windowed;
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
                Screen.fullScreen = false;
            }
        }

        // =====================================================================
        // Dil
        // =====================================================================
        public void SetLanguageEnglish()
        {
            SetLanguage(GameLanguage.English);
            if (languageEnglishButton != null) UIStyler.ReleaseSelection(languageEnglishButton.gameObject);
        }

        public void SetLanguageTurkish()
        {
            SetLanguage(GameLanguage.Turkish);
            if (languageTurkishButton != null) UIStyler.ReleaseSelection(languageTurkishButton.gameObject);
        }

        /// <summary>Dili değiştirir ve kaydeder; açık olan tüm arayüzler Loc.LanguageChanged ile anında yenilenir.</summary>
        public void SetLanguage(GameLanguage language)
        {
            Loc.SetLanguage(language);
            RefreshUIState();
        }

        private void RefreshLanguageButtons()
        {
            GameLanguage lang = Loc.Current;
            MainMenuStyler.SetLanguageButtonSelected(languageEnglishButton, lang == GameLanguage.English);
            MainMenuStyler.SetLanguageButtonSelected(languageTurkishButton, lang == GameLanguage.Turkish);
        }

        private void RefreshUIState()
        {
            RefreshAudioVideoState();
            RefreshLanguageButtons();

            if (displayModeDropdown != null)
            {
                int targetIdx = isFullScreenState ? 0 : 1;
                LocalizedDropdown ld = displayModeDropdown.GetComponent<LocalizedDropdown>();
                if (ld == null)
                {
                    LocalizedDropdown.SetOptions(displayModeDropdown, DisplayModeOptionKeys, targetIdx);
                }
                else if (displayModeDropdown.value != targetIdx)
                {
                    displayModeDropdown.SetValueWithoutNotify(targetIdx);
                }
                displayModeDropdown.RefreshShownValue();
            }

            if (fullscreenButtonText != null)
            {
                fullscreenButtonText.text = (isFullScreenState ? "[x] " : "[ ] ") + Loc.T("Full Screen");
            }

            if (windowedButtonText != null)
            {
                windowedButtonText.text = (!isFullScreenState ? "[x] " : "[ ] ") + Loc.T("Windowed");
            }

            if (fullscreenButton != null)
            {
                Image img = fullscreenButton.GetComponent<Image>();
                if (img != null) img.color = isFullScreenState ? ActiveButtonColor : InactiveButtonColor;
            }

            if (windowedButton != null)
            {
                Image img = windowedButton.GetComponent<Image>();
                if (img != null) img.color = !isFullScreenState ? ActiveButtonColor : InactiveButtonColor;
            }
        }

        /// <summary>
        /// Hem Editor kurulum aracından hem de çalışma zamanında çağrılabilen SettingsPanel oluşturucu.
        /// </summary>
        public static GameObject BuildSettingsPanelHierarchy(Transform canvasTransform)
        {
            Transform existing = FindDeepChild(canvasTransform, "SettingsPanel");
            if (existing != null)
            {
                // Mevcut SettingsPanel içinde DisplayModeDropdown var mı kontrol et, yoksa oluştur ve eski butonları gizle
                Transform existingDd = FindDeepChild(existing, "DisplayModeDropdown");
                if (existingDd == null)
                {
                    Transform fb = FindDeepChild(existing, "FullscreenButton");
                    if (fb != null) fb.gameObject.SetActive(false);
                    Transform wb = FindDeepChild(existing, "WindowedButton");
                    if (wb != null) wb.gameObject.SetActive(false);

                    TMP_Text anyTmpInExisting = existing.GetComponentInChildren<TMP_Text>(true);
                    TMP_FontAsset font = anyTmpInExisting != null ? anyTmpInExisting.font : null;
                    CreateDisplayModeDropdown(existing, font);
                }
                return existing.gameObject;
            }

            // Referans fontu mevcut sahnedeki herhangi bir TMP_Text'ten al (görsel bütünlük için)
            TMP_FontAsset sharedFont = null;
            TMP_Text anyTmp = canvasTransform.GetComponentInChildren<TMP_Text>(true);
            if (anyTmp != null)
            {
                sharedFont = anyTmp.font;
            }

            GameObject panelObj = new GameObject("SettingsPanel");
            panelObj.transform.SetParent(canvasTransform, false);
            RectTransform panelRt = panelObj.AddComponent<RectTransform>();
            panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            panelRt.anchoredPosition = Vector2.zero;
            panelRt.sizeDelta = new Vector2(420f, 360f);

            Image panelImg = panelObj.AddComponent<Image>();
            panelImg.color = new Color(0.08f, 0.09f, 0.11f, 0.95f);

            // Başlık
            CreateLabel(panelObj.transform, "SettingsTitleText", "SETTINGS", 30, FontStyles.Bold,
                new Vector2(0f, 130f), new Vector2(360f, 45f), new Color(1f, 0.85f, 0.35f, 1f), sharedFont);

            // Ekran Boyu / Görüntü Modu Dropdown (Full Screen / Windowed)
            CreateDisplayModeDropdown(panelObj.transform, sharedFont);

            // Back Butonu
            CreateStyledButton(panelObj.transform, "SettingsBackButton", "Back",
                new Vector2(0f, -110f), new Vector2(240f, 50f), new Color(0.32f, 0.22f, 0.22f, 1f), sharedFont);

            panelObj.SetActive(false);
            return panelObj;
        }

        public static TMP_Dropdown CreateDisplayModeDropdown(Transform parent, TMP_FontAsset font)
        {
            TMP_DefaultControls.Resources res = new TMP_DefaultControls.Resources();
#if UNITY_EDITOR
            res.standard = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Placeholders/WhiteSquare.png");
            res.background = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Placeholders/WhiteSquare.png");
            res.mask = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Placeholders/WhiteSquare.png");
            res.dropdown = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Photon/PhotonUnityNetworking/Demos/Shared Assets/Skin/DropDown Arrow.png");
            res.checkmark = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Photon/PhotonUnityNetworking/Demos/Shared Assets/Skin/DropDown CheckMark.png");
#endif

            GameObject ddObj = TMP_DefaultControls.CreateDropdown(res);
            ddObj.name = "DisplayModeDropdown";
            ddObj.transform.SetParent(parent, false);

            RectTransform rt = ddObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, 10f);
            rt.sizeDelta = new Vector2(320f, 50f);

            Image mainImg = ddObj.GetComponent<Image>();
            if (mainImg != null)
            {
                mainImg.color = new Color(0.18f, 0.22f, 0.30f, 0.98f);
            }

            TMP_Dropdown dropdown = ddObj.GetComponent<TMP_Dropdown>();
            dropdown.options.Clear();
            dropdown.options.Add(new TMP_Dropdown.OptionData("Full Screen"));
            dropdown.options.Add(new TMP_Dropdown.OptionData("Windowed"));

            // Text font & style
            foreach (TMP_Text t in ddObj.GetComponentsInChildren<TMP_Text>(true))
            {
                if (font != null) t.font = font;
                t.color = Color.white;
            }

            Transform captionLabel = ddObj.transform.Find("Label");
            if (captionLabel != null)
            {
                TMP_Text capTmp = captionLabel.GetComponent<TMP_Text>();
                if (capTmp != null)
                {
                    capTmp.fontSize = 20f;
                    capTmp.fontStyle = FontStyles.Bold;
                    capTmp.alignment = TextAlignmentOptions.MidlineLeft;
                }
                RectTransform capRt = captionLabel.GetComponent<RectTransform>();
                if (capRt != null)
                {
                    capRt.offsetMin = new Vector2(16f, 0f);
                    capRt.offsetMax = new Vector2(-40f, 0f);
                }
            }

            Transform arrowTr = ddObj.transform.Find("Arrow");
            if (arrowTr != null)
            {
                Image arrowImg = arrowTr.GetComponent<Image>();
                if (arrowImg != null) arrowImg.color = new Color(1f, 0.85f, 0.35f, 1f);
                RectTransform arrowRt = arrowTr.GetComponent<RectTransform>();
                if (arrowRt != null)
                {
                    arrowRt.sizeDelta = new Vector2(24f, 24f);
                    arrowRt.anchoredPosition = new Vector2(-20f, 0f);
                }
            }

            // Template configuration
            if (dropdown.template != null)
            {
                dropdown.template.sizeDelta = new Vector2(320f, 110f);
                dropdown.template.pivot = new Vector2(0.5f, 1f);
                dropdown.template.anchoredPosition = new Vector2(0f, 2f);

                Image templateImg = dropdown.template.GetComponent<Image>();
                if (templateImg != null)
                {
                    templateImg.color = new Color(0.12f, 0.14f, 0.18f, 0.98f);
                }

                Transform itemTr = dropdown.template.Find("Viewport/Content/Item");
                if (itemTr != null)
                {
                    RectTransform itemRt = itemTr.GetComponent<RectTransform>();
                    if (itemRt != null)
                    {
                        itemRt.sizeDelta = new Vector2(itemRt.sizeDelta.x, 44f);
                    }
                    Transform itemTextTr = itemTr.Find("Item Label");
                    if (itemTextTr != null)
                    {
                        TMP_Text itemTmp = itemTextTr.GetComponent<TMP_Text>();
                        if (itemTmp != null)
                        {
                            itemTmp.fontSize = 18f;
                            if (font != null) itemTmp.font = font;
                        }
                    }
                    Transform itemBg = itemTr.Find("Item Background");
                    if (itemBg != null)
                    {
                        Image itemBgImg = itemBg.GetComponent<Image>();
                        if (itemBgImg != null) itemBgImg.color = new Color(0.20f, 0.28f, 0.42f, 1f);
                    }
                }
            }

            dropdown.RefreshShownValue();
            return dropdown;
        }

        private static TMP_Text CreateLabel(Transform parent, string name, string content, float fontSize,
            FontStyles style, Vector2 anchoredPos, Vector2 size, Color color, TMP_FontAsset font)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = content;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Button CreateStyledButton(Transform parent, string name, string label,
            Vector2 anchoredPos, Vector2 size, Color bgColor, TMP_FontAsset font)
        {
            GameObject btnObj = new GameObject(name);
            btnObj.transform.SetParent(parent, false);
            RectTransform rt = btnObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Image img = btnObj.AddComponent<Image>();
            img.color = bgColor;

            Button btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = img;

            GameObject txtObj = new GameObject("Text (TMP)");
            txtObj.transform.SetParent(btnObj.transform, false);
            RectTransform txtRt = txtObj.AddComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = Vector2.zero;
            txtRt.offsetMax = Vector2.zero;

            TextMeshProUGUI tmp = txtObj.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = label;
            tmp.fontSize = 22f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            return btn;
        }

        private static void WirePausePanelExtraButtons(Transform pausePanelTr)
        {
            Transform leaveBtnTr = FindDeepChild(pausePanelTr, "LeaveMatchButton");
            if (leaveBtnTr != null)
            {
                Button leaveBtn = leaveBtnTr.GetComponent<Button>();
                if (leaveBtn != null)
                {
                    leaveBtn.onClick.RemoveListener(OnLeaveMatchFromPause);
                    leaveBtn.onClick.AddListener(OnLeaveMatchFromPause);
                }
            }
        }

        private static void OnLeaveMatchFromPause()
        {
            if (RTS.Networking.MatchManager.Instance != null)
            {
                RTS.Networking.MatchManager.Instance.OnMainMenuClicked();
                return;
            }

            if (PhotonNetwork.InRoom)
            {
                PhotonNetwork.LeaveRoom(false); // bilinçli çıkış: oda yeri tutulmaz (PlayerTtl)
            }
            SceneManager.LoadScene("MainMenu");
        }

        private static T FindComponentDeep<T>(Transform parent, string targetName) where T : Component
        {
            Transform t = FindDeepChild(parent, targetName);
            return t != null ? t.GetComponent<T>() : null;
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child.name == targetName) return child;
                Transform found = FindDeepChild(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
