using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Input alanı odaklandığında kenarlık çizgisini vurgu rengine geçirir, odak kaybolunca eski rengine döndürür.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_InputField))]
    public class UIInputFocusFx : MonoBehaviour
    {
        [SerializeField] private Image border;
        [SerializeField] private Color normalColor = Color.gray;
        [SerializeField] private Color focusedColor = Color.yellow;

        private TMP_InputField input;

        public void Configure(Image borderImage, Color normal, Color focused)
        {
            border = borderImage;
            normalColor = normal;
            focusedColor = focused;
            if (border != null) border.color = normalColor;
        }

        private void OnEnable()
        {
            input = GetComponent<TMP_InputField>();
            if (input == null) return;
            input.onSelect.AddListener(OnSelected);
            input.onDeselect.AddListener(OnDeselected);
        }

        private void OnDisable()
        {
            if (input == null) return;
            input.onSelect.RemoveListener(OnSelected);
            input.onDeselect.RemoveListener(OnDeselected);
            if (border != null) border.color = normalColor;
        }

        private void OnSelected(string _)
        {
            if (border != null) border.color = focusedColor;
        }

        private void OnDeselected(string _)
        {
            if (border != null) border.color = normalColor;
        }
    }
}
