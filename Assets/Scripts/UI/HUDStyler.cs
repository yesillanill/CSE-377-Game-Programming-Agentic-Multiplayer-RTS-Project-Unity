using RTS.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Oyun içi HUD_Canvas arayüzünü (üst kaynak barı, alt panel, seçim kartı, komut paneli,
    /// duraklat / maç sonucu / ayarlar pencereleri) çalışma zamanında yeniden stillendirir.
    /// Vurgu rengi aktif oyun moduna göre seçilir (Medieval: altın, Sci-Fi: camgöbeği).
    /// </summary>
    public static class HUDStyler
    {
        private const string MarkerName = "__HUDStyled";

        public const string PortraitFrameName = "PortraitFrame";
        public const string PortraitBackdropName = "PortraitBackdrop";

        public static void Apply(Transform root)
        {
            // Editör aracından tekrar tekrar çalıştırılabilir (idempotent); mevcut objeler güncellenir.
            if (root == null)
                return;

            UIStyler.RemoveChild(root, MarkerName);

            // Görünüm sahneye kaydedildiği için vurgu rengi sabittir (her iki modda da altın).
            UITheme.Accent = UITheme.Gold;
            TMP_FontAsset font = FindFont(root);

            StyleTopBar(UIStyler.FindDeep(root, "TopBar") as RectTransform, font);
            StyleBottomPanel(UIStyler.FindDeep(root, "BottomPanel") as RectTransform, font);
            StylePausePanel(UIStyler.FindDeep(root, "PausePanel") as RectTransform, font);
            StyleMatchResultPanel(UIStyler.FindDeep(root, "MatchResultPanel") as RectTransform, font);
            MainMenuStyler.StyleSettingsPanel(UIStyler.FindDeep(root, "SettingsPanel") as RectTransform, font);
            StyleSelectionBox(UIStyler.FindDeep(root, "SelectionBox"));
            StyleFloatingTexts(root);

            // HUD'daki sabit metinlere (Paused, Resume, Leave Match, Match Over...) çeviri bileşeni kalıcı olarak eklenir
            RTS.Localization.LocalizedTextAttacher.Attach(root);
        }

        // =====================================================================
        // Üst bar
        // =====================================================================
        private static void StyleTopBar(RectTransform bar, TMP_FontAsset font)
        {
            if (bar == null) return;

            bar.sizeDelta = new Vector2(bar.sizeDelta.x, 58f);
            Image img = bar.GetComponent<Image>();
            if (img != null)
            {
                UIStyler.SetSprite(img, UITheme.VerticalGradient(
                    UITheme.WithAlpha(UITheme.Hex("171E2B"), 0.97f),
                    UITheme.WithAlpha(UITheme.Hex("0B0F16"), 0.97f)));
                img.color = Color.white;
            }

            Image line = UIStyler.EnsureImage(bar, "BottomLine", UITheme.HorizontalFade(), UITheme.WithAlpha(UITheme.Accent, 0.6f));
            IgnoreLayout(line.gameObject);
            RectTransform lrt = line.rectTransform;
            lrt.anchorMin = new Vector2(0f, 0f);
            lrt.anchorMax = new Vector2(1f, 0f);
            lrt.pivot = new Vector2(0.5f, 0f);
            lrt.offsetMin = Vector2.zero;
            lrt.offsetMax = new Vector2(0f, 2f);

            HorizontalLayoutGroup hlg = bar.GetComponent<HorizontalLayoutGroup>();
            if (hlg != null)
            {
                hlg.padding = new RectOffset(20, 20, 0, 0);
                hlg.spacing = 12f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
            }

            StyleResourceChip(bar, "WoodGroup");
            StyleResourceChip(bar, "FoodGroup");
            StyleResourceChip(bar, "GoldGroup");
            StyleResourceChip(bar, "PopulationGroup");
            StyleResourceChip(bar, "PopGroup");

            Transform pauseTr = bar.Find("PauseButton");
            if (pauseTr != null)
            {
                IgnoreLayout(pauseTr.gameObject);
                UIStyler.Place((RectTransform)pauseTr, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(112f, 38f));
                UIStyler.StyleButton(pauseTr.GetComponent<Button>(), UIButtonStyle.Secondary, 15f, UIStyler.RadiusSmall + 2);
                MainMenuStyler.FitButtonLabel(pauseTr.GetComponent<Button>(), 11f, 15f);
            }

            // Üst bardaki "Mode: ..." etiketi kullanılmıyor (oyun modu zaten belli); önceden eklendiyse kaldırılır
            UIStyler.RemoveChild(bar, "ModeStatusText");
        }

        private static void StyleResourceChip(Transform bar, string groupName)
        {
            Transform grp = bar.Find(groupName);
            if (grp == null) return;

            RectTransform rt = (RectTransform)grp;
            rt.sizeDelta = new Vector2(168f, 40f);

            Image chip = UIStyler.GetOrAdd<Image>(grp.gameObject);
            UIStyler.SetSprite(chip, UITheme.Rounded(UIStyler.RadiusMedium));
            chip.color = UITheme.WithAlpha(UITheme.SurfaceRaised, 0.92f);
            chip.raycastTarget = false;

            Image border = UIStyler.EnsureImage(grp, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f), UITheme.Border);
            IgnoreLayout(border.gameObject);
            UIStyler.Stretch(border.rectTransform);
            border.transform.SetAsFirstSibling();

            HorizontalLayoutGroup hlg = grp.GetComponent<HorizontalLayoutGroup>();
            if (hlg != null)
            {
                hlg.padding = new RectOffset(8, 12, 0, 0);
                hlg.spacing = 8f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
            }

            Transform icon = grp.Find("Icon");
            if (icon != null)
            {
                ((RectTransform)icon).sizeDelta = new Vector2(30f, 30f);
                Image iconImg = icon.GetComponent<Image>();
                if (iconImg != null)
                {
                    iconImg.preserveAspect = true;
                    iconImg.raycastTarget = false;
                }
            }

            Transform value = grp.Find("Value");
            if (value != null)
            {
                ((RectTransform)value).sizeDelta = new Vector2(112f, 34f);
                TMP_Text t = value.GetComponent<TMP_Text>();
                if (t != null)
                {
                    UIStyler.StyleText(t, 22f, UITheme.TextPrimary, FontStyles.Bold);
                    t.alignment = TextAlignmentOptions.MidlineLeft;
                    t.textWrappingMode = TextWrappingModes.NoWrap;
                }
            }
        }

        // =====================================================================
        // Alt panel (minimap, seçim kartı, çoklu seçim, komutlar)
        // =====================================================================
        private static void StyleBottomPanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            Image img = panel.GetComponent<Image>();
            if (img != null)
            {
                UIStyler.SetSprite(img, UITheme.VerticalGradient(
                    UITheme.WithAlpha(UITheme.Hex("141A26"), 0.97f),
                    UITheme.WithAlpha(UITheme.Hex("090C12"), 0.98f)));
                img.color = Color.white;
            }

            Image topLine = UIStyler.EnsureImage(panel, "TopLine", UITheme.HorizontalFade(), UITheme.WithAlpha(UITheme.Accent, 0.55f));
            RectTransform tl = topLine.rectTransform;
            tl.anchorMin = new Vector2(0f, 1f);
            tl.anchorMax = new Vector2(1f, 1f);
            tl.pivot = new Vector2(0.5f, 1f);
            tl.offsetMin = new Vector2(0f, -2f);
            tl.offsetMax = Vector2.zero;
            topLine.transform.SetAsFirstSibling();

            StyleMinimap(UIStyler.FindDeep(panel, "MinimapFrame") as RectTransform);
            StyleSelectionInfo(UIStyler.FindDeep(panel, "SelectionInfo") as RectTransform, font);
            StyleMultiSelect(UIStyler.FindDeep(panel, "MultiSelectGrid") as RectTransform);
            StyleCommandPanel(UIStyler.FindDeep(panel, "CommandPanel") as RectTransform, font);
        }

        private static void StyleMinimap(RectTransform frame)
        {
            if (frame == null) return;

            UIStyler.Place(frame, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, -4f), new Vector2(214f, 214f));
            Image img = frame.GetComponent<Image>();
            if (img != null)
            {
                UIStyler.SetSprite(img, UITheme.Rounded(UIStyler.RadiusMedium));
                img.color = UITheme.SurfaceSunken;
            }

            Transform minimap = frame.Find("Minimap");
            if (minimap != null) UIStyler.Stretch((RectTransform)minimap, 5f, 5f, 5f, 5f);

            Image border = UIStyler.EnsureImage(frame, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium, 2f), UITheme.BorderStrong);
            UIStyler.Stretch(border.rectTransform);
            border.transform.SetAsLastSibling();
        }

        private static void StyleSelectionInfo(RectTransform info, TMP_FontAsset font)
        {
            if (info == null) return;

            UIStyler.Place(info, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(250f, -4f), new Vector2(480f, 214f));
            DecorateInset(info);

            Transform portraitTr = info.Find("Portrait");
            if (portraitTr != null)
            {
                RectTransform prt = (RectTransform)portraitTr;
                Vector2 frameSize = new Vector2(150f, 150f);
                Vector2 framePos = new Vector2(16f, 8f);

                Image backdrop = UIStyler.EnsureImage(info, PortraitBackdropName, UITheme.Rounded(UIStyler.RadiusMedium), UITheme.SurfaceSunken);
                UIStyler.Place(backdrop.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), framePos, frameSize);

                UIStyler.Place(prt, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), framePos + new Vector2(12f, 0f), frameSize - new Vector2(24f, 24f));
                Image portrait = portraitTr.GetComponent<Image>();
                if (portrait != null)
                {
                    portrait.color = Color.white;
                    portrait.preserveAspect = true;
                    portrait.raycastTarget = false;
                }

                Image frame = UIStyler.EnsureImage(info, PortraitFrameName, UITheme.RoundedOutline(UIStyler.RadiusMedium, 2.5f), UITheme.BorderStrong);
                UIStyler.Place(frame.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), framePos, frameSize);

                // Sıralama: zemin → portre → çerçeve (tekrar çalıştırmada da doğru kalır)
                int baseIdx = Mathf.Min(backdrop.transform.GetSiblingIndex(),
                    Mathf.Min(portraitTr.GetSiblingIndex(), frame.transform.GetSiblingIndex()));
                backdrop.transform.SetSiblingIndex(baseIdx);
                portraitTr.SetSiblingIndex(baseIdx + 1);
                frame.transform.SetSiblingIndex(baseIdx + 2);
            }

            const float textX = 182f;
            const float textWidth = 282f;

            Transform nameTr = info.Find("NameText");
            if (nameTr != null)
            {
                UIStyler.Place((RectTransform)nameTr, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(textX, -22f), new Vector2(textWidth, 36f));
                TMP_Text name = nameTr.GetComponent<TMP_Text>();
                if (name != null)
                {
                    UIStyler.StyleText(name, 25f, UITheme.TextPrimary, FontStyles.Bold);
                    name.alignment = TextAlignmentOptions.MidlineLeft;
                    name.textWrappingMode = TextWrappingModes.NoWrap;
                    name.overflowMode = TextOverflowModes.Truncate;
                    name.richText = true;
                }
            }

            TextMeshProUGUI stats = UIStyler.EnsureText(info, "StatsText", string.Empty, 16f, UITheme.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.TopLeft, font);
            stats.textWrappingMode = TextWrappingModes.Normal;
            stats.overflowMode = TextOverflowModes.Truncate;
            stats.richText = true;
            stats.lineSpacing = 6f;
            UIStyler.Place(stats.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(textX, -64f), new Vector2(textWidth, 100f));

            Slider slider = info.GetComponentInChildren<Slider>(true);
            if (slider != null)
            {
                UIStyler.Place((RectTransform)slider.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(textX, 30f), new Vector2(textWidth, 14f));
                UIStyler.StyleBar(slider, UITheme.Success);
            }
        }

        private static void StyleMultiSelect(RectTransform grid)
        {
            if (grid == null) return;

            // Seçim kartı ile komut paneli arasındaki boşluğu ekran genişliğine göre doldurur
            grid.anchorMin = new Vector2(0f, 0.5f);
            grid.anchorMax = new Vector2(1f, 0.5f);
            grid.pivot = new Vector2(0.5f, 0.5f);
            grid.offsetMin = new Vector2(746f, -111f);
            grid.offsetMax = new Vector2(-458f, 103f);

            DecorateInset(grid);

            GridLayoutGroup glg = grid.GetComponent<GridLayoutGroup>();
            if (glg != null)
            {
                glg.padding = new RectOffset(12, 12, 12, 12);
                glg.cellSize = new Vector2(54f, 54f);
                glg.spacing = new Vector2(8f, 8f);
                glg.constraint = GridLayoutGroup.Constraint.Flexible;
                glg.childAlignment = TextAnchor.UpperLeft;
                glg.startCorner = GridLayoutGroup.Corner.UpperLeft;
            }
        }

        private static void StyleCommandPanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            UIStyler.Place(panel, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, -4f), new Vector2(424f, 214f));
            DecorateInset(panel);

            Transform gridTr = panel.Find("ButtonGrid");
            if (gridTr != null)
            {
                UIStyler.Stretch((RectTransform)gridTr, 12f, 12f, 12f, 12f);
                GridLayoutGroup glg = gridTr.GetComponent<GridLayoutGroup>();
                if (glg != null)
                {
                    glg.padding = new RectOffset(0, 0, 0, 0);
                    glg.cellSize = new Vector2(126f, 56f);
                    glg.spacing = new Vector2(8f, 8f);
                    glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                    glg.constraintCount = 3;
                    glg.childAlignment = TextAnchor.UpperLeft;
                    glg.startCorner = GridLayoutGroup.Corner.UpperLeft;
                }
            }
        }

        /// <summary>Alt paneldeki bölümler için gölgesiz, hafif yükseltilmiş zemin + kenarlık.</summary>
        private static void DecorateInset(RectTransform rt)
        {
            Image body = UIStyler.EnsureImage(rt, "InsetBody", UITheme.Rounded(UIStyler.RadiusMedium), UITheme.WithAlpha(UITheme.SurfaceRaised, 0.55f));
            UIStyler.Stretch(body.rectTransform);
            IgnoreLayout(body.gameObject);
            body.transform.SetAsFirstSibling();

            Image border = UIStyler.EnsureImage(rt, "InsetBorder", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f), UITheme.Border);
            UIStyler.Stretch(border.rectTransform);
            IgnoreLayout(border.gameObject);
            border.transform.SetSiblingIndex(1);
        }

        // =====================================================================
        // Duraklat / Maç Sonucu pencereleri
        // =====================================================================
        private static void StylePausePanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            RectTransform card = UIStyler.MakeModal(panel, new Vector2(440f, 380f));

            TextMeshProUGUI title = UIStyler.EnsureText(card, "Title", "Paused", 34f, Color.white,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.Center, font, 10f);
            UIStyler.PlaceTop(title.rectTransform, 30f, new Vector2(380f, 46f));
            UIStyler.ApplyHeadingGradient(title, UITheme.Accent);
            UIStyler.AddTextShadow(title);

            // Başlık altındaki sarı ayırıcı çizgi kullanılmıyor (önceden eklendiyse kaldırılır)
            UIStyler.RemoveChild(card, "Divider");

            StyleModalButton(panel, "ResumeButton", UIButtonStyle.Primary, new Vector2(0f, 36f));
            StyleModalButton(panel, "SettingsButton", UIButtonStyle.Secondary, new Vector2(0f, -38f));
            StyleModalButton(panel, "LeaveMatchButton", UIButtonStyle.Danger, new Vector2(0f, -112f));
        }

        private static void StyleMatchResultPanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            RectTransform card = UIStyler.MakeModal(panel, new Vector2(480f, 340f));

            TextMeshProUGUI eyebrow = UIStyler.EnsureText(card, "Eyebrow", "Match Over", 15f, UITheme.TextMuted,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.Center, font, 6f);
            UIStyler.PlaceTop(eyebrow.rectTransform, 28f, new Vector2(400f, 22f));

            Transform resultTr = panel.Find("MatchResultText");
            if (resultTr != null)
            {
                UIStyler.Place((RectTransform)resultTr, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 80f), new Vector2(440f, 80f));
                TMP_Text t = resultTr.GetComponent<TMP_Text>();
                if (t != null)
                {
                    Color keep = t.color;
                    UIStyler.StyleText(t, 54f, keep, FontStyles.Bold | FontStyles.UpperCase, 8f);
                    t.alignment = TextAlignmentOptions.Center;
                    t.textWrappingMode = TextWrappingModes.NoWrap;
                    t.enableAutoSizing = true;
                    t.fontSizeMin = 28f;
                    t.fontSizeMax = 54f;
                    UIStyler.AddTextShadow(t);
                }
            }

            StyleModalButton(panel, "PlayAgainButton", UIButtonStyle.Primary, new Vector2(0f, -18f));
            StyleModalButton(panel, "ExitButton", UIButtonStyle.Secondary, new Vector2(0f, -92f));

            // Kodla yazılan buton yazıları sahneye İngilizce varsayılanlarıyla kaydedilir (oyunda HUDController çevirir)
            MainMenuStyler.SetTextIfFound(MainMenuStyler.FindButtonLabel(panel, "PlayAgainButton"), "Play Again");
            MainMenuStyler.SetTextIfFound(MainMenuStyler.FindButtonLabel(panel, "ExitButton"), "Main Menu");
        }

        private static void StyleModalButton(Transform panel, string name, UIButtonStyle style, Vector2 pos)
        {
            Transform t = panel.Find(name);
            if (t == null) return;
            UIStyler.Place((RectTransform)t, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, new Vector2(320f, 60f));
            UIStyler.StyleButton(t.GetComponent<Button>(), style, 21f, UIStyler.RadiusMedium);
        }

        // =====================================================================
        // Seçim kutusu, uyarı bildirimi, teknoloji durumu
        // =====================================================================
        private static void StyleSelectionBox(Transform box)
        {
            if (box == null) return;
            Image img = box.GetComponent<Image>();
            if (img == null) return;
            UIStyler.SetSprite(img, UITheme.SelectionBox());
            img.color = UITheme.WithAlpha(UITheme.Lighten(UITheme.Accent, 0.15f), 0.95f);
        }

        private static void StyleFloatingTexts(Transform root)
        {
            Transform toastTr = UIStyler.FindDeep(root, "WarningToastText");
            if (toastTr != null)
            {
                TMP_Text toast = toastTr.GetComponent<TMP_Text>();
                UIStyler.Place((RectTransform)toastTr, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -96f), new Vector2(760f, 40f));
                UIStyler.StyleText(toast, 19f, UITheme.TextPrimary, FontStyles.Bold);
                if (toast != null)
                {
                    toast.alignment = TextAlignmentOptions.Center;
                    toast.textWrappingMode = TextWrappingModes.Normal;
                }
                UIStyler.AddTextBackdrop(toast, UITheme.WithAlpha(UITheme.SurfaceRaised, 0.96f), new Vector2(24f, 10f));
            }

            Transform techTr = UIStyler.FindDeep(root, "TechStatusText");
            if (techTr != null)
            {
                TMP_Text tech = techTr.GetComponent<TMP_Text>();
                UIStyler.Place((RectTransform)techTr, new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-24f, -86f), new Vector2(460f, 30f));
                UIStyler.StyleText(tech, 15f, UITheme.Accent, FontStyles.Bold);
                if (tech != null) tech.alignment = TextAlignmentOptions.MidlineRight;
                UIStyler.AddTextBackdrop(tech, UITheme.WithAlpha(UITheme.Surface, 0.92f), new Vector2(14f, 7f));
            }
        }

        // =====================================================================
        // Prefab'lar (CommandButton / UnitIcon) — editör aracı tarafından prefab dosyasına kaydedilir
        // =====================================================================

        /// <summary>CommandButton prefab'ının görünümünü ayarlar (editör aracı tarafından çağrılır).</summary>
        public static void StyleCommandButtonPrefab(GameObject go)
        {
            Button btn = go != null ? go.GetComponent<Button>() : null;
            if (btn == null) return;

            UIStyler.StyleButton(btn, UIButtonStyle.Secondary, 15f, UIStyler.RadiusSmall + 2, false);

            TMP_Text label = btn.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;

            label.fontStyle = FontStyles.Normal;
            label.characterSpacing = 0f;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Truncate;
            label.lineSpacing = -6f;
            label.richText = true;
            // Uzun adlar (ör. Türkçe "Altın Rafinerisi") kesilmek yerine biraz küçülerek sığsın
            label.enableAutoSizing = true;
            label.fontSizeMin = 10f;
            label.fontSizeMax = 15f;
            UIStyler.Stretch(label.rectTransform, 6f, 4f, 6f, 4f);
        }

        /// <summary>UnitIcon prefab'ını koyu zemin + görsel + takım çerçevesi + etiket yapısına getirir (editör aracı).</summary>
        public static void StyleUnitIconPrefab(GameObject go)
        {
            if (go == null) return;

            Image root = UIStyler.GetOrAdd<Image>(go);
            UIStyler.SetSprite(root, UITheme.Rounded(UIStyler.RadiusSmall + 2));
            root.color = UITheme.SurfaceSunken;
            root.preserveAspect = false;
            root.raycastTarget = false;

            Image iconImg = UIStyler.EnsureImage(go.transform, "IconImage", null, Color.white);
            iconImg.preserveAspect = true;
            UIStyler.Stretch(iconImg.rectTransform, 5f, 5f, 5f, 5f);
            iconImg.transform.SetAsFirstSibling();

            Image frame = UIStyler.EnsureImage(go.transform, "Frame", UITheme.RoundedOutline(UIStyler.RadiusSmall + 2, 2f), UITheme.BorderStrong);
            UIStyler.Stretch(frame.rectTransform);
            frame.transform.SetSiblingIndex(1);

            TMP_Text label = go.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                UIStyler.StyleText(label, 14f, UITheme.TextPrimary, FontStyles.Bold | FontStyles.UpperCase);
                label.alignment = TextAlignmentOptions.Center;
                label.transform.SetAsLastSibling();
            }
        }

        // =====================================================================
        // Çalışma zamanı veri atamaları (görünüm değil, içerik)
        // =====================================================================

        /// <summary>Komut butonu etiketini "Başlık\n(Maliyet)" metninden iki satırlı zengin metne çevirir.</summary>
        public static void SetCommandButtonLabel(Button btn, string rawText)
        {
            TMP_Text label = btn != null ? btn.GetComponentInChildren<TMP_Text>(true) : null;
            if (label == null) return;

            string text = rawText ?? string.Empty;
            int nl = text.IndexOf('\n');
            if (nl >= 0)
            {
                string head = text.Substring(0, nl).Trim();
                string sub = text.Substring(nl + 1).Trim().TrimStart('(').TrimEnd(')');
                string accentHex = ColorUtility.ToHtmlStringRGB(UITheme.Accent);
                label.text = $"<b>{head}</b>\n<size=78%><color=#{accentHex}>{sub}</color></size>";
            }
            else
            {
                label.text = $"<b>{text}</b>";
            }
        }

        /// <summary>
        /// Çoklu seçim ikonuna veriyi atar: birim görseli beyaz (renklendirilmemiş) gösterilir,
        /// takım rengi çerçeveye uygulanır. Prefab eski yapıdaysa kök görsele düşer.
        /// </summary>
        public static void SetUnitIconData(GameObject go, Sprite icon, Color teamColor, string shortLabel)
        {
            if (go == null) return;

            Transform iconTr = go.transform.Find("IconImage");
            Transform frameTr = go.transform.Find("Frame");

            if (iconTr != null)
            {
                Image iconImg = iconTr.GetComponent<Image>();
                if (iconImg != null)
                {
                    iconImg.sprite = icon;
                    iconImg.color = Color.white;
                    iconImg.enabled = icon != null;
                }
            }
            else
            {
                Image root = go.GetComponent<Image>();
                if (root != null)
                {
                    if (icon != null) root.sprite = icon;
                    root.color = Color.white;
                    root.preserveAspect = true;
                }
            }

            if (frameTr != null)
            {
                Image frame = frameTr.GetComponent<Image>();
                if (frame != null) frame.color = teamColor;
            }

            TMP_Text label = go.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                // Görsel varsa kısaltma etiketi gizlenir; yoksa ortada okunur şekilde gösterilir
                label.gameObject.SetActive(icon == null);
                RTS.Localization.Loc.SetText(label, shortLabel);
            }
        }

        // =====================================================================
        // Yardımcılar
        // =====================================================================
        private static void IgnoreLayout(GameObject go)
        {
            LayoutElement le = UIStyler.GetOrAdd<LayoutElement>(go);
            le.ignoreLayout = true;
        }

        private static TMP_FontAsset FindFont(Transform root)
        {
            TMP_Text any = root.GetComponentInChildren<TMP_Text>(true);
            return any != null ? any.font : TMP_Settings.defaultFontAsset;
        }
    }
}
