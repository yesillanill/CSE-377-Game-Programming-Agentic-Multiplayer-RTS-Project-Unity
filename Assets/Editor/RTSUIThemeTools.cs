#if UNITY_EDITOR
using System.IO;
using RTS.Core;
using RTS.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RTS.EditorTools
{
    /// <summary>
    /// UI temasını (UITheme / MainMenuStyler / HUDStyler) doğrudan sahnelere ve UI prefab'larına uygulayıp kaydeden editör aracı.
    /// Prosedürel üretilen sprite, doku ve malzemeler Assets/Art/UI/Generated altına asset olarak yazılır;
    /// böylece görünüm sahne dosyasında kalıcıdır ve oyun çalışırken kodla eklenmez.
    /// Tekrar çalıştırılabilir (idempotent): mevcut objeler güncellenir, çift obje oluşmaz.
    /// </summary>
    public static class RTSUIThemeTools
    {
        private const string GeneratedDir = "Assets/Art/UI/Generated";
        private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
        private const string GameScenePath = "Assets/Scenes/Game.unity";
        private const string RoomListItemPrefab = "Assets/Prefabs/UI/RoomListItem.prefab";
        private const string CommandButtonPrefab = "Assets/Prefabs/UI/CommandButton.prefab";
        private const string UnitIconPrefab = "Assets/Prefabs/UI/UnitIcon.prefab";
        private const string MedievalThemePath = "Assets/Resources/Modes/MedievalThemeData.asset";

        /// <summary>Bu dosya varsa, bir sonraki derlemeden sonra araç bir kez otomatik çalışır ve dosyayı siler.</summary>
        private const string RunOnceRequestFile = "Temp/RTS_ApplyUITheme.request";

        /// <summary>
        /// Dil sistemi (LocalizedText / dil seçimi) eklendikten sonraki sürüm için istek dosyası. Eski derlenmiş kod
        /// bu dosyayı tanımadığı için, yalnızca yeni kod derlendikten sonra tüketilir.
        /// </summary>
        private const string LocalizationRunOnceRequestFile = "Temp/RTS_ApplyUITheme_Localization.request";

        /// <summary>Sohbet paneli (oyuncu + AI Komutan) eklendikten sonraki sürüm için istek dosyası.</summary>
        private const string ChatRunOnceRequestFile = "Temp/RTS_SetupChat.request";

        /// <summary>VsAI (AI'a Karşı Oyna alanı + bot sistemleri) eklendikten sonraki sürüm için istek dosyası.</summary>
        private const string VsAiRunOnceRequestFile = "Temp/RTS_SetupVsAI.request";

        [InitializeOnLoadMethod]
        private static void RegisterRunOnce()
        {
            EditorApplication.delayCall += TryRunOnceRequest;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += TryRunOnceRequest;
            };
        }

        private static void TryRunOnceRequest()
        {
            bool requested = File.Exists(RunOnceRequestFile) || File.Exists(LocalizationRunOnceRequestFile) ||
                             File.Exists(ChatRunOnceRequestFile) || File.Exists(VsAiRunOnceRequestFile);
            if (!requested) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return; // Play modundan çıkınca (EnteredEditMode) tekrar denenir
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                // Derleme / içe aktarma bitince tekrar dene (istek kaybolmasın)
                EditorApplication.delayCall += TryRunOnceRequest;
                return;
            }

            if (File.Exists(RunOnceRequestFile)) File.Delete(RunOnceRequestFile);
            if (File.Exists(LocalizationRunOnceRequestFile)) File.Delete(LocalizationRunOnceRequestFile);
            if (File.Exists(ChatRunOnceRequestFile)) File.Delete(ChatRunOnceRequestFile);
            if (File.Exists(VsAiRunOnceRequestFile)) File.Delete(VsAiRunOnceRequestFile);
            ApplyThemeToScenesAndPrefabs();
        }

        [MenuItem("Tools/RTS/Apply UI Theme To Scenes", priority = 60)]
        public static void ApplyThemeToScenesAndPrefabs()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[RTSUIThemeTools] Play modundayken çalıştırılamaz. Önce Play modundan çıkın.");
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.LogWarning("[RTSUIThemeTools] İşlem iptal edildi (kaydedilmemiş sahne değişiklikleri).");
                return;
            }

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();

            EnsureFolder(GeneratedDir);
            UITheme.ClearCache();
            UIStyler.ClearCache();
            UITheme.AssetResolver = new GeneratedAssetResolver();

            try
            {
                UITheme.Accent = UITheme.Gold;
                StylePrefab(RoomListItemPrefab, MainMenuStyler.StyleRoomListItem);
                StylePrefab(CommandButtonPrefab, HUDStyler.StyleCommandButtonPrefab);
                StylePrefab(UnitIconPrefab, HUDStyler.StyleUnitIconPrefab);
                RTSChatSetupTools.EnsurePrefabs();

                ThemeData medieval = AssetDatabase.LoadAssetAtPath<ThemeData>(MedievalThemePath);
                Sprite wood = medieval != null ? medieval.woodHudIcon : null;
                Sprite food = medieval != null ? medieval.foodHudIcon : null;
                Sprite gold = medieval != null ? medieval.goldHudIcon : null;
                StyleScene(MainMenuScenePath, "Canvas", root =>
                {
                    MainMenuStyler.Apply(root, wood, food, gold);
                    RTSChatSetupTools.WireMainMenuScene(root); // bekleme odası AI ayarı toggle'ı → LobbyManager
                    RTSVsAiSetupTools.WireMainMenuScene(root);  // AI'a Karşı Oyna alanı + AI_ServiceLauncher
                });
                StyleScene(GameScenePath, "HUD_Canvas", root =>
                {
                    RTSChatSetupTools.PrepareGameScene(root); // HUD rengi (HudStyle) + sekme ikonları
                    HUDStyler.Apply(root);
                    RTSChatSetupTools.WireGameScene(root);
                    RTSVsAiSetupTools.WireGameScene(root);      // VsAI_Systems (BotController) + basit mod göstergesi
                });

                AssetDatabase.SaveAssets();
                Debug.Log("[RTSUIThemeTools] UI teması MainMenu ve Game sahnelerine ve UI prefab'larına kaydedildi.");
            }
            finally
            {
                UITheme.AssetResolver = null;
                UITheme.ClearCache();
                UIStyler.ClearCache();

                bool canRestore = previousSetup != null && previousSetup.Length > 0;
                if (canRestore)
                {
                    foreach (SceneSetup s in previousSetup)
                    {
                        if (string.IsNullOrEmpty(s.path)) { canRestore = false; break; }
                    }
                }
                if (canRestore)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                }
            }
        }

        private static void StyleScene(string scenePath, string canvasName, System.Action<Transform> apply)
        {
            if (!File.Exists(scenePath))
            {
                Debug.LogWarning($"[RTSUIThemeTools] Sahne bulunamadı: {scenePath}");
                return;
            }

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            GameObject canvas = null;
            foreach (GameObject rootGo in scene.GetRootGameObjects())
            {
                if (rootGo.name == canvasName)
                {
                    canvas = rootGo;
                    break;
                }
            }

            if (canvas == null)
            {
                Debug.LogWarning($"[RTSUIThemeTools] {scenePath} içinde '{canvasName}' bulunamadı.");
                return;
            }

            apply(canvas.transform);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static void StylePrefab(string prefabPath, System.Action<GameObject> style)
        {
            if (!File.Exists(prefabPath))
            {
                Debug.LogWarning($"[RTSUIThemeTools] Prefab bulunamadı: {prefabPath}");
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                style(root);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void EnsureFolder(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;

            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        /// <summary>Üretilen dokuları PNG, malzemeleri .mat olarak Generated klasörüne yazar ve asset referansını döndürür.</summary>
        private sealed class GeneratedAssetResolver : UITheme.IAssetResolver
        {
            public Sprite ResolveSprite(string key, Texture2D texture, int border)
            {
                string path = WritePng(key, texture);
                TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 100f;
                importer.spriteBorder = new Vector4(border, border, border, border);
                ApplyCommonSettings(importer, texture.wrapMode);

                TextureImporterSettings settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteGenerateFallbackPhysicsShape = false;
                importer.SetTextureSettings(settings);

                importer.SaveAndReimport();
                return AssetDatabase.LoadAssetAtPath<Sprite>(path);
            }

            public Texture2D ResolveTexture(string key, Texture2D texture)
            {
                string path = WritePng(key, texture);
                TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Default;
                ApplyCommonSettings(importer, texture.wrapMode);
                importer.SaveAndReimport();
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }

            public Material ResolveMaterial(string key, Material material)
            {
                string path = $"{GeneratedDir}/{key}.mat";
                Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing != null)
                {
                    existing.shader = material.shader;
                    existing.CopyPropertiesFromMaterial(material);
                    existing.shaderKeywords = material.shaderKeywords;
                    EditorUtility.SetDirty(existing);
                    Object.DestroyImmediate(material);
                    return existing;
                }

                AssetDatabase.CreateAsset(material, path);
                return material;
            }

            private static string WritePng(string key, Texture2D texture)
            {
                string path = $"{GeneratedDir}/{key}.png";
                File.WriteAllBytes(path, texture.EncodeToPNG());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                return path;
            }

            private static void ApplyCommonSettings(TextureImporter importer, TextureWrapMode wrap)
            {
                importer.alphaIsTransparency = true;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.sRGBTexture = true;
                importer.mipmapEnabled = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = wrap;
                importer.filterMode = FilterMode.Bilinear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.isReadable = false;
            }
        }
    }
}
#endif
