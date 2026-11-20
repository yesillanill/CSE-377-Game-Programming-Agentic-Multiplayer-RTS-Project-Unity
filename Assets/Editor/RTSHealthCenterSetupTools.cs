#if UNITY_EDITOR
using System.IO;
using Photon.Pun;
using RTS.Buildings;
using RTS.Core;
using RTS.UI;
using RTS.Units;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace RTS.EditorTools
{
    /// <summary>
    /// Editör açıldığında sağlık merkezi asset'leri / prefab'ları eksikse "Tools/RTS/Setup Health Centers" kurulumunu bir kez çalıştırır.
    /// UnityRTS/Temp/RTS_SetupHealthCenter.request dosyası varsa kurulum (eksik olmasa da) bir kez zorla çalıştırılır.
    /// </summary>
    [InitializeOnLoad]
    public static class RTSHealthCenterAutoSetupHook
    {
        private const string SessionKey = "RTS_HealthCenterAutoSetup_Done_V1";
        private const string RequestFile = "Temp/RTS_SetupHealthCenter.request";

        static RTSHealthCenterAutoSetupHook()
        {
            EditorApplication.delayCall += TryAutoSetup;
        }

        private static void TryAutoSetup()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                // Derleme / import / oynatma bitince tekrar dene
                EditorApplication.delayCall += TryAutoSetup;
                return;
            }

            bool forced = File.Exists(RequestFile);
            if (!forced && SessionState.GetBool(SessionKey, false)) return;
            SessionState.SetBool(SessionKey, true);

            if (forced)
            {
                File.Delete(RequestFile);
                Debug.Log("[RTSHealthCenterAutoSetupHook] İstek dosyası bulundu; Tools/RTS/Setup Health Centers çalıştırılıyor...");
                RTSHealthCenterSetupTools.SetupHealthCenters();
                return;
            }

            if (RTSHealthCenterSetupTools.IsSetupRequired(out string reason))
            {
                Debug.Log($"[RTSHealthCenterAutoSetupHook] Sağlık merkezi kurulumu eksik ({reason}); Tools/RTS/Setup Health Centers çalıştırılıyor...");
                RTSHealthCenterSetupTools.SetupHealthCenters();
            }
        }
    }

    /// <summary>
    /// Sağlık merkezi (BuildingType.HealthCenter) için gereken her şeyi Unity API'leriyle hazır asset olarak üretir (idempotent):
    ///  1. HealthCenterData.asset (Resources/BuildingData; ResourceManager bu klasörü kendiliğinden kataloğa ekler)
    ///  2. Resources/Buildings/HealthCenter.prefab: Building + HealthCenter + ThemeApplier; "iyileşiyor" göstergesi (yeşil +) hazır
    ///  3. Medieval / Sci-Fi ThemeData girişleri (Medieval: medievalStructure_04, Sci-Fi: scifiStructure_15)
    ///  4. Birim prefab'larına (Resources/Units) UnitHealSeeker bileşeni eklenir
    /// </summary>
    public static class RTSHealthCenterSetupTools
    {
        public const string MedievalSpritePath = "Assets/Art/Medieval/Structure/medievalStructure_04.png";
        public const string SciFiSpritePath = "Assets/Art/Scifi/Structure/scifiStructure_15.png";

        public const string DataPath = "Assets/Resources/BuildingData/HealthCenterData.asset";
        public const string PrefabPath = "Assets/Resources/Buildings/HealthCenter.prefab";

        private const string ConstructionSpritePath = "Assets/Art/Medieval/Structure/medievalStructure_07.png";
        private const string WhiteSquarePath = "Assets/Art/Placeholders/WhiteSquare.png";
        private const string SelectionRingPath = "Assets/Art/Placeholders/SelectionRing.png";

        public static readonly string[] UnitPrefabPaths =
        {
            "Assets/Resources/Units/Worker.prefab",
            "Assets/Resources/Units/Spearman.prefab",
            "Assets/Resources/Units/Archer.prefab",
            "Assets/Resources/Units/Cavalry.prefab",
        };

        private static readonly string[] ThemeAssetPaths =
        {
            "Assets/Resources/Modes/MedievalThemeData.asset",
            "Assets/Data/Modes/MedievalThemeData.asset",
            "Assets/Resources/Modes/SciFiThemeData.asset",
            "Assets/Data/Modes/SciFiThemeData.asset"
        };

        private static readonly Color IndicatorColor = new Color(0.36f, 0.95f, 0.45f, 1f);

        [MenuItem("Tools/RTS/Setup Health Centers", priority = 18)]
        public static void SetupHealthCenters()
        {
            EnsureFolder("Assets/Resources/BuildingData");
            EnsureFolder("Assets/Resources/Buildings");

            Sprite medieval = RTSModeSetupTools.LoadFirstSpriteAtPath(MedievalSpritePath);
            Sprite sciFi = RTSModeSetupTools.LoadFirstSpriteAtPath(SciFiSpritePath);
            Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
            if (medieval == null || sciFi == null || square == null)
            {
                Debug.LogError("[RTSHealthCenterSetupTools] Sağlık merkezi sprite'ları (medievalStructure_04 / scifiStructure_15) veya kare sprite bulunamadı; kurulum iptal edildi.");
                return;
            }

            BuildingData data = CreateOrUpdateData(medieval);
            CreateOrUpdatePrefab(data, square);
            UpdateThemes(medieval, sciFi);
            int unitPrefabs = AddHealSeekerToUnitPrefabs();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            GameModeRegistry.Reload();
            Debug.Log($"[RTSHealthCenterSetupTools] Setup Health Centers tamamlandı (HealthCenterData, HealthCenter.prefab, tema girişleri, {unitPrefabs} birim prefab'ına UnitHealSeeker).");
        }

        /// <summary>Kurulumun eksik olup olmadığını (asset, prefab bileşenleri, tema girişleri, birim prefab'ları) kontrol eder.</summary>
        public static bool IsSetupRequired(out string reason)
        {
            reason = null;
            if (AssetDatabase.LoadAssetAtPath<BuildingData>(DataPath) == null) { reason = "HealthCenterData"; return true; }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null || prefab.GetComponent<HealthCenter>() == null || prefab.GetComponent<Building>() == null)
            {
                reason = "HealthCenter.prefab";
                return true;
            }

            for (int i = 0; i < ThemeAssetPaths.Length; i++)
            {
                ThemeData theme = AssetDatabase.LoadAssetAtPath<ThemeData>(ThemeAssetPaths[i]);
                if (theme != null && (!theme.TryGetBuildingVisual(HealthCenterRules.BuildingId, BuildingType.HealthCenter, out BuildingVisual v) || v.sprite == null))
                {
                    reason = "tema girişi";
                    return true;
                }
            }

            for (int i = 0; i < UnitPrefabPaths.Length; i++)
            {
                GameObject unitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(UnitPrefabPaths[i]);
                if (unitPrefab != null && unitPrefab.GetComponent<UnitHealSeeker>() == null)
                {
                    reason = "UnitHealSeeker (" + Path.GetFileNameWithoutExtension(UnitPrefabPaths[i]) + ")";
                    return true;
                }
            }

            return false;
        }

        // =====================================================================
        // 1. HealthCenterData.asset
        // =====================================================================

        private static BuildingData CreateOrUpdateData(Sprite medievalSprite)
        {
            BuildingData data = AssetDatabase.LoadAssetAtPath<BuildingData>(DataPath);
            bool isNew = data == null;
            if (isNew)
            {
                data = ScriptableObject.CreateInstance<BuildingData>();
                // Denge değerleri yalnızca ilk oluşturmada atanır; sonradan Inspector'dan yapılan değişiklikler korunur
                data.woodCost = HealthCenterRules.DefaultWoodCost;
                data.foodCost = HealthCenterRules.DefaultFoodCost;
                data.goldCost = HealthCenterRules.DefaultGoldCost;
                data.constructionTime = 15f;
                data.maxHealth = 500;
                data.visionRadius = 5;
            }

            data.id = HealthCenterRules.BuildingId;
            data.buildingType = BuildingType.HealthCenter;
            data.buildingName = HealthCenterRules.MedievalDisplayName;
            data.resourcePrefabPath = "Buildings/HealthCenter";
            data.footprint = HealthCenterRules.DefaultFootprint;
            data.populationBonus = 0;
            data.isResourceDropOff = false;
            data.trainableUnits = new UnitType[0];
            data.researchableTechs = new TechType[0];
            if (data.sprite == null) data.sprite = medievalSprite;

            if (isNew)
            {
                AssetDatabase.CreateAsset(data, DataPath);
            }
            EditorUtility.SetDirty(data);
            return data;
        }

        // =====================================================================
        // 2. Resources/Buildings/HealthCenter.prefab
        // =====================================================================

        private static void CreateOrUpdatePrefab(BuildingData data, Sprite square)
        {
            Sprite ringSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SelectionRingPath);
            Sprite constructionSprite = RTSModeSetupTools.LoadFirstSpriteAtPath(ConstructionSpritePath);
            Vector2Int fp = data != null ? data.footprint : HealthCenterRules.DefaultFootprint;

            GameObject root = new GameObject("HealthCenter");
            try
            {
                int buildingLayer = LayerMask.NameToLayer("Building");
                if (buildingLayer >= 0) root.layer = buildingLayer;

                // Ana sprite: tema (ThemeApplier) çalışma anında moda göre sprite'ı atar (Medieval: structure_04, Sci-Fi: structure_15)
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

                // Spawn noktası (Building referansı için; merkez birim üretmez)
                GameObject spawnPointGo = new GameObject("SpawnPoint");
                spawnPointGo.transform.SetParent(root.transform, false);
                spawnPointGo.transform.localPosition = new Vector3(0f, -fp.y * 0.5f - 0.55f, 0f);

                // İnşaat iskelesi
                GameObject constrGo = new GameObject("ConstructionVisual");
                constrGo.layer = root.layer;
                constrGo.transform.SetParent(root.transform, false);
                SpriteRenderer constrSr = constrGo.AddComponent<SpriteRenderer>();
                constrSr.sprite = constructionSprite != null ? constructionSprite : square;
                constrSr.drawMode = SpriteDrawMode.Sliced;
                constrSr.size = new Vector2(fp.x * 0.95f, fp.y * 0.95f);
                constrSr.sortingLayerName = "Buildings";
                constrSr.sortingOrder = 4;
                constrGo.SetActive(false);

                // "İyileşiyor" göstergesi: içeride birim varken binanın sağ üstünde atan yeşil artı
                GameObject indicatorGo = new GameObject("HealingIndicator");
                indicatorGo.transform.SetParent(root.transform, false);
                indicatorGo.transform.localPosition = new Vector3(fp.x * 0.36f, fp.y * 0.36f, 0f);
                TextMeshPro tmp = indicatorGo.AddComponent<TextMeshPro>();
                tmp.text = "+";
                tmp.fontSize = 7f;
                tmp.fontStyle = FontStyles.Bold;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = IndicatorColor;
                tmp.outlineWidth = 0.2f;
                tmp.outlineColor = new Color32(255, 255, 255, 255);
                tmp.rectTransform.sizeDelta = new Vector2(1.2f, 1.2f);
                tmp.sortingOrder = 40;
                MeshRenderer indicatorMr = indicatorGo.GetComponent<MeshRenderer>();
                if (indicatorMr != null)
                {
                    indicatorMr.sortingLayerName = "UI-World";
                    indicatorMr.sortingOrder = 40;
                }
                indicatorGo.SetActive(false);

                Building building = root.AddComponent<Building>();
                building.SetupPrefabReferences(data, mainSr, ringGo, hb, spawnPointGo.transform, constrGo);

                ThemeApplier applier = root.AddComponent<ThemeApplier>();
                applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Building, HealthCenterRules.BuildingId, root.transform, mainSr);

                HealthCenter center = root.AddComponent<HealthCenter>();
                center.SetupPrefabReferences(tmp);

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // =====================================================================
        // 3. Tema girişleri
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
                    HealthCenterRules.BuildingId,
                    BuildingType.HealthCenter,
                    sciFi ? HealthCenterRules.SciFiDisplayName : HealthCenterRules.MedievalDisplayName,
                    sciFi ? sciFiSprite : medievalSprite);
                EditorUtility.SetDirty(theme);
            }
        }

        // =====================================================================
        // 4. Birim prefab'ları: UnitHealSeeker
        // =====================================================================

        private static int AddHealSeekerToUnitPrefabs()
        {
            int changed = 0;
            for (int i = 0; i < UnitPrefabPaths.Length; i++)
            {
                string path = UnitPrefabPaths[i];
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;

                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    if (contents.GetComponent<Unit>() != null && contents.GetComponent<UnitHealSeeker>() == null)
                    {
                        contents.AddComponent<UnitHealSeeker>();
                        PrefabUtility.SaveAsPrefabAsset(contents, path);
                        changed++;
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
            return changed;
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
