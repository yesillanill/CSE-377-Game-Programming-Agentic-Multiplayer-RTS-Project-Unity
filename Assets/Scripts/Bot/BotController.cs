using System;
using System.Collections;
using System.Diagnostics;
using RTS.AI;
using RTS.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RTS.Bot
{
    /// <summary>
    /// VsAI rakip botunun orkestratörü (Game sahnesinde hazır "VsAI_Systems" objesi).
    /// Normal (çok oyunculu) maçta hiçbir şey yapmaz: GameBootstrap yalnızca VsAI maçında <see cref="BeginMatch"/> çağırır.
    ///
    /// İki katman:
    ///  - Karar katmanı (Laya, <see cref="decisionInterval"/> sn, varsayılan 3): botun kısa güvenli özeti POST /bot/decide ile
    ///    gateway'e gider; Laya olasılıkları heuristic ile harmanlanır (<see cref="BotPolicy.Decide"/>: w × Laya + (1 − w) × heuristic).
    ///  - Kural katmanı (<see cref="BotRuleLayer"/>, 0.5 sn): süzülmüş kararı (<see cref="BotPolicy.Filter"/>) GameCommands'a çevirir.
    /// Hata toleransı: gateway kapalı / 503 / zaman aşımı (<see cref="requestTimeout"/>, varsayılan 1.5 sn) → son kararla veya
    /// yalnızca heuristic ile (w = 0, <see cref="BotPolicy.ChooseActiveDecision"/>) devam edilir; oyun asla beklemez,
    /// uyarı bir kez loglanır ve HUD'da "AI rakip: basit mod" göstergesi açılır (<see cref="SimpleModeChanged"/>).
    /// </summary>
    public class BotController : MonoBehaviour
    {
        public static BotController Instance { get; private set; }

        /// <summary>Basit mod (Laya kullanılamıyor) durumu değiştiğinde: true = basit mod.</summary>
        public static event Action<bool> SimpleModeChanged;

        [Header("Karar katmanı (Laya)")]
        [Tooltip("Laya'ya karar sorma aralığı (sn)")]
        [SerializeField, Range(1f, 15f)] private float decisionInterval = 3f;
        [Tooltip("/bot/decide zaman aşımı (sn). Aşılırsa son karar / kural katmanı ile devam edilir.")]
        [SerializeField, Range(0.3f, 5f)] private float requestTimeout = 1.5f;
        [Tooltip("Gateway yanıt vermiyorsa son Laya kararı bu süre (sn) geçerli sayılır; sonra yedek kurala geçilir.")]
        [SerializeField, Range(3f, 60f)] private float lastDecisionMaxAge = 12f;

        [Header("Kural katmanı")]
        [SerializeField, Range(0.2f, 2f)] private float ruleTickInterval = 0.5f;

        [Header("Karar harmanı ve sınırlar (Bölüm 6)")]
        [Tooltip("BlendWeight: final = w × Laya + (1 − w) × heuristic; AttackRatio: güç oranı eşiği; MinArmy: asgari ordu; " +
                 "MaxTowers / MaxDefenseShare: kule ve duvar üst sınırları")]
        [SerializeField] private BotConfig config = new BotConfig();

        private int team;
        private bool running;
        private BotWorldScanner scanner;
        private BotRuleLayer rules;
        private System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, float>> lastLaya;
        private BotDecideResponseDto lastResponse;
        private float lastLayaDecisionTime = -999f;
        private bool requestInFlight;
        private bool simpleMode;
        private bool warnedOnce;

        public bool IsRunning => running;
        public bool IsSimpleMode => simpleMode;
        public BotDecision CurrentDecision { get; private set; } = new BotDecision();
        public float DecisionInterval { get => decisionInterval; set => decisionInterval = Mathf.Clamp(value, 1f, 15f); }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>GameBootstrap tarafından VsAI maçı kurulunca çağrılır.</summary>
        public void BeginMatch(int botTeam)
        {
            if (running || !TeamContext.IsBotTeam(botTeam)) return;
            team = botTeam;
            scanner = new BotWorldScanner(team) { Config = config };
            scanner.Subscribe(); // yalnızca botun kendi felaket / bina kaybı olayları
            rules = new BotRuleLayer(team, scanner) { Config = config };
            running = true;
            if (!isActiveAndEnabled)
            {
                scanner.Unsubscribe(); // devre dışıyken başlatıldı: abonelik ve döngüler OnEnable'da kurulur
                return;
            }
            GameCommands.OnTeamActionRejected += HandleRejected;

            StartCoroutine(RuleLoop());
            StartCoroutine(DecisionLoop());
            Debug.Log($"[Bot] VsAI botu başladı (takım {team}, karar aralığı {decisionInterval:0.0} sn, zaman aşımı {requestTimeout:0.0} sn).");
        }

        /// <summary>
        /// Bileşen devre dışı bırakılınca bot GERÇEKTEN durur: Unity, MonoBehaviour devre dışıyken coroutine'leri durdurmaz;
        /// önceden "kapalı" bot, olay abonelikleri kaldırılmış halde komut vermeye devam ediyordu. Yeniden etkinleşince
        /// (maç sürüyorsa) abonelikler ve döngüler kaldığı yerden başlar.
        /// </summary>
        private void OnEnable()
        {
            if (!running) return; // BeginMatch henüz çağrılmadı: abonelik ve döngüler orada başlar
            GameCommands.OnTeamActionRejected += HandleRejected;
            scanner?.Subscribe();
            StartCoroutine(RuleLoop());
            StartCoroutine(DecisionLoop());
        }

        private void OnDisable()
        {
            GameCommands.OnTeamActionRejected -= HandleRejected;
            scanner?.Unsubscribe();
            StopAllCoroutines();
            requestInFlight = false; // bekleyen /bot/decide yanıtı gelirse yalnızca son kararı günceller
        }

        private void HandleRejected(int rejectedTeam, string reason)
        {
            if (rejectedTeam == team && rules != null && rules.Rejections.Count < 64) rules.Rejections.Add(reason);
        }

        private void SetSimpleMode(bool value, string why)
        {
            if (simpleMode == value) return;
            simpleMode = value;
            if (value && !warnedOnce)
            {
                warnedOnce = true;
                Debug.LogWarning($"[Bot] AI gateway / Laya kullanılamıyor ({why}); bot kural katmanıyla (basit mod) devam ediyor.");
            }
            else if (!value)
            {
                Debug.Log("[Bot] Laya karar katmanı yeniden kullanılabilir.");
            }
            SimpleModeChanged?.Invoke(value);
        }

        // ------------------------------------------------------------------------------------------ kural katmanı
        private IEnumerator RuleLoop()
        {
            WaitForSeconds wait = new WaitForSeconds(ruleTickInterval);
            while (running)
            {
                yield return wait;
                if (RTS.Networking.MatchManager.Instance != null && RTS.Networking.MatchManager.Instance.IsMatchEnded) continue;
                try
                {
                    BotWorldView view = scanner.BuildView();
                    // Laya kararı tazeyse w × Laya + (1 − w) × heuristic; değilse (gateway kapalı) yalnızca heuristic (w = 0)
                    CurrentDecision = BotPolicy.ChooseActiveDecision(lastLaya, lastLayaDecisionTime, Time.time, lastDecisionMaxAge, view, config);
                    bool fresh = lastLaya != null && Time.time - lastLayaDecisionTime <= lastDecisionMaxAge;
                    rules.LayaBuildOptions = fresh && lastLaya.TryGetValue("build_next", out var lb) ? lb : null;
                    rules.LayaWeight = fresh ? config.BlendWeight : 0f;
                    rules.Tick(CurrentDecision, view);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Bot] kural katmanı hatası: " + e.Message);
                }
            }
        }

        // ------------------------------------------------------------------------------------------ karar katmanı
        private IEnumerator DecisionLoop()
        {
            yield return new WaitForSeconds(1f); // birimler doğsun
            while (running)
            {
                // AI Commander sorusu yanıtlanırken (Llama üretiyor) Laya isteği gönderme: ikisi aynı 6 GB GPU'yu paylaşıyor ve
                // bot istekleri Llama'yı gateway'in 90 sn LLM zaman aşımının ötesine itiyordu. Bot bu sürede son Laya kararıyla,
                // karar bayatlarsa kural katmanıyla oynar; soru bitince Laya kararları kaldığı yerden devam eder.
                bool commanderBusy = AiGatewayClient.Instance != null && AiGatewayClient.Instance.IsBusy;
                if (!requestInFlight && !commanderBusy &&
                    (RTS.Networking.MatchManager.Instance == null || !RTS.Networking.MatchManager.Instance.IsMatchEnded))
                {
                    RequestDecision();
                }
                yield return new WaitForSeconds(decisionInterval);
            }
        }

        private void RequestDecision()
        {
            BotWorldView view = scanner.BuildView();
            BotDecideRequestDto req = scanner.BuildRequest(view);
            AiGatewayClient client = AiGatewayClient.Instance;
            bool layaUsable = client != null && (AiServiceLauncher.Instance == null || AiServiceLauncher.Instance.LayaUsable);
            if (!layaUsable)
            {
                SetSimpleMode(true, client == null ? "no gateway client" : "laya not ready");
                LogCycle(null, -1, client == null ? "no_client" : "laya_not_ready", view);
                return;
            }

            requestInFlight = true;
            Stopwatch sw = Stopwatch.StartNew();
            client.PostShort("/bot/decide", JsonUtility.ToJson(req), requestTimeout, json =>
            {
                requestInFlight = false;
                int ms = (int)sw.ElapsedMilliseconds;
                BotDecideResponseDto resp = null;
                try { resp = JsonUtility.FromJson<BotDecideResponseDto>(json); } catch (Exception) { /* aşağıda */ }
                if (resp == null || !resp.ok)
                {
                    SetSimpleMode(true, "invalid response");
                    LogCycle(null, ms, "invalid_response", view);
                    return;
                }
                lastLaya = BotPolicy.LayaOptions(resp);
                lastResponse = resp;
                lastLayaDecisionTime = Time.time;
                SetSimpleMode(false, null);
                LogCycle(resp, ms, null, view);
            }, (code, error) =>
            {
                requestInFlight = false;
                string why = code > 0 ? "http_" + code : error;
                SetSimpleMode(true, why);
                LogCycle(null, (int)sw.ElapsedMilliseconds, why, view);
            });
        }

        private void LogCycle(BotDecideResponseDto resp, int latencyMs, string error, BotWorldView view)
        {
            BotDecision d = BotPolicy.ChooseActiveDecision(lastLaya, lastLayaDecisionTime, Time.time, lastDecisionMaxAge, view, config);
            BotDecisionLog.Record rec = new BotDecisionLog.Record
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                game_time = Time.timeSinceLevelLoad,
                source = resp != null ? "laya_blend" : (d.Source == "laya" ? "laya_last" : "rules"),
                latency_ms = latencyMs,
                laya_ms = resp != null ? resp.laya_ms : 0f,
                blend_weight = d.Source == "laya" ? config.BlendWeight : 0f,
                rag_used = resp != null && resp.rag_used,
                rag_source_ids = resp != null && resp.rag_source_ids != null ? resp.rag_source_ids : Array.Empty<string>(),
                rag_latency_ms = resp != null ? resp.rag_latency_ms : 0f,
                gateway_total_ms = resp != null ? resp.total_ms : 0f,
                economy_focus = d.EconomyFocus,
                error = error ?? string.Empty,
                questions = resp != null ? Array.ConvertAll(resp.decisions ?? Array.Empty<BotAnswerDto>(), a => a.id) : Array.Empty<string>(),
                answers = BotDecisionLog.FromResponse(resp),
                strategy = d.Strategy, next_unit = d.NextUnit, threat_level = d.ThreatLevel, target_zone = d.TargetZone,
                build_next = d.BuildNext, maintenance = d.Maintenance, attack_now_p = d.AttackNowP,
                commands = rules.AppliedCommands.ToArray(),
                validator_rejections = rules.Rejections.ToArray(),
            };
            rules.AppliedCommands.Clear();
            rules.Rejections.Clear();
            BotDecisionLog.Write(rec);
        }
    }
}
