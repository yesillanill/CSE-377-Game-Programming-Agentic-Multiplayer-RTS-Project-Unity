using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Sohbet sekme butonu (AI / Oyuncu) görünümü. Button.transition = None; renkler HudStyle'dan doğrudan
    /// Image.color'a yazılır, böylece zemin hiçbir durumda beyaz olmaz ve çarpımsal renk karışması olmaz.
    ///  - Normal: HUD rengi; aktif sekme: HUD renginin biraz açık tonu
    ///  - Hover: biraz açık; basılı: biraz koyu; pasif (interactable=false): yarı saydam
    ///  - İkon her zaman beyaz; aktif olmayan sekmenin ikonu %60 opak
    /// Çizgi, kenarlık veya sarı renk kullanılmaz. Tıklama sonrası EventSystem seçimi bırakılır (vurgu takılı kalmaz).
    /// </summary>
    [RequireComponent(typeof(Button))]
    public class HudTabButtonVisual : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        [SerializeField] private Image background;
        [SerializeField] private Image icon;
        [SerializeField] private HudStyle style;

        private Button button;
        private bool isActiveTab;
        private bool hovered;
        private bool pressed;

        public void Configure(Image backgroundImage, Image iconImage, HudStyle hudStyle)
        {
            background = backgroundImage;
            icon = iconImage;
            style = hudStyle;
            Refresh();
        }

        private void Awake()
        {
            button = GetComponent<Button>();
            if (style == null) style = HudStyle.Load();
            button.onClick.AddListener(() => UIStyler.ReleaseSelection(gameObject));
        }

        private void OnEnable() => Refresh();

        private void OnDisable()
        {
            hovered = pressed = false;
        }

        public void SetActiveTab(bool active)
        {
            isActiveTab = active;
            Refresh();
        }

        public void OnPointerEnter(PointerEventData eventData) { hovered = true; Refresh(); }
        public void OnPointerExit(PointerEventData eventData) { hovered = false; pressed = false; Refresh(); }
        public void OnPointerDown(PointerEventData eventData) { pressed = true; Refresh(); }
        public void OnPointerUp(PointerEventData eventData) { pressed = false; Refresh(); }

        public void Refresh()
        {
            HudStyle s = style != null ? style : HudStyle.Load();
            if (button == null) button = GetComponent<Button>();
            bool interactable = button == null || button.IsInteractable();

            if (background != null)
            {
                Color c = isActiveTab ? s.Active : s.panelColor;
                if (!interactable) c = s.Disabled;
                else if (pressed) c = s.Pressed;
                else if (hovered) c = isActiveTab ? UITheme.Lighten(s.Active, s.hoverLighten * 0.5f) : s.Hover;
                background.color = c;
            }

            if (icon != null)
            {
                icon.color = new Color(1f, 1f, 1f, isActiveTab ? 1f : s.inactiveIconAlpha);
            }
        }
    }
}
