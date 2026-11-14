#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using RTS.Buildings;
using RTS.Core;
using RTS.Networking;
using RTS.Resources;
using RTS.UI;
using RTS.Units;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

namespace RTS.EditorTools
{
    [InitializeOnLoad]
    public static class RTSModeAutoSetupHook
    {
        private const string AutoSetupSessionKey = "RTS_ModeAutoSetup_Done_V3";

        static RTSModeAutoSetupHook()
        {
            EditorApplication.delayCall += TryAutoSetupModesIfNeeded;
        }

        private static void TryAutoSetupModesIfNeeded()
        {
            if (SessionState.GetBool(AutoSetupSessionKey, false))
                return;

            SessionState.SetBool(AutoSetupSessionKey, true);

            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                return;

            GameModeData medieval = AssetDatabase.LoadAssetAtPath<GameModeData>(RTSModeSetupTools.ResourcesModesFolder + "/MedievalModeData.asset");
            GameModeData scifi = AssetDatabase.LoadAssetAtPath<GameModeData>(RTSModeSetupTools.ResourcesModesFolder + "/SciFiModeData.asset");
            GameObject cavalryPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Units/Cavalry.prefab");
            BuildingData tcData = AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Data/Buildings/TownCenterData.asset");
            bool needsPrefabVisualSetup = cavalryPrefab != null && (cavalryPrefab.GetComponent<ThemeApplier>() == null || cavalryPrefab.transform.Find("Visual") == null);
            bool needsSciFiSprites = scifi == null || scifi.theme == null ||
                                     scifi.theme.unitVisuals == null || scifi.theme.unitVisuals.Count == 0 ||
                                     scifi.theme.unitVisuals[0].sprite == null ||
                                     scifi.theme.tileMappings == null || scifi.theme.tileMappings.Count == 0 ||
                                     scifi.theme.tileMappings[0].sciFiTile == null;
            bool needsPopOrSceneCleanup = (tcData != null && tcData.populationBonus < PlayerState.TownCenterPopulationCap) || File.Exists("Assets/Scenes/MedievelScene.unity");

            if (medieval == null || scifi == null || medieval.theme == null || scifi.theme == null || needsPrefabVisualSetup || needsSciFiSprites || needsPopOrSceneCleanup)
            {
                Debug.Log("[RTSModeAutoSetupHook] Güncelleme tespit edildi, RunAllModeSetup çalıştırılıyor...");
                RTSModeSetupTools.RunAllModeSetup();
            }
        }
    }

    public static class RTSModeSetupTools
    {
        public const string DataModesFolder = "Assets/Data/Modes";
        public const string ResourcesModesFolder = "Assets/Resources/Modes";
        public const string RoomListItemPrefabPath = "Assets/Prefabs/UI/RoomListItem.prefab";
        public const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
        public const string GameScenePath = "Assets/Scenes/Game.unity";

        private static readonly string[] UnitPrefabPaths =
        {
            "Assets/Resources/Units/Worker.prefab",
            "Assets/Resources/Units/Spearman.prefab",
            "Assets/Resources/Units/Archer.prefab",
            "Assets/Resources/Units/Cavalry.prefab"
        };

        private static readonly string[] BuildingPrefabPaths =
        {
            "Assets/Resources/Buildings/TownCenter.prefab",
            "Assets/Resources/Buildings/House.prefab",
            "Assets/Resources/Buildings/Barracks.prefab",
            "Assets/Resources/Buildings/Stable.prefab",
            "Assets/Resources/Buildings/Blacksmith.prefab",
            "Assets/Resources/Buildings/Mine.prefab",
            RTSDefenseTowerSetupTools.TowerPrefabPath,
            RTSWallSetupTools.WallPrefabPath
        };

        private static readonly string[] ResourceNodePrefabPaths =
        {
            "Assets/Prefabs/ResourceNodes/WoodNode.prefab",
            "Assets/Prefabs/ResourceNodes/FoodNode.prefab",
            "Assets/Prefabs/ResourceNodes/GoldNode.prefab"
        };

        [MenuItem("Tools/RTS/Run All Mode Setup", priority = 10)]
        public static void RunAllModeSetup()
        {
            string previousScenePath = SceneManager.GetActiveScene().path;

            SetupGameModes();
            SetupThemeVisuals();
            SetupLobbyModeUI();
            ValidateModes();

            if (!string.IsNullOrEmpty(previousScenePath) &&
                File.Exists(previousScenePath) &&
                SceneManager.GetActiveScene().path != previousScenePath)
            {
                EditorSceneManager.OpenScene(previousScenePath, OpenSceneMode.Single);
            }

            Debug.Log("[RTSModeSetupTools] Run All Mode Setup başarıyla tamamlandı.");
        }

        [MenuItem("Tools/RTS/Setup Game Modes", priority = 11)]
        public static void SetupGameModes()
        {
            EnsureFolder("Assets/Data");
            EnsureFolder(DataModesFolder);
            EnsureFolder("Assets/Resources");
            EnsureFolder(ResourcesModesFolder);

            EnsureUnitAndBuildingIds();

            // 1. ThemeData asset'lerini oluştur veya güncelle (Assets/Data/Modes ve Assets/Resources/Modes)
            ThemeData medievalTheme = CreateOrUpdateThemeAsset(
                $"{ResourcesModesFolder}/MedievalThemeData.asset",
                GameMode.Medieval,
                populateMedievalSprites: true);
            CreateOrUpdateThemeAsset(
                $"{DataModesFolder}/MedievalThemeData.asset",
                GameMode.Medieval,
                populateMedievalSprites: true);

            ThemeData sciFiTheme = CreateOrUpdateThemeAsset(
                $"{ResourcesModesFolder}/SciFiThemeData.asset",
                GameMode.SciFi,
                populateMedievalSprites: false);
            CreateOrUpdateThemeAsset(
                $"{DataModesFolder}/SciFiThemeData.asset",
                GameMode.SciFi,
                populateMedievalSprites: false);

            // 2. GameModeData asset'lerini oluştur veya güncelle (Assets/Resources/Modes altında GameModeRegistry için)
            CreateOrUpdateModeAsset(
                $"{ResourcesModesFolder}/MedievalModeData.asset",
                GameMode.Medieval,
                medievalTheme);
            CreateOrUpdateModeAsset(
                $"{DataModesFolder}/MedievalModeData.asset",
                GameMode.Medieval,
                medievalTheme);

            CreateOrUpdateModeAsset(
                $"{ResourcesModesFolder}/SciFiModeData.asset",
                GameMode.SciFi,
                sciFiTheme);
            CreateOrUpdateModeAsset(
                $"{DataModesFolder}/SciFiModeData.asset",
                GameMode.SciFi,
                sciFiTheme);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            GameModeRegistry.Reload();

            Debug.Log("[RTSModeSetupTools] Setup Game Modes tamamlandı (Medieval & Sci-Fi GameModeData + ThemeData hazır).");
        }

        [MenuItem("Tools/RTS/Setup Theme Visuals", priority = 12)]
        public static void SetupThemeVisuals()
        {
            SetupGameModes();

            // 1. Birim prefab'ları: SpriteRenderer'ı Visual child objesine taşı ve ThemeApplier ekle
            for (int i = 0; i < UnitPrefabPaths.Length; i++)
            {
                SetupUnitPrefabVisuals(UnitPrefabPaths[i]);
            }

            // 2. Bina prefab'ları: ThemeApplier ekle
            for (int i = 0; i < BuildingPrefabPaths.Length; i++)
            {
                SetupBuildingPrefabVisuals(BuildingPrefabPaths[i]);
            }

            // 3. Kaynak düğümü prefab'ları: ThemeApplier ekle
            for (int i = 0; i < ResourceNodePrefabPaths.Length; i++)
            {
                SetupResourceNodePrefabVisuals(ResourceNodePrefabPaths[i]);
            }

            // 4. Game sahnesine GameModeController ekle ve referansları bağla
            SetupGameSceneModeController();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[RTSModeSetupTools] Setup Theme Visuals tamamlandı (Prefab Visual child, ThemeApplier ve GameModeController hazır).");
        }

        [MenuItem("Tools/RTS/Setup Lobby Mode UI", priority = 13)]
        public static void SetupLobbyModeUI()
        {
            SetupGameModes();

            // 1. RoomListItem.prefab içine ModeText ekle ve bağla
            SetupRoomListItemPrefabModeText();

            // 2. MainMenu sahnesini aç, ModeDropdown ve RoomModeText ekle, LobbyManager'a bağla
            SetupMainMenuSceneModeUI();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[RTSModeSetupTools] Setup Lobby Mode UI tamamlandı (ModeDropdown, RoomModeText ve RoomListItem.ModeText hazır).");
        }

        [MenuItem("Tools/RTS/Validate Modes", priority = 14)]
        public static void ValidateModes()
        {
            int issues = 0;
            int warnings = 0;

            GameModeRegistry.Reload();
            GameModeData medieval = GameModeRegistry.Get(GameMode.Medieval);
            GameModeData scifi = GameModeRegistry.Get(GameMode.SciFi);

            if (medieval == null)
            {
                Debug.LogError("[Validate Modes] Medieval GameModeData bulunamadı!");
                issues++;
            }
            else
            {
                Debug.Log($"[Validate Modes] MedievalModeData OK: displayName='{medieval.displayName}', interval={medieval.spawnIntervalSeconds}s, perTick={medieval.spawnAmountPerTick}, maxActive={medieval.maxActiveNodes}");
            }

            if (scifi == null)
            {
                Debug.LogError("[Validate Modes] SciFi GameModeData bulunamadı!");
                issues++;
            }
            else
            {
                Debug.Log($"[Validate Modes] SciFiModeData OK: displayName='{scifi.displayName}', interval={scifi.spawnIntervalSeconds}s, perTick={scifi.spawnAmountPerTick}, maxActive={scifi.maxActiveNodes}");
                if (scifi.theme == null)
                {
                    Debug.LogError("[Validate Modes] SciFiModeData.theme referansı boş!");
                    issues++;
                }
                else
                {
                    if (!scifi.theme.TryGetUnitVisual("cavalry", UnitType.Cavalry, out UnitVisual tankVis) || tankVis == null)
                    {
                        Debug.LogError("[Validate Modes] SciFiThemeData içinde 'cavalry' (Tank) girdisi bulunamadı!");
                        issues++;
                    }
                    else
                    {
                        if (tankVis.displayName != "Tank" || tankVis.facingMode != FacingMode.RotateToMovement)
                        {
                            Debug.LogError($"[Validate Modes] SciFiThemeData 'cavalry' girdisi hatalı: displayName='{tankVis.displayName}', facingMode={tankVis.facingMode} (Beklenen: 'Tank', RotateToMovement)");
                            issues++;
                        }
                        else
                        {
                            Debug.Log("[Validate Modes] SciFiThemeData 'cavalry' -> 'Tank' (RotateToMovement) eşlemesi doğrulandı.");
                        }
                    }

                    // Boş bırakılan Sci-Fi sprite slotlarını raporla
                    for (int i = 0; i < scifi.theme.unitVisuals.Count; i++)
                    {
                        UnitVisual uv = scifi.theme.unitVisuals[i];
                        if (uv != null && uv.sprite == null)
                        {
                            Debug.LogWarning($"[Validate Modes] Sci-Fi Birim Sprite Slotu Boş (Elle atanacak): unitId='{uv.unitId}' -> displayName='{uv.displayName}'");
                            warnings++;
                        }
                    }

                    for (int i = 0; i < scifi.theme.buildingVisuals.Count; i++)
                    {
                        BuildingVisual bv = scifi.theme.buildingVisuals[i];
                        if (bv != null && bv.sprite == null)
                        {
                            Debug.LogWarning($"[Validate Modes] Sci-Fi Bina Sprite Slotu Boş (Elle atanacak): buildingId='{bv.buildingId}' -> displayName='{bv.displayName}'");
                            warnings++;
                        }
                    }

                    for (int i = 0; i < scifi.theme.resourceNodeVisuals.Count; i++)
                    {
                        ResourceNodeVisual rv = scifi.theme.resourceNodeVisuals[i];
                        if (rv != null && rv.sprite == null)
                        {
                            Debug.LogWarning($"[Validate Modes] Sci-Fi Kaynak Düğümü Sprite Slotu Boş (Elle atanacak): resourceType='{rv.resourceType}'");
                            warnings++;
                        }
                    }

                    for (int i = 0; i < scifi.theme.tileMappings.Count; i++)
                    {
                        TileMappingEntry tm = scifi.theme.tileMappings[i];
                        if (tm != null && tm.sciFiTile == null)
                        {
                            Debug.LogWarning($"[Validate Modes] Sci-Fi Tile Eşleme Slotu Boş (Elle atanacak): '{tm.label}'");
                            warnings++;
                        }
                    }
                }
            }

            // Prefab kontrolleri
            for (int i = 0; i < UnitPrefabPaths.Length; i++)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(UnitPrefabPaths[i]);
                if (prefab == null) continue;
                if (prefab.GetComponent<ThemeApplier>() == null)
                {
                    Debug.LogError($"[Validate Modes] {UnitPrefabPaths[i]} üzerinde ThemeApplier eksik!");
                    issues++;
                }
                if (prefab.transform.Find("Visual") == null)
                {
                    Debug.LogError($"[Validate Modes] {UnitPrefabPaths[i]} üzerinde 'Visual' child objesi eksik!");
                    issues++;
                }
            }

            for (int i = 0; i < BuildingPrefabPaths.Length; i++)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuildingPrefabPaths[i]);
                if (prefab != null && prefab.GetComponent<ThemeApplier>() == null)
                {
                    Debug.LogError($"[Validate Modes] {BuildingPrefabPaths[i]} üzerinde ThemeApplier eksik!");
                    issues++;
                }
            }

            for (int i = 0; i < ResourceNodePrefabPaths.Length; i++)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ResourceNodePrefabPaths[i]);
                if (prefab != null && prefab.GetComponent<ThemeApplier>() == null)
                {
                    Debug.LogError($"[Validate Modes] {ResourceNodePrefabPaths[i]} üzerinde ThemeApplier eksik!");
                    issues++;
                }
            }

            GameObject roomItemPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RoomListItemPrefabPath);
            if (roomItemPrefab != null)
            {
                RoomListItem rli = roomItemPrefab.GetComponent<RoomListItem>();
                if (rli == null || roomItemPrefab.transform.Find("ModeText") == null)
                {
                    Debug.LogError("[Validate Modes] RoomListItem.prefab içinde ModeText bulunamadı!");
                    issues++;
                }
            }

            Debug.Log($"[Validate Modes] Doğrulama tamamlandı. Hata sayısı: {issues}, Bilgilendirici/Boş Sprite Uyarı sayısı: {warnings}");
        }

        private static void EnsureUnitAndBuildingIds()
        {
            (string path, string id)[] unitAssets =
            {
                ("Assets/Data/Units/WorkerData.asset", "worker"),
                ("Assets/Data/Units/SpearmanData.asset", "spearman"),
                ("Assets/Data/Units/ArcherData.asset", "archer"),
                ("Assets/Data/Units/CavalryData.asset", "cavalry")
            };

            for (int i = 0; i < unitAssets.Length; i++)
            {
                UnitData u = AssetDatabase.LoadAssetAtPath<UnitData>(unitAssets[i].path);
                if (u != null && u.id != unitAssets[i].id)
                {
                    u.id = unitAssets[i].id;
                    EditorUtility.SetDirty(u);
                }
            }

            (string path, string id)[] buildingAssets =
            {
                ("Assets/Data/Buildings/TownCenterData.asset", "towncenter"),
                ("Assets/Data/Buildings/HouseData.asset", "house"),
                ("Assets/Data/Buildings/BarracksData.asset", "barracks"),
                ("Assets/Data/Buildings/StableData.asset", "stable"),
                ("Assets/Resources/BuildingData/BlacksmithData.asset", "blacksmith"),
                ("Assets/Resources/BuildingData/MineData.asset", "mine"),
                (RTSDefenseTowerSetupTools.TowerDataPath, DefenseTowerRules.BuildingId),
                (RTSWallSetupTools.WallDataPath, WallRules.BuildingId)
            };

            for (int i = 0; i < buildingAssets.Length; i++)
            {
                BuildingData b = AssetDatabase.LoadAssetAtPath<BuildingData>(buildingAssets[i].path);
                if (b == null) continue;
                bool dirty = false;
                if (b.id != buildingAssets[i].id)
                {
                    b.id = buildingAssets[i].id;
                    dirty = true;
                }
                if (buildingAssets[i].id == "towncenter" && b.populationBonus < PlayerState.TownCenterPopulationCap)
                {
                    b.populationBonus = PlayerState.TownCenterPopulationCap;
                    dirty = true;
                }
                if (dirty)
                {
                    EditorUtility.SetDirty(b);
                }
            }

            if (File.Exists("Assets/Scenes/MedievelScene.unity"))
            {
                AssetDatabase.DeleteAsset("Assets/Scenes/MedievelScene.unity");
            }
        }

        private static ThemeData CreateOrUpdateThemeAsset(string assetPath, GameMode mode, bool populateMedievalSprites)
        {
            ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(assetPath);
            bool isNew = false;
            if (theme == null)
            {
                theme = ScriptableObject.CreateInstance<ThemeData>();
                isNew = true;
            }

            theme.mode = mode;
            theme.themeName = mode == GameMode.SciFi ? "Sci-Fi" : "Medieval";

            UnitData workerData = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/Data/Units/WorkerData.asset");
            UnitData spearmanData = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/Data/Units/SpearmanData.asset");
            UnitData archerData = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/Data/Units/ArcherData.asset");
            UnitData cavalryData = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/Data/Units/CavalryData.asset");

            BuildingData tcData = AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Data/Buildings/TownCenterData.asset");
            BuildingData houseData = AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Data/Buildings/HouseData.asset");
            BuildingData barracksData = AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Data/Buildings/BarracksData.asset");
            BuildingData stableData = AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Data/Buildings/StableData.asset");
            BuildingData blacksmithData = AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Resources/BuildingData/BlacksmithData.asset");

            Sprite woodSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Environment/scifiEnvironment_12.png")
                : LoadFirstSpriteAtPath("Assets/Art/Medieval/Environment/medievalEnvironment_04.png");
            Sprite foodSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Environment/scifiEnvironment_10.png")
                : LoadFirstSpriteAtPath("Assets/Art/Medieval/Environment/medievalEnvironment_20.png");
            Sprite goldSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Environment/scifiEnvironment_08.png")
                : LoadFirstSpriteAtPath("Assets/Art/Medieval/Environment/medievalEnvironment_12.png");

            Sprite workerBlue = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_02.png")
                : (workerData != null ? workerData.sprite : null);
            Sprite workerRed = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_14.png")
                : (workerData != null ? workerData.redTeamSprite : null);

            Sprite spearmanBlue = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_04.png")
                : (spearmanData != null ? spearmanData.sprite : null);
            Sprite spearmanRed = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_16.png")
                : (spearmanData != null ? spearmanData.redTeamSprite : null);

            Sprite archerBlue = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_03.png")
                : (archerData != null ? archerData.sprite : null);
            Sprite archerRed = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_15.png")
                : (archerData != null ? archerData.redTeamSprite : null);

            Sprite cavalryBlue = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_09.png")
                : (cavalryData != null ? cavalryData.sprite : null);
            Sprite cavalryRed = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Unit/scifiUnit_21.png")
                : (cavalryData != null ? cavalryData.redTeamSprite : null);

            Sprite tcSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Structure/scifiStructure_07.png")
                : (tcData != null ? tcData.sprite : null);
            Sprite houseSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Structure/scifiStructure_04.png")
                : (houseData != null ? houseData.sprite : null);
            Sprite barracksSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Structure/scifiStructure_01.png")
                : (barracksData != null ? barracksData.sprite : null);
            Sprite stableSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Structure/scifiStructure_03.png")
                : (stableData != null ? stableData.sprite : null);
            Sprite blacksmithSprite = mode == GameMode.SciFi
                ? LoadFirstSpriteAtPath("Assets/Art/Scifi/Structure/scifiStructure_08.png")
                : (blacksmithData != null ? blacksmithData.sprite : null);

            EnsureUnitVisualEntry(theme, "worker", UnitType.Worker,
                mode == GameMode.SciFi ? "Engineer" : "Worker",
                workerBlue,
                workerRed,
                FacingMode.FlipX, 0f);

            EnsureUnitVisualEntry(theme, "spearman", UnitType.Spearman,
                mode == GameMode.SciFi ? "Marine" : "Spearman",
                spearmanBlue,
                spearmanRed,
                FacingMode.FlipX, 0f);

            EnsureUnitVisualEntry(theme, "archer", UnitType.Archer,
                mode == GameMode.SciFi ? "Sniper" : "Archer",
                archerBlue,
                archerRed,
                FacingMode.FlipX, 0f);

            EnsureUnitVisualEntry(theme, "cavalry", UnitType.Cavalry,
                mode == GameMode.SciFi ? "Tank" : "Cavalry",
                cavalryBlue,
                cavalryRed,
                mode == GameMode.SciFi ? FacingMode.RotateToMovement : FacingMode.FlipX, 0f);

            EnsureBuildingVisualEntry(theme, "towncenter", BuildingType.TownCenter,
                mode == GameMode.SciFi ? "Command Center" : "Town Center",
                tcSprite);

            EnsureBuildingVisualEntry(theme, "house", BuildingType.House,
                mode == GameMode.SciFi ? "Habitat" : "House",
                houseSprite);

            EnsureBuildingVisualEntry(theme, "barracks", BuildingType.Barracks,
                mode == GameMode.SciFi ? "Armory" : "Barracks",
                barracksSprite);

            EnsureBuildingVisualEntry(theme, "stable", BuildingType.Stable,
                mode == GameMode.SciFi ? "Vehicle Bay" : "Stable",
                stableSprite);

            EnsureBuildingVisualEntry(theme, "blacksmith", BuildingType.Blacksmith,
                mode == GameMode.SciFi ? "Tech Lab" : "Blacksmith",
                blacksmithSprite);

            // Maden: Sci-Fi'da fabrika görünümlü yapı, Medieval'da taş + kütük çerçeve + siyah girişten oluşan ikon
            // (dünyadaki Medieval görünüm Assets/Prefabs/Buildings/MedievalMineVisual.prefab'dır, bkz. RTSMineSetupTools)
            EnsureBuildingVisualEntry(theme, "mine", BuildingType.Mine,
                mode == GameMode.SciFi ? RTSMineSetupTools.SciFiDisplayName : RTSMineSetupTools.MedievalDisplayName,
                LoadFirstSpriteAtPath(mode == GameMode.SciFi ? RTSMineSetupTools.SciFiMineSpritePath : RTSMineSetupTools.MedievalMineIconPath));

            // Savunma kulesi: Medieval taş kule + okçu ikonu, Sci-Fi platform + roket silahı ikonu
            // (dünyadaki görünüm Resources/Buildings/DefenseTower.prefab'dadır, bkz. RTSDefenseTowerSetupTools)
            EnsureBuildingVisualEntry(theme, DefenseTowerRules.BuildingId, BuildingType.DefenseTower,
                DefenseTowerRules.GetDefaultDisplayName(mode),
                LoadFirstSpriteAtPath(mode == GameMode.SciFi ? RTSDefenseTowerSetupTools.SciFiTowerIconPath : RTSDefenseTowerSetupTools.MedievalTowerIconPath));

            // Duvar: başlangıç malzemesinin dokusu (Medieval Wood, Sci-Fi Cement); kademe görselleri Wall.prefab'dadır (bkz. RTSWallSetupTools)
            EnsureBuildingVisualEntry(theme, WallRules.BuildingId, BuildingType.Wall, WallRules.DisplayNameDefault,
                LoadFirstSpriteAtPath(mode == GameMode.SciFi ? RTSWallSetupTools.SciFiTexturePaths[0] : RTSWallSetupTools.MedievalTexturePaths[0]));

            EnsureResourceVisualEntry(theme, ResourceType.Wood, "Wood", woodSprite);
            EnsureResourceVisualEntry(theme, ResourceType.Food, "Food", foodSprite);
            EnsureResourceVisualEntry(theme, ResourceType.Gold, "Gold", goldSprite);

            if (theme.woodNodeSprite == null && woodSprite != null) theme.woodNodeSprite = woodSprite;
            if (theme.foodNodeSprite == null && foodSprite != null) theme.foodNodeSprite = foodSprite;
            if (theme.goldNodeSprite == null && goldSprite != null) theme.goldNodeSprite = goldSprite;
            if (theme.woodHudIcon == null && woodSprite != null) theme.woodHudIcon = woodSprite;
            if (theme.foodHudIcon == null && foodSprite != null) theme.foodHudIcon = foodSprite;
            if (theme.goldHudIcon == null && goldSprite != null) theme.goldHudIcon = goldSprite;

            // Yangın felaketi görseli: her iki paletteki yangın tile'ı
            if (theme.fireTile == null)
            {
                theme.fireTile = AssetDatabase.LoadAssetAtPath<TileBase>(mode == GameMode.SciFi
                    ? "Assets/Art/Scifi/Environment/scifiEnvironment_21_0.asset"
                    : "Assets/Art/Medieval/Environment/medievalEnvironment_21_0.asset");
            }

            TileBase medGrass = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Art/Medieval/Tile/medievalTile_57_0.asset");
            TileBase sciFiFloor = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Art/Scifi/Tile/scifiTile_42_0.asset");
            TileBase medRock = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Art/Medieval/Environment/medievalEnvironment_07_0.asset");
            TileBase sciFiRock = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Art/Scifi/Environment/scifiEnvironment_03_0.asset");
            TileBase medWater = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Art/Medieval/Tile/medievalTile_27_0.asset");
            TileBase sciFiWater = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Art/Scifi/Tile/scifiTile_14_0.asset");

            if (theme.tileMappings == null)
            {
                theme.tileMappings = new List<TileMappingEntry>();
            }

            EnsureTileMappingEntry(theme, "Ground Tile (Grass -> Sci-Fi Mars Floor)", medGrass, sciFiFloor, isObstacle: false);
            EnsureTileMappingEntry(theme, "Obstacle Tile (Rock -> Sci-Fi Metallic Boulder)", medRock, sciFiRock, isObstacle: true);
            EnsureTileMappingEntry(theme, "Obstacle Tile (Water -> Sci-Fi Energy Liquid)", medWater, sciFiWater, isObstacle: true);

            if (isNew)
            {
                AssetDatabase.CreateAsset(theme, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(theme);
            }

            return theme;
        }

        private static void EnsureUnitVisualEntry(
            ThemeData theme,
            string unitId,
            UnitType unitType,
            string defaultDisplayName,
            Sprite defaultSprite,
            Sprite defaultRedSprite,
            FacingMode defaultFacingMode,
            float defaultAngleOffset)
        {
            if (theme.unitVisuals == null)
                theme.unitVisuals = new List<UnitVisual>();

            UnitVisual existing = null;
            for (int i = 0; i < theme.unitVisuals.Count; i++)
            {
                UnitVisual candidate = theme.unitVisuals[i];
                if (candidate != null && (string.Equals(candidate.unitId, unitId, StringComparison.OrdinalIgnoreCase) || candidate.unitType == unitType))
                {
                    existing = candidate;
                    break;
                }
            }

            if (existing == null)
            {
                existing = new UnitVisual
                {
                    unitId = unitId,
                    unitType = unitType,
                    displayName = defaultDisplayName,
                    sprite = defaultSprite,
                    redTeamSprite = defaultRedSprite,
                    hudPortrait = defaultSprite,
                    spriteScale = 1f,
                    facingMode = defaultFacingMode,
                    spriteForwardAngleOffset = defaultAngleOffset
                };
                theme.unitVisuals.Add(existing);
            }
            else
            {
                existing.unitId = unitId;
                existing.unitType = unitType;
                if (string.IsNullOrWhiteSpace(existing.displayName))
                    existing.displayName = defaultDisplayName;
                if (existing.sprite == null && defaultSprite != null)
                    existing.sprite = defaultSprite;
                if (existing.redTeamSprite == null && defaultRedSprite != null)
                    existing.redTeamSprite = defaultRedSprite;
                if (existing.hudPortrait == null && defaultSprite != null)
                    existing.hudPortrait = defaultSprite;
                if (existing.spriteScale <= 0.01f)
                    existing.spriteScale = 1f;
                if (unitId == "cavalry" && theme.mode == GameMode.SciFi)
                {
                    existing.displayName = "Tank";
                    existing.facingMode = FacingMode.RotateToMovement;
                }
            }
        }

        internal static void EnsureBuildingVisualEntry(
            ThemeData theme,
            string buildingId,
            BuildingType buildingType,
            string defaultDisplayName,
            Sprite defaultSprite)
        {
            if (theme.buildingVisuals == null)
                theme.buildingVisuals = new List<BuildingVisual>();

            BuildingVisual existing = null;
            for (int i = 0; i < theme.buildingVisuals.Count; i++)
            {
                BuildingVisual candidate = theme.buildingVisuals[i];
                if (candidate != null && (string.Equals(candidate.buildingId, buildingId, StringComparison.OrdinalIgnoreCase) || candidate.buildingType == buildingType))
                {
                    existing = candidate;
                    break;
                }
            }

            if (existing == null)
            {
                existing = new BuildingVisual
                {
                    buildingId = buildingId,
                    buildingType = buildingType,
                    displayName = defaultDisplayName,
                    sprite = defaultSprite,
                    hudIcon = defaultSprite,
                    spriteScale = 1f
                };
                theme.buildingVisuals.Add(existing);
            }
            else
            {
                existing.buildingId = buildingId;
                existing.buildingType = buildingType;
                if (string.IsNullOrWhiteSpace(existing.displayName))
                    existing.displayName = defaultDisplayName;
                if (existing.sprite == null && defaultSprite != null)
                    existing.sprite = defaultSprite;
                if (existing.hudIcon == null && defaultSprite != null)
                    existing.hudIcon = defaultSprite;
                if (existing.spriteScale <= 0.01f)
                    existing.spriteScale = 1f;
            }
        }

        private static void EnsureResourceVisualEntry(
            ThemeData theme,
            ResourceType resourceType,
            string defaultDisplayName,
            Sprite defaultSprite)
        {
            if (theme.resourceNodeVisuals == null)
                theme.resourceNodeVisuals = new List<ResourceNodeVisual>();

            ResourceNodeVisual existing = null;
            for (int i = 0; i < theme.resourceNodeVisuals.Count; i++)
            {
                ResourceNodeVisual candidate = theme.resourceNodeVisuals[i];
                if (candidate != null && candidate.resourceType == resourceType)
                {
                    existing = candidate;
                    break;
                }
            }

            if (existing == null)
            {
                existing = new ResourceNodeVisual
                {
                    resourceType = resourceType,
                    displayName = defaultDisplayName,
                    sprite = defaultSprite,
                    spriteScale = 1f
                };
                theme.resourceNodeVisuals.Add(existing);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(existing.displayName))
                    existing.displayName = defaultDisplayName;
                if (existing.sprite == null && defaultSprite != null)
                    existing.sprite = defaultSprite;
                if (existing.spriteScale <= 0.01f)
                    existing.spriteScale = 1f;
            }
        }

        private static void EnsureTileMappingEntry(
            ThemeData theme,
            string label,
            TileBase defaultMedievalTile,
            TileBase defaultSciFiTile,
            bool isObstacle)
        {
            if (theme.tileMappings == null)
                theme.tileMappings = new List<TileMappingEntry>();

            TileMappingEntry existing = null;
            for (int i = 0; i < theme.tileMappings.Count; i++)
            {
                TileMappingEntry candidate = theme.tileMappings[i];
                if (candidate == null) continue;
                if ((defaultMedievalTile != null && candidate.medievalTile == defaultMedievalTile) ||
                    string.Equals(candidate.label, label, StringComparison.OrdinalIgnoreCase) ||
                    (candidate.medievalTile == null && candidate.isObstacleTile == isObstacle && i < 2))
                {
                    existing = candidate;
                    break;
                }
            }

            if (existing == null)
            {
                theme.tileMappings.Add(new TileMappingEntry
                {
                    label = label,
                    medievalTile = defaultMedievalTile,
                    sciFiTile = defaultSciFiTile,
                    isObstacleTile = isObstacle
                });
            }
            else
            {
                existing.label = label;
                existing.isObstacleTile = isObstacle;
                if (existing.medievalTile == null && defaultMedievalTile != null)
                    existing.medievalTile = defaultMedievalTile;
                if (existing.sciFiTile == null && defaultSciFiTile != null)
                    existing.sciFiTile = defaultSciFiTile;
            }
        }

        private static GameModeData CreateOrUpdateModeAsset(string assetPath, GameMode mode, ThemeData theme)
        {
            GameModeData modeData = AssetDatabase.LoadAssetAtPath<GameModeData>(assetPath);
            bool isNew = false;
            if (modeData == null)
            {
                modeData = ScriptableObject.CreateInstance<GameModeData>();
                modeData.ApplyDefaultsForMode(mode);
                isNew = true;
            }

            modeData.mode = mode;
            if (string.IsNullOrWhiteSpace(modeData.displayName))
            {
                modeData.displayName = mode == GameMode.SciFi ? "Sci-Fi" : "Medieval";
            }
            if (modeData.spawnIntervalSeconds <= 0f)
            {
                modeData.ApplyDefaultsForMode(mode);
            }
            if (modeData.theme == null && theme != null)
            {
                modeData.theme = theme;
            }

            if (isNew)
            {
                AssetDatabase.CreateAsset(modeData, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(modeData);
            }

            return modeData;
        }

        private static void SetupUnitPrefabVisuals(string prefabPath)
        {
            if (!File.Exists(prefabPath))
                return;

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
                return;

            try
            {
                Unit unit = root.GetComponent<Unit>();
                UnitMovement movement = root.GetComponent<UnitMovement>();

                Transform visualTr = root.transform.Find("Visual");
                if (visualTr == null)
                {
                    GameObject visualGo = new GameObject("Visual");
                    visualGo.transform.SetParent(root.transform, false);
                    visualGo.transform.SetAsFirstSibling();
                    visualGo.transform.localPosition = Vector3.zero;
                    visualGo.transform.localRotation = Quaternion.identity;
                    visualGo.transform.localScale = Vector3.one;
                    visualTr = visualGo.transform;
                }

                SpriteRenderer visualSr = visualTr.GetComponent<SpriteRenderer>();
                if (visualSr == null)
                {
                    visualSr = visualTr.gameObject.AddComponent<SpriteRenderer>();
                }

                SpriteRenderer rootSr = root.GetComponent<SpriteRenderer>();
                if (rootSr != null)
                {
                    visualSr.sprite = rootSr.sprite;
                    visualSr.color = rootSr.color;
                    visualSr.flipX = rootSr.flipX;
                    visualSr.flipY = rootSr.flipY;
                    visualSr.sortingLayerID = rootSr.sortingLayerID;
                    visualSr.sortingOrder = rootSr.sortingOrder;
                    visualSr.sharedMaterial = rootSr.sharedMaterial;
                    visualSr.drawMode = rootSr.drawMode;
                    visualSr.size = rootSr.size;
                    UnityEngine.Object.DestroyImmediate(rootSr, true);
                }

                Transform markerTr = root.transform.Find("TeamColorMarker");
                SpriteRenderer markerSr = markerTr != null ? markerTr.GetComponent<SpriteRenderer>() : null;
                Transform ringTr = root.transform.Find("SelectionRing");
                GameObject ringGo = ringTr != null ? ringTr.gameObject : null;
                HealthBarView hb = root.GetComponentInChildren<HealthBarView>(true);

                if (unit != null)
                {
                    unit.SetupPrefabReferences(unit.Data, visualSr, markerSr, ringGo, hb, visualTr);
                }

                if (movement != null)
                {
                    movement.ConfigureFacing(FacingMode.FlipX, 0f, visualTr);
                }

                ThemeApplier applier = root.GetComponent<ThemeApplier>();
                if (applier == null)
                {
                    applier = root.AddComponent<ThemeApplier>();
                }
                string unitId = unit != null && unit.Data != null ? unit.Data.Id : root.name.ToLowerInvariant();
                applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Unit, unitId, visualTr, visualSr);

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void SetupBuildingPrefabVisuals(string prefabPath)
        {
            if (!File.Exists(prefabPath))
                return;

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
                return;

            try
            {
                Building building = root.GetComponent<Building>();
                SpriteRenderer sr = root.GetComponent<SpriteRenderer>();

                ThemeApplier applier = root.GetComponent<ThemeApplier>();
                if (applier == null)
                {
                    applier = root.AddComponent<ThemeApplier>();
                }

                string buildingId = building != null && building.Data != null ? building.Data.Id : root.name.ToLowerInvariant();
                applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Building, buildingId, root.transform, sr);

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void SetupResourceNodePrefabVisuals(string prefabPath)
        {
            if (!File.Exists(prefabPath))
                return;

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
                return;

            try
            {
                ResourceNode node = root.GetComponent<ResourceNode>();
                SpriteRenderer sr = root.GetComponent<SpriteRenderer>();

                ThemeApplier applier = root.GetComponent<ThemeApplier>();
                if (applier == null)
                {
                    applier = root.AddComponent<ThemeApplier>();
                }

                string resId = node != null ? node.ResourceType.ToString().ToLowerInvariant() : root.name.ToLowerInvariant();
                applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.ResourceNode, resId, root.transform, sr);

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void SetupGameSceneModeController()
        {
            if (!File.Exists(GameScenePath))
                return;

            Scene scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Single);
            GameModeController controller = UnityEngine.Object.FindAnyObjectByType<GameModeController>();
            if (controller == null)
            {
                GameBootstrap bootstrap = UnityEngine.Object.FindAnyObjectByType<GameBootstrap>();
                if (bootstrap != null)
                {
                    controller = bootstrap.gameObject.AddComponent<GameModeController>();
                }
                else
                {
                    GameObject go = new GameObject("GameModeController");
                    controller = go.AddComponent<GameModeController>();
                }
            }

            Tilemap groundTm = null;
            Tilemap obstaclesTm = null;
            Tilemap[] tilemaps = UnityEngine.Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Include);
            for (int i = 0; i < tilemaps.Length; i++)
            {
                if (tilemaps[i].name == "Ground") groundTm = tilemaps[i];
                else if (tilemaps[i].name == "Obstacles") obstaclesTm = tilemaps[i];
            }

            if (obstaclesTm != null)
            {
                bool obstaclesCleared = false;
                for (int x = 28; x <= 35; x++)
                {
                    for (int y = 31; y <= 32; y++)
                    {
                        Vector3Int pos = new Vector3Int(x, y, 0);
                        if (obstaclesTm.HasTile(pos))
                        {
                            obstaclesTm.SetTile(pos, null);
                            obstaclesCleared = true;
                        }
                    }
                }
                if (obstaclesCleared)
                {
                    obstaclesTm.CompressBounds();
                    EditorUtility.SetDirty(obstaclesTm);
                }
            }

            SerializedObject so = new SerializedObject(controller);
            SerializedProperty groundProp = so.FindProperty("groundTilemap");
            SerializedProperty obsProp = so.FindProperty("obstaclesTilemap");
            if (groundProp != null && groundTm != null) groundProp.objectReferenceValue = groundTm;
            if (obsProp != null && obstaclesTm != null) obsProp.objectReferenceValue = obstaclesTm;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static void SetupRoomListItemPrefabModeText()
        {
            if (!File.Exists(RoomListItemPrefabPath))
                return;

            GameObject root = PrefabUtility.LoadPrefabContents(RoomListItemPrefabPath);
            if (root == null)
                return;

            try
            {
                Transform roomNameTr = root.transform.Find("RoomNameText");
                Transform playerCountTr = root.transform.Find("PlayerCountText");
                Transform joinBtnTr = root.transform.Find("JoinButton");

                Transform modeTextTr = root.transform.Find("ModeText");
                if (modeTextTr == null)
                {
                    GameObject modeGo = new GameObject("ModeText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    modeGo.transform.SetParent(root.transform, false);
                    modeGo.transform.SetSiblingIndex(1);
                    modeTextTr = modeGo.transform;
                }

                // Hizalama: RoomNameText (0..0.44), ModeText (0.44..0.64), PlayerCountText (0.64..0.78), JoinButton sağda sabit
                if (roomNameTr != null)
                {
                    RectTransform rt = roomNameTr.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = new Vector2(0f, 0f);
                        rt.anchorMax = new Vector2(0.44f, 1f);
                        rt.offsetMin = new Vector2(20f, 6f);
                        rt.offsetMax = new Vector2(-6f, -6f);
                    }
                }

                RectTransform modeRt = modeTextTr.GetComponent<RectTransform>();
                if (modeRt != null)
                {
                    modeRt.anchorMin = new Vector2(0.44f, 0f);
                    modeRt.anchorMax = new Vector2(0.64f, 1f);
                    modeRt.offsetMin = new Vector2(4f, 6f);
                    modeRt.offsetMax = new Vector2(-4f, -6f);
                }

                TextMeshProUGUI modeTmp = modeTextTr.GetComponent<TextMeshProUGUI>();
                if (modeTmp != null)
                {
                    if (roomNameTr != null)
                    {
                        TMP_Text sourceTmp = roomNameTr.GetComponent<TMP_Text>();
                        if (sourceTmp != null && sourceTmp.font != null)
                        {
                            modeTmp.font = sourceTmp.font;
                        }
                    }
                    modeTmp.text = "Medieval";
                    modeTmp.fontSize = 18f;
                    modeTmp.alignment = TextAlignmentOptions.Center;
                    modeTmp.color = new Color(0.55f, 0.85f, 1f, 1f);
                    modeTmp.raycastTarget = false;
                }

                if (playerCountTr != null)
                {
                    RectTransform rt = playerCountTr.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = new Vector2(0.64f, 0f);
                        rt.anchorMax = new Vector2(0.78f, 1f);
                        rt.offsetMin = new Vector2(4f, 6f);
                        rt.offsetMax = new Vector2(-4f, -6f);
                    }
                }

                RoomListItem item = root.GetComponent<RoomListItem>();
                if (item != null)
                {
                    item.ConfigureReferences(
                        roomNameTr != null ? roomNameTr.GetComponent<TMP_Text>() : null,
                        modeTmp,
                        playerCountTr != null ? playerCountTr.GetComponent<TMP_Text>() : null,
                        joinBtnTr != null ? joinBtnTr.GetComponent<Button>() : null);
                }

                PrefabUtility.SaveAsPrefabAsset(root, RoomListItemPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void SetupMainMenuSceneModeUI()
        {
            if (!File.Exists(MainMenuScenePath))
                return;

            Scene scene = EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
            LobbyManager lobbyManager = UnityEngine.Object.FindAnyObjectByType<LobbyManager>();
            if (lobbyManager == null)
            {
                Debug.LogWarning("[RTSModeSetupTools] MainMenu sahnesinde LobbyManager bulunamadı!");
                return;
            }

            SerializedObject lmSo = new SerializedObject(lobbyManager);
            GameObject lobbyPanel = lmSo.FindProperty("lobbyPanel")?.objectReferenceValue as GameObject;
            GameObject roomPanel = lmSo.FindProperty("roomPanel")?.objectReferenceValue as GameObject;

            TMP_Dropdown modeDropdown = null;
            if (lobbyPanel != null)
            {
                Transform createGroup = lobbyPanel.transform.Find("CreateRoomGroup");
                if (createGroup != null)
                {
                    // RoomNameInput, ModeDropdown, CreateButton yan yana sığacak şekilde hizala (toplam genişlik 760)
                    Transform roomNameInputTr = createGroup.Find("RoomNameInput");
                    Transform createBtnTr = createGroup.Find("CreateButton");

                    if (roomNameInputTr != null)
                    {
                        RectTransform rt = roomNameInputTr.GetComponent<RectTransform>();
                        if (rt != null) rt.sizeDelta = new Vector2(340f, 56f);
                    }

                    Transform dropdownTr = createGroup.Find("ModeDropdown");
                    if (dropdownTr == null)
                    {
                        GameObject ddGo = CreateTMPDropdownObject("ModeDropdown", createGroup);
                        dropdownTr = ddGo.transform;
                    }

                    if (createBtnTr != null)
                    {
                        dropdownTr.SetSiblingIndex(createBtnTr.GetSiblingIndex());
                        RectTransform rt = createBtnTr.GetComponent<RectTransform>();
                        if (rt != null) rt.sizeDelta = new Vector2(180f, 56f);
                    }

                    modeDropdown = dropdownTr.GetComponent<TMP_Dropdown>();
                }
            }

            TMP_Text roomModeText = null;
            if (roomPanel != null)
            {
                Transform roomModeTr = roomPanel.transform.Find("RoomModeText");
                if (roomModeTr == null)
                {
                    // MainMenuStyler metni "ModeBadge" rozetinin içine taşır; derin aranmazsa her çalıştırmada kopya oluşurdu
                    foreach (Transform t in roomPanel.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name == "RoomModeText") { roomModeTr = t; break; }
                    }
                }

                // Rozetin içindeki (stillendirilmiş) metnin yerleşimi ve stili korunur
                bool alreadyStyled = roomModeTr != null && roomModeTr.parent != roomPanel.transform;

                if (roomModeTr == null)
                {
                    GameObject rmGo = new GameObject("RoomModeText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    rmGo.transform.SetParent(roomPanel.transform, false);
                    roomModeTr = rmGo.transform;
                }

                RectTransform rt = roomModeTr.GetComponent<RectTransform>();
                if (alreadyStyled)
                {
                    roomModeText = roomModeTr.GetComponent<TMP_Text>();
                    rt = null;
                }
                if (rt != null)
                {
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = new Vector2(0f, 200f);
                    rt.sizeDelta = new Vector2(500f, 40f);
                }

                TextMeshProUGUI tmp = alreadyStyled ? null : roomModeTr.GetComponent<TextMeshProUGUI>();
                if (tmp != null)
                {
                    Transform roomNameTr = roomPanel.transform.Find("RoomNameText");
                    if (roomNameTr != null)
                    {
                        TMP_Text refTmp = roomNameTr.GetComponent<TMP_Text>();
                        if (refTmp != null && refTmp.font != null) tmp.font = refTmp.font;
                    }
                    tmp.text = "Mode: Medieval";
                    tmp.fontSize = 24f;
                    tmp.alignment = TextAlignmentOptions.Center;
                    tmp.color = new Color(0.55f, 0.85f, 1f, 1f);
                    tmp.raycastTarget = false;
                    roomModeText = tmp;
                }
            }

            lobbyManager.ConfigureModeReferences(modeDropdown, roomModeText);
            EditorUtility.SetDirty(lobbyManager);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static GameObject CreateTMPDropdownObject(string name, Transform parent)
        {
            TMP_DefaultControls.Resources resources = new TMP_DefaultControls.Resources();
            GameObject ddGo = TMP_DefaultControls.CreateDropdown(resources);
            ddGo.name = name;
            ddGo.transform.SetParent(parent, false);

            RectTransform rt = ddGo.GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.sizeDelta = new Vector2(210f, 56f);
            }

            Image bg = ddGo.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = new Color(0.16f, 0.21f, 0.30f, 1f);
            }

            TMP_Dropdown dropdown = ddGo.GetComponent<TMP_Dropdown>();
            if (dropdown != null)
            {
                if (dropdown.captionText != null)
                {
                    dropdown.captionText.fontSize = 20f;
                    dropdown.captionText.color = Color.white;
                    dropdown.captionText.alignment = TextAlignmentOptions.Center;
                }
                if (dropdown.itemText != null)
                {
                    dropdown.itemText.fontSize = 18f;
                    dropdown.itemText.color = Color.white;
                }

                dropdown.ClearOptions();
                dropdown.AddOptions(new List<string> { "Medieval", "Sci-Fi" });
                dropdown.value = 0;
                dropdown.RefreshShownValue();
            }

            return ddGo;
        }

        internal static Sprite LoadFirstSpriteAtPath(string assetPath)
        {
            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] is Sprite s)
                        return s;
                }
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
                return;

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
