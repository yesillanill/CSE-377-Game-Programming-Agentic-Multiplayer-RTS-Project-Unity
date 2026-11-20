using System.Collections.Generic;
using RTS.Core;
using RTS.Disasters;
using RTS.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Yangın / salgın felaketinin süresini top-bar'ın hemen altında, ortalı gösteren popup.
    /// Her felaket türünün kendi popup'ı vardır; iki felaket aynı anda sürerse popup'lar alt alta dizilir
    /// ve biri kapanınca diğeri yukarı kayar.
    /// - Felaket sürdüğü sürece kapatılamaz (kapatma butonu gizlidir).
    /// - Felaket bittikten sonra belirtilen süre (3 sn) içinde kendiliğinden kapanır.
    /// - Çerçeve rengi: yangında kırmızı, salgında koyu yeşil.
    /// Game sahnesinde HUD_Canvas altında "DisasterPopup_Fire" / "DisasterPopup_Plague" olarak (kapalı) hazır bulunur
    /// (<see cref="BuildInScene"/> ile kurulup sahneye kaydedildi); sahnede yoksa yedek olarak çalışma zamanında oluşturulur.
    /// </summary>
    public class DisasterPopup : MonoBehaviour
    {
        // Tür başına bir popup ve görünür popup'ların gösterilme sırası (yığın)
        private static readonly Dictionary<DisasterType, DisasterPopup> instances = new Dictionary<DisasterType, DisasterPopup>();
        private static readonly List<DisasterPopup> visibleStack = new List<DisasterPopup>();

        public static readonly Color FireBorderColor = UITheme.Hex("E0352B");
        public static readonly Color PlagueBorderColor = UITheme.Hex("1E6B2E");

        private const float PopupWidth = 620f;
        private const float PopupHeight = 96f;
        private const float GapBelowTopBar = 10f;
        private const float StackGap = 10f;
        private const float FadeSpeed = 6f;
        private const float SlideSpeed = 12f;

        [SerializeField] private DisasterType popupType = DisasterType.Fire;
        [SerializeField] private RectTransform rootRect;
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private Image borderImage;
        [SerializeField] private Image glowImage;
        [SerializeField] private Image iconImage;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI statusText;
        [SerializeField] private RectTransform progressTrack;
        [SerializeField] private Image progressFill;
        [SerializeField] private Button closeButton;

        private bool runtimeAttached;

        private static float topOffset = 68f;
        private bool isShowing;
        private bool eventRunning;
        private float closeTimer;
        private DisasterType currentType;
        private Color currentColor = FireBorderColor;

        // Felaket bittikten sonra popup birkaç saniye açık kalır; bu sırada dil değişirse metinler bunlarla yeniden kurulur
        private System.Func<string> endedTitleBuilder;
        private System.Func<string> endedStatusBuilder;

        // Uyarı bildirimi (WarningToastText) popup'lar açıkken en alttakinin altına kaydırılır
        private static RectTransform toastRect;
        private static Vector2 toastOriginalPos;
        private static bool toastShifted;

        public bool IsShowing => isShowing;
        public bool IsEventRunning => eventRunning;
        public DisasterType Type => currentType;

        /// <summary>Bu türün popup'ı (henüz oluşturulmadıysa null).</summary>
        public static DisasterPopup Get(DisasterType type)
        {
            return instances.TryGetValue(type, out DisasterPopup popup) && popup != null ? popup : null;
        }

        /// <summary>Sahnedeki (HUD_Canvas altındaki) popup objesinin adı.</summary>
        public static string ObjectNameFor(DisasterType type) => $"DisasterPopup_{type}";

        public static DisasterPopup GetOrCreate(DisasterType type)
        {
            DisasterPopup existing = Get(type);
            if (existing != null) return existing;

            GameObject canvasGo = GameObject.Find("HUD_Canvas");
            if (canvasGo == null)
            {
                Canvas anyCanvas = FindAnyObjectByType<Canvas>();
                if (anyCanvas != null) canvasGo = anyCanvas.rootCanvas.gameObject;
            }
            if (canvasGo == null)
            {
                Debug.LogWarning("[DisasterPopup] HUD_Canvas bulunamadı; felaket popup'ı gösterilemiyor.");
                return null;
            }

            // Sahnede hazır (kapalı) popup varsa onu kullan; yoksa / eksikse yedek olarak kur
            Transform baked = UIStyler.FindDeep(canvasGo.transform, ObjectNameFor(type));
            DisasterPopup popup = baked != null ? baked.GetComponent<DisasterPopup>() : null;
            if (popup == null || popup.closeButton == null || popup.canvasGroup == null)
            {
                Debug.LogWarning($"[DisasterPopup] '{ObjectNameFor(type)}' sahnede hazır değil; çalışma zamanında kuruluyor.");
                popup = BuildInScene(canvasGo.transform, type);
            }

            popup.AttachRuntime(canvasGo.transform);
            instances[type] = popup;
            return popup;
        }

        /// <summary>
        /// Popup hiyerarşisini HUD kökü altında kurar / günceller (idempotent) ve kapalı bırakır.
        /// Editör kurulum aracı sahneye yazmak için çağırır; sahnede yoksa çalışma zamanı yedeği de kullanır.
        /// </summary>
        public static DisasterPopup BuildInScene(Transform canvasRoot, DisasterType type)
        {
            string objectName = ObjectNameFor(type);
            Transform existing = UIStyler.FindDeep(canvasRoot, objectName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(objectName, typeof(RectTransform));
            if (existing == null)
            {
                go.layer = canvasRoot.gameObject.layer;
                go.transform.SetParent(canvasRoot, false);
            }
            UIStyler.GetOrAdd<CanvasGroup>(go);
            DisasterPopup popup = UIStyler.GetOrAdd<DisasterPopup>(go);
            popup.popupType = type;
            popup.Build(canvasRoot);
            return popup;
        }

        /// <summary>Çalışma zamanı bağları: tür rengi, top-bar ofseti, uyarı bildirimi ve kapatma butonu dinleyicisi.</summary>
        private void AttachRuntime(Transform canvasRoot)
        {
            currentType = popupType;
            currentColor = popupType == DisasterType.Fire ? FireBorderColor : PlagueBorderColor;
            if (runtimeAttached) return;
            runtimeAttached = true;

            if (rootRect == null) rootRect = (RectTransform)transform;
            if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();

            Transform topBar = UIStyler.FindDeep(canvasRoot, "TopBar");
            if (topBar is RectTransform topRt)
            {
                float h = topRt.rect.height > 1f ? topRt.rect.height : topRt.sizeDelta.y;
                if (h > 1f) topOffset = h + GapBelowTopBar;
            }

            if (toastRect == null)
            {
                toastRect = UIStyler.FindDeep(canvasRoot, "WarningToastText") as RectTransform;
                toastShifted = false;
            }

            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(HideImmediate);
                closeButton.onClick.AddListener(HideImmediate);
            }
        }

        /// <summary>Maç bittiğinde tüm popup'ları (felaket sürse bile) anında kapatır.</summary>
        public static void ForceHideAll()
        {
            foreach (DisasterPopup popup in new List<DisasterPopup>(instances.Values))
            {
                if (popup != null) popup.HideInternal();
            }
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

        /// <summary>Felaket sürerken metinler her karede yenilenir; bitmişse kayıtlı sağlayıcılarla yeniden yazılır.</summary>
        private void HandleLanguageChanged()
        {
            if (!isShowing || eventRunning) return;
            if (endedTitleBuilder == null && endedStatusBuilder == null) return;

            if (titleText != null && endedTitleBuilder != null) titleText.text = ColorizeTitle(endedTitleBuilder());
            if (statusText != null && endedStatusBuilder != null) statusText.text = endedStatusBuilder();
        }

        private void OnDestroy()
        {
            Loc.LanguageChanged -= HandleLanguageChanged;
            visibleStack.Remove(this);
            if (instances.TryGetValue(currentType, out DisasterPopup registered) && (registered == this || registered == null))
                instances.Remove(currentType);
            if (visibleStack.Count == 0) RestoreToast();
            if (instances.Count == 0) toastRect = null;
        }

        // =====================================================================
        // Oluşturma
        // =====================================================================
        private void Build(Transform canvasRoot)
        {
            rootRect = (RectTransform)transform;
            canvasGroup = GetComponent<CanvasGroup>();

            // Top-bar'ın yüksekliğine göre hemen altına, ortalı yerleştir
            Transform topBar = UIStyler.FindDeep(canvasRoot, "TopBar");
            if (topBar is RectTransform topRt)
            {
                float h = topRt.rect.height > 1f ? topRt.rect.height : topRt.sizeDelta.y;
                if (h > 1f) topOffset = h + GapBelowTopBar;

                // Pause / ayarlar / maç sonucu panelleri popup'ın üzerinde kalsın: top-bar'ın hemen arkasına yerleş
                Transform topLevel = topBar;
                while (topLevel.parent != null && topLevel.parent != canvasRoot) topLevel = topLevel.parent;
                if (topLevel.parent == canvasRoot)
                {
                    transform.SetSiblingIndex(topLevel.GetSiblingIndex() + 1);
                }
            }

            UIStyler.Place(rootRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -topOffset),
                new Vector2(PopupWidth, PopupHeight));

            TMP_FontAsset font = null;
            TMP_Text anyText = canvasRoot.GetComponentInChildren<TMP_Text>(true);
            if (anyText != null) font = anyText.font;

            // Dış parıltı (çerçeve renginde, yumuşak)
            glowImage = UIStyler.EnsureImage(rootRect, "Glow", UITheme.SoftShadow(UIStyler.RadiusLarge, 14), Color.white);
            UIStyler.Stretch(glowImage.rectTransform, -16f, -16f, -16f, -16f);

            // Zemin (tıklamaların oyun dünyasına geçmesini engeller)
            Image bg = UIStyler.EnsureImage(rootRect, "Background", UITheme.Rounded(UIStyler.RadiusMedium),
                UITheme.WithAlpha(UITheme.Surface, 0.97f), raycast: true);
            UIStyler.Stretch(bg.rectTransform);

            // Renkli çerçeve
            Color typeColor = popupType == DisasterType.Fire ? FireBorderColor : PlagueBorderColor;
            borderImage = UIStyler.EnsureImage(rootRect, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium, 3f), typeColor);
            UIStyler.Stretch(borderImage.rectTransform);

            // İkon
            iconImage = UIStyler.EnsureImage(rootRect, "Icon", null, Color.white);
            iconImage.preserveAspect = true;
            UIStyler.Place(iconImage.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, 2f), new Vector2(56f, 56f));

            const float textLeft = 88f;
            const float textRight = 44f;

            titleText = UIStyler.EnsureText(rootRect, "Title", string.Empty, 20f, UITheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft, font);
            RectTransform trt = titleText.rectTransform;
            trt.anchorMin = new Vector2(0f, 1f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.pivot = new Vector2(0.5f, 1f);
            trt.offsetMin = new Vector2(textLeft, -42f);
            trt.offsetMax = new Vector2(-textRight, -12f);
            titleText.enableAutoSizing = true;
            titleText.fontSizeMin = 13f;
            titleText.fontSizeMax = 20f;
            titleText.richText = true;

            statusText = UIStyler.EnsureText(rootRect, "Status", string.Empty, 15f, UITheme.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.MidlineLeft, font);
            RectTransform srt = statusText.rectTransform;
            srt.anchorMin = new Vector2(0f, 1f);
            srt.anchorMax = new Vector2(1f, 1f);
            srt.pivot = new Vector2(0.5f, 1f);
            srt.offsetMin = new Vector2(textLeft, -68f);
            srt.offsetMax = new Vector2(-textRight, -44f);
            statusText.enableAutoSizing = true;
            statusText.fontSizeMin = 11f;
            statusText.fontSizeMax = 15f;

            // İlerleme çubuğu
            Image track = UIStyler.EnsureImage(rootRect, "ProgressTrack", UITheme.Rounded(3), UITheme.SurfaceSunken);
            progressTrack = track.rectTransform;
            progressTrack.anchorMin = new Vector2(0f, 0f);
            progressTrack.anchorMax = new Vector2(1f, 0f);
            progressTrack.pivot = new Vector2(0f, 0f);
            progressTrack.offsetMin = new Vector2(textLeft, 14f);
            progressTrack.offsetMax = new Vector2(-textRight, 20f);

            progressFill = UIStyler.EnsureImage(progressTrack, "Fill", UITheme.Rounded(3), typeColor);
            RectTransform frt = progressFill.rectTransform;
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(0f, 1f);
            frt.pivot = new Vector2(0f, 0.5f);
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;

            // Kapatma butonu: yalnızca felaket bittikten sonra görünür
            Image closeImg = UIStyler.EnsureImage(rootRect, "CloseButton", UITheme.Rounded(UIStyler.RadiusSmall),
                UITheme.WithAlpha(UITheme.SurfaceRaised, 0.95f), raycast: true);
            UIStyler.Place(closeImg.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-10f, -10f), new Vector2(26f, 26f));
            closeButton = UIStyler.GetOrAdd<Button>(closeImg.gameObject);
            closeButton.targetGraphic = closeImg;  // tıklama dinleyicisi AttachRuntime'da eklenir
            TextMeshProUGUI closeLabel = UIStyler.EnsureText(closeImg.rectTransform, "Label", "X", 14f, UITheme.TextSecondary,
                FontStyles.Bold, TextAlignmentOptions.Center, font);
            UIStyler.Stretch(closeLabel.rectTransform);
            closeButton.gameObject.SetActive(false);

            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
            gameObject.SetActive(false);
        }

        // =====================================================================
        // Genel API (DisasterManager)
        // =====================================================================

        public void ShowEvent(string title, string status, float progress01)
        {
            eventRunning = true;
            closeTimer = 0f;
            endedTitleBuilder = null;
            endedStatusBuilder = null;

            borderImage.color = currentColor;
            glowImage.color = UITheme.WithAlpha(currentColor, 0.55f);
            progressFill.color = currentColor;
            ApplyIcon(currentType);

            closeButton.gameObject.SetActive(false);

            // Yığına ekle: yeni popup mevcutların altına, kendi yerinde belirir
            if (!visibleStack.Contains(this))
            {
                visibleStack.Add(this);
                canvasGroup.alpha = 0f;
                rootRect.anchoredPosition = new Vector2(0f, GetTargetY());
            }

            isShowing = true;
            gameObject.SetActive(true);
            canvasGroup.interactable = true;
            canvasGroup.blocksRaycasts = true;
            UpdateToastPosition();

            UpdateEvent(title, status, progress01);
        }

        public void UpdateEvent(string title, string status, float progress01)
        {
            if (titleText != null) titleText.text = ColorizeTitle(title);
            if (statusText != null) statusText.text = status;
            SetProgress(progress01);
        }

        /// <summary>Felaket bitti: son durumu gösterir ve closeDelay saniye sonra popup'ı kendiliğinden kapatır.</summary>
        public void EndEvent(string title, string status, float closeDelay)
        {
            EndEvent(title, status, closeDelay, null, null);
        }

        /// <summary>
        /// Felaket bitti. <paramref name="titleBuilder"/> / <paramref name="statusBuilder"/> verilirse popup açıkken
        /// dil değiştiğinde metinler bunlarla etkin dilde yeniden kurulur.
        /// </summary>
        public void EndEvent(string title, string status, float closeDelay, System.Func<string> titleBuilder, System.Func<string> statusBuilder)
        {
            endedTitleBuilder = titleBuilder;
            endedStatusBuilder = statusBuilder;
            eventRunning = false;
            UpdateEvent(title, status, 1f);
            closeTimer = Mathf.Max(0f, closeDelay);
            closeButton.gameObject.SetActive(true);
        }

        /// <summary>Kapatma butonu: yalnızca felaket bittikten sonra çalışır (felaket sürerken popup kapatılamaz).</summary>
        public void HideImmediate()
        {
            if (eventRunning)
                return;

            HideInternal();
        }

        private void HideInternal()
        {
            eventRunning = false;
            isShowing = false;
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
            visibleStack.Remove(this);
            UpdateToastPosition();
            gameObject.SetActive(false);
        }

        // =====================================================================
        // Çalışma zamanı
        // =====================================================================

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            // Yığındaki yerine doğru kay (üstteki popup kapanınca bu yukarı çıkar)
            Vector2 pos = rootRect.anchoredPosition;
            float targetY = GetTargetY();
            if (Mathf.Abs(pos.y - targetY) > 0.5f)
            {
                pos.y = Mathf.Lerp(pos.y, targetY, 1f - Mathf.Exp(-SlideSpeed * dt));
                rootRect.anchoredPosition = pos;
            }
            else if (pos.y != targetY)
            {
                rootRect.anchoredPosition = new Vector2(pos.x, targetY);
            }

            if (isShowing)
            {
                canvasGroup.alpha = Mathf.MoveTowards(canvasGroup.alpha, 1f, dt * FadeSpeed);

                if (eventRunning)
                {
                    // Çerçeve felaket sürerken hafifçe nabız gibi atar
                    float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f);
                    glowImage.color = UITheme.WithAlpha(currentColor, 0.35f + 0.35f * pulse);
                }
                else
                {
                    glowImage.color = UITheme.WithAlpha(currentColor, 0.3f);
                    closeTimer -= dt;
                    if (closeTimer <= 0f)
                    {
                        isShowing = false;
                    }
                }
            }
            else
            {
                canvasGroup.alpha = Mathf.MoveTowards(canvasGroup.alpha, 0f, dt * FadeSpeed);
                if (canvasGroup.alpha <= 0.001f)
                {
                    HideInternal();
                }
            }
        }

        private void SetProgress(float progress01)
        {
            if (progressFill == null || progressTrack == null) return;
            float p = Mathf.Clamp01(progress01);
            RectTransform frt = progressFill.rectTransform;
            frt.anchorMax = new Vector2(p, 1f);
            progressFill.enabled = p > 0.001f;
        }

        private string ColorizeTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return string.Empty;

            // "There is a fire! Loss: ..." -> başlığın ilk cümlesi çerçeve renginde ("Loss:" etkin dilde aranır)
            int split = title.IndexOf(Loc.T("Loss:"), System.StringComparison.Ordinal);
            if (split <= 0) split = title.IndexOf("Loss:", System.StringComparison.Ordinal);
            string accentHex = ColorUtility.ToHtmlStringRGB(UITheme.Lighten(currentColor, 0.25f));
            if (split <= 0)
            {
                return $"<color=#{accentHex}>{title}</color>";
            }

            string head = title.Substring(0, split).TrimEnd();
            string tail = title.Substring(split);
            return $"<color=#{accentHex}>{head}</color> {tail}";
        }

        private void ApplyIcon(DisasterType type)
        {
            if (iconImage == null) return;

            Sprite sprite = null;
            Color color = Color.white;

            if (type == DisasterType.Fire)
            {
                ThemeData theme = GameModeController.CurrentTheme;
                sprite = theme != null ? theme.FireSprite : null;
                if (sprite == null)
                {
                    sprite = UITheme.RadialGlow();
                    color = UITheme.Lighten(FireBorderColor, 0.2f);
                }
            }
            else
            {
                // Kafatası bayrağı (DisasterManager.plagueIcon); atanmamışsa yeşil elmas
                sprite = DisasterManager.Instance != null ? DisasterManager.Instance.PlagueIcon : null;
                if (sprite == null)
                {
                    sprite = UITheme.Diamond();
                    color = UITheme.Lighten(PlagueBorderColor, 0.35f);
                }
            }

            UIStyler.SetSprite(iconImage, sprite);
            iconImage.preserveAspect = true;
            iconImage.color = color;
        }

        /// <summary>Popup'ın yığındaki sırasına göre hedef dikey konumu.</summary>
        private float GetTargetY()
        {
            int index = visibleStack.IndexOf(this);
            if (index < 0) index = 0;
            return -(topOffset + index * (PopupHeight + StackGap));
        }

        /// <summary>Uyarı bildirimini görünür popup'ların en altının altına kaydırır; popup kalmadıysa eski yerine döndürür.</summary>
        private static void UpdateToastPosition()
        {
            int count = visibleStack.Count;
            if (count == 0)
            {
                RestoreToast();
                return;
            }

            if (toastRect == null || toastRect.anchorMin.y < 0.99f) return;

            if (!toastShifted)
            {
                toastOriginalPos = toastRect.anchoredPosition;
            }

            float stackBottom = topOffset + count * PopupHeight + (count - 1) * StackGap;
            float toastHalfHeight = toastRect.rect.height * (1f - toastRect.pivot.y);
            float y = -(stackBottom + 14f + toastHalfHeight);
            if (y < toastOriginalPos.y)
            {
                toastRect.anchoredPosition = new Vector2(toastOriginalPos.x, y);
                toastShifted = true;
            }
        }

        private static void RestoreToast()
        {
            if (!toastShifted || toastRect == null) return;
            toastRect.anchoredPosition = toastOriginalPos;
            toastShifted = false;
        }
    }
}
