using UnityEngine;

namespace RTS.UI
{
    /// <summary>
    /// Birim ve binaların üzerindeki dünya uzayı (world-space) can barını kontrol eder.
    /// Yalnızca hasar alındığında (currentHealth < maxHealth) ve görünür durumdayken açılır (FAZ 5 & FAZ 6).
    /// </summary>
    public class HealthBarView : MonoBehaviour
    {
        [SerializeField] private Transform fillTransform;
        [SerializeField] private SpriteRenderer fillRenderer;
        [SerializeField] private SpriteRenderer backgroundRenderer;

        private bool isVisibleInFog = true;
        private int currentHp = 100;
        private int maxHp = 100;

        public void Initialize(Transform fill, SpriteRenderer fillSr, SpriteRenderer bgSr)
        {
            fillTransform = fill;
            fillRenderer = fillSr;
            backgroundRenderer = bgSr;
            UpdateVisual();
        }

        public void UpdateHealth(int current, int max)
        {
            currentHp = Mathf.Max(0, current);
            maxHp = Mathf.Max(1, max);
            UpdateVisual();
        }

        public void SetFogVisibility(bool visible)
        {
            isVisibleInFog = visible;
            UpdateVisual();
        }

        private void UpdateVisual()
        {
            bool damaged = currentHp < maxHp && currentHp > 0;
            bool shouldShow = damaged && isVisibleInFog;

            if (backgroundRenderer != null) backgroundRenderer.enabled = shouldShow;
            if (fillRenderer != null) fillRenderer.enabled = shouldShow;

            if (fillTransform != null)
            {
                float ratio = Mathf.Clamp01((float)currentHp / maxHp);
                Vector3 scale = fillTransform.localScale;
                scale.x = ratio;
                fillTransform.localScale = scale;

                // Sol hizalı bar dolgusu için pozisyon telafisi
                Vector3 pos = fillTransform.localPosition;
                pos.x = -(1f - ratio) * 0.5f;
                fillTransform.localPosition = pos;
            }

            if (fillRenderer != null)
            {
                float ratio = Mathf.Clamp01((float)currentHp / maxHp);
                fillRenderer.color = Color.Lerp(new Color(0.9f, 0.15f, 0.15f, 1f), new Color(0.2f, 0.85f, 0.25f, 1f), ratio);
            }
        }
    }
}

