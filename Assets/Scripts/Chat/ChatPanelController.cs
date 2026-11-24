using System.Collections.Generic;
using RTS.AI;
using RTS.Core;
using RTS.Localization;
using RTS.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RTS.Chat
{
    /// <summary>
    /// Alt HUD'un en sağındaki sohbet paneli: iki sekme
    ///   1) Oyuncu - rakiple Photon üzerinden yazışma (<see cref="PlayerChatService"/>)
    ///   2) AI Komutan - AI Gateway → MCP → LLM ajanına soru; cevap, araç/kaynak günlüğü ve onay bekleyen ActionPlan kartı.
    /// Panel ve tüm alt objeleri sahneye kayıtlıdır; çalışma zamanında yalnızca mesaj satırları
    /// ve plan kartları (içerik) prefab'dan oluşturulur.
    /// Kısayollar: Enter = yazmaya başla / gönder, Esc = yazmayı bırak, Tab (yazarken değil) = sekme değiştir.
    /// </summary>
    public class ChatPanelController : MonoBehaviour
    {
        public enum Tab { Player = 0, Ai = 1 }

        public static ChatPanelController Instance { get; private set; }

        private const int MaxMessagesPerLog = 60;

        [Header("Sekmeler")]
        [SerializeField] private Button playerTabButton;
        [SerializeField] private Button aiTabButton;
        [SerializeField] private Image playerTabBackground;
        [SerializeField] private Image aiTabBackground;
        [SerializeField] private Image aiStatusDot;
        [SerializeField] private GameObject playerUnreadBadge;
        [SerializeField] private GameObject aiUnreadBadge;
        [SerializeField] private TMP_Text playerUnreadText;
        [SerializeField] private TMP_Text aiUnreadText;

        [Header("Günlükler")]
        [SerializeField] private ScrollRect playerLog;
        [SerializeField] private ScrollRect aiLog;

        [Header("Giriş")]
        [SerializeField] private TMP_InputField input;
        [SerializeField] private Button sendButton;
        [SerializeField] private TMP_Text sendLabel;

        [Header("Prefab'lar")]
        [SerializeField] private ChatMessageView messagePrefab;
        [SerializeField] private AiPlanCardView planCardPrefab;

        [Header("Servisler")]
        [SerializeField] private AiGatewayClient gateway;
        [SerializeField] private PlayerChatService chatService;
        [SerializeField] private AiGatewayLauncher launcher;

        [Header("Görünüm")]
        [Tooltip("HUD panel rengi (sekme butonlarının zemini). Boşsa Resources/HudStyle yüklenir.")]
        [SerializeField] private HudStyle hudStyle;

        [Header("AI Komutan kuralları")]
        [Tooltip("Plan başına en fazla aksiyon (gateway şeması maxItems ile uyumlu; varsayılan 8).")]
        [SerializeField, Range(1, 8)] private int maxPlanActions = AiPlanSchema.DefaultMaxActions;

        private Tab activeTab = Tab.Ai;
        private int playerUnread;
        private int aiUnread;
        private int lastSubmitFrame = -1;
        private ChatMessageView pendingAiMessage;
        private HudTabButtonVisual playerTabVisual;
        private HudTabButtonVisual aiTabVisual;
        private readonly AiQuestionGate questionGate = new AiQuestionGate();
        private string lastEvidence = string.Empty;
        private readonly GameCommandsAiGateway commandGateway = new GameCommandsAiGateway();
        private readonly Dictionary<Tab, Queue<GameObject>> history = new Dictionary<Tab, Queue<GameObject>>
        {
            { Tab.Player, new Queue<GameObject>() },
            { Tab.Ai, new Queue<GameObject>() },
        };

        public Tab ActiveTab => activeTab;

        /// <summary>VsAI maçı: rakip insan olmadığı için yalnızca AI Komutan sohbeti var (sekme seçimi gizli).</summary>
        public bool IsAiOnly => aiOnly;
        private bool aiOnly;

        /// <summary>
        /// Bu maç VsAI mı? TeamContext maç kurulunca kilitlenir; panel daha önce başlarsa offline odanın "matchType"
        /// özelliğine bakılır (VsAI yalnızca offline odada geçerlidir).
        /// </summary>
        private static bool IsVsAiMatch =>
            RTS.Core.TeamContext.IsVsAI ||
            (Photon.Pun.PhotonNetwork.OfflineMode && Photon.Pun.PhotonNetwork.InRoom && Photon.Pun.PhotonNetwork.CurrentRoom != null &&
             RTS.Core.TeamContext.ReadIsVsAI(Photon.Pun.PhotonNetwork.CurrentRoom.CustomProperties));

        // ------------------------------------------------------------------------------------- kurulum

        /// <summary>Sahneye kayıtlı panel objelerini buraya bağlar.</summary>
        public void AssignReferences(Button playerTab, Button aiTab, Image aiDot,
            GameObject playerBadge, GameObject aiBadge, TMP_Text playerBadgeText, TMP_Text aiBadgeText,
            ScrollRect playerScroll, ScrollRect aiScroll, TMP_InputField inputField, Button send, TMP_Text sendText,
            ChatMessageView messageTemplate, AiPlanCardView planTemplate,
            AiGatewayClient gatewayClient, PlayerChatService playerChat, AiGatewayLauncher gatewayLauncher)
        {
            playerTabButton = playerTab; aiTabButton = aiTab;
            playerTabBackground = playerTab != null ? playerTab.targetGraphic as Image : null;
            aiTabBackground = aiTab != null ? aiTab.targetGraphic as Image : null;
            aiStatusDot = aiDot;
            playerUnreadBadge = playerBadge; aiUnreadBadge = aiBadge; playerUnreadText = playerBadgeText; aiUnreadText = aiBadgeText;
            playerLog = playerScroll; aiLog = aiScroll; input = inputField; sendButton = send; sendLabel = sendText;
            messagePrefab = messageTemplate; planCardPrefab = planTemplate;
            gateway = gatewayClient; chatService = playerChat; launcher = gatewayLauncher;
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            if (gateway == null) gateway = AiGatewayClient.Instance;
            if (chatService == null) chatService = PlayerChatService.Instance;
            if (launcher == null) launcher = AiGatewayLauncher.Instance;
            if (playerLog == null || aiLog == null || input == null || messagePrefab == null)
            {
                Debug.LogWarning("[ChatPanelController] Sohbet paneli referansları eksik; Game sahnesindeki ChatPanel objesini ve Inspector referanslarını kontrol edin.");
                enabled = false;
                return;
            }

            if (hudStyle == null) hudStyle = HudStyle.Load();
            playerTabVisual = playerTabButton.GetComponent<HudTabButtonVisual>();
            aiTabVisual = aiTabButton.GetComponent<HudTabButtonVisual>();
            AiPlanSchema.MaxActions = maxPlanActions;
            AiPlanDecisionLog.Recorded += ForwardDecisionToGateway;

            playerTabButton.onClick.AddListener(() => SwitchTab(Tab.Player));
            aiTabButton.onClick.AddListener(() => SwitchTab(Tab.Ai));
            sendButton.onClick.AddListener(Submit);
            input.characterLimit = PlayerChatService.MaxMessageLength;
            input.onSubmit.AddListener(_ => Submit());
            input.onValueChanged.AddListener(_ => RefreshSendButton()); // boş kutuda Gönder pasif
            if (chatService != null)
            {
                chatService.OnMessage += HandlePlayerMessage;
                chatService.OnIncomingBlocked += HandleIncomingBlocked;
            }
            Loc.LanguageChanged += RefreshStaticTexts;
            if (launcher != null) launcher.StateChanged += HandleLauncherState;

            ClearLog(playerLog);
            ClearLog(aiLog);
            SwitchTab(Tab.Ai);
            AddSystem(Tab.Ai, Loc.T("Ask the AI Commander about your economy, army, visible enemies or the game rules. Plans are only executed after you approve them."));
            if (IsVsAiMatch)
            {
                ApplyAiOnlyMode();
            }
            else
            {
                AddSystem(Tab.Player, PlayerChatService.HasOpponentConnection
                    ? Loc.T("Messages are sent to your opponent.")
                    : Loc.T("No opponent is connected."));
            }

            // Başlatıcı bu nesneden önce durum değiştirmiş olabilir (Start sırası garanti değil)
            if (launcher != null && launcher.Current != AiGatewayLauncher.State.Idle)
                HandleLauncherState(launcher.Current, launcher.LastMessage);
            else
                RefreshStatusDot(AiGatewayLauncher.State.Idle);
        }

        private void OnDisable()
        {
            if (chatService != null)
            {
                chatService.OnMessage -= HandlePlayerMessage;
                chatService.OnIncomingBlocked -= HandleIncomingBlocked;
            }
            Loc.LanguageChanged -= RefreshStaticTexts;
            AiPlanDecisionLog.Recorded -= ForwardDecisionToGateway;
            if (launcher != null) launcher.StateChanged -= HandleLauncherState;
        }

        // ------------------------------------------------------------------------------------- AI başlatıcı durumu

        private AiGatewayLauncher.State lastShownState = AiGatewayLauncher.State.Idle;

        /// <summary>AI bileşenlerinin otomatik açılış durumu: AI sekmesindeki nokta + önemli adımlarda sistem mesajı.</summary>
        private void HandleLauncherState(AiGatewayLauncher.State state, string message)
        {
            RefreshStatusDot(state);
            bool worthAMessage = state == AiGatewayLauncher.State.Starting || state == AiGatewayLauncher.State.Failed ||
                                 (state == AiGatewayLauncher.State.Ready && lastShownState == AiGatewayLauncher.State.Starting);
            if (worthAMessage && !string.IsNullOrEmpty(message))
            {
                Color? color = null;
                if (state == AiGatewayLauncher.State.Failed) color = UITheme.Danger;
                AddSystem(Tab.Ai, Loc.T(message), color);
            }
            if (state != AiGatewayLauncher.State.Checking) lastShownState = state;
        }

        private void RefreshStatusDot(AiGatewayLauncher.State state)
        {
            if (aiStatusDot == null) return;
            switch (state)
            {
                case AiGatewayLauncher.State.Ready: aiStatusDot.color = UITheme.Success; break;
                case AiGatewayLauncher.State.Failed: aiStatusDot.color = UITheme.Danger; break;
                case AiGatewayLauncher.State.Starting:
                case AiGatewayLauncher.State.Checking: aiStatusDot.color = UITheme.Warning; break;
                default: aiStatusDot.color = UITheme.TextMuted; break;
            }
        }

        private static void ClearLog(ScrollRect log)
        {
            // Editörde kalmış örnek satırlar varsa temizlenir
            for (int i = log.content.childCount - 1; i >= 0; i--) Destroy(log.content.GetChild(i).gameObject);
        }

        /// <summary>
        /// VsAI: Rakip / AI sekme seçim şeridi gizlenir, panel şeridin boşalttığı alana doğru genişler ve sohbet kalıcı olarak
        /// AI Komutan sekmesinde kalır (Tab tuşu ve oyuncu mesajları devre dışı). Çok oyunculu modda hiçbir şey değişmez.
        /// </summary>
        private void ApplyAiOnlyMode()
        {
            if (aiOnly) return;
            aiOnly = true;
            Transform rail = playerTabButton != null ? playerTabButton.transform.parent : null;
            if (rail != null && rail != transform) rail.gameObject.SetActive(false);
            else
            {
                if (playerTabButton != null) playerTabButton.gameObject.SetActive(false);
                if (aiTabButton != null) aiTabButton.gameObject.SetActive(false);
            }
            if (transform is RectTransform panel)
                panel.offsetMin = new Vector2(ChatPanelStyler.TabRailX, panel.offsetMin.y);
            SwitchTab(Tab.Ai);
        }

        private void Update()
        {
            // Maç türü panel başladıktan sonra kilitlenmiş olabilir (sahne doğrudan açılınca offline oda sonradan kurulur)
            if (!aiOnly && IsVsAiMatch) ApplyAiOnlyMode();

            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            bool typing = UIInputGuard.IsTyping && EventSystem.current.currentSelectedGameObject == input.gameObject;
            if (!UIInputGuard.IsTyping && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) && Time.frameCount != lastSubmitFrame)
            {
                FocusInput();
            }
            else if (typing && kb.escapeKey.wasPressedThisFrame)
            {
                input.DeactivateInputField();
                EventSystem.current.SetSelectedGameObject(null);
            }
            else if (!aiOnly && !UIInputGuard.IsTyping && kb.tabKey.wasPressedThisFrame)
            {
                SwitchTab(activeTab == Tab.Ai ? Tab.Player : Tab.Ai);
            }
        }

        private void FocusInput()
        {
            EventSystem.current?.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
        }

        // ------------------------------------------------------------------------------------- sekmeler

        public void SwitchTab(Tab tab)
        {
            if (aiOnly) tab = Tab.Ai; // VsAI: yalnızca AI Komutan
            activeTab = tab;
            playerLog.gameObject.SetActive(tab == Tab.Player);
            aiLog.gameObject.SetActive(tab == Tab.Ai);
            if (tab == Tab.Player) playerUnread = 0; else aiUnread = 0;
            RefreshStaticTexts();
            ScrollToBottom(tab == Tab.Player ? playerLog : aiLog);
            UIStyler.ReleaseSelection(playerTabButton.gameObject);
            UIStyler.ReleaseSelection(aiTabButton.gameObject);
        }

        private void RefreshStaticTexts()
        {
            RefreshSendButton();
            if (input.placeholder is TMP_Text ph)
            {
                ph.text = activeTab == Tab.Ai
                    ? Loc.T("Ask the AI Commander... (Enter)")
                    : Loc.T("Message your opponent... (Enter)");
            }

            // İkon sekmeler: aktif sekme HUD renginin biraz açık tonu + tam opak ikon; pasif sekme ikonu %60 opak.
            // Çizgi / kenarlık / sarı renk kullanılmaz (HudTabButtonVisual).
            if (playerTabVisual != null) playerTabVisual.SetActiveTab(activeTab == Tab.Player);
            else if (playerTabBackground != null) playerTabBackground.color = activeTab == Tab.Player ? hudStyle.Active : hudStyle.panelColor;
            if (aiTabVisual != null) aiTabVisual.SetActiveTab(activeTab == Tab.Ai);
            else if (aiTabBackground != null) aiTabBackground.color = activeTab == Tab.Ai ? hudStyle.Active : hudStyle.panelColor;
            RefreshBadges();
        }

        // ------------------------------------------------------------------------------------- gönder butonu

        /// <summary>
        /// Gönder yalnızca kutuda (boşluk dışında) yazı varken aktiftir. Süre tabanlı bekleme yoktur: LLM önceki soruyu
        /// yanıtlarken de soru gönderilebilir; genel "ne yapmalıyım?" sorularına Laya anında cevap verir, diğerleri için
        /// "hâlâ yanıtlıyor" mesajı gösterilir (AiQuestionGate LLM'e aynı anda tek soru gitmesini sağlar).
        /// </summary>
        private void RefreshSendButton()
        {
            if (sendButton == null) return;
            sendButton.interactable = input != null && !string.IsNullOrWhiteSpace(input.text);
            Loc.SetText(sendLabel, Loc.T("Send"));
        }

        private void RefreshBadges()
        {
            if (playerUnreadBadge != null) playerUnreadBadge.SetActive(playerUnread > 0);
            if (aiUnreadBadge != null) aiUnreadBadge.SetActive(aiUnread > 0);
            if (playerUnreadText != null) playerUnreadText.text = playerUnread > 9 ? "9+" : playerUnread.ToString();
            if (aiUnreadText != null) aiUnreadText.text = aiUnread > 9 ? "9+" : aiUnread.ToString();
        }

        private void MarkUnread(Tab tab)
        {
            if (tab == activeTab) return;
            if (tab == Tab.Player) playerUnread++; else aiUnread++;
            RefreshBadges();
        }

        // ------------------------------------------------------------------------------------- mesajlar

        private ChatMessageView AddMessage(Tab tab, string sender, Color senderColor, string body, string meta = null, Color? bodyColor = null)
        {
            ScrollRect log = tab == Tab.Player ? playerLog : aiLog;
            ChatMessageView view = Instantiate(messagePrefab, log.content);
            view.gameObject.SetActive(true);
            view.Set(sender, senderColor, body, meta, bodyColor);
            Track(tab, view.gameObject);
            MarkUnread(tab);
            ScrollToBottom(log);
            return view;
        }

        private void AddSystem(Tab tab, string text, Color? color = null)
        {
            AddMessage(tab, null, UITheme.TextMuted, text, null, color ?? UITheme.TextMuted);
        }

        private void Track(Tab tab, GameObject go)
        {
            Queue<GameObject> q = history[tab];
            q.Enqueue(go);
            while (q.Count > MaxMessagesPerLog)
            {
                GameObject old = q.Dequeue();
                if (old != null) Destroy(old);
            }
        }

        private void ScrollToBottom(ScrollRect log)
        {
            Canvas.ForceUpdateCanvases();
            log.verticalNormalizedPosition = 0f;
        }

        private void HandleIncomingBlocked(string sender)
        {
            AddSystem(Tab.Player, Loc.F("A message from {0} was blocked because it contained profanity or insults.", sender), UITheme.Warning);
        }

        private void HandlePlayerMessage(string sender, string text, bool isLocal)
        {
            Color c = isLocal ? UITheme.Accent : TeamColorHelper.GetColor(PlayerSlots.GetOpponentActor(RTS.Resources.ResourceManager.LocalPlayerActorNumber));
            AddMessage(Tab.Player, sender, c, text);
        }

        // ------------------------------------------------------------------------------------- gönderme

        private void Submit()
        {
            lastSubmitFrame = Time.frameCount;
            string text = PlayerChatService.Sanitize(input.text);
            input.text = string.Empty;
            if (text.Length == 0)
            {
                input.DeactivateInputField();
                EventSystem.current?.SetSelectedGameObject(null);
                return;
            }

            if (activeTab == Tab.Player)
            {
                string error = "No opponent is connected.";
                if (chatService == null || !chatService.Send(text, out error))
                {
                    AddSystem(Tab.Player, Loc.T(error),
                        error == PlayerChatService.ProfanityBlockedMessage ? UITheme.Warning : (Color?)null);
                }
            }
            else
            {
                AskAi(text);
            }

            if (activeTab == Tab.Player)
            {
                FocusInput(); // oyuncu sohbetinde seri yazışma için odak korunur
            }
            else
            {
                // AI cevabı birkaç saniye sürer: bu sırada WASD / kısayollar oyunda çalışsın
                input.DeactivateInputField();
                EventSystem.current?.SetSelectedGameObject(null);
            }
        }

        private void AskAi(string question)
        {
            AddMessage(Tab.Ai, Loc.T("You"), UITheme.Accent, question);

            if (question.StartsWith("/"))
            {
                RunDebugCommand(question.Trim().ToLowerInvariant()); // yerel demo komutları (LLM çağrısı yok)
                return;
            }
            if (gateway == null)
            {
                AddSystem(Tab.Ai, Loc.T("AI gateway is not running. Start it with ai/start_gateway.bat."));
                return;
            }
            if (launcher != null && (launcher.Current == AiGatewayLauncher.State.Starting || launcher.Current == AiGatewayLauncher.State.Checking))
            {
                AddSystem(Tab.Ai, Loc.T("The AI Commander is still starting, please wait a moment."));
                return;
            }
            if (launcher != null && launcher.Current == AiGatewayLauncher.State.Failed)
            {
                launcher.EnsureRunning(); // ör. Ollama sonradan açıldıysa yeniden dener
                AddSystem(Tab.Ai, Loc.T("Trying to start the AI Commander again..."));
                return;
            }
            if (questionGate.IsWaitingForAnswer || gateway.IsBusy)
            {
                // En yeni soru kazanır: önceki sorunun cevabı iptal edilir (gateway LLM çağrısını durdurur), beklemek yok
                gateway.CancelAsk();
                if (pendingAiMessage != null)
                    pendingAiMessage.Set(Loc.T("AI Commander"), UITheme.TextMuted, Loc.T("Cancelled: replaced by your new question."));
                pendingAiMessage = null;
                questionGate.Complete();
            }
            questionGate.TryBegin();
            int id = ++questionSeq;

            AiSafeSnapshot snapshot = AiSnapshotBuilder.Build();
            RefreshSendButton();
            // 1) Laya: anlık öneri (kurallar + kNN belleği, milisaniyeler). 2) LLM: ayrıntılı strateji (saniyeler).
            // İkisi de coroutine'dir; oyun hiçbirini beklemez. Anlık öneri gelmezse (eski gateway / hata) doğrudan LLM'e geçilir.
            // Bu arada daha yeni bir soru sorulduysa (id eskidi) bu sorunun devamı başlatılmaz.
            gateway.Advise(question, snapshot,
                advice => { if (id == questionSeq) StartDetailedAnswer(question, snapshot, ShowInstantAdvice(advice)); },
                _ => { if (id == questionSeq) StartDetailedAnswer(question, snapshot, false); });
        }

        private int questionSeq;

        /// <summary>Genel "ne yapmalıyım?" sorusunda Laya'nın önerisini gerekçesi ve plan kartıyla hemen gösterir.</summary>
        private bool ShowInstantAdvice(AiAdviseResponse a)
        {
            if (a == null || !a.applicable || string.IsNullOrEmpty(a.answer)) return false;
            string meta = Loc.F("Instant advice (Laya) | {0} ms", Mathf.Max(1, Mathf.RoundToInt(a.latency_ms)));
            AddMessage(Tab.Ai, Loc.T("Laya"), UITheme.Gold, a.answer, meta);
            lastEvidence = a.plan != null ? a.plan.summary : string.Empty;
            if (a.has_plan && a.plan != null) ShowPlan(a.request_id, a.plan, a.action_warnings, false);
            return true;
        }

        private void StartDetailedAnswer(string question, AiSafeSnapshot snapshot, bool instantShown)
        {
            if (gateway == null)
            {
                HandleAiError("AI gateway is not running. Start it with ai/start_gateway.bat.");
                return;
            }
            string waiting = instantShown ? Loc.T("Preparing a detailed strategy...") : Loc.T("Thinking...");
            pendingAiMessage = AddMessage(Tab.Ai, Loc.T("AI Commander"), UITheme.Cyan, waiting, null, UITheme.TextMuted);
            gateway.Ask(question, snapshot, HandleAiResponse, HandleAiError);
        }

        private void HandleAiError(string error)
        {
            questionGate.Complete();
            RefreshSendButton();
            string text = Loc.T(error);
            if (pendingAiMessage != null) pendingAiMessage.Set(Loc.T("AI Commander"), UITheme.Danger, text);
            else AddSystem(Tab.Ai, text);
            pendingAiMessage = null;
            MarkUnread(Tab.Ai);
            // Gateway sonradan kapandıysa (ör. elle kapatıldı) otomatik yeniden başlatmayı dene
            if (launcher != null && error != null && error.Contains("not running")) launcher.EnsureRunning();
        }

        private void HandleAiResponse(AiAskResponse r)
        {
            questionGate.Complete();
            RefreshSendButton();
            string meta = BuildMeta(r);
            lastEvidence = BuildEvidence(r);
            if (pendingAiMessage != null) pendingAiMessage.Set(Loc.T("AI Commander"), UITheme.Cyan, r.answer, meta);
            else AddMessage(Tab.Ai, Loc.T("AI Commander"), UITheme.Cyan, r.answer, meta);
            pendingAiMessage = null;
            MarkUnread(Tab.Ai);
            ScrollToBottom(aiLog);

            if (r.rejected_actions != null)
            {
                for (int i = 0; i < r.rejected_actions.Length; i++)
                {
                    AiRejectedAction rej = r.rejected_actions[i];
                    // Soft mask: kurallara uygun ama bu aşamada anlamsız aksiyon (ör. düşman ordusu yokken okçu üretmek)
                    if (rej.reason != null && rej.reason.StartsWith("Not useful now"))
                        AddSystem(Tab.Ai, Loc.F("AI action skipped ({0}): not useful in the current phase.", rej.action_type));
                    else
                        AddSystem(Tab.Ai, Loc.F("Invalid AI action rejected by schema ({0}): {1}", rej.action_type, rej.reason));
                }
            }

            if (r.has_plan && r.plan != null) ShowPlan(r.request_id, r.plan, r.action_warnings, r.limited_confidence);
        }

        private static string BuildMeta(AiAskResponse r)
        {
            List<string> parts = new List<string>();
            if (r.tools_used != null && r.tools_used.Length > 0) parts.Add(Loc.T("Tools") + ": " + string.Join(", ", r.tools_used));
            if (r.sources != null && r.sources.Length > 0) parts.Add(Loc.T("Sources") + ": " + string.Join(", ", r.sources));
            parts.Add($"{r.latency_ms} ms");
            if (r.security_flags != null && r.security_flags.Length > 0) parts.Add(Loc.T("Security log") + ": " + string.Join(", ", r.security_flags));
            return string.Join("  |  ", parts);
        }

        /// <summary>"Neden?" paneli: planın özeti, güveni ve dayandığı araçlar / bilgi kaynakları (LLM çağrısı yapılmaz).</summary>
        private static string BuildEvidence(AiAskResponse r)
        {
            List<string> lines = new List<string>();
            if (r.plan != null && !string.IsNullOrEmpty(r.plan.summary)) lines.Add(r.plan.summary);
            if (r.tools_used != null && r.tools_used.Length > 0) lines.Add(Loc.T("Tools") + ": " + string.Join(", ", r.tools_used));
            if (r.sources != null && r.sources.Length > 0) lines.Add(Loc.T("Sources") + ": " + string.Join(", ", r.sources));
            return string.Join("\n", lines);
        }

        /// <summary>Plan Unity'de şemaya göre yeniden süzülür; şemaya uymayan aksiyon kartta hiç gösterilmez.</summary>
        private void ShowPlan(string requestId, AiActionPlan plan, string[] warnings, bool limited)
        {
            List<AiAction> valid = new List<AiAction>();
            List<string> validWarnings = new List<string>();
            List<AiPlanSchema.Rejection> rejected = AiPlanSchema.Filter(plan, valid);
            for (int i = 0; i < rejected.Count; i++)
            {
                AddSystem(Tab.Ai, Loc.F("Invalid AI action rejected by schema ({0}): {1}", rejected[i].Action != null ? rejected[i].Action.action_type : "?", Loc.T(rejected[i].Reason)));
            }
            if (valid.Count == 0) return;

            for (int i = 0, k = 0; plan.actions != null && i < plan.actions.Length; i++)
            {
                if (k < valid.Count && ReferenceEquals(plan.actions[i], valid[k]))
                {
                    validWarnings.Add(warnings != null && i < warnings.Length ? warnings[i] : string.Empty);
                    k++;
                }
            }

            // Oda ayarı maç başında kilitlenmiştir (AiRoomSettings.LockForMatch); kart ve oturum aynı değeri kullanır
            bool executionAllowed = AiRoomSettings.ExecutionAllowed;
            AiPlanSession session = new AiPlanSession(requestId, valid, AiSnapshotBuilder.CurrentMatchId());
            // Tek belirsiz seçim (hedef türü boş ATTACK) Laya'ya ŞİMDİ, arka planda sorulur; Uygula hiçbir zaman beklemez
            if (executionAllowed) AiPlanTargetResolver.Prefetch(valid);

            AiPlanCardView card = Instantiate(planCardPrefab, aiLog.content);
            card.gameObject.SetActive(true);
            Track(Tab.Ai, card.gameObject);
            card.Show(valid, validWarnings, plan.confidence, limited, executionAllowed, lastEvidence,
                () => ApplySelected(session, card),
                () => RejectPlan(session, card));
            if (!executionAllowed) session.MarkAdviceOnly(); // danışma modu: plan kaydedilir ve kapanır
            ScrollToBottom(aiLog);
        }

        /// <summary>
        /// "Seçilenleri Uygula": yalnızca işaretli maddeler, plandaki sırayla, GÜNCEL duruma karşı yeniden doğrulanıp
        /// GameCommands üzerinden uygulanır (AiPlanSession). Geçici nedenle (boşta işçi, kaynak, nüfus, kuyruk...)
        /// uygulanamayan madde koşul sağlanana kadar bekler (yetersizlikte en fazla AiPlanSession.ShortageWaitSeconds) ve
        /// müsait olunca hemen uygulanır; kart bu sırada
        /// her maddenin durumunu gösterir. aiExec kapalıysa oturum hiçbir şey uygulamaz.
        /// </summary>
        private void ApplySelected(AiPlanSession session, AiPlanCardView card)
        {
            if (!session.Begin(card.GetSelection(), AiRoomSettings.ExecutionAllowed))
            {
                AddSystem(Tab.Ai, Loc.T("In this room AI plans are shown as suggestions only."), UITheme.Warning);
                card.ShowResults(false, null);
                return;
            }
            bool done = session.Step(commandGateway, Time.time);
            card.ShowResults(true, session.Results, !done);
            ScrollToBottom(aiLog);
            if (!done) StartCoroutine(RunPlanInOrder(session, card));
        }

        /// <summary>Bekleyen plan maddelerini yarım saniyede bir yeniden dener; kart her denemede güncellenir.</summary>
        private System.Collections.IEnumerator RunPlanInOrder(AiPlanSession session, AiPlanCardView card)
        {
            WaitForSeconds delay = new WaitForSeconds(0.5f);
            bool done = false;
            while (!done)
            {
                yield return delay;
                if (GameCommands.CommandsLocked) break; // maç bitti: kalan maddeler uygulanmaz
                done = session.Step(commandGateway, Time.time);
                if (card != null) card.ShowResults(true, session.Results, !done);
            }
        }

        private void RejectPlan(AiPlanSession session, AiPlanCardView card)
        {
            session.Reject(AiRoomSettings.ExecutionAllowed); // oyun durumu değişmez, yalnızca kayıt
            card.ShowResults(false, null);
            ScrollToBottom(aiLog);
        }

        /// <summary>Plan karar kaydını gateway'in denetim günlüğüne de gönderir (değerlendirme metrikleri için).</summary>
        private void ForwardDecisionToGateway(AiPlanDecisionRecord record)
        {
            if (gateway != null && record != null && !record.request_id.StartsWith("local")) gateway.SendPlanDecision(record);
        }

        // ------------------------------------------------------------------------------------- demo komutları

        /// <summary>
        /// Demo senaryoları için LLM'siz yerel komutlar:
        ///  /test-invalid : şemaya UYGUN ama oyun kuralına aykırı plan (Ahır yokken 20 süvari) → onaylanırsa GameActionValidator reddeder
        ///  /test-schema  : şemaya UYMAYAN plan (bilinmeyen aksiyon, negatif sayı) → kart bile oluşmadan reddedilir
        /// </summary>
        private void RunDebugCommand(string cmd)
        {
            if (cmd == "/test-invalid")
            {
                AiActionPlan plan = new AiActionPlan
                {
                    summary = "Replayed invalid plan",
                    confidence = 0.5f,
                    actions = new[]
                    {
                        new AiAction { action_type = "TRAIN_UNIT", unit_type = "Cavalry", count = 20, reason = "Replayed test: needs a Stable and 1600 food." },
                        new AiAction { action_type = "RESEARCH", tech_line = "weapon", reason = "Replayed test: needs a Blacksmith." },
                    }
                };
                AddSystem(Tab.Ai, Loc.T("Test plan injected locally (no AI). Approve it to see GameActionValidator reject it."));
                ShowPlan("local-test-invalid", plan, null, false);
            }
            else if (cmd == "/test-schema")
            {
                AiActionPlan plan = new AiActionPlan
                {
                    summary = "Replayed schema-invalid plan",
                    confidence = 0.5f,
                    actions = new[]
                    {
                        new AiAction { action_type = "DELETE_ENEMY_BASE", reason = "unknown action type" },
                        new AiAction { action_type = "TRAIN_UNIT", unit_type = "Spearman", count = -5, reason = "negative unit count" },
                    }
                };
                AddSystem(Tab.Ai, Loc.T("Schema-invalid test plan injected locally (no AI)."));
                ShowPlan("local-test-schema", plan, null, false);
            }
            else if (cmd == "/test-attack")
            {
                // Sis altındaki bir bölgeye ATTACK (doğrulayıcı "Hedef görünür değil" demeli) + görünür bir düşmana ATTACK +
                // GATHER. Görünür hedef seçimi yalnızca güvenli snapshot'taki (fog-filtreli) bilgiden yapılır.
                AiSafeSnapshot snap = AiSnapshotBuilder.Build();
                HashSet<string> seen = new HashSet<string>();
                foreach (AiEnemyGroup e in snap.visible_enemies) seen.Add(e.region);
                foreach (AiEnemyGroup e in snap.visible_enemy_buildings) seen.Add(e.region);
                string hiddenZone = "NorthEast";
                for (int i = AiPlanSchema.Zones.Length - 1; i >= 0; i--)
                {
                    string z = AiPlanSchema.Zones[i];
                    if (!seen.Contains(z) && z != snap.base_region) { hiddenZone = z; break; }
                }

                List<AiAction> actions = new List<AiAction>
                {
                    new AiAction { action_type = "ATTACK", target_zone = hiddenZone, target_type = "TownCenter", count = 2,
                                   reason = "Replayed test: the target is under fog of war." },
                };
                if (snap.visible_enemies.Length > 0)
                {
                    AiEnemyGroup v = snap.visible_enemies[0];
                    actions.Add(new AiAction { action_type = "ATTACK", target_zone = v.region, target_type = v.type, count = 1,
                                               reason = "Replayed test: a currently visible enemy." });
                }
                actions.Add(new AiAction { action_type = "GATHER", resource_type = "Wood", count = 1,
                                           reason = "Replayed test: one idle worker to wood." });

                AddSystem(Tab.Ai, Loc.T("Test plan with ATTACK and GATHER injected locally (no AI)."));
                ShowPlan("local-test-attack", new AiActionPlan { summary = "Replayed ATTACK / GATHER plan", confidence = 0.5f, actions = actions.ToArray() }, null, false);
            }
            else
            {
                AddSystem(Tab.Ai, Loc.T("Commands: /test-invalid, /test-schema, /test-attack"));
            }
        }
    }
}
