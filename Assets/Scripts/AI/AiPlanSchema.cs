using System;
using System.Collections.Generic;
using RTS.Core;

namespace RTS.AI
{
    /// <summary>
    /// ActionPlan'in Unity tarafındaki yapısal (şema) doğrulaması: ai/agent/schemas/action_plan.schema.json'un C# aynası.
    /// Gateway planı zaten şemaya göre doğrular; Unity yine de güvenmez (savunma derinliği) ve şemaya uymayan
    /// aksiyonları oyuncuya bile göstermeden reddeder. Oyun kuralı doğrulaması (kaynak, bina, nüfus) ayrıca
    /// onay anında <see cref="GameActionValidator"/> tarafından yapılır.
    /// </summary>
    public static class AiPlanSchema
    {
        public const int MaxActions = 8;
        public const int MaxReasonLength = 250;
        public const int MaxSummaryLength = 400;

        public static readonly string[] ActionTypes = { "TRAIN_UNIT", "BUILD", "MOVE_GROUP", "RESEARCH" };
        public static readonly string[] UnitTypes = { "Worker", "Spearman", "Archer", "Cavalry" };
        public static readonly string[] BuildingTypes = { "House", "Barracks", "Stable", "Blacksmith", "Mine", "DefenseTower" };
        public static readonly string[] TechLines = { "weapon", "armor", "wall" };
        public static readonly string[] Zones = { "NorthWest", "North", "NorthEast", "West", "Center", "East", "SouthWest", "South", "SouthEast" };

        public struct Rejection
        {
            public AiAction Action;
            public string Reason;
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
                    if (a.count < GameActionValidator.MinTrainCount || a.count > GameActionValidator.MaxTrainCount)
                        return $"Invalid unit count ({a.count}). Must be between {GameActionValidator.MinTrainCount} and {GameActionValidator.MaxTrainCount}.";
                    break;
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
