using System.Collections.Generic;
using RTS.Core;
using UnityEngine;

namespace RTS.Weather
{
    /// <summary>
    /// Tamamen görsel yağmur efekti (oynanışa hiçbir etkisi yoktur).
    /// Yağmur rastgele bir zamanda başlar, belli bir süre sonra durur ve bu döngü maç boyunca tekrarlanır.
    /// Zamanlama maçın ortak harita seed'inden üretildiği için iki oyuncu da yağmuru (yaklaşık) aynı anda görür;
    /// ağ mesajı gerekmez.
    ///
    /// Görsel: Rain Weather FX paketindeki RainLayers prefab'ı (arka / orta / ön katman) kameranın görüş alanını
    /// kaplayacak şekilde kameraya kilitlenir, giriş ve çıkışta yumuşakça belirir / kaybolur; yağmur sırasında
    /// ekranda rastgele su sıçramaları (Splash) oluşur ve sahne hafifçe kararır.
    /// </summary>
    public class RainManager : MonoBehaviour
    {
        public static RainManager Instance { get; private set; }

        [Header("Zamanlama (saniye)")]
        [SerializeField] private Vector2 firstRainDelayRange = new Vector2(60f, 150f);
        [SerializeField] private Vector2 rainDurationRange = new Vector2(35f, 80f);
        [SerializeField] private Vector2 dryIntervalRange = new Vector2(90f, 210f);
        [SerializeField, Min(0.1f)] private float fadeSeconds = 3f;

        [Header("Görünüm")]
        [Tooltip("Yağmur sırasında ekranın üstüne binen hafif koyu tonun en yüksek opaklığı.")]
        [SerializeField, Range(0f, 0.6f)] private float maxDimAlpha = 0.18f;
        [SerializeField] private Color dimColor = new Color(0.10f, 0.13f, 0.20f, 1f);
        [Tooltip("Görünen her 100 birim² alan için saniyede oluşturulacak su sıçraması sayısı.")]
        [SerializeField, Min(0f)] private float splashDensity = 2.5f;
        [Tooltip("Sıçramaların dünya ölçeği (1 hücre = 1 birim; 0.25 ≈ yarım hücre genişliğinde sıçrama).")]
        [SerializeField] private Vector2 splashScaleRange = new Vector2(0.18f, 0.3f);
        [SerializeField, Min(1)] private int maxActiveSplashes = 40;

        // Yağmur katmanları savaş sisinin (FogOfWar, order 100) üstünde, dünya arayüzünün (UI-World) altında çizilir
        private const string RainSortingLayer = "FogOfWar";
        private const int DimSortingOrder = 110;
        private const int RainSortingOrderBase = 120;

        // Su sıçramaları zemindedir: birimlerin altında, savaş sisinin altında çizilir (gizli bölgede görünmez)
        private const string SplashSortingLayer = "Ground";
        private const int SplashSortingOrder = 20;

        // RainLayers sprite'ları 1920x1080 px / 100 PPU => 19.2 x 10.8 dünya birimi
        private const float RainReferenceWidth = 19.2f;
        private const float RainReferenceHeight = 10.8f;
        private const float SplashLifetime = 0.7f;

        private struct RendererBase
        {
            public SpriteRenderer Renderer;
            public float BaseAlpha;
        }

        [Header("Sahne Referansları (Game sahnesinde WeatherSystem altında hazır)")]
        [Tooltip("Yağmur ve sıçrama prefab'larını tutan konfigürasyon (Resources/Environment/EnvironmentVisualConfig).")]
        [SerializeField] private EnvironmentVisualConfig visuals;
        [Tooltip("Kamerayı takip eden yağmur kökü (RainWeather). Sahnede kapalı durur, yağmur başlayınca açılır.")]
        [SerializeField] private Transform rainRoot;
        [Tooltip("RainWeather altındaki RainLayers prefab örneği.")]
        [SerializeField] private GameObject rainLayersInstance;
        [Tooltip("Yağmur sırasında ekranı hafifçe karartan sprite (RainDim).")]
        [SerializeField] private SpriteRenderer dimRenderer;
        [Tooltip("Su sıçramalarının ekleneceği, dünyaya bağlı kök (RainSplashes).")]
        [SerializeField] private Transform splashRoot;

        private Camera cam;
        private bool visualsPrepared;
        private bool rootsCreatedAtRuntime;
        private readonly List<RendererBase> rainRenderers = new List<RendererBase>();
        private readonly List<GameObject> activeSplashes = new List<GameObject>();

        private System.Random rng;
        private bool matchStarted;
        private bool isRaining;
        private float nextToggleTime;
        private float intensity;      // 0..1 (yumuşak geçiş)
        private float splashAccumulator;
        private float currentScale = 1f;

        /// <summary>Şu anda yağmur yağıyor mu? (Yalnızca görsel; oyun mantığı bu değeri kullanmaz.)</summary>
        public bool IsRaining => isRaining;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;

            if (visuals == null)
            {
                visuals = EnvironmentVisualConfig.Load();
            }

            // Sahnedeki hazır objeler varsa sıralama / saydamlık ayarlarını şimdiden uygula ve yağmuru kapalı başlat
            if (rainRoot != null)
            {
                PrepareVisuals();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (!rootsCreatedAtRuntime) return; // Sahnedeki objeler sahneyle birlikte yok olur
            if (rainRoot != null) Destroy(rainRoot.gameObject);
            if (splashRoot != null) Destroy(splashRoot.gameObject);
        }

        /// <summary>
        /// GameBootstrap dünya kurulumunu bitirince çağırır. Aynı seed her client'ta aynı yağmur takvimini üretir.
        /// </summary>
        public void BeginMatch(int seed)
        {
            rng = new System.Random(seed ^ 0x52A1F00D);
            matchStarted = true;
            isRaining = false;
            intensity = 0f;
            nextToggleTime = Time.time + RandomRange(firstRainDelayRange);
            if (visuals == null) visuals = EnvironmentVisualConfig.Load();
        }

        /// <summary>Test / hata ayıklama için yağmuru hemen başlatır veya durdurur (takvim buradan devam eder).</summary>
        public void ForceRain(bool raining)
        {
            if (!matchStarted) BeginMatch(System.Environment.TickCount);
            SetRaining(raining);
        }

        private void Update()
        {
            if (!matchStarted) return;

            if (Time.time >= nextToggleTime)
            {
                SetRaining(!isRaining);
            }

            float target = isRaining ? 1f : 0f;
            intensity = Mathf.MoveTowards(intensity, target, Time.deltaTime / fadeSeconds);

            if (intensity <= 0f && !isRaining)
            {
                if (rainRoot != null && rainRoot.gameObject.activeSelf)
                {
                    rainRoot.gameObject.SetActive(false);
                    ClearSplashes();
                }
                return;
            }

            EnsureVisuals();
            if (rainRoot == null) return;
            if (!rainRoot.gameObject.activeSelf) rainRoot.gameObject.SetActive(true);

            ApplyIntensity();
            UpdateSplashes();
        }

        private void LateUpdate()
        {
            if (rainRoot == null || !rainRoot.gameObject.activeSelf) return;
            FollowCamera();
        }

        private void SetRaining(bool raining)
        {
            isRaining = raining;
            nextToggleTime = Time.time + RandomRange(raining ? rainDurationRange : dryIntervalRange);
        }

        private float RandomRange(Vector2 range)
        {
            float min = Mathf.Min(range.x, range.y);
            float max = Mathf.Max(range.x, range.y);
            double t = rng != null ? rng.NextDouble() : Random.value;
            return min + (float)t * (max - min);
        }

        // =====================================================================
        // Görseller
        // =====================================================================

        /// <summary>
        /// Görseller Game sahnesinde (WeatherSystem altında) hazırdır. Sahnede atanmamış parça varsa
        /// (ör. çalışma zamanı otomatik kurulumu) yalnızca o eksik parça yedek olarak oluşturulur.
        /// </summary>
        private void EnsureVisuals()
        {
            if (visualsPrepared) return;

            if (rainRoot == null)
            {
                rainRoot = new GameObject("RainWeather").transform;
                rainRoot.SetParent(transform, false);
                rootsCreatedAtRuntime = true;
            }

            if (splashRoot == null)
            {
                splashRoot = new GameObject("RainSplashes").transform;
                splashRoot.SetParent(transform, false);
                rootsCreatedAtRuntime = true;
            }

            if (dimRenderer == null)
            {
                GameObject dimGo = new GameObject("RainDim");
                dimGo.transform.SetParent(rainRoot, false);
                dimRenderer = dimGo.AddComponent<SpriteRenderer>();
            }

            if (rainLayersInstance == null)
            {
                GameObject prefab = visuals != null ? visuals.rainLayersPrefab : null;
                if (prefab != null)
                {
                    rainLayersInstance = Instantiate(prefab, rainRoot);
                    rainLayersInstance.name = "RainLayers";
                }
                else
                {
                    Debug.LogWarning("[RainManager] RainLayers prefab'ı bulunamadı; yalnızca hafif kararma gösterilecek.");
                }
            }

            PrepareVisuals();
        }

        /// <summary>Yağmur katmanlarını sis katmanının üstüne taşır, temel saydamlıklarını kaydeder ve kökü kapatır.</summary>
        private void PrepareVisuals()
        {
            if (visualsPrepared) return;
            visualsPrepared = true;

            if (splashRoot == null)
            {
                splashRoot = new GameObject("RainSplashes").transform;
                splashRoot.SetParent(transform, false);
                rootsCreatedAtRuntime = true;
            }

            if (dimRenderer != null)
            {
                if (dimRenderer.sprite == null) dimRenderer.sprite = RTS.Farming.FarmManager.GetFallbackSquareSprite();
                dimRenderer.sortingLayerName = RainSortingLayer;
                dimRenderer.sortingOrder = DimSortingOrder;
                dimRenderer.color = new Color(dimColor.r, dimColor.g, dimColor.b, 0f);
            }

            rainRenderers.Clear();
            if (rainLayersInstance != null)
            {
                SpriteRenderer[] srs = rainLayersInstance.GetComponentsInChildren<SpriteRenderer>(true);
                // Prefab'daki sıralama korunur (arka -> orta -> ön), hepsi sis katmanının üstüne taşınır
                for (int i = 0; i < srs.Length; i++)
                {
                    SpriteRenderer sr = srs[i];
                    int baseOrder = sr.sortingOrder;
                    sr.sortingLayerName = RainSortingLayer;
                    sr.sortingOrder = RainSortingOrderBase + i + Mathf.Clamp(baseOrder, -5, 5);
                    rainRenderers.Add(new RendererBase { Renderer = sr, BaseAlpha = sr.color.a });
                }
            }

            if (rainRoot != null) rainRoot.gameObject.SetActive(false);
        }

        private void FollowCamera()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            Vector3 cp = cam.transform.position;
            rainRoot.position = new Vector3(cp.x, cp.y, 0f);

            float viewH = cam.orthographic ? cam.orthographicSize * 2f : 10f;
            float viewW = viewH * cam.aspect;

            // Yağmur katmanları ekranın tamamını kaplasın (kenarlarda boşluk kalmasın diye %8 taşma)
            currentScale = Mathf.Max(viewW / RainReferenceWidth, viewH / RainReferenceHeight) * 1.08f;
            if (rainLayersInstance != null)
            {
                rainLayersInstance.transform.localScale = new Vector3(currentScale, currentScale, 1f);
                // Prefab içindeki katmanlar yataylamasına ~0.53 birim kaymış; merkeze hizala
                rainLayersInstance.transform.localPosition = new Vector3(-0.53f * currentScale, 0f, 0f);
            }

            if (dimRenderer != null && dimRenderer.sprite != null)
            {
                Vector2 s = dimRenderer.sprite.bounds.size;
                dimRenderer.transform.localScale = new Vector3(viewW * 1.1f / s.x, viewH * 1.1f / s.y, 1f);
            }
        }

        private void ApplyIntensity()
        {
            for (int i = 0; i < rainRenderers.Count; i++)
            {
                RendererBase rb = rainRenderers[i];
                if (rb.Renderer == null) continue;
                Color c = rb.Renderer.color;
                c.a = rb.BaseAlpha * intensity;
                rb.Renderer.color = c;
            }

            if (dimRenderer != null)
            {
                dimRenderer.color = new Color(dimColor.r, dimColor.g, dimColor.b, maxDimAlpha * intensity);
            }
        }

        private void UpdateSplashes()
        {
            for (int i = activeSplashes.Count - 1; i >= 0; i--)
            {
                if (activeSplashes[i] == null) activeSplashes.RemoveAt(i);
            }

            if (visuals == null || visuals.rainSplashPrefabs == null || visuals.rainSplashPrefabs.Length == 0) return;
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            float viewH = cam.orthographic ? cam.orthographicSize * 2f : 10f;
            float viewArea = viewH * viewH * cam.aspect;
            splashAccumulator += splashDensity * (viewArea / 100f) * intensity * Time.deltaTime;
            while (splashAccumulator >= 1f)
            {
                splashAccumulator -= 1f;
                if (activeSplashes.Count >= maxActiveSplashes) continue;
                SpawnSplash();
            }
        }

        private void SpawnSplash()
        {
            GameObject prefab = visuals.rainSplashPrefabs[Random.Range(0, visuals.rainSplashPrefabs.Length)];
            if (prefab == null) return;

            float viewH = cam.orthographic ? cam.orthographicSize * 2f : 10f;
            float viewW = viewH * cam.aspect;
            Vector3 cp = cam.transform.position;
            Vector3 pos = new Vector3(
                cp.x + Random.Range(-0.48f, 0.48f) * viewW,
                cp.y + Random.Range(-0.48f, 0.48f) * viewH,
                0f);

            // Sıçramalar zemine düşer: kameraya değil dünyaya bağlıdır ve hücre boyutuna göre ölçeklenir
            GameObject go = Instantiate(prefab, pos, Quaternion.identity, splashRoot);
            float s = Random.Range(Mathf.Min(splashScaleRange.x, splashScaleRange.y), Mathf.Max(splashScaleRange.x, splashScaleRange.y));
            go.transform.localScale = new Vector3(s, s, 1f);
            go.transform.position = pos;

            SpriteRenderer[] srs = go.GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < srs.Length; i++)
            {
                srs[i].sortingLayerName = SplashSortingLayer;
                srs[i].sortingOrder = SplashSortingOrder;
                Color c = srs[i].color;
                c.a *= intensity;
                srs[i].color = c;
            }

            activeSplashes.Add(go);
            Destroy(go, SplashLifetime);
        }

        private void ClearSplashes()
        {
            for (int i = 0; i < activeSplashes.Count; i++)
            {
                if (activeSplashes[i] != null) Destroy(activeSplashes[i]);
            }
            activeSplashes.Clear();
            splashAccumulator = 0f;
        }
    }
}
