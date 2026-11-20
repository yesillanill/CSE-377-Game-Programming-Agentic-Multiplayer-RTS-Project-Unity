using System;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Oyunun genel parlaklığını ayarlar. Tüm sahnelerin (UI dahil) üstünde duran, raycast almayan
    /// tam ekran bir katman, arkadaki görüntüyü parlaklık katsayısıyla çarpar.
    /// Değer PlayerPrefs'e kaydedilir ve sahneler arasında korunur.
    /// MainMenu ve Game sahnelerinin kökünde "[ScreenBrightness]" (Canvas + "BrightnessOverlay" Image) hazır bulunur
    /// (sahne dosyalarına kayıtlı); ilk kopya DontDestroyOnLoad olur. Sahnede yoksa yedek olarak çalışma zamanında oluşur.
    /// </summary>
    public class ScreenBrightness : MonoBehaviour
    {
        public const string BrightnessPrefKey = "RTS_Brightness";
        public const float MinBrightness = 0.5f;
        public const float MaxBrightness = 1.5f;
        public const float DefaultBrightness = 1f;

        private const string ShaderResourcePath = "Shaders/BrightnessOverlay";
        public const int OverlaySortingOrder = 32760;
        public const string SceneObjectName = "[ScreenBrightness]";
        public const string OverlayObjectName = "BrightnessOverlay";

        private static ScreenBrightness instance;

        /// <summary>Geçerli parlaklık katsayısı (1 = varsayılan).</summary>
        public static float Brightness { get; private set; } = DefaultBrightness;

        public static event Action BrightnessChanged;

        [SerializeField] private Image overlay;
        private Material overlayMaterial;
        private bool usesShader;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadPrefsOnStartup()
        {
            Brightness = Mathf.Clamp(PlayerPrefs.GetFloat(BrightnessPrefKey, DefaultBrightness), MinBrightness, MaxBrightness);
        }

        /// <summary>Yedek: ilk sahnede hazır "[ScreenBrightness]" yoksa çalışma zamanında oluşturur.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureInstanceFallback()
        {
            if (instance != null) return;
            new GameObject(SceneObjectName).AddComponent<ScreenBrightness>();
        }

        /// <summary>
        /// Tam ekran katmanın hiyerarşisini (Canvas + BrightnessOverlay Image) garanti eder; mevcutsa yeniden kullanır.
        /// Editör kurulum aracı sahneye yazmak için de çağırır.
        /// </summary>
        public void EnsureHierarchy()
        {
            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = OverlaySortingOrder;
            canvas.overrideSorting = true;

            if (overlay == null)
            {
                Transform existing = transform.Find(OverlayObjectName);
                if (existing != null) overlay = existing.GetComponent<Image>();
            }
            if (overlay == null)
            {
                GameObject overlayGo = new GameObject(OverlayObjectName, typeof(RectTransform));
                overlayGo.layer = gameObject.layer;
                overlayGo.transform.SetParent(transform, false);
                overlay = overlayGo.AddComponent<Image>();
            }

            RectTransform rt = overlay.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            overlay.raycastTarget = false;
            overlay.color = Color.white;
            overlay.enabled = false; // nötr parlaklıkta kapalı; Apply() açar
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
            if (transform.parent != null) transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);

            EnsureHierarchy();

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
