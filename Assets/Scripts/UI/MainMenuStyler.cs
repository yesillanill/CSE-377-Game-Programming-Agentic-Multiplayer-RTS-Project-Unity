using RTS.Core;
using RTS.Localization;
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

            // Sahnedeki tüm sabit metinlere çeviri bileşeni (LocalizedText) kalıcı olarak eklenir
            LocalizedTextAttacher.Attach(canvasRoot);
        }

        // Oda kodu / gizlilik arayüzünün obje isimleri (LobbyManager bunlarla arar)
        public const string VisibilityDropdownName = "VisibilityDropdown";
        public const string JoinCodeGroupName = "JoinCodeGroup";
        public const string RoomCodeInputName = "RoomCodeInput";
        public const string JoinCodeButtonName = "JoinCodeButton";
        public const string RoomCodeBadgeName = "RoomCodeBadge";   // eski rozet (artık kullanılmıyor, varsa silinir)
        public const string ModeBadgeName = "ModeBadge";           // eski rozet (artık kullanılmıyor, varsa silinir)
        public const string RoomCodeTextName = "RoomCodeText";
        public const string RoomModeTextName = "RoomModeText";

        // Bekleme odası: "AI planlarını uygulamaya izin ver" (oda özelliği aiExec, yalnızca oda sahibi değiştirir)
        public const string AiExecRowName = "AiExecRow";
        public const string AiExecToggleName = "AiExecToggle";
        public const string AiExecLabelName = "AiExecLabel";
        public const string AiExecHintName = "AiExecHint";

        // Lobi: "AI'a Karşı Oyna" alanı (tek oyunculu VsAI; oda adı / public-private / aiExec seçimi YOK)
        public const string VsAiGroupName = "VsAiGroup";
        public const string VsAiTitleName = "VsAiTitle";
        public const string VsAiModeDropdownName = "VsAiModeDropdown";
        public const string VsAiStartButtonName = "VsAiStartButton";
        // Eski sürümlerin ayrı durum / açıklama objeleri (artık oluşturulmaz; araç çalışınca silinir)
        public const string VsAiStatusName = "VsAiStatus";
        public const string VsAiHintName = "VsAiHint";

        /// <summary>Oda gizlilik açılır listesinin İngilizce seçenek anahtarları (0: Public, 1: Private).</summary>
        public static readonly string[] VisibilityOptionKeys = { "Public", "Private" };

        /// <summary>
        /// Sadece Lobi ve Oda panellerini düzenler (oda kodu / Public-Private arayüzü dahil).
        /// Sahne, editör aracıyla henüz yeniden temalanmamışsa LobbyManager bunu çalışma zamanında çağırır.
        /// </summary>
        public static void ApplyLobbyAndRoomPanels(Transform canvasRoot)
        {
            if (canvasRoot == null)
                return;

            Color previousAccent = UITheme.Accent;
            UITheme.Accent = UITheme.Gold;
            try
            {
                TMP_FontAsset font = FindFont(canvasRoot);
                StyleLobbyPanel(UIStyler.FindDeep(canvasRoot, "LobbyPanel") as RectTransform, font);
                StyleRoomPanel(UIStyler.FindDeep(canvasRoot, "RoomPanel") as RectTransform, font);
                LocalizedTextAttacher.Attach(UIStyler.FindDeep(canvasRoot, "LobbyPanel"));
                LocalizedTextAttacher.Attach(UIStyler.FindDeep(canvasRoot, "RoomPanel"));
            }
            finally
            {
                UITheme.Accent = previousAccent;
            }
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

            RectTransform card = UIStyler.CreateCard(panel, "LobbyCard", new Vector2(860f, 880f), new Vector2(0f, -6f));
            card.SetAsFirstSibling();

            TextMeshProUGUI header = UIStyler.EnsureText(card, "Header", "Lobby", 40f, Color.white,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.Center, font, 10f);
            UIStyler.PlaceTop(header.rectTransform, 34f, new Vector2(ContentWidth, 50f));
            UIStyler.ApplyHeadingGradient(header, UITheme.Accent);
            UIStyler.AddTextShadow(header);

            TextMeshProUGUI sub = UIStyler.EnsureText(card, "SubHeader", "Create a room, pick one from the list or join with a room code", 18f,
                UITheme.TextSecondary, FontStyles.Normal, TextAlignmentOptions.Center, font);
            UIStyler.PlaceTop(sub.rectTransform, 88f, new Vector2(ContentWidth, 26f));

            // --- Oyuncu adı ---
            TextMeshProUGUI nameLabel = UIStyler.CreateSectionLabel(card, "PlayerNameLabel", "Player Name", font);
            UIStyler.PlaceTop(nameLabel.rectTransform, 186f, new Vector2(ContentWidth, 20f));

            TMP_InputField playerName = FindComponent<TMP_InputField>(panel, "PlayerNameInput");
            if (playerName != null)
            {
                UIStyler.Reparent(playerName.transform, card);
                UIStyler.PlaceTop((RectTransform)playerName.transform, 212f, new Vector2(ContentWidth, 52f));
                UIStyler.StyleInput(playerName, 22f);
            }

            // --- Oda oluşturma satırı: [Oda adı][Mod][Public/Private][Oda Kur] ---
            TextMeshProUGUI createLabel = UIStyler.CreateSectionLabel(card, "CreateRoomLabel", "Create Room", font);
            UIStyler.PlaceTop(createLabel.rectTransform, 284f, new Vector2(ContentWidth, 20f));

            TMP_InputField roomNameTemplate = null;
            Button createTemplate = null;

            Transform createGroup = UIStyler.FindDeep(panel, "CreateRoomGroup");
            if (createGroup != null)
            {
                UIStyler.Reparent(createGroup, card);
                UIStyler.PlaceTop((RectTransform)createGroup, 310f, new Vector2(ContentWidth, 52f));

                Vector2 left = new Vector2(0f, 0.5f);

                TMP_InputField roomName = FindComponent<TMP_InputField>(createGroup, "RoomNameInput");
                if (roomName != null)
                {
                    UIStyler.Place((RectTransform)roomName.transform, left, left, Vector2.zero, new Vector2(270f, 52f));
                    UIStyler.StyleInput(roomName, 20f);
                    roomName.characterLimit = 24;
                    if (roomName.placeholder is TMP_Text ph) ph.text = "Room name (optional)";
                    roomNameTemplate = roomName;
                }

                TMP_Dropdown mode = FindComponent<TMP_Dropdown>(createGroup, "ModeDropdown");
                if (mode != null)
                {
                    UIStyler.Place((RectTransform)mode.transform, left, left, new Vector2(282f, 0f), new Vector2(160f, 52f));
                    UIStyler.StyleDropdown(mode, 19f, 40f);
                }

                // Public / Private seçimi: yoksa mod açılır listesi kopyalanarak üretilir (aynı yapı ve stil)
                TMP_Dropdown visibility = FindComponent<TMP_Dropdown>(createGroup, VisibilityDropdownName);
                if (visibility == null && mode != null)
                {
                    visibility = CloneSelectable(mode, createGroup, VisibilityDropdownName);
                    visibility.onValueChanged = new TMP_Dropdown.DropdownEvent();
                }
                if (visibility != null)
                {
                    LocalizedDropdown.SetOptions(visibility, VisibilityOptionKeys, 0);
                    UIStyler.Place((RectTransform)visibility.transform, left, left, new Vector2(454f, 0f), new Vector2(150f, 52f));
                    UIStyler.StyleDropdown(visibility, 19f, 40f);
                }

                Button create = FindComponent<Button>(createGroup, "CreateButton");
                if (create != null)
                {
                    UIStyler.Place((RectTransform)create.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(164f, 52f));
                    UIStyler.StyleButton(create, UIButtonStyle.Primary, 18f, UIStyler.RadiusMedium - 2);
                    createTemplate = create;
                }
            }

            // --- "AI'a Karşı Oyna" alanı (başlığın hemen altında; oda kur satırındaki kontroller şablon olarak kullanılır) ---
            BuildVsAiGroup(card, font,
                createGroup != null ? FindComponent<TMP_Dropdown>(createGroup, "ModeDropdown") : null, createTemplate);

            // --- Kodla katılma satırı: [4 haneli oda kodu][Katıl] ---
            TextMeshProUGUI joinLabel = UIStyler.CreateSectionLabel(card, "JoinCodeLabel", "Join with Code", font);
            UIStyler.PlaceTop(joinLabel.rectTransform, 380f, new Vector2(ContentWidth, 20f));

            RectTransform joinGroup = UIStyler.EnsureRect(card, JoinCodeGroupName);
            UIStyler.PlaceTop(joinGroup, 406f, new Vector2(ContentWidth, 52f));

            TMP_InputField codeInput = FindComponent<TMP_InputField>(joinGroup, RoomCodeInputName);
            if (codeInput == null && roomNameTemplate != null)
            {
                codeInput = CloneSelectable(roomNameTemplate, joinGroup, RoomCodeInputName);
                codeInput.onValueChanged = new TMP_InputField.OnChangeEvent();
                codeInput.onEndEdit = new TMP_InputField.SubmitEvent();
                codeInput.onSubmit = new TMP_InputField.SubmitEvent();
                codeInput.text = string.Empty;
            }
            if (codeInput != null)
            {
                UIStyler.Place((RectTransform)codeInput.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(604f, 52f));
                UIStyler.StyleInput(codeInput, 20f);
                codeInput.lineType = TMP_InputField.LineType.SingleLine;
                codeInput.contentType = TMP_InputField.ContentType.Custom;
                codeInput.inputType = TMP_InputField.InputType.Standard;
                codeInput.keyboardType = TouchScreenKeyboardType.NumberPad;
                codeInput.characterValidation = TMP_InputField.CharacterValidation.Digit;
                codeInput.characterLimit = 4;
                if (codeInput.placeholder is TMP_Text ph) ph.text = "Enter 4-digit room code";
            }

            Button joinCode = FindComponent<Button>(joinGroup, JoinCodeButtonName);
            if (joinCode == null && createTemplate != null)
            {
                joinCode = CloneSelectable(createTemplate, joinGroup, JoinCodeButtonName);
                joinCode.onClick = new Button.ButtonClickedEvent();
            }
            if (joinCode != null)
            {
                TMP_Text joinText = joinCode.GetComponentInChildren<TMP_Text>(true);
                if (joinText != null) joinText.text = "Join";
                UIStyler.Place((RectTransform)joinCode.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(164f, 52f));
                UIStyler.StyleButton(joinCode, UIButtonStyle.Secondary, 18f, UIStyler.RadiusMedium - 2);
            }

            // --- Oda listesi (sadece Public odalar) ---
            TextMeshProUGUI roomsLabel = UIStyler.CreateSectionLabel(card, "RoomsLabel", "Open Rooms", font);
            UIStyler.PlaceTop(roomsLabel.rectTransform, 474f, new Vector2(ContentWidth, 20f));

            ScrollRect scroll = FindComponent<ScrollRect>(panel, "RoomListScroll");
            if (scroll != null)
            {
                UIStyler.Reparent(scroll.transform, card);
                // VsAI alanı tek satıra inince boşalan alan listeye verildi: 236 px (alt kenar 736 px; Geri butonu 794'te başlar)
                UIStyler.PlaceTop((RectTransform)scroll.transform, 500f, new Vector2(ContentWidth, 236f));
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

            TextMeshProUGUI hint = UIStyler.EnsureText(card, "Hint", "Rooms hold 2 players  ·  Private rooms can only be joined with their code", 15f,
                UITheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.MidlineRight, font);
            UIStyler.Place(hint.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 48f), new Vector2(560f, 24f));
        }

        /// <summary>
        /// Lobi kartının üstündeki "AI'a Karşı Oyna" alanı — TEK SATIR (Horizontal Layout Group), soldan sağa:
        ///   [PLAY VS AI başlığı][Mod açılır listesi (Medieval / Sci-Fi)][Create Room butonu]
        /// Çerçeve / arka plan paneli ve açıklama satırı YOKTUR (eski sürümlerden kalan Border / VsAiHint / VsAiStatus objeleri
        /// ve grubun Image bileşeni silinir; idempotent). AI servis durumu ve "bot basit modda" uyarısı lobinin mevcut
        /// StatusText'inde gösterilir (LobbyManager). Public/private, oda adı ve aiExec seçimi bu alanda yoktur.
        /// Satır yüksekliği diğer lobi satırlarıyla aynı (52 px); kart içinde y = 118..170.
        /// </summary>
        private static void BuildVsAiGroup(RectTransform card, TMP_FontAsset font, TMP_Dropdown modeTemplate, Button buttonTemplate)
        {
            RectTransform group = UIStyler.EnsureRect(card, VsAiGroupName);
            UIStyler.PlaceTop(group, 118f, new Vector2(ContentWidth, 52f));

            // Eski çerçeve / arka plan / açıklama / durum objelerini kaldır (tekrar oluşmaz)
            DestroyIfExists(group.GetComponent<Image>());
            DestroyIfExists(group.GetComponent<Outline>());
            DestroyIfExists(group.Find("Border"));
            DestroyIfExists(group.Find(VsAiHintName));
            DestroyIfExists(group.Find(VsAiStatusName));

            HorizontalLayoutGroup row = UIStyler.GetOrAdd<HorizontalLayoutGroup>(group.gameObject);
            row.spacing = 12f;
            row.padding = new RectOffset(0, 0, 0, 0);
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = true;

            // Başlık: lobi bölüm etiketleriyle aynı stil (kalın, büyük harf), vurgu renginde ve satır yüksekliğinde
            TextMeshProUGUI title = UIStyler.EnsureText(group, VsAiTitleName, "Play vs AI", 18f, UITheme.Accent,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.MidlineLeft, font, 4f);
            title.textWrappingMode = TextWrappingModes.NoWrap;
            LayoutElement titleLe = UIStyler.GetOrAdd<LayoutElement>(title.gameObject);
            titleLe.minWidth = 160f;
            titleLe.flexibleWidth = 1f;

            TMP_Dropdown mode = FindComponent<TMP_Dropdown>(group, VsAiModeDropdownName);
            if (mode == null && modeTemplate != null)
            {
                mode = CloneSelectable(modeTemplate, group, VsAiModeDropdownName);
                mode.onValueChanged = new TMP_Dropdown.DropdownEvent();
            }
            if (mode != null)
            {
                UIStyler.StyleDropdown(mode, 19f, 40f);   // oda kur satırındaki mod listesiyle aynı stil
                LayoutElement le = UIStyler.GetOrAdd<LayoutElement>(mode.gameObject);
                le.preferredWidth = 200f;
                le.minWidth = 160f;
                le.flexibleWidth = 0f;
            }

            Button start = FindComponent<Button>(group, VsAiStartButtonName);
            if (start == null && buttonTemplate != null)
            {
                start = CloneSelectable(buttonTemplate, group, VsAiStartButtonName);
                start.onClick = new Button.ButtonClickedEvent();
            }
            if (start != null)
            {
                TMP_Text startText = start.GetComponentInChildren<TMP_Text>(true);
                if (startText != null) startText.text = "Create Room";
                UIStyler.StyleButton(start, UIButtonStyle.Primary, 18f, UIStyler.RadiusMedium - 2); // oda kur butonuyla aynı
                LayoutElement le = UIStyler.GetOrAdd<LayoutElement>(start.gameObject);
                le.preferredWidth = 164f;
                le.minWidth = 140f;
                le.flexibleWidth = 0f;
            }

            // Sıra: başlık, mod, buton
            title.transform.SetSiblingIndex(0);
            if (mode != null) mode.transform.SetSiblingIndex(1);
            if (start != null) start.transform.SetSiblingIndex(2);
        }

        /// <summary>Editörde DestroyImmediate, oyunda Destroy (idempotent temizlik).</summary>
        private static void DestroyIfExists(Object o)
        {
            if (o == null) return;
            Object target = o is Transform t ? t.gameObject : o;
            if (Application.isPlaying) Object.Destroy(target);
            else Object.DestroyImmediate(target);
        }

        /// <summary>
        /// Var olan (stillendirilmiş) bir kontrolü kopyalayarak aynı yapıda yeni bir kontrol üretir.
        /// Çağıran taraf kopyanın olay (event) dinleyicilerini sıfırlamalıdır.
        /// </summary>
        private static T CloneSelectable<T>(T template, Transform parent, string name) where T : Component
        {
            GameObject go = Object.Instantiate(template.gameObject, parent, false);
            go.name = name;
            go.SetActive(true);
            return go.GetComponent<T>();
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
                r.anchorMax = new Vector2(0.36f, 1f);
                r.offsetMin = new Vector2(26f, 0f);
                r.offsetMax = new Vector2(-6f, 0f);
            }

            // Mod + "AI uygulama: Açık/Kapalı" tek satırda: geniş alan, satır kaydırma yok, gerekirse yazı 14 → 10 küçülür
            TMP_Text mode = FindText(item.transform, "ModeText");
            if (mode != null)
            {
                UIStyler.StyleText(mode, 14f, UITheme.Accent, FontStyles.Bold | FontStyles.UpperCase, 3f);
                mode.alignment = TextAlignmentOptions.MidlineLeft;
                mode.textWrappingMode = TextWrappingModes.NoWrap;
                mode.overflowMode = TextOverflowModes.Ellipsis;
                mode.enableAutoSizing = true;
                mode.fontSizeMin = 10f;
                mode.fontSizeMax = 14f;
                mode.rectTransform.anchorMin = new Vector2(0.36f, 0f);
                mode.rectTransform.anchorMax = new Vector2(0.72f, 1f);
            }

            TMP_Text count = FindText(item.transform, "PlayerCountText");
            if (count != null)
            {
                UIStyler.StyleText(count, 19f, UITheme.TextSecondary, FontStyles.Bold);
                count.alignment = TextAlignmentOptions.Center;
                count.rectTransform.anchorMin = new Vector2(0.72f, 0f);
                count.rectTransform.anchorMax = new Vector2(0.82f, 1f);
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

            // Oda adının altında, alt alta düz beyaz metin: "Mode: ..." ve "Code: ...  ·  Public/Private".
            // Çerçeve / rozet / çizgi gibi süsleme yoktur; önceden oluşturulmuş rozetler kaldırılır.
            Transform oldModeBadge = card.Find(ModeBadgeName);
            TMP_Text modeText = oldModeBadge != null ? FindText(oldModeBadge, RoomModeTextName) : null;
            if (modeText == null) modeText = FindComponent<TMP_Text>(card, RoomModeTextName);
            if (modeText == null) modeText = FindText(panel, RoomModeTextName);
            if (modeText != null)
            {
                UIStyler.Reparent(modeText.transform, card);
                StyleRoomInfoLine(modeText, 120f);
            }

            Transform oldCodeBadge = card.Find(RoomCodeBadgeName);
            TMP_Text codeText = FindText(panel, RoomCodeTextName);
            if (codeText == null)
            {
                codeText = UIStyler.EnsureText(card, RoomCodeTextName, "Code: ----", 20f, Color.white,
                    FontStyles.Normal, TextAlignmentOptions.Center, font);
            }
            UIStyler.Reparent(codeText.transform, card);
            StyleRoomInfoLine(codeText, 148f);

            // Metinler dışarı taşındıktan sonra eski rozetler (arka plan + kenarlık) silinir
            if (oldModeBadge != null) UIStyler.RemoveChild(card, ModeBadgeName);
            if (oldCodeBadge != null) UIStyler.RemoveChild(card, RoomCodeBadgeName);

            // Bilgi satırlarının altındaki sarı ayırıcı çizgi kullanılmıyor (önceden eklendiyse kaldırılır)
            UIStyler.RemoveChild(card, "Divider");

            TextMeshProUGUI playersLabel = UIStyler.CreateSectionLabel(card, "PlayersLabel", "Players", font);
            UIStyler.PlaceTop(playersLabel.rectTransform, 204f, new Vector2(640f, 20f));

            CreatePlayerSlot(card, "Player1Slot", 230f, TeamColorHelper.Player1Blue, FindText(panel, "Player1Text"));
            CreatePlayerSlot(card, "Player2Slot", 312f, TeamColorHelper.Player2Red, FindText(panel, "Player2Text"));

            // AI plan uygulama ayarı: oyuncu slotlarının altında; host değiştirir, diğer oyuncu salt okunur görür
            RectTransform aiRow = UIStyler.EnsureRect(card, AiExecRowName);
            UIStyler.PlaceTop(aiRow, 396f, new Vector2(640f, 32f));
            Toggle aiToggle = UIStyler.EnsureCheckbox(aiRow, AiExecToggleName, 22f);
            UIStyler.Place((RectTransform)aiToggle.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(22f, 22f));
            aiToggle.isOn = false;
            TextMeshProUGUI aiLabel = UIStyler.EnsureText(aiRow, AiExecLabelName, "Allow applying AI plans", 17f, UITheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft, font);
            UIStyler.Place(aiLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(38f, 0f), new Vector2(330f, 30f));
            TextMeshProUGUI aiHint = UIStyler.EnsureText(aiRow, AiExecHintName, "Only the room host can change this.", 13f, UITheme.TextMuted,
                FontStyles.Italic, TextAlignmentOptions.MidlineRight, font);
            UIStyler.Place(aiHint.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(270f, 30f));

            // Butonlar yatay sırada; Başlat butonu sadece host'ta görünür, Ayrıl tek kalırsa ortalanır
            RectTransform row = UIStyler.EnsureRect(card, "ButtonRow");
            UIStyler.PlaceTop(row, 444f, new Vector2(640f, 60f));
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

        /// <summary>Oda adının altındaki bilgi satırı: oda adından küçük, beyaz, süslemesiz, ortalı metin.</summary>
        private static void StyleRoomInfoLine(TMP_Text text, float y)
        {
            UIStyler.PlaceTop(text.rectTransform, y, new Vector2(640f, 28f));
            UIStyler.StyleText(text, 20f, Color.white, FontStyles.Normal);
            text.alignment = TextAlignmentOptions.Center;
            text.richText = true;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate;
            text.gameObject.SetActive(true);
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

        // Dil seçimi (English / Türkçe) obje isimleri (SettingsMenuController bunlarla arar)
        public const string LanguageLabelName = "LanguageLabel";
        public const string LanguageEnglishButtonName = "LanguageButton_EN";
        public const string LanguageTurkishButtonName = "LanguageButton_TR";
        public const string LanguageSelectedMarkerName = "Selected";
        public const string LanguageFlagName = "Flag";
        public const string EnglishFlagPath = "Assets/Art/Flags/GB_ENG.png";
        public const string TurkishFlagPath = "Assets/Art/Flags/TR.png";

        // Dil butonlarındaki adlar dilin kendi dilinde yazılır ve çevrilmez
        private const string EnglishLanguageLabel = "English";
        private const string TurkishLanguageLabel = "Türkçe";

        public static void StyleSettingsPanel(RectTransform panel, TMP_FontAsset font)
        {
            StyleSettingsPanel(panel, font, null, null);
        }

        /// <summary>
        /// Ayarlar penceresini düzenler: Dil (bayraklı English / Türkçe butonları), Görüntü Modu, Müzik, Parlaklık.
        /// Bayrak sprite'ları verilmezse editörde Assets/Art/Flags klasöründen yüklenir.
        /// </summary>
        public static void StyleSettingsPanel(RectTransform panel, TMP_FontAsset font, Sprite englishFlag, Sprite turkishFlag)
        {
            if (panel == null) return;

            Vector2 c = new Vector2(0.5f, 0.5f);
            const float rowWidth = 360f;
            // Yan butonlar Türkçe yazılara ("KAPALI", "SIFIRLA") da yetecek genişlikte
            const float sideButtonWidth = 96f;
            const float rowGap = 12f;
            const float sliderWidth = rowWidth - sideButtonWidth - rowGap;            // 252
            const float sliderX = -rowWidth * 0.5f + sliderWidth * 0.5f;             // -54
            const float sideButtonX = rowWidth * 0.5f - sideButtonWidth * 0.5f;      // 132
            const float languageButtonWidth = (rowWidth - rowGap) * 0.5f;            // 174

            RectTransform card = UIStyler.MakeModal(panel, new Vector2(460f, 610f));

            TMP_Text title = FindText(panel, "SettingsTitleText");
            if (title != null)
            {
                UIStyler.Place(title.rectTransform, c, c, new Vector2(0f, 251f), new Vector2(400f, 44f));
                UIStyler.StyleText(title, 30f, Color.white, FontStyles.Bold | FontStyles.UpperCase, 8f);
                title.alignment = TextAlignmentOptions.Center;
                UIStyler.ApplyHeadingGradient(title, UITheme.Accent);
                UIStyler.AddTextShadow(title);
            }

            // Başlık altındaki sarı ayırıcı çizgi kullanılmıyor (önceden eklendiyse kaldırılır)
            UIStyler.RemoveChild(card, "Divider");

            // ---- Dil: bayraklı iki buton (seçili olan vurgulu çerçeveyle gösterilir) ----
            TextMeshProUGUI languageLabel = UIStyler.CreateSectionLabel(card, LanguageLabelName, "Language", font);
            UIStyler.Place(languageLabel.rectTransform, c, c, new Vector2(0f, 173f), new Vector2(rowWidth, 20f));

#if UNITY_EDITOR
            if (englishFlag == null) englishFlag = LoadFlagSprite(EnglishFlagPath);
            if (turkishFlag == null) turkishFlag = LoadFlagSprite(TurkishFlagPath);
#endif
            Button english = EnsureLanguageButton(card, LanguageEnglishButtonName, EnglishLanguageLabel, englishFlag, font);
            UIStyler.Place((RectTransform)english.transform, c, c,
                new Vector2(-rowWidth * 0.5f + languageButtonWidth * 0.5f, 131f), new Vector2(languageButtonWidth, 52f));

            Button turkish = EnsureLanguageButton(card, LanguageTurkishButtonName, TurkishLanguageLabel, turkishFlag, font);
            UIStyler.Place((RectTransform)turkish.transform, c, c,
                new Vector2(rowWidth * 0.5f - languageButtonWidth * 0.5f, 131f), new Vector2(languageButtonWidth, 52f));

            // Sahne varsayılan dil (English) seçili olarak kaydedilir; çalışma zamanında kayıtlı dile göre güncellenir
            SetLanguageButtonSelected(english, true);
            SetLanguageButtonSelected(turkish, false);

            // ---- Görüntü modu ----
            TextMeshProUGUI label = UIStyler.CreateSectionLabel(card, "DisplayModeLabel", "Display Mode", font);
            UIStyler.Place(label.rectTransform, c, c, new Vector2(0f, 83f), new Vector2(rowWidth, 20f));

            // "Display Mode: ..." durum metni açılır liste ile aynı bilgiyi verdiği için tamamen kaldırılır.
            // (Gizli bırakıldığında HUD'un üst bar mod etiketi aynı isim yüzünden yanlışlıkla buna bağlanıp onu görünür yapıyordu.)
            Transform status = UIStyler.FindDeep(panel, "ModeStatusText");
            if (status != null) UIStyler.RemoveChild(status.parent, status.name);

            TMP_Dropdown dd = FindComponent<TMP_Dropdown>(panel, "DisplayModeDropdown");
            if (dd != null)
            {
                UIStyler.Place((RectTransform)dd.transform, c, c, new Vector2(0f, 41f), new Vector2(rowWidth, 52f));
                UIStyler.StyleDropdown(dd, 20f, 42f);
                // Seçenekler İngilizce anahtarlarla sahneye kaydedilir; dil değişince LocalizedDropdown yeniler
                LocalizedDropdown.SetOptions(dd, SettingsMenuController.DisplayModeOptionKeys, dd.value);
            }

            // ---- Müzik: ses kaydırıcısı + aç/kapa ----
            TextMeshProUGUI musicLabel = UIStyler.CreateSectionLabel(card, "MusicLabel", "Music", font);
            UIStyler.Place(musicLabel.rectTransform, c, c, new Vector2(0f, -9f), new Vector2(rowWidth, 20f));

            TextMeshProUGUI musicValue = UIStyler.EnsureText(card, MusicVolumeValueName, "50%", 15f, UITheme.Accent,
                FontStyles.Bold, TextAlignmentOptions.MidlineRight, font, 1f);
            UIStyler.Place(musicValue.rectTransform, c, c, new Vector2(sliderX, -9f), new Vector2(sliderWidth, 20f));

            Slider musicSlider = UIStyler.EnsureSlider(card, MusicVolumeSliderName);
            UIStyler.Place((RectTransform)musicSlider.transform, c, c, new Vector2(sliderX, -47f), new Vector2(sliderWidth, 22f));
            musicSlider.minValue = 0f;
            musicSlider.maxValue = 1f;
            musicSlider.wholeNumbers = false;
            UIStyler.StyleSlider(musicSlider, UITheme.Accent);

            Button musicToggle = EnsureSmallButton(card, MusicToggleButtonName, "On", font);
            UIStyler.Place((RectTransform)musicToggle.transform, c, c, new Vector2(sideButtonX, -47f), new Vector2(sideButtonWidth, 38f));
            UIStyler.StyleButton(musicToggle, UIButtonStyle.Secondary, 15f, UIStyler.RadiusMedium - 2);
            FitButtonLabel(musicToggle, 10f, 15f);

            // ---- Parlaklık: kaydırıcı + sıfırla ----
            TextMeshProUGUI brightnessLabel = UIStyler.CreateSectionLabel(card, "BrightnessLabel", "Brightness", font);
            UIStyler.Place(brightnessLabel.rectTransform, c, c, new Vector2(0f, -85f), new Vector2(rowWidth, 20f));

            TextMeshProUGUI brightnessValue = UIStyler.EnsureText(card, BrightnessValueName, "100%", 15f, UITheme.Accent,
                FontStyles.Bold, TextAlignmentOptions.MidlineRight, font, 1f);
            UIStyler.Place(brightnessValue.rectTransform, c, c, new Vector2(sliderX, -85f), new Vector2(sliderWidth, 20f));

            Slider brightnessSlider = UIStyler.EnsureSlider(card, BrightnessSliderName);
            UIStyler.Place((RectTransform)brightnessSlider.transform, c, c, new Vector2(sliderX, -123f), new Vector2(sliderWidth, 22f));
            brightnessSlider.minValue = ScreenBrightness.MinBrightness;
            brightnessSlider.maxValue = ScreenBrightness.MaxBrightness;
            brightnessSlider.wholeNumbers = false;
            UIStyler.StyleSlider(brightnessSlider, UITheme.Accent);

            Button brightnessReset = EnsureSmallButton(card, BrightnessResetButtonName, "Reset", font);
            UIStyler.Place((RectTransform)brightnessReset.transform, c, c, new Vector2(sideButtonX, -123f), new Vector2(sideButtonWidth, 38f));
            UIStyler.StyleButton(brightnessReset, UIButtonStyle.Ghost, 14f, UIStyler.RadiusMedium - 2);
            FitButtonLabel(brightnessReset, 10f, 14f);

            TextMeshProUGUI hint = UIStyler.EnsureText(card, "Hint", "Changes are applied instantly and saved.", 15f,
                UITheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.Center, font);
            UIStyler.Place(hint.rectTransform, c, c, new Vector2(0f, -171f), new Vector2(400f, 22f));

            Button back = FindComponent<Button>(panel, "SettingsBackButton");
            if (back != null)
            {
                UIStyler.Place((RectTransform)back.transform, c, c, new Vector2(0f, -239f), new Vector2(220f, 52f));
                UIStyler.StyleButton(back, UIButtonStyle.Secondary, 18f, UIStyler.RadiusMedium - 2);
            }

            // Kodla yazılan metinler sahneye her zaman İngilizce varsayılanlarıyla kaydedilir (çeviri yalnızca oyunda yapılır)
            SetTextIfFound(musicToggle.GetComponentInChildren<TMP_Text>(true), "On");
            SetTextIfFound(FindButtonLabel(panel, "FullscreenButton"), "[x] Full Screen");
            SetTextIfFound(FindButtonLabel(panel, "WindowedButton"), "[ ] Windowed");

            // Paneldeki sabit metinler (başlık, bölüm etiketleri, butonlar) dile göre çevrilsin
            LocalizedTextAttacher.Attach(panel);
        }

        public static void SetTextIfFound(TMP_Text text, string value)
        {
            if (text != null && text.text != value) text.text = value;
        }

        public static TMP_Text FindButtonLabel(Transform root, string buttonName)
        {
            Transform t = UIStyler.FindDeep(root, buttonName);
            return t != null ? t.GetComponentInChildren<TMP_Text>(true) : null;
        }

        /// <summary>Buton yazısı uzun bir dilde (ör. Türkçe) taşmasın diye yazı boyutu kenar boşluklu otomatik küçülür.</summary>
        public static void FitButtonLabel(Button button, float minSize, float maxSize)
        {
            TMP_Text label = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
            if (label == null) return;
            label.enableAutoSizing = true;
            label.fontSizeMin = minSize;
            label.fontSizeMax = maxSize;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.margin = new Vector4(6f, 0f, 6f, 0f);
        }

        /// <summary>Bayraklı dil butonunu bulur ya da oluşturur: [Bayrak][Dil adı] + seçiliyken görünen vurgu çerçevesi.</summary>
        private static Button EnsureLanguageButton(Transform parent, string name, string label, Sprite flag, TMP_FontAsset font)
        {
            RectTransform rt = UIStyler.EnsureRect(parent, name);
            Image img = UIStyler.GetOrAdd<Image>(rt.gameObject);
            Button b = UIStyler.GetOrAdd<Button>(rt.gameObject);
            b.targetGraphic = img;

            TextMeshProUGUI text = UIStyler.EnsureText(rt, "Text (TMP)", label, 17f, UITheme.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft, font);
            UIStyler.StyleButton(b, UIButtonStyle.Secondary, 17f, UIStyler.RadiusMedium - 2, false);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            UIStyler.Stretch(text.rectTransform, 62f, 0f, 12f, 0f);

            // Bayrak: kare sprite, solda; seçili olmayan dilde hafif soluk
            Image flagImg = UIStyler.EnsureImage(rt, LanguageFlagName, flag, Color.white);
            if (flag != null) UIStyler.SetSprite(flagImg, flag);
            flagImg.preserveAspect = true;
            flagImg.enabled = flagImg.sprite != null;
            UIStyler.Place(flagImg.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(34f, 34f));

            // Seçili dil vurgusu: altın renkli kalın çerçeve (butonun kendi çerçevesinin üstünde)
            Image selected = UIStyler.EnsureImage(rt, LanguageSelectedMarkerName,
                UITheme.RoundedOutline(UIStyler.RadiusMedium - 2, 2.5f), UITheme.Accent);
            UIStyler.Stretch(selected.rectTransform);
            selected.transform.SetSiblingIndex(1);
            text.transform.SetAsLastSibling();
            return b;
        }

        /// <summary>Dil butonunun seçili görünümünü ayarlar (vurgu çerçevesi + bayrak / yazı opaklığı). Çalışma zamanında da kullanılır.</summary>
        public static void SetLanguageButtonSelected(Button button, bool selected)
        {
            if (button == null) return;
            Transform t = button.transform;

            Transform marker = t.Find(LanguageSelectedMarkerName);
            if (marker != null && marker.gameObject.activeSelf != selected) marker.gameObject.SetActive(selected);

            Transform flagTr = t.Find(LanguageFlagName);
            Image flag = flagTr != null ? flagTr.GetComponent<Image>() : null;
            if (flag != null) flag.color = selected ? Color.white : new Color(1f, 1f, 1f, 0.55f);

            TMP_Text text = button.GetComponentInChildren<TMP_Text>(true);
            if (text != null) text.color = selected ? UITheme.Accent : UITheme.TextSecondary;
        }

#if UNITY_EDITOR
        /// <summary>Bayrak dokusu "Multiple" sprite modunda olabilir; dosyadaki ilk sprite döndürülür.</summary>
        public static Sprite LoadFlagSprite(string assetPath)
        {
            Sprite direct = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (direct != null) return direct;

            foreach (Object o in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(assetPath))
            {
                if (o is Sprite s) return s;
            }
            return null;
        }
#endif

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
