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

        /// <summary>Pasif sekme zemini (ikonlar koyu lacivert olduğu için zemin açık renktir); aktif sekme vurgu rengidir.</summary>
        public static Color InactiveTabColor => UITheme.TextSecondary;
        public static Color ActiveTabColor => UITheme.Accent;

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
        /// Kare ikon sekmesi: açık renkli yuvarlak zemin (aktifken vurgu rengi) + kullanıcı ikonu +
        /// sağ üstte okunmamış mesaj rozeti. Zemin rengini oyunda ChatPanelController değiştirir.
        /// </summary>
        private static void BuildIconTab(RectTransform rail, string name, Sprite icon, float y, TMP_FontAsset font)
        {
            RectTransform tab = UIStyler.EnsureRect(rail, name);
            UIStyler.Place(tab, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(TabButtonSize, TabButtonSize));

            Image bg = UIStyler.GetOrAdd<Image>(tab.gameObject);
            UIStyler.SetSprite(bg, UITheme.Rounded(UIStyler.RadiusMedium));
            bg.color = InactiveTabColor;
            bg.raycastTarget = true;

            Button b = UIStyler.GetOrAdd<Button>(tab.gameObject);
            b.targetGraphic = bg;
            b.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = ColorBlock.defaultColorBlock;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.9f, 0.9f, 0.9f, 1f);
            cb.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            cb.selectedColor = Color.white;
            cb.fadeDuration = 0.08f;
            b.colors = cb;

            Image border = UIStyler.EnsureImage(tab, "Frame", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f), UITheme.WithAlpha(Color.white, 0.35f));
            UIStyler.Stretch(border.rectTransform);

            Image iconImg = UIStyler.EnsureImage(tab, "Icon", icon, Color.white);
            iconImg.preserveAspect = true;
            iconImg.enabled = icon != null;
            UIStyler.Stretch(iconImg.rectTransform, 9f, 9f, 9f, 9f);

            // Seçili sekme yalnızca zemin rengiyle (altın) belirtilir; önceki sürümdeki yan çubuk kaldırılır
            UIStyler.RemoveChild(tab, "ActiveBar");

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

        /// <summary>Onay bekleyen plan kartı: başlık, aksiyonlar, güven, Onayla / Reddet ve sonuç satırı.</summary>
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

            CardText(root, "Title", "AI Plan - waiting for your approval", 14f, UITheme.Accent, FontStyles.Bold, font);
            CardText(root, "Body", "[1] Train 3 Spearman", 14f, UITheme.TextPrimary, FontStyles.Normal, font);
            CardText(root, "Footer", "Confidence: 80%", 12f, UITheme.TextMuted, FontStyles.Italic, font);

            RectTransform buttons = UIStyler.EnsureRect(root, "Buttons");
            HorizontalLayoutGroup hlg = UIStyler.GetOrAdd<HorizontalLayoutGroup>(buttons.gameObject);
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            LayoutElement rowLe = UIStyler.GetOrAdd<LayoutElement>(buttons.gameObject);
            rowLe.preferredHeight = 32f;
            rowLe.minHeight = 32f;

            Button approve = BuildButton(buttons, "ApproveButton", "Approve", UIButtonStyle.Success, 14f, font);
            LayoutElement ale = UIStyler.GetOrAdd<LayoutElement>(approve.gameObject);
            ale.preferredWidth = 130f;
            Button reject = BuildButton(buttons, "RejectButton", "Reject", UIButtonStyle.Danger, 14f, font);
            LayoutElement rle = UIStyler.GetOrAdd<LayoutElement>(reject.gameObject);
            rle.preferredWidth = 110f;

            TextMeshProUGUI result = CardText(root, "Result", string.Empty, 13f, UITheme.TextPrimary, FontStyles.Normal, font);
            result.gameObject.SetActive(false);
            result.transform.SetAsLastSibling();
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
