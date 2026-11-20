using System;
using System.Collections.Generic;
using RTS.Core;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// ActionPlan'in Unity tarafındaki yapısal (şema) doğrulaması: ai/agent/schemas/action_plan.schema.json'un C# aynası.
    /// Gateway planı zaten şemaya göre doğrular; Unity yine de güvenmez (savunma derinliği) ve şemaya uymayan
    /// aksiyonları oyuncuya bile göstermeden reddeder. Oyun kuralı doğrulaması (kaynak, bina, nüfus, hedefin görünürlüğü,
    /// boşta işçi) ayrıca onay anında <see cref="GameActionValidator"/> tarafından yapılır.
    /// </summary>
    public static class AiPlanSchema
    {
        /// <summary>Şemadaki ve gateway'deki varsayılan maxItems (ai/agent/schemas/action_plan.schema.json ile aynı).</summary>
        public const int DefaultMaxActions = 8;
        public const int AbsoluteMaxActions = 8;

        private static int maxActions = DefaultMaxActions;

        /// <summary>
        /// Plan başına en fazla aksiyon. ChatPanelController Inspector'dan ayarlar (1..8). Gateway şeması da 8'dir;
        /// Unity'de daha küçük bir değer verilirse fazladan gelen maddeler kartta gösterilmeden reddedilir.
        /// </summary>
        public static int MaxActions
        {
            get => maxActions;
            set => maxActions = Mathf.Clamp(value, 1, AbsoluteMaxActions);
        }
        public const int MaxReasonLength = 250;
        public const int MaxSummaryLength = 400;

        /// <summary>
        /// İzinli aksiyonlar (beyaz liste). Oyuncu kontrolü oda ayarı (aiExec) ve madde madde onayla sağlanır;
        /// listede olmayan her tür bu katmanda, gateway şemasında ve LLM çıktı şemasında reddedilir.
        /// JSON Schema (action_plan.schema.json), gateway doğrulaması ve bu liste birebir aynıdır.
        /// </summary>
        public static readonly string[] ActionTypes = { "TRAIN_UNIT", "BUILD", "MOVE_GROUP", "RESEARCH", "ATTACK", "GATHER", "REPAIR", "DEMOLISH" };
        public static readonly string[] UnitTypes = { "Worker", "Spearman", "Archer", "Cavalry" };
        public static readonly string[] CombatUnitTypes = { "Spearman", "Archer", "Cavalry" };
        // Wall = tek 1x1 segment, Farm = tek 1x1 tarla (BuildingType değil; GameCommands.RequestPlaceFarm ile kurulur)
        public static readonly string[] BuildingTypes = { "House", "Barracks", "Stable", "Blacksmith", "Mine", "DefenseTower", "Wall", "HealthCenter", "Farm" };
        public const string FarmBuildingId = "Farm";
        /// <summary>REPAIR: hasarlı kendi binası (Town Center dahil; tarla bina değildir).</summary>
        public static readonly string[] RepairBuildingTypes = { "TownCenter", "House", "Barracks", "Stable", "Blacksmith", "Mine", "DefenseTower", "Wall", "HealthCenter" };
        /// <summary>DEMOLISH: Town Center yıkılamaz (BuildingMaintenanceRules.CanDemolishType).</summary>
        public static readonly string[] DemolishBuildingTypes = { "House", "Barracks", "Stable", "Blacksmith", "Mine", "DefenseTower", "Wall", "HealthCenter" };
        public static readonly string[] TechLines = { "weapon", "armor", "wall" };
        public static readonly string[] Zones = { "NorthWest", "North", "NorthEast", "West", "Center", "East", "SouthWest", "South", "SouthEast" };
        public static readonly string[] ResourceTypes = { "Wood", "Food", "Gold" };

        /// <summary>ATTACK hedef türü: görünür bir düşman birim veya bina türü (boş = bölgedeki herhangi bir görünür hedef).</summary>
        public static readonly string[] TargetTypes =
        {
            "Worker", "Spearman", "Archer", "Cavalry",
            "TownCenter", "House", "Barracks", "Stable", "Blacksmith", "Mine", "DefenseTower", "Wall", "HealthCenter"
        };

        public struct Rejection
        {
            public AiAction Action;
            public string Reason;
        }

        private static string CountError(int count)
        {
            if (count < GameActionValidator.MinTrainCount || count > GameActionValidator.MaxTrainCount)
                return $"Invalid unit count ({count}). Must be between {GameActionValidator.MinTrainCount} and {GameActionValidator.MaxTrainCount}.";
            return null;
        }

        /// <summary>Tek bir aksiyonu şemaya göre doğrular. Geçerliyse null, değilse İngilizce ret nedeni döner.</summary>
        public static string ValidateAction(AiAction a)
        {
            if (a == null) return "Empty action.";
            if (Array.IndexOf(ActionTypes, a.action_type) < 0) return $"Unknown action type '{a.action_type}'.";
            if (a.reason != null && a.reason.Length > MaxReasonLength) return "Reason is too long.";

            switch (a.action_type)
            {
                case "TRAIN_UNIT":
                    if (Array.IndexOf(UnitTypes, a.unit_type) < 0) return $"Unknown unit type '{a.unit_type}'.";
                    return CountError(a.count);
                case "BUILD":
                    if (Array.IndexOf(BuildingTypes, a.building_type) < 0) return $"Unknown building type '{a.building_type}'.";
                    break;
                case "RESEARCH":
                    if (Array.IndexOf(TechLines, a.tech_line) < 0) return $"Unknown upgrade line '{a.tech_line}'.";
                    break;
                case "MOVE_GROUP":
                    if (Array.IndexOf(Zones, a.target_zone) < 0) return $"Unknown target zone '{a.target_zone}'.";
                    if (!string.IsNullOrEmpty(a.unit_type) && Array.IndexOf(UnitTypes, a.unit_type) < 0)
                        return $"Unknown unit type '{a.unit_type}'.";
                    break;
                case "ATTACK":
                    if (Array.IndexOf(Zones, a.target_zone) < 0) return $"Unknown target zone '{a.target_zone}'.";
                    if (!string.IsNullOrEmpty(a.unit_type) && Array.IndexOf(UnitTypes, a.unit_type) < 0)
                        return $"Unknown unit type '{a.unit_type}'.";
                    if (!string.IsNullOrEmpty(a.target_type) && Array.IndexOf(TargetTypes, a.target_type) < 0)
                        return $"Unknown target type '{a.target_type}'.";
                    return CountError(a.count);
                case "GATHER":
                    if (Array.IndexOf(ResourceTypes, a.resource_type) < 0) return $"Unknown resource type '{a.resource_type}'.";
                    return CountError(a.count);
                case "REPAIR":
                    if (Array.IndexOf(RepairBuildingTypes, a.building_type) < 0) return $"Unknown building type '{a.building_type}'.";
                    break;
                case "DEMOLISH":
                    if (a.building_type == "TownCenter") return "The Town Center cannot be demolished.";
                    if (Array.IndexOf(DemolishBuildingTypes, a.building_type) < 0) return $"Unknown building type '{a.building_type}'.";
                    break;
            }
            return null;
        }

        /// <summary>Planı süzer: geçerli aksiyonlar <paramref name="valid"/>'e, geçersizler ret listesine girer.</summary>
        public static List<Rejection> Filter(AiActionPlan plan, List<AiAction> valid)
        {
            List<Rejection> rejected = new List<Rejection>();
            valid.Clear();
            if (plan == null || plan.actions == null) return rejected;

            for (int i = 0; i < plan.actions.Length; i++)
            {
                string error = i >= MaxActions ? $"Plan has more than {MaxActions} actions." : ValidateAction(plan.actions[i]);
                if (error == null) valid.Add(plan.actions[i]);
                else rejected.Add(new Rejection { Action = plan.actions[i], Reason = error });
            }
            return rejected;
        }

        public static UnitType ToUnitType(string s) => Enum.TryParse(s, out UnitType t) ? t : UnitType.None;

        public static BuildingType ToBuildingType(string s) => Enum.TryParse(s, out BuildingType t) ? t : BuildingType.None;

        public static bool TryToResourceType(string s, out ResourceType type) => Enum.TryParse(s, out type) && Array.IndexOf(ResourceTypes, s) >= 0;

        public static bool IsCombatUnit(UnitType t) => t == UnitType.Spearman || t == UnitType.Archer || t == UnitType.Cavalry;

        public static bool TryToUpgradeLine(string s, out UpgradeLine line)
        {
            switch (s)
            {
                case "weapon": line = UpgradeLine.Weapon; return true;
                case "armor": line = UpgradeLine.Armor; return true;
                case "wall": line = UpgradeLine.Wall; return true;
                default: line = UpgradeLine.Weapon; return false;
            }
        }
    }
}
