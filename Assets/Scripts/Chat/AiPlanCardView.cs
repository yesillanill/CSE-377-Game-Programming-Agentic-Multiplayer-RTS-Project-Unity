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
    /// AI planını oyuncuya gösteren kart (Assets/Prefabs/UI/AiPlanCard.prefab) — Tutorial 5 "human-in-the-loop".
    ///
    /// İki mod (oda ayarı aiExec, maç başında kilitlenir — AiRoomSettings):
    ///  - Danışma (aiExec=false): maddeler yalnızca listelenir; işaret kutucukları ve uygula/reddet butonları gizlidir,
    ///    "Bu odada AI planları yalnızca öneri olarak gösterilir" notu görünür. Kart uygulama yapamaz.
    ///  - Onaylı uygulama (aiExec=true): her madde işaret kutucuğuyla listelenir; varsayılan HİÇBİRİ seçili değildir.
    ///    "Seçilenleri Uygula" en az bir madde seçiliyken aktiftir. Karar bir kez verilir (AiPlanSession).
    /// Maliyetler Unity'nin kendi kataloğundan hesaplanır (LLM'in yazdığı sayıya güvenilmez).
    /// </summary>
    public class AiPlanCardView : MonoBehaviour
    {
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private RectTransform rowsRoot;
        [SerializeField] private GameObject rowTemplate;
        [SerializeField] private GameObject selectRow;
        [SerializeField] private Button selectAllButton;
        [SerializeField] private Button clearButton;
        [SerializeField] private TMP_Text adviceNote;
        [SerializeField] private TMP_Text footerText;
        [SerializeField] private GameObject buttonsRow;
        [SerializeField] private Button applyButton;
        [SerializeField] private Button rejectButton;
        [SerializeField] private Button whyButton;
        [SerializeField] private TMP_Text whyText;
        [SerializeField] private TMP_Text resultText;

        private readonly List<Toggle> toggles = new List<Toggle>();
        private readonly List<TMP_Text> rowTexts = new List<TMP_Text>();
        private readonly List<string> rowBaseTexts = new List<string>();
        private bool decided;

        public void Bind(TMP_Text title, RectTransform rows, GameObject template, GameObject selectRowGo, Button selectAll, Button clear,
            TMP_Text advice, TMP_Text footer, GameObject buttons, Button apply, Button reject, Button why, TMP_Text whyTxt, TMP_Text result)
        {
            titleText = title; rowsRoot = rows; rowTemplate = template; selectRow = selectRowGo; selectAllButton = selectAll;
            clearButton = clear; adviceNote = advice; footerText = footer; buttonsRow = buttons; applyButton = apply;
            rejectButton = reject; whyButton = why; whyText = whyTxt; resultText = result;
        }

        /// <summary>Seçili maddeler (plandaki sırayla).</summary>
        public List<bool> GetSelection()
        {
            List<bool> sel = new List<bool>(toggles.Count);
            for (int i = 0; i < toggles.Count; i++) sel.Add(toggles[i] != null && toggles[i].isOn);
            return sel;
        }

        public void Show(IList<AiAction> actions, IList<string> warnings, float confidence, bool limited, bool executionAllowed,
            string evidence, Action onApply, Action onReject)
        {
            decided = false;
            toggles.Clear();
            rowTexts.Clear();
            rowBaseTexts.Clear();

            Loc.SetText(titleText, executionAllowed
                ? Loc.T("AI Plan - select the items to apply")
                : Loc.T("AI Plan - suggestion"));

            string muted = ColorUtility.ToHtmlStringRGB(UITheme.TextMuted);
            string warn = ColorUtility.ToHtmlStringRGB(UITheme.Warning);
            for (int i = 0; i < actions.Count; i++)
            {
                AiAction a = actions[i];
                GameObject row = Instantiate(rowTemplate, rowsRoot);
                row.name = "Row" + (i + 1);
                row.SetActive(true);

                Toggle t = row.GetComponentInChildren<Toggle>(true);
                if (t != null)
                {
                    // Danışma modunda işaret kutucuğu hiç gösterilmez; onaylı modda varsayılan seçili DEĞİL
                    t.gameObject.SetActive(executionAllowed);
                    t.SetIsOnWithoutNotify(false);
                    t.interactable = executionAllowed;
                    t.onValueChanged.AddListener(_ => RefreshApplyButton());
                }
                toggles.Add(t);

                StringBuilder sb = new StringBuilder();
                sb.Append($"<b>[{i + 1}]</b> <noparse>{Describe(a)}</noparse>");
                string cost = CostText(a);
                if (!string.IsNullOrEmpty(cost)) sb.Append($"  <color=#{muted}>{cost}</color>");
                if (!string.IsNullOrEmpty(a.reason))
                    sb.Append($"\n<size=85%><color=#{muted}><noparse>{a.reason}</noparse></color></size>");
                string w = warnings != null && i < warnings.Count ? warnings[i] : null;
                if (!string.IsNullOrEmpty(w))
                    sb.Append($"\n<size=85%><color=#{warn}>! <noparse>{Loc.T(w)}</noparse></color></size>");

                TMP_Text text = FindRowText(row);
                if (text != null) text.text = sb.ToString();
                rowTexts.Add(text);
                rowBaseTexts.Add(sb.ToString());
            }

            string footer = Loc.F("Confidence: {0}%", Mathf.RoundToInt(Mathf.Clamp01(confidence) * 100f));
            if (limited) footer += "  |  " + Loc.T("limited data");
            Loc.SetText(footerText, footer);

            // Moda göre görünürlük
            if (selectRow != null) selectRow.SetActive(executionAllowed);
            if (adviceNote != null)
            {
                adviceNote.gameObject.SetActive(!executionAllowed);
                Loc.SetText(adviceNote, Loc.T("In this room AI plans are shown as suggestions only."));
            }
            if (applyButton != null) applyButton.gameObject.SetActive(executionAllowed);
            if (rejectButton != null) rejectButton.gameObject.SetActive(executionAllowed);
            if (buttonsRow != null) buttonsRow.SetActive(true); // "Neden?" her iki modda da kullanılabilir
            if (whyText != null)
            {
                whyText.gameObject.SetActive(false);
                whyText.text = $"<noparse>{evidence}</noparse>";
            }
            if (resultText != null) resultText.gameObject.SetActive(false);

            SetLabel(applyButton, Loc.T("Apply Selected"));
            SetLabel(rejectButton, Loc.T("Reject"));
            SetLabel(whyButton, Loc.T("Why?"));
            SetLabel(selectAllButton, Loc.T("Select all"));
            SetLabel(clearButton, Loc.T("Clear"));

            Wire(applyButton, () => Decide(onApply));
            Wire(rejectButton, () => Decide(onReject));
            Wire(whyButton, () => { if (whyText != null) whyText.gameObject.SetActive(!whyText.gameObject.activeSelf); });
            Wire(selectAllButton, () => SetAll(true));
            Wire(clearButton, () => SetAll(false));
            RefreshApplyButton();
        }

        private static TMP_Text FindRowText(GameObject row)
        {
            Transform t = row.transform.Find("Text");
            return t != null ? t.GetComponent<TMP_Text>() : row.GetComponentInChildren<TMP_Text>(true);
        }

        private static void Wire(Button b, Action action)
        {
            if (b == null) return;
            b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() =>
            {
                UIStyler.ReleaseSelection(b.gameObject);
                action();
            });
        }

        private void SetAll(bool value)
        {
            if (decided) return;
            foreach (Toggle t in toggles)
            {
                if (t != null && t.gameObject.activeSelf) t.SetIsOnWithoutNotify(value);
            }
            RefreshApplyButton();
        }

        private void RefreshApplyButton()
        {
            if (applyButton == null) return;
            bool any = false;
            foreach (Toggle t in toggles) any |= t != null && t.isOn;
            applyButton.interactable = !decided && any;
        }

        private void Decide(Action callback)
        {
            if (decided) return; // aynı plan iki kez karara bağlanamaz
            decided = true;
            foreach (Toggle t in toggles) if (t != null) t.interactable = false;
            if (applyButton != null) applyButton.interactable = false;
            if (rejectButton != null) rejectButton.interactable = false;
            if (selectRow != null) selectRow.SetActive(false);
            callback?.Invoke();
        }

        /// <summary>Sonucu satır satır işler: Uygulandı / Validator reddetti (neden) / Seçilmedi.</summary>
        /// <summary>
        /// Madde sonuçlarını gösterir. inProgress = true: sıralı uygulama sürüyor (bekleyen / sırası gelmemiş maddeler
        /// görünür); oturum her ilerlediğinde yeniden çağrılır, son çağrı inProgress = false ile yapılır.
        /// </summary>
        public void ShowResults(bool approved, IReadOnlyList<AiPlanItemResult> results, bool inProgress = false)
        {
            decided = true;
            if (applyButton != null) applyButton.gameObject.SetActive(false);
            if (rejectButton != null) rejectButton.gameObject.SetActive(false);
            if (selectRow != null) selectRow.SetActive(false);

            string ok = ColorUtility.ToHtmlStringRGB(UITheme.Success);
            string bad = ColorUtility.ToHtmlStringRGB(UITheme.Danger);
            string muted = ColorUtility.ToHtmlStringRGB(UITheme.TextMuted);
            string wait = ColorUtility.ToHtmlStringRGB(UITheme.Warning);
            int applied = 0, rejected = 0, waiting = 0;

            for (int i = 0; i < rowTexts.Count; i++)
            {
                string status;
                if (!approved || results == null || i >= results.Count)
                {
                    status = $"<color=#{muted}>{Loc.T("Not applied")}</color>";
                }
                else
                {
                    AiPlanItemResult r = results[i];
                    switch (r.Status)
                    {
                        case AiPlanItemStatus.Applied:
                            applied++;
                            status = $"<color=#{ok}>{Loc.T("Applied")}</color>";
                            break;
                        case AiPlanItemStatus.ValidatorRejected:
                            rejected++;
                            status = $"<color=#{bad}>{Loc.T("Rejected by validator")}: <noparse>{Loc.T(r.Reason ?? string.Empty)}</noparse></color>";
                            break;
                        case AiPlanItemStatus.Blocked:
                            status = $"<color=#{muted}>{Loc.T("Not applied")}</color>";
                            break;
                        case AiPlanItemStatus.Waiting:
                            waiting++;
                            status = $"<color=#{wait}>{Loc.T("Waiting")}: <noparse>{Loc.T(r.Reason ?? string.Empty)}</noparse></color>";
                            break;
                        case AiPlanItemStatus.Pending:
                            waiting++;
                            status = $"<color=#{muted}>{Loc.T("Waiting for its turn")}</color>";
                            break;
                        default:
                            status = $"<color=#{muted}>{Loc.T("Not selected")}</color>";
                            break;
                    }
                }
                if (rowTexts[i] != null) rowTexts[i].text = rowBaseTexts[i] + $"\n<size=90%>{status}</size>";
            }

            Loc.SetText(titleText, !approved ? Loc.T("AI Plan - rejected")
                : inProgress ? Loc.T("AI Plan - applying in order") : Loc.T("AI Plan - applied"));
            if (resultText != null)
            {
                resultText.gameObject.SetActive(true);
                string summary = Loc.F("{0} applied, {1} rejected by validator.", applied, rejected);
                if (inProgress && waiting > 0) summary += " " + Loc.F("{0} waiting.", waiting);
                resultText.text = approved
                    ? summary
                    : $"<color=#{muted}>{Loc.T("Plan rejected. No action was taken.")}</color>";
            }
        }

        private static void SetLabel(Button b, string text)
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
            if (buildingType == AiPlanSchema.FarmBuildingId) return Loc.T(RTS.Farming.FarmManager.FarmDisplayName);
            BuildingType t = AiPlanSchema.ToBuildingType(buildingType);
            ThemeData theme = GameModeController.CurrentTheme;
            string fallback = t == BuildingType.DefenseTower ? DefenseTowerRules.GetDefaultDisplayName(GameModeController.CurrentModeType)
                : t == BuildingType.HealthCenter ? HealthCenterRules.GetDefaultDisplayName(GameModeController.CurrentModeType)
                : buildingType;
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
                case "ATTACK":
                {
                    string target = string.IsNullOrEmpty(a.target_type) ? Loc.T("visible enemies")
                        : AiPlanSchema.ToUnitType(a.target_type) != UnitType.None ? UnitName(a.target_type)
                        : BuildingName(a.target_type);
                    return string.IsNullOrEmpty(a.unit_type)
                        ? Loc.F("Attack {0} in {1} with {2} units", target, ZoneName(a.target_zone), a.count)
                        : Loc.F("Attack {0} in {1} with {2} {3}", target, ZoneName(a.target_zone), a.count, UnitName(a.unit_type));
                }
                case "GATHER":
                    return Loc.F("Send {0} idle workers to gather {1}", a.count, Loc.T(a.resource_type ?? string.Empty));
                case "REPAIR": return Loc.F("Repair the most damaged {0}", BuildingName(a.building_type));
                case "DEMOLISH": return Loc.F("Demolish a {0} (50% refund)", BuildingName(a.building_type));
                default: return a.action_type;
            }
        }

        /// <summary>Tahmini maliyet Unity kataloğundan hesaplanır.</summary>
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
            else if (a.action_type == "BUILD" && a.building_type == AiPlanSchema.FarmBuildingId)
            {
                w = RTS.Farming.FarmManager.PlotWoodCost;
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
            else if (a.action_type == "REPAIR" || a.action_type == "DEMOLISH")
            {
                // Uygulanacak bina AiPlanExecutor ile aynı kuralla seçilir: tamir ücreti / yıkım iadesi (+) gösterilir
                bool repair = a.action_type == "REPAIR";
                RTS.Buildings.Building target = AiPlanExecutor.FindMaintenanceTarget(
                    repair ? BuildingMaintenanceJob.Repair : BuildingMaintenanceJob.Demolish, AiPlanSchema.ToBuildingType(a.building_type), out _);
                if (target == null) return string.Empty;
                ResourceCost c = repair ? target.RepairCost : target.DemolishRefund;
                w = c.Wood; f = c.Food; g = c.Gold;
                if (!repair)
                {
                    List<string> refund = new List<string>(3);
                    if (w > 0) refund.Add(w + Loc.Pick("W", "O"));
                    if (f > 0) refund.Add(f + Loc.Pick("F", "Y"));
                    if (g > 0) refund.Add(g + Loc.Pick("G", "A"));
                    return refund.Count > 0 ? "(+" + string.Join(" ", refund) + ")" : string.Empty;
                }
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
