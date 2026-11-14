using RTS.Buildings;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Birim, bina ve kaynak düğümü prefab'larına eklenen çalışma zamanı tema uygulayıcısı.
    /// Aktif temadan (ThemeData) sprite, displayName, spriteScale, collider ölçeği ve
    /// birim yön modunu (FlipX / RotateToMovement) uygular.
    /// Eşleme veya sprite eksikse hata fırlatmaz; uyarı loglayıp varsayılan (Medieval) görünümü korur.
    /// </summary>
    [DisallowMultipleComponent]
    public class ThemeApplier : MonoBehaviour
    {
        public enum TargetKind
        {
            Auto = 0,
            Unit = 1,
            Building = 2,
            ResourceNode = 3
        }

        [Header("Target Configuration")]
        [SerializeField] private TargetKind targetKind = TargetKind.Auto;
        [SerializeField] private string fallbackId;
        [SerializeField] private Transform visualTransform;
        [SerializeField] private SpriteRenderer targetSpriteRenderer;

        private Unit cachedUnit;
        private UnitMovement cachedMovement;
        private Building cachedBuilding;
        private ResourceNode cachedResourceNode;
        private CircleCollider2D cachedCircleCollider;
        private BoxCollider2D cachedBoxCollider;

        private bool baselineCaptured;
        private Vector3 initialVisualLocalScale = Vector3.one;
        private float initialCircleRadius = 0.35f;
        private Vector2 initialBoxSize = Vector2.one;
        private Sprite initialDefaultSprite;
        private string appliedDisplayName;
        private float appliedSpriteScale = 1f;

        public string AppliedDisplayName => appliedDisplayName;
        public float AppliedSpriteScale => appliedSpriteScale;
        public Transform VisualTransform => visualTransform;
        public SpriteRenderer TargetSpriteRenderer => targetSpriteRenderer;

        private void Awake()
        {
            CacheComponentsAndBaseline();
        }

        private void Start()
        {
            ApplyActiveTheme();
        }

        public void ConfigurePrefabReferences(TargetKind kind, string id, Transform visTr, SpriteRenderer sr)
        {
            targetKind = kind;
            fallbackId = id;
            visualTransform = visTr;
            targetSpriteRenderer = sr;
        }

        public void ApplyActiveTheme()
        {
            ApplyTheme(GameModeController.CurrentTheme);
        }

        public void ApplyTheme(ThemeData theme)
        {
            CacheComponentsAndBaseline();

            if (theme == null)
            {
                return;
            }

            TargetKind resolvedKind = ResolveTargetKind();
            switch (resolvedKind)
            {
                case TargetKind.Unit:
                    ApplyUnitTheme(theme);
                    break;
                case TargetKind.Building:
                    ApplyBuildingTheme(theme);
                    break;
                case TargetKind.ResourceNode:
                    ApplyResourceNodeTheme(theme);
                    break;
                default:
                    ApplyGenericThemeIfPossible(theme);
                    break;
            }
        }

        private void ApplyUnitTheme(ThemeData theme)
        {
            string unitId = cachedUnit != null && cachedUnit.Data != null
                ? cachedUnit.Data.Id
                : fallbackId;
            UnitType unitType = cachedUnit != null && cachedUnit.Data != null
                ? cachedUnit.Data.unitType
                : UnitType.None;

            if (!theme.TryGetUnitVisual(unitId, unitType, out UnitVisual visual) || visual == null)
            {
                Debug.LogWarning($"[ThemeApplier] Unit visual mapping not found in theme '{theme.themeName}' for id='{unitId}' ({unitType}). Keeping default visual.");
                ApplyScaleToVisualAndCollider(1f);
                return;
            }

            appliedDisplayName = !string.IsNullOrWhiteSpace(visual.displayName)
                ? visual.displayName
                : (cachedUnit != null && cachedUnit.Data != null ? cachedUnit.Data.unitName : gameObject.name);

            Sprite resolvedSprite = visual.sprite;
            if (resolvedSprite == null)
            {
                Debug.LogWarning($"[ThemeApplier] Sprite is null in theme '{theme.themeName}' for unit '{visual.unitId}' ({appliedDisplayName}). Falling back to default sprite.");
                resolvedSprite = initialDefaultSprite != null
                    ? initialDefaultSprite
                    : (cachedUnit != null && cachedUnit.Data != null ? cachedUnit.Data.sprite : null);
            }

            if (targetSpriteRenderer != null && resolvedSprite != null)
            {
                targetSpriteRenderer.sprite = resolvedSprite;
            }

            if (cachedUnit != null)
            {
                cachedUnit.SetThemeOverrides(
                    appliedDisplayName,
                    visual.sprite, // null keeps default sprite in Unit.ApplyTeamColor
                    visual.redTeamSprite,
                    visual.hudPortrait);

                // Birim tema uygulanmadan önce seçildiyse HUD eski (varsayılan) ikonu gösterirdi
                if (SelectionManager.Instance != null)
                {
                    SelectionManager.Instance.NotifySelectedVisualChanged(cachedUnit);
                }
            }

            if (cachedMovement != null)
            {
                cachedMovement.ConfigureFacing(visual.facingMode, visual.spriteForwardAngleOffset, visualTransform);
            }

            float scale = visual.spriteScale > 0.01f ? visual.spriteScale : 1f;
            ApplyScaleToVisualAndCollider(scale);
        }

        private void ApplyBuildingTheme(ThemeData theme)
        {
            string buildingId = cachedBuilding != null && cachedBuilding.Data != null
                ? cachedBuilding.Data.Id
                : fallbackId;
            BuildingType buildingType = cachedBuilding != null && cachedBuilding.Data != null
                ? cachedBuilding.Data.buildingType
                : BuildingType.None;

            if (!theme.TryGetBuildingVisual(buildingId, buildingType, out BuildingVisual visual) || visual == null)
            {
                Debug.LogWarning($"[ThemeApplier] Building visual mapping not found in theme '{theme.themeName}' for id='{buildingId}' ({buildingType}). Keeping default visual.");
                ApplyScaleToVisualAndCollider(1f);
                return;
            }

            appliedDisplayName = !string.IsNullOrWhiteSpace(visual.displayName)
                ? visual.displayName
                : (cachedBuilding != null && cachedBuilding.Data != null ? cachedBuilding.Data.buildingName : gameObject.name);

            Sprite resolvedSprite = visual.sprite;
            if (resolvedSprite == null)
            {
                Debug.LogWarning($"[ThemeApplier] Sprite is null in theme '{theme.themeName}' for building '{visual.buildingId}' ({appliedDisplayName}). Falling back to default sprite.");
                resolvedSprite = initialDefaultSprite != null
                    ? initialDefaultSprite
                    : (cachedBuilding != null && cachedBuilding.Data != null ? cachedBuilding.Data.sprite : null);
            }

            if (targetSpriteRenderer != null && resolvedSprite != null)
            {
                targetSpriteRenderer.sprite = resolvedSprite;
            }

            float scale = visual.spriteScale > 0.01f ? visual.spriteScale : 1f;
            if (cachedBuilding != null)
            {
                cachedBuilding.SetThemeOverrides(appliedDisplayName, visual.sprite, visual.hudIcon, scale);

                if (SelectionManager.Instance != null)
                {
                    SelectionManager.Instance.NotifySelectedVisualChanged(cachedBuilding);
                }
            }

            ApplyScaleToVisualAndCollider(scale, applyTransformScaleOnRootIfNoChild: cachedBuilding == null);
        }

        private void ApplyResourceNodeTheme(ThemeData theme)
        {
            ResourceType resType = cachedResourceNode != null ? cachedResourceNode.ResourceType : ResourceType.Wood;
            float scale = 1f;

            if (theme.TryGetResourceVisual(resType, out ResourceNodeVisual visual) && visual != null)
            {
                appliedDisplayName = !string.IsNullOrWhiteSpace(visual.displayName) ? visual.displayName : resType.ToString();
                scale = visual.spriteScale > 0.01f ? visual.spriteScale : 1f;
            }
            else
            {
                appliedDisplayName = resType.ToString();
            }

            Sprite themedSprite = theme.GetResourceSprite(resType);
            if (themedSprite == null)
            {
                Debug.LogWarning($"[ThemeApplier] Sprite is null in theme '{theme.themeName}' for resource node '{resType}'. Falling back to default sprite.");
                themedSprite = initialDefaultSprite;
            }

            if (targetSpriteRenderer != null && themedSprite != null)
            {
                targetSpriteRenderer.sprite = themedSprite;
            }

            ApplyScaleToVisualAndCollider(scale, applyTransformScaleOnRootIfNoChild: true);
        }

        private void ApplyGenericThemeIfPossible(ThemeData theme)
        {
            if (!string.IsNullOrWhiteSpace(fallbackId))
            {
                if (theme.TryGetUnitVisual(fallbackId, UnitType.None, out UnitVisual uVis) && uVis != null)
                {
                    appliedDisplayName = uVis.displayName;
                    if (uVis.sprite != null && targetSpriteRenderer != null)
                    {
                        targetSpriteRenderer.sprite = uVis.sprite;
                    }
                    else if (uVis.sprite == null)
                    {
                        Debug.LogWarning($"[ThemeApplier] Sprite is null in theme '{theme.themeName}' for '{fallbackId}'. Keeping default sprite.");
                    }
                    ApplyScaleToVisualAndCollider(uVis.spriteScale > 0.01f ? uVis.spriteScale : 1f, applyTransformScaleOnRootIfNoChild: true);
                    return;
                }

                if (theme.TryGetBuildingVisual(fallbackId, BuildingType.None, out BuildingVisual bVis) && bVis != null)
                {
                    appliedDisplayName = bVis.displayName;
                    if (bVis.sprite != null && targetSpriteRenderer != null)
                    {
                        targetSpriteRenderer.sprite = bVis.sprite;
                    }
                    else if (bVis.sprite == null)
                    {
                        Debug.LogWarning($"[ThemeApplier] Sprite is null in theme '{theme.themeName}' for '{fallbackId}'. Keeping default sprite.");
                    }
                    ApplyScaleToVisualAndCollider(bVis.spriteScale > 0.01f ? bVis.spriteScale : 1f, applyTransformScaleOnRootIfNoChild: true);
                }
            }
        }

        public void ApplyScaleToVisualAndCollider(float spriteScale, bool applyTransformScaleOnRootIfNoChild = false)
        {
            CacheComponentsAndBaseline();
            float clampedScale = Mathf.Max(0.1f, spriteScale);
            appliedSpriteScale = clampedScale;

            if (visualTransform != null && visualTransform != transform)
            {
                visualTransform.localScale = initialVisualLocalScale * clampedScale;
            }
            else if (applyTransformScaleOnRootIfNoChild)
            {
                transform.localScale = initialVisualLocalScale * clampedScale;
            }

            if (cachedCircleCollider != null)
            {
                cachedCircleCollider.radius = initialCircleRadius * clampedScale;
            }

            if (cachedBoxCollider != null)
            {
                cachedBoxCollider.size = initialBoxSize * clampedScale;
            }
        }

        private TargetKind ResolveTargetKind()
        {
            if (targetKind != TargetKind.Auto)
            {
                return targetKind;
            }

            if (cachedUnit != null) return TargetKind.Unit;
            if (cachedBuilding != null) return TargetKind.Building;
            if (cachedResourceNode != null) return TargetKind.ResourceNode;
            return TargetKind.Auto;
        }

        private void CacheComponentsAndBaseline()
        {
            if (cachedUnit == null) cachedUnit = GetComponent<Unit>();
            if (cachedMovement == null) cachedMovement = GetComponent<UnitMovement>();
            if (cachedBuilding == null) cachedBuilding = GetComponent<Building>();
            if (cachedResourceNode == null) cachedResourceNode = GetComponent<ResourceNode>();
            if (cachedCircleCollider == null) cachedCircleCollider = GetComponent<CircleCollider2D>();
            if (cachedBoxCollider == null) cachedBoxCollider = GetComponent<BoxCollider2D>();

            if (visualTransform == null)
            {
                if (cachedUnit != null && cachedUnit.VisualTransform != null)
                {
                    visualTransform = cachedUnit.VisualTransform;
                }
                else
                {
                    Transform foundVisual = transform.Find("Visual");
                    if (foundVisual != null)
                    {
                        visualTransform = foundVisual;
                    }
                }
            }

            if (targetSpriteRenderer == null)
            {
                if (cachedUnit != null && cachedUnit.MainSpriteRenderer != null)
                {
                    targetSpriteRenderer = cachedUnit.MainSpriteRenderer;
                }
                else if (cachedBuilding != null && cachedBuilding.MainSpriteRenderer != null)
                {
                    targetSpriteRenderer = cachedBuilding.MainSpriteRenderer;
                }
                else if (visualTransform != null)
                {
                    targetSpriteRenderer = visualTransform.GetComponent<SpriteRenderer>();
                }

                if (targetSpriteRenderer == null)
                {
                    targetSpriteRenderer = GetComponent<SpriteRenderer>();
                }
            }

            if (!baselineCaptured)
            {
                baselineCaptured = true;
                Transform scaleRef = (visualTransform != null && visualTransform != transform) ? visualTransform : transform;
                initialVisualLocalScale = scaleRef.localScale;
                if (initialVisualLocalScale.sqrMagnitude < 0.0001f)
                {
                    initialVisualLocalScale = Vector3.one;
                }

                if (cachedCircleCollider != null)
                {
                    initialCircleRadius = cachedCircleCollider.radius > 0.001f ? cachedCircleCollider.radius : 0.35f;
                }

                if (cachedBoxCollider != null)
                {
                    initialBoxSize = cachedBoxCollider.size.sqrMagnitude > 0.0001f ? cachedBoxCollider.size : Vector2.one;
                }

                if (targetSpriteRenderer != null && targetSpriteRenderer.sprite != null)
                {
                    initialDefaultSprite = targetSpriteRenderer.sprite;
                }
                else if (cachedUnit != null && cachedUnit.Data != null)
                {
                    initialDefaultSprite = cachedUnit.Data.sprite;
                }
                else if (cachedBuilding != null && cachedBuilding.Data != null)
                {
                    initialDefaultSprite = cachedBuilding.Data.sprite;
                }
            }
        }
    }
}

