using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Alt paneldeki sohbet alanının (ChatPanel) ve prefab şablonlarının (ChatMessage, AiPlanCard) görünümünü ve
    /// obje yapısını kurar. HUDStyler.Apply üzerinden editör aracında (Tools/RTS/Setup Chat Panel veya
    /// Apply UI Theme To Scenes) çalışır ve sahneye / prefab'a kaydedilir; oyun sırasında çağrılmaz.
    /// Tüm metotlar idempotenttir: tekrar çalıştırıldığında mevcut objeleri günceller.
    /// </summary>
    public static class ChatPanelStyler
    {
        public const string PanelName = "ChatPanel";
        public const string TabRailName = "ChatTabRail";

        // Alt panel yerleşimi (1920 referans genişlik): Minimap 18-232, SelectionInfo 250-730, CommandPanel 746-1170,
        // sekme ikon şeridi 1186-1242, ChatPanel 1250 → sağ kenar - 18 (ekran genişliğine göre esner).
        public const float CommandPanelX = 746f;
        public const float TabRailX = 1186f;
        public const float TabRailWidth = 56f;
        public const float ChatLeft = 1250f;
        private const float TabButtonSize = 52f;

        /// <summary>Sekme ikonları (Assets/Art/UI/Icons). Editör aracı Build'den önce atar; boşsa ikon gösterilmez.</summary>
        public static Sprite PlayerTabIcon;
        public static Sprite AiTabIcon;

        /// <summary>
        /// Sekme butonlarının renk kaynağı (Assets/Resources/HudStyle.asset). Editör aracı Build'den önce atar;
        /// boşsa HudStyle.Load() kullanılır. Renkler sabit kodlanmaz.
        /// </summary>
        public static HudStyle TabHudStyle;

        /// <summary>Son çalıştırmada sekme butonlarından kaldırılan çizgi / kenarlık kaynakları (Console raporu için).</summary>
        public static readonly List<string> LastTabCleanup = new List<string>();

        /// <summary>Butonun yanında / çevresinde çizgi oluşturabilecek eski çocuk objeler (kaldırılır).</summary>
        private static readonly string[] LineChildNames =
        {
            "Frame", "Border", "Line", "Divider", "Underline", "Indicator", "Highlight", "ActiveBar", "Label", "Shine", "Selected", "Outline"
        };

        public static RectTransform Build(RectTransform bottomPanel, TMP_FontAsset font)
        {
            if (bottomPanel == null) return null;

            // ---------------- sohbet panelinin solunda dikey sekme şeridi (Oyuncu / AI Komutan ikonları)
            RectTransform rail = UIStyler.EnsureRect(bottomPanel, TabRailName);
            UIStyler.Place(rail, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(TabRailX, -4f), new Vector2(TabRailWidth, 214f));
            float gap = 12f;
            float top = -(214f - (TabButtonSize * 2f + gap)) * 0.5f;
            BuildIconTab(rail, "PlayerTabButton", PlayerTabIcon, top, font);
            BuildIconTab(rail, "AiTabButton", AiTabIcon, top - TabButtonSize - gap, font);
            AddStatusDot(rail.Find("AiTabButton"));

            RectTransform panel = UIStyler.EnsureRect(bottomPanel, PanelName);
            panel.anchorMin = new Vector2(0f, 0.5f);
            panel.anchorMax = new Vector2(1f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.offsetMin = new Vector2(ChatLeft, -111f);
            panel.offsetMax = new Vector2(-18f, 103f);
            DecorateInset(panel);

            // Eski sürümdeki metinli sekme başlığı kaldırılır
            UIStyler.RemoveChild(panel, "Header");
            UIStyler.RemoveChild(panel, "HeaderDivider");

            // ---------------- iki günlük (yalnızca biri açık)
            BuildLog(panel, "PlayerLog").gameObject.SetActive(false);
            BuildLog(panel, "AiLog").gameObject.SetActive(true);

            // ---------------- giriş satırı
            RectTransform row = UIStyler.EnsureRect(panel, "InputRow");
            row.anchorMin = new Vector2(0f, 0f);
            row.anchorMax = new Vector2(1f, 0f);
            row.pivot = new Vector2(0.5f, 0f);
            row.offsetMin = new Vector2(10f, 8f);
            row.offsetMax = new Vector2(-10f, 44f);

            TMP_InputField input = BuildInput(row, font);
            RectTransform irt = (RectTransform)input.transform;
            irt.anchorMin = Vector2.zero;
            irt.anchorMax = Vector2.one;
            irt.pivot = new Vector2(0.5f, 0.5f);
            irt.offsetMin = Vector2.zero;
            irt.offsetMax = new Vector2(-98f, 0f);

            Button send = BuildButton(row, "SendButton", "Send", UIButtonStyle.Primary, 14f, font);
            UIStyler.Place((RectTransform)send.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(90f, 36f));

            return panel;
        }

        private static void DecorateInset(RectTransform rt)
        {
            Image body = UIStyler.EnsureImage(rt, "InsetBody", UITheme.Rounded(UIStyler.RadiusMedium), UITheme.WithAlpha(UITheme.SurfaceRaised, 0.55f));
            UIStyler.Stretch(body.rectTransform);
            body.transform.SetAsFirstSibling();
            Image border = UIStyler.EnsureImage(rt, "InsetBorder", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f), UITheme.Border);
            UIStyler.Stretch(border.rectTransform);
            border.transform.SetSiblingIndex(1);
        }

        /// <summary>
        /// Kare ikon sekmesi (AI / Oyuncu sohbeti geçişi): HUD renginde düz yuvarlak zemin + ayrı çocuk Image'da beyaz ikon +
        /// sağ üstte okunmamış mesaj rozeti. Çizgi, kenarlık, Outline/Shadow veya sarı renk YOKTUR; aktif sekme yalnızca
        /// zeminin biraz açık tonu ve tam opak ikonla belli olur (HudTabButtonVisual). Button.transition = None ve
        /// Navigation = None: renkler doğrudan HudStyle'dan gelir, tıklamadan sonra seçim vurgusu kalmaz.
        /// </summary>
        private static void BuildIconTab(RectTransform rail, string name, Sprite icon, float y, TMP_FontAsset font)
        {
            HudStyle style = TabHudStyle != null ? TabHudStyle : HudStyle.Load();
            RectTransform tab = UIStyler.EnsureRect(rail, name);
            UIStyler.Place(tab, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(TabButtonSize, TabButtonSize));

            // ---- çizgi / kenarlık kaynaklarını temizle
            foreach (string childName in LineChildNames)
            {
                if (tab.Find(childName) != null)
                {
                    UIStyler.RemoveChild(tab, childName);
                    LastTabCleanup.Add($"{name}/{childName} (child object)");
                }
            }
            foreach (Shadow fx in tab.GetComponentsInChildren<Shadow>(true)) // Outline, Shadow'dan türer
            {
                LastTabCleanup.Add($"{name}: {fx.GetType().Name} on '{fx.gameObject.name}'");
                Object.DestroyImmediate(fx);
            }
            UIHoverFx hover = tab.GetComponent<UIHoverFx>();
            if (hover != null)
            {
                LastTabCleanup.Add($"{name}: UIHoverFx (border hover tint)");
                Object.DestroyImmediate(hover);
            }

            // ---- zemin: düz, kenarsız yuvarlak sprite; renk HUD panel rengi (beyaz değil)
            Image bg = UIStyler.GetOrAdd<Image>(tab.gameObject);
            UIStyler.SetSprite(bg, UITheme.Rounded(UIStyler.RadiusMedium));
            bg.color = style.panelColor;
            bg.raycastTarget = true;

            Button b = UIStyler.GetOrAdd<Button>(tab.gameObject);
            b.targetGraphic = bg;
            b.transition = Selectable.Transition.None;
            b.colors = style.ToColorBlock();
            Navigation nav = b.navigation;
            nav.mode = Navigation.Mode.None;
            b.navigation = nav;

            // ---- ikon: ayrı çocuk Image, beyaz, oran korunur, tıklamayı engellemez
            Image iconImg = UIStyler.EnsureImage(tab, "Icon", icon, Color.white);
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;
            iconImg.enabled = icon != null;
            UIStyler.Stretch(iconImg.rectTransform, 12f, 12f, 12f, 12f);
            iconImg.transform.SetAsFirstSibling();

            HudTabButtonVisual visual = UIStyler.GetOrAdd<HudTabButtonVisual>(tab.gameObject);
            visual.Configure(bg, iconImg, style);

            Image badge = UIStyler.EnsureImage(tab, "UnreadBadge", UITheme.Rounded(9), UITheme.Danger);
            UIStyler.Place(badge.rectTransform, new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-4f, -4f), new Vector2(20f, 18f));
            TextMeshProUGUI count = UIStyler.EnsureText(badge.transform, "Count", "1", 11f, Color.white,
                FontStyles.Bold, TextAlignmentOptions.Center, font);
            UIStyler.Stretch(count.rectTransform);
            badge.gameObject.SetActive(false);
            badge.transform.SetAsLastSibling();
        }

        /// <summary>AI sekmesinin sağ altında AI Komutan'ın hazır olup olmadığını gösteren küçük durum noktası.</summary>
        private static void AddStatusDot(Transform aiTab)
        {
            if (aiTab == null) return;
            Image ring = UIStyler.EnsureImage(aiTab, "StatusDot", UITheme.Rounded(7), UITheme.SurfaceSunken);
            UIStyler.Place(ring.rectTransform, new Vector2(1f, 0f), new Vector2(0.5f, 0.5f), new Vector2(-5f, 5f), new Vector2(15f, 15f));
            Image dot = UIStyler.EnsureImage(ring.transform, "Fill", UITheme.Rounded(5), UITheme.TextMuted);
            UIStyler.Stretch(dot.rectTransform, 2.5f, 2.5f, 2.5f, 2.5f);
            ring.transform.SetSiblingIndex(aiTab.childCount - 2); // rozetin altında
        }

        private static ScrollRect BuildLog(RectTransform panel, string name)
        {
            RectTransform log = UIStyler.EnsureRect(panel, name);
            UIStyler.Stretch(log, 10f, 8f, 10f, 50f);

            // ScrollRect fare tekerleği / sürükleme olaylarını alabilsin diye görünmez bir raycast hedefi
            Image hit = UIStyler.GetOrAdd<Image>(log.gameObject);
            hit.sprite = null;
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;

            RectTransform viewport = UIStyler.EnsureRect(log, "Viewport");
            UIStyler.Stretch(viewport);
            UIStyler.GetOrAdd<RectMask2D>(viewport.gameObject);

            RectTransform content = UIStyler.EnsureRect(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = new Vector2(0f, content.offsetMin.y);
            content.offsetMax = new Vector2(-6f, 0f);
            content.anchoredPosition = Vector2.zero;

            VerticalLayoutGroup vlg = UIStyler.GetOrAdd<VerticalLayoutGroup>(content.gameObject);
            vlg.padding = new RectOffset(2, 2, 2, 4);
            vlg.spacing = 5f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter fitter = UIStyler.GetOrAdd<ContentSizeFitter>(content.gameObject);
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = UIStyler.GetOrAdd<ScrollRect>(log.gameObject);
            sr.viewport = viewport;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 24f;
            sr.inertia = false;
            return sr;
        }

        private static TMP_InputField BuildInput(RectTransform row, TMP_FontAsset font)
        {
            RectTransform root = UIStyler.EnsureRect(row, "ChatInput");
            Image bg = UIStyler.GetOrAdd<Image>(root.gameObject);
            bg.raycastTarget = true;

            RectTransform area = UIStyler.EnsureRect(root, "Text Area");
            UIStyler.Stretch(area, 12f, 2f, 12f, 2f);
            UIStyler.GetOrAdd<RectMask2D>(area.gameObject);

            TextMeshProUGUI placeholder = UIStyler.EnsureText(area, "Placeholder", "Ask the AI Commander... (Enter)", 15f,
                UITheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.MidlineLeft, font);
            UIStyler.Stretch(placeholder.rectTransform);
            TextMeshProUGUI text = UIStyler.EnsureText(area, "Text", string.Empty, 15f, UITheme.TextPrimary,
                FontStyles.Normal, TextAlignmentOptions.MidlineLeft, font);
            UIStyler.Stretch(text.rectTransform);
            text.richText = false; // yazılan metin etiket olarak yorumlanmaz

            TMP_InputField field = UIStyler.GetOrAdd<TMP_InputField>(root.gameObject);
            field.textViewport = area;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.targetGraphic = bg;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.characterLimit = 200;
            field.richText = false;
            field.restoreOriginalTextOnEscape = false;
            field.onFocusSelectAll = false;
            if (font != null) field.fontAsset = font;
            UIStyler.StyleInput(field, 15f);
            if (field.textViewport != null) UIStyler.Stretch(field.textViewport, 12f, 2f, 12f, 2f);
            return field;
        }

        private static Button BuildButton(Transform parent, string name, string label, UIButtonStyle style, float fontSize, TMP_FontAsset font)
        {
            RectTransform rt = UIStyler.EnsureRect(parent, name);
            Image img = UIStyler.GetOrAdd<Image>(rt.gameObject);
            img.raycastTarget = true;
            Button b = UIStyler.GetOrAdd<Button>(rt.gameObject);
            b.targetGraphic = img;
            TextMeshProUGUI t = UIStyler.EnsureText(rt, "Label", label, fontSize, UITheme.TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.Center, font);
            UIStyler.Stretch(t.rectTransform, 4f, 0f, 4f, 0f);
            UIStyler.StyleButton(b, style, fontSize, UIStyler.RadiusSmall + 2, false);
            return b;
        }

        // =====================================================================================
        // Prefab şablonları (editör aracı prefab dosyasına kaydeder)
        // =====================================================================================

        /// <summary>Tek satırlık sohbet mesajı: yalnızca kaydırılabilir, sarmalanan bir TMP metni.</summary>
        public static void StyleMessageTemplate(GameObject go, TMP_FontAsset font)
        {
            if (go == null) return;
            UIStyler.GetOrAdd<RectTransform>(go);
            TextMeshProUGUI t = UIStyler.GetOrAdd<TextMeshProUGUI>(go);
            if (font != null) t.font = font;
            t.text = "<b>Name</b>  message";
            UIStyler.StyleText(t, 15f, UITheme.TextPrimary);
            t.alignment = TextAlignmentOptions.TopLeft;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.richText = true;
            t.lineSpacing = 2f;
        }

        public const string PlanRowTemplateName = "RowTemplate";

        /// <summary>
        /// Plan kartı (prefab): başlık, madde satırları (her satırda işaret kutucuğu + özet / maliyet / gerekçe),
        /// "Tümünü seç / Temizle", danışma notu, güven, "Seçilenleri Uygula / Reddet / Neden?", gerekçe paneli ve sonuç.
        /// Satırlar oyunda RowTemplate'ten kopyalanır (madde sayısı plana göre değişir).
        /// </summary>
        public static void StylePlanCardTemplate(GameObject go, TMP_FontAsset font)
        {
            if (go == null) return;
            Transform root = go.transform;
            Image bg = UIStyler.GetOrAdd<Image>(go);
            UIStyler.SetSprite(bg, UITheme.Rounded(UIStyler.RadiusMedium));
            bg.color = UITheme.WithAlpha(UITheme.SurfaceSunken, 0.95f);
            bg.raycastTarget = true;

            Image border = UIStyler.EnsureImage(root, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f), UITheme.WithAlpha(UITheme.Accent, 0.7f));
            UIStyler.Stretch(border.rectTransform);
            UIStyler.GetOrAdd<LayoutElement>(border.gameObject).ignoreLayout = true;
            border.transform.SetAsFirstSibling();

            VerticalLayoutGroup vlg = UIStyler.GetOrAdd<VerticalLayoutGroup>(go);
            vlg.padding = new RectOffset(12, 12, 8, 10);
            vlg.spacing = 5f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Eski sürümün tek metinli gövdesi ve "Onayla" butonu kaldırılır
            UIStyler.RemoveChild(root, "Body");

            int order = 1;
            CardText(root, "Title", "AI Plan - select the items to apply", 14f, UITheme.Accent, FontStyles.Bold, font).transform.SetSiblingIndex(order++);

            // ---- madde satırları
            RectTransform rows = UIStyler.EnsureRect(root, "Rows");
            rows.SetSiblingIndex(order++);
            VerticalLayoutGroup rowsLayout = UIStyler.GetOrAdd<VerticalLayoutGroup>(rows.gameObject);
            rowsLayout.spacing = 4f;
            rowsLayout.childAlignment = TextAnchor.UpperLeft;
            rowsLayout.childControlWidth = true;
            rowsLayout.childControlHeight = true;
            rowsLayout.childForceExpandWidth = true;
            rowsLayout.childForceExpandHeight = false;

            RectTransform row = UIStyler.EnsureRect(rows, PlanRowTemplateName);
            HorizontalLayoutGroup rowLayout = UIStyler.GetOrAdd<HorizontalLayoutGroup>(row.gameObject);
            rowLayout.spacing = 8f;
            rowLayout.childAlignment = TextAnchor.UpperLeft;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = false;

            Toggle check = UIStyler.EnsureCheckbox(row, "Check", 20f);
            LayoutElement checkLe = UIStyler.GetOrAdd<LayoutElement>(check.gameObject);
            checkLe.minWidth = checkLe.preferredWidth = 20f;
            checkLe.minHeight = checkLe.preferredHeight = 20f;
            check.isOn = false;
            check.transform.SetAsFirstSibling();

            TextMeshProUGUI rowText = CardText(row, "Text", "[1] Train 4 Spearman  (240F 80G)", 14f, UITheme.TextPrimary, FontStyles.Normal, font);
            LayoutElement textLe = UIStyler.GetOrAdd<LayoutElement>(rowText.gameObject);
            textLe.flexibleWidth = 1f;
            rowText.transform.SetAsLastSibling();
            row.gameObject.SetActive(false);

            // ---- tümünü seç / temizle
            RectTransform select = ButtonRow(root, "SelectRow", 24f);
            select.SetSiblingIndex(order++);
            SizedButton(select, "SelectAllButton", "Select all", UIButtonStyle.Ghost, 12f, 100f, font);
            SizedButton(select, "ClearButton", "Clear", UIButtonStyle.Ghost, 12f, 80f, font);

            CardText(root, "AdviceNote", "In this room AI plans are shown as suggestions only.", 13f, UITheme.Warning, FontStyles.Italic, font)
                .transform.SetSiblingIndex(order++);
            CardText(root, "Footer", "Confidence: 80%", 12f, UITheme.TextMuted, FontStyles.Italic, font).transform.SetSiblingIndex(order++);

            // ---- karar butonları
            RectTransform buttons = ButtonRow(root, "Buttons", 32f);
            buttons.SetSiblingIndex(order++);
            UIStyler.RemoveChild(buttons, "ApproveButton");
            SizedButton(buttons, "ApplyButton", "Apply Selected", UIButtonStyle.Success, 14f, 170f, font).transform.SetSiblingIndex(0);
            SizedButton(buttons, "RejectButton", "Reject", UIButtonStyle.Danger, 14f, 100f, font).transform.SetSiblingIndex(1);
            SizedButton(buttons, "WhyButton", "Why?", UIButtonStyle.Secondary, 14f, 80f, font).transform.SetSiblingIndex(2);

            TextMeshProUGUI why = CardText(root, "WhyText", string.Empty, 12f, UITheme.TextSecondary, FontStyles.Normal, font);
            why.transform.SetSiblingIndex(order++);
            why.gameObject.SetActive(false);

            TextMeshProUGUI result = CardText(root, "Result", string.Empty, 13f, UITheme.TextPrimary, FontStyles.Normal, font);
            result.gameObject.SetActive(false);
            result.transform.SetAsLastSibling();
        }

        private static RectTransform ButtonRow(Transform root, string name, float height)
        {
            RectTransform r = UIStyler.EnsureRect(root, name);
            HorizontalLayoutGroup hlg = UIStyler.GetOrAdd<HorizontalLayoutGroup>(r.gameObject);
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            LayoutElement le = UIStyler.GetOrAdd<LayoutElement>(r.gameObject);
            le.preferredHeight = height;
            le.minHeight = height;
            return r;
        }

        private static Button SizedButton(Transform parent, string name, string label, UIButtonStyle style, float fontSize, float width, TMP_FontAsset font)
        {
            Button b = BuildButton(parent, name, label, style, fontSize, font);
            LayoutElement le = UIStyler.GetOrAdd<LayoutElement>(b.gameObject);
            le.preferredWidth = width;
            Navigation nav = b.navigation;
            nav.mode = Navigation.Mode.None;
            b.navigation = nav;
            return b;
        }

        private static TextMeshProUGUI CardText(Transform root, string name, string text, float size, Color color, FontStyles style, TMP_FontAsset font)
        {
            TextMeshProUGUI t = UIStyler.EnsureText(root, name, text, size, color, style, TextAlignmentOptions.TopLeft, font);
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.richText = true;
            return t;
        }
    }
}
