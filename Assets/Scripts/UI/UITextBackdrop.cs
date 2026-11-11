using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Bir TMP metninin arkasına, metnin boyutuna göre kendini ayarlayan yuvarlatılmış bir zemin (pill) yerleştirir.
    /// Metin boşken veya obje kapalıyken zemin de gizlenir. Uyarı bildirimleri ve durum mesajları için kullanılır.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Text))]
    public class UITextBackdrop : MonoBehaviour
    {
        [SerializeField] private Image backdrop;
        [SerializeField] private Vector2 padding = new Vector2(28f, 12f);

        private TMP_Text text;
        private RectTransform textRect;

        public void Configure(Image backdropImage, Vector2 pad)
        {
            backdrop = backdropImage;
            padding = pad;
            Refresh();
        }

        private void Awake()
        {
            text = GetComponent<TMP_Text>();
            textRect = transform as RectTransform;
        }

        private void OnEnable()
        {
            Refresh();
        }

        private void OnDisable()
        {
            if (backdrop != null && backdrop.gameObject.activeSelf) backdrop.gameObject.SetActive(false);
        }

        private void LateUpdate()
        {
            Refresh();
        }

        private void Refresh()
        {
            if (backdrop == null) return;
            if (text == null) text = GetComponent<TMP_Text>();
            if (textRect == null) textRect = transform as RectTransform;

            bool show = isActiveAndEnabled && text != null && !string.IsNullOrEmpty(text.text);
            if (backdrop.gameObject.activeSelf != show) backdrop.gameObject.SetActive(show);
            if (!show) return;

            RectTransform bg = backdrop.rectTransform;
            float maxWidth = Mathf.Max(10f, textRect.rect.width);
            Vector2 preferred = text.GetPreferredValues(text.text, maxWidth, 0f);
            float w = Mathf.Min(preferred.x, maxWidth) + padding.x * 2f;
            float h = Mathf.Max(preferred.y, text.fontSize) + padding.y * 2f;

            // Zemin, metin dikdörtgeninin merkezine oturur (aynı ebeveyn altında kardeş obje)
            bg.anchorMin = new Vector2(0.5f, 0.5f);
            bg.anchorMax = new Vector2(0.5f, 0.5f);
            bg.pivot = new Vector2(0.5f, 0.5f);
            bg.sizeDelta = new Vector2(w, h);

            Rect r = textRect.rect;
            Vector2 localCenter = r.center;
            HorizontalAlignmentOptions hAlign = text.horizontalAlignment;
            if (hAlign == HorizontalAlignmentOptions.Left)
            {
                localCenter.x = r.xMin + w * 0.5f - padding.x;
            }
            else if (hAlign == HorizontalAlignmentOptions.Right)
            {
                localCenter.x = r.xMax - w * 0.5f + padding.x;
            }
            bg.position = textRect.TransformPoint(localCenter);
        }
    }
}
