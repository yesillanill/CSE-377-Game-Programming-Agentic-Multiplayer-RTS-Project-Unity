#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using Photon.Pun;
using RTS.Buildings;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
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
    public static class RTSAutoSetupHook
    {
        static RTSAutoSetupHook()
        {
            EditorApplication.delayCall += CheckAndAutoRun;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                CheckAndAutoRun();
            }
        }

        public static void CheckAndAutoRun()
        {
            if (EditorApplication.isPlaying) return;

            bool missingUnits = !File.Exists("Assets/Resources/Units/Worker.prefab");
            bool missingData = !File.Exists("Assets/Data/Units/WorkerData.asset");
            bool missingNodes = !File.Exists("Assets/Prefabs/ResourceNodes/WoodNode.prefab");

            bool needsMedievalUpgrade = false;
            UnitData workerData = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/Data/Units/WorkerData.asset");
            if (workerData != null)
            {
                string spritePath = workerData.sprite != null ? AssetDatabase.GetAssetPath(workerData.sprite) : "";
                if (string.IsNullOrEmpty(spritePath) || spritePath.Contains("Placeholders") || workerData.redTeamSprite == null)
                {
                    needsMedievalUpgrade = true;
                }
            }

            if (missingUnits || missingData || missingNodes || needsMedievalUpgrade)
            {
                Debug.Log("[RTSAutoSetupHook] Medieval RTS asset/prefab kurulumu ve güncellemesi çalıştırılıyor...");
                RTSSetupTools.RunAllSetup();
            }
        }
    }

    /// <summary>
    /// Unity Editor içinden tek tıkla Layer/SortingLayer, ScriptableObject veri asset'leri,
    /// Placeholder Sprite'lar, Birim/Bina/Kaynak Prefab'ları ve Game sahnesi kurulumunu
    /// idempotent (tekrar çalıştırıldığında çift obje üretmeyen) şekilde yapan araç sınıfı (FAZ 0).
    /// </summary>
    public static class RTSSetupTools
    {
        private const string PlaceholderDir = "Assets/Art/Placeholders";
        private const string DataUnitsDir = "Assets/Data/Units";
        private const string DataBuildingsDir = "Assets/Data/Buildings";
        // Sahne kataloğunda olmasa da ResourceManager tarafından Resources üzerinden bulunur
        private const string ResourcesBuildingDataDir = "Assets/Resources/BuildingData";
        private const string DataTechsDir = "Assets/Data/Techs";
        private const string PrefabUnitsDir = "Assets/Resources/Units";
        private const string PrefabBuildingsDir = "Assets/Resources/Buildings";
        private const string PrefabResourceNodesDir = "Assets/Prefabs/ResourceNodes";
        private const string PrefabUIDir = "Assets/Prefabs/UI";

        [MenuItem("Tools/RTS/Run All Setup", priority = 0)]
        public static void RunAllSetup()
        {
            SetupLayers();
            CreateDataAssets();
            CreatePrefabs();
            SetupMainMenuSettingsUI();
            SetupGameScene();
            RTSModeSetupTools.RunAllModeSetup();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[RTSSetupTools] === TÜM RTS KURULUM ADIMLARI BAŞARIYLA TAMAMLANDI! ===");
        }

        // =====================================================================
        // 1. SETUP LAYERS & SORTING LAYERS & GRAPHICS SETTINGS
        // =====================================================================
        [MenuItem("Tools/RTS/Setup Layers", priority = 10)]
        public static void SetupLayers()
        {
            Object[] tagManagerAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (tagManagerAssets == null || tagManagerAssets.Length == 0)
            {
                Debug.LogError("[RTSSetupTools] ProjectSettings/TagManager.asset yüklenemedi!");
                return;
            }

            SerializedObject tagManager = new SerializedObject(tagManagerAssets[0]);

            // 1. Fizik Layer'ları: Unit, Building, Resource
            SerializedProperty layersProp = tagManager.FindProperty("layers");
            EnsureLayerExists(layersProp, "Unit", 6);
            EnsureLayerExists(layersProp, "Building", 7);
            EnsureLayerExists(layersProp, "Resource", 8);

            // 2. Sorting Layer'lar: Ground, Obstacles, Resources, Buildings, Units, FogOfWar, UI-World
            SerializedProperty sortingLayersProp = tagManager.FindProperty("m_SortingLayers");
            string[] requiredSortingLayers = new string[]
            {
                "Ground",
                "Obstacles",
                "Resources",
                "Buildings",
                "Units",
                "FogOfWar",
                "UI-World"
            };

            for (int i = 0; i < requiredSortingLayers.Length; i++)
            {
                EnsureSortingLayerExists(sortingLayersProp, requiredSortingLayers[i]);
            }

            tagManager.ApplyModifiedProperties();

            // 3. ProjectSettings/GraphicsSettings -> Transparency Sort Mode = CustomAxis (0,1,0)
            Object[] graphicsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAssets != null && graphicsAssets.Length > 0)
            {
                SerializedObject graphicsSettings = new SerializedObject(graphicsAssets[0]);
                SerializedProperty sortModeProp = graphicsSettings.FindProperty("m_TransparencySortMode");
                SerializedProperty sortAxisProp = graphicsSettings.FindProperty("m_TransparencySortAxis");

                if (sortModeProp != null)
                    sortModeProp.intValue = (int)TransparencySortMode.CustomAxis;
                if (sortAxisProp != null)
                    sortAxisProp.vector3Value = new Vector3(0f, 1f, 0f);

                graphicsSettings.ApplyModifiedProperties();
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[RTSSetupTools] Setup Layers tamamlandı (Unit, Building, Resource layers + 7 Sorting Layer + CustomAxis 0,1,0).");
        }

        private static void EnsureLayerExists(SerializedProperty layersProp, string layerName, int preferredIndex)
        {
            if (layersProp == null) return;

            for (int i = 0; i < layersProp.arraySize; i++)
            {
                SerializedProperty sp = layersProp.GetArrayElementAtIndex(i);
                if (sp != null && sp.stringValue == layerName)
                    return;
            }

            if (preferredIndex >= 6 && preferredIndex < layersProp.arraySize)
            {
                SerializedProperty pref = layersProp.GetArrayElementAtIndex(preferredIndex);
                if (pref != null && string.IsNullOrEmpty(pref.stringValue))
                {
                    pref.stringValue = layerName;
                    return;
                }
            }

            for (int i = 6; i < layersProp.arraySize; i++)
            {
                SerializedProperty sp = layersProp.GetArrayElementAtIndex(i);
                if (sp != null && string.IsNullOrEmpty(sp.stringValue))
                {
                    sp.stringValue = layerName;
                    return;
                }
            }
        }

        private static void EnsureSortingLayerExists(SerializedProperty sortingLayersProp, string sortingLayerName)
        {
            if (sortingLayersProp == null) return;

            for (int i = 0; i < sortingLayersProp.arraySize; i++)
            {
                SerializedProperty entry = sortingLayersProp.GetArrayElementAtIndex(i);
                SerializedProperty nameProp = entry.FindPropertyRelative("name");
                if (nameProp != null && nameProp.stringValue == sortingLayerName)
                {
                    if (sortingLayerName != "Default")
                    {
                        SerializedProperty uidProp = entry.FindPropertyRelative("uniqueID");
                        if (uidProp != null && uidProp.intValue == 0)
                        {
                            uidProp.intValue = Animator.StringToHash(sortingLayerName);
                        }
                    }
                    return;
                }
            }

            int newIndex = sortingLayersProp.arraySize;
            sortingLayersProp.InsertArrayElementAtIndex(newIndex);
            SerializedProperty newEntry = sortingLayersProp.GetArrayElementAtIndex(newIndex);
            SerializedProperty newName = newEntry.FindPropertyRelative("name");
            SerializedProperty newUniqueId = newEntry.FindPropertyRelative("uniqueID");
            SerializedProperty newLocked = newEntry.FindPropertyRelative("locked");

            if (newName != null) newName.stringValue = sortingLayerName;
            if (newUniqueId != null) newUniqueId.intValue = Animator.StringToHash(sortingLayerName);
            if (newLocked != null) newLocked.boolValue = false;
        }

        // =====================================================================
        // 2. CREATE DATA ASSETS & MEDIEVAL SPRITES
        // =====================================================================
        [MenuItem("Tools/RTS/Create Data Assets", priority = 20)]
        public static void CreateDataAssets()
        {
            EnsureDirectory(PlaceholderDir);
            EnsureDirectory(DataUnitsDir);
            EnsureDirectory(DataBuildingsDir);
            EnsureDirectory(DataTechsDir);

            // Seçim halkası ve can barı için yardımcı sprite'lar
            GetOrCreateRingSprite("SelectionRing.png", 64, 64, new Color(0.2f, 1f, 0.35f, 0.95f));
            Sprite fallbackSquare = GetOrCreatePlaceholderSprite("WhiteSquare.png", 16, 16, Color.white, isCircle: false, pivotBottom: false, pixelsPerUnit: 16f);

            // Projede hazır bulunan gerçek Medieval birim sprite'ları (Mavi Takım = P1, Kırmızı Takım = P2)
            Sprite workerSpriteBlue = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_24.png", fallbackSquare);
            Sprite workerSpriteRed = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_06.png", workerSpriteBlue);

            Sprite spearmanSpriteBlue = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_02.png", fallbackSquare);
            Sprite spearmanSpriteRed = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_08.png", spearmanSpriteBlue);

            Sprite archerSpriteBlue = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_01.png", fallbackSquare);
            Sprite archerSpriteRed = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_07.png", archerSpriteBlue);

            Sprite cavalrySpriteBlue = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_04.png", fallbackSquare);
            Sprite cavalrySpriteRed = LoadMedievalSprite("Assets/Art/Medieval/Unit/medievalUnit_10.png", cavalrySpriteBlue);

            // Projede hazır bulunan gerçek Medieval bina sprite'ları (Assets/Art/Medieval/Structure)
            Sprite tcSprite = LoadMedievalSprite("Assets/Art/Medieval/Structure/medievalStructure_06.png", fallbackSquare);
            Sprite houseSprite = LoadMedievalSprite("Assets/Art/Medieval/Structure/medievalStructure_18.png", fallbackSquare);
            Sprite barracksSprite = LoadMedievalSprite("Assets/Art/Medieval/Structure/medievalStructure_05.png", fallbackSquare);
            Sprite stableSprite = LoadMedievalSprite("Assets/Art/Medieval/Structure/medievalStructure_21.png", fallbackSquare);
            Sprite blacksmithSprite = LoadMedievalSprite("Assets/Art/Medieval/Structure/medievalStructure_20.png", fallbackSquare);

            // Teknoloji ikonu

            // BİRİM TABLOSU (UnitData)
            CreateOrLoadUnitData("WorkerData.asset", data =>
            {
                data.unitType = UnitType.Worker;
                data.unitName = "Worker";
                data.sprite = workerSpriteBlue;
                data.redTeamSprite = workerSpriteRed;
                data.resourcePrefabPath = "Units/Worker";
                data.woodCost = 0;
                data.foodCost = 50;
                data.goldCost = 0;
                data.populationCost = 1;
                data.trainingTime = 4f;
                data.trainedAt = BuildingType.TownCenter;
                data.maxHealth = 40;
                data.attackDamage = 3;
                data.moveSpeed = 2.5f;
                data.attackRange = 1.0f;
                data.attackCooldown = 1.0f;
                data.visionRadius = 5;
                data.hasCounterBonus = false;
                data.strongAgainst = UnitType.None;
                data.counterMultiplier = 1.0f;
                data.isInfantry = false;
                data.canGatherAndBuild = true;
                data.gatherCapacity = 10;
                data.gatherAmountPerTick = 2;
                data.gatherCapacity = 30;
                data.gatherAmountPerTick = 10;
                data.gatherTickInterval = 0.8f;
            });

            CreateOrLoadUnitData("SpearmanData.asset", data =>
            {
                data.unitType = UnitType.Spearman;
                data.unitName = "Spearman";
                data.sprite = spearmanSpriteBlue;
                data.redTeamSprite = spearmanSpriteRed;
                data.resourcePrefabPath = "Units/Spearman";
                data.woodCost = 0;
                data.foodCost = 60;
                data.goldCost = 20;
                data.populationCost = 1;
                data.trainingTime = 5f;
                data.trainedAt = BuildingType.Barracks;
                data.maxHealth = 80;
                data.attackDamage = 8;
                data.moveSpeed = 2.5f;
                data.attackRange = 1.2f;
                data.attackCooldown = 1.0f;
                data.visionRadius = 7;
                data.hasCounterBonus = true;
                data.strongAgainst = UnitType.Cavalry;
                data.counterMultiplier = 2.0f;
                data.isInfantry = true;
                data.canGatherAndBuild = false;
            });

            CreateOrLoadUnitData("ArcherData.asset", data =>
            {
                data.unitType = UnitType.Archer;
                data.unitName = "Archer";
                data.sprite = archerSpriteBlue;
                data.redTeamSprite = archerSpriteRed;
                data.resourcePrefabPath = "Units/Archer";
                data.woodCost = 30;
                data.foodCost = 40;
                data.goldCost = 0;
                data.populationCost = 1;
                data.trainingTime = 5f;
                data.trainedAt = BuildingType.Barracks;
                data.maxHealth = 50;
                data.attackDamage = 9;
                data.moveSpeed = 2.5f;
                data.attackRange = 5.0f;
                data.attackCooldown = 1.1f;
                data.visionRadius = 7;
                data.hasCounterBonus = true;
                data.strongAgainst = UnitType.Spearman;
                data.counterMultiplier = 2.0f;
                data.isInfantry = true;
                data.canGatherAndBuild = false;
            });

            CreateOrLoadUnitData("CavalryData.asset", data =>
            {
                data.unitType = UnitType.Cavalry;
                data.unitName = "Cavalry";
                data.sprite = cavalrySpriteBlue;
                data.redTeamSprite = cavalrySpriteRed;
                data.resourcePrefabPath = "Units/Cavalry";
                data.woodCost = 0;
                data.foodCost = 80;
                data.goldCost = 40;
                data.populationCost = 1;
                data.trainingTime = 6f;
                data.trainedAt = BuildingType.Stable;
                data.maxHealth = 100;
                data.attackDamage = 12;
                data.moveSpeed = 4.5f;
                data.attackRange = 1.2f;
                data.attackCooldown = 1.0f;
                data.visionRadius = 7;
                data.hasCounterBonus = true;
                data.strongAgainst = UnitType.Archer;
                data.counterMultiplier = 2.0f;
                data.isInfantry = false;
                data.canGatherAndBuild = false;
            });

            // BİNA TABLOSU (BuildingData)
            CreateOrLoadBuildingData("TownCenterData.asset", data =>
            {
                data.buildingType = BuildingType.TownCenter;
                data.buildingName = "Town Center";
                data.sprite = tcSprite;
                data.resourcePrefabPath = "Buildings/TownCenter";
                data.woodCost = 0;
                data.foodCost = 0;
                data.goldCost = 0;
                data.constructionTime = 15f;
                data.footprint = new Vector2Int(3, 3);
                data.maxHealth = 800;
                data.populationBonus = PlayerState.TownCenterPopulationCap;
                data.visionRadius = 8;
                data.isResourceDropOff = true;
                data.trainableUnits = new UnitType[] { UnitType.Worker };
                data.researchableTechs = new TechType[0]; // Silah/zırh yükseltmeleri UpgradeCatalog'dan gelir
            });

            CreateOrLoadBuildingData("HouseData.asset", data =>
            {
                data.buildingType = BuildingType.House;
                data.buildingName = "House";
                data.sprite = houseSprite;
                data.resourcePrefabPath = "Buildings/House";
                data.woodCost = 30;
                data.foodCost = 0;
                data.goldCost = 0;
                data.constructionTime = 8f;
                data.footprint = new Vector2Int(2, 2);
                data.maxHealth = 150;
                data.populationBonus = 5;
                data.visionRadius = 6;
                data.isResourceDropOff = false;
                data.trainableUnits = new UnitType[0];
                data.researchableTechs = new TechType[0];
            });

            CreateOrLoadBuildingData("BarracksData.asset", data =>
            {
                data.buildingType = BuildingType.Barracks;
                data.buildingName = "Barracks";
                data.sprite = barracksSprite;
                data.resourcePrefabPath = "Buildings/Barracks";
                data.woodCost = 100;
                data.foodCost = 0;
                data.goldCost = 0;
                data.constructionTime = 12f;
                data.footprint = new Vector2Int(3, 3);
                data.maxHealth = 400;
                data.populationBonus = 0;
                data.visionRadius = 7;
                data.isResourceDropOff = false;
                data.trainableUnits = new UnitType[] { UnitType.Spearman, UnitType.Archer };
                data.researchableTechs = new TechType[0]; // Silah/zırh yükseltmeleri UpgradeCatalog'dan gelir
            });

            CreateOrLoadBuildingData("StableData.asset", data =>
            {
                data.buildingType = BuildingType.Stable;
                data.buildingName = "Stable";
                data.sprite = stableSprite;
                data.resourcePrefabPath = "Buildings/Stable";
                data.woodCost = 120;
                data.foodCost = 0;
                data.goldCost = 20;
                data.constructionTime = 14f;
                data.footprint = new Vector2Int(3, 3);
                data.maxHealth = 450;
                data.populationBonus = 0;
                data.visionRadius = 7;
                data.isResourceDropOff = false;
                data.trainableUnits = new UnitType[] { UnitType.Cavalry };
                data.researchableTechs = new TechType[0];
            });

            // Silah / zırh araştırma binası (Sci-Fi temasında "Tech Lab" olarak görünür)
            EnsureDirectory(ResourcesBuildingDataDir);
            CreateOrLoadBuildingData("BlacksmithData.asset", data =>
            {
                data.id = "blacksmith";
                data.buildingType = BuildingType.Blacksmith;
                data.buildingName = "Blacksmith";
                data.sprite = blacksmithSprite;
                data.resourcePrefabPath = "Buildings/Blacksmith";
                data.woodCost = 120;
                data.foodCost = 0;
                data.goldCost = 40;
                data.constructionTime = 14f;
                data.footprint = new Vector2Int(3, 3);
                data.maxHealth = 450;
                data.populationBonus = 0;
                data.visionRadius = 6;
                data.isResourceDropOff = false;
                data.trainableUnits = new UnitType[0];
                data.researchableTechs = new TechType[0];
            }, ResourcesBuildingDataDir);

            // TEKNOLOJİ: Silah ve zırh yükseltmeleri (isim, maliyet, süre, etki) koddan gelir: RTS.Core.UpgradeCatalog
            // (Barracks ve Stable üzerinden araştırılır). Ayrı bir TechData asset'i gerekmez.

            AssetDatabase.SaveAssets();
            Debug.Log("[RTSSetupTools] Create Data Assets tamamlandı (Medieval sprite'ları atandı).");
        }

        private static Sprite LoadMedievalSprite(string assetPath, Sprite fallback)
        {
            Sprite direct = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (direct != null) return direct;

            Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (subAssets != null)
            {
                for (int i = 0; i < subAssets.Length; i++)
                {
                    if (subAssets[i] is Sprite s)
                        return s;
                }
            }
            return fallback;
        }

        private static UnitData CreateOrLoadUnitData(string fileName, System.Action<UnitData> initializer)
        {
            string path = $"{DataUnitsDir}/{fileName}";
            UnitData existing = AssetDatabase.LoadAssetAtPath<UnitData>(path);
            if (existing != null)
            {
                initializer(existing);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            UnitData created = ScriptableObject.CreateInstance<UnitData>();
            initializer(created);
            AssetDatabase.CreateAsset(created, path);
            EditorUtility.SetDirty(created);
            return created;
        }

        private static BuildingData CreateOrLoadBuildingData(string fileName, System.Action<BuildingData> initializer, string directory = DataBuildingsDir)
        {
            string path = $"{directory}/{fileName}";
            BuildingData existing = AssetDatabase.LoadAssetAtPath<BuildingData>(path);
            if (existing != null)
            {
                initializer(existing);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            BuildingData created = ScriptableObject.CreateInstance<BuildingData>();
            initializer(created);
            AssetDatabase.CreateAsset(created, path);
            EditorUtility.SetDirty(created);
            return created;
        }

        private static TechData CreateOrLoadTechData(string fileName, System.Action<TechData> initializer)
        {
            string path = $"{DataTechsDir}/{fileName}";
            TechData existing = AssetDatabase.LoadAssetAtPath<TechData>(path);
            if (existing != null)
            {
                initializer(existing);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            TechData created = ScriptableObject.CreateInstance<TechData>();
            initializer(created);
            AssetDatabase.CreateAsset(created, path);
            EditorUtility.SetDirty(created);
            return created;
        }

        // =====================================================================
        // 3. CREATE PREFABS (Units, Buildings, ResourceNodes, UI)
        // =====================================================================
        [MenuItem("Tools/RTS/Create Prefabs", priority = 30)]
        public static void CreatePrefabs()
        {
            SetupLayers();
            CreateDataAssets();

            EnsureDirectory("Assets/Resources");
            EnsureDirectory(PrefabUnitsDir);
            EnsureDirectory(PrefabBuildingsDir);
            EnsureDirectory("Assets/Prefabs");
            EnsureDirectory(PrefabResourceNodesDir);
            EnsureDirectory(PrefabUIDir);

            Sprite ringSprite = AssetDatabase.LoadAssetAtPath<Sprite>($"{PlaceholderDir}/SelectionRing.png");
            Sprite squareSprite = AssetDatabase.LoadAssetAtPath<Sprite>($"{PlaceholderDir}/WhiteSquare.png");

            // Projede hazır bulunan gerçek Medieval çevre (ağaç, çalı, altın) ve inşaat sprite'ları
            Sprite treeSprite = LoadMedievalSprite("Assets/Art/Medieval/Environment/medievalEnvironment_04.png", squareSprite);
            Sprite berrySprite = LoadMedievalSprite("Assets/Art/Medieval/Environment/medievalEnvironment_20.png", squareSprite);
            Sprite goldSprite = LoadMedievalSprite("Assets/Art/Medieval/Environment/medievalEnvironment_12.png", squareSprite);
            Sprite constructionSprite = LoadMedievalSprite("Assets/Art/Medieval/Structure/medievalStructure_07.png", squareSprite);

            // Birim Prefabları (Resources/Units)
            CreateUnitPrefab("Worker", AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/WorkerData.asset"), ringSprite, squareSprite, isWorker: true);
            CreateUnitPrefab("Spearman", AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/SpearmanData.asset"), ringSprite, squareSprite, isWorker: false);
            CreateUnitPrefab("Archer", AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/ArcherData.asset"), ringSprite, squareSprite, isWorker: false);
            CreateUnitPrefab("Cavalry", AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/CavalryData.asset"), ringSprite, squareSprite, isWorker: false);

            // Bina Prefabları (Resources/Buildings)
            CreateBuildingPrefab("TownCenter", AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/TownCenterData.asset"), ringSprite, squareSprite, constructionSprite);
            CreateBuildingPrefab("House", AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/HouseData.asset"), ringSprite, squareSprite, constructionSprite);
            CreateBuildingPrefab("Barracks", AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/BarracksData.asset"), ringSprite, squareSprite, constructionSprite);
            CreateBuildingPrefab("Stable", AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/StableData.asset"), ringSprite, squareSprite, constructionSprite);
            CreateBuildingPrefab("Blacksmith", AssetDatabase.LoadAssetAtPath<BuildingData>($"{ResourcesBuildingDataDir}/BlacksmithData.asset"), ringSprite, squareSprite, constructionSprite);

            // Kaynak Düğümü Prefabları (Assets/Prefabs/ResourceNodes)
            CreateResourceNodePrefab("WoodNode", ResourceType.Wood, 200, treeSprite);
            CreateResourceNodePrefab("FoodNode", ResourceType.Food, 300, berrySprite);
            CreateResourceNodePrefab("GoldNode", ResourceType.Gold, 500, goldSprite);
            CreateResourceNodePrefab("WoodNode", ResourceType.Wood, 20, treeSprite);
            CreateResourceNodePrefab("FoodNode", ResourceType.Food, 20, berrySprite);
            CreateResourceNodePrefab("GoldNode", ResourceType.Gold, 30, goldSprite);

            // UI İkon ve Buton Prefabları (Assets/Prefabs/UI)
            CreateUIPrefabs(squareSprite);

            AssetDatabase.SaveAssets();
            Debug.Log("[RTSSetupTools] Create Prefabs tamamlandı (Gerçek Medieval sprite'larıyla Units, Buildings, ResourceNodes oluşturuldu).");
        }

        private static void CreateUnitPrefab(string prefabName, UnitData data, Sprite ringSprite, Sprite squareSprite, bool isWorker)
        {
            string prefabPath = $"{PrefabUnitsDir}/{prefabName}.prefab";
            GameObject root = new GameObject(prefabName);
            root.transform.localScale = new Vector3(1.2f, 1.2f, 1f);

            int unitLayer = LayerMask.NameToLayer("Unit");
            if (unitLayer >= 0) root.layer = unitLayer;

            SpriteRenderer mainSr = root.AddComponent<SpriteRenderer>();
            mainSr.sprite = data != null ? data.sprite : squareSprite;
            mainSr.sortingLayerName = "Units";
            mainSr.sortingOrder = 5;

            CircleCollider2D col = root.AddComponent<CircleCollider2D>();
            col.radius = 0.38f;
            col.offset = Vector2.zero;

            Rigidbody2D rb = root.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Kinematic;
            rb.gravityScale = 0f;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Discrete;

            PhotonView pv = root.AddComponent<PhotonView>();
            pv.OwnershipTransfer = OwnershipOption.Fixed;
            pv.Synchronization = ViewSynchronization.UnreliableOnChange;

            PhotonTransformView ptv = root.AddComponent<PhotonTransformView>();
            SerializedObject ptvSo = new SerializedObject(ptv);
            SerializedProperty syncPos = ptvSo.FindProperty("m_SynchronizePosition");
            SerializedProperty syncRot = ptvSo.FindProperty("m_SynchronizeRotation");
            SerializedProperty syncScale = ptvSo.FindProperty("m_SynchronizeScale");
            if (syncPos != null) syncPos.boolValue = true;
            if (syncRot != null) syncRot.boolValue = false;
            if (syncScale != null) syncScale.boolValue = false;
            ptvSo.ApplyModifiedPropertiesWithoutUndo();

            pv.ObservedComponents = new List<Component> { ptv };

            // Alt obje 1: SelectionRing (kapalı)
            GameObject ringGo = new GameObject("SelectionRing");
            ringGo.transform.SetParent(root.transform, false);
            ringGo.transform.localPosition = new Vector3(0f, -0.22f, 0f);
            ringGo.transform.localScale = new Vector3(0.95f, 0.6f, 1f);
            SpriteRenderer ringSr = ringGo.AddComponent<SpriteRenderer>();
            ringSr.sprite = ringSprite;
            ringSr.sortingLayerName = "Units";
            ringSr.sortingOrder = 1;
            ringGo.SetActive(false);

            // Alt obje 2: TeamColorMarker (Medieval takım sprite'ları olduğu için varsayılan kapalı)
            GameObject markerGo = new GameObject("TeamColorMarker");
            markerGo.transform.SetParent(root.transform, false);
            markerGo.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            markerGo.transform.localScale = new Vector3(0.22f, 0.22f, 1f);
            SpriteRenderer markerSr = markerGo.AddComponent<SpriteRenderer>();
            markerSr.sprite = squareSprite;
            markerSr.sortingLayerName = "Units";
            markerSr.sortingOrder = 8;
            markerGo.SetActive(false);

            // Alt obje 3: HealthBar
            HealthBarView hb = CreateWorldHealthBarChild(root.transform, squareSprite, new Vector3(0f, 0.58f, 0f), new Vector2(0.75f, 0.12f));

            // Scriptler
            Unit unitComp = root.AddComponent<Unit>();
            unitComp.SetupPrefabReferences(data, mainSr, markerSr, ringGo, hb);

            root.AddComponent<UnitMovement>();
            if (isWorker)
            {
                root.AddComponent<WorkerGatherer>();
            }
            root.AddComponent<UnitCombat>();
            // Canı %30'un altına düşen boştaki birim sağlık merkezine kendiliğinden gider (HealthCenterRules)
            root.AddComponent<UnitHealSeeker>();

            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
        }

        private static void CreateBuildingPrefab(string prefabName, BuildingData data, Sprite ringSprite, Sprite squareSprite, Sprite constructionSprite)
        {
            string prefabPath = $"{PrefabBuildingsDir}/{prefabName}.prefab";
            GameObject root = new GameObject(prefabName);

            int buildingLayer = LayerMask.NameToLayer("Building");
            if (buildingLayer >= 0) root.layer = buildingLayer;

            Vector2Int footprint = data != null ? data.footprint : new Vector2Int(3, 3);

            SpriteRenderer mainSr = root.AddComponent<SpriteRenderer>();
            mainSr.sprite = data != null ? data.sprite : squareSprite;
            mainSr.drawMode = SpriteDrawMode.Sliced;
            mainSr.size = new Vector2(footprint.x, footprint.y);
            mainSr.sortingLayerName = "Buildings";
            mainSr.sortingOrder = 2;

            BoxCollider2D col = root.AddComponent<BoxCollider2D>();
            col.size = new Vector2(footprint.x * 0.95f, footprint.y * 0.95f);

            PhotonView pv = root.AddComponent<PhotonView>();
            pv.OwnershipTransfer = OwnershipOption.Fixed;

            // Alt obje 1: SelectionRing (kapalı)
            GameObject ringGo = new GameObject("SelectionRing");
            ringGo.transform.SetParent(root.transform, false);
            ringGo.transform.localPosition = Vector3.zero;
            ringGo.transform.localScale = new Vector3(footprint.x * 1.15f, footprint.y * 1.15f, 1f);
            SpriteRenderer ringSr = ringGo.AddComponent<SpriteRenderer>();
            ringSr.sprite = ringSprite;
            ringSr.sortingLayerName = "Buildings";
            ringSr.sortingOrder = 0;
            ringGo.SetActive(false);

            // Alt obje 2: HealthBar
            HealthBarView hb = CreateWorldHealthBarChild(
                root.transform,
                squareSprite,
                new Vector3(0f, footprint.y * 0.55f + 0.35f, 0f),
                new Vector2(footprint.x * 0.85f, 0.20f));

            // Alt obje 3: SpawnPoint
            GameObject spawnPointGo = new GameObject("SpawnPoint");
            spawnPointGo.transform.SetParent(root.transform, false);
            spawnPointGo.transform.localPosition = new Vector3(0f, -footprint.y * 0.5f - 0.55f, 0f);

            // Alt obje 4: ConstructionVisual (Gerçek ahşap iskele sprite'ı: medievalStructure_07)
            GameObject constrGo = new GameObject("ConstructionVisual");
            constrGo.transform.SetParent(root.transform, false);
            constrGo.transform.localPosition = Vector3.zero;
            SpriteRenderer constrSr = constrGo.AddComponent<SpriteRenderer>();
            constrSr.sprite = constructionSprite != null ? constructionSprite : squareSprite;
            constrSr.drawMode = SpriteDrawMode.Sliced;
            constrSr.size = new Vector2(footprint.x * 0.95f, footprint.y * 0.95f);
            constrSr.color = Color.white;
            constrSr.sortingLayerName = "Buildings";
            constrSr.sortingOrder = 4;
            constrGo.SetActive(false);

            Building buildingComp = root.AddComponent<Building>();
            buildingComp.SetupPrefabReferences(data, mainSr, ringGo, hb, spawnPointGo.transform, constrGo);

            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
        }

        private static void CreateResourceNodePrefab(string prefabName, ResourceType type, int amount, Sprite sprite)
        {
            string prefabPath = $"{PrefabResourceNodesDir}/{prefabName}.prefab";
            GameObject root = new GameObject(prefabName);

            int resourceLayer = LayerMask.NameToLayer("Resource");
            if (resourceLayer >= 0) root.layer = resourceLayer;

            SpriteRenderer sr = root.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = "Resources";
            sr.sortingOrder = 3;

            CircleCollider2D col = root.AddComponent<CircleCollider2D>();
            col.radius = 0.45f;

            ResourceNode node = root.AddComponent<ResourceNode>();
            node.Initialize(0, type, amount, Vector2Int.zero);

            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
        }

        private static void CreateUIPrefabs(Sprite squareSprite)
        {
            // 1. UnitIcon.prefab
            string iconPath = $"{PrefabUIDir}/UnitIcon.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(iconPath) == null)
            {
                GameObject iconGo = new GameObject("UnitIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rt = iconGo.GetComponent<RectTransform>();
                rt.sizeDelta = new Vector2(48f, 48f);
                Image img = iconGo.GetComponent<Image>();
                img.sprite = squareSprite;

                GameObject txtGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(iconGo.transform, false);
                RectTransform txtRt = txtGo.GetComponent<RectTransform>();
                txtRt.anchorMin = Vector2.zero;
                txtRt.anchorMax = Vector2.one;
                txtRt.offsetMin = Vector2.zero;
                txtRt.offsetMax = Vector2.zero;
                TextMeshProUGUI tmp = txtGo.GetComponent<TextMeshProUGUI>();
                tmp.fontSize = 12f;
                tmp.alignment = TextAlignmentOptions.BottomRight;
                tmp.color = Color.white;
                tmp.raycastTarget = false;

                PrefabUtility.SaveAsPrefabAsset(iconGo, iconPath);
                Object.DestroyImmediate(iconGo);
            }

            // 2. CommandButton.prefab
            string cmdPath = $"{PrefabUIDir}/CommandButton.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(cmdPath) == null)
            {
                GameObject btnGo = new GameObject("CommandButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                RectTransform rt = btnGo.GetComponent<RectTransform>();
                rt.sizeDelta = new Vector2(88f, 60f);
                Image img = btnGo.GetComponent<Image>();
                img.color = new Color(0.18f, 0.22f, 0.30f, 0.96f);

                GameObject txtGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(btnGo.transform, false);
                RectTransform txtRt = txtGo.GetComponent<RectTransform>();
                txtRt.anchorMin = Vector2.zero;
                txtRt.anchorMax = Vector2.one;
                txtRt.offsetMin = new Vector2(4f, 4f);
                txtRt.offsetMax = new Vector2(-4f, -4f);
                TextMeshProUGUI tmp = txtGo.GetComponent<TextMeshProUGUI>();
                tmp.fontSize = 13f;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = Color.white;
                tmp.raycastTarget = false;

                PrefabUtility.SaveAsPrefabAsset(btnGo, cmdPath);
                Object.DestroyImmediate(btnGo);
            }
        }

        internal static HealthBarView CreateWorldHealthBarChild(Transform parent, Sprite squareSprite, Vector3 localPos, Vector2 barSize)
        {
            GameObject hbRoot = new GameObject("HealthBar");
            hbRoot.transform.SetParent(parent, false);
            hbRoot.transform.localPosition = localPos;
            hbRoot.transform.localScale = new Vector3(barSize.x, barSize.y, 1f);

            GameObject bgGo = new GameObject("Background");
            bgGo.transform.SetParent(hbRoot.transform, false);
            SpriteRenderer bgSr = bgGo.AddComponent<SpriteRenderer>();
            bgSr.sprite = squareSprite;
            bgSr.color = new Color(0.1f, 0.1f, 0.1f, 0.85f);
            bgSr.sortingLayerName = "UI-World";
            bgSr.sortingOrder = 10;

            GameObject fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(hbRoot.transform, false);
            SpriteRenderer fillSr = fillGo.AddComponent<SpriteRenderer>();
            fillSr.sprite = squareSprite;
            fillSr.color = new Color(0.2f, 0.88f, 0.25f, 1f);
            fillSr.sortingLayerName = "UI-World";
            fillSr.sortingOrder = 11;

            HealthBarView hbView = hbRoot.AddComponent<HealthBarView>();
            hbView.Initialize(fillGo.transform, fillSr, bgSr);
            return hbView;
        }

        // =====================================================================
        // 4. SETUP GAME SCENE (Idempotent)
        // =====================================================================
        [MenuItem("Tools/RTS/Setup Game Scene", priority = 40)]
        public static void SetupGameScene()
        {
            SetupLayers();
            CreateDataAssets();
            CreatePrefabs();

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.name != "Game" && activeScene.name != "MedievelScene")
            {
                string targetScenePath = File.Exists("Assets/Scenes/Game.unity")
                    ? "Assets/Scenes/Game.unity"
                    : "Assets/Scenes/MedievelScene.unity";

                if (File.Exists(targetScenePath))
                {
                    activeScene = EditorSceneManager.OpenScene(targetScenePath, OpenSceneMode.Single);
                }
            }

            // 1. Grid altında Ground ve Obstacles Tilemap'lerini kontrol et / bağla
            Grid grid = Object.FindAnyObjectByType<Grid>();
            if (grid == null)
            {
                GameObject gridGo = new GameObject("Grid", typeof(Grid));
                grid = gridGo.GetComponent<Grid>();
            }

            Tilemap groundTilemap = EnsureTilemapChild(grid.transform, "Ground", "Ground", 0);
            Tilemap obstaclesTilemap = EnsureTilemapChild(grid.transform, "Obstacles", "Obstacles", 1);

            EnsureGroundCovers64x64(groundTilemap);
            EnsureSampleRockWaterObstaclesIfEmpty(obstaclesTilemap);

            // 2. Başlangıç noktaları (StartPoint_P1 ve StartPoint_P2)
            Transform startP1 = GetOrCreateSceneObject("StartPoint_P1").transform;
            startP1.position = new Vector3(8.5f, 8.5f, 0f);

            Transform startP2 = GetOrCreateSceneObject("StartPoint_P2").transform;
            startP2.position = new Vector3(55.5f, 55.5f, 0f);

            // 3. Main Camera üzerinde CameraController
            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                GameObject camGo = GetOrCreateSceneObject("Main Camera");
                camGo.tag = "MainCamera";
                mainCam = GetOrAddComponent<Camera>(camGo);
                mainCam.orthographic = true;
                mainCam.orthographicSize = 10f;
            }
            GetOrAddComponent<CameraController>(mainCam.gameObject);

            // MinimapCamera hizalaması (64x64 harita merkezi 32,32)
            GameObject minimapCamGo = GameObject.Find("MinimapCamera");
            if (minimapCamGo != null)
            {
                minimapCamGo.transform.position = new Vector3(32f, 32f, -10f);
                Camera mmCam = minimapCamGo.GetComponent<Camera>();
                if (mmCam != null)
                {
                    mmCam.orthographic = true;
                    mmCam.orthographicSize = 32f;
                }
            }

            // 4. HUD_Canvas ve eksik UI elemanlarının (SelectionBox, PlayAgainButton, WarningToastText) tamamlanması
            Canvas hudCanvas = SetupHUDAndMissingElements( out RectTransform selectionBoxRect);

            // 5. Sistem / Yönetici Objeleri (Idempotent - varsa mevcut olanı kullanır)
            GridManager gridManager = GetOrAddComponent<GridManager>(GetOrCreateSceneObject("GridManager"));
            gridManager.SetTilemaps(groundTilemap, obstaclesTilemap);
            EditorUtility.SetDirty(gridManager);

            SelectionManager selectionManager = GetOrAddComponent<SelectionManager>(GetOrCreateSceneObject("SelectionManager"));
            selectionManager.SetSelectionBoxReferences(selectionBoxRect, hudCanvas);
            EditorUtility.SetDirty(selectionManager);

            CommandInput commandInput = GetOrAddComponent<CommandInput>(GetOrCreateSceneObject("CommandInput"));
            EditorUtility.SetDirty(commandInput);

            PlayerSpawner playerSpawner = GetOrAddComponent<PlayerSpawner>(GetOrCreateSceneObject("PlayerSpawner"));
            playerSpawner.SetStartPoints(startP1, startP2);
            EditorUtility.SetDirty(playerSpawner);

            GameObject resSpawnerGo = GetOrCreateSceneObject("ResourceSpawner");
            PhotonView resPv = GetOrAddComponent<PhotonView>(resSpawnerGo);
            if (resPv.sceneViewId == 0) PhotonViewInspectorAssignSceneViewId(resPv, 901);
            ResourceSpawner resourceSpawner = GetOrAddComponent<ResourceSpawner>(resSpawnerGo);
            resourceSpawner.SetPrefabs(
                AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabResourceNodesDir}/WoodNode.prefab"),
                AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabResourceNodesDir}/FoodNode.prefab"),
                AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabResourceNodesDir}/GoldNode.prefab"));
            EditorUtility.SetDirty(resourceSpawner);

            ResourceManager resourceManager = GetOrAddComponent<ResourceManager>(GetOrCreateSceneObject("ResourceManager"));
            resourceManager.SetCatalogs(
                new UnitData[]
                {
                    AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/WorkerData.asset"),
                    AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/SpearmanData.asset"),
                    AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/ArcherData.asset"),
                    AssetDatabase.LoadAssetAtPath<UnitData>($"{DataUnitsDir}/CavalryData.asset")
                },
                new BuildingData[]
                {
                    AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/TownCenterData.asset"),
                    AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/HouseData.asset"),
                    AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/BarracksData.asset"),
                    AssetDatabase.LoadAssetAtPath<BuildingData>($"{DataBuildingsDir}/StableData.asset"),
                    AssetDatabase.LoadAssetAtPath<BuildingData>($"{ResourcesBuildingDataDir}/BlacksmithData.asset")
                },
                new TechData[0]); // Silah/zırh yükseltmeleri UpgradeCatalog'dan gelir
            EditorUtility.SetDirty(resourceManager);

            ResearchManager researchManager = GetOrAddComponent<ResearchManager>(GetOrCreateSceneObject("ResearchManager"));
            EditorUtility.SetDirty(researchManager);

            VisibilityService visibilityService = GetOrAddComponent<VisibilityService>(GetOrCreateSceneObject("VisibilityService"));
            EditorUtility.SetDirty(visibilityService);

            GameObject fogGo = GetOrCreateSceneObject("FogOfWarRenderer");
            SpriteRenderer fogSr = GetOrAddComponent<SpriteRenderer>(fogGo);
            fogSr.sortingLayerName = "FogOfWar";
            fogSr.sortingOrder = 100;
            FogOfWarRenderer fogRenderer = GetOrAddComponent<FogOfWarRenderer>(fogGo);
            EditorUtility.SetDirty(fogRenderer);

            GameObject matchGo = GetOrCreateSceneObject("MatchManager");
            PhotonView matchPv = GetOrAddComponent<PhotonView>(matchGo);
            if (matchPv.sceneViewId == 0) PhotonViewInspectorAssignSceneViewId(matchPv, 902);
            MatchManager matchManager = GetOrAddComponent<MatchManager>(matchGo);
            EditorUtility.SetDirty(matchManager);

            // Rastgele yangın / salgın felaketleri (her iki oyun modu); sahnede hazır durur, çalışma anında eklenmez
            RTS.Disasters.DisasterManager disasterManager =
                GetOrAddComponent<RTS.Disasters.DisasterManager>(GetOrCreateSceneObject("DisasterManager"));
            SerializedObject disasterSo = new SerializedObject(disasterManager);
            SerializedProperty plagueIconProp = disasterSo.FindProperty("plagueIcon");
            if (plagueIconProp != null && plagueIconProp.objectReferenceValue == null)
            {
                // Salgın popup ikonu: kafatası bayrağı
                foreach (UnityEngine.Object sub in AssetDatabase.LoadAllAssetsAtPath("Assets/Art/Flags/special_skull.png"))
                {
                    if (sub is Sprite skull)
                    {
                        plagueIconProp.objectReferenceValue = skull;
                        disasterSo.ApplyModifiedPropertiesWithoutUndo();
                        break;
                    }
                }
            }
            EditorUtility.SetDirty(disasterManager);

            GameBootstrap bootstrap = GetOrAddComponent<GameBootstrap>(GetOrCreateSceneObject("GameBootstrap"));
            EditorUtility.SetDirty(bootstrap);

            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);

            // Eğer sahne MedievelScene ise ve Build Profiles'da Game.unity de bekleniyorsa kopyasını senkron tut
            if (activeScene.path.EndsWith("MedievelScene.unity") && !File.Exists("Assets/Scenes/Game.unity"))
            {
                EditorSceneManager.SaveScene(activeScene, "Assets/Scenes/Game.unity", true);
                EnsureScenesInBuildSettings();
            }

            Debug.Log("[RTSSetupTools] Setup Game Scene tamamlandı.");
        }

        private static void EnsureScenesInBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            bool hasGame = false;
            for (int i = 0; i < scenes.Count; i++)
            {
                if (scenes[i].path.EndsWith("Game.unity"))
                {
                    hasGame = true;
                    break;
                }
            }
            if (!hasGame && File.Exists("Assets/Scenes/Game.unity"))
            {
                scenes.Add(new EditorBuildSettingsScene("Assets/Scenes/Game.unity", true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
        }

        private static void PhotonViewInspectorAssignSceneViewId(PhotonView pv, int desiredId)
        {
            SerializedObject so = new SerializedObject(pv);
            SerializedProperty sceneViewIdProp = so.FindProperty("sceneViewId");
            if (sceneViewIdProp != null && sceneViewIdProp.intValue == 0)
            {
                sceneViewIdProp.intValue = desiredId;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static Tilemap EnsureTilemapChild(Transform gridTransform, string childName, string sortingLayer, int sortingOrder)
        {
            Transform child = gridTransform.Find(childName);
            if (child == null)
            {
                Debug.LogWarning($"[RTSSetupTools] Grid altında '{childName}' Tilemap bulunamadı, otomatik oluşturuluyor.");
                GameObject go = new GameObject(childName, typeof(Tilemap), typeof(TilemapRenderer));
                go.transform.SetParent(gridTransform, false);
                child = go.transform;
            }

            Tilemap tm = GetOrAddComponent<Tilemap>(child.gameObject);
            TilemapRenderer tr = GetOrAddComponent<TilemapRenderer>(child.gameObject);
            tr.sortingLayerName = sortingLayer;
            tr.sortingOrder = sortingOrder;
            return tm;
        }

        private static void EnsureGroundCovers64x64(Tilemap groundTilemap)
        {
            if (groundTilemap == null) return;

            TileBase sampleTile = groundTilemap.GetTile(new Vector3Int(0, 0, 0));
            if (sampleTile == null)
            {
                sampleTile = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Art/Medieval/Tile/medievalTile_57.asset");
            }
            if (sampleTile == null) return;

            bool modified = false;

            // Oyun alanı [0..63, 0..63] dışındaki fazla yeşil tile'ları temizle
            BoundsInt bounds = groundTilemap.cellBounds;
            for (int x = bounds.xMin; x < bounds.xMax; x++)
            {
                for (int y = bounds.yMin; y < bounds.yMax; y++)
                {
                    if (x < 0 || x >= 64 || y < 0 || y >= 64)
                    {
                        Vector3Int outPos = new Vector3Int(x, y, 0);
                        if (groundTilemap.HasTile(outPos))
                        {
                            groundTilemap.SetTile(outPos, null);
                            modified = true;
                        }
                    }
                }
            }

            for (int x = 0; x < 64; x++)
            {
                for (int y = 0; y < 64; y++)
                {
                    Vector3Int pos = new Vector3Int(x, y, 0);
                    if (!groundTilemap.HasTile(pos))
                    {
                        groundTilemap.SetTile(pos, sampleTile);
                        modified = true;
                    }
                }
            }

            if (modified)
            {
                groundTilemap.CompressBounds();
                EditorUtility.SetDirty(groundTilemap);
            }
        }

        private static void EnsureSampleRockWaterObstaclesIfEmpty(Tilemap obstaclesTilemap)
        {
            if (obstaclesTilemap == null) return;

            // Harita ortasında (28..35, 31..32) kalan eski örnek taş şeridini temizle
            bool modified = false;
            for (int x = 28; x <= 35; x++)
            {
                for (int y = 31; y <= 32; y++)
                {
                    Vector3Int pos = new Vector3Int(x, y, 0);
                    if (obstaclesTilemap.HasTile(pos))
                    {
                        obstaclesTilemap.SetTile(pos, null);
                        modified = true;
                    }
                }
            }

            if (modified)
            {
                obstaclesTilemap.CompressBounds();
                EditorUtility.SetDirty(obstaclesTilemap);
            }
        }

        private static Canvas SetupHUDAndMissingElements(out RectTransform selectionBoxRect)
        {
            selectionBoxRect = null;
            GameObject canvasGo = GameObject.Find("HUD_Canvas");
            if (canvasGo == null)
            {
                Debug.LogWarning("[RTSSetupTools] HUD_Canvas bulunamadı, oluşturuluyor.");
                canvasGo = new GameObject("HUD_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                Canvas c = canvasGo.GetComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
            }

            Canvas canvas = canvasGo.GetComponent<Canvas>();
            Transform root = canvasGo.transform;

            // 1. SelectionBox kontrolü
            Transform selBoxTr = root.Find("SelectionBox");
            if (selBoxTr == null)
            {
                Debug.LogWarning("[RTSSetupTools] HUD_Canvas altında SelectionBox bulunamadı, oluşturuluyor.");
                GameObject sbGo = new GameObject("SelectionBox", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                sbGo.transform.SetParent(root, false);
                Image img = sbGo.GetComponent<Image>();
                img.color = new Color(0.25f, 0.85f, 0.35f, 0.25f);
                img.raycastTarget = false;
                sbGo.SetActive(false);
                selBoxTr = sbGo.transform;
            }
            selectionBoxRect = selBoxTr as RectTransform;

            // 2. Uyarı metni (WarningToastText - Validator ret mesajları için)
            Transform toastTr = root.Find("WarningToastText");
            if (toastTr == null)
            {
                GameObject toastGo = new GameObject("WarningToastText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                toastGo.transform.SetParent(root, false);
                RectTransform rt = toastGo.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -72f);
                rt.sizeDelta = new Vector2(680f, 42f);

                TextMeshProUGUI tmp = toastGo.GetComponent<TextMeshProUGUI>();
                tmp.fontSize = 24f;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = new Color(1f, 0.35f, 0.3f, 1f);
                tmp.raycastTarget = false;
                toastGo.SetActive(false);
            }

            // 3. Teknoloji durumu metni (TechStatusText)
            Transform techTr = root.Find("TechStatusText");
            if (techTr == null)
            {
                GameObject techGo = new GameObject("TechStatusText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                techGo.transform.SetParent(root, false);
                RectTransform rt = techGo.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(1f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(1f, 1f);
                rt.anchoredPosition = new Vector2(-24f, -68f);
                rt.sizeDelta = new Vector2(420f, 36f);

                TextMeshProUGUI tmp = techGo.GetComponent<TextMeshProUGUI>();
                tmp.fontSize = 20f;
                tmp.alignment = TextAlignmentOptions.Right;
                tmp.color = new Color(0.95f, 0.85f, 0.35f, 1f);
                tmp.raycastTarget = false;
            }

            // 4. MatchResultPanel altında "Play Again" (PlayAgainButton) kontrolü
            Transform mrpTr = root.Find("MatchResultPanel");
            if (mrpTr != null)
            {
                Transform playAgainTr = mrpTr.Find("PlayAgainButton");
                if (playAgainTr == null)
                {
                    GameObject btnGo = new GameObject("PlayAgainButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                    btnGo.transform.SetParent(mrpTr, false);
                    RectTransform rt = btnGo.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = new Vector2(0f, 0f);
                    rt.sizeDelta = new Vector2(280f, 54f);

                    Image img = btnGo.GetComponent<Image>();
                    img.color = new Color(0.20f, 0.45f, 0.25f, 0.95f);

                    GameObject txtGo = new GameObject("PlayAgainText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    txtGo.transform.SetParent(btnGo.transform, false);
                    RectTransform txtRt = txtGo.GetComponent<RectTransform>();
                    txtRt.anchorMin = Vector2.zero;
                    txtRt.anchorMax = Vector2.one;
                    txtRt.offsetMin = Vector2.zero;
                    txtRt.offsetMax = Vector2.zero;

                    TextMeshProUGUI tmp = txtGo.GetComponent<TextMeshProUGUI>();
                    tmp.text = "Play Again";
                    tmp.fontSize = 26f;
                    tmp.alignment = TextAlignmentOptions.Center;
                    tmp.color = Color.white;
                }
                else
                {
                    TMP_Text playAgainTxt = playAgainTr.GetComponentInChildren<TMP_Text>(true);
                    if (playAgainTxt != null) playAgainTxt.text = "Play Again";
                }

                Transform exitBtnTr = mrpTr.Find("ExitButton");
                if (exitBtnTr != null)
                {
                    RectTransform exitRt = exitBtnTr.GetComponent<RectTransform>();
                    if (exitRt != null)
                    {
                        exitRt.anchoredPosition = new Vector2(0f, -72f);
                    }
                    TMP_Text exitTxt = exitBtnTr.GetComponentInChildren<TMP_Text>();
                    if (exitTxt != null) exitTxt.text = "Main Menu";
                }
            }

            // 5. Minimap altında MinimapIconsContainer
            Transform minimapTr = FindDeepChild(root, "Minimap");
            if (minimapTr != null && minimapTr.Find("MinimapIconsContainer") == null)
            {
                GameObject micGo = new GameObject("MinimapIconsContainer", typeof(RectTransform));
                micGo.transform.SetParent(minimapTr, false);
                RectTransform rt = micGo.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }

            HUDController hudController = GetOrAddComponent<HUDController>(canvasGo);
            hudController.SetPrefabs(
                AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabUIDir}/UnitIcon.prefab"),
                AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabUIDir}/CommandButton.prefab"));
            hudController.AutoBindHUDByNames();
            EditorUtility.SetDirty(hudController);

            // 6. PausePanel üzerindeki SettingsButton için SettingsPanel ve SettingsMenuController kurulumu
            SettingsMenuController.BuildSettingsPanelHierarchy(root);
            SettingsMenuController settingsCtrl = GetOrAddComponent<SettingsMenuController>(canvasGo);
            settingsCtrl.InitializeUI();
            EditorUtility.SetDirty(settingsCtrl);

            return canvas;
        }

        [MenuItem("Tools/RTS/Setup MainMenu Settings UI", priority = 50)]
        public static void SetupMainMenuSettingsUI()
        {
            if (!File.Exists("Assets/Scenes/MainMenu.unity"))
            {
                Debug.LogWarning("[RTSSetupTools] Assets/Scenes/MainMenu.unity bulunamadı.");
                return;
            }

            Scene menuScene = EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity", OpenSceneMode.Single);
            GameObject canvasGo = GameObject.Find("Canvas");
            if (canvasGo != null)
            {
                SettingsMenuController.BuildSettingsPanelHierarchy(canvasGo.transform);
                SettingsMenuController settingsCtrl = GetOrAddComponent<SettingsMenuController>(canvasGo);
                settingsCtrl.InitializeUI();
                EditorUtility.SetDirty(settingsCtrl);
            }

            EditorSceneManager.MarkSceneDirty(menuScene);
            EditorSceneManager.SaveScene(menuScene);
            Debug.Log("[RTSSetupTools] MainMenu Settings UI (Full Screen / Windowed) kurulumu tamamlandı.");
        }

        // =====================================================================
        // YARDIMCI METOTLAR
        // =====================================================================
        private static void EnsureDirectory(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath))
                return;

            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        private static Sprite GetOrCreatePlaceholderSprite(
            string fileName,
            int width,
            int height,
            Color fillColor,
            bool isCircle,
            bool pivotBottom,
            float pixelsPerUnit = 64f)
        {
            string assetPath = $"{PlaceholderDir}/{fileName}";
            if (!File.Exists(assetPath))
            {
                Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
                Color borderColor = new Color(
                    Mathf.Clamp01(fillColor.r * 0.45f),
                    Mathf.Clamp01(fillColor.g * 0.45f),
                    Mathf.Clamp01(fillColor.b * 0.45f),
                    1f);

                float cx = (width - 1) * 0.5f;
                float cy = (height - 1) * 0.5f;
                float radius = Mathf.Min(width, height) * 0.46f;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (isCircle)
                        {
                            float dist = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                            if (dist > radius)
                                tex.SetPixel(x, y, Color.clear);
                            else if (dist > radius - 3f)
                                tex.SetPixel(x, y, borderColor);
                            else
                                tex.SetPixel(x, y, fillColor);
                        }
                        else
                        {
                            bool isBorder = x < 3 || x >= width - 3 || y < 3 || y >= height - 3;
                            tex.SetPixel(x, y, isBorder ? borderColor : fillColor);
                        }
                    }
                }

                tex.Apply();
                File.WriteAllBytes(assetPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }

            ConfigureSpriteImporter(assetPath, pivotBottom ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 0.5f), pixelsPerUnit);
            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static Sprite GetOrCreateRingSprite(string fileName, int width, int height, Color ringColor)
        {
            string assetPath = $"{PlaceholderDir}/{fileName}";
            if (!File.Exists(assetPath))
            {
                Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
                float cx = (width - 1) * 0.5f;
                float cy = (height - 1) * 0.5f;
                float outerR = Mathf.Min(width, height) * 0.47f;
                float innerR = outerR - 4.5f;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        float dist = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                        if (dist <= outerR && dist >= innerR)
                            tex.SetPixel(x, y, ringColor);
                        else
                            tex.SetPixel(x, y, Color.clear);
                    }
                }

                tex.Apply();
                File.WriteAllBytes(assetPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            }

            ConfigureSpriteImporter(assetPath, new Vector2(0.5f, 0.5f), 64f);
            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static void ConfigureSpriteImporter(string assetPath, Vector2 pivot, float ppu)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            bool changed = false;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                changed = true;
            }
            if (importer.spriteImportMode != SpriteImportMode.Single)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                changed = true;
            }
            if (Mathf.Abs(importer.spritePixelsPerUnit - ppu) > 0.01f)
            {
                importer.spritePixelsPerUnit = ppu;
                changed = true;
            }

            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (settings.spriteAlignment != (int)SpriteAlignment.Custom || settings.spritePivot != pivot)
            {
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = pivot;
                importer.SetTextureSettings(settings);
                changed = true;
            }

            if (changed)
            {
                importer.SaveAndReimport();
            }
        }

        private static GameObject GetOrCreateSceneObject(string objectName)
        {
            GameObject existing = GameObject.Find(objectName);
            if (existing != null)
                return existing;
            return new GameObject(objectName);
        }

        private static T GetOrAddComponent<T>(GameObject go) where T : Component
        {
            T existing = go.GetComponent<T>();
            if (existing != null)
                return existing;
            return go.AddComponent<T>();
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            if (parent == null) return null;
            if (parent.name == targetName) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform f = FindDeepChild(parent.GetChild(i), targetName);
                if (f != null) return f;
            }
            return null;
        }
    }
}
#endif
