using System;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Oyunun genel parlaklığını ayarlar. Tüm sahnelerin (UI dahil) üstünde duran, raycast almayan
    /// tam ekran bir katman, arkadaki görüntüyü parlaklık katsayısıyla çarpar.
    /// Değer PlayerPrefs'e kaydedilir ve sahneler arasında korunur.
    /// </summary>
    public class ScreenBrightness : MonoBehaviour
    {
        public const string BrightnessPrefKey = "RTS_Brightness";
        public const float MinBrightness = 0.5f;
        public const float MaxBrightness = 1.5f;
        public const float DefaultBrightness = 1f;

        private const string ShaderResourcePath = "Shaders/BrightnessOverlay";
        private const int OverlaySortingOrder = 32760;

        private static ScreenBrightness instance;

        /// <summary>Geçerli parlaklık katsayısı (1 = varsayılan).</summary>
        public static float Brightness { get; private set; } = DefaultBrightness;

        public static event Action BrightnessChanged;

        private Image overlay;
        private Material overlayMaterial;
        private bool usesShader;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            Brightness = Mathf.Clamp(PlayerPrefs.GetFloat(BrightnessPrefKey, DefaultBrightness), MinBrightness, MaxBrightness);

            if (instance != null) return;

            GameObject go = new GameObject("[ScreenBrightness]");
            DontDestroyOnLoad(go);
            go.AddComponent<ScreenBrightness>();
        }

        public static void SetBrightness(float value)
        {
            value = Mathf.Clamp(value, MinBrightness, MaxBrightness);
            // Varsayılan değere yakınken tam 1'e yapıştır (kaydırıcıda "nötr" noktayı bulmak kolay olsun)
            if (Mathf.Abs(value - DefaultBrightness) < 0.015f) value = DefaultBrightness;
            if (Mathf.Approximately(value, Brightness)) return;

            Brightness = value;
            PlayerPrefs.SetFloat(BrightnessPrefKey, Brightness);
            PlayerPrefs.Save();

            if (instance != null) instance.Apply();
            BrightnessChanged?.Invoke();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;

            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = OverlaySortingOrder;
            canvas.overrideSorting = true;

            GameObject overlayGo = new GameObject("BrightnessOverlay", typeof(RectTransform));
            overlayGo.transform.SetParent(transform, false);
            RectTransform rt = (RectTransform)overlayGo.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            overlay = overlayGo.AddComponent<Image>();
            overlay.raycastTarget = false;

            Shader shader = UnityEngine.Resources.Load<Shader>(ShaderResourcePath);
            usesShader = shader != null && shader.isSupported;
            if (usesShader)
            {
                overlayMaterial = new Material(shader) { name = "BrightnessOverlay (Runtime)", hideFlags = HideFlags.DontSave };
                overlay.material = overlayMaterial;
                overlay.color = Color.white;
            }

            Apply();
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            if (overlayMaterial != null) Destroy(overlayMaterial);
        }

        private void Apply()
        {
            if (overlay == null) return;

            float b = Brightness;
            bool neutral = Mathf.Approximately(b, DefaultBrightness);
            overlay.enabled = !neutral;
            if (neutral) return;

            if (usesShader)
            {
                if (b < 1f)
                {
                    // sonuç = ekran * b
                    overlayMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.DstColor);
                    overlayMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                    overlayMaterial.SetFloat("_Factor", b);
                }
                else
                {
                    // sonuç = ekran * (1 + (b - 1)) = ekran * b
                    overlayMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.DstColor);
                    overlayMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                    overlayMaterial.SetFloat("_Factor", b - 1f);
                }
                overlay.SetMaterialDirty();
            }
            else
            {
                // Shader yoksa yedek yöntem: siyah / beyaz yarı saydam katman
                overlay.color = b < 1f
                    ? new Color(0f, 0f, 0f, 1f - b)
                    : new Color(1f, 1f, 1f, (b - 1f) * 0.3f);
            }
        }
    }
}
