using TMPro;
using UnityEngine;

namespace RTS.Localization
{
    /// <summary>
    /// Sahnede sabit duran (kodla değiştirilmeyen) bir TextMeshPro metnini etkin dile çevirir.
    /// <see cref="key"/> metnin İngilizce halidir; dil değiştiğinde metin anında güncellenir.
    /// Editör aracı (Tools/RTS/Apply UI Theme To Scenes) bu bileşeni sahnedeki metinlere kalıcı olarak ekler.
    /// <para>
    /// Güvenlik: Metin kod tarafından başka bir şeye çevrildiyse (ör. "Waiting... (1/2)") bileşen ona dokunmaz;
    /// yalnızca metin hâlâ anahtarın bir dildeki karşılığını gösteriyorsa günceller.
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Text))]
    public class LocalizedText : MonoBehaviour
    {
        [Tooltip("Metnin İngilizce hali (çeviri anahtarı).")]
        [SerializeField] private string key;

        private TMP_Text text;

        public string Key => key;

        /// <summary>Anahtarı değiştirir ve metni hemen etkin dilde yazar (kodla kullanım için).</summary>
        public void SetKey(string englishKey)
        {
            key = englishKey;
            ApplyForced();
        }

        private void Awake()
        {
            text = GetComponent<TMP_Text>();
        }

        private void OnEnable()
        {
            Loc.LanguageChanged -= Apply;
            Loc.LanguageChanged += Apply;
            Apply();
        }

        private void OnDisable()
        {
            Loc.LanguageChanged -= Apply;
        }

        /// <summary>Metin hâlâ anahtarın bir karşılığıysa etkin dile çevirir.</summary>
        public void Apply()
        {
            if (string.IsNullOrEmpty(key)) return;
            if (text == null) text = GetComponent<TMP_Text>();
            if (text == null) return;

            if (!Loc.IsAnyTranslationOf(text.text, key)) return;
            ApplyForced();
        }

        private void ApplyForced()
        {
            if (text == null) text = GetComponent<TMP_Text>();
            if (text == null || string.IsNullOrEmpty(key)) return;

            string shown = Loc.PrepareForDisplay(text, Loc.T(key));
            if (text.text != shown) text.text = shown;
        }

#if UNITY_EDITOR
        /// <summary>Editör aracı için: anahtarı metni değiştirmeden ayarlar (sahne İngilizce kaydedilir).</summary>
        public void EditorSetKey(string englishKey)
        {
            key = englishKey;
        }
#endif
    }
}
