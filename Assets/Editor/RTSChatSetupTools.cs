#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using RTS.AI;
using RTS.Chat;
using RTS.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RTS.EditorTools
{
    /// <summary>
    /// Sohbet panelini (Oyuncu / AI Komutan sekmeleri), AI plan onay kartını ve bekleme odasındaki AI ayarını sahnelere ve
    /// UI prefab'larına kalıcı olarak kurar. Görünüm UI tema hattıyla birlikte üretilir (sprite'lar Assets/Art/UI/Generated'e
    /// asset olarak yazılır), bu yüzden menü komutları tema aracını çalıştırır; tema aracı da her çalıştığında bu adımları
    /// tekrarlar (idempotent).
    ///  - Assets/Prefabs/UI/ChatMessage.prefab, AiPlanCard.prefab (madde satırları + işaret kutucukları)
    ///  - Assets/Resources/HudStyle.asset (HUD panel rengi; ilk oluşturulurken alt HUD panelinden okunur)
    ///  - Game: HUD_Canvas/BottomPanel/ChatTabRail (AI / Oyuncu ikon sekmeleri) + ChatPanel (+ ChatPanelController)
    ///  - Game: sahne kökünde AI_Systems (AiGatewayClient, AiGatewayLauncher, PlayerChatService, AiEventRecorder)
    ///  - MainMenu: RoomPanel'de "AI planlarını uygulamaya izin ver" toggle'ı, LobbyManager referansları
    /// </summary>
    public static class RTSChatSetupTools
    {
        public const string MessagePrefabPath = "Assets/Prefabs/UI/ChatMessage.prefab";
        public const string PlanCardPrefabPath = "Assets/Prefabs/UI/AiPlanCard.prefab";
        public const string HudStylePath = "Assets/Resources/HudStyle.asset";
        private const string FontSourcePrefab = "Assets/Prefabs/UI/CommandButton.prefab";
        public const string SystemsObjectName = "AI_Systems";

        public const string PlayerIconPath = "Assets/Art/UI/Icons/user-solid.png";
        public const string AiIconPath = "Assets/Art/UI/Icons/robot-solid.png";

        // Console raporu için bu çalıştırmada toplanan bilgiler
        private static readonly List<string> IconReport = new List<string>();
        private static string hudColorReport = string.Empty;

        [MenuItem("Tools/RTS/Setup Chat Panel (Player + AI Commander)", priority = 61)]
        public static void SetupChatPanel()
        {
            RTSUIThemeTools.ApplyThemeToScenesAndPrefabs();
        }

        [MenuItem("Tools/RTS/Setup AI Plan Approval (Room Setting + Plan Card)", priority = 62)]
        public static void SetupAiPlanApproval()
        {
            RTSUIThemeTools.ApplyThemeToScenesAndPrefabs();
        }

        [MenuItem("Tools/RTS/Fix Chat Tab Buttons", priority = 63)]
        public static void FixChatTabButtons()
        {
            RTSUIThemeTools.ApplyThemeToScenesAndPrefabs();
        }

        private static TMP_FontAsset FindFont()
        {
            GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(FontSourcePrefab);
            TMP_Text t = src != null ? src.GetComponentInChildren<TMP_Text>(true) : null;
            return t != null && t.font != null ? t.font : TMP_Settings.defaultFontAsset;
        }

        // =====================================================================================================
        // İkonlar
        // =====================================================================================================

        /// <summary>
        /// Sekme ikonlarını tek parça UI sprite'ı olarak içe aktarır (Unity yeni PNG'leri "Multiple" modda parçalara
        /// bölmüştü), Alpha Is Transparency açar, PNG'de opak beyaz arka plan olup olmadığını kontrol edip uyarır
        /// (dosya değiştirilmez) ve ChatPanelStyler'a verir. Eşleme dosya adından: user → Oyuncu, robot → AI.
        /// </summary>
        public static void ConfigureTabIcons()
        {
            IconReport.Clear();
            ChatPanelStyler.PlayerTabIcon = LoadSingleSprite(PlayerIconPath, "PlayerTabButton");
            ChatPanelStyler.AiTabIcon = LoadSingleSprite(AiIconPath, "AiTabButton");
        }

        private static Sprite LoadSingleSprite(string path, string button)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                IconReport.Add($"{button}: ikon bulunamadı ({path})");
                Debug.LogWarning($"[RTSChatSetupTools] İkon bulunamadı: {path}");
                return null;
            }

            if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single ||
                !importer.alphaIsTransparency || importer.mipmapEnabled || importer.maxTextureSize != 256)
            {
                importer.textureType = TextureImporterType.Sprite; // Sprite (2D and UI)
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = 256; // ekranda ~28 px gösterilir
                importer.SaveAndReimport();
                IconReport.Add($"{button}: import ayarları düzeltildi (Sprite 2D/UI, Single, Alpha Is Transparency)");
            }

            string background = CheckOpaqueBackground(path);
            if (background != null)
            {
                IconReport.Add($"{button}: UYARI {background}");
                Debug.LogWarning($"[RTSChatSetupTools] {path}: {background} Dosya değiştirilmedi; saydam arka planlı PNG kullanın.");
            }

            IconReport.Add($"{button} ← {path}");
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        /// <summary>PNG'de alfa kanalı yoksa veya köşe pikselleri opak beyazsa açıklama döner; aksi halde null.</summary>
        private static string CheckOpaqueBackground(string path)
        {
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(path))) return null;
                Color[] corners =
                {
                    tex.GetPixel(0, 0), tex.GetPixel(tex.width - 1, 0),
                    tex.GetPixel(0, tex.height - 1), tex.GetPixel(tex.width - 1, tex.height - 1)
                };
                int opaqueWhite = 0, opaque = 0;
                foreach (Color c in corners)
                {
                    if (c.a > 0.9f) opaque++;
                    if (c.a > 0.9f && c.r > 0.9f && c.g > 0.9f && c.b > 0.9f) opaqueWhite++;
                }
                if (opaqueWhite >= 3) return "PNG köşeleri opak beyaz: ikonun arkasında beyaz kare görünür.";
                if (opaque == 4) return "PNG köşeleri opak (saydam arka plan yok gibi görünüyor).";
                return null;
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }

        // =====================================================================================================
        // HUD rengi (HudStyle)
        // =====================================================================================================

        /// <summary>
        /// HudStyle asset'ini yükler (yoksa oluşturur) ve autoSampleFromHud açıksa rengini HUD'daki panellerin GÖRÜNEN
        /// renginden yeniden hesaplar: panelin iç zemini (InsetBody: Image.color × sprite) alt HUD panelinin
        /// (BottomPanel gradyanı) üzerine alfa ile bindirilir. Sırasıyla ChatPanel, CommandPanel, SelectionInfo denenir.
        /// autoSampleFromHud kapatılırsa elle girilen renk korunur.
        /// </summary>
        public static HudStyle EnsureHudStyle(Transform canvasRoot)
        {
            HudStyle style = AssetDatabase.LoadAssetAtPath<HudStyle>(HudStylePath);
            bool created = false;
            if (style == null)
            {
                if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
                style = ScriptableObject.CreateInstance<HudStyle>();
                AssetDatabase.CreateAsset(style, HudStylePath);
                created = true;
            }

            if (!style.autoSampleFromHud && !created)
            {
                hudColorReport = $"#{ColorUtility.ToHtmlStringRGBA(style.panelColor)} (elle sabitlendi; autoSampleFromHud kapalı)";
                return style;
            }

            if (TrySampleHudPanelColor(canvasRoot, out Color color, out string source))
            {
                style.panelColor = color;
                style.sampledFrom = source;
                EditorUtility.SetDirty(style);
                AssetDatabase.SaveAssets();
                hudColorReport = $"#{ColorUtility.ToHtmlStringRGBA(color)} ({source} görünen renginden okundu → {HudStylePath})";
            }
            else
            {
                hudColorReport = $"#{ColorUtility.ToHtmlStringRGBA(style.panelColor)} (HUD paneli bulunamadı, mevcut değer korundu)";
            }
            return style;
        }

        /// <summary>Panelin ekranda görünen rengini hesaplar (iç zemin, alt HUD zemininin üzerine alfa ile bindirilir).</summary>
        private static bool TrySampleHudPanelColor(Transform canvasRoot, out Color color, out string source)
        {
            color = default;
            source = string.Empty;
            if (canvasRoot == null) return false;

            Color background = Color.black;
            Transform bottom = UIStyler.FindDeep(canvasRoot, "BottomPanel");
            Image bottomImage = bottom != null ? bottom.GetComponent<Image>() : null;
            if (bottomImage != null)
            {
                background = Multiply(bottomImage.color, bottomImage.sprite != null ? SampleSpriteCenter(bottomImage.sprite) : Color.white);
            }

            foreach (string panelName in new[] { ChatPanelStyler.PanelName, "CommandPanel", "SelectionInfo" })
            {
                Transform panel = UIStyler.FindDeep(canvasRoot, panelName);
                Transform inset = panel != null ? panel.Find("InsetBody") : null;
                Image insetImage = inset != null ? inset.GetComponent<Image>() : null;
                if (insetImage == null) continue;

                Color fg = Multiply(insetImage.color, insetImage.sprite != null ? SampleSpriteCenter(insetImage.sprite) : Color.white);
                float a = fg.a;
                float bgA = background.a;
                color = new Color(
                    fg.r * a + background.r * (1f - a),
                    fg.g * a + background.g * (1f - a),
                    fg.b * a + background.b * (1f - a),
                    1f - (1f - a) * (1f - bgA));
                source = panelName + "/InsetBody";
                return true;
            }

            if (bottomImage == null) return false;
            color = background;
            source = "BottomPanel";
            return true;
        }

        private static Color Multiply(Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);

        private static Color SampleSpriteCenter(Sprite sprite)
        {
            string path = AssetDatabase.GetAssetPath(sprite.texture);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Color.white;
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(path))) return Color.white;
                return tex.GetPixel(tex.width / 2, tex.height / 2);
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }

        /// <summary>Tema aracı Game sahnesinde HUDStyler.Apply'dan ÖNCE çağırır: renk ve ikonlar hazırlanır.</summary>
        public static void PrepareGameScene(Transform canvasRoot)
        {
            ChatPanelStyler.TabHudStyle = EnsureHudStyle(canvasRoot);
            ChatPanelStyler.LastTabCleanup.Clear();
            if (ChatPanelStyler.PlayerTabIcon == null || ChatPanelStyler.AiTabIcon == null) ConfigureTabIcons();
        }

        // =====================================================================================================
        // Prefab'lar
        // =====================================================================================================

        /// <summary>Tema aracının asset çözümleyicisi aktifken çağrılır: iki prefab'ı oluşturur / günceller.</summary>
        public static void EnsurePrefabs()
        {
            ConfigureTabIcons();
            TMP_FontAsset font = FindFont();

            EditPrefab(MessagePrefabPath, "ChatMessage", go =>
            {
                ChatPanelStyler.StyleMessageTemplate(go, font);
                UIStyler.GetOrAdd<ChatMessageView>(go);
            });

            EditPrefab(PlanCardPrefabPath, "AiPlanCard", go =>
            {
                ChatPanelStyler.StylePlanCardTemplate(go, font);
                AiPlanCardView view = UIStyler.GetOrAdd<AiPlanCardView>(go);
                Transform t = go.transform;
                view.Bind(
                    t.Find("Title").GetComponent<TMP_Text>(),
                    (RectTransform)t.Find("Rows"),
                    t.Find("Rows/" + ChatPanelStyler.PlanRowTemplateName).gameObject,
                    t.Find("SelectRow").gameObject,
                    t.Find("SelectRow/SelectAllButton").GetComponent<Button>(),
                    t.Find("SelectRow/ClearButton").GetComponent<Button>(),
                    t.Find("AdviceNote").GetComponent<TMP_Text>(),
                    t.Find("Footer").GetComponent<TMP_Text>(),
                    t.Find("Buttons").gameObject,
                    t.Find("Buttons/ApplyButton").GetComponent<Button>(),
                    t.Find("Buttons/RejectButton").GetComponent<Button>(),
                    t.Find("Buttons/WhyButton").GetComponent<Button>(),
                    t.Find("WhyText").GetComponent<TMP_Text>(),
                    t.Find("Result").GetComponent<TMP_Text>());
                EditorUtility.SetDirty(view);
            });
        }

        private static void EditPrefab(string path, string rootName, System.Action<GameObject> edit)
        {
            if (!File.Exists(path))
            {
                GameObject fresh = new GameObject(rootName, typeof(RectTransform));
                fresh.layer = LayerMask.NameToLayer("UI");
                try
                {
                    edit(fresh);
                    PrefabUtility.SaveAsPrefabAsset(fresh, path);
                }
                finally
                {
                    Object.DestroyImmediate(fresh);
                }
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                edit(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // =====================================================================================================
        // Game sahnesi bağlantıları + rapor
        // =====================================================================================================

        /// <summary>HUDStyler.Apply sohbet panelini kurduktan sonra Game sahnesinde servisleri ve referansları bağlar.</summary>
        public static void WireGameScene(Transform canvasRoot)
        {
            Transform panel = UIStyler.FindDeep(canvasRoot, ChatPanelStyler.PanelName);
            if (panel == null)
            {
                Debug.LogWarning("[RTSChatSetupTools] ChatPanel bulunamadı (HUD_Canvas/BottomPanel eksik mi?).");
                return;
            }

            Scene scene = canvasRoot.gameObject.scene;
            GameObject systems = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.name == SystemsObjectName) { systems = go; break; }
            }
            if (systems == null)
            {
                systems = new GameObject(SystemsObjectName);
                SceneManager.MoveGameObjectToScene(systems, scene);
            }
            AiGatewayClient gateway = UIStyler.GetOrAdd<AiGatewayClient>(systems);
            PlayerChatService chat = UIStyler.GetOrAdd<PlayerChatService>(systems);
            UIStyler.GetOrAdd<AiEventRecorder>(systems);
            AiGatewayLauncher launcher = UIStyler.GetOrAdd<AiGatewayLauncher>(systems);

            ChatPanelController controller = UIStyler.GetOrAdd<ChatPanelController>(panel.gameObject);
            Transform rail = UIStyler.FindDeep(canvasRoot, ChatPanelStyler.TabRailName);
            Transform playerTab = rail.Find("PlayerTabButton");
            Transform aiTab = rail.Find("AiTabButton");
            Transform row = panel.Find("InputRow");

            controller.AssignReferences(
                playerTab.GetComponent<Button>(), aiTab.GetComponent<Button>(),
                aiTab.Find("StatusDot/Fill").GetComponent<Image>(),
                playerTab.Find("UnreadBadge").gameObject, aiTab.Find("UnreadBadge").gameObject,
                playerTab.Find("UnreadBadge/Count").GetComponent<TMP_Text>(), aiTab.Find("UnreadBadge/Count").GetComponent<TMP_Text>(),
                panel.Find("PlayerLog").GetComponent<ScrollRect>(), panel.Find("AiLog").GetComponent<ScrollRect>(),
                row.Find("ChatInput").GetComponent<TMP_InputField>(), row.Find("SendButton").GetComponent<Button>(),
                row.Find("SendButton/Label").GetComponent<TMP_Text>(),
                AssetDatabase.LoadAssetAtPath<GameObject>(MessagePrefabPath).GetComponent<ChatMessageView>(),
                AssetDatabase.LoadAssetAtPath<GameObject>(PlanCardPrefabPath).GetComponent<AiPlanCardView>(),
                gateway, chat, launcher);

            SerializedObject so = new SerializedObject(controller);
            so.FindProperty("hudStyle").objectReferenceValue = ChatPanelStyler.TabHudStyle;
            // Plan başına aksiyon sınırı: eski varsayılan (4) yeni varsayılana (8) taşınır; elle verilmiş diğer değerler korunur
            SerializedProperty maxActions = so.FindProperty("maxPlanActions");
            if (maxActions != null && maxActions.intValue == 4) maxActions.intValue = AiPlanSchema.DefaultMaxActions;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(controller);
            EditorUtility.SetDirty(systems);
            LogTabReport(playerTab, aiTab);
        }

        /// <summary>Console raporu: bulunan sekme butonları, atanan ikonlar, kaldırılan çizgi kaynakları, HUD rengi.</summary>
        private static void LogTabReport(Transform playerTab, Transform aiTab)
        {
            StringBuilder sb = new StringBuilder("[RTSChatSetupTools] Sohbet sekme butonları raporu\n");
            foreach (Transform tab in new[] { playerTab, aiTab })
            {
                Button b = tab.GetComponent<Button>();
                Image icon = tab.Find("Icon") != null ? tab.Find("Icon").GetComponent<Image>() : null;
                sb.AppendLine($"  • {GetPath(tab)}  (OnClick: ChatPanelController.SwitchTab — kodla bağlanır; kalıcı dinleyici: {b.onClick.GetPersistentEventCount()})");
                sb.AppendLine($"      ikon: {(icon != null && icon.sprite != null ? AssetDatabase.GetAssetPath(icon.sprite) : "YOK")}, " +
                              $"zemin: #{ColorUtility.ToHtmlStringRGBA(tab.GetComponent<Image>().color)}, transition: {b.transition}, navigation: {b.navigation.mode}");
            }
            sb.AppendLine("  İkonlar:");
            foreach (string line in IconReport) sb.AppendLine("    - " + line);
            sb.AppendLine("  Kaldırılan çizgi / kenarlık kaynakları:");
            if (ChatPanelStyler.LastTabCleanup.Count == 0) sb.AppendLine("    - (yok; zaten temiz)");
            foreach (string line in ChatPanelStyler.LastTabCleanup) sb.AppendLine("    - " + line);
            sb.AppendLine("  Kodda aktif sekmeye renk atayan satır: ChatPanelController.RefreshStaticTexts → HudTabButtonVisual.SetActiveTab (sarı yok)");
            sb.AppendLine($"  HUD rengi: {hudColorReport}");
            Debug.Log(sb.ToString());
        }

        private static string GetPath(Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        // =====================================================================================================
        // MainMenu sahnesi: bekleme odası toggle'ı
        // =====================================================================================================

        /// <summary>MainMenuStyler RoomPanel'e toggle'ı kurduktan sonra LobbyManager referanslarını bağlar.</summary>
        public static void WireMainMenuScene(Transform canvasRoot)
        {
            LobbyManager lobby = Object.FindAnyObjectByType<LobbyManager>(FindObjectsInactive.Include);
            Transform toggle = UIStyler.FindDeep(canvasRoot, MainMenuStyler.AiExecToggleName);
            if (lobby == null || toggle == null)
            {
                Debug.LogWarning("[RTSChatSetupTools] MainMenu: LobbyManager veya AiExecToggle bulunamadı; bağlantı atlandı.");
                return;
            }

            SerializedObject so = new SerializedObject(lobby);
            so.FindProperty("aiExecToggle").objectReferenceValue = toggle.GetComponent<Toggle>();
            Transform label = UIStyler.FindDeep(canvasRoot, MainMenuStyler.AiExecLabelName);
            Transform hint = UIStyler.FindDeep(canvasRoot, MainMenuStyler.AiExecHintName);
            so.FindProperty("aiExecLabel").objectReferenceValue = label != null ? label.GetComponent<TMP_Text>() : null;
            so.FindProperty("aiExecHint").objectReferenceValue = hint != null ? hint.GetComponent<TMP_Text>() : null;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(lobby);
            Debug.Log($"[RTSChatSetupTools] MainMenu: RoomPanel 'AI planlarını uygulamaya izin ver' toggle'ı LobbyManager'a bağlandı ({GetPath(toggle)}).");
        }
    }
}
#endif
