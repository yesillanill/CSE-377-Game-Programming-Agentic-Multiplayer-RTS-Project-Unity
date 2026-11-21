using System;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RTS.Chat
{
    /// <summary>
    /// Oyuncular arası metin sohbeti (Photon PUN RaiseEvent). Game sahnesinde AI_Systems objesinde hazır bulunur.
    /// PhotonView gerektirmez; mesaj yalnızca odadaki diğer oyunculara gönderilir, yerel kopya doğrudan gösterilir.
    /// Gönderenin adı yükten değil Photon'un doğruladığı gönderici numarasından (EventData.Sender) alınır,
    /// böylece bir oyuncu kendini başkası gibi gösteremez. Metin kısaltılır ve zengin metin etiketleri temizlenir.
    /// </summary>
    public class PlayerChatService : MonoBehaviour, IOnEventCallback
    {
        public const byte ChatEventCode = 120;
        public const int MaxMessageLength = 200;
        private const float MinSecondsBetweenMessages = 0.6f;

        public static PlayerChatService Instance { get; private set; }

        /// <summary>(gönderen adı, metin, yerel oyuncu mu)</summary>
        public event Action<string, string, bool> OnMessage;

        /// <summary>
        /// Rakipten küfür / hakaret içeren mesaj geldi ve gösterilmedi (gönderen adı). Normal istemci böyle mesajı
        /// zaten göndermez; bu, değiştirilmiş bir istemciye karşı ikinci savunma hattıdır.
        /// </summary>
        public event Action<string> OnIncomingBlocked;

        /// <summary>Küfür / hakaret yüzünden gönderilmeyen mesaj için uyarı (İngilizce kaynak metin, Loc ile çevrilir).</summary>
        public const string ProfanityBlockedMessage = "Your message was not sent: profanity and insults are not allowed in chat.";

        private float lastSendTime = -10f;

        public static bool HasOpponentConnection =>
            PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && PhotonNetwork.CurrentRoom != null &&
            PhotonNetwork.CurrentRoom.PlayerCount > 1;

        private void Awake()
        {
            Instance = this;
        }

        private void OnEnable()
        {
            PhotonNetwork.AddCallbackTarget(this);
        }

        private void OnDisable()
        {
            PhotonNetwork.RemoveCallbackTarget(this);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Metni temizler: kontrol karakterleri (satır sonu dahil) kaldırılır, uzunluk sınırlanır.
        /// Zengin metin etiketleri ChatMessageView'da &lt;noparse&gt; ile etkisizleştirilir.
        /// </summary>
        public static string Sanitize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            System.Text.StringBuilder sb = new System.Text.StringBuilder(Mathf.Min(raw.Length, MaxMessageLength));
            foreach (char c in raw)
            {
                if (sb.Length >= MaxMessageLength) break;
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        public static string LocalName()
        {
            string n = PhotonNetwork.NickName;
            return string.IsNullOrWhiteSpace(n) ? "You" : Sanitize(n);
        }

        /// <summary>Mesajı gönderir. Başarısızsa (boş, çok hızlı, bağlantı yok) false ve İngilizce neden döner.</summary>
        public bool Send(string text, out string error)
        {
            error = null;
            string clean = Sanitize(text);
            if (clean.Length == 0)
            {
                error = "Message is empty.";
                return false;
            }
            if (ChatProfanityFilter.ContainsProfanity(clean))
            {
                // Mesaj rakibe hiç gönderilmez ve yerel günlüğe de yazılmaz; yalnızca uyarı gösterilir
                error = ProfanityBlockedMessage;
                return false;
            }
            if (Time.unscaledTime - lastSendTime < MinSecondsBetweenMessages)
            {
                error = "You are sending messages too fast.";
                return false;
            }
            if (!HasOpponentConnection)
            {
                error = "No opponent is connected.";
                return false;
            }

            lastSendTime = Time.unscaledTime;
            PhotonNetwork.RaiseEvent(ChatEventCode, clean,
                new RaiseEventOptions { Receivers = ReceiverGroup.Others },
                SendOptions.SendReliable);
            OnMessage?.Invoke(LocalName(), clean, true);
            return true;
        }

        public void OnEvent(EventData photonEvent)
        {
            if (photonEvent.Code != ChatEventCode) return;
            string text = Sanitize(photonEvent.CustomData as string);
            if (text.Length == 0) return;

            Player sender = PhotonNetwork.CurrentRoom != null ? PhotonNetwork.CurrentRoom.GetPlayer(photonEvent.Sender) : null;
            string name = sender != null && !string.IsNullOrWhiteSpace(sender.NickName) ? Sanitize(sender.NickName) : "Opponent";
            if (ChatProfanityFilter.ContainsProfanity(text))
            {
                OnIncomingBlocked?.Invoke(name);
                return;
            }
            OnMessage?.Invoke(name, text, false);
        }
    }
}
