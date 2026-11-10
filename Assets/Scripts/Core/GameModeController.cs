using System;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace RTS.Core
{
    [DefaultExecutionOrder(-200)]
    public class GameModeController : MonoBehaviour
    {
        public static GameModeController Instance { get; private set; }

        [Header("Offline / Direct Scene Test Settings")]
        [Tooltip("Used when starting the Game scene directly in Unity Editor outside a Photon room.")]
        [SerializeField] private GameMode offlineFallbackMode = GameMode.Medieval;

        [Header("Tilemap References (Auto-Resolved if Empty)")]
        [SerializeField] private Tilemap groundTilemap;
        [SerializeField] private Tilemap obstaclesTilemap;

        [Header("Runtime State (Read-Only in Match)")]
        [SerializeField] private GameMode activeModeType = GameMode.Medieval;
        [SerializeField] private GameModeData activeModeData;
        [SerializeField] private ThemeData activeTheme;

        private bool isInitialized;
        private bool isModeLocked;

        public GameMode ActiveModeType
        {
            get
            {
                EnsureInitialized();
                return activeModeType;
            }
        }

        public GameModeData ActiveMode
        {
            get
            {
                EnsureInitialized();
                return activeModeData;
            }
        }

        public ThemeData ActiveTheme
        {
            get
            {
                EnsureInitialized();
                return activeTheme;
            }
        }

        public static GameMode CurrentModeType =>
            Instance != null ? Instance.ActiveModeType : ResolveCurrentModeFromNetwork(GameMode.Medieval);

        public static GameModeData CurrentModeData =>
            Instance != null ? Instance.ActiveMode : GameModeRegistry.Get(CurrentModeType);

        public static ThemeData CurrentTheme
        {
            get
            {
                if (Instance != null && Instance.ActiveTheme != null)
                {
                    return Instance.ActiveTheme;
                }
                GameModeData modeData = CurrentModeData;
                return modeData != null ? modeData.theme : null;
            }
        }

        public event Action<GameModeData, ThemeData> OnModeInitialized;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            EnsureInitialized();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void EnsureInitialized()
        {
            if (isInitialized && isModeLocked && activeModeData != null)
            {
                return;
            }

            GameMode resolvedMode = ResolveCurrentModeFromNetwork(offlineFallbackMode);
            InitializeWithMode(resolvedMode, lockMode: true);
        }

        public void InitializeWithMode(GameMode mode, bool lockMode = true)
        {
            if (isModeLocked && isInitialized)
            {
                return;
            }

            activeModeType = mode;
            activeModeData = GameModeRegistry.Get(mode);
            activeTheme = activeModeData != null ? activeModeData.theme : GameModeData.CreateDefaultTheme(mode);

            isInitialized = true;
            isModeLocked = lockMode;

            ApplyMapThemeIfNeeded();
            OnModeInitialized?.Invoke(activeModeData, activeTheme);
        }

        /// <summary>
        /// Used by EditMode tests or pre-match setup to force a mode before locking.
        /// </summary>
        public void ForceModeForTesting(GameMode mode, bool lockAfterSet = false)
        {
            isModeLocked = false;
            isInitialized = false;
            InitializeWithMode(mode, lockMode: lockAfterSet);
        }

        public static GameMode ResolveCurrentModeFromNetwork(GameMode offlineDefault)
        {
            if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null && PhotonNetwork.CurrentRoom.CustomProperties != null)
            {
                return GameModeRegistry.GetModeFromRoomProperties(PhotonNetwork.CurrentRoom.CustomProperties, GameMode.Medieval);
            }
            return offlineDefault;
        }

        public void ApplyMapThemeIfNeeded()
        {
            if (activeModeType != GameMode.SciFi || activeTheme == null)
            {
                return;
            }

            ResolveTilemapsIfNeeded();

            if (groundTilemap != null)
            {
                ApplyTileMappingsToTilemap(groundTilemap, activeTheme, isObstacleLayer: false);
            }

            if (obstaclesTilemap != null)
            {
                ApplyTileMappingsToTilemap(obstaclesTilemap, activeTheme, isObstacleLayer: true);
            }
        }

        private void ResolveTilemapsIfNeeded()
        {
            if (groundTilemap != null && obstaclesTilemap != null)
            {
                return;
            }

            Tilemap[] tilemaps = FindObjectsByType<Tilemap>(FindObjectsInactive.Include);
            for (int i = 0; i < tilemaps.Length; i++)
            {
                Tilemap tm = tilemaps[i];
                if (tm == null) continue;
                if (groundTilemap == null && string.Equals(tm.gameObject.name, "Ground", StringComparison.OrdinalIgnoreCase))
                {
                    groundTilemap = tm;
                }
                else if (obstaclesTilemap == null && string.Equals(tm.gameObject.name, "Obstacles", StringComparison.OrdinalIgnoreCase))
                {
                    obstaclesTilemap = tm;
                }
            }
        }

        /// <summary>
        /// Replaces tiles in the given Tilemap using GetTilesBlock / SetTilesBlock according to ThemeData.tileMappings.
        /// Unmapped tiles or mappings with a null replacement are left untouched.
        /// Obstacle tiles (isObstacleLayer == true) are NEVER set to null so GridManager.IsWalkable stays identical.
        /// </summary>
        public static int ApplyTileMappingsToTilemap(Tilemap tilemap, ThemeData theme, bool isObstacleLayer)
        {
            if (tilemap == null || theme == null || theme.tileMappings == null || theme.tileMappings.Count == 0)
            {
                return 0;
            }

            BoundsInt bounds = tilemap.cellBounds;
            if (bounds.size.x <= 0 || bounds.size.y <= 0 || bounds.size.z <= 0)
            {
                return 0;
            }

            TileBase[] block = tilemap.GetTilesBlock(bounds);
            if (block == null || block.Length == 0)
            {
                return 0;
            }

            int replacedCount = 0;
            for (int i = 0; i < block.Length; i++)
            {
                TileBase current = block[i];
                if (current == null)
                {
                    continue;
                }

                if (theme.TryGetMappedTile(current, out TileBase mappedTile) && mappedTile != null)
                {
                    block[i] = mappedTile;
                    replacedCount++;
                }
                else if (isObstacleLayer && block[i] == null)
                {
                    // Safety invariant: obstacle tiles must never become null.
                    block[i] = current;
                }
            }

            if (replacedCount > 0)
            {
                tilemap.SetTilesBlock(bounds, block);
                tilemap.RefreshAllTiles();
            }

            return replacedCount;
        }
    }
}
