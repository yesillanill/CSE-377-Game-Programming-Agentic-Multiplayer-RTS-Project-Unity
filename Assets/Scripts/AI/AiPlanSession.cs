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

    /// <summary>REPAIR / DEMOLISH maddesi için bulunan hedef bina özeti (bulunamadıysa Reason dolu).</summary>
    public struct AiMaintenanceTarget
    {
        public bool Found;
        public string Reason;           // İngilizce ret nedeni (Found = false)
        public ResourceCost RepairCost; // REPAIR: seçilen binanın tamir ücreti
    }

    /// <summary>
    /// REPAIR / DEMOLISH doğrulaması için ek dünya sorgusu (ayrı arayüz: eski sahte gateway'ler değişmeden derlenir;
    /// bu arayüzü uygulamayan gateway'de bakım maddeleri reddedilir).
    /// </summary>
    public interface IAiMaintenanceGateway
    {
        /// <summary>
        /// Repair: türün tamir edilebilir EN hasarlı tamamlanmış binası; Demolish: türün yıkılabilir binası (en hasarlısı).
        /// İkisinde de işi yapacak uygun bir işçi olmalıdır.
        /// </summary>
        AiMaintenanceTarget FindMaintenanceTarget(BuildingMaintenanceJob job, BuildingType type);
    }

    /// <summary>
    /// Bekleme (Waiting) kararı için ek dünya sorguları: bir madde ancak gereken şey ŞU AN sürmekte olan bir işin bitmesiyle
    /// sağlanacaksa bekletilir (inşa halindeki gerekli bina, önceki saldırıdaki askerler, inşaat / tamir / yangın işindeki
    /// işçiler). Bu arayüzü uygulamayan gateway'de bu durumlar da hemen reddedilir.
    /// </summary>
    public interface IAiPlanWaitGateway
    {
        /// <summary>Bu türde inşa halinde (henüz bitmemiş) kendi binamız var mı?</summary>
        bool HasBuildingUnderConstruction(BuildingType type);

        /// <summary>Önceki plan maddesinin saldırısındakiler DAHİL savaşçı sayısı (filter = None: hepsi).</summary>
        int CountAllCombatUnits(UnitType filter);

        /// <summary>Boştaki işçiler + işi kendiliğinden bitecek işçiler (inşaat, tamir / yıkım, yangın söndürme, iyileşme).</summary>
        int CountWorkersFreeSoon();
    }

    /// <summary>Görünür hedefin doğrulama için gereken özeti.</summary>
    public struct AiTargetInfo
    {
        public int OwnerId;
        public UnityEngine.Vector2Int Cell;
        public bool Alive;
    }

    /// <summary>
    /// Pending: seçildi, sırası henüz gelmedi. Waiting: sırası geldi ama geçici bir koşul (boşta işçi, kaynak, nüfus,
    /// eğitim kuyruğu...) sağlanana kadar bekliyor. Applied / ValidatorRejected: kesin sonuç.
    /// </summary>
    public enum AiPlanItemStatus { NotSelected, Applied, ValidatorRejected, Blocked, Pending, Waiting }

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

            IAiPlanWaitGateway wait = world as IAiPlanWaitGateway;
            switch (a.action_type)
            {
                case "TRAIN_UNIT":
                {
                    // Üretici bina verilmez → doğrulayıcı tamamlanmış gerekli binayı (ör. Barracks) arar.
                    // Bina HİÇ yoksa geçersiz; inşa halindeyse ve kaynak / nüfus TAM adet için yetiyorsa bina bitince uygulanır.
                    UnitType type = AiPlanSchema.ToUnitType(a.unit_type);
                    ValidationResult r = GameActionValidator.ValidateTrainUnit(state, type, a.count);
                    if (r.Ok || !IsMissingBuilding(r.Reason) || !state.KnownUnits.TryGetValue(type, out UnitSpec spec)) return r;
                    return WaitForBuildingOrFail(r, spec.RequiredBuilding, state, wait,
                        () => GameActionValidator.ValidateTrainUnit(state, type, a.count));
                }
                case "BUILD":
                    if (a.building_type == AiPlanSchema.FarmBuildingId)
                    {
                        // Tarla: oyuncunun tarla komutuyla aynı kural (odun maliyeti; yer ve keşif uygulamada doğrulanır)
                        int cost = RTS.Farming.FarmManager.PlotWoodCost;
                        return state.Wood >= cost ? ValidationResult.Success() : ValidationResult.Fail("Not enough wood for a farm.");
                    }
                    return GameActionValidator.ValidateBuildCost(state, AiPlanSchema.ToBuildingType(a.building_type));
                case "RESEARCH":
                {
                    AiPlanSchema.TryToUpgradeLine(a.tech_line, out UpgradeLine line);
                    int level = CurrentLevel(state, line);
                    if (level >= UpgradeCatalog.GetMaxLevel(line))
                        return ValidationResult.Fail($"{UpgradeCatalog.GetLineName(line)} are already at the maximum tier.");
                    TechType tech = UpgradeCatalog.GetTech(line, level + 1);
                    // Önce bina / önkoşul / kaynak (süren araştırma yokmuş gibi): bunlar tutmuyorsa beklemek düzeltmez
                    ValidationResult r = GameActionValidator.ValidateResearchAnywhere(state, tech, false);
                    if (!r.Ok && IsMissingBuilding(r.Reason) && state.KnownTechs.TryGetValue(tech, out TechSpec ts) &&
                        ts.AllowedBuildings != null && ts.AllowedBuildings.Length > 0)
                    {
                        r = WaitForBuildingOrFail(r, ts.AllowedBuildings[0], state, wait,
                            () => GameActionValidator.ValidateResearchAnywhere(state, tech, false));
                    }
                    if (!r.Ok) return r;
                    // Her şey hazır, yalnızca başka bir araştırma sürüyor: o bitince başlar (bekler)
                    return isResearching ? ValidationResult.Fail(AnotherResearchMessage) : r;
                }
                case "MOVE_GROUP":
                    // Birim varlığı ve hedef hücre GameCommands.RequestMove içinde ValidateMove ile doğrulanır
                    return ValidationResult.Success();
                case "ATTACK":
                {
                    if (world == null) return ValidationResult.Fail("Target is not visible.");
                    UnitType filter = string.IsNullOrEmpty(a.unit_type) ? UnitType.None : AiPlanSchema.ToUnitType(a.unit_type);
                    bool combat = filter == UnitType.None || AiPlanSchema.IsCombatUnit(filter);
                    bool visible = world.TryFindVisibleTarget(a.target_zone, a.target_type, out AiTargetInfo target);
                    int available = combat ? world.CountCombatUnits(filter) : 0;
                    ValidationResult r = GameActionValidator.ValidateAttackOrder(state, a.count, combat,
                        available, visible, target.OwnerId, target.Cell, target.Alive || !visible);
                    // Yeterli savaşçı VAR ama bir kısmı önceki saldırıda: saldırı bitince uygulanır; toplamda yetmiyorsa geçersiz
                    if (!r.Ok && available < a.count && r.Reason.StartsWith("Not enough combat units", StringComparison.Ordinal) &&
                        wait != null && wait.CountAllCombatUnits(filter) >= a.count)
                        return ValidationResult.Fail(AiPlanExecutor.UnitsBusyAttackingMessage);
                    return r;
                }
                case "GATHER":
                {
                    if (world == null || !AiPlanSchema.TryToResourceType(a.resource_type, out ResourceType res))
                        return ValidationResult.Fail($"Unknown resource type '{a.resource_type}'.");
                    int idle = world.CountIdleWorkers();
                    ValidationResult r = GameActionValidator.ValidateGatherOrder(state, res, a.count, idle, world.HasExploredResource(res));
                    // Boşta işçi az ama işi kendiliğinden bitecek işçilerle (inşaat / tamir / yangın) yetiyor: onlar bitince uygulanır
                    if (!r.Ok && idle < a.count && r.Reason.StartsWith("Not enough idle workers", StringComparison.Ordinal) &&
                        wait != null && wait.CountWorkersFreeSoon() >= a.count)
                        return ValidationResult.Fail($"{WorkersBusyPrefix} (idle {idle}, need {a.count}); waiting for them to finish their job.");
                    return r;
                }
                case "REPAIR":
                case "DEMOLISH":
                {
                    if (!(world is IAiMaintenanceGateway maintenance))
                        return ValidationResult.Fail("Repair and demolition are not available.");
                    bool repair = a.action_type == "REPAIR";
                    AiMaintenanceTarget t = maintenance.FindMaintenanceTarget(
                        repair ? BuildingMaintenanceJob.Repair : BuildingMaintenanceJob.Demolish, AiPlanSchema.ToBuildingType(a.building_type));
                    // Ücret önce: kaynak yetmiyorsa (işçi meşgul olsa bile) beklemek yerine hemen geçersiz
                    if (repair && (state.Wood < t.RepairCost.Wood || state.Food < t.RepairCost.Food || state.Gold < t.RepairCost.Gold))
                        return ValidationResult.Fail($"Not enough resources to repair! Required: {t.RepairCost.Wood} Wood, {t.RepairCost.Food} Food, {t.RepairCost.Gold} Gold.");
                    if (!t.Found) return ValidationResult.Fail(t.Reason);
                    return ValidationResult.Success();
                }
                default:
                    return ValidationResult.Fail($"Unknown action type '{a.action_type}'.");
            }
        }

        public const string AnotherResearchMessage = "Another research is already in progress.";
        public const string WorkersBusyPrefix = "Workers are busy";
        public const string WaitingForBuildingPrefix = "Waiting for the ";

        private static bool IsMissingBuilding(string reason) =>
            reason != null && reason.StartsWith("Required building (", StringComparison.Ordinal);

        /// <summary>"Required building (Barracks) is missing..." → building = "Barracks" (plan id ile aynı ad).</summary>
        public static bool IsMissingBuilding(string reason, out string building)
        {
            building = null;
            if (!IsMissingBuilding(reason)) return false;
            int start = "Required building (".Length;
            int end = reason.IndexOf(')', start);
            if (end <= start) return false;
            building = reason.Substring(start, end - start);
            return true;
        }

        /// <summary>
        /// Gerekli bina tamamlanmamış: bu türde inşa halinde bir bina varsa ve geri kalan her kural (kaynak, nüfus, önkoşul)
        /// bina tamamlanmış sayılarak TUTUYORSA madde bina bitince uygulanır ("Waiting for the X to be completed."). Bina hiç
        /// yoksa veya kaynak / nüfus yetmiyorsa hemen geçersizdir.
        /// </summary>
        private static ValidationResult WaitForBuildingOrFail(ValidationResult missing, BuildingType required, PlayerState state,
            IAiPlanWaitGateway wait, Func<ValidationResult> revalidate)
        {
            if (wait == null || !wait.HasBuildingUnderConstruction(required)) return missing;
            bool added = state.CompletedBuildings.Add(required);
            ValidationResult rest;
            try { rest = revalidate(); }
            finally { if (added) state.CompletedBuildings.Remove(required); }
            return rest.Ok ? ValidationResult.Fail($"{WaitingForBuildingPrefix}{required} to be completed.") : rest;
        }
    }

    /// <summary>
    /// Ekranda gösterilen TEK bir AI planının yaşam döngüsü (Tutorial 5 human-in-the-loop):
    ///  - Plan bir kez karara bağlanır (Apply veya Reject); ikinci karar yok sayılır (çift uygulama engeli).
    ///  - aiExec kapalıysa Apply hiçbir koşulda oyun katmanına dokunmaz (UI'dan bağımsız kod seviyesi guard).
    ///  - Yalnızca seçilen maddeler, plandaki sırayla, her biri GÜNCEL duruma karşı doğrulanıp uygulanır;
    ///    bir maddenin harcadığı kaynak / aldığı işçiler sonraki maddenin doğrulamasına yansır.
    ///  - Oyunda (Begin + her kare Step) geçici nedenle (süren iş: DefaultWaitSeconds; kaynak / nüfus / işçi / asker
    ///    yetersizliği: ShortageWaitSeconds) uygulanamayan madde bekler ve koşul sağlandığı anda uygulanır; bekleyen madde
    ///    arkasındakileri kilitlemez. Ör. 3 işçi varken "inşa et" 2 işçiyi alır, ardından gelen "2 işçiyle topla" inşaat
    ///    bitip işçiler boşa çıkınca uygulanır; altın bekleyen "süvari eğit" maddesi "altın topla" maddesini durdurmaz.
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
        /// Sırası gelen madde geçici bir nedenle uygulanamazsa en fazla bu kadar (oyun zamanı, saniye) bekletilip yeniden
        /// denenir; süre dolunca reddedilir ve sıradaki maddeye geçilir.
        /// </summary>
        public const float DefaultWaitSeconds = 60f;

        /// <summary>Madde sonuçları (Begin'den sonra; Step ilerledikçe güncellenir).</summary>
        public IReadOnlyList<AiPlanItemResult> Results => results;

        /// <summary>Uygulama başladı ve henüz tüm seçili maddeler sonuçlanmadı.</summary>
        public bool IsRunning { get; private set; }

        /// <summary>
        /// Kaynak / nüfus / boşta işçi / asker YETERSİZLİĞİ bekleyen madde (toplama, ev, eğitim zamanla düzeltir) en fazla bu
        /// kadar bekler; koşul sağlandığı anda uygulanır. waitSeconds 0 ise (Apply) hiç beklenmez.
        /// </summary>
        public const float ShortageWaitSeconds = 180f;

        private List<AiPlanItemResult> results;
        private float[] waitingSince;
        private int selectedCount, applied;
        private readonly List<string> reasons = new List<string>();
        private System.Diagnostics.Stopwatch applyTimer;

        /// <summary>
        /// Seçilen maddeleri hemen, tek seferde uygular (bekleme yok): geçici nedenle uygulanamayan madde de reddedilir.
        /// Plan daha önce karara bağlandıysa veya aiExec kapalıysa null döner ve oyun katmanı (gateway) hiç çağrılmaz.
        /// </summary>
        public List<AiPlanItemResult> Apply(IList<bool> selected, bool executionAllowed, IAiActionGateway gateway)
        {
            if (gateway == null && !IsDecided && executionAllowed) throw new ArgumentNullException(nameof(gateway));
            if (!Begin(selected, executionAllowed)) return null;
            Step(gateway, 0f, 0f);
            return new List<AiPlanItemResult>(results);
        }

        /// <summary>
        /// Sıralı uygulamayı başlatır (ardından her karede <see cref="Step"/> çağrılır). Plan daha önce karara
        /// bağlandıysa veya aiExec kapalıysa false döner ve hiçbir şey uygulanmaz.
        /// </summary>
        public bool Begin(IList<bool> selected, bool executionAllowed)
        {
            if (IsDecided)
            {
                Debug.LogWarning($"[AI Plan] {RequestId}: plan zaten karara bağlandı ({Status}); tekrar uygulanamaz.");
                return false;
            }
            if (!executionAllowed)
            {
                // Kod seviyesinde guard: arayüz butonları gizli olsa bile bu metot oda ayarı kapalıyken uygulama yapmaz
                Debug.LogWarning($"[AI Plan] {RequestId}: bu odada AI planları yalnızca öneridir (aiExec=false); uygulama engellendi.");
                return false;
            }

            Status = State.Applied;
            applyTimer = System.Diagnostics.Stopwatch.StartNew(); // rapor: uygulama süresi (beklemeler dahil)
            results = new List<AiPlanItemResult>(Actions.Count);
            waitingSince = new float[Actions.Count];
            selectedCount = 0;
            applied = 0;
            reasons.Clear();
            for (int i = 0; i < Actions.Count; i++)
            {
                bool isSelected = selected != null && i < selected.Count && selected[i];
                if (isSelected) selectedCount++;
                results.Add(new AiPlanItemResult { Status = isSelected ? AiPlanItemStatus.Pending : AiPlanItemStatus.NotSelected });
                waitingSince[i] = -1f;
            }
            IsRunning = true;
            return true;
        }

        /// <summary>
        /// Açık (Pending / Waiting) maddeleri her çağrıda plan sırasıyla dener: her madde GÜNCEL duruma karşı doğrulanır ve
        /// uygulanır (aynı Step'te önce uygulanan maddelerin harcadığı kaynak / aldığı işçiler yansır; öndeki madde her
        /// zaman ilk şansı alır). Geçici bir nedenle uygulanamayan madde "Waiting" kalır ve koşul sağlandığı İLK Step'te
        /// uygulanır; bekleyen madde arkasındakileri KİLİTLEMEZ (ör. altın bekleyen süvari eğitimi, altın toplama maddesini
        /// durdurmaz). Plandaki önceki bir BUILD maddesinin binasını gerektiren madde reddedilmez, o binayı bekler.
        /// Bekleme sınırı: süren iş için <paramref name="waitSeconds"/>, yetersizlik için <see cref="ShortageWaitSeconds"/>.
        /// Tüm seçili maddeler sonuçlanınca true döner.
        /// </summary>
        public bool Step(IAiActionGateway gateway, float now, float waitSeconds = DefaultWaitSeconds)
        {
            if (!IsRunning) return true;
            if (gateway == null) throw new ArgumentNullException(nameof(gateway));

            bool anyOpen = false;
            for (int i = 0; i < Actions.Count; i++)
            {
                AiPlanItemStatus status = results[i].Status;
                if (status != AiPlanItemStatus.Pending && status != AiPlanItemStatus.Waiting) continue;
                if (waitingSince[i] < 0f) waitingSince[i] = now;

                // 1) GÜNCEL duruma karşı ikinci doğrulama, 2) oyuncunun komut yolu (GameCommands kendi içinde
                //    GameActionValidator'ı yeniden çalıştırır)
                ValidationResult r = AiActionRules.Validate(Actions[i], gateway.CurrentState(), gateway.IsResearching, gateway);
                if (!r.Ok && AiActionRules.IsMissingBuilding(r.Reason, out string building) && EarlierOpenBuild(i, building))
                    r = ValidationResult.Fail($"{AiActionRules.WaitingForBuildingPrefix}{building} from an earlier plan item.");
                if (r.Ok) r = gateway.Execute(Actions[i]);

                if (r.Ok)
                {
                    applied++;
                    results[i] = new AiPlanItemResult { Status = AiPlanItemStatus.Applied, Reason = r.Reason };
                }
                else if (IsTransientFailure(r.Reason) && now - waitingSince[i] < WaitLimit(r.Reason, waitSeconds))
                {
                    results[i] = new AiPlanItemResult { Status = AiPlanItemStatus.Waiting, Reason = r.Reason };
                    anyOpen = true; // bu madde sonraki Step'te yeniden denenir; arkasındakiler denenmeye devam eder
                }
                else
                {
                    results[i] = new AiPlanItemResult { Status = AiPlanItemStatus.ValidatorRejected, Reason = r.Reason };
                    reasons.Add(r.Reason);
                }
            }
            if (anyOpen) return false;

            IsRunning = false;
            AiPlanDecisionType decision = selectedCount == Actions.Count && Actions.Count > 0
                ? AiPlanDecisionType.FULL_APPROVE
                : AiPlanDecisionType.PARTIAL_APPROVE;
            applyTimer.Stop();
            LastApplyMilliseconds = applyTimer.Elapsed.TotalMilliseconds;
            Debug.Log($"[AI Plan] {RequestId}: {selectedCount} madde {LastApplyMilliseconds:0.00} ms içinde uygulandı (LLM çağrısı: 0).");
            Emit(decision, true, selectedCount, applied, reasons);
            return true;
        }

        /// <summary>
        /// Bekletilecek (Waiting) ret nedenleri: (1) sürmekte olan bir işin bitmesi (eğitim kuyruğu, süren araştırma, inşa
        /// halindeki gerekli bina, önceki saldırıdaki askerler, inşaat / tamir / yangın işindeki işçiler) veya (2) zamanla
        /// giderilen YETERSİZLİK (kaynak, nüfus sınırı, boşta işçi, savaşçı sayısı): koşul sağlanınca hemen uygulanır.
        /// Diğer her neden (gerekli binanın hiç olmaması, bilinmeyen tür, görünmeyen hedef, keşfedilmemiş kaynak, yer yok,
        /// en üst kademe...) geçersizdir: madde hemen reddedilir.
        /// </summary>
        public static bool IsTransientFailure(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return false;
            return StartsWithAny(reason, TransientReasonPrefixes) || IsShortage(reason);
        }

        /// <summary>Zamanla giderilen yetersizlik mi (kaynak / nüfus / boşta işçi / savaşçı)? Bunlar daha uzun bekler.</summary>
        public static bool IsShortage(string reason) =>
            !string.IsNullOrEmpty(reason) && StartsWithAny(reason, ShortageReasonPrefixes);

        /// <summary>Nedene göre bekleme sınırı; waitSeconds &lt;= 0 (tek seferlik Apply) ise hiç beklenmez.</summary>
        public static float WaitLimit(string reason, float waitSeconds)
        {
            if (waitSeconds <= 0f) return 0f;
            return IsShortage(reason) ? Math.Max(waitSeconds, ShortageWaitSeconds) : waitSeconds;
        }

        private static bool StartsWithAny(string reason, string[] prefixes)
        {
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (reason.StartsWith(prefixes[i], StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>Plandaki önceki, henüz sonuçlanmamış (veya az önce uygulanmış) bir madde bu binayı inşa ediyor mu?</summary>
        private bool EarlierOpenBuild(int index, string building)
        {
            for (int j = 0; j < index; j++)
            {
                AiAction a = Actions[j];
                if (a == null || a.action_type != "BUILD" || a.building_type != building) continue;
                AiPlanItemStatus s = results[j].Status;
                if (s == AiPlanItemStatus.Pending || s == AiPlanItemStatus.Waiting || s == AiPlanItemStatus.Applied) return true;
            }
            return false;
        }

        /// <summary>Zamanla giderilen yetersizlikler: toplama / ev / eğitim ilerledikçe koşul kendiliğinden sağlanır.</summary>
        private static readonly string[] ShortageReasonPrefixes =
        {
            "Not enough resources",             // eğitim / bina / araştırma / tamir: toplanan kaynak yetince
            "Not enough wood for a farm",
            "Population limit reached",         // ev tamamlanınca veya birim ölünce
            "Not enough idle workers",          // işçiler işini bitirip boşa çıkınca
            "Not enough combat units",          // eğitilen birimler çıkınca
        };

        /// <summary>Sürmekte olan bir işin bitmesini bekleyen durumlar (DefaultWaitSeconds).</summary>
        private static readonly string[] TransientReasonPrefixes =
        {
            "Training queue is full",           // kuyruk boşalınca (kaynak / nüfus önce doğrulandı)
            "Another research is already in progress", // süren araştırma bitince (bina / kaynak önce doğrulandı)
            AiActionRules.WaitingForBuildingPrefix,           // gerekli bina inşa halinde; bitince (kaynak / nüfus tutuyor)
            "Building construction is not finished yet",
            "Combat units are busy with an earlier attack", // yeterli asker var, bir kısmı önceki saldırıda
            AiActionRules.WorkersBusyPrefix,                  // GATHER: işçiler inşaat / tamir / yangın işini bitirince
            "No available Worker to build",     // tüm işçiler önceki inşaatta: biri bitirip boşa çıkınca (kaynak tutuyor)
            "No available Worker to repair",    // tamir / yıkım: bir işçi boşa çıkınca (ücret tutuyor)
            "No available Worker to demolish",
            "Empty the training queue first",   // yıkım: eğitim kuyruğu bitince
            "Put out the fire first",           // tamir / yıkım: yangın sönünce
        };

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
