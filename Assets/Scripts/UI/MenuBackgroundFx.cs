using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Ana menü arka planındaki ızgara dokusunu yavaşça kaydırır ve vurgu ışımasını hafifçe "nefes aldırır".
    /// </summary>
    [DisallowMultipleComponent]
    public class MenuBackgroundFx : MonoBehaviour
    {
        [SerializeField] private RawImage grid;
        [SerializeField] private Image glow;
        [SerializeField] private float tileSize = 64f;
        [SerializeField] private Vector2 scrollSpeed = new Vector2(0.012f, 0.006f);

        [SerializeField] private float glowBaseAlpha;

        private RectTransform rectTransform;
        private Vector2 offset;

        public void Configure(RawImage gridImage, Image glowImage)
        {
            grid = gridImage;
            glow = glowImage;
            glowBaseAlpha = glow != null ? glow.color.a : 0f;
        }

        private void Awake()
        {
            rectTransform = transform as RectTransform;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            if (grid != null && rectTransform != null)
            {
                offset += scrollSpeed * dt;
                offset.x %= 1f;
                offset.y %= 1f;
                Vector2 size = rectTransform.rect.size;
                grid.uvRect = new Rect(offset.x, offset.y,
                    Mathf.Max(1f, size.x / tileSize),
                    Mathf.Max(1f, size.y / tileSize));
            }

            if (glow != null)
            {
                Color c = glow.color;
                c.a = glowBaseAlpha * (0.8f + 0.2f * Mathf.Sin(Time.unscaledTime * 0.8f));
                glow.color = c;
            }
        }
    }
}
