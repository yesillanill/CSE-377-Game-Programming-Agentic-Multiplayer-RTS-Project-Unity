using System;
using RTS.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RTS.Audio
{
    /// <summary>
    /// Sahneler arası yaşayan arka plan müziği yöneticisi.
    /// MainMenu (ana menü / lobi / oda) sahnesinde UI müziğini, Game sahnesinde ise odanın seçili
    /// moduna göre Medieval veya Sci-Fi müziğini çalar; parçalar arasında yumuşak geçiş (crossfade) yapar.
    /// Ses seviyesi ve açık/kapalı durumu PlayerPrefs'e kaydedilir.
    /// MainMenu ve Game sahnelerinin kökünde "[MusicManager]" objesi (iki AudioSource + yedek AudioListener ile) hazır
    /// bulunur (sahne dosyalarına kayıtlı). İlk yüklenen kopya
    /// DontDestroyOnLoad olur, sonraki sahnelerdeki kopyalar kendini siler. Sahnede yoksa yedek olarak çalışma zamanında oluşur.
    /// </summary>
    public class MusicManager : MonoBehaviour
    {
        public const string VolumePrefKey = "RTS_MusicVolume";
        public const string EnabledPrefKey = "RTS_MusicEnabled";

        /// <summary>Ayarlar ekranındaki kaydırıcının varsayılan değeri (0..1).</summary>
        public const float DefaultVolume = 0.5f;

        /// <summary>
        /// Kaydırıcı %100'deyken AudioSource'a verilen en yüksek ses seviyesi.
        /// Müziğin rahatsız edici derecede yüksek olmaması için 1'in altında tutulur.
        /// </summary>
        public const float MaxOutputVolume = 0.4f;

        private const float FadeDuration = 1.25f;
        private const string MainMenuSceneName = "MainMenu";

#if UNITY_EDITOR
        // Resources/Audio/MusicLibrary.asset bulunamazsa editörde doğrudan bu yollardan yüklenir.
        private const string EditorMenuClipPath = "Assets/Sounds/UI/the_mountain-retro-game-593063.mp3";
        private const string EditorMedievalClipPath = "Assets/Sounds/Medieval Mode/tunetank-medieval-background-348171.mp3";
        private const string EditorSciFiClipPath = "Assets/Sounds/Scifi Mode/denis-pavlov-music-magical-technology-sci-fi-science-futuristic-game-music-300607.mp3";
#endif

        public static MusicManager Instance { get; private set; }

        /// <summary>Kullanıcının seçtiği ses seviyesi (0..1, kaydırıcı değeri).</summary>
        public static float Volume { get; private set; } = DefaultVolume;

        /// <summary>Müzik tamamen açık mı / kapalı mı.</summary>
        public static bool MusicEnabled { get; private set; } = true;

        /// <summary>Ses seviyesi veya açık/kapalı durumu değiştiğinde tetiklenir (Settings UI senkronu için).</summary>
        public static event Action SettingsChanged;

        public MusicTrack CurrentTrack { get; private set; } = MusicTrack.Menu;

        public const string SceneObjectName = "[MusicManager]";

        [Tooltip("Çapraz geçiş için iki kaynak (sahnede hazır; boşsa çalışma zamanında eklenir).")]
        [SerializeField] private AudioSource[] sources = new AudioSource[2];
        [Tooltip("Boşsa Resources/" + MusicLibrary.ResourcesPath + " yüklenir.")]
        [SerializeField] private MusicLibrary library;
        [Tooltip("Sahnede başka AudioListener yoksa açılan yedek listener (varsayılan kapalı).")]
        [SerializeField] private AudioListener fallbackListener;

        private readonly float[] weights = new float[2];
        private int activeIndex;

        private static float OutputVolume => MusicEnabled ? Mathf.Clamp01(Volume) * MaxOutputVolume : 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadPrefsOnStartup()
        {
            LoadPrefs();
        }

        /// <summary>Yedek: ilk sahnede hazır "[MusicManager]" yoksa (ör. test sahnesi) çalışma zamanında oluşturur.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureInstanceFallback()
        {
            if (Instance != null) return;
            new GameObject(SceneObjectName).AddComponent<MusicManager>();
        }

        /// <summary>Kaynak dizisinin geçerli olduğunu garanti eder (sahnede eksikse yedek olarak ekler).</summary>
        public void EnsureAudioSources()
        {
            if (sources == null || sources.Length != 2) sources = new AudioSource[2];
            AudioSource[] existing = GetComponents<AudioSource>();
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] == null)
                {
                    sources[i] = i < existing.Length ? existing[i] : gameObject.AddComponent<AudioSource>();
                }
                AudioSource src = sources[i];
                src.playOnAwake = false;
                src.loop = true;
                src.spatialBlend = 0f;      // 2D: kameranın konumundan bağımsız
                src.priority = 0;           // Müzik diğer seslerce susturulmasın
                src.ignoreListenerPause = true;
                src.volume = 0f;
            }

            if (fallbackListener == null) fallbackListener = GetComponent<AudioListener>();
            if (fallbackListener == null) fallbackListener = gameObject.AddComponent<AudioListener>();
            fallbackListener.enabled = false;
        }


        private static void LoadPrefs()
        {
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumePrefKey, DefaultVolume));
            MusicEnabled = PlayerPrefs.GetInt(EnabledPrefKey, 1) == 1;
        }

        // =====================================================================
        // Ayarlar API'si (SettingsMenuController kullanır)
        // =====================================================================
        public static void SetVolume(float normalized)
        {
            normalized = Mathf.Clamp01(normalized);
            if (Mathf.Approximately(normalized, Volume)) return;

            Volume = normalized;
            PlayerPrefs.SetFloat(VolumePrefKey, Volume);
            PlayerPrefs.Save();
            SettingsChanged?.Invoke();
        }

        public static void SetMusicEnabled(bool enabled)
        {
            if (enabled == MusicEnabled) return;

            MusicEnabled = enabled;
            PlayerPrefs.SetInt(EnabledPrefKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            SettingsChanged?.Invoke();
        }

        // =====================================================================
        // Yaşam döngüsü
        // =====================================================================
        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (transform.parent != null) transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);

            EnsureAudioSources();
            if (library == null) library = UnityEngine.Resources.Load<MusicLibrary>(MusicLibrary.ResourcesPath);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void Start()
        {
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive) return;

            EnsureAudioListener();
            Play(ResolveTrackForScene(scene));
        }

        private void Update()
        {
            float step = FadeDuration > 0f ? Time.unscaledDeltaTime / FadeDuration : 1f;
            float output = OutputVolume;

            for (int i = 0; i < sources.Length; i++)
            {
                AudioSource src = sources[i];
                if (src == null) continue;

                float target = i == activeIndex ? 1f : 0f;
                weights[i] = Mathf.MoveTowards(weights[i], target, step);
                src.volume = weights[i] * output;

                if (i != activeIndex && weights[i] <= 0f && src.isPlaying)
                {
                    src.Stop();
                    src.clip = null;
                }
            }
        }

        // =====================================================================
        // Parça seçimi
        // =====================================================================
        private static MusicTrack ResolveTrackForScene(Scene scene)
        {
            bool isGameScene = GameModeController.Instance != null
                || (!string.IsNullOrEmpty(scene.name) && scene.name != MainMenuSceneName);

            if (!isGameScene)
            {
                return MusicTrack.Menu;
            }

            return GameModeController.CurrentModeType == GameMode.SciFi ? MusicTrack.SciFi : MusicTrack.Medieval;
        }

        /// <summary>
        /// İlgili parçayı yumuşak geçişle başlatır. Aynı parça zaten çalıyorsa (ör. maç yeniden başlatıldığında)
        /// baştan başlatmaz.
        /// </summary>
        public void Play(MusicTrack track)
        {
            AudioClip clip = GetClip(track);
            CurrentTrack = track;

            AudioSource active = sources[activeIndex];
            if (clip != null && active.clip == clip && active.isPlaying)
            {
                return;
            }

            if (clip == null)
            {
                Debug.LogWarning("[MusicManager] '" + track + "' parçası için müzik dosyası bulunamadı.");
                // Mevcut parçayı söndür; yeni aktif kaynak sessiz kalır
                activeIndex = 1 - activeIndex;
                sources[activeIndex].Stop();
                sources[activeIndex].clip = null;
                weights[activeIndex] = 0f;
                return;
            }

            activeIndex = 1 - activeIndex;
            AudioSource next = sources[activeIndex];
            next.clip = clip;
            next.time = 0f;
            next.volume = 0f;
            weights[activeIndex] = 0f;
            next.Play();
        }

        private AudioClip GetClip(MusicTrack track)
        {
            AudioClip clip = library != null ? library.Get(track) : null;

#if UNITY_EDITOR
            if (clip == null)
            {
                string path = track == MusicTrack.Medieval ? EditorMedievalClipPath
                    : track == MusicTrack.SciFi ? EditorSciFiClipPath
                    : EditorMenuClipPath;
                clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            }
#endif
            return clip;
        }

        /// <summary>
        /// Sahnede hiç AudioListener yoksa müziğin duyulabilmesi için yedek bir listener açar;
        /// sahnede (kamerada) zaten varsa yedeği kapatır (birden fazla listener uyarısını önler).
        /// </summary>
        private void EnsureAudioListener()
        {
            if (fallbackListener == null) EnsureAudioSources();

            AudioListener[] listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            bool hasOther = false;
            for (int i = 0; i < listeners.Length; i++)
            {
                if (listeners[i] != fallbackListener && listeners[i].enabled)
                {
                    hasOther = true;
                    break;
                }
            }

            fallbackListener.enabled = !hasOther;
        }
    }
}
