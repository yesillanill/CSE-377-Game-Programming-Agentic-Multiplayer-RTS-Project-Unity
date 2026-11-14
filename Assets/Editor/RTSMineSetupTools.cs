#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Photon.Pun;
using RTS.Buildings;
using RTS.Core;
using RTS.Resources;
using RTS.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RTS.EditorTools
{
    /// <summary>
    /// Editör açıldığında maden asset'leri / prefab'ları eksikse "Tools/RTS/Setup Mines" kurulumunu bir kez çalıştırır.
    /// </summary>
    [InitializeOnLoad]
    public static class RTSMineAutoSetupHook
    {
        private const string SessionKey = "RTS_MineAutoSetup_Done_V1";

        static RTSMineAutoSetupHook()
        {
            EditorApplication.delayCall += TryAutoSetup;
        }

        private static void TryAutoSetup()
        {
            if (SessionState.GetBool(SessionKey, false)) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                // Derleme / import bitince tekrar dene
                EditorApplication.delayCall += TryAutoSetup;
                return;
            }

            SessionState.SetBool(SessionKey, true);

            if (RTSMineSetupTools.IsSetupRequired(out string reason))
            {
                Debug.Log($"[RTSMineAutoSetupHook] Maden kurulumu eksik ({reason}); Tools/RTS/Setup Mines çalıştırılıyor...");
                RTSMineSetupTools.SetupMines();
            }
        }
    }

    /// <summary>
    /// Maden (BuildingType.Mine) için gereken her şeyi Unity API'leriyle hazır asset olarak üretir (idempotent):
    ///  1. Medieval maden ikonu (taş + kütük çerçeve + siyah giriş) -> Assets/Art/Mine/MedievalMineIcon.png
    ///  2. MineData.asset (Resources/BuildingData, altınla kurulum)
    ///  3. MedievalMineVisual.prefab: taş sprite'ı, önünde dikdörtgen kütük çerçeve ve siyah giriş (çok parçalı görsel)
    ///  4. Resources/Buildings/Mine.prefab: Building + Mine + ThemeApplier; Medieval görsel prefab'ı iç içe (nested) eklenir,
    ///     çalışma göstergesi ve "+altın" yazısı prefab'da hazır bulunur
    ///  5. Medieval / Sci-Fi ThemeData girişleri (Sci-Fi: Assets/Art/Scifi fabrika yapısı scifiStructure_05)
    ///  6. Game sahnesindeki ResourceManager bina kataloğuna MineData eklenir
    /// </summary>
    public static class RTSMineSetupTools
    {
        public const string MedievalDisplayName = "Mine";
        public const string SciFiDisplayName = "Gold Refinery";

        public const string MineArtFolder = "Assets/Art/Mine";
        public const string MedievalMineIconPath = MineArtFolder + "/MedievalMineIcon.png";
        public const string SciFiMineSpritePath = "Assets/Art/Scifi/Structure/scifiStructure_05.png";

        public const string MineDataPath = "Assets/Resources/BuildingData/MineData.asset";
        public const string VisualPrefabFolder = "Assets/Prefabs/Buildings";
        public const string MedievalVisualPrefabPath = VisualPrefabFolder + "/MedievalMineVisual.prefab";
        public const string MinePrefabPath = "Assets/Resources/Buildings/Mine.prefab";
        public const string GameScenePath = "Assets/Scenes/Game.unity";

        private const string StoneSpritePath = "Assets/Art/Medieval/Environment/medievalEnvironment_08.png";
        private const string LogSpritePath = "Assets/Art/Medieval/Environment/medievalEnvironment_06.png";
        private const string MedievalGoldSpritePath = "Assets/Art/Medieval/Environment/medievalEnvironment_12.png";
        private const string ConstructionSpritePath = "Assets/Art/Medieval/Structure/medievalStructure_07.png";
        private const string WhiteSquarePath = "Assets/Art/Placeholders/WhiteSquare.png";
        private const string SelectionRingPath = "Assets/Art/Placeholders/SelectionRing.png";

        private static readonly string[] ThemeAssetPaths =
        {
            "Assets/Resources/Modes/MedievalThemeData.asset",
            "Assets/Data/Modes/MedievalThemeData.asset",
            "Assets/Resources/Modes/SciFiThemeData.asset",
            "Assets/Data/Modes/SciFiThemeData.asset"
        };

        private static readonly Vector2Int MineFootprint = new Vector2Int(2, 2);
        private static readonly Color EntranceColor = Color.black;
        private static readonly Color PopupColor = new Color(1f, 0.92f, 0.25f, 1f);

        // =====================================================================
        // Medieval maden yerleşimi (2x2 footprint, merkez = 0,0, dünya birimi)
        // Hem prefab'daki alt objeler hem de HUD / yerleştirme ikonu bu tablodan üretilir.
        // =====================================================================

        private enum PartKind { Stone, Entrance, Log }

        private struct MinePart
        {
            public string Name;
            public PartKind Kind;
            public Vector2 Center;
            public Vector2 Size;     // Dünya ekseninde genişlik x yükseklik
            public bool Vertical;    // Kütük 90° döndürülür (dikey direk)
            public int SortingOrder;

            public MinePart(string name, PartKind kind, Vector2 center, Vector2 size, bool vertical, int order)
            {
                Name = name;
                Kind = kind;
                Center = center;
                Size = size;
                Vertical = vertical;
                SortingOrder = order;
            }
        }

        private static readonly MinePart[] Layout =
        {
            // Büyük taş: madenin gövdesi
            new MinePart("Stone", PartKind.Stone, new Vector2(0f, 0.02f), new Vector2(2.05f, 1.85f), false, 1),
            // Siyah giriş (kütük çerçevenin içi)
            new MinePart("Entrance", PartKind.Entrance, new Vector2(0f, -0.33f), new Vector2(0.78f, 0.82f), false, 2),
            // Dikdörtgen kütük çerçeve: iki dikme + üst kiriş + alt eşik
            new MinePart("Log_Left", PartKind.Log, new Vector2(-0.46f, -0.33f), new Vector2(0.2f, 1.12f), true, 3),
            new MinePart("Log_Right", PartKind.Log, new Vector2(0.46f, -0.33f), new Vector2(0.2f, 1.12f), true, 3),
            new MinePart("Log_Top", PartKind.Log, new Vector2(0f, 0.17f), new Vector2(1.22f, 0.24f), false, 4),
            new MinePart("Log_Bottom", PartKind.Log, new Vector2(0f, -0.82f), new Vector2(1.22f, 0.2f), false, 4),
        };

        private const int ConstructionSortingOrder = 5;
        private const int IndicatorSortingOrder = 6;

        [MenuItem("Tools/RTS/Setup Mines", priority = 15)]
        public static void SetupMines()
        {
            EnsureFolder(MineArtFolder);
            EnsureFolder("Assets/Resources/BuildingData");
            EnsureFolder("Assets/Resources/Buildings");
            EnsureFolder(VisualPrefabFolder);

            Sprite stone = RTSModeSetupTools.LoadFirstSpriteAtPath(StoneSpritePath);
            Sprite log = RTSModeSetupTools.LoadFirstSpriteAtPath(LogSpritePath);
            Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
            if (stone == null || log == null || square == null)
            {
                Debug.LogError("[RTSMineSetupTools] Taş / kütük / kare sprite'ları bulunamadı; maden kurulumu iptal edildi.");
                return;
            }

            Sprite icon = CreateOrUpdateMedievalMineIcon(stone, log);
            BuildingData data = CreateOrUpdateMineData(icon);
            GameObject visualPrefab = CreateOrUpdateMedievalVisualPrefab(stone, log, square);
            CreateOrUpdateMinePrefab(data, visualPrefab, square);
            UpdateThemes(icon);
            AssetDatabase.SaveAssets();

            AddMineDataToGameSceneCatalog(data);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            GameModeRegistry.Reload();
            Debug.Log("[RTSMineSetupTools] Setup Mines tamamlandı (MineData, MedievalMineVisual.prefab, Mine.prefab, tema girişleri ve sahne kataloğu hazır).");
        }

        /// <summary>Kurulumun eksik olup olmadığını (dosyalar, tema girişleri, sahne kataloğu) kontrol eder.</summary>
        public static bool IsSetupRequired(out string reason)
        {
            reason = null;
            if (!File.Exists(MedievalMineIconPath)) { reason = "ikon"; return true; }
            if (AssetDatabase.LoadAssetAtPath<BuildingData>(MineDataPath) == null) { reason = "MineData"; return true; }
            if (AssetDatabase.LoadAssetAtPath<GameObject>(MedievalVisualPrefabPath) == null) { reason = "MedievalMineVisual.prefab"; return true; }

            GameObject minePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MinePrefabPath);
            if (minePrefab == null || minePrefab.GetComponent<Mine>() == null) { reason = "Mine.prefab"; return true; }

            for (int i = 0; i < ThemeAssetPaths.Length; i++)
            {
                ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(ThemeAssetPaths[i]);
                if (theme != null && (!theme.TryGetBuildingVisual("mine", BuildingType.Mine, out BuildingVisual v) || v.sprite == null))
                {
                    reason = "tema girişi";
                    return true;
                }
            }

            string guid = AssetDatabase.AssetPathToGUID(MineDataPath);
            if (File.Exists(GameScenePath) && !string.IsNullOrEmpty(guid) && !File.ReadAllText(GameScenePath).Contains(guid))
            {
                reason = "Game sahnesi kataloğu";
                return true;
            }

            return false;
        }

        // =====================================================================
        // 1. Medieval maden ikonu (HUD portresi + yerleştirme önizlemesi)
        // =====================================================================

        private const int IconSize = 64;
        private const float IconPixelsPerUnit = 30f;

        private static Sprite CreateOrUpdateMedievalMineIcon(Sprite stone, Sprite log)
        {
            Texture2D stoneTex = LoadReadableCopy(stone);
            Texture2D logTex = LoadReadableCopy(log);

            Color32[] pixels = new Color32[IconSize * IconSize];
            for (int i = 0; i < Layout.Length; i++)
            {
                MinePart part = Layout[i];
                RectInt dst = ToIconRect(part.Center, part.Size);
                switch (part.Kind)
                {
                    case PartKind.Stone:
                        BlitSprite(pixels, stoneTex, stone.rect, dst, false);
                        break;
                    case PartKind.Log:
                        BlitSprite(pixels, logTex, log.rect, dst, part.Vertical);
                        break;
                    case PartKind.Entrance:
                        FillRect(pixels, dst, EntranceColor);
                        break;
                }
            }

            Object.DestroyImmediate(stoneTex);
            Object.DestroyImmediate(logTex);

            Texture2D icon = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            icon.SetPixels32(pixels);
            icon.Apply();
            File.WriteAllBytes(MedievalMineIconPath, icon.EncodeToPNG());
            Object.DestroyImmediate(icon);

            AssetDatabase.ImportAsset(MedievalMineIconPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(MedievalMineIconPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = IconPixelsPerUnit;
                importer.filterMode = FilterMode.Point;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;

                // Bina Sliced çizildiği için FullRect mesh gerekir
                TextureImporterSettings settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Center;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(MedievalMineIconPath);
        }

        private static Texture2D LoadReadableCopy(Sprite sprite)
        {
            string path = AssetDatabase.GetAssetPath(sprite.texture);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(File.ReadAllBytes(path));
            return tex;
        }

        private static RectInt ToIconRect(Vector2 center, Vector2 size)
        {
            float half = IconSize * 0.5f;
            int xMin = Mathf.RoundToInt(half + (center.x - size.x * 0.5f) * IconPixelsPerUnit);
            int yMin = Mathf.RoundToInt(half + (center.y - size.y * 0.5f) * IconPixelsPerUnit);
            int xMax = Mathf.RoundToInt(half + (center.x + size.x * 0.5f) * IconPixelsPerUnit);
            int yMax = Mathf.RoundToInt(half + (center.y + size.y * 0.5f) * IconPixelsPerUnit);
            return new RectInt(xMin, yMin, Mathf.Max(1, xMax - xMin), Mathf.Max(1, yMax - yMin));
        }

        /// <summary>Sprite'ın doku dikdörtgenini hedef dikdörtgene en-yakın-komşu örneklemeyle, alfa karıştırarak çizer.</summary>
        private static void BlitSprite(Color32[] dst, Texture2D src, Rect srcRect, RectInt dstRect, bool rotate90)
        {
            Color32[] srcPixels = src.GetPixels32();
            int srcW = src.width;

            for (int y = dstRect.yMin; y < dstRect.yMax; y++)
            {
                if (y < 0 || y >= IconSize) continue;
                float v = (y - dstRect.yMin + 0.5f) / dstRect.height;
                for (int x = dstRect.xMin; x < dstRect.xMax; x++)
                {
                    if (x < 0 || x >= IconSize) continue;
                    float u = (x - dstRect.xMin + 0.5f) / dstRect.width;

                    // Dikey kütük: sprite 90° döndürülmüş gibi örneklenir (uzun kenar dikey eksende)
                    float su = rotate90 ? v : u;
                    float sv = rotate90 ? 1f - u : v;

                    int sx = Mathf.Clamp((int)srcRect.x + Mathf.FloorToInt(su * srcRect.width), 0, src.width - 1);
                    int sy = Mathf.Clamp((int)srcRect.y + Mathf.FloorToInt(sv * srcRect.height), 0, src.height - 1);
                    Blend(ref dst[y * IconSize + x], srcPixels[sy * srcW + sx]);
                }
            }
        }

        private static void FillRect(Color32[] dst, RectInt rect, Color color)
        {
            Color32 c = color;
            for (int y = rect.yMin; y < rect.yMax; y++)
            {
                if (y < 0 || y >= IconSize) continue;
                for (int x = rect.xMin; x < rect.xMax; x++)
                {
                    if (x < 0 || x >= IconSize) continue;
                    Blend(ref dst[y * IconSize + x], c);
                }
            }
        }

        private static void Blend(ref Color32 dst, Color32 src)
        {
            if (src.a == 0) return;
            if (src.a == 255 || dst.a == 0)
            {
                dst = src;
                return;
            }

            float sa = src.a / 255f;
            float da = dst.a / 255f;
            float outA = sa + da * (1f - sa);
            byte Mix(byte s, byte d) => (byte)Mathf.Clamp(Mathf.RoundToInt((s * sa + d * da * (1f - sa)) / outA), 0, 255);
            dst = new Color32(Mix(src.r, dst.r), Mix(src.g, dst.g), Mix(src.b, dst.b), (byte)Mathf.RoundToInt(outA * 255f));
        }

        // =====================================================================
        // 2. MineData.asset
        // =====================================================================

        private static BuildingData CreateOrUpdateMineData(Sprite icon)
        {
            BuildingData data = AssetDatabase.LoadAssetAtPath<BuildingData>(MineDataPath);
            bool isNew = data == null;
            if (isNew)
            {
                data = ScriptableObject.CreateInstance<BuildingData>();
                // Denge değerleri yalnızca ilk oluşturmada atanır; sonradan Inspector'dan yapılan değişiklikler korunur
                data.woodCost = 0;
                data.foodCost = 0;
                data.goldCost = MineRules.DefaultGoldCost;
                data.constructionTime = 15f;
                data.maxHealth = 500;
                data.visionRadius = 4;
            }

            data.id = "mine";
            data.buildingType = BuildingType.Mine;
            data.buildingName = MedievalDisplayName;
            data.resourcePrefabPath = "Buildings/Mine";
            data.footprint = MineFootprint;
            data.populationBonus = 0;
            data.isResourceDropOff = false;
            data.trainableUnits = new UnitType[0];
            data.researchableTechs = new TechType[0];
            if (data.sprite == null) data.sprite = icon;

            if (isNew)
            {
                AssetDatabase.CreateAsset(data, MineDataPath);
            }
            EditorUtility.SetDirty(data);
            return data;
        }

        // =====================================================================
        // 3. MedievalMineVisual.prefab (taş + kütük çerçeve + siyah giriş)
        // =====================================================================

        private static GameObject CreateOrUpdateMedievalVisualPrefab(Sprite stone, Sprite log, Sprite square)
        {
            GameObject root = new GameObject("MedievalMineVisual");
            try
            {
                int buildingLayer = LayerMask.NameToLayer("Building");
                if (buildingLayer >= 0) root.layer = buildingLayer;

                for (int i = 0; i < Layout.Length; i++)
                {
                    MinePart part = Layout[i];
                    GameObject go = new GameObject(part.Name);
                    go.layer = root.layer;
                    go.transform.SetParent(root.transform, false);
                    go.transform.localPosition = new Vector3(part.Center.x, part.Center.y, 0f);

                    SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
                    sr.sortingLayerName = "Buildings";
                    sr.sortingOrder = part.SortingOrder;

                    switch (part.Kind)
                    {
                        case PartKind.Stone:
                            sr.sprite = stone;
                            sr.color = Color.white;
                            break;
                        case PartKind.Log:
                            sr.sprite = log;
                            sr.color = Color.white;
                            break;
                        default:
                            sr.sprite = square;
                            sr.color = EntranceColor;
                            break;
                    }

                    Vector2 b = sr.sprite.bounds.size;
                    if (part.Vertical)
                    {
                        // Kütük sprite'ı yatay: 90° döndürülür, uzunluk sprite'ın x ekseninde kalır
                        go.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                        go.transform.localScale = new Vector3(part.Size.y / b.x, part.Size.x / b.y, 1f);
                    }
                    else
                    {
                        go.transform.localScale = new Vector3(part.Size.x / b.x, part.Size.y / b.y, 1f);
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(root, MedievalVisualPrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            return AssetDatabase.LoadAssetAtPath<GameObject>(MedievalVisualPrefabPath);
        }

        // =====================================================================
        // 4. Resources/Buildings/Mine.prefab
        // =====================================================================

        private static void CreateOrUpdateMinePrefab(BuildingData data, GameObject medievalVisualPrefab, Sprite square)
        {
            Sprite ringSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SelectionRingPath);
            Sprite constructionSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(ConstructionSpritePath);
            Sprite goldSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(MedievalGoldSpritePath);
            Vector2Int fp = data != null ? data.footprint : MineFootprint;

            GameObject root = new GameObject("Mine");
            try
            {
                int buildingLayer = LayerMask.NameToLayer("Building");
                if (buildingLayer >= 0) root.layer = buildingLayer;

                // Ana sprite: Sci-Fi'da temanın fabrika sprite'ı gösterilir; Medieval'da gizlenir (bileşik görsel kullanılır)
                SpriteRenderer mainSr = root.AddComponent<SpriteRenderer>();
                mainSr.sprite = data != null && data.sprite != null ? data.sprite : square;
                mainSr.drawMode = SpriteDrawMode.Sliced;
                mainSr.size = new Vector2(fp.x, fp.y);
                mainSr.sortingLayerName = "Buildings";
                mainSr.sortingOrder = 2;

                BoxCollider2D col = root.AddComponent<BoxCollider2D>();
                col.size = new Vector2(fp.x * 0.95f, fp.y * 0.95f);

                PhotonView pv = root.AddComponent<PhotonView>();
                pv.OwnershipTransfer = OwnershipOption.Fixed;

                // Seçim halkası (kapalı)
                GameObject ringGo = new GameObject("SelectionRing");
                ringGo.layer = root.layer;
                ringGo.transform.SetParent(root.transform, false);
                ringGo.transform.localScale = new Vector3(fp.x * 1.15f, fp.y * 1.15f, 1f);
                SpriteRenderer ringSr = ringGo.AddComponent<SpriteRenderer>();
                ringSr.sprite = ringSprite;
                ringSr.sortingLayerName = "Buildings";
                ringSr.sortingOrder = 0;
                ringGo.SetActive(false);

                // Can barı
                HealthBarView hb = RTSSetupTools.CreateWorldHealthBarChild(
                    root.transform,
                    square,
                    new Vector3(0f, fp.y * 0.55f + 0.35f, 0f),
                    new Vector2(fp.x * 0.85f, 0.20f));

                // Spawn noktası (Building referansı için; maden birim üretmez)
                GameObject spawnPointGo = new GameObject("SpawnPoint");
                spawnPointGo.transform.SetParent(root.transform, false);
                spawnPointGo.transform.localPosition = new Vector3(0f, -fp.y * 0.5f - 0.55f, 0f);

                // İnşaat iskelesi (bileşik görselin kütüklerinin üstünde çizilir)
                GameObject constrGo = new GameObject("ConstructionVisual");
                constrGo.layer = root.layer;
                constrGo.transform.SetParent(root.transform, false);
                SpriteRenderer constrSr = constrGo.AddComponent<SpriteRenderer>();
                constrSr.sprite = constructionSprite != null ? constructionSprite : square;
                constrSr.drawMode = SpriteDrawMode.Sliced;
                constrSr.size = new Vector2(fp.x * 0.95f, fp.y * 0.95f);
                constrSr.sortingLayerName = "Buildings";
                constrSr.sortingOrder = ConstructionSortingOrder;
                constrGo.SetActive(false);

                // Medieval görsel: hazır prefab iç içe (nested) eklenir
                GameObject visualInstance = null;
                if (medievalVisualPrefab != null)
                {
                    visualInstance = (GameObject)PrefabUtility.InstantiatePrefab(medievalVisualPrefab, root.transform);
                    visualInstance.name = "MedievalMineVisual";
                    visualInstance.transform.localPosition = Vector3.zero;
                    visualInstance.transform.localRotation = Quaternion.identity;
                    visualInstance.transform.localScale = Vector3.one;
                }

                // Çalışma göstergesi: işçi madende çalışırken üstte salınan altın (tema sprite'ı çalışma zamanında atanır)
                GameObject indicatorGo = new GameObject("WorkingIndicator");
                indicatorGo.layer = root.layer;
                indicatorGo.transform.SetParent(root.transform, false);
                indicatorGo.transform.localPosition = new Vector3(fp.x * 0.36f, fp.y * 0.38f, 0f);
                SpriteRenderer indicatorSr = indicatorGo.AddComponent<SpriteRenderer>();
                indicatorSr.sprite = goldSprite != null ? goldSprite : square;
                indicatorSr.sortingLayerName = "Buildings";
                indicatorSr.sortingOrder = IndicatorSortingOrder;
                Vector2 gb = indicatorSr.sprite.bounds.size;
                float indicatorWorld = 0.55f;
                indicatorGo.transform.localScale = new Vector3(indicatorWorld / Mathf.Max(0.01f, gb.x), indicatorWorld / Mathf.Max(0.01f, gb.x), 1f);
                indicatorGo.SetActive(false);

                // "+X Gold" yazısı: her üretim turunda madenin üstünde yükselir
                GameObject popupGo = new GameObject("GoldPopup");
                popupGo.transform.SetParent(root.transform, false);
                popupGo.transform.localPosition = new Vector3(0f, fp.y * 0.5f + 0.35f, 0f);
                TextMeshPro tmp = popupGo.AddComponent<TextMeshPro>();
                tmp.text = $"+{MineRules.DefaultGoldPerCycle} Gold";
                tmp.fontSize = 3.2f;
                tmp.fontStyle = FontStyles.Bold;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = PopupColor;
                tmp.rectTransform.sizeDelta = new Vector2(4f, 1f);
                tmp.sortingOrder = 40;
                MeshRenderer popupMr = popupGo.GetComponent<MeshRenderer>();
                if (popupMr != null)
                {
                    popupMr.sortingLayerName = "UI-World";
                    popupMr.sortingOrder = 40;
                }
                popupGo.SetActive(false);

                Building building = root.AddComponent<Building>();
                building.SetupPrefabReferences(data, mainSr, ringGo, hb, spawnPointGo.transform, constrGo);
                building.SetupModeCompositeVisual(visualInstance, GameMode.Medieval);

                ThemeApplier applier = root.AddComponent<ThemeApplier>();
                applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Building, "mine", root.transform, mainSr);

                Mine mine = root.AddComponent<Mine>();
                mine.SetupPrefabReferences(indicatorSr, tmp);

                PrefabUtility.SaveAsPrefabAsset(root, MinePrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // =====================================================================
        // 5. Tema girişleri
        // =====================================================================

        private static void UpdateThemes(Sprite medievalIcon)
        {
            Sprite sciFiSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(SciFiMineSpritePath);

            for (int i = 0; i < ThemeAssetPaths.Length; i++)
            {
                ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(ThemeAssetPaths[i]);
                if (theme == null) continue;

                bool sciFi = theme.mode == GameMode.SciFi;
                RTSModeSetupTools.EnsureBuildingVisualEntry(
                    theme,
                    "mine",
                    BuildingType.Mine,
                    sciFi ? SciFiDisplayName : MedievalDisplayName,
                    sciFi ? sciFiSprite : medievalIcon);
                EditorUtility.SetDirty(theme);
            }
        }

        // =====================================================================
        // 6. Game sahnesi: ResourceManager bina kataloğu
        // =====================================================================

        private static void AddMineDataToGameSceneCatalog(BuildingData data)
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
                    // Kullanıcının sahnede kaydedilmemiş başka değişiklikleri varsa sahne kaydedilmez (yalnızca işaretlenir)
                    if (!wasDirty)
                    {
                        EditorSceneManager.SaveScene(scene);
                    }
                    else
                    {
                        Debug.LogWarning("[RTSMineSetupTools] Game sahnesinde kaydedilmemiş değişiklikler vardı; MineData kataloğa eklendi, sahneyi kaydetmeyi unutmayın.");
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
