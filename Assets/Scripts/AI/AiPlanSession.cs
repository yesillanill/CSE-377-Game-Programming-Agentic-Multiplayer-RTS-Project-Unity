using System;
using System.Collections.Generic;
using RTS.Core;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// Plan maddelerinin uygulanacağı oyun katmanı. Gerçek uygulama <see cref="GameCommandsAiGateway"/>
    /// (GameCommands → GameActionValidator → Photon); testlerde sahte bir uygulama kullanılır.
    /// </summary>
    public interface IAiActionGateway
    {
        /// <summary>Yerel oyuncunun GÜNCEL durumu (kaynak, nüfus, tamamlanmış binalar, araştırmalar).</summary>
        PlayerState CurrentState();

        /// <summary>Şu an bir araştırma sürüyor mu (aynı anda tek araştırma kuralı).</summary>
        bool IsResearching { get; }

        /// <summary>Doğrulamadan geçmiş bir maddeyi oyuncunun komut yolundan uygular.</summary>
        ValidationResult Execute(AiAction action);

        // ---- ATTACK / GATHER doğrulaması için dünya sorguları (yalnızca yerel oyuncunun bilgisi; sis altı görünmez)

        /// <summary>Yerel oyuncunun kullanılabilir savaşçı birim sayısı (filter = None: tüm savaşçılar).</summary>
        int CountCombatUnits(UnitType filter);

        /// <summary>Bölgede VisibilityService'e göre şu an görünür bir düşman hedef (türe göre) var mı.</summary>
        bool TryFindVisibleTarget(string zone, string targetType, out AiTargetInfo target);

        /// <summary>Boşta (Idle) işçi sayısı.</summary>
        int CountIdleWorkers();

        /// <summary>O türde keşfedilmiş (Explored / Visible) ve tükenmemiş kaynak düğümü var mı.</summary>
        bool HasExploredResource(ResourceType type);
    }

    /// <summary>Görünür hedefin doğrulama için gereken özeti.</summary>
    public struct AiTargetInfo
    {
        public int OwnerId;
        public UnityEngine.Vector2Int Cell;
        public bool Alive;
    }

    public enum AiPlanItemStatus { NotSelected, Applied, ValidatorRejected, Blocked }

    public struct AiPlanItemResult
    {
        public AiPlanItemStatus Status;
        public string Reason; // İngilizce (arayüz Loc.T ile çevirir)
    }

    public enum AiPlanDecisionType { FULL_APPROVE, PARTIAL_APPROVE, REJECT, ADVICE_ONLY }

    /// <summary>Değerlendirme için tek karar kaydı (JSONL satırı).</summary>
    [Serializable]
    public class AiPlanDecisionRecord
    {
        public string timestamp;
        public string request_id;
        public string match_id;
        public bool ai_exec;
        public string decision;
        public int plan_action_count;
        public int selected_count;
        public int applied_count;
        public int validator_rejected_count;
        public string[] rejection_reasons = Array.Empty<string>();
        public string[] action_types = Array.Empty<string>();
    }

    /// <summary>
    /// Plan maddelerinin GameActionValidator kurallarıyla doğrulanması (madde başına, verilen duruma karşı).
    /// </summary>
    public static class AiActionRules
    {
        /// <summary>Upgrade hattındaki mevcut kademe, araştırılmış teknolojilerden hesaplanır.</summary>
        public static int CurrentLevel(PlayerState state, UpgradeLine line)
        {
            int level = 0;
            for (int l = 1; l <= UpgradeCatalog.GetMaxLevel(line); l++)
            {
                if (state.ResearchedTechs.Contains(UpgradeCatalog.GetTech(line, l))) level = l;
                else break;
            }
            return level;
        }

        public static ValidationResult Validate(AiAction a, PlayerState state, bool isResearching)
        {
            return Validate(a, state, isResearching, null);
        }

        public static ValidationResult Validate(AiAction a, PlayerState state, bool isResearching, IAiActionGateway world)
        {
            string schemaError = AiPlanSchema.ValidateAction(a);
            if (schemaError != null) return ValidationResult.Fail(schemaError);

            switch (a.action_type)
            {
                case "TRAIN_UNIT":
                    // Üretici bina verilmez → doğrulayıcı tamamlanmış gerekli binayı (ör. Barracks) arar
                    return GameActionValidator.ValidateTrainUnit(state, AiPlanSchema.ToUnitType(a.unit_type), a.count);
                case "BUILD":
                    if (a.building_type == AiPlanSchema.FarmBuildingId)
                    {
                        // Tarla: oyuncunun tarla komutuyla aynı kural (odun maliyeti; yer ve keşif uygulamada doğrulanır)
                        int cost = RTS.Farming.FarmManager.PlotWoodCost;
                        return state.Wood >= cost ? ValidationResult.Success() : ValidationResult.Fail("Not enough wood for a farm.");
                    }
                    return GameActionValidator.ValidateBuildCost(state, AiPlanSchema.ToBuildingType(a.building_type));
                case "RESEARCH":
                    AiPlanSchema.TryToUpgradeLine(a.tech_line, out UpgradeLine line);
                    int level = CurrentLevel(state, line);
                    if (level >= UpgradeCatalog.GetMaxLevel(line))
                        return ValidationResult.Fail($"{UpgradeCatalog.GetLineName(line)} are already at the maximum tier.");
                    return GameActionValidator.ValidateResearchAnywhere(state, UpgradeCatalog.GetTech(line, level + 1), isResearching);
                case "MOVE_GROUP":
                    // Birim varlığı ve hedef hücre GameCommands.RequestMove içinde ValidateMove ile doğrulanır
                    return ValidationResult.Success();
                case "ATTACK":
                {
                    if (world == null) return ValidationResult.Fail("Target is not visible.");
                    UnitType filter = string.IsNullOrEmpty(a.unit_type) ? UnitType.None : AiPlanSchema.ToUnitType(a.unit_type);
                    bool combat = filter == UnitType.None || AiPlanSchema.IsCombatUnit(filter);
                    bool visible = world.TryFindVisibleTarget(a.target_zone, a.target_type, out AiTargetInfo target);
                    return GameActionValidator.ValidateAttackOrder(state, a.count, combat,
                        combat ? world.CountCombatUnits(filter) : 0, visible, target.OwnerId, target.Cell, target.Alive || !visible);
                }
                case "GATHER":
                {
                    if (world == null || !AiPlanSchema.TryToResourceType(a.resource_type, out ResourceType res))
                        return ValidationResult.Fail($"Unknown resource type '{a.resource_type}'.");
                    return GameActionValidator.ValidateGatherOrder(state, res, a.count, world.CountIdleWorkers(), world.HasExploredResource(res));
                }
                default:
                    return ValidationResult.Fail($"Unknown action type '{a.action_type}'.");
            }
        }
    }

    /// <summary>
    /// Ekranda gösterilen TEK bir AI planının yaşam döngüsü (Tutorial 5 human-in-the-loop):
    ///  - Plan bir kez karara bağlanır (Apply veya Reject); ikinci karar yok sayılır (çift uygulama engeli).
    ///  - aiExec kapalıysa Apply hiçbir koşulda oyun katmanına dokunmaz (UI'dan bağımsız kod seviyesi guard).
    ///  - Yalnızca seçilen maddeler, plandaki sırayla, her biri GÜNCEL duruma karşı doğrulanıp uygulanır;
    ///    bir maddenin harcadığı kaynak sonraki maddenin doğrulamasına yansır.
    /// </summary>
    public class AiPlanSession
    {
        public enum State { Pending, Applied, Rejected }

        public string RequestId { get; }
        public IReadOnlyList<AiAction> Actions { get; }
        public State Status { get; private set; } = State.Pending;
        public bool IsDecided => Status != State.Pending;

        /// <summary>Son Apply çağrısının toplam süresi (ms) — Bölüm 5 ölçümü için loglanır.</summary>
        public double LastApplyMilliseconds { get; private set; }

        private readonly Action<AiPlanDecisionRecord> recordSink;
        private readonly string matchId;

        public AiPlanSession(string requestId, IList<AiAction> actions, string matchId = "offline",
            Action<AiPlanDecisionRecord> recordSink = null)
        {
            RequestId = string.IsNullOrEmpty(requestId) ? "local" : requestId;
            Actions = new List<AiAction>(actions ?? Array.Empty<AiAction>());
            this.matchId = matchId;
            this.recordSink = recordSink ?? AiPlanDecisionLog.Write;
        }

        /// <summary>
        /// Seçilen maddeleri uygular. Plan daha önce karara bağlandıysa veya aiExec kapalıysa null döner ve
        /// oyun katmanı (gateway) hiç çağrılmaz.
        /// </summary>
        public List<AiPlanItemResult> Apply(IList<bool> selected, bool executionAllowed, IAiActionGateway gateway)
        {
            if (IsDecided)
            {
                Debug.LogWarning($"[AI Plan] {RequestId}: plan zaten karara bağlandı ({Status}); tekrar uygulanamaz.");
                return null;
            }
            if (!executionAllowed)
            {
                // Kod seviyesinde guard: arayüz butonları gizli olsa bile bu metot oda ayarı kapalıyken uygulama yapmaz
                Debug.LogWarning($"[AI Plan] {RequestId}: bu odada AI planları yalnızca öneridir (aiExec=false); uygulama engellendi.");
                return null;
            }
            if (gateway == null) throw new ArgumentNullException(nameof(gateway));

            Status = State.Applied;
            System.Diagnostics.Stopwatch applyTimer = System.Diagnostics.Stopwatch.StartNew(); // rapor: uygulama süresi
            List<AiPlanItemResult> results = new List<AiPlanItemResult>(Actions.Count);
            int selectedCount = 0, applied = 0;
            List<string> reasons = new List<string>();

            for (int i = 0; i < Actions.Count; i++)
            {
                bool isSelected = selected != null && i < selected.Count && selected[i];
                if (!isSelected)
                {
                    results.Add(new AiPlanItemResult { Status = AiPlanItemStatus.NotSelected });
                    continue;
                }
                selectedCount++;

                // 1) GÜNCEL duruma karşı ikinci doğrulama (önceki maddelerin harcaması dahil)
                ValidationResult pre = AiActionRules.Validate(Actions[i], gateway.CurrentState(), gateway.IsResearching, gateway);
                if (!pre.Ok)
                {
                    results.Add(new AiPlanItemResult { Status = AiPlanItemStatus.ValidatorRejected, Reason = pre.Reason });
                    reasons.Add(pre.Reason);
                    continue;
                }

                // 2) Oyuncunun komut yolu (GameCommands kendi içinde GameActionValidator'ı yeniden çalıştırır)
                ValidationResult exec = gateway.Execute(Actions[i]);
                if (exec.Ok)
                {
                    applied++;
                    results.Add(new AiPlanItemResult { Status = AiPlanItemStatus.Applied, Reason = exec.Reason });
                }
                else
                {
                    results.Add(new AiPlanItemResult { Status = AiPlanItemStatus.ValidatorRejected, Reason = exec.Reason });
                    reasons.Add(exec.Reason);
                }
            }

            AiPlanDecisionType decision = selectedCount == Actions.Count && Actions.Count > 0
                ? AiPlanDecisionType.FULL_APPROVE
                : AiPlanDecisionType.PARTIAL_APPROVE;
            applyTimer.Stop();
            LastApplyMilliseconds = applyTimer.Elapsed.TotalMilliseconds;
            Debug.Log($"[AI Plan] {RequestId}: {selectedCount} madde {LastApplyMilliseconds:0.00} ms içinde uygulandı (LLM çağrısı: 0).");
            Emit(decision, true, selectedCount, applied, reasons);
            return results;
        }

        /// <summary>Planı reddeder: hiçbir oyun durumu değişmez, yalnızca kayıt düşülür.</summary>
        public bool Reject(bool executionAllowed)
        {
            if (IsDecided) return false;
            Status = State.Rejected;
            Emit(AiPlanDecisionType.REJECT, executionAllowed, 0, 0, null);
            return true;
        }

        /// <summary>Danışma modunda (aiExec=false) gösterilen plan için kayıt. Plan kapanır; uygulanamaz.</summary>
        public void MarkAdviceOnly()
        {
            if (IsDecided) return;
            Status = State.Rejected;
            Emit(AiPlanDecisionType.ADVICE_ONLY, false, 0, 0, null);
        }

        private void Emit(AiPlanDecisionType decision, bool aiExec, int selectedCount, int applied, List<string> reasons)
        {
            List<string> types = new List<string>(Actions.Count);
            for (int i = 0; i < Actions.Count; i++) types.Add(Actions[i] != null ? Actions[i].action_type : "?");
            AiPlanDecisionRecord record = new AiPlanDecisionRecord
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                request_id = RequestId,
                match_id = matchId,
                ai_exec = aiExec,
                decision = decision.ToString(),
                plan_action_count = Actions.Count,
                selected_count = selectedCount,
                applied_count = applied,
                validator_rejected_count = reasons != null ? reasons.Count : 0,
                rejection_reasons = reasons != null ? reasons.ToArray() : Array.Empty<string>(),
                action_types = types.ToArray(),
            };
            Debug.Log($"[AI Plan] {RequestId} {record.decision}: plan={record.plan_action_count} seçilen={record.selected_count} " +
                      $"uygulanan={record.applied_count} validator_reddi={record.validator_rejected_count}");
            recordSink?.Invoke(record);
        }
    }
}
