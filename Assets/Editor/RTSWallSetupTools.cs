#if UNITY_EDITOR
using System.IO;
using Photon.Pun;
using RTS.Buildings;
using RTS.Core;
using RTS.Resources;
using RTS.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RTS.EditorTools
{
    /// <summary>
    /// Editör açıldığında duvar asset'leri / prefab'ı eksikse "Tools/RTS/Setup Walls" kurulumunu bir kez çalıştırır.
    /// </summary>
    [InitializeOnLoad]
    public static class RTSWallAutoSetupHook
    {
        private const string SessionKey = "RTS_WallAutoSetup_Done_V1";

        static RTSWallAutoSetupHook()
        {
            EditorApplication.delayCall += TryAutoSetup;
        }

        private static void TryAutoSetup()
        {
            if (SessionState.GetBool(SessionKey, false)) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += TryAutoSetup;
                return;
            }

            SessionState.SetBool(SessionKey, true);

            if (RTSWallSetupTools.IsSetupRequired(out string reason))
            {
                Debug.Log($"[RTSWallAutoSetupHook] Duvar kurulumu eksik ({reason}); Tools/RTS/Setup Walls çalıştırılıyor...");
                RTSWallSetupTools.SetupWalls();
            }
        }
    }

    /// <summary>
    /// Duvar (BuildingType.Wall) için gereken her şeyi Unity API'leriyle hazır asset olarak üretir (idempotent):
    ///  1. Assets/Art/Wall altındaki 6 malzeme dokusunun içe aktarma ayarları (32 px = 1 hücre, piksel filtre)
    ///     Medieval: Wood / Stone / Brick, Sci-Fi: Cement / Iron / Obsidian (oyunun sprite paletinden üretilmiş, kesintisiz döşenir)
    ///  2. WallData.asset (Resources/BuildingData; 1x1, odunla kurulum, maliyet kademeden bağımsız)
    ///  3. Resources/Buildings/Wall.prefab: Building + Wall + ThemeApplier; dolgu, 4 kenar konturu ve ön yüz şeridi,
    ///     her iki moddaki kademe sprite'ları ve kenar renkleri prefab'da hazır bulunur
    ///  4. Medieval / Sci-Fi ThemeData girişleri
    ///  5. Game sahnesindeki ResourceManager bina kataloğuna WallData eklenir
    /// </summary>
    public static class RTSWallSetupTools
    {
        public const string WallArtFolder = "Assets/Art/Wall";
        public const string WallDataPath = "Assets/Resources/BuildingData/WallData.asset";
        public const string WallPrefabPath = "Assets/Resources/Buildings/Wall.prefab";
        public const string GameScenePath = "Assets/Scenes/Game.unity";

        public static readonly string[] MedievalTexturePaths =
        {
            WallArtFolder + "/Wall_Medieval_0_Wood.png",
            WallArtFolder + "/Wall_Medieval_1_Stone.png",
            WallArtFolder + "/Wall_Medieval_2_Brick.png"
        };

        public static readonly string[] SciFiTexturePaths =
        {
            WallArtFolder + "/Wall_SciFi_0_Cement.png",
            WallArtFolder + "/Wall_SciFi_1_Iron.png",
            WallArtFolder + "/Wall_SciFi_2_Obsidian.png"
        };

        private const string ConstructionSpritePath = "Assets/Art/Medieval/Structure/medievalStructure_07.png";
        private const string WhiteSquarePath = "Assets/Art/Placeholders/WhiteSquare.png";
        private const string SelectionRingPath = "Assets/Art/Placeholders/SelectionRing.png";
        private const int TexturePixelsPerUnit = 32;

        private static readonly string[] ThemeAssetPaths =
        {
            "Assets/Resources/Modes/MedievalThemeData.asset",
            "Assets/Data/Modes/MedievalThemeData.asset",
            "Assets/Resources/Modes/SciFiThemeData.asset",
            "Assets/Data/Modes/SciFiThemeData.asset"
        };

        // Kenar konturu ve ön yüz renkleri (malzeme dokusunun en koyu tonları; oyunun koyu kontur stiliyle uyumlu)
        private static readonly Color[] MedievalOutlines = { Rgb(94, 62, 31), Rgb(88, 92, 92), Rgb(120, 62, 42) };
        private static readonly Color[] MedievalFaces = { Rgb(150, 100, 52), Rgb(125, 134, 134), Rgb(166, 88, 60) };
        private static readonly Color[] SciFiOutlines = { Rgb(104, 109, 109), Rgb(78, 82, 82), Rgb(26, 14, 34) };
        private static readonly Color[] SciFiFaces = { Rgb(142, 152, 152), Rgb(104, 109, 109), Rgb(40, 22, 52) };

        private const float OutlineThickness = 0.0625f; // 2 px (32 px = 1 hücre)
        private const float FrontFaceHeight = 0.19f;    // ~6 px: duvara yükseklik hissi veren ön yüz

        private static Color Rgb(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f, 1f);

        [MenuItem("Tools/RTS/Setup Walls", priority = 17)]
        public static void SetupWalls()
        {
            EnsureFolder("Assets/Resources/BuildingData");
            EnsureFolder("Assets/Resources/Buildings");

            Sprite[] medieval = ImportTierSprites(MedievalTexturePaths);
            Sprite[] sciFi = ImportTierSprites(SciFiTexturePaths);
            Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
            Sprite ring = AssetDatabase.LoadAssetAtPath<Sprite>(SelectionRingPath);

            if (medieval == null || sciFi == null || square == null || ring == null)
            {
                Debug.LogError("[RTSWallSetupTools] Duvar dokuları veya kare / halka sprite'ları bulunamadı; kurulum iptal edildi.");
                return;
            }

            BuildingData data = CreateOrUpdateWallData(medieval[0]);
            CreateOrUpdateWallPrefab(data, medieval, sciFi, square, ring);
            UpdateThemes(medieval[0], sciFi[0]);
            AssetDatabase.SaveAssets();

            AddWallDataToGameSceneCatalog(data);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            GameModeRegistry.Reload();
            Debug.Log("[RTSWallSetupTools] Setup Walls tamamlandı (doku ayarları, WallData, Wall.prefab, tema girişleri ve sahne kataloğu hazır).");
        }

        public static bool IsSetupRequired(out string reason)
        {
            reason = null;
            string[][] all = { MedievalTexturePaths, SciFiTexturePaths };
            for (int m = 0; m < all.Length; m++)
            {
                for (int i = 0; i < all[m].Length; i++)
                {
                    TextureImporter importer = AssetImporter.GetAtPath(all[m][i]) as TextureImporter;
                    if (importer == null) continue; // doku yoksa kurulum da yapılamaz
                    if (importer.textureType != TextureImporterType.Sprite ||
                        !Mathf.Approximately(importer.spritePixelsPerUnit, TexturePixelsPerUnit) ||
                        importer.filterMode != FilterMode.Point)
                    {
                        reason = "doku ayarları";
                        return true;
                    }
                }
            }

            if (AssetDatabase.LoadAssetAtPath<BuildingData>(WallDataPath) == null) { reason = "WallData"; return true; }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WallPrefabPath);
            if (prefab == null || prefab.GetComponent<Wall>() == null) { reason = "Wall.prefab"; return true; }

            for (int i = 0; i < ThemeAssetPaths.Length; i++)
            {
                ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(ThemeAssetPaths[i]);
                if (theme != null && (!theme.TryGetBuildingVisual(WallRules.BuildingId, BuildingType.Wall, out BuildingVisual v) || v.sprite == null))
                {
                    reason = "tema girişi";
                    return true;
                }
            }

            string guid = AssetDatabase.AssetPathToGUID(WallDataPath);
            if (File.Exists(GameScenePath) && !string.IsNullOrEmpty(guid) && !File.ReadAllText(GameScenePath).Contains(guid))
            {
                reason = "Game sahnesi kataloğu";
                return true;
            }

            return false;
        }

        // =====================================================================
        // 1. Doku içe aktarma ayarları
        // =====================================================================

        private static Sprite[] ImportTierSprites(string[] paths)
        {
            Sprite[] sprites = new Sprite[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                if (!File.Exists(paths[i])) return null;

                AssetDatabase.ImportAsset(paths[i], ImportAssetOptions.ForceSynchronousImport);
                TextureImporter importer = AssetImporter.GetAtPath(paths[i]) as TextureImporter;
                if (importer != null)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.spritePixelsPerUnit = TexturePixelsPerUnit;
                    importer.filterMode = FilterMode.Point;
                    importer.mipmapEnabled = false;
                    importer.alphaIsTransparency = true;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;

                    TextureImporterSettings settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    settings.spriteMeshType = SpriteMeshType.FullRect;
                    settings.spriteAlignment = (int)SpriteAlignment.Center;
                    importer.SetTextureSettings(settings);
                    importer.SaveAndReimport();
                }

                sprites[i] = AssetDatabase.LoadAssetAtPath<Sprite>(paths[i]);
                if (sprites[i] == null) return null;
            }
            return sprites;
        }

        // =====================================================================
        // 2. WallData.asset
        // =====================================================================

        private static BuildingData CreateOrUpdateWallData(Sprite icon)
        {
            BuildingData data = AssetDatabase.LoadAssetAtPath<BuildingData>(WallDataPath);
            bool isNew = data == null;
            if (isNew)
            {
                data = ScriptableObject.CreateInstance<BuildingData>();
                // Denge değerleri yalnızca ilk oluşturmada atanır; sonradan Inspector'dan yapılan değişiklikler korunur
                data.woodCost = WallRules.DefaultWoodCost;
                data.foodCost = 0;
                data.goldCost = 0;
                data.constructionTime = WallRules.DefaultConstructionTime;
                data.visionRadius = 2;
            }

            data.id = WallRules.BuildingId;
            data.buildingType = BuildingType.Wall;
            data.buildingName = WallRules.DisplayNameDefault;
            data.resourcePrefabPath = "Buildings/Wall";
            data.footprint = WallRules.Footprint;
            // Gerçek can malzeme kademesinden gelir (WallRules); bu değer başlangıç kademesidir
            data.maxHealth = WallRules.GetMaxHealth(GameMode.Medieval, 0);
            data.populationBonus = 0;
            data.isResourceDropOff = false;
            data.trainableUnits = new UnitType[0];
            data.researchableTechs = new TechType[0];
            if (data.sprite == null) data.sprite = icon;

            if (isNew)
            {
                AssetDatabase.CreateAsset(data, WallDataPath);
            }
            EditorUtility.SetDirty(data);
            return data;
        }

        // =====================================================================
        // 3. Resources/Buildings/Wall.prefab
        // =====================================================================

        private static void CreateOrUpdateWallPrefab(BuildingData data, Sprite[] medieval, Sprite[] sciFi, Sprite square, Sprite ring)
        {
            Sprite constructionSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(ConstructionSpritePath);
            Vector2Int fp = WallRules.Footprint;

            GameObject root = new GameObject("Wall");
            try
            {
                int buildingLayer = LayerMask.NameToLayer("Building");
                if (buildingLayer >= 0) root.layer = buildingLayer;

                // Ana sprite: bileşik görsel her iki modda kullanıldığı için gizlenir (tema sprite'ı yedek olarak tutulur)
                SpriteRenderer mainSr = root.AddComponent<SpriteRenderer>();
                mainSr.sprite = medieval[0];
                mainSr.drawMode = SpriteDrawMode.Sliced;
                mainSr.size = new Vector2(fp.x, fp.y);
                mainSr.sortingLayerName = "Buildings";
                mainSr.sortingOrder = 2;

                BoxCollider2D col = root.AddComponent<BoxCollider2D>();
                col.size = new Vector2(fp.x * 0.95f, fp.y * 0.95f);

                PhotonView pv = root.AddComponent<PhotonView>();
                pv.OwnershipTransfer = OwnershipOption.Fixed;

                GameObject ringGo = new GameObject("SelectionRing");
                ringGo.layer = root.layer;
                ringGo.transform.SetParent(root.transform, false);
                ringGo.transform.localScale = new Vector3(fp.x * 1.25f, fp.y * 1.25f, 1f);
                SpriteRenderer ringSr = ringGo.AddComponent<SpriteRenderer>();
                ringSr.sprite = ring;
                ringSr.sortingLayerName = "Buildings";
                ringSr.sortingOrder = 0;
                ringGo.SetActive(false);

                // Can barı (yalnızca hasar alınca görünür)
                HealthBarView hb = RTSSetupTools.CreateWorldHealthBarChild(
                    root.transform,
                    square,
                    new Vector3(0f, fp.y * 0.5f + 0.2f, 0f),
                    new Vector2(fp.x * 0.9f, 0.12f));

                GameObject spawnPointGo = new GameObject("SpawnPoint");
                spawnPointGo.transform.SetParent(root.transform, false);
                spawnPointGo.transform.localPosition = new Vector3(0f, -fp.y * 0.5f - 0.5f, 0f);

                GameObject constrGo = new GameObject("ConstructionVisual");
                constrGo.layer = root.layer;
                constrGo.transform.SetParent(root.transform, false);
                SpriteRenderer constrSr = constrGo.AddComponent<SpriteRenderer>();
                constrSr.sprite = constructionSprite != null ? constructionSprite : square;
                constrSr.drawMode = SpriteDrawMode.Sliced;
                constrSr.size = new Vector2(fp.x * 0.95f, fp.y * 0.95f);
                constrSr.sortingLayerName = "Buildings";
                constrSr.sortingOrder = 8;
                constrGo.SetActive(false);

                // ---- Duvar görseli (her iki mod): dolgu + kenar konturları + ön yüz ----
                GameObject visual = new GameObject("WallVisual");
                visual.layer = root.layer;
                visual.transform.SetParent(root.transform, false);

                GameObject fillGo = new GameObject("Fill");
                fillGo.layer = root.layer;
                fillGo.transform.SetParent(visual.transform, false);
                SpriteRenderer fillSr = fillGo.AddComponent<SpriteRenderer>();
                fillSr.sprite = medieval[0];
                fillSr.sortingLayerName = "Buildings";
                fillSr.sortingOrder = 2;
                Vector2 fb = medieval[0].bounds.size;
                fillGo.transform.localScale = new Vector3(fp.x / Mathf.Max(0.01f, fb.x), fp.y / Mathf.Max(0.01f, fb.y), 1f);

                float half = 0.5f;
                float t = OutlineThickness;
                SpriteRenderer face = CreateStrip(visual.transform, "FrontFace", square,
                    new Vector2(0f, -half + FrontFaceHeight * 0.5f), new Vector2(1f, FrontFaceHeight), MedievalFaces[0], 3);
                SpriteRenderer top = CreateStrip(visual.transform, "EdgeTop", square,
                    new Vector2(0f, half - t * 0.5f), new Vector2(1f, t), MedievalOutlines[0], 4);
                SpriteRenderer bottom = CreateStrip(visual.transform, "EdgeBottom", square,
                    new Vector2(0f, -half + t * 0.5f), new Vector2(1f, t), MedievalOutlines[0], 4);
                SpriteRenderer left = CreateStrip(visual.transform, "EdgeLeft", square,
                    new Vector2(-half + t * 0.5f, 0f), new Vector2(t, 1f), MedievalOutlines[0], 4);
                SpriteRenderer right = CreateStrip(visual.transform, "EdgeRight", square,
                    new Vector2(half - t * 0.5f, 0f), new Vector2(t, 1f), MedievalOutlines[0], 4);

                Building building = root.AddComponent<Building>();
                building.SetupPrefabReferences(data, mainSr, ringGo, hb, spawnPointGo.transform, constrGo);
                building.SetupModeCompositeVisual(visual, GameMode.Medieval);
                building.SetupExtraModeCompositeVisual(visual, GameMode.SciFi);

                ThemeApplier applier = root.AddComponent<ThemeApplier>();
                applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Building, WallRules.BuildingId, root.transform, mainSr);

                Wall wall = root.AddComponent<Wall>();
                wall.SetupPrefabReferences(fillSr, top, left, right, bottom, face,
                    (Sprite[])medieval.Clone(), (Sprite[])sciFi.Clone(),
                    (Color[])MedievalOutlines.Clone(), (Color[])MedievalFaces.Clone(),
                    (Color[])SciFiOutlines.Clone(), (Color[])SciFiFaces.Clone());

                PrefabUtility.SaveAsPrefabAsset(root, WallPrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static SpriteRenderer CreateStrip(Transform parent, string name, Sprite square, Vector2 localPos, Vector2 worldSize,
            Color color, int sortingOrder)
        {
            GameObject go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(localPos.x, localPos.y, 0f);

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = square;
            sr.color = color;
            sr.sortingLayerName = "Buildings";
            sr.sortingOrder = sortingOrder;

            Vector2 b = square.bounds.size;
            go.transform.localScale = new Vector3(worldSize.x / Mathf.Max(0.0001f, b.x), worldSize.y / Mathf.Max(0.0001f, b.y), 1f);
            return sr;
        }

        // =====================================================================
        // 4. Tema girişleri
        // =====================================================================

        private static void UpdateThemes(Sprite medievalSprite, Sprite sciFiSprite)
        {
            for (int i = 0; i < ThemeAssetPaths.Length; i++)
            {
                ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(ThemeAssetPaths[i]);
                if (theme == null) continue;

                bool sciFi = theme.mode == GameMode.SciFi;
                RTSModeSetupTools.EnsureBuildingVisualEntry(
                    theme,
                    WallRules.BuildingId,
                    BuildingType.Wall,
                    WallRules.DisplayNameDefault,
                    sciFi ? sciFiSprite : medievalSprite);
                EditorUtility.SetDirty(theme);
            }
        }

        // =====================================================================
        // 5. Game sahnesi: ResourceManager bina kataloğu
        // =====================================================================

        private static void AddWallDataToGameSceneCatalog(BuildingData data)
        {
            if (data == null || !File.Exists(GameScenePath)) return;

            Scene scene = SceneManager.GetSceneByPath(GameScenePath);
            bool wasLoaded = scene.IsValid() && scene.isLoaded;
            bool wasDirty = wasLoaded && scene.isDirty;

            if (!wasLoaded)
            {
                scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);
            }

            try
            {
                bool changed = false;
                GameObject[] roots = scene.GetRootGameObjects();
                for (int r = 0; r < roots.Length; r++)
                {
                    ResourceManager[] managers = roots[r].GetComponentsInChildren<ResourceManager>(true);
                    for (int m = 0; m < managers.Length; m++)
                    {
                        changed |= AddToCatalog(managers[m], data);
                    }
                }

                if (changed)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!wasDirty)
                    {
                        EditorSceneManager.SaveScene(scene);
                    }
                    else
                    {
                        Debug.LogWarning("[RTSWallSetupTools] Game sahnesinde kaydedilmemiş değişiklikler vardı; WallData kataloğa eklendi, sahneyi kaydetmeyi unutmayın.");
                    }
                }
            }
            finally
            {
                if (!wasLoaded && SceneManager.sceneCount > 1)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        private static bool AddToCatalog(ResourceManager manager, BuildingData data)
        {
            SerializedObject so = new SerializedObject(manager);
            SerializedProperty catalog = so.FindProperty("buildingCatalog");
            if (catalog == null || !catalog.isArray) return false;

            for (int i = 0; i < catalog.arraySize; i++)
            {
                if (catalog.GetArrayElementAtIndex(i).objectReferenceValue == data) return false;
            }

            int index = catalog.arraySize;
            catalog.InsertArrayElementAtIndex(index);
            catalog.GetArrayElementAtIndex(index).objectReferenceValue = data;
            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;

            string parent = Path.GetDirectoryName(folderPath)?.Replace("\\", "/");
            string folderName = Path.GetFileName(folderPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(folderName))
            {
                AssetDatabase.CreateFolder(parent, folderName);
            }
        }
    }
}
#endif
