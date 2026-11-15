using TMPro;
using UnityEngine;

namespace RTS.Chat
{
    /// <summary>
    /// Sohbet günlüğündeki tek bir mesaj satırı (Assets/Prefabs/UI/ChatMessage.prefab).
    /// Gönderen adı renkli ve kalın, gövde normal, isteğe bağlı alt bilgi (AI araç / kaynak günlüğü) küçük ve soluk yazılır.
    /// Kullanıcı metni &lt;noparse&gt; içinde gösterildiği için zengin metin etiketi enjekte edilemez.
    /// </summary>
    [RequireComponent(typeof(TextMeshProUGUI))]
    public class ChatMessageView : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI label;

        public TextMeshProUGUI Label
        {
            get
            {
                if (label == null) label = GetComponent<TextMeshProUGUI>();
                return label;
            }
        }

        public void Set(string sender, Color senderColor, string body, string meta = null, Color? bodyColor = null)
        {
            string hex = ColorUtility.ToHtmlStringRGB(senderColor);
            string text = string.IsNullOrEmpty(sender)
                ? string.Empty
                : $"<b><color=#{hex}><noparse>{Escape(sender)}</noparse></color></b>  ";
            string bodyHex = bodyColor.HasValue ? ColorUtility.ToHtmlStringRGB(bodyColor.Value) : null;
            string safeBody = $"<noparse>{Escape(body)}</noparse>";
            text += bodyHex != null ? $"<color=#{bodyHex}>{safeBody}</color>" : safeBody;
            if (!string.IsNullOrEmpty(meta))
            {
                text += $"\n<size=72%><color=#{ColorUtility.ToHtmlStringRGB(RTS.UI.UITheme.TextMuted)}><noparse>{Escape(meta)}</noparse></color></size>";
            }
            Label.text = text;
        }

        /// <summary>&lt;/noparse&gt; kapanışını engeller (metin içinden etiket kaçışı olmasın).</summary>
        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            // <noparse> içinde tüm etiketler düz metindir; yalnızca kapanış etiketinin kendisi kırılmalıdır
            return System.Text.RegularExpressions.Regex.Replace(s, "</\\s*noparse\\s*>", "</ noparse >",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
    }
}
