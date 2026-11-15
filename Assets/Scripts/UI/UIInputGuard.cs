using TMPro;
using UnityEngine.EventSystems;

namespace RTS.UI
{
    /// <summary>
    /// Oyuncu bir metin alanına (ör. sohbet) yazarken klavye kısayollarının (WASD kamera, Esc seçimi bırakma /
    /// yerleştirme iptali) oyunu etkilememesi için tek kontrol noktası.
    /// </summary>
    public static class UIInputGuard
    {
        public static bool IsTyping
        {
            get
            {
                EventSystem es = EventSystem.current;
                if (es == null || es.currentSelectedGameObject == null) return false;
                TMP_InputField field = es.currentSelectedGameObject.GetComponent<TMP_InputField>();
                return field != null && field.isFocused;
            }
        }
    }
}
