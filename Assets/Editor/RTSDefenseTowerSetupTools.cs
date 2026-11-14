#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Photon.Pun;
using RTS.Buildings;
using RTS.Combat;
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
    /// Editör açıldığında savunma kulesi / mermi asset'leri eksikse "Tools/RTS/Setup Defense Towers" kurulumunu bir kez çalıştırır.
    /// </summary>
    [InitializeOnLoad]
    public static class RTSDefenseTowerAutoSetupHook
    {
        private const string SessionKey = "RTS_DefenseTowerAutoSetup_Done_V4";

        static RTSDefenseTowerAutoSetupHook()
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

            if (RTSDefenseTowerSetupTools.IsSetupRequired(out string reason))
            {
                Debug.Log($"[RTSDefenseTowerAutoSetupHook] Savunma kulesi kurulumu eksik ({reason}); Tools/RTS/Setup Defense Towers çalıştırılıyor...");
                RTSDefenseTowerSetupTools.SetupDefenseTowers();
            }
        }
    }

    /// <summary>
    /// Savunma kulesi (BuildingType.DefenseTower) ve mermiler için gereken her şeyi Unity API'leriyle hazır asset olarak üretir (idempotent):
    ///  1. HUD / yerleştirme ikonları: Medieval (taş kule medievalStructure_12 + okçu) ve Sci-Fi (platform + towerDefense_tile249 silahı)
    ///  2. TowerData.asset (Resources/BuildingData, yalnızca altınla kurulum)
    ///  3. Mermi prefab'ları (Resources/Projectiles): Arrow, TankRocket (ince roket tile251), TurretRocket (kalın roket tile252),
    ///     Bolt (Sci-Fi Sniper enerji mermisi)
    ///  4. Resources/Buildings/DefenseTower.prefab: Building + DefenseTower + ThemeApplier; Medieval (taş kule + üstte okçu) ve
    ///     Sci-Fi (platform + dönen silah + operatör) görselleri, namlu noktaları ve menzil halkası prefab'da hazır bulunur
    ///  5. Medieval / Sci-Fi ThemeData girişleri
    ///  6. Game sahnesi: ResourceManager bina kataloğuna TowerData eklenir; prefab referanslarını tutan (boş) ProjectilePool ve
    ///     bina yerleştirme önizlemesi (BuildingPlacementGhost) sahneye eklenir. Ok / roket örnekleri sahneye konmaz,
    ///     çalışma zamanında ilk atışta oluşturulur ve havuzda yeniden kullanılır.
    /// </summary>
    public static class RTSDefenseTowerSetupTools
    {
        public const string TowerArtFolder = "Assets/Art/Tower";
        public const string MedievalTowerIconPath = TowerArtFolder + "/MedievalTowerIcon.png";
        public const string SciFiTowerIconPath = TowerArtFolder + "/SciFiTurretIcon.png";

        public const string TowerDataPath = "Assets/Resources/BuildingData/TowerData.asset";
        public const string TowerPrefabPath = "Assets/Resources/Buildings/DefenseTower.prefab";
        public const string ProjectileFolder = "Assets/Resources/" + ProjectilePool.ResourcesFolder;
        public const string GameScenePath = "Assets/Scenes/Game.unity";

        // Kullanıcının seçtiği görseller
        public const string MedievalTowerSpritePath = "Assets/Art/Medieval/Structure/medievalStructure_12.png"; // kuleye en çok benzeyen taş kule
        public const string SciFiGunSpritePath = "Assets/Art/Scifi/Structure/towerDefense_tile249.png";        // palete eklenen silah
        public const string ThinRocketSpritePath = "Assets/Art/Scifi/Rocket/towerDefense_tile251.png";         // tank roketi (ince)
        public const string ThickRocketSpritePath = "Assets/Art/Scifi/Rocket/towerDefense_tile252.png";        // silah roketi (kalın)

        private const string MedievalArcherSpritePath = "Assets/Art/Medieval/Unit/medievalUnit_01.png";
        private const string SciFiOperatorSpritePath = "Assets/Art/Scifi/Unit/scifiUnit_04.png";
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

        private const int ProjectileSortingOrder = 30;

        // =====================================================================
        // Kule yerleşimi (2x2 footprint, merkez = 0,0, dünya birimi)
        // =====================================================================

        // Medieval: taş kule gövdesi ve üstünde duran okçu
        private const float MedievalTowerHeight = 2.3f;
        private static readonly Vector2 MedievalTowerCenter = new Vector2(0f, 0.15f);
        private static readonly Vector2 MedievalSoldierCenter = new Vector2(0f, 1.3f);
        private const float MedievalSoldierHeight = 0.7f;
        private static readonly Vector2 MedievalMuzzle = new Vector2(0f, 1.35f);

        // Sci-Fi: platform, dönen silah (namlu sprite'ta yukarı bakar) ve arkasında operatör
        private static readonly Vector2 PlatformOuterSize = new Vector2(1.8f, 1.8f);
        private static readonly Vector2 PlatformInnerSize = new Vector2(1.45f, 1.45f);
        private static readonly Color PlatformOuterColor = new Color(0.18f, 0.20f, 0.24f, 1f);
        private static readonly Color PlatformInnerColor = new Color(0.31f, 0.35f, 0.41f, 1f);
        private static readonly Vector2 TurretPivotPos = new Vector2(0f, 0.05f);
        private const float GunScale = 2.74f;          // tile249 (100 ppu): taban genişliği ~1.15 birim
        private const float GunBaseOffset = 0.12f;     // sprite merkezinden yeşil taban merkezine (sprite birimi)
        private const float GunMuzzleOffset = 0.39f;   // taban merkezinden namlu ucuna (sprite birimi)
        private static readonly Vector2 OperatorLocalPos = new Vector2(0f, -0.78f);
        private const float OperatorHeight = 0.55f;
        private const float GunForwardAngleOffset = -90f;

        private const float HealthBarY = 1.95f;

        [MenuItem("Tools/RTS/Setup Defense Towers", priority = 16)]
        public static void SetupDefenseTowers()
        {
            // Sahnenin kirli olup olmadığı prefab'lar yeniden kaydedilmeden ÖNCE ölçülür: mermi prefab'larının yeniden
            // kaydedilmesi sahnedeki hazır mermi örneklerini günceller ve sahneyi kirli gösterir.
            Scene openGameScene = SceneManager.GetSceneByPath(GameScenePath);
            bool sceneHadUnsavedChanges = openGameScene.IsValid() && openGameScene.isLoaded && openGameScene.isDirty;

            EnsureFolder(TowerArtFolder);
            EnsureFolder("Assets/Resources/BuildingData");
            EnsureFolder("Assets/Resources/Buildings");
            EnsureFolder(ProjectileFolder);

            Sprite towerSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(MedievalTowerSpritePath);
            Sprite gunSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(SciFiGunSpritePath);
            Sprite thinRocket = RTSModeSetupTools.LoadFirstSpriteAtPath(ThinRocketSpritePath);
            Sprite thickRocket = RTSModeSetupTools.LoadFirstSpriteAtPath(ThickRocketSpritePath);
            Sprite archer = RTSModeSetupTools.LoadFirstSpriteAtPath(MedievalArcherSpritePath);
            Sprite operatorSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(SciFiOperatorSpritePath);
            Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
            Sprite ring = AssetDatabase.LoadAssetAtPath<Sprite>(SelectionRingPath);

            if (towerSprite == null || gunSprite == null || thinRocket == null || thickRocket == null || square == null || ring == null)
            {
                Debug.LogError("[RTSDefenseTowerSetupTools] Kule / silah / roket / kare / halka sprite'larından biri bulunamadı; kurulum iptal edildi.");
                return;
            }

            Sprite medievalIcon = CreateMedievalIcon(towerSprite, archer);
            Sprite sciFiIcon = CreateSciFiIcon(gunSprite, operatorSprite);

            BuildingData data = CreateOrUpdateTowerData(medievalIcon);

            Projectile arrow = CreateArrowPrefab(square);
            Projectile tankRocket = CreateRocketPrefab(ProjectileKind.TankRocket, thinRocket, square, ring,
                length: 0.42f, speed: 11f, flameSize: new Vector2(0.07f, 0.14f), impactSize: 0.6f, impactSeconds: 0.22f);
            Projectile turretRocket = CreateRocketPrefab(ProjectileKind.TurretRocket, thickRocket, square, ring,
                length: 0.6f, speed: 9f, flameSize: new Vector2(0.11f, 0.2f), impactSize: 0.95f, impactSeconds: 0.3f);
            Projectile bolt = CreateBoltPrefab(square);

            CreateOrUpdateTowerPrefab(data, towerSprite, archer, gunSprite, operatorSprite, square, ring);
            UpdateThemes(medievalIcon, sciFiIcon);
            AssetDatabase.SaveAssets();

            SetupGameScene(data, arrow, tankRocket, turretRocket, bolt, sceneHadUnsavedChanges);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            GameModeRegistry.Reload();
            Debug.Log("[RTSDefenseTowerSetupTools] Setup Defense Towers tamamlandı (TowerData, DefenseTower.prefab, mermi prefab'ları, tema girişleri, sahne kataloğu ve ProjectilePool hazır).");
        }

        /// <summary>Kurulumun eksik olup olmadığını (dosyalar, tema girişleri, sahne) kontrol eder.</summary>
        public static bool IsSetupRequired(out string reason)
        {
            reason = null;
            if (!File.Exists(MedievalTowerIconPath) || !File.Exists(SciFiTowerIconPath)) { reason = "ikonlar"; return true; }
            if (AssetDatabase.LoadAssetAtPath<BuildingData>(TowerDataPath) == null) { reason = "TowerData"; return true; }

            GameObject towerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TowerPrefabPath);
            if (towerPrefab == null || towerPrefab.GetComponent<DefenseTower>() == null) { reason = "DefenseTower.prefab"; return true; }

            string[] projectileNames =
            {
                nameof(ProjectileKind.Arrow), nameof(ProjectileKind.TankRocket), nameof(ProjectileKind.TurretRocket), nameof(ProjectileKind.Bolt)
            };
            for (int i = 0; i < projectileNames.Length; i++)
            {
                GameObject p = AssetDatabase.LoadAssetAtPath<GameObject>($"{ProjectileFolder}/{projectileNames[i]}.prefab");
                if (p == null || p.GetComponent<Projectile>() == null) { reason = $"{projectileNames[i]}.prefab"; return true; }
            }

            for (int i = 0; i < ThemeAssetPaths.Length; i++)
            {
                ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(ThemeAssetPaths[i]);
                if (theme != null && (!theme.TryGetBuildingVisual(DefenseTowerRules.BuildingId, BuildingType.DefenseTower, out BuildingVisual v) || v.sprite == null))
                {
                    reason = "tema girişi";
                    return true;
                }
            }

            if (File.Exists(GameScenePath))
            {
                string sceneText = File.ReadAllText(GameScenePath);
                string dataGuid = AssetDatabase.AssetPathToGUID(TowerDataPath);
                if (!string.IsNullOrEmpty(dataGuid) && !sceneText.Contains(dataGuid))
                {
                    reason = "Game sahnesi kataloğu";
                    return true;
                }

                string poolScriptGuid = GetScriptGuid(typeof(ProjectilePool));
                if (!string.IsNullOrEmpty(poolScriptGuid) && !sceneText.Contains(poolScriptGuid))
                {
                    reason = "Game sahnesi ProjectilePool";
                    return true;
                }

                if (!sceneText.Contains(PlacementGhostName))
                {
                    reason = "Game sahnesi yerleştirme önizlemesi";
                    return true;
                }

                // Eski kurulumun sahneye önceden koyduğu mermi örnekleri kaldırılmalı (mermiler çalışma zamanında oluşur)
                for (int i = 0; i < projectileNames.Length; i++)
                {
                    string prefabGuid = AssetDatabase.AssetPathToGUID($"{ProjectileFolder}/{projectileNames[i]}.prefab");
                    if (!string.IsNullOrEmpty(prefabGuid) && sceneText.Contains($"m_SourcePrefab: {{fileID: 100100000, guid: {prefabGuid}"))
                    {
                        reason = "Game sahnesinde önceden yerleştirilmiş mermiler";
                        return true;
                    }
                }
            }

            return false;
        }

        private static string GetScriptGuid(System.Type type)
        {
            string[] guids = AssetDatabase.FindAssets($"{type.Name} t:MonoScript");
            for (int i = 0; i < guids.Length; i++)
            {
                MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (script != null && script.GetClass() == type) return guids[i];
            }
            return null;
        }

        // =====================================================================
        // 1. İkonlar (HUD portresi + yerleştirme önizlemesi)
        // =====================================================================

        private const int IconSize = 64;
        private const float IconPixelsPerUnit = 24f;   // 64 px = ~2.67 dünya birimi (kule + okçu sığsın)
        private const float IconImportPixelsPerUnit = 32f;

        private static Sprite CreateMedievalIcon(Sprite tower, Sprite archer)
        {
            Color32[] pixels = new Color32[IconSize * IconSize];
            Vector2 iconCenter = new Vector2(0f, 0.33f); // kule (-1.0) ile okçunun tepesi (+1.65) arası ortalansın

            BlitSpriteFitHeight(pixels, tower, MedievalTowerCenter - iconCenter, MedievalTowerHeight);
            if (archer != null)
            {
                BlitSpriteFitHeight(pixels, archer, MedievalSoldierCenter - iconCenter, MedievalSoldierHeight);
            }

            return SaveIcon(pixels, MedievalTowerIconPath);
        }

        private static Sprite CreateSciFiIcon(Sprite gun, Sprite operatorSprite)
        {
            Color32[] pixels = new Color32[IconSize * IconSize];
            Vector2 iconCenter = new Vector2(0f, 0.05f);

            FillWorldRect(pixels, Vector2.zero - iconCenter, PlatformOuterSize, PlatformOuterColor);
            FillWorldRect(pixels, Vector2.zero - iconCenter, PlatformInnerSize, PlatformInnerColor);
            if (operatorSprite != null)
            {
                BlitSpriteFitHeight(pixels, operatorSprite, TurretPivotPos + OperatorLocalPos - iconCenter, OperatorHeight);
            }

            float gunHeight = gun.bounds.size.y * GunScale;
            Vector2 gunCenter = TurretPivotPos + new Vector2(0f, GunBaseOffset * GunScale);
            BlitSpriteFitHeight(pixels, gun, gunCenter - iconCenter, gunHeight);

            return SaveIcon(pixels, SciFiTowerIconPath);
        }

        private static Sprite SaveIcon(Color32[] pixels, string path)
        {
            Texture2D icon = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            icon.SetPixels32(pixels);
            icon.Apply();
            File.WriteAllBytes(path, icon.EncodeToPNG());
            Object.DestroyImmediate(icon);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = IconImportPixelsPerUnit;
                importer.filterMode = FilterMode.Point;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;

                // Bina / yerleştirme önizlemesi Sliced çizildiği için FullRect mesh gerekir
                TextureImporterSettings settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Center;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        /// <summary>Sprite'ı en-boy oranını koruyarak verilen dünya yüksekliğinde, verilen dünya merkezine çizer.</summary>
        private static void BlitSpriteFitHeight(Color32[] dst, Sprite sprite, Vector2 worldCenter, float worldHeight)
        {
            if (sprite == null) return;
            Rect r = sprite.rect;
            float worldWidth = worldHeight * (r.width / Mathf.Max(1f, r.height));
            RectInt dstRect = ToIconRect(worldCenter, new Vector2(worldWidth, worldHeight));

            Texture2D src = LoadReadableCopy(sprite);
            if (src == null) return;
            Color32[] srcPixels = src.GetPixels32();
            int srcW = src.width;
            int srcH = src.height;

            for (int y = dstRect.yMin; y < dstRect.yMax; y++)
            {
                if (y < 0 || y >= IconSize) continue;
                float v = (y - dstRect.yMin + 0.5f) / dstRect.height;
                for (int x = dstRect.xMin; x < dstRect.xMax; x++)
                {
                    if (x < 0 || x >= IconSize) continue;
                    float u = (x - dstRect.xMin + 0.5f) / dstRect.width;
                    int sx = Mathf.Clamp((int)r.x + Mathf.FloorToInt(u * r.width), 0, srcW - 1);
                    int sy = Mathf.Clamp((int)r.y + Mathf.FloorToInt(v * r.height), 0, srcH - 1);
                    Blend(ref dst[y * IconSize + x], srcPixels[sy * srcW + sx]);
                }
            }

            Object.DestroyImmediate(src);
        }

        private static void FillWorldRect(Color32[] dst, Vector2 worldCenter, Vector2 worldSize, Color color)
        {
            RectInt rect = ToIconRect(worldCenter, worldSize);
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

        private static RectInt ToIconRect(Vector2 center, Vector2 size)
        {
            float half = IconSize * 0.5f;
            int xMin = Mathf.RoundToInt(half + (center.x - size.x * 0.5f) * IconPixelsPerUnit);
            int yMin = Mathf.RoundToInt(half + (center.y - size.y * 0.5f) * IconPixelsPerUnit);
            int xMax = Mathf.RoundToInt(half + (center.x + size.x * 0.5f) * IconPixelsPerUnit);
            int yMax = Mathf.RoundToInt(half + (center.y + size.y * 0.5f) * IconPixelsPerUnit);
            return new RectInt(xMin, yMin, Mathf.Max(1, xMax - xMin), Mathf.Max(1, yMax - yMin));
        }

        private static Texture2D LoadReadableCopy(Sprite sprite)
        {
            string path = AssetDatabase.GetAssetPath(sprite.texture);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(File.ReadAllBytes(path));
            return tex;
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
        // 2. TowerData.asset
        // =====================================================================

        private static BuildingData CreateOrUpdateTowerData(Sprite icon)
        {
            BuildingData data = AssetDatabase.LoadAssetAtPath<BuildingData>(TowerDataPath);
            bool isNew = data == null;
            if (isNew)
            {
                data = ScriptableObject.CreateInstance<BuildingData>();
                // Denge değerleri yalnızca ilk oluşturmada atanır; sonradan Inspector'dan yapılan değişiklikler korunur
                data.woodCost = 0;
                data.foodCost = 0;
                data.goldCost = DefenseTowerRules.DefaultGoldCost;
                data.constructionTime = 18f;
                data.maxHealth = 450;
                data.visionRadius = 7;
            }

            data.id = DefenseTowerRules.BuildingId;
            data.buildingType = BuildingType.DefenseTower;
            data.buildingName = DefenseTowerRules.MedievalDisplayName;
            data.resourcePrefabPath = "Buildings/DefenseTower";
            data.footprint = DefenseTowerRules.DefaultFootprint;
            data.populationBonus = 0;
            data.isResourceDropOff = false;
            data.trainableUnits = new UnitType[0];
            data.researchableTechs = new TechType[0];
            if (data.sprite == null) data.sprite = icon;

            if (isNew)
            {
                AssetDatabase.CreateAsset(data, TowerDataPath);
            }
            EditorUtility.SetDirty(data);
            return data;
        }

        // =====================================================================
        // 3. Mermi prefab'ları (Resources/Projectiles)
        // =====================================================================

        private static Projectile CreateArrowPrefab(Sprite square)
        {
            string path = $"{ProjectileFolder}/{nameof(ProjectileKind.Arrow)}.prefab";
            GameObject root = new GameObject(nameof(ProjectileKind.Arrow));
            try
            {
                // Gövde +X yönüne bakar (ileri açı ofseti 0): şaft + uç + tüy
                GameObject body = new GameObject("Body");
                body.transform.SetParent(root.transform, false);

                CreateSquarePart(body.transform, "Shaft", square, new Vector2(0f, 0f), new Vector2(0.42f, 0.045f), 0f,
                    new Color(0.55f, 0.38f, 0.2f, 1f), ProjectileSortingOrder);
                CreateSquarePart(body.transform, "Tip", square, new Vector2(0.22f, 0f), new Vector2(0.075f, 0.075f), 45f,
                    new Color(0.78f, 0.8f, 0.82f, 1f), ProjectileSortingOrder + 1);
                CreateSquarePart(body.transform, "Fletching", square, new Vector2(-0.19f, 0f), new Vector2(0.09f, 0.1f), 0f,
                    new Color(0.95f, 0.93f, 0.85f, 1f), ProjectileSortingOrder + 1);

                Projectile projectile = root.AddComponent<Projectile>();
                projectile.SetupPrefab(ProjectileKind.Arrow, body.transform, null, null,
                    flightSpeed: 15f, spriteForwardAngleOffset: 0f, arc: 0.35f, impactSeconds: 0f);

                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return saved != null ? saved.GetComponent<Projectile>() : null;
        }

        private static Projectile CreateBoltPrefab(Sprite square)
        {
            string path = $"{ProjectileFolder}/{nameof(ProjectileKind.Bolt)}.prefab";
            GameObject root = new GameObject(nameof(ProjectileKind.Bolt));
            try
            {
                // Gövde +X yönüne bakar: sarı çekirdek + turuncu iz
                GameObject body = new GameObject("Body");
                body.transform.SetParent(root.transform, false);

                CreateSquarePart(body.transform, "Trail", square, new Vector2(-0.08f, 0f), new Vector2(0.4f, 0.07f), 0f,
                    new Color(1f, 0.65f, 0.2f, 0.75f), ProjectileSortingOrder);
                CreateSquarePart(body.transform, "Core", square, new Vector2(0.06f, 0f), new Vector2(0.22f, 0.045f), 0f,
                    new Color(1f, 0.95f, 0.5f, 1f), ProjectileSortingOrder + 1);

                Projectile projectile = root.AddComponent<Projectile>();
                projectile.SetupPrefab(ProjectileKind.Bolt, body.transform, null, null,
                    flightSpeed: 22f, spriteForwardAngleOffset: 0f, arc: 0f, impactSeconds: 0f);

                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return saved != null ? saved.GetComponent<Projectile>() : null;
        }

        private static Projectile CreateRocketPrefab(
            ProjectileKind kind,
            Sprite rocketSprite,
            Sprite square,
            Sprite ring,
            float length,
            float speed,
            Vector2 flameSize,
            float impactSize,
            float impactSeconds)
        {
            string path = $"{ProjectileFolder}/{kind}.prefab";
            GameObject root = new GameObject(kind.ToString());
            try
            {
                // Gövde (dönen boş obje): roket sprite'ı yukarı (+Y) bakar, ileri açı ofseti -90
                GameObject body = new GameObject("Body");
                body.transform.SetParent(root.transform, false);

                GameObject spriteGo = new GameObject("Rocket");
                spriteGo.transform.SetParent(body.transform, false);
                SpriteRenderer rocketSr = spriteGo.AddComponent<SpriteRenderer>();
                rocketSr.sprite = rocketSprite;
                rocketSr.sortingLayerName = "Units";
                rocketSr.sortingOrder = ProjectileSortingOrder + 1;
                float k = length / Mathf.Max(0.01f, rocketSprite.bounds.size.y);
                spriteGo.transform.localScale = new Vector3(k, k, 1f);

                // Egzoz alevi: roketin kuyruğunda, uçarken titrer
                GameObject flameGo = CreateSquarePart(body.transform, "Flame", square,
                    new Vector2(0f, -length * 0.5f - flameSize.y * 0.35f), flameSize, 0f,
                    new Color(1f, 0.62f, 0.15f, 0.95f), ProjectileSortingOrder);

                // Çarpma: turuncu şok dalgası (kapalı başlar)
                GameObject impactGo = new GameObject("Impact");
                impactGo.transform.SetParent(root.transform, false);
                SpriteRenderer impactSr = impactGo.AddComponent<SpriteRenderer>();
                impactSr.sprite = ring;
                impactSr.color = new Color(1f, 0.58f, 0.18f, 0.95f);
                impactSr.sortingLayerName = "Units";
                impactSr.sortingOrder = ProjectileSortingOrder + 2;
                Vector2 rb = ring.bounds.size;
                impactGo.transform.localScale = new Vector3(impactSize / Mathf.Max(0.01f, rb.x), impactSize / Mathf.Max(0.01f, rb.y), 1f);
                impactGo.SetActive(false);

                Projectile projectile = root.AddComponent<Projectile>();
                projectile.SetupPrefab(kind, body.transform, flameGo.GetComponent<SpriteRenderer>(), impactSr,
                    flightSpeed: speed, spriteForwardAngleOffset: -90f, arc: 0f, impactSeconds: impactSeconds);

                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return saved != null ? saved.GetComponent<Projectile>() : null;
        }

        private static GameObject CreateSquarePart(Transform parent, string name, Sprite square, Vector2 localPos, Vector2 worldSize,
            float rotationDeg, Color color, int sortingOrder, string sortingLayer = "Units")
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(localPos.x, localPos.y, 0f);
            go.transform.localRotation = Quaternion.Euler(0f, 0f, rotationDeg);

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = square;
            sr.color = color;
            sr.sortingLayerName = sortingLayer;
            sr.sortingOrder = sortingOrder;

            Vector2 b = square.bounds.size;
            go.transform.localScale = new Vector3(worldSize.x / Mathf.Max(0.0001f, b.x), worldSize.y / Mathf.Max(0.0001f, b.y), 1f);
            return go;
        }

        // =====================================================================
        // 4. Resources/Buildings/DefenseTower.prefab
        // =====================================================================

        private static void CreateOrUpdateTowerPrefab(
            BuildingData data,
            Sprite towerSprite,
            Sprite archerSprite,
            Sprite gunSprite,
            Sprite operatorSprite,
            Sprite square,
            Sprite ring)
        {
            Sprite constructionSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(ConstructionSpritePath);
            Vector2Int fp = data != null ? data.footprint : DefenseTowerRules.DefaultFootprint;

            GameObject root = new GameObject("DefenseTower");
            try
            {
                int buildingLayer = LayerMask.NameToLayer("Building");
                if (buildingLayer >= 0) root.layer = buildingLayer;

                // Ana sprite: her iki modda da bileşik görsel kullanıldığı için gizlenir (tema ikonu yedek olarak tutulur)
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
                ringSr.sprite = ring;
                ringSr.sortingLayerName = "Buildings";
                ringSr.sortingOrder = 0;
                ringGo.SetActive(false);

                // Menzil halkası (kule seçiliyken görünür; ölçeği çalışma zamanında moda göre menzilden ayarlanır)
                GameObject rangeGo = new GameObject("RangeIndicator");
                rangeGo.layer = root.layer;
                rangeGo.transform.SetParent(root.transform, false);
                SpriteRenderer rangeSr = rangeGo.AddComponent<SpriteRenderer>();
                rangeSr.sprite = ring;
                rangeSr.color = new Color(1f, 0.92f, 0.55f, 0.35f);
                rangeSr.sortingLayerName = "Buildings";
                rangeSr.sortingOrder = 0;
                float defaultDiameter = DefenseTowerRules.MedievalDefaultRange * 2f;
                Vector2 ringBounds = ring.bounds.size;
                rangeGo.transform.localScale = new Vector3(defaultDiameter / Mathf.Max(0.01f, ringBounds.x), defaultDiameter / Mathf.Max(0.01f, ringBounds.y), 1f);
                rangeGo.SetActive(false);

                // Can barı (okçunun üstünde)
                HealthBarView hb = RTSSetupTools.CreateWorldHealthBarChild(
                    root.transform,
                    square,
                    new Vector3(0f, HealthBarY, 0f),
                    new Vector2(fp.x * 0.85f, 0.20f));

                // Spawn noktası (Building referansı için; kule birim üretmez)
                GameObject spawnPointGo = new GameObject("SpawnPoint");
                spawnPointGo.transform.SetParent(root.transform, false);
                spawnPointGo.transform.localPosition = new Vector3(0f, -fp.y * 0.5f - 0.55f, 0f);

                // İnşaat iskelesi (bileşik görselin üstünde çizilir)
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

                // ---- Medieval: taş kule + üstünde okçu ----
                GameObject medievalRoot = new GameObject("MedievalTowerVisual");
                medievalRoot.layer = root.layer;
                medievalRoot.transform.SetParent(root.transform, false);

                CreateSpritePart(medievalRoot.transform, "TowerBody", towerSprite,
                    MedievalTowerCenter, MedievalTowerHeight, "Buildings", 3);

                SpriteRenderer soldierSr = CreateSpritePart(medievalRoot.transform, "Soldier", archerSprite != null ? archerSprite : square,
                    MedievalSoldierCenter, MedievalSoldierHeight, "Buildings", 6);
                soldierSr.gameObject.SetActive(false);

                GameObject arrowMuzzle = new GameObject("ArrowMuzzle");
                arrowMuzzle.transform.SetParent(medievalRoot.transform, false);
                arrowMuzzle.transform.localPosition = new Vector3(MedievalMuzzle.x, MedievalMuzzle.y, 0f);

                // ---- Sci-Fi: platform + dönen silah + arkasında operatör ----
                GameObject sciFiRoot = new GameObject("SciFiTurretVisual");
                sciFiRoot.layer = root.layer;
                sciFiRoot.transform.SetParent(root.transform, false);

                CreateSquarePart(sciFiRoot.transform, "PlatformOuter", square, Vector2.zero, PlatformOuterSize, 0f,
                    PlatformOuterColor, 1, "Buildings");
                CreateSquarePart(sciFiRoot.transform, "PlatformInner", square, Vector2.zero, PlatformInnerSize, 0f,
                    PlatformInnerColor, 2, "Buildings");

                GameObject pivot = new GameObject("TurretPivot");
                pivot.transform.SetParent(sciFiRoot.transform, false);
                pivot.transform.localPosition = new Vector3(TurretPivotPos.x, TurretPivotPos.y, 0f);

                SpriteRenderer operatorSr = CreateSpritePart(pivot.transform, "Operator", operatorSprite != null ? operatorSprite : square,
                    OperatorLocalPos, OperatorHeight, "Buildings", 4);
                operatorSr.gameObject.SetActive(false);

                GameObject gunGo = new GameObject("Gun");
                gunGo.transform.SetParent(pivot.transform, false);
                gunGo.transform.localPosition = new Vector3(0f, GunBaseOffset * GunScale, 0f);
                gunGo.transform.localScale = new Vector3(GunScale, GunScale, 1f);
                SpriteRenderer gunSr = gunGo.AddComponent<SpriteRenderer>();
                gunSr.sprite = gunSprite;
                gunSr.sortingLayerName = "Buildings";
                gunSr.sortingOrder = 5;

                GameObject rocketMuzzle = new GameObject("RocketMuzzle");
                rocketMuzzle.transform.SetParent(pivot.transform, false);
                rocketMuzzle.transform.localPosition = new Vector3(0f, GunMuzzleOffset * GunScale, 0f);

                // ---- Bileşenler ----
                Building building = root.AddComponent<Building>();
                building.SetupPrefabReferences(data, mainSr, ringGo, hb, spawnPointGo.transform, constrGo);
                building.SetupModeCompositeVisual(medievalRoot, GameMode.Medieval);
                building.SetupExtraModeCompositeVisual(sciFiRoot, GameMode.SciFi);

                ThemeApplier applier = root.AddComponent<ThemeApplier>();
                applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Building, DefenseTowerRules.BuildingId, root.transform, mainSr);

                DefenseTower tower = root.AddComponent<DefenseTower>();
                tower.SetupPrefabReferences(soldierSr, arrowMuzzle.transform, pivot.transform, operatorSr,
                    rocketMuzzle.transform, GunForwardAngleOffset, rangeSr);

                PrefabUtility.SaveAsPrefabAsset(root, TowerPrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>Sprite'ı en-boy oranını koruyarak verilen dünya yüksekliğinde çizen alt obje oluşturur.</summary>
        private static SpriteRenderer CreateSpritePart(Transform parent, string name, Sprite sprite, Vector2 localPos, float worldHeight,
            string sortingLayer, int sortingOrder)
        {
            GameObject go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(localPos.x, localPos.y, 0f);

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = sortingLayer;
            sr.sortingOrder = sortingOrder;

            float h = sprite != null ? sprite.bounds.size.y : 1f;
            float k = worldHeight / Mathf.Max(0.0001f, h);
            go.transform.localScale = new Vector3(k, k, 1f);
            return sr;
        }

        // =====================================================================
        // 5. Tema girişleri
        // =====================================================================

        private static void UpdateThemes(Sprite medievalIcon, Sprite sciFiIcon)
        {
            for (int i = 0; i < ThemeAssetPaths.Length; i++)
            {
                ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(ThemeAssetPaths[i]);
                if (theme == null) continue;

                bool sciFi = theme.mode == GameMode.SciFi;
                RTSModeSetupTools.EnsureBuildingVisualEntry(
                    theme,
                    DefenseTowerRules.BuildingId,
                    BuildingType.DefenseTower,
                    sciFi ? DefenseTowerRules.SciFiDisplayName : DefenseTowerRules.MedievalDisplayName,
                    sciFi ? sciFiIcon : medievalIcon);
                EditorUtility.SetDirty(theme);
            }
        }

        // =====================================================================
        // 6. Game sahnesi: bina kataloğu + hazır mermi havuzu
        // =====================================================================

        private static void SetupGameScene(BuildingData data, Projectile arrow, Projectile tankRocket, Projectile turretRocket,
            Projectile bolt, bool sceneHadUnsavedChanges)
        {
            if (!File.Exists(GameScenePath)) return;

            Scene scene = SceneManager.GetSceneByPath(GameScenePath);
            bool wasLoaded = scene.IsValid() && scene.isLoaded;
            bool wasDirty = wasLoaded && sceneHadUnsavedChanges;

            if (!wasLoaded)
            {
                scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);
            }

            try
            {
                bool changed = false;
                GameObject[] roots = scene.GetRootGameObjects();

                if (data != null)
                {
                    for (int r = 0; r < roots.Length; r++)
                    {
                        ResourceManager[] managers = roots[r].GetComponentsInChildren<ResourceManager>(true);
                        for (int m = 0; m < managers.Length; m++)
                        {
                            changed |= AddToCatalog(managers[m], data);
                        }
                    }
                }

                changed |= EnsureProjectilePool(scene, roots, arrow, tankRocket, turretRocket, bolt);
                changed |= EnsurePlacementGhost(scene, roots);

                // Mermi prefab'ları yeniden kaydedildiğinde sahnedeki örnekleri yenilenir ve sahne kirli görünür;
                // bu durum da (kullanıcının kaydedilmemiş değişikliği yoksa) kaydedilir.
                if (changed || (!wasDirty && scene.isDirty))
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    // Kullanıcının sahnede kaydedilmemiş başka değişiklikleri varsa sahne kaydedilmez (yalnızca işaretlenir)
                    if (!wasDirty)
                    {
                        EditorSceneManager.SaveScene(scene);
                    }
                    else
                    {
                        Debug.LogWarning("[RTSDefenseTowerSetupTools] Game sahnesinde kaydedilmemiş değişiklikler vardı; TowerData kataloğa, ProjectilePool ve yerleştirme önizlemesi sahneye eklendi, sahneyi kaydetmeyi unutmayın.");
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

        /// <summary>
        /// Sahnede ProjectilePool yoksa oluşturur ve prefab referanslarını bağlar. Mermi örnekleri sahneye konmaz.
        /// </summary>
        private static bool EnsureProjectilePool(Scene scene, GameObject[] roots, Projectile arrow, Projectile tankRocket, Projectile turretRocket,
            Projectile bolt)
        {
            bool changed = false;
            ProjectilePool pool = null;
            for (int r = 0; r < roots.Length && pool == null; r++)
            {
                pool = roots[r].GetComponentInChildren<ProjectilePool>(true);
            }

            if (pool == null)
            {
                GameObject go = new GameObject("ProjectilePool");
                SceneManager.MoveGameObjectToScene(go, scene);
                pool = go.AddComponent<ProjectilePool>();
                changed = true;
            }

            SerializedObject so = new SerializedObject(pool);
            changed |= AssignReference(so, "arrowPrefab", arrow);
            changed |= AssignReference(so, "tankRocketPrefab", tankRocket);
            changed |= AssignReference(so, "turretRocketPrefab", turretRocket);
            changed |= AssignReference(so, "boltPrefab", bolt);
            so.ApplyModifiedPropertiesWithoutUndo();

            // Mermiler sahneye önceden konmaz (çalışma zamanında ilk atışta oluşturulup havuzda yeniden kullanılır);
            // eski kurulumdan kalan hazır mermi örnekleri temizlenir.
            changed |= RemovePrewarmedProjectiles(pool);
            return changed;
        }

        private static bool RemovePrewarmedProjectiles(ProjectilePool pool)
        {
            Projectile[] existing = pool.GetComponentsInChildren<Projectile>(true);
            bool changed = false;
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] == null) continue;
                Object.DestroyImmediate(existing[i].gameObject);
                changed = true;
            }
            return changed;
        }

        private const string PlacementGhostName = "BuildingPlacementGhost";

        /// <summary>
        /// CommandInput'un bina / tarla yerleştirme önizlemesini sahnede hazır (kapalı) obje olarak ekler ve bağlar;
        /// böylece önizleme ilk kullanımda çalışma zamanında oluşturulmaz.
        /// </summary>
        private static bool EnsurePlacementGhost(Scene scene, GameObject[] roots)
        {
            CommandInput input = null;
            for (int r = 0; r < roots.Length && input == null; r++)
            {
                input = roots[r].GetComponentInChildren<CommandInput>(true);
            }
            if (input == null) return false;

            SerializedObject so = new SerializedObject(input);
            SerializedProperty prop = so.FindProperty("placementGhost");
            if (prop == null || prop.objectReferenceValue != null) return false;

            GameObject go = new GameObject(PlacementGhostName);
            SceneManager.MoveGameObjectToScene(go, scene);
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sortingLayerName = "UI-World";
            sr.sortingOrder = 50;
            go.SetActive(false);

            prop.objectReferenceValue = sr;
            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        private static bool AssignReference(SerializedObject so, string propertyName, Object value)
        {
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null || prop.objectReferenceValue == value) return false;
            prop.objectReferenceValue = value;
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
