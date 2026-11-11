using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Butonlara hafif bir "canlılık" kazandıran üzerine gelme / basma efekti:
    /// yumuşak ölçek animasyonu, kenar çizgisinin vurgu rengine geçişi ve
    /// buton pasifken (interactable = false) etiket metninin soluklaştırılması.
    /// </summary>
    [DisallowMultipleComponent]
    public class UIHoverFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        [SerializeField] private float hoverScale = 1.03f;
        [SerializeField] private float pressScale = 0.97f;
        [SerializeField] private float speed = 18f;

        [SerializeField] private Graphic glowGraphic;
        [SerializeField] private Color glowNormal;
        [SerializeField] private Color glowHover;
        [SerializeField] private TMP_Text label;

        private Selectable selectable;
        private Vector3 baseScale = Vector3.one;
        private float currentScale = 1f;
        private bool hovered;
        private bool pressed;

        public void Configure(Graphic glow, Color normal, Color hover, TMP_Text labelText, float hoverScaleValue = 1.03f)
        {
            glowGraphic = glow;
            glowNormal = normal;
            glowHover = hover;
            label = labelText;
            hoverScale = hoverScaleValue;
            if (glowGraphic != null) glowGraphic.color = glowNormal;
        }

        private void Awake()
        {
            selectable = GetComponent<Selectable>();
            baseScale = transform.localScale;
        }

        private void OnDisable()
        {
            hovered = false;
            pressed = false;
            currentScale = 1f;
            transform.localScale = baseScale;
            if (glowGraphic != null) glowGraphic.color = glowNormal;
        }

        private void Update()
        {
            bool interactable = selectable == null || selectable.IsInteractable();
            float target = 1f;
            if (interactable)
            {
                if (pressed) target = pressScale;
                else if (hovered) target = hoverScale;
            }

            float k = 1f - Mathf.Exp(-speed * Time.unscaledDeltaTime);
            if (!Mathf.Approximately(currentScale, target))
            {
                currentScale = Mathf.Lerp(currentScale, target, k);
                if (Mathf.Abs(currentScale - target) < 0.0005f) currentScale = target;
                transform.localScale = baseScale * currentScale;
            }

            if (glowGraphic != null)
            {
                Color glowTarget = interactable && hovered ? glowHover : glowNormal;
                glowGraphic.color = Color.Lerp(glowGraphic.color, glowTarget, k);
            }

            if (label != null)
            {
                float alphaTarget = interactable ? 1f : 0.4f;
                if (!Mathf.Approximately(label.alpha, alphaTarget))
                {
                    label.alpha = alphaTarget;
                }
            }
        }

        public void OnPointerEnter(PointerEventData eventData) { hovered = true; }
        public void OnPointerExit(PointerEventData eventData) { hovered = false; pressed = false; }
        public void OnPointerDown(PointerEventData eventData) { pressed = true; }
        public void OnPointerUp(PointerEventData eventData)
        {
            pressed = false;
            // Butonlar tıklandıktan sonra "Selected" durumunda takılı kalırsa hover rengi görünmez
            if (selectable is Button)
            {
                UIStyler.ReleaseSelection(gameObject);
            }
        }
    }
}
