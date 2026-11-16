#if UNITY_EDITOR
using RTS.AI;
using RTS.Bot;
using RTS.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RTS.EditorTools
{
    /// <summary>
    /// VsAI (AI'a Karşı Oyna) kurulumunu sahnelere kalıcı olarak yazar. İdempotent: tekrar çalıştırmak çift obje üretmez.
    ///  - MainMenu: LobbyPanel'in üstünde TEK SATIR "PLAY VS AI" alanı (başlık + mod + Create Room; Horizontal Layout Group;
    ///    eski çerçeve / arka plan / açıklama / durum objeleri silinir; boşalan alan Open Rooms listesine verilir),
    ///    LobbyManager'ın VsAI referansları ve sahne kökünde "AI_ServiceLauncher" (AiServiceLauncher, DontDestroyOnLoad).
    ///  - Game: sahne kökünde "VsAI_Systems" (BotController). HUD'da bot durumu göstergesi YOKTUR; eski sürümlerin
    ///    "BotStatusBadge" objesi varsa silinir (basit mod yalnızca bot karar logunda ve Console'da görünür).
    /// Görünüm UI tema hattıyla birlikte üretildiği için (sprite'lar asset olarak yazılır) menü komutu tema aracını çalıştırır;
    /// tema aracı da her çalıştığında bu adımları tekrarlar.
    /// </summary>
    public static class RTSVsAiSetupTools
    {
        public const string LauncherObjectName = "AI_ServiceLauncher";
        public const string BotSystemsObjectName = "VsAI_Systems";

        [MenuItem("Tools/RTS/Setup Vs AI Lobby UI", priority = 64)]
        public static void SetupVsAiLobbyUi()
        {
            RTSUIThemeTools.ApplyThemeToScenesAndPrefabs();
        }

        /// <summary>MainMenu canvas'ı stillendirildikten sonra çağrılır (RTSUIThemeTools).</summary>
        public static void WireMainMenuScene(Transform canvasRoot)
        {
            if (canvasRoot == null) return;
            Scene scene = canvasRoot.gameObject.scene;

            // 1) Kalıcı AI servis başlatıcısı (ilk açılışta MainMenu'de oluşur)
            GameObject launcherGo = FindRoot(scene, LauncherObjectName) ?? CreateRoot(scene, LauncherObjectName);
            UIStyler.GetOrAdd<AiServiceLauncher>(launcherGo);

            // 2) LobbyManager → VsAI alanı referansları
            LobbyManager lobby = Object.FindAnyObjectByType<LobbyManager>(FindObjectsInactive.Include);
            Transform group = UIStyler.FindDeep(canvasRoot, MainMenuStyler.VsAiGroupName);
            if (lobby == null || group == null)
            {
                Debug.LogWarning("[RTSVsAiSetupTools] LobbyManager veya VsAiGroup bulunamadı; referanslar çalışma zamanında isimle bulunacak.");
                return;
            }
            SerializedObject so = new SerializedObject(lobby);
            Set(so, "vsAiModeDropdown", FindComp<TMP_Dropdown>(group, MainMenuStyler.VsAiModeDropdownName));
            Set(so, "vsAiStartButton", FindComp<Button>(group, MainMenuStyler.VsAiStartButtonName));
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[RTSVsAiSetupTools] MainMenu: VsAI alanı, LobbyManager referansları ve AI_ServiceLauncher hazır.");
        }

        /// <summary>Game HUD'ı stillendirildikten sonra çağrılır (RTSUIThemeTools).</summary>
        public static void WireGameScene(Transform hudRoot)
        {
            if (hudRoot == null) return;
            Scene scene = hudRoot.gameObject.scene;
            GameObject sys = FindRoot(scene, BotSystemsObjectName) ?? CreateRoot(scene, BotSystemsObjectName);
            UIStyler.GetOrAdd<BotController>(sys);

            Transform oldBadge = hudRoot.Find("BotStatusBadge");
            if (oldBadge != null) Object.DestroyImmediate(oldBadge.gameObject);
            Debug.Log("[RTSVsAiSetupTools] Game: VsAI_Systems (BotController) hazır.");

            // Çevrimiçi maçta internet kesintisi: geri sayım penceresi (HUD) + yöneticisi (MatchManager objesinde)
            ConnectionLostOverlay.Build(hudRoot);
            RTS.Networking.MatchManager match = Object.FindAnyObjectByType<RTS.Networking.MatchManager>(FindObjectsInactive.Include);
            if (match != null)
            {
                UIStyler.GetOrAdd<RTS.Networking.ConnectionLossHandler>(match.gameObject);
            }
            Debug.Log("[RTSVsAiSetupTools] Game: ConnectionLostOverlay ve ConnectionLossHandler hazır.");
        }

        private static GameObject FindRoot(Scene scene, string name)
        {
            foreach (GameObject g in scene.GetRootGameObjects()) if (g.name == name) return g;
            return null;
        }

        private static GameObject CreateRoot(Scene scene, string name)
        {
            GameObject go = new GameObject(name);
            SceneManager.MoveGameObjectToScene(go, scene);
            return go;
        }

        private static T FindComp<T>(Transform root, string name) where T : Component
        {
            Transform t = UIStyler.FindDeep(root, name);
            return t != null ? t.GetComponent<T>() : null;
        }

        private static void Set(SerializedObject so, string field, Object value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p != null && value != null) p.objectReferenceValue = value;
        }
    }
}
#endif
