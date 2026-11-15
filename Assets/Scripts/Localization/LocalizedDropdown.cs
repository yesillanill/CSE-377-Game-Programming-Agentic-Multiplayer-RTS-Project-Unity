using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace RTS.Localization
{
    /// <summary>
    /// TMP_Dropdown seçeneklerini İngilizce anahtarlarla tutar ve etkin dilde gösterir.
    /// Dil değiştiğinde seçenek yazıları seçili değer korunarak anında yenilenir.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Dropdown))]
    public class LocalizedDropdown : MonoBehaviour
    {
        [Tooltip("Seçeneklerin İngilizce halleri (çeviri anahtarları), sırası seçeneklerle aynı.")]
        [SerializeField] private List<string> optionKeys = new List<string>();

        private TMP_Dropdown dropdown;

        /// <summary>Yalnızca testler için: edit modunda da çeviri uygulansın.</summary>
        internal static bool TranslateInEditMode;

        public IReadOnlyList<string> OptionKeys => optionKeys;

        /// <summary>Dropdown'a İngilizce anahtarlarla seçenek atar (bileşen yoksa eklenir) ve etkin dilde gösterir.</summary>
        public static LocalizedDropdown SetOptions(TMP_Dropdown dropdown, IList<string> englishKeys, int value)
        {
            if (dropdown == null) return null;
            LocalizedDropdown ld = dropdown.GetComponent<LocalizedDropdown>();
            if (ld == null) ld = dropdown.gameObject.AddComponent<LocalizedDropdown>();
            ld.dropdown = dropdown;
            ld.optionKeys = new List<string>(englishKeys ?? new List<string>());
            ld.Rebuild(value);
            return ld;
        }

        private void Awake()
        {
            dropdown = GetComponent<TMP_Dropdown>();
        }

        private void OnEnable()
        {
            Loc.LanguageChanged -= HandleLanguageChanged;
            Loc.LanguageChanged += HandleLanguageChanged;
            HandleLanguageChanged();
        }

        private void OnDisable()
        {
            Loc.LanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged()
        {
            if (dropdown == null) dropdown = GetComponent<TMP_Dropdown>();
            if (dropdown == null || optionKeys == null || optionKeys.Count == 0) return;
            Rebuild(dropdown.value);
        }

        private void Rebuild(int value)
        {
            if (dropdown == null) dropdown = GetComponent<TMP_Dropdown>();
            if (dropdown == null) return;

            // Seçenek sayısı aynıysa sadece yazılar güncellenir (görsel / referanslar korunur)
            if (dropdown.options.Count != optionKeys.Count)
            {
                dropdown.options.Clear();
                for (int i = 0; i < optionKeys.Count; i++)
                {
                    dropdown.options.Add(new TMP_Dropdown.OptionData(string.Empty));
                }
            }

            // Editörde (sahne kaydedilirken) seçenekler her zaman İngilizce yazılır; çeviri yalnızca oyunda uygulanır
            bool translate = Application.isPlaying || TranslateInEditMode;
            for (int i = 0; i < optionKeys.Count; i++)
            {
                dropdown.options[i].text = translate ? Loc.T(optionKeys[i]) : optionKeys[i];
            }

            int clamped = optionKeys.Count > 0 ? Mathf.Clamp(value, 0, optionKeys.Count - 1) : 0;
            dropdown.SetValueWithoutNotify(clamped);
            dropdown.RefreshShownValue();

            // Liste açıkken dil değiştiyse kapat (açık listedeki eski yazılar kalmasın)
            if (dropdown.IsExpanded) dropdown.Hide();
        }
    }
}
