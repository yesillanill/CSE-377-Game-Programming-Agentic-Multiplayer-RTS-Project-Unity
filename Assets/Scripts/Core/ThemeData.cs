using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace RTS.Core
{
    [Serializable]
    public class UnitVisual
    {
        [Tooltip("UnitData.id key (e.g. worker, spearman, archer, cavalry). Must remain unchanged across modes.")]
        public string unitId = "worker";

        [Tooltip("UnitType enum fallback key.")]
        public UnitType unitType = UnitType.Worker;

        [Tooltip("Mode-specific display name shown in HUD, tooltips, and counter labels (e.g. Tank for Cavalry in Sci-Fi).")]
        public string displayName = "Worker";

        [Tooltip("Primary unit world sprite (Assign manually in Inspector for Sci-Fi mode).")]
        public Sprite sprite;

        [Tooltip("Optional red team variant sprite. If null, primary sprite is used with team color marker.")]
        public Sprite redTeamSprite;

        [Tooltip("Optional portrait/icon shown in the HUD selection panel and training buttons. Falls back to sprite if null.")]
        public Sprite hudPortrait;

        [Min(0.1f)]
        [Tooltip("Scale multiplier applied to the unit visual and 2D collider size/radius.")]
        public float spriteScale = 1f;

        [Tooltip("FlipX flips sprite horizontally; RotateToMovement smoothly rotates the Visual child toward movement direction.")]
        public FacingMode facingMode = FacingMode.FlipX;

        [Tooltip("Forward angle offset in degrees for RotateToMovement (0 = sprite faces +X right, -90 = sprite faces +Y up).")]
        public float spriteForwardAngleOffset = 0f;
    }

    [Serializable]
    public class BuildingVisual
    {
        [Tooltip("BuildingData.id key (e.g. towncenter, house, barracks, stable).")]
        public string buildingId = "towncenter";

        [Tooltip("BuildingType enum fallback key.")]
        public BuildingType buildingType = BuildingType.TownCenter;

        [Tooltip("Mode-specific display name shown in HUD and build buttons (e.g. Command Center, Habitat, Armory, Vehicle Bay).")]
        public string displayName = "Town Center";

        [Tooltip("Building world sprite (Assign manually in Inspector for Sci-Fi mode).")]
        public Sprite sprite;

        [Tooltip("Optional HUD icon for build buttons and selection portrait. Falls back to sprite if null.")]
        public Sprite hudIcon;

        [Min(0.1f)]
        [Tooltip("Scale multiplier applied to the building visual and 2D collider size.")]
        public float spriteScale = 1f;
    }

    [Serializable]
    public class ResourceNodeVisual
    {
        public ResourceType resourceType = ResourceType.Wood;
        public string displayName = "Wood";

        [Tooltip("Resource node world sprite (Assign manually in Inspector for Sci-Fi mode).")]
        public Sprite sprite;

        [Min(0.1f)]
        public float spriteScale = 1f;
    }

    [Serializable]
    public class TileMappingEntry
    {
        [Tooltip("Descriptive label (e.g. Grass -> Metal Floor, Water/Rock Obstacle -> Crater/Wall Obstacle).")]
        public string label;

        [Tooltip("Source Medieval TileBase placed in the Game scene Ground or Obstacles tilemap.")]
        public TileBase medievalTile;

        [Tooltip("Replacement Sci-Fi TileBase. If left null, the original Medieval tile is preserved.")]
        public TileBase sciFiTile;

        [Tooltip("True if this mapping belongs to the Obstacles tilemap (never allowed to become null).")]
        public bool isObstacleTile;
    }

    [CreateAssetMenu(fileName = "ThemeData", menuName = "RTS/Theme Data")]
    public class ThemeData : ScriptableObject
    {
        [Header("Theme Identity")]
        public GameMode mode = GameMode.Medieval;
        public string themeName = "Medieval";

        [Header("Unit Visuals (UnitData.id -> Visual)")]
        [Tooltip("Per-unit visual overrides. In Sci-Fi mode, 'cavalry' maps to displayName='Tank' and facingMode=RotateToMovement.")]
        public List<UnitVisual> unitVisuals = new List<UnitVisual>();

        [Header("Building Visuals (BuildingData.id -> Visual)")]
        public List<BuildingVisual> buildingVisuals = new List<BuildingVisual>();

        [Header("Resource Node Visuals (Wood / Food / Gold)")]
        public List<ResourceNodeVisual> resourceNodeVisuals = new List<ResourceNodeVisual>();

        [Header("Resource Node Direct Sprite Slots (Optional Convenience)")]
        public Sprite woodNodeSprite;
        public Sprite foodNodeSprite;
        public Sprite goldNodeSprite;

        [Header("Tilemap Mappings (Medieval Tile -> Sci-Fi Tile)")]
        public List<TileMappingEntry> tileMappings = new List<TileMappingEntry>();

        [Header("Optional HUD Resource Icons")]
        public Sprite woodHudIcon;
        public Sprite foodHudIcon;
        public Sprite goldHudIcon;
        public Sprite populationHudIcon;

        [Header("Disaster Visuals (Fire / Plague)")]
        [Tooltip("Fire tile from the mode palette, drawn on top of burning buildings (Medieval: medievalEnvironment_21_0, Sci-Fi: scifiEnvironment_21_0).")]
        public TileBase fireTile;

        /// <summary>Yangın tile'ının sprite'ı (Tile değilse veya atanmamışsa null).</summary>
        public Sprite FireSprite => fireTile is Tile t ? t.sprite : null;

        public bool TryGetUnitVisual(UnitData unitData, out UnitVisual visual)
        {
            if (unitData != null)
            {
                return TryGetUnitVisual(unitData.Id, unitData.unitType, out visual);
            }
            visual = null;
            return false;
        }

        public bool TryGetUnitVisual(string unitId, UnitType fallbackType, out UnitVisual visual)
        {
            if (unitVisuals != null)
            {
                if (!string.IsNullOrWhiteSpace(unitId))
                {
                    string normalized = unitId.Trim().ToLowerInvariant();
                    for (int i = 0; i < unitVisuals.Count; i++)
                    {
                        UnitVisual candidate = unitVisuals[i];
                        if (candidate != null && !string.IsNullOrWhiteSpace(candidate.unitId) &&
                            string.Equals(candidate.unitId.Trim(), normalized, StringComparison.OrdinalIgnoreCase))
                        {
                            visual = candidate;
                            return true;
                        }
                    }
                }

                if (fallbackType != UnitType.None)
                {
                    for (int i = 0; i < unitVisuals.Count; i++)
                    {
                        UnitVisual candidate = unitVisuals[i];
                        if (candidate != null && candidate.unitType == fallbackType)
                        {
                            visual = candidate;
                            return true;
                        }
                    }
                }
            }

            visual = null;
            return false;
        }

        public bool TryGetUnitVisual(UnitType unitType, out UnitVisual visual)
        {
            return TryGetUnitVisual(unitType != UnitType.None ? unitType.ToString().ToLowerInvariant() : null, unitType, out visual);
        }

        public string GetUnitDisplayName(UnitData data)
        {
            if (data == null) return string.Empty;
            if (TryGetUnitVisual(data, out UnitVisual visual) && !string.IsNullOrWhiteSpace(visual.displayName))
            {
                return visual.displayName;
            }
            return !string.IsNullOrWhiteSpace(data.unitName) ? data.unitName : data.unitType.ToString();
        }

        public string GetUnitDisplayName(UnitType unitType, string fallbackName = null)
        {
            if (TryGetUnitVisual(unitType, out UnitVisual visual) && !string.IsNullOrWhiteSpace(visual.displayName))
            {
                return visual.displayName;
            }
            return !string.IsNullOrWhiteSpace(fallbackName) ? fallbackName : unitType.ToString();
        }

        public bool TryGetBuildingVisual(BuildingData buildingData, out BuildingVisual visual)
        {
            if (buildingData != null)
            {
                return TryGetBuildingVisual(buildingData.Id, buildingData.buildingType, out visual);
            }
            visual = null;
            return false;
        }

        public bool TryGetBuildingVisual(string buildingId, BuildingType fallbackType, out BuildingVisual visual)
        {
            if (buildingVisuals != null)
            {
                if (!string.IsNullOrWhiteSpace(buildingId))
                {
                    string normalized = buildingId.Trim().ToLowerInvariant();
                    for (int i = 0; i < buildingVisuals.Count; i++)
                    {
                        BuildingVisual candidate = buildingVisuals[i];
                        if (candidate != null && !string.IsNullOrWhiteSpace(candidate.buildingId) &&
                            string.Equals(candidate.buildingId.Trim(), normalized, StringComparison.OrdinalIgnoreCase))
                        {
                            visual = candidate;
                            return true;
                        }
                    }
                }

                if (fallbackType != BuildingType.None)
                {
                    for (int i = 0; i < buildingVisuals.Count; i++)
                    {
                        BuildingVisual candidate = buildingVisuals[i];
                        if (candidate != null && candidate.buildingType == fallbackType)
                        {
                            visual = candidate;
                            return true;
                        }
                    }
                }
            }

            visual = null;
            return false;
        }

        public bool TryGetBuildingVisual(BuildingType buildingType, out BuildingVisual visual)
        {
            return TryGetBuildingVisual(buildingType != BuildingType.None ? buildingType.ToString().ToLowerInvariant() : null, buildingType, out visual);
        }

        public string GetBuildingDisplayName(BuildingData data)
        {
            if (data == null) return string.Empty;
            if (TryGetBuildingVisual(data, out BuildingVisual visual) && !string.IsNullOrWhiteSpace(visual.displayName))
            {
                return visual.displayName;
            }
            return !string.IsNullOrWhiteSpace(data.buildingName) ? data.buildingName : data.buildingType.ToString();
        }

        public string GetBuildingDisplayName(BuildingType buildingType, string fallbackName = null)
        {
            if (TryGetBuildingVisual(buildingType, out BuildingVisual visual) && !string.IsNullOrWhiteSpace(visual.displayName))
            {
                return visual.displayName;
            }
            return !string.IsNullOrWhiteSpace(fallbackName) ? fallbackName : buildingType.ToString();
        }

        public bool TryGetResourceVisual(ResourceType resourceType, out ResourceNodeVisual visual)
        {
            if (resourceNodeVisuals != null)
            {
                for (int i = 0; i < resourceNodeVisuals.Count; i++)
                {
                    ResourceNodeVisual candidate = resourceNodeVisuals[i];
                    if (candidate != null && candidate.resourceType == resourceType)
                    {
                        visual = candidate;
                        return true;
                    }
                }
            }

            visual = null;
            return false;
        }

        public Sprite GetResourceSprite(ResourceType resourceType)
        {
            if (TryGetResourceVisual(resourceType, out ResourceNodeVisual visual) && visual.sprite != null)
            {
                return visual.sprite;
            }

            switch (resourceType)
            {
                case ResourceType.Wood:
                    return woodNodeSprite;
                case ResourceType.Food:
                    return foodNodeSprite;
                case ResourceType.Gold:
                    return goldNodeSprite;
                default:
                    return null;
            }
        }

        public bool TryGetMappedTile(TileBase sourceTile, out TileBase replacementTile)
        {
            replacementTile = null;
            if (sourceTile == null || tileMappings == null)
            {
                return false;
            }

            for (int i = 0; i < tileMappings.Count; i++)
            {
                TileMappingEntry entry = tileMappings[i];
                if (entry != null && entry.medievalTile == sourceTile && entry.sciFiTile != null)
                {
                    replacementTile = entry.sciFiTile;
                    return true;
                }
            }

            return false;
        }
    }
}

