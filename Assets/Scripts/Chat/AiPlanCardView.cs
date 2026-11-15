using System;
using System.Collections.Generic;
using System.Text;
using RTS.AI;
using RTS.Core;
using RTS.Localization;
using RTS.Resources;
using RTS.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.Chat
{
    /// <summary>
    /// AI planını oyuncuya gösteren onay kartı (Assets/Prefabs/UI/AiPlanCard.prefab) - Tutorial 5 "Human-in-the-loop".
    /// Aksiyonlar, maliyetleri (Unity'nin kendi kataloğundan hesaplanır, LLM'e güvenilmez), ön kontrol uyarıları ve
    /// güven değeri gösterilir. ONAYLA / REDDET'ten biri seçilene kadar hiçbir oyun durumu değişmez; karar bir kez verilir.
    /// </summary>
    public class AiPlanCardView : MonoBehaviour
    {
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text bodyText;
        [SerializeField] private TMP_Text footerText;
        [SerializeField] private Button approveButton;
        [SerializeField] private Button rejectButton;
        [SerializeField] private TMP_Text resultText;

        private bool decided;

        public void Bind(TMP_Text title, TMP_Text body, TMP_Text footer, Button approve, Button reject, TMP_Text result)
        {
            titleText = title;
            bodyText = body;
            footerText = footer;
            approveButton = approve;
            rejectButton = reject;
            resultText = result;
        }

        public void Show(IList<AiAction> actions, IList<string> warnings, float confidence, bool limited, Action onApprove, Action onReject)
        {
            decided = false;
            Loc.SetText(titleText, Loc.T("AI Plan - waiting for your approval"));

            string muted = ColorUtility.ToHtmlStringRGB(UITheme.TextMuted);
            string warn = ColorUtility.ToHtmlStringRGB(UITheme.Warning);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < actions.Count; i++)
            {
                AiAction a = actions[i];
                if (i > 0) sb.Append('\n');
                sb.Append($"<b>[{i + 1}]</b> <noparse>{Describe(a)}</noparse>");
                string cost = CostText(a);
                if (!string.IsNullOrEmpty(cost)) sb.Append($"  <color=#{muted}>{cost}</color>");
                if (!string.IsNullOrEmpty(a.reason))
                    sb.Append($"\n    <size=85%><color=#{muted}><noparse>{a.reason}</noparse></color></size>");
                string w = warnings != null && i < warnings.Count ? warnings[i] : null;
                if (!string.IsNullOrEmpty(w))
                    sb.Append($"\n    <size=85%><color=#{warn}>! <noparse>{Loc.T(w)}</noparse></color></size>");
            }
            bodyText.text = sb.ToString();

            string footer = Loc.F("Confidence: {0}%", Mathf.RoundToInt(Mathf.Clamp01(confidence) * 100f));
            if (limited) footer += "  |  " + Loc.T("limited data");
            Loc.SetText(footerText, footer);

            if (resultText != null) resultText.gameObject.SetActive(false);
            SetButtonLabel(approveButton, Loc.T("Approve"));
            SetButtonLabel(rejectButton, Loc.T("Reject"));
            approveButton.interactable = rejectButton.interactable = true;
            approveButton.gameObject.SetActive(true);
            rejectButton.gameObject.SetActive(true);

            approveButton.onClick.RemoveAllListeners();
            rejectButton.onClick.RemoveAllListeners();
            approveButton.onClick.AddListener(() => Decide(onApprove));
            rejectButton.onClick.AddListener(() => Decide(onReject));
        }

        private void Decide(Action callback)
        {
            if (decided) return; // aynı plan iki kez uygulanamaz
            decided = true;
            approveButton.interactable = rejectButton.interactable = false;
            UIStyler.ReleaseSelection(approveButton.gameObject);
            UIStyler.ReleaseSelection(rejectButton.gameObject);
            callback?.Invoke();
        }

        public void ShowResult(bool approved, IList<AiPlanExecutor.ActionResult> results)
        {
            approveButton.gameObject.SetActive(false);
            rejectButton.gameObject.SetActive(false);
            if (resultText == null) return;

            StringBuilder sb = new StringBuilder();
            if (!approved)
            {
                sb.Append($"<color=#{ColorUtility.ToHtmlStringRGB(UITheme.TextMuted)}>{Loc.T("Plan rejected. No action was taken.")}</color>");
                Loc.SetText(titleText, Loc.T("AI Plan - rejected"));
            }
            else
            {
                Loc.SetText(titleText, Loc.T("AI Plan - approved"));
                string ok = ColorUtility.ToHtmlStringRGB(UITheme.Success);
                string bad = ColorUtility.ToHtmlStringRGB(UITheme.Danger);
                for (int i = 0; i < results.Count; i++)
                {
                    if (i > 0) sb.Append('\n');
                    sb.Append(results[i].Ok
                        ? $"<color=#{ok}>+ <noparse>{Loc.T(results[i].Message)}</noparse></color>"
                        : $"<color=#{bad}>x {Loc.T("Rejected by validator")}: <noparse>{Loc.T(results[i].Message)}</noparse></color>");
                }
            }
            resultText.gameObject.SetActive(true);
            resultText.text = sb.ToString();
        }

        private static void SetButtonLabel(Button b, string text)
        {
            TMP_Text t = b != null ? b.GetComponentInChildren<TMP_Text>(true) : null;
            Loc.SetText(t, text);
        }

        // ------------------------------------------------------------------------------------- metin yardımcıları

        public static string UnitName(string unitType)
        {
            UnitType t = AiPlanSchema.ToUnitType(unitType);
            ThemeData theme = GameModeController.CurrentTheme;
            return Loc.T(theme != null && t != UnitType.None ? theme.GetUnitDisplayName(t, unitType) : unitType);
        }

        public static string BuildingName(string buildingType)
        {
            BuildingType t = AiPlanSchema.ToBuildingType(buildingType);
            ThemeData theme = GameModeController.CurrentTheme;
            string fallback = t == BuildingType.DefenseTower ? DefenseTowerRules.GetDefaultDisplayName(GameModeController.CurrentModeType) : buildingType;
            return Loc.T(theme != null && t != BuildingType.None ? theme.GetBuildingDisplayName(t, fallback) : fallback);
        }

        public static string ZoneName(string zone)
        {
            if (!Loc.IsTurkish) return zone;
            switch (zone)
            {
                case "NorthWest": return "Kuzeybatı";
                case "North": return "Kuzey";
                case "NorthEast": return "Kuzeydoğu";
                case "West": return "Batı";
                case "Center": return "Merkez";
                case "East": return "Doğu";
                case "SouthWest": return "Güneybatı";
                case "South": return "Güney";
                case "SouthEast": return "Güneydoğu";
                default: return zone;
            }
        }

        public static string Describe(AiAction a)
        {
            switch (a.action_type)
            {
                case "TRAIN_UNIT": return Loc.F("Train {0} {1}", a.count, UnitName(a.unit_type));
                case "BUILD": return Loc.F("Build {0}", BuildingName(a.building_type));
                case "RESEARCH":
                    if (AiPlanSchema.TryToUpgradeLine(a.tech_line, out UpgradeLine line))
                        return Loc.F("Research {0}", Loc.T(UpgradeCatalog.GetLineName(line)));
                    return Loc.F("Research {0}", a.tech_line);
                case "MOVE_GROUP":
                    return string.IsNullOrEmpty(a.unit_type)
                        ? Loc.F("Move army to {0}", ZoneName(a.target_zone))
                        : Loc.F("Move {0} to {1}", UnitName(a.unit_type), ZoneName(a.target_zone));
                default: return a.action_type;
            }
        }

        /// <summary>Maliyet Unity kataloğundan hesaplanır (LLM'in yazdığı sayıya güvenilmez).</summary>
        public static string CostText(AiAction a)
        {
            ResourceManager rm = ResourceManager.Instance;
            int w = 0, f = 0, g = 0;
            if (a.action_type == "TRAIN_UNIT" && rm != null)
            {
                UnitData d = rm.GetUnitData(AiPlanSchema.ToUnitType(a.unit_type));
                if (d == null) return string.Empty;
                w = d.woodCost * a.count; f = d.foodCost * a.count; g = d.goldCost * a.count;
            }
            else if (a.action_type == "BUILD" && rm != null)
            {
                BuildingData d = rm.GetBuildingData(AiPlanSchema.ToBuildingType(a.building_type));
                if (d == null) return string.Empty;
                w = d.woodCost; f = d.foodCost; g = d.goldCost;
            }
            else if (a.action_type == "RESEARCH" && AiPlanSchema.TryToUpgradeLine(a.tech_line, out UpgradeLine line))
            {
                int level = RTS.Combat.ResearchManager.Instance != null
                    ? RTS.Combat.ResearchManager.Instance.GetUpgradeLevel(ResourceManager.LocalPlayerActorNumber, line) : 0;
                TechType tech = UpgradeCatalog.GetTech(line, level + 1);
                if (tech == TechType.None) return string.Empty;
                UpgradeCatalog.GetCost(tech, out w, out f, out g);
            }
            else
            {
                return string.Empty;
            }

            List<string> parts = new List<string>(3);
            if (w > 0) parts.Add(w + Loc.Pick("W", "O"));
            if (f > 0) parts.Add(f + Loc.Pick("F", "Y"));
            if (g > 0) parts.Add(g + Loc.Pick("G", "A"));
            return parts.Count > 0 ? "(" + string.Join(" ", parts) + ")" : string.Empty;
        }
    }
}
