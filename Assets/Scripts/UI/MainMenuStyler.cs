using RTS.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// MainMenu sahnesindeki (Canvas → MainPanel / LobbyPanel / RoomPanel / SettingsPanel) mevcut arayüzü
    /// çalışma zamanında yeniden düzenler ve stillendirir. Sahne dosyasındaki obje isimlerine dayanır;
    /// LobbyManager'ın tuttuğu referanslar (buton, input, text) aynen korunur, sadece görünüm ve yerleşim değişir.
    /// </summary>
    public static class MainMenuStyler
    {
        private const string BackgroundName = "MenuBackground";
        private const float ContentWidth = 780f;

        public static void Apply(Transform canvasRoot)
        {
            Apply(canvasRoot, null, null, null);
        }

        /// <summary>Kaynak ikonları (Statistics penceresindeki odun/gıda/altın kutucukları için) opsiyoneldir.</summary>
        public static void Apply(Transform canvasRoot, Sprite woodIcon, Sprite foodIcon, Sprite goldIcon)
        {
            // Editör aracından tekrar tekrar çalıştırılabilir (idempotent); mevcut objeler güncellenir.
            if (canvasRoot == null)
                return;

            UITheme.Accent = UITheme.Gold;
            TMP_FontAsset font = FindFont(canvasRoot);

            BuildBackground(canvasRoot);
            StyleMainPanel(UIStyler.FindDeep(canvasRoot, "MainPanel") as RectTransform, font);
            StyleLobbyPanel(UIStyler.FindDeep(canvasRoot, "LobbyPanel") as RectTransform, font);
            StyleRoomPanel(UIStyler.FindDeep(canvasRoot, "RoomPanel") as RectTransform, font);
            StyleSettingsPanel(UIStyler.FindDeep(canvasRoot, "SettingsPanel") as RectTransform, font);
            BuildStatisticsPanel(canvasRoot, font, woodIcon, foodIcon, goldIcon);
            StyleStatusText(canvasRoot);
        }

        // =====================================================================
        // Arka plan
        // =====================================================================
        private static void BuildBackground(Transform root)
        {
            RectTransform bg = UIStyler.EnsureRect(root, BackgroundName);
            bg.SetAsFirstSibling();
            UIStyler.Stretch(bg);

            Image gradient = UIStyler.GetOrAdd<Image>(bg.gameObject);
            UIStyler.SetSprite(gradient, UITheme.VerticalGradient(UITheme.BackgroundTop, UITheme.BackgroundBottom));
            gradient.color = Color.white;
            gradient.raycastTarget = false;

            RectTransform gridRt = UIStyler.EnsureRect(bg, "Grid");
            UIStyler.Stretch(gridRt);
            RawImage grid = UIStyler.GetOrAdd<RawImage>(gridRt.gameObject);
            grid.texture = UITheme.GridTexture();
            grid.color = new Color(1f, 1f, 1f, 0.035f);
            grid.raycastTarget = false;

            Image warmGlow = UIStyler.EnsureImage(bg, "Glow", UITheme.RadialGlow(), UITheme.WithAlpha(UITheme.Accent, 0.11f));
            UIStyler.Place(warmGlow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 230f), new Vector2(1700f, 760f));

            Image coolGlow = UIStyler.EnsureImage(bg, "GlowCool", UITheme.RadialGlow(), UITheme.WithAlpha(UITheme.Cyan, 0.05f));
            UIStyler.Place(coolGlow.rectTransform, new Vector2(0f, 0f), new Vector2(0.5f, 0.5f), new Vector2(120f, 60f), new Vector2(1400f, 900f));

            Image vignette = UIStyler.EnsureImage(bg, "Vignette", UITheme.Vignette(), Color.white);
            UIStyler.Stretch(vignette.rectTransform);

            MenuBackgroundFx fx = UIStyler.GetOrAdd<MenuBackgroundFx>(bg.gameObject);
            fx.Configure(grid, warmGlow);
        }

        // =====================================================================
        // Ana panel (başlık + Play / Settings / Quit)
        // =====================================================================
        private static void StyleMainPanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            TMP_Text title = FindText(panel, "Title");
            if (title != null)
            {
                UIStyler.Place(title.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 220f), new Vector2(1500f, 120f));
                UIStyler.StyleText(title, 80f, Color.white, FontStyles.Bold | FontStyles.UpperCase, 8f);
                title.alignment = TextAlignmentOptions.Center;
                title.textWrappingMode = TextWrappingModes.NoWrap;
                title.enableAutoSizing = true;
                title.fontSizeMin = 40f;
                title.fontSizeMax = 80f;
                UIStyler.ApplyHeadingGradient(title, UITheme.Accent);
                UIStyler.AddTextShadow(title);
            }

            // Önceki sürümde eklenen alt başlık, başlık altı çizgisi ve alt satır yazıları kaldırıldı
            UIStyler.RemoveChild(panel, "Subtitle");
            UIStyler.RemoveChild(panel, "TitleDivider");
            UIStyler.RemoveChild(panel, "FooterLeft");
            UIStyler.RemoveChild(panel, "FooterRight");

            EnsureMenuButton(panel, "StatisticsButton", "Statistics", font, "PlayButton");

            StyleMenuButton(panel, "PlayButton", UIButtonStyle.Primary, new Vector2(0f, 60f), new Vector2(400f, 72f), 28f);
            StyleMenuButton(panel, "StatisticsButton", UIButtonStyle.Secondary, new Vector2(0f, -30f), new Vector2(400f, 62f), 22f);
            StyleMenuButton(panel, "SettingsButton", UIButtonStyle.Secondary, new Vector2(0f, -108f), new Vector2(400f, 62f), 22f);
            StyleMenuButton(panel, "QuitButton", UIButtonStyle.Ghost, new Vector2(0f, -186f), new Vector2(400f, 62f), 22f);
        }

        /// <summary>
        /// Panelde yoksa boş (kalıcı tıklama olayı olmayan) bir buton oluşturur ve <paramref name="afterSibling"/>'ın hemen arkasına koyar.
        /// </summary>
        private static Button EnsureMenuButton(Transform panel, string name, string label, TMP_FontAsset font, string afterSibling)
        {
            RectTransform rt = UIStyler.EnsureRect(panel, name);
            Image img = UIStyler.GetOrAdd<Image>(rt.gameObject);
            Button b = UIStyler.GetOrAdd<Button>(rt.gameObject);
            b.targetGraphic = img;

            TextMeshProUGUI text = UIStyler.EnsureText(rt, name.Replace("Button", "Text"), label, 22f, Color.white,
                FontStyles.Bold, TextAlignmentOptions.Center, font);
            UIStyler.Stretch(text.rectTransform);

            Transform after = panel.Find(afterSibling);
            if (after != null) rt.SetSiblingIndex(after.GetSiblingIndex() + 1);
            return b;
        }

        // =====================================================================
        // İstatistik penceresi
        // =====================================================================
        private const float StatsCardWidth = 920f;
        private const float StatsCardHeight = 790f;
        private const float StatsTileWidth = 198f;
        private const float StatsTileHeight = 100f;
        private const float StatsTileGap = 16f;

        private static void BuildStatisticsPanel(Transform root, TMP_FontAsset font, Sprite woodIcon, Sprite foodIcon, Sprite goldIcon)
        {
            RectTransform panel = UIStyler.EnsureRect(root, "StatisticsPanel");
            RectTransform card = UIStyler.MakeModal(panel, new Vector2(StatsCardWidth, StatsCardHeight));

            TextMeshProUGUI title = UIStyler.EnsureText(card, "Title", "Statistics", 34f, Color.white,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.Center, font, 10f);
            UIStyler.PlaceTop(title.rectTransform, 30f, new Vector2(800f, 46f));
            UIStyler.ApplyHeadingGradient(title, UITheme.Accent);
            UIStyler.AddTextShadow(title);

            TextMeshProUGUI sub = UIStyler.EnsureText(card, "SubHeader", "Your career statistics are saved locally on this device.", 17f,
                UITheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.Center, font);
            UIStyler.PlaceTop(sub.rectTransform, 80f, new Vector2(800f, 24f));

            RectTransform winFill = null;
            for (int s = 0; s < StatisticsMenuController.Tiles.Length; s++)
            {
                float sectionY = 124f + s * 140f;
                TextMeshProUGUI label = UIStyler.CreateSectionLabel(card, "Section_" + s, StatisticsMenuController.Sections[s], font);
                UIStyler.PlaceTop(label.rectTransform, sectionY, new Vector2(StatsTileWidth * 4f + StatsTileGap * 3f, 20f));

                for (int i = 0; i < StatisticsMenuController.Tiles[s].Length; i++)
                {
                    (string key, string tileLabel) = StatisticsMenuController.Tiles[s][i];
                    float x = -(StatsTileWidth * 1.5f + StatsTileGap * 1.5f) + i * (StatsTileWidth + StatsTileGap);

                    Sprite icon = key == "WoodGathered" ? woodIcon : key == "FoodGathered" ? foodIcon : key == "GoldGathered" ? goldIcon : null;
                    bool highlight = key == "WinRate";
                    RectTransform tile = BuildStatTile(card, StatisticsMenuController.TilePrefix + key, tileLabel, icon, highlight, font);
                    UIStyler.PlaceTop(tile, sectionY + 28f, new Vector2(StatsTileWidth, StatsTileHeight), x);

                    if (highlight)
                    {
                        winFill = BuildProgressBar(tile);
                    }
                }
            }

            Button reset = EnsureCardButton(card, "ResetStatsButton", "Reset Statistics", font);
            UIStyler.Place((RectTransform)reset.transform, Vector2.zero, Vector2.zero, new Vector2(40f, 34f), new Vector2(260f, 52f));
            UIStyler.StyleButton(reset, UIButtonStyle.Danger, 17f, UIStyler.RadiusMedium - 2);

            Button back = EnsureCardButton(card, "StatsBackButton", "Back", font);
            UIStyler.Place((RectTransform)back.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 34f), new Vector2(200f, 52f));
            UIStyler.StyleButton(back, UIButtonStyle.Secondary, 18f, UIStyler.RadiusMedium - 2);

            // Panel menünün üstünde açılır; varsayılan olarak kapalı kaydedilir
            panel.gameObject.SetActive(false);

            Transform mainPanel = UIStyler.FindDeep(root, "MainPanel");
            Transform openTr = mainPanel != null ? mainPanel.Find("StatisticsButton") : null;
            StatisticsMenuController ctrl = UIStyler.GetOrAdd<StatisticsMenuController>(root.gameObject);
            ctrl.Configure(panel.gameObject, openTr != null ? openTr.GetComponent<Button>() : null, back, reset, winFill);
        }

        private static RectTransform BuildStatTile(RectTransform card, string name, string label, Sprite icon, bool highlight, TMP_FontAsset font)
        {
            Image bg = UIStyler.EnsureImage(card, name, UITheme.Rounded(UIStyler.RadiusMedium),
                highlight ? UITheme.WithAlpha(UITheme.Accent, 0.10f) : UITheme.SurfaceRaised);
            RectTransform tile = bg.rectTransform;

            Image border = UIStyler.EnsureImage(tile, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f),
                highlight ? UITheme.WithAlpha(UITheme.Accent, 0.55f) : UITheme.Border);
            UIStyler.Stretch(border.rectTransform);
            border.transform.SetAsFirstSibling();

            float textRight = icon != null ? 58f : 16f;

            TextMeshProUGUI lbl = UIStyler.EnsureText(tile, "Label", label, 13f, UITheme.TextMuted,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.TopLeft, font, 1.5f);
            lbl.textWrappingMode = TextWrappingModes.Normal;
            RectTransform lrt = lbl.rectTransform;
            lrt.anchorMin = new Vector2(0f, 1f);
            lrt.anchorMax = new Vector2(1f, 1f);
            lrt.pivot = new Vector2(0.5f, 1f);
            lrt.offsetMin = new Vector2(16f, -48f);
            lrt.offsetMax = new Vector2(-textRight, -14f);

            TextMeshProUGUI value = UIStyler.EnsureText(tile, "Value", "0", 32f, highlight ? UITheme.Accent : UITheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.BottomLeft, font);
            RectTransform vrt = value.rectTransform;
            vrt.anchorMin = new Vector2(0f, 0f);
            vrt.anchorMax = new Vector2(1f, 0f);
            vrt.pivot = new Vector2(0.5f, 0f);
            vrt.offsetMin = new Vector2(16f, highlight ? 20f : 12f);
            vrt.offsetMax = new Vector2(-16f, highlight ? 60f : 52f);

            if (icon != null)
            {
                Image iconImg = UIStyler.EnsureImage(tile, "Icon", icon, Color.white);
                UIStyler.SetSprite(iconImg, icon);
                iconImg.preserveAspect = true;
                UIStyler.Place(iconImg.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -12f), new Vector2(38f, 38f));
            }
            else
            {
                UIStyler.RemoveChild(tile, "Icon");
            }

            return tile;
        }

        /// <summary>Kazanma yüzdesi kutucuğunun altına ince bir ilerleme çubuğu ekler; dolgu oranı çalışma zamanında ayarlanır.</summary>
        private static RectTransform BuildProgressBar(RectTransform tile)
        {
            Image track = UIStyler.EnsureImage(tile, "Bar", UITheme.Rounded(3), UITheme.SurfaceSunken);
            RectTransform trt = track.rectTransform;
            trt.anchorMin = new Vector2(0f, 0f);
            trt.anchorMax = new Vector2(1f, 0f);
            trt.pivot = new Vector2(0.5f, 0f);
            trt.offsetMin = new Vector2(16f, 12f);
            trt.offsetMax = new Vector2(-16f, 18f);

            Image fill = UIStyler.EnsureImage(track.transform, "Fill", UITheme.Rounded(3), UITheme.Accent);
            RectTransform frt = fill.rectTransform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = new Vector2(0f, 1f);
            frt.pivot = new Vector2(0f, 0.5f);
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            return frt;
        }

        private static Button EnsureCardButton(RectTransform card, string name, string label, TMP_FontAsset font)
        {
            RectTransform rt = UIStyler.EnsureRect(card, name);
            Image img = UIStyler.GetOrAdd<Image>(rt.gameObject);
            Button b = UIStyler.GetOrAdd<Button>(rt.gameObject);
            b.targetGraphic = img;

            TextMeshProUGUI text = UIStyler.EnsureText(rt, "Text", label, 18f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, font);
            UIStyler.Stretch(text.rectTransform);
            return b;
        }

        private static void StyleMenuButton(Transform panel, string name, UIButtonStyle style, Vector2 pos, Vector2 size, float fontSize)
        {
            Transform t = UIStyler.FindDeep(panel, name);
            if (t == null) return;
            Button b = t.GetComponent<Button>();
            UIStyler.Place((RectTransform)t, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
            UIStyler.StyleButton(b, style, fontSize, UIStyler.RadiusMedium);
        }

        // =====================================================================
        // Lobi paneli (oyuncu adı, oda oluşturma, oda listesi)
        // =====================================================================
        private static void StyleLobbyPanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            RectTransform card = UIStyler.CreateCard(panel, "LobbyCard", new Vector2(860f, 800f), new Vector2(0f, -6f));
            card.SetAsFirstSibling();

            TextMeshProUGUI header = UIStyler.EnsureText(card, "Header", "Lobby", 40f, Color.white,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.Center, font, 10f);
            UIStyler.PlaceTop(header.rectTransform, 34f, new Vector2(ContentWidth, 50f));
            UIStyler.ApplyHeadingGradient(header, UITheme.Accent);
            UIStyler.AddTextShadow(header);

            TextMeshProUGUI sub = UIStyler.EnsureText(card, "SubHeader", "Create a new room or join an open one", 18f,
                UITheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.Center, font);
            UIStyler.PlaceTop(sub.rectTransform, 88f, new Vector2(ContentWidth, 26f));

            // --- Oyuncu adı ---
            TextMeshProUGUI nameLabel = UIStyler.CreateSectionLabel(card, "PlayerNameLabel", "Player Name", font);
            UIStyler.PlaceTop(nameLabel.rectTransform, 140f, new Vector2(ContentWidth, 20f));

            TMP_InputField playerName = FindComponent<TMP_InputField>(panel, "PlayerNameInput");
            if (playerName != null)
            {
                UIStyler.Reparent(playerName.transform, card);
                UIStyler.PlaceTop((RectTransform)playerName.transform, 166f, new Vector2(ContentWidth, 52f));
                UIStyler.StyleInput(playerName, 22f);
            }

            // --- Oda oluşturma satırı: [Oda adı][Mod][Oda Kur] ---
            TextMeshProUGUI createLabel = UIStyler.CreateSectionLabel(card, "CreateRoomLabel", "Create Room", font);
            UIStyler.PlaceTop(createLabel.rectTransform, 246f, new Vector2(ContentWidth, 20f));

            Transform createGroup = UIStyler.FindDeep(panel, "CreateRoomGroup");
            if (createGroup != null)
            {
                UIStyler.Reparent(createGroup, card);
                UIStyler.PlaceTop((RectTransform)createGroup, 272f, new Vector2(ContentWidth, 52f));

                TMP_InputField roomName = FindComponent<TMP_InputField>(createGroup, "RoomNameInput");
                if (roomName != null)
                {
                    UIStyler.Place((RectTransform)roomName.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(396f, 52f));
                    UIStyler.StyleInput(roomName, 20f);
                    if (roomName.placeholder is TMP_Text ph) ph.text = "Room name (optional)";
                }

                TMP_Dropdown mode = FindComponent<TMP_Dropdown>(createGroup, "ModeDropdown");
                if (mode != null)
                {
                    UIStyler.Place((RectTransform)mode.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(408f, 0f), new Vector2(180f, 52f));
                    UIStyler.StyleDropdown(mode, 19f, 40f);
                }

                Button create = FindComponent<Button>(createGroup, "CreateButton");
                if (create != null)
                {
                    UIStyler.Place((RectTransform)create.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(180f, 52f));
                    UIStyler.StyleButton(create, UIButtonStyle.Primary, 18f, UIStyler.RadiusMedium - 2);
                }
            }

            // --- Oda listesi ---
            TextMeshProUGUI roomsLabel = UIStyler.CreateSectionLabel(card, "RoomsLabel", "Open Rooms", font);
            UIStyler.PlaceTop(roomsLabel.rectTransform, 352f, new Vector2(ContentWidth, 20f));

            ScrollRect scroll = FindComponent<ScrollRect>(panel, "RoomListScroll");
            if (scroll != null)
            {
                UIStyler.Reparent(scroll.transform, card);
                UIStyler.PlaceTop((RectTransform)scroll.transform, 378f, new Vector2(ContentWidth, 300f));
                StyleRoomList(scroll);

                TMP_Text noRooms = FindText(panel, "NoRoomsText");
                if (noRooms != null)
                {
                    UIStyler.Reparent(noRooms.transform, scroll.transform);
                    UIStyler.Stretch(noRooms.rectTransform, 20f, 0f, 20f, 0f);
                    UIStyler.StyleText(noRooms, 19f, UITheme.TextMuted, FontStyles.Italic);
                    noRooms.alignment = TextAlignmentOptions.Center;
                }
            }

            // --- Alt satır: Geri butonu + ipucu ---
            Button back = FindComponent<Button>(panel, "BackButton");
            if (back != null)
            {
                UIStyler.Reparent(back.transform, card);
                UIStyler.Place((RectTransform)back.transform, Vector2.zero, Vector2.zero, new Vector2(40f, 34f), new Vector2(180f, 52f));
                UIStyler.StyleButton(back, UIButtonStyle.Ghost, 18f, UIStyler.RadiusMedium - 2);
            }

            TextMeshProUGUI hint = UIStyler.EnsureText(card, "Hint", "Rooms hold 2 players  ·  The host picks the game mode", 15f,
                UITheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.MidlineRight, font);
            UIStyler.Place(hint.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 48f), new Vector2(520f, 24f));
        }

        private static void StyleRoomList(ScrollRect scroll)
        {
            Image bg = scroll.GetComponent<Image>();
            if (bg != null)
            {
                UIStyler.SetSprite(bg, UITheme.Rounded(UIStyler.RadiusMedium));
                bg.color = UITheme.SurfaceSunken;
            }

            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            scroll.verticalScrollbarSpacing = 4f;

            if (scroll.verticalScrollbar != null)
            {
                UIStyler.StyleScrollbar(scroll.verticalScrollbar, 8f);
                RectTransform sbRt = (RectTransform)scroll.verticalScrollbar.transform;
                sbRt.anchorMin = new Vector2(1f, 0f);
                sbRt.anchorMax = new Vector2(1f, 1f);
                sbRt.pivot = new Vector2(1f, 0.5f);
                sbRt.anchoredPosition = new Vector2(-4f, 0f);
                sbRt.sizeDelta = new Vector2(8f, -16f);
            }

            if (scroll.viewport != null)
            {
                Image vp = scroll.viewport.GetComponent<Image>();
                if (vp != null) UIStyler.SetSprite(vp, UITheme.Rounded(UIStyler.RadiusMedium));
            }

            if (scroll.content != null)
            {
                VerticalLayoutGroup vlg = scroll.content.GetComponent<VerticalLayoutGroup>();
                if (vlg != null)
                {
                    vlg.padding = new RectOffset(10, 10, 10, 10);
                    vlg.spacing = 8f;
                    vlg.childAlignment = TextAnchor.UpperCenter;
                    vlg.childControlWidth = true;
                    vlg.childForceExpandWidth = true;
                    vlg.childControlHeight = false;
                    vlg.childForceExpandHeight = false;
                }
            }

            Image border = UIStyler.EnsureImage(scroll.transform, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f), UITheme.Border);
            UIStyler.Stretch(border.rectTransform);
            border.transform.SetAsLastSibling();
        }

        /// <summary>LobbyManager tarafından instantiate edilen her oda satırını stillendirir.</summary>
        public static void StyleRoomListItem(GameObject item)
        {
            if (item == null) return;

            RectTransform rt = (RectTransform)item.transform;
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, 62f);
            LayoutElement le = item.GetComponent<LayoutElement>();
            if (le != null)
            {
                le.minHeight = 62f;
                le.preferredHeight = 62f;
            }

            Image bg = item.GetComponent<Image>();
            if (bg != null)
            {
                UIStyler.SetSprite(bg, UITheme.Rounded(UIStyler.RadiusMedium - 2));
                bg.color = UITheme.SurfaceRaised;
            }

            Image border = UIStyler.EnsureImage(item.transform, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium - 2, 1.5f), UITheme.Border);
            UIStyler.Stretch(border.rectTransform);
            border.transform.SetAsFirstSibling();

            Image stripe = UIStyler.EnsureImage(item.transform, "AccentStripe", UITheme.Rounded(2), UITheme.Accent);
            UIStyler.Place(stripe.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(4f, 30f));
            stripe.transform.SetSiblingIndex(1);

            TMP_Text roomName = FindText(item.transform, "RoomNameText");
            if (roomName != null)
            {
                UIStyler.StyleText(roomName, 21f, UITheme.TextPrimary, FontStyles.Bold);
                roomName.alignment = TextAlignmentOptions.MidlineLeft;
                roomName.textWrappingMode = TextWrappingModes.NoWrap;
                roomName.overflowMode = TextOverflowModes.Truncate;
                RectTransform r = roomName.rectTransform;
                r.anchorMin = new Vector2(0f, 0f);
                r.anchorMax = new Vector2(0.46f, 1f);
                r.offsetMin = new Vector2(26f, 0f);
                r.offsetMax = new Vector2(-6f, 0f);
            }

            TMP_Text mode = FindText(item.transform, "ModeText");
            if (mode != null)
            {
                UIStyler.StyleText(mode, 14f, UITheme.Accent, FontStyles.Bold | FontStyles.UpperCase, 3f);
                mode.alignment = TextAlignmentOptions.MidlineLeft;
            }

            TMP_Text count = FindText(item.transform, "PlayerCountText");
            if (count != null)
            {
                UIStyler.StyleText(count, 19f, UITheme.TextSecondary, FontStyles.Bold);
                count.alignment = TextAlignmentOptions.Center;
            }

            Button join = FindComponent<Button>(item.transform, "JoinButton");
            if (join != null)
            {
                UIStyler.Place((RectTransform)join.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(120f, 40f));
                UIStyler.StyleButton(join, UIButtonStyle.Primary, 16f, UIStyler.RadiusSmall + 2);
            }
        }

        // =====================================================================
        // Oda paneli (oda adı, mod rozeti, oyuncu slotları, Başlat / Ayrıl)
        // =====================================================================
        private static void StyleRoomPanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            RectTransform card = UIStyler.CreateCard(panel, "RoomCard", new Vector2(720f, 540f), Vector2.zero);
            card.SetAsFirstSibling();

            TextMeshProUGUI eyebrow = UIStyler.EnsureText(card, "Eyebrow", "Game Room", 15f, UITheme.TextMuted,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.Center, font, 6f);
            UIStyler.PlaceTop(eyebrow.rectTransform, 32f, new Vector2(640f, 22f));

            TMP_Text roomName = FindText(panel, "RoomNameText");
            if (roomName != null)
            {
                UIStyler.Reparent(roomName.transform, card);
                UIStyler.PlaceTop(roomName.rectTransform, 58f, new Vector2(640f, 56f));
                UIStyler.StyleText(roomName, 40f, Color.white, FontStyles.Bold);
                roomName.alignment = TextAlignmentOptions.Center;
                roomName.textWrappingMode = TextWrappingModes.NoWrap;
                roomName.overflowMode = TextOverflowModes.Truncate;
                UIStyler.ApplyHeadingGradient(roomName, UITheme.Accent);
                UIStyler.AddTextShadow(roomName);
            }

            TMP_Text modeText = FindText(panel, "RoomModeText");
            if (modeText != null)
            {
                Image badge = UIStyler.EnsureImage(card, "ModeBadge", UITheme.Rounded(17), UITheme.WithAlpha(UITheme.Accent, 0.13f));
                UIStyler.PlaceTop(badge.rectTransform, 124f, new Vector2(280f, 34f));
                Image badgeBorder = UIStyler.EnsureImage(badge.transform, "Border", UITheme.RoundedOutline(17, 1.5f), UITheme.WithAlpha(UITheme.Accent, 0.55f));
                UIStyler.Stretch(badgeBorder.rectTransform);

                UIStyler.Reparent(modeText.transform, badge.transform);
                UIStyler.Stretch(modeText.rectTransform, 12f, 0f, 12f, 0f);
                UIStyler.StyleText(modeText, 15f, UITheme.Accent, FontStyles.Bold | FontStyles.UpperCase, 3f);
                modeText.alignment = TextAlignmentOptions.Center;
            }

            RectTransform divider = UIStyler.CreateDivider(card, "Divider", 560f, false);
            UIStyler.PlaceTop(divider, 178f, new Vector2(560f, 14f));

            TextMeshProUGUI playersLabel = UIStyler.CreateSectionLabel(card, "PlayersLabel", "Players", font);
            UIStyler.PlaceTop(playersLabel.rectTransform, 204f, new Vector2(640f, 20f));

            CreatePlayerSlot(card, "Player1Slot", 230f, TeamColorHelper.Player1Blue, FindText(panel, "Player1Text"));
            CreatePlayerSlot(card, "Player2Slot", 312f, TeamColorHelper.Player2Red, FindText(panel, "Player2Text"));

            // Butonlar yatay sırada; Başlat butonu sadece host'ta görünür, Ayrıl tek kalırsa ortalanır
            RectTransform row = UIStyler.EnsureRect(card, "ButtonRow");
            UIStyler.PlaceTop(row, 428f, new Vector2(640f, 60f));
            HorizontalLayoutGroup hlg = UIStyler.GetOrAdd<HorizontalLayoutGroup>(row.gameObject);
            hlg.spacing = 16f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            Button leave = FindComponent<Button>(panel, "LeaveButton");
            if (leave != null)
            {
                UIStyler.Reparent(leave.transform, row);
                ((RectTransform)leave.transform).sizeDelta = new Vector2(240f, 58f);
                UIStyler.StyleButton(leave, UIButtonStyle.Danger, 20f, UIStyler.RadiusMedium);
            }

            Button start = FindComponent<Button>(panel, "StartGameButton");
            if (start != null)
            {
                UIStyler.Reparent(start.transform, row);
                ((RectTransform)start.transform).sizeDelta = new Vector2(300f, 58f);
                UIStyler.StyleButton(start, UIButtonStyle.Primary, 22f, UIStyler.RadiusMedium);
                start.transform.SetAsLastSibling();
            }
        }

        private static void CreatePlayerSlot(RectTransform card, string slotName, float y, Color teamColor, TMP_Text text)
        {
            Image slot = UIStyler.EnsureImage(card, slotName, UITheme.Rounded(UIStyler.RadiusMedium), UITheme.SurfaceRaised);
            UIStyler.PlaceTop(slot.rectTransform, y, new Vector2(640f, 72f));

            Image border = UIStyler.EnsureImage(slot.transform, "Border", UITheme.RoundedOutline(UIStyler.RadiusMedium, 1.5f), UITheme.Border);
            UIStyler.Stretch(border.rectTransform);

            Image stripe = UIStyler.EnsureImage(slot.transform, "TeamStripe", UITheme.Rounded(3), teamColor);
            UIStyler.Place(stripe.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(6f, 44f));

            if (text == null) return;
            UIStyler.Reparent(text.transform, slot.transform);
            UIStyler.Stretch(text.rectTransform, 34f, 6f, 18f, 6f);
            UIStyler.StyleText(text, 22f, UITheme.TextPrimary);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.richText = true;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate;
            text.lineSpacing = -8f;
        }

        // =====================================================================
        // Ayarlar penceresi (MainMenu ve oyun içi HUD ortak)
        // =====================================================================
        // Ayarlar penceresindeki müzik / parlaklık kontrollerinin obje isimleri (SettingsMenuController bunlarla arar)
        public const string MusicVolumeSliderName = "MusicVolumeSlider";
        public const string MusicVolumeValueName = "MusicVolumeValueText";
        public const string MusicToggleButtonName = "MusicToggleButton";
        public const string BrightnessSliderName = "BrightnessSlider";
        public const string BrightnessValueName = "BrightnessValueText";
        public const string BrightnessResetButtonName = "BrightnessResetButton";

        public static void StyleSettingsPanel(RectTransform panel, TMP_FontAsset font)
        {
            if (panel == null) return;

            Vector2 c = new Vector2(0.5f, 0.5f);
            const float rowWidth = 360f;
            const float sideButtonWidth = 76f;
            const float rowGap = 12f;
            const float sliderWidth = rowWidth - sideButtonWidth - rowGap;            // 272
            const float sliderX = -rowWidth * 0.5f + sliderWidth * 0.5f;             // -44
            const float sideButtonX = rowWidth * 0.5f - sideButtonWidth * 0.5f;      // 142

            RectTransform card = UIStyler.MakeModal(panel, new Vector2(460f, 520f));

            TMP_Text title = FindText(panel, "SettingsTitleText");
            if (title != null)
            {
                UIStyler.Place(title.rectTransform, c, c, new Vector2(0f, 206f), new Vector2(400f, 44f));
                UIStyler.StyleText(title, 30f, Color.white, FontStyles.Bold | FontStyles.UpperCase, 8f);
                title.alignment = TextAlignmentOptions.Center;
                UIStyler.ApplyHeadingGradient(title, UITheme.Accent);
                UIStyler.AddTextShadow(title);
            }

            RectTransform divider = UIStyler.CreateDivider(card, "Divider", 300f, true);
            UIStyler.Place(divider, c, c, new Vector2(0f, 170f), new Vector2(300f, 14f));

            // ---- Görüntü modu ----
            TextMeshProUGUI label = UIStyler.CreateSectionLabel(card, "DisplayModeLabel", "Display Mode", font);
            UIStyler.Place(label.rectTransform, c, c, new Vector2(0f, 128f), new Vector2(rowWidth, 20f));

            // "Display Mode: ..." durum metni açılır liste ile aynı bilgiyi verdiği için gizlenir
            TMP_Text status = FindText(panel, "ModeStatusText");
            if (status != null) status.gameObject.SetActive(false);

            TMP_Dropdown dd = FindComponent<TMP_Dropdown>(panel, "DisplayModeDropdown");
            if (dd != null)
            {
                UIStyler.Place((RectTransform)dd.transform, c, c, new Vector2(0f, 86f), new Vector2(rowWidth, 52f));
                UIStyler.StyleDropdown(dd, 20f, 42f);
            }

            // ---- Müzik: ses kaydırıcısı + aç/kapa ----
            TextMeshProUGUI musicLabel = UIStyler.CreateSectionLabel(card, "MusicLabel", "Music", font);
            UIStyler.Place(musicLabel.rectTransform, c, c, new Vector2(0f, 36f), new Vector2(rowWidth, 20f));

            TextMeshProUGUI musicValue = UIStyler.EnsureText(card, MusicVolumeValueName, "50%", 15f, UITheme.Accent,
                FontStyles.Bold, TextAlignmentOptions.MidlineRight, font, 1f);
            UIStyler.Place(musicValue.rectTransform, c, c, new Vector2(sliderX, 36f), new Vector2(sliderWidth, 20f));

            Slider musicSlider = UIStyler.EnsureSlider(card, MusicVolumeSliderName);
            UIStyler.Place((RectTransform)musicSlider.transform, c, c, new Vector2(sliderX, -2f), new Vector2(sliderWidth, 22f));
            musicSlider.minValue = 0f;
            musicSlider.maxValue = 1f;
            musicSlider.wholeNumbers = false;
            UIStyler.StyleSlider(musicSlider, UITheme.Accent);

            Button musicToggle = EnsureSmallButton(card, MusicToggleButtonName, "On", font);
            UIStyler.Place((RectTransform)musicToggle.transform, c, c, new Vector2(sideButtonX, -2f), new Vector2(sideButtonWidth, 38f));
            UIStyler.StyleButton(musicToggle, UIButtonStyle.Secondary, 15f, UIStyler.RadiusMedium - 2);

            // ---- Parlaklık: kaydırıcı + sıfırla ----
            TextMeshProUGUI brightnessLabel = UIStyler.CreateSectionLabel(card, "BrightnessLabel", "Brightness", font);
            UIStyler.Place(brightnessLabel.rectTransform, c, c, new Vector2(0f, -40f), new Vector2(rowWidth, 20f));

            TextMeshProUGUI brightnessValue = UIStyler.EnsureText(card, BrightnessValueName, "100%", 15f, UITheme.Accent,
                FontStyles.Bold, TextAlignmentOptions.MidlineRight, font, 1f);
            UIStyler.Place(brightnessValue.rectTransform, c, c, new Vector2(sliderX, -40f), new Vector2(sliderWidth, 20f));

            Slider brightnessSlider = UIStyler.EnsureSlider(card, BrightnessSliderName);
            UIStyler.Place((RectTransform)brightnessSlider.transform, c, c, new Vector2(sliderX, -78f), new Vector2(sliderWidth, 22f));
            brightnessSlider.minValue = ScreenBrightness.MinBrightness;
            brightnessSlider.maxValue = ScreenBrightness.MaxBrightness;
            brightnessSlider.wholeNumbers = false;
            UIStyler.StyleSlider(brightnessSlider, UITheme.Accent);

            Button brightnessReset = EnsureSmallButton(card, BrightnessResetButtonName, "Reset", font);
            UIStyler.Place((RectTransform)brightnessReset.transform, c, c, new Vector2(sideButtonX, -78f), new Vector2(sideButtonWidth, 38f));
            UIStyler.StyleButton(brightnessReset, UIButtonStyle.Ghost, 14f, UIStyler.RadiusMedium - 2);

            TextMeshProUGUI hint = UIStyler.EnsureText(card, "Hint", "Changes are applied instantly and saved.", 15f,
                UITheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.Center, font);
            UIStyler.Place(hint.rectTransform, c, c, new Vector2(0f, -126f), new Vector2(400f, 22f));

            Button back = FindComponent<Button>(panel, "SettingsBackButton");
            if (back != null)
            {
                UIStyler.Place((RectTransform)back.transform, c, c, new Vector2(0f, -194f), new Vector2(220f, 52f));
                UIStyler.StyleButton(back, UIButtonStyle.Secondary, 18f, UIStyler.RadiusMedium - 2);
            }
        }

        /// <summary>Kart içinde, verilen isimde metinli bir buton bulur ya da oluşturur (stil ayrıca uygulanır).</summary>
        private static Button EnsureSmallButton(Transform parent, string name, string label, TMP_FontAsset font)
        {
            RectTransform rt = UIStyler.EnsureRect(parent, name);
            Image img = UIStyler.GetOrAdd<Image>(rt.gameObject);
            Button b = UIStyler.GetOrAdd<Button>(rt.gameObject);
            b.targetGraphic = img;

            TextMeshProUGUI text = rt.GetComponentInChildren<TextMeshProUGUI>(true);
            if (text == null)
            {
                text = UIStyler.EnsureText(rt, "Text (TMP)", label, 15f, UITheme.TextPrimary,
                    FontStyles.Bold, TextAlignmentOptions.Center, font);
                UIStyler.Stretch(text.rectTransform);
            }
            return b;
        }

        // =====================================================================
        // Durum / hata mesajı
        // =====================================================================
        private static void StyleStatusText(Transform root)
        {
            TMP_Text status = FindText(root, "StatusText");
            if (status == null) return;

            UIStyler.Place(status.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, 56f), new Vector2(1100f, 40f));
            UIStyler.StyleText(status, 19f, UITheme.Hex("F4C9C4"), FontStyles.Bold);
            status.alignment = TextAlignmentOptions.Center;
            status.textWrappingMode = TextWrappingModes.Normal;
            UIStyler.AddTextBackdrop(status, UITheme.Hex("2A171B"), new Vector2(24f, 10f));
        }

        // =====================================================================
        // Yardımcılar
        // =====================================================================
        private static TMP_FontAsset FindFont(Transform root)
        {
            TMP_Text any = root.GetComponentInChildren<TMP_Text>(true);
            return any != null ? any.font : TMP_Settings.defaultFontAsset;
        }

        private static TMP_Text FindText(Transform root, string name)
        {
            Transform t = UIStyler.FindDeep(root, name);
            return t != null ? t.GetComponent<TMP_Text>() : null;
        }

        private static T FindComponent<T>(Transform root, string name) where T : Component
        {
            Transform t = UIStyler.FindDeep(root, name);
            return t != null ? t.GetComponent<T>() : null;
        }
    }
}
