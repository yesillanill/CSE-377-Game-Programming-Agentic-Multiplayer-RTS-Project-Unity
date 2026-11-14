using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Tarım (tarla / buğday) ve hava durumu (yağmur) görsellerinin referanslarını tutan ScriptableObject.
    /// Assets/Art/Farm ve Assets/The Asset Wizard klasörleri Resources altında olmadığından,
    /// bu asset Resources/Environment klasöründe durur ve sprite / prefab'lara doğrudan referans verir
    /// (böylece build'e de dahil olurlar). Her iki oyun modu da aynı görselleri kullanır.
    /// </summary>
    [CreateAssetMenu(fileName = "EnvironmentVisualConfig", menuName = "RTS/Environment Visual Config")]
    public class EnvironmentVisualConfig : ScriptableObject
    {
        public const string ResourcesPath = "Environment/EnvironmentVisualConfig";

        [Header("Tarla Zemini - Tekil")]
        [Tooltip("Komşusu olmayan tek tarla hücresi (tile_0051).")]
        public Sprite soilSingle;

        [Header("Tarla Zemini - Yatay Şerit")]
        [Tooltip("Yatay şeridin sol ucu (tile_0048).")]
        public Sprite soilHorizontalLeft;
        [Tooltip("Yatay şeridin ortası (tile_0049).")]
        public Sprite soilHorizontalMiddle;
        [Tooltip("Yatay şeridin sağ ucu (tile_0050).")]
        public Sprite soilHorizontalRight;

        [Header("Tarla Zemini - Dikey Şerit")]
        [Tooltip("Dikey şeridin üst ucu (tile_0013).")]
        public Sprite soilVerticalTop;
        [Tooltip("Dikey şeridin ortası (tile_0025).")]
        public Sprite soilVerticalMiddle;
        [Tooltip("Dikey şeridin alt ucu (tile_0037).")]
        public Sprite soilVerticalBottom;

        [Header("Buğday Büyüme Aşamaları")]
        [Tooltip("Ekimden olgunlaşmaya sırayla büyüme görselleri. Son eleman olgun (hasat edilebilir) buğdaydır.")]
        public Sprite[] wheatGrowthStages = new Sprite[0];

        [Header("Yağmur (Rain Weather FX)")]
        [Tooltip("Arka / orta / ön yağmur katmanlarını içeren prefab (RainLayers.prefab).")]
        public GameObject rainLayersPrefab;
        [Tooltip("Yağmur sırasında ekranda rastgele beliren su sıçraması prefab'ları (Splash_1 / Splash_2).")]
        public GameObject[] rainSplashPrefabs = new GameObject[0];

        private static EnvironmentVisualConfig cached;
        private static bool warnedMissing;

        /// <summary>Resources klasöründeki konfigürasyonu yükler (bulunamazsa null; bir kez uyarı yazılır).</summary>
        public static EnvironmentVisualConfig Load()
        {
            if (cached != null) return cached;

            cached = UnityEngine.Resources.Load<EnvironmentVisualConfig>(ResourcesPath);
            if (cached == null && !warnedMissing)
            {
                warnedMissing = true;
                Debug.LogWarning($"[EnvironmentVisualConfig] Resources/{ResourcesPath} bulunamadı; tarla ve yağmur görselleri yedek görünümle çizilecek.");
            }
            return cached;
        }
    }
}
