using System.Collections.Generic;
using System.Text;
using Photon.Pun;
using RTS.Buildings;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
using RTS.Localization;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// AI Gateway'e gönderilen güvenli anlık görüntüyü (AiSafeSnapshot) kurar.
    /// Güvenlik sınırı burasıdır (Tutorial 6, "filter before the model"):
    ///  - Kendi ekonomimiz, birimlerimiz, binalarımız ve yükseltmelerimiz eklenir.
    ///  - Düşman bilgisi YALNIZCA VisibilityService'in o an görünür dediği birim/binalardan gelir.
    ///  - Rakibin kaynakları, teknolojisi, sisteki birimleri ve keşfedilmemiş harita hiçbir zaman eklenmez.
    /// </summary>
    public static class AiSnapshotBuilder
    {
        public static AiSafeSnapshot Build()
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            AiSafeSnapshot s = new AiSafeSnapshot
            {
                match_id = MatchId(),
                game_mode = GameModeController.CurrentModeType == GameMode.SciFi ? "SciFi" : "Medieval",
                ui_language = Loc.IsTurkish ? "tr" : "en",
                game_time_seconds = Mathf.Round(Time.timeSinceLevelLoad),
            };

            Vector2Int mapSize = GridManager.Instance != null ? GridManager.Instance.MapSize : new Vector2Int(64, 64);
            s.map_size = new AiMapSize { x = Mathf.Max(1, mapSize.x), y = Mathf.Max(1, mapSize.y) };

            ResourceManager rm = ResourceManager.Instance;
            if (rm != null)
            {
                s.resources = new AiResources { wood = Mathf.Max(0, rm.Wood), food = Mathf.Max(0, rm.Food), gold = Mathf.Max(0, rm.Gold) };
                s.population = new AiPopulation
                {
                    current = Mathf.Max(0, rm.CurrentPopulation),
                    max = Mathf.Max(0, rm.MaxPopulation),
                    queued = Mathf.Max(0, Building.GetQueuedPopulation(localId))
                };
            }

            s.own_units = BuildOwnUnits(localId);
            s.own_buildings = BuildOwnBuildings(localId, out string baseRegion);
            s.base_region = baseRegion;
            s.visible_enemies = BuildVisibleEnemies(localId);
            s.visible_enemy_buildings = BuildVisibleEnemyBuildings(localId);
            s.tech = BuildTech(localId);
            s.recent_events = AiEventRecorder.Instance != null ? AiEventRecorder.Instance.GetRecent() : new AiRecentEvent[0];
            return s;
        }

        // ------------------------------------------------------------------------------------- yardımcılar

        public static string RegionOf(Vector2Int cell)
        {
            Vector2Int size = GridManager.Instance != null ? GridManager.Instance.MapSize : new Vector2Int(64, 64);
            return VisibilityService.ComputeRegionName(cell, size);
        }

        /// <summary>Oda adı gateway'in kabul ettiği karakterlere ([A-Za-z0-9_-], en fazla 64) indirgenir.</summary>
        public static string SanitizeMatchId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "offline";
            StringBuilder sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
                    sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_')
                    sb.Append('_');
                if (sb.Length >= 64) break;
            }
            return sb.Length > 0 ? sb.ToString() : "match";
        }

        /// <summary>Karar kayıtları ve gateway oturumu için temizlenmiş maç kimliği (oda kodu veya "offline").</summary>
        public static string CurrentMatchId() => MatchId();

        private static string MatchId()
        {
            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && PhotonNetwork.CurrentRoom != null)
                return SanitizeMatchId(PhotonNetwork.CurrentRoom.Name);
            return "offline";
        }

        private static string Clamp80(string s) => string.IsNullOrEmpty(s) ? string.Empty : (s.Length > 80 ? s.Substring(0, 80) : s);

        private static string UnitDisplay(UnitType type)
        {
            ThemeData theme = GameModeController.CurrentTheme;
            return Clamp80(theme != null ? theme.GetUnitDisplayName(type, type.ToString()) : type.ToString());
        }

        private static string BuildingDisplay(BuildingType type)
        {
            ThemeData theme = GameModeController.CurrentTheme;
            return Clamp80(theme != null ? theme.GetBuildingDisplayName(type, type.ToString()) : type.ToString());
        }

        private static bool IsKnownUnit(UnitType t) =>
            t == UnitType.Worker || t == UnitType.Spearman || t == UnitType.Archer || t == UnitType.Cavalry;

        private static bool IsKnownBuilding(BuildingType t) => t != BuildingType.None;

        private static AiUnitGroup[] BuildOwnUnits(int localId)
        {
            Dictionary<string, AiUnitGroup> groups = new Dictionary<string, AiUnitGroup>();
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || u.Data == null || !IsKnownUnit(u.Data.unitType)) continue;
                string region = RegionOf(u.GridCell);
                string key = u.Data.unitType + "@" + region;
                if (!groups.TryGetValue(key, out AiUnitGroup g))
                {
                    g = new AiUnitGroup { type = u.Data.unitType.ToString(), display_name = UnitDisplay(u.Data.unitType), region = region };
                    groups[key] = g;
                }
                g.count++;
                if (u.State == UnitState.Idle) g.idle++;
                if (UnitHealSeeker.IsUnitBusyHealing(u)) g.healing++;
                else if (HealthCenterRules.IsBelowThreshold(u.CurrentHealth, u.MaxHealth)) g.wounded++;
            }
            return new List<AiUnitGroup>(groups.Values).ToArray();
        }

        private static AiBuildingGroup[] BuildOwnBuildings(int localId, out string baseRegion)
        {
            baseRegion = "Unknown";
            Dictionary<BuildingType, AiBuildingGroup> groups = new Dictionary<BuildingType, AiBuildingGroup>();
            Dictionary<BuildingType, int> repairTargetPct = new Dictionary<BuildingType, int>();
            IReadOnlyList<Building> buildings = Building.GetBuildingsByOwner(localId);
            for (int i = 0; i < buildings.Count; i++)
            {
                Building b = buildings[i];
                if (b == null || !b.IsAlive || b.Data == null || !IsKnownBuilding(b.Data.buildingType)) continue;
                BuildingType t = b.Data.buildingType;
                if (!groups.TryGetValue(t, out AiBuildingGroup g))
                {
                    g = new AiBuildingGroup { type = t.ToString(), display_name = BuildingDisplay(t), region = RegionOf(b.GridCell) };
                    groups[t] = g;
                }
                g.count++;
                if (!b.IsConstructed) g.under_construction++;
                g.queued_units += b.TrainingQueue.Count;
                if (b.IsConstructed)
                {
                    int hpPct = b.MaxHealth > 0 ? Mathf.Clamp(b.CurrentHealth * 100 / b.MaxHealth, 0, 100) : 100;
                    if (b.IsBeingRepaired) g.repairing++;
                    else if (b.IsBeingDemolished) g.demolishing++;
                    else if (b.IsDamaged && !b.IsOnFire)
                    {
                        // REPAIR aksiyonu bu türün EN hasarlı binasını seçer (AiPlanExecutor); ücreti o binanınki
                        if (!repairTargetPct.TryGetValue(t, out int bestPct) || hpPct < bestPct)
                        {
                            repairTargetPct[t] = hpPct;
                            ResourceCost c = b.RepairCost;
                            g.repair_cost = new AiResources { wood = c.Wood, food = c.Food, gold = c.Gold };
                        }
                        g.damaged++;
                    }
                    g.min_hp_pct = Mathf.Min(g.min_hp_pct, hpPct);
                }
                if (t == BuildingType.TownCenter) baseRegion = RegionOf(b.GridCell);
            }
            return new List<AiBuildingGroup>(groups.Values).ToArray();
        }

        /// <summary>VisibilityService.GetVisibleEnemies zaten sisi uygular (yalnızca Visible hücreler).</summary>
        private static AiEnemyGroup[] BuildVisibleEnemies(int localId)
        {
            if (VisibilityService.Instance == null) return new AiEnemyGroup[0];
            List<VisibleEnemySummary> visible = VisibilityService.Instance.GetVisibleEnemies(localId);
            List<AiEnemyGroup> result = new List<AiEnemyGroup>(visible.Count);
            for (int i = 0; i < visible.Count && result.Count < 64; i++)
            {
                if (!IsKnownUnit(visible[i].UnitType) || visible[i].Count <= 0) continue;
                result.Add(new AiEnemyGroup
                {
                    type = visible[i].UnitType.ToString(),
                    display_name = UnitDisplay(visible[i].UnitType),
                    count = visible[i].Count,
                    region = string.IsNullOrEmpty(visible[i].RegionName) ? "Unknown" : visible[i].RegionName
                });
            }
            return result.ToArray();
        }

        private static AiEnemyGroup[] BuildVisibleEnemyBuildings(int localId)
        {
            if (VisibilityService.Instance == null) return new AiEnemyGroup[0];
            List<Building> visible = VisibilityService.Instance.GetVisibleEnemyBuildings(localId);
            Dictionary<string, AiEnemyGroup> groups = new Dictionary<string, AiEnemyGroup>();
            for (int i = 0; i < visible.Count; i++)
            {
                Building b = visible[i];
                if (b == null || b.Data == null || !IsKnownBuilding(b.Data.buildingType)) continue;
                string region = RegionOf(b.GridCell);
                string key = b.Data.buildingType + "@" + region;
                if (!groups.TryGetValue(key, out AiEnemyGroup g))
                {
                    g = new AiEnemyGroup { type = b.Data.buildingType.ToString(), display_name = BuildingDisplay(b.Data.buildingType), region = region };
                    groups[key] = g;
                }
                g.count++;
            }
            List<AiEnemyGroup> list = new List<AiEnemyGroup>(groups.Values);
            if (list.Count > 64) list.RemoveRange(64, list.Count - 64);
            return list.ToArray();
        }

        private static AiTechStatus BuildTech(int localId)
        {
            ResearchManager research = ResearchManager.Instance;
            AiTechStatus t = new AiTechStatus();
            if (research == null) return t;

            t.weapon_level = Mathf.Clamp(research.GetWeaponLevel(localId), 0, UpgradeCatalog.MaxWeaponLevel);
            t.armor_level = Mathf.Clamp(research.GetArmorLevel(localId), 0, UpgradeCatalog.MaxArmorLevel);
            t.wall_level = Mathf.Clamp(research.GetUpgradeLevel(localId, UpgradeLine.Wall), 0, WallRules.MaxLevel);
            if (research.IsResearching)
            {
                t.researching = research.ActiveTech.ToString();
                t.research_progress = Mathf.Clamp01(research.ResearchProgressNormalized);
            }

            List<string> done = new List<string>();
            foreach (TechType tech in research.GetResearchedTechs(localId))
            {
                if (done.Count < 16) done.Add(tech.ToString());
            }
            t.researched = done.ToArray();
            return t;
        }
    }
}
