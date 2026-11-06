using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Hem MainMenu sahnesindeki Settings butonunu hem de oyun içi PausePanel üzerindeki
    /// Settings butonunu yöneten, Full Screen (Tam Ekran) / Windowed (Pencere Modu)
    /// geçişlerini uygulayan ve PlayerPrefs ile kaydeden kontrolcü.
    /// Sahne yüklendiğinde eksik SettingsPanel objesini otomatik oluşturur veya var olanı bağlar.
    /// </summary>
    public class SettingsMenuController : MonoBehaviour
    {
        public const string FullScreenPrefKey = "RTS_FullScreen";

        [Header("Referanslar")]
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private GameObject parentMenuPanel;
        [SerializeField] private Button openSettingsButton;
        [SerializeField] private Button fullscreenButton;
        [SerializeField] private Button windowedButton;
        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text modeStatusText;
        [SerializeField] private TMP_Text fullscreenButtonText;
        [SerializeField] private TMP_Text windowedButtonText;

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

        private void Start()
        {
            InitializeUI();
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

            BindChildReferences();

            if (openSettingsButton != null)
            {
                openSettingsButton.onClick.RemoveListener(OpenSettings);
                openSettingsButton.onClick.AddListener(OpenSettings);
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

            if (modeStatusText == null)
            {
                Transform t = FindDeepChild(root, "ModeStatusText");
                if (t != null) modeStatusText = t.GetComponent<TMP_Text>();
            }

            if (fullscreenButton == null)
            {
                Transform t = FindDeepChild(root, "FullscreenButton");
                if (t != null) fullscreenButton = t.GetComponent<Button>();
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

            if (windowedButtonText == null && windowedButton != null)
            {
                windowedButtonText = windowedButton.GetComponentInChildren<TMP_Text>(true);
            }

            if (backButton == null)
            {
                Transform t = FindDeepChild(root, "SettingsBackButton");
                if (t != null) backButton = t.GetComponent<Button>();
            }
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

        private void RefreshUIState()
        {
            if (modeStatusText != null)
            {
                modeStatusText.text = isFullScreenState
                    ? "Display Mode: Full Screen"
                    : "Display Mode: Windowed";
            }

            if (fullscreenButtonText != null)
            {
                fullscreenButtonText.text = isFullScreenState ? "[x] Full Screen" : "[ ] Full Screen";
            }

            if (windowedButtonText != null)
            {
                windowedButtonText.text = !isFullScreenState ? "[x] Windowed" : "[ ] Windowed";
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
            panelRt.sizeDelta = new Vector2(420f, 380f);

            Image panelImg = panelObj.AddComponent<Image>();
            panelImg.color = new Color(0.08f, 0.09f, 0.11f, 0.95f);

            // Başlık
            CreateLabel(panelObj.transform, "SettingsTitleText", "SETTINGS", 30, FontStyles.Bold,
                new Vector2(0f, 135f), new Vector2(360f, 45f), new Color(1f, 0.85f, 0.35f, 1f), sharedFont);

            // Mevcut mod bilgisi
            CreateLabel(panelObj.transform, "ModeStatusText", "Display Mode: Full Screen", 20, FontStyles.Normal,
                new Vector2(0f, 80f), new Vector2(360f, 36f), Color.white, sharedFont);

            // Full Screen Butonu
            CreateStyledButton(panelObj.transform, "FullscreenButton", "[x] Full Screen",
                new Vector2(0f, 20f), new Vector2(320f, 56f), ActiveButtonColor, sharedFont);

            // Windowed Butonu
            CreateStyledButton(panelObj.transform, "WindowedButton", "[ ] Windowed",
                new Vector2(0f, -50f), new Vector2(320f, 56f), InactiveButtonColor, sharedFont);

            // Back Butonu
            CreateStyledButton(panelObj.transform, "SettingsBackButton", "Back",
                new Vector2(0f, -130f), new Vector2(240f, 52f), new Color(0.32f, 0.22f, 0.22f, 1f), sharedFont);

            panelObj.SetActive(false);
            return panelObj;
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
                PhotonNetwork.LeaveRoom();
            }
            SceneManager.LoadScene("MainMenu");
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
