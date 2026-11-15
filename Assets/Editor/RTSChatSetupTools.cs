#if UNITY_EDITOR
using System.IO;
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
    /// Sohbet panelini (Oyuncu / AI Komutan sekmeleri) Game sahnesine ve UI prefab'larına kalıcı olarak kurar.
    /// Görünüm UI tema hattıyla birlikte üretilir (sprite'lar Assets/Art/UI/Generated'e asset olarak yazılır), bu yüzden
    /// menü komutu tema aracını çalıştırır; tema aracı da her çalıştığında sohbet panelini günceller (idempotent).
    ///  - Assets/Prefabs/UI/ChatMessage.prefab, AiPlanCard.prefab
    ///  - HUD_Canvas/BottomPanel/ChatTabRail (Oyuncu / AI ikon sekmeleri, Assets/Art/UI/Icons) + ChatPanel (+ ChatPanelController)
    ///  - MultiSelectGrid kaldırılır
    ///  - Sahne kökünde AI_Systems (AiGatewayClient, AiGatewayLauncher, PlayerChatService, AiEventRecorder)
    /// </summary>
    public static class RTSChatSetupTools
    {
        public const string MessagePrefabPath = "Assets/Prefabs/UI/ChatMessage.prefab";
        public const string PlanCardPrefabPath = "Assets/Prefabs/UI/AiPlanCard.prefab";
        private const string FontSourcePrefab = "Assets/Prefabs/UI/CommandButton.prefab";
        public const string SystemsObjectName = "AI_Systems";

        [MenuItem("Tools/RTS/Setup Chat Panel (Player + AI Commander)", priority = 61)]
        public static void SetupChatPanel()
        {
            RTSUIThemeTools.ApplyThemeToScenesAndPrefabs();
        }

        private static TMP_FontAsset FindFont()
        {
            GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(FontSourcePrefab);
            TMP_Text t = src != null ? src.GetComponentInChildren<TMP_Text>(true) : null;
            return t != null && t.font != null ? t.font : TMP_Settings.defaultFontAsset;
        }

        /// <summary>Tema aracının asset çözümleyicisi aktifken çağrılır: iki prefab'ı oluşturur / günceller.</summary>
        public const string PlayerIconPath = "Assets/Art/UI/Icons/user-solid.png";
        public const string AiIconPath = "Assets/Art/UI/Icons/robot-solid.png";

        /// <summary>
        /// Sekme ikonlarını tek parça UI sprite'ı olarak içe aktarır (Unity bunları "Multiple" modda parçalara bölmüştü)
        /// ve ChatPanelStyler'a verir.
        /// </summary>
        public static void ConfigureTabIcons()
        {
            ChatPanelStyler.PlayerTabIcon = LoadSingleSprite(PlayerIconPath);
            ChatPanelStyler.AiTabIcon = LoadSingleSprite(AiIconPath);
        }

        private static Sprite LoadSingleSprite(string path)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[RTSChatSetupTools] İkon bulunamadı: {path}");
                return null;
            }

            if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single ||
                importer.mipmapEnabled || importer.maxTextureSize != 256)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = 256; // ekranda ~34 px gösterilir
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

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
                    t.Find("Body").GetComponent<TMP_Text>(),
                    t.Find("Footer").GetComponent<TMP_Text>(),
                    t.Find("Buttons/ApproveButton").GetComponent<Button>(),
                    t.Find("Buttons/RejectButton").GetComponent<Button>(),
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

            EditorUtility.SetDirty(controller);
            EditorUtility.SetDirty(systems);
            Debug.Log("[RTSChatSetupTools] Sohbet paneli ve AI_Systems Game sahnesine bağlandı.");
        }
    }
}
#endif
