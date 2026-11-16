using RTS.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Çok oyunculu maçta bağlantı koptuğunda ekranı kaplayan geri sayım penceresi
    /// ("Ağa bağlanılmaya çalışılıyor... 10" / "Rakibin bağlantısı koptu... 10"). Oyun bu sırada duraklatılır.
    /// Görünüm editörde HUD_Canvas altına kalıcı olarak yazılır (Tools ▸ RTS ▸ Apply UI Theme → RTSVsAiSetupTools.WireGameScene);
    /// sahnede yoksa <see cref="FindOrBuild"/> aynı kurucuyla çalışma zamanında oluşturur.
    /// </summary>
    public class ConnectionLostOverlay : MonoBehaviour
    {
        public const string ObjectName = "ConnectionLostOverlay";
        private const string TitleName = "Title";
        private const string CountdownName = "Countdown";
        private const string HintName = "Hint";

        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text countdownText;
        [SerializeField] private TMP_Text hintText;

        private string titleKey;
        private string hintKey;
        private int shownSeconds = -1;

        /// <summary>HUD kökünün altına pencereyi kurar / günceller (idempotent; editör aracı ve çalışma zamanı ortak kullanır).</summary>
        public static ConnectionLostOverlay Build(Transform hudRoot)
        {
            if (hudRoot == null) return null;
            TMP_Text anyText = hudRoot.GetComponentInChildren<TMP_Text>(true);
            TMP_FontAsset font = anyText != null ? anyText.font : TMP_Settings.defaultFontAsset;

            RectTransform panel = UIStyler.EnsureRect(hudRoot, ObjectName);
            RectTransform card = UIStyler.MakeModal(panel, new Vector2(560f, 300f));

            TextMeshProUGUI title = UIStyler.EnsureText(card, TitleName, "Trying to connect to the network...", 26f,
                UITheme.Warning, FontStyles.Bold, TextAlignmentOptions.Center, font, 1f);
            UIStyler.PlaceTop(title.rectTransform, 34f, new Vector2(500f, 40f));
            title.enableAutoSizing = true;
            title.fontSizeMin = 16f;
            title.fontSizeMax = 26f;

            TextMeshProUGUI countdown = UIStyler.EnsureText(card, CountdownName, "10", 96f, UITheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center, font);
            UIStyler.Place(countdown.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -6f), new Vector2(240f, 120f));
            UIStyler.AddTextShadow(countdown);

            TextMeshProUGUI hint = UIStyler.EnsureText(card, HintName,
                "If the connection is not restored, the opponent wins the match.", 17f, UITheme.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.Center, font);
            UIStyler.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 30f), new Vector2(500f, 50f));
            hint.textWrappingMode = TextWrappingModes.Normal;

            ConnectionLostOverlay overlay = UIStyler.GetOrAdd<ConnectionLostOverlay>(panel.gameObject);
            overlay.titleText = title;
            overlay.countdownText = countdown;
            overlay.hintText = hint;

            panel.SetAsLastSibling(); // diğer HUD pencerelerinin üstünde
            panel.gameObject.SetActive(false);
            return overlay;
        }

        /// <summary>Sahnedeki pencereyi bulur; yoksa HUD_Canvas altında oluşturur.</summary>
        public static ConnectionLostOverlay FindOrBuild()
        {
            ConnectionLostOverlay existing = FindAnyObjectByType<ConnectionLostOverlay>(FindObjectsInactive.Include);
            if (existing != null) return existing;

            GameObject hud = GameObject.Find("HUD_Canvas");
            Transform root = hud != null ? hud.transform : null;
            if (root == null)
            {
                Canvas canvas = FindAnyObjectByType<Canvas>();
                root = canvas != null ? canvas.rootCanvas.transform : null;
            }
            return Build(root);
        }

        /// <summary>Pencereyi verilen başlık / açıklama anahtarlarıyla (İngilizce; Loc ile çevrilir) gösterir.</summary>
        public void Show(string titleEnglishKey, string hintEnglishKey, int seconds)
        {
            titleKey = titleEnglishKey;
            hintKey = hintEnglishKey;
            shownSeconds = -1;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            transform.SetAsLastSibling();
            RefreshTexts();
            SetSeconds(seconds);
        }

        public void SetSeconds(int seconds)
        {
            if (seconds == shownSeconds) return;
            shownSeconds = seconds;
            if (countdownText != null) countdownText.text = seconds.ToString();
        }

        public void Hide()
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            Loc.LanguageChanged += RefreshTexts;
        }

        private void OnDisable()
        {
            Loc.LanguageChanged -= RefreshTexts;
        }

        private void RefreshTexts()
        {
            if (titleText != null && !string.IsNullOrEmpty(titleKey)) Loc.SetText(titleText, Loc.T(titleKey));
            if (hintText != null && !string.IsNullOrEmpty(hintKey)) Loc.SetText(hintText, Loc.T(hintKey));
        }
    }
}
