using System;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// Game sahnesindeki (AI_Systems) AI Komutan durum adaptörü. Eskiden Ollama'yı ve ai/start_gateway.bat'ı kendisi
    /// başlatıyordu; artık başlatma işini kalıcı <see cref="AiServiceLauncher"/> (MainMenu'de oluşur, DontDestroyOnLoad)
    /// yapar ve bu bileşen onun durumunu sohbet panelinin beklediği eski <see cref="State"/> API'sine çevirir:
    ///   AiServiceLauncher Starting → Starting | Ready → Ready | Degraded → LLM hazırsa Ready, değilse Failed (Commander için)
    ///   | Failed → Failed ("AI servisi kullanılamıyor"; oyun bozulmaz). Public API (State, StateChanged, Current,
    /// LastMessage, EnsureRunning) değişmedi.
    /// </summary>
    public class AiGatewayLauncher : MonoBehaviour
    {
        public enum State { Idle, Checking, Starting, Ready, Failed }

        public static AiGatewayLauncher Instance { get; private set; }

        /// <summary>(yeni durum, İngilizce açıklama — arayüz Loc.T ile çevirir)</summary>
        public event Action<State, string> StateChanged;

        [SerializeField] private bool autoStart = true;

        public State Current { get; private set; } = State.Idle;
        public string LastMessage { get; private set; } = string.Empty;

        private AiServiceLauncher service;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (service != null) service.StateChanged -= HandleServiceState;
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            if (autoStart) EnsureRunning();
        }

        /// <summary>Servis başlatıcıya bağlanır; servis başarısızsa yeniden denemesini ister.</summary>
        public void EnsureRunning()
        {
            if (service == null)
            {
                service = AiServiceLauncher.EnsureInstance();
                service.StateChanged += HandleServiceState;
            }
            else if (service.State == AiServiceState.Failed)
            {
                service.StartServices(); // "Trying to start the AI Commander again..."
            }
            HandleServiceState(service.State);
        }

        private void HandleServiceState(AiServiceState s)
        {
            switch (s)
            {
                case AiServiceState.Idle:
                case AiServiceState.Starting:
                    SetState(State.Starting, "Starting the AI Commander...");
                    break;
                case AiServiceState.Ready:
                    SetState(State.Ready, "AI Commander is ready.");
                    break;
                case AiServiceState.Degraded:
                    if (service.LlmUsable) SetState(State.Ready, "AI Commander is ready.");
                    else SetState(State.Failed, "The local language model (Ollama) is not running.");
                    break;
                default:
                    SetState(State.Failed, "AI service is unavailable.");
                    break;
            }
        }

        private void SetState(State s, string message)
        {
            if (Current == s && LastMessage == message) return;
            Current = s;
            LastMessage = message ?? string.Empty;
            StateChanged?.Invoke(s, LastMessage);
        }
    }
}
