using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Combat;
using RTS.Core;
using UnityEngine;

namespace RTS.Buildings
{
    /// <summary>
    /// 1x1 duvar parçası (BuildingType.Wall).
    ///  - Malzeme kademesi: Medieval Wood → Stone → Brick, Sci-Fi Cement → Iron → Obsidian (WallRules).
    ///  - Yükseltme Blacksmith / Tech Lab'da araştırılır (UpgradeLine.Wall). Araştırma bitince sahibin TÜM duvarları
    ///    otomatik olarak yeni malzemeye geçer: azami can artar (alınan hasar korunur) ve görünüş değişir.
    ///    Yeni kurulan duvarlar güncel kademede başlar. Maliyet kademeden bağımsızdır.
    ///  - Yan yana duvarlar tek parça gibi birleşir: komşusu olmayan kenarlarda kontur, altta ise ön yüz gölgesi çizilir.
    ///
    /// Ağ modeli: Araştırma yereldir (ResearchManager), bu yüzden kademeyi duvarın sahibi belirler ve kademe + yeni can
    /// Building'in PhotonView'ı üzerinden tüm client'lara RPC ile yayılır.
    /// Görsel parçalar (dolgu, kenarlar, ön yüz) ve kademe sprite'ları prefab'da hazır bulunur; çalışma zamanında obje oluşturulmaz.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Building))]
    public class Wall : MonoBehaviourPun
    {
        [Header("Prefab'daki Hazır Görsel Parçalar (bileşik görselin altında)")]
        [SerializeField] private SpriteRenderer fill;
        [SerializeField] private SpriteRenderer edgeTop;
        [SerializeField] private SpriteRenderer edgeLeft;
        [SerializeField] private SpriteRenderer edgeRight;
        [SerializeField] private SpriteRenderer edgeBottom;
        [Tooltip("Altında duvar olmayan parçada görünen ön yüz (yükseklik hissi veren koyu şerit).")]
        [SerializeField] private SpriteRenderer frontFace;

        [Header("Malzeme Kademeleri (indeks = kademe, 0 = başlangıç)")]
        [SerializeField] private Sprite[] medievalTierSprites = new Sprite[WallRules.TierCount];
        [SerializeField] private Sprite[] sciFiTierSprites = new Sprite[WallRules.TierCount];
        [SerializeField] private Color[] medievalOutlineColors = new Color[WallRules.TierCount];
        [SerializeField] private Color[] medievalFaceColors = new Color[WallRules.TierCount];
        [SerializeField] private Color[] sciFiOutlineColors = new Color[WallRules.TierCount];
        [SerializeField] private Color[] sciFiFaceColors = new Color[WallRules.TierCount];

        private const float ResearchCheckInterval = 0.5f;

        private static readonly Dictionary<Vector2Int, Wall> wallsByCell = new Dictionary<Vector2Int, Wall>();

        /// <summary>Bir duvarın malzeme kademesi değiştiğinde (tüm client'larda) tetiklenir.</summary>
        public static event Action<Wall> OnWallTierChanged;

        private Building building;
        private int tier;
        private bool tierSynced;
        private float researchCheckTimer;
        private bool registered;
        private Vector2Int registeredCell;

        public Building Building => building;
        public int Tier => tier;
        public int OwnerId => building != null ? building.OwnerId : -1;
        public bool IsMine => building != null && building.IsMine;
        public string MaterialName => WallRules.GetMaterialName(GameModeController.CurrentModeType, tier);

        private bool IsNetworked => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.ViewID != 0;

        private void Awake()
        {
            building = GetComponent<Building>();
            ApplyTierVisual(refreshBuilding: false);
        }

        private void Start()
        {
            Register();

            if (building != null && building.HasAuthority)
            {
                // Yükseltmeden sonra kurulan duvar güncel kademede başlar (Sci-Fi'da kademe 0'ın canı da farklıdır)
                SyncTierFromResearch();
            }
        }

        private void OnDestroy()
        {
            Unregister();
        }

        private void Update()
        {
            // Bina konumu ağdan sonradan gelirse kayıt güncellenir
            if (building != null && (!registered || registeredCell != building.BottomLeftCell))
            {
                Unregister();
                Register();
            }

            if (building == null || !building.HasAuthority) return;

            researchCheckTimer -= Time.deltaTime;
            if (researchCheckTimer <= 0f)
            {
                researchCheckTimer = ResearchCheckInterval;
                SyncTierFromResearch();
            }
        }

        // =====================================================================
        // Kademe (yalnızca sahibin client'ı belirler)
        // =====================================================================

        /// <summary>Sahibin araştırdığı duvar kademesi duvardakinden farklıysa duvarı (can + görünüş) günceller.</summary>
        private void SyncTierFromResearch()
        {
            if (building == null || !building.IsAlive) return;

            int level = ResearchManager.Instance != null
                ? WallRules.ClampLevel(ResearchManager.Instance.GetUpgradeLevel(OwnerId, UpgradeLine.Wall))
                : 0;

            int oldMax = building.MaxHealth;
            int newMax = WallRules.GetMaxHealth(GameModeController.CurrentModeType, level);
            if (tierSynced && level == tier && newMax == oldMax) return;

            tierSynced = true;
            int newHealth = WallRules.ComputeUpgradedHealth(building.CurrentHealth, oldMax, newMax, building.IsConstructed);

            if (IsNetworked && photonView.IsMine)
            {
                // RpcTarget.All: sahibin client'ında da hemen çalışır
                photonView.RPC(nameof(RPC_SetWallTier), RpcTarget.All, (byte)level, newMax, newHealth);
            }
            else
            {
                RPC_SetWallTier((byte)level, newMax, newHealth);
            }
        }

        /// <summary>
        /// [PunRPC] Duvarın sahibi tarafından tetiklenir ve TÜM client'larda çalışır: malzeme kademesini, azami canı ve canı uygular.
        /// </summary>
        [PunRPC]
        private void RPC_SetWallTier(byte level, int maxHealth, int health)
        {
            int newTier = WallRules.ClampLevel(level);
            bool changed = newTier != tier;
            tier = newTier;

            if (building != null)
            {
                building.ApplyMaxHealthOverride(maxHealth, health);
            }

            ApplyTierVisual(refreshBuilding: true);
            if (changed)
            {
                OnWallTierChanged?.Invoke(this);
            }
        }

        // =====================================================================
        // Görsel
        // =====================================================================

        /// <summary>Verilen mod ve kademenin duvar sprite'ı (yerleştirme önizlemesi için de kullanılır).</summary>
        public Sprite GetTierSprite(GameMode mode, int level)
        {
            Sprite[] sprites = mode == GameMode.SciFi ? sciFiTierSprites : medievalTierSprites;
            if (sprites == null || sprites.Length == 0) return null;
            return sprites[Mathf.Clamp(level, 0, sprites.Length - 1)];
        }

        private static Color GetColor(Color[] table, int level, Color fallback)
        {
            if (table == null || table.Length == 0) return fallback;
            Color c = table[Mathf.Clamp(level, 0, table.Length - 1)];
            c.a = 1f;
            return c;
        }

        private void ApplyTierVisual(bool refreshBuilding)
        {
            GameMode mode = GameModeController.CurrentModeType;
            bool sciFi = mode == GameMode.SciFi;

            Sprite sprite = GetTierSprite(mode, tier);
            if (fill != null)
            {
                if (sprite != null)
                {
                    fill.sprite = sprite;
                    Vector2 size = sprite.bounds.size;
                    fill.transform.localScale = new Vector3(
                        WallRules.Footprint.x / Mathf.Max(0.01f, size.x),
                        WallRules.Footprint.y / Mathf.Max(0.01f, size.y),
                        1f);
                }
                fill.color = Color.white;
            }

            Color outline = GetColor(sciFi ? sciFiOutlineColors : medievalOutlineColors, tier, new Color(0.35f, 0.36f, 0.36f, 1f));
            Color face = GetColor(sciFi ? sciFiFaceColors : medievalFaceColors, tier, new Color(0.5f, 0.52f, 0.52f, 1f));
            if (edgeTop != null) edgeTop.color = outline;
            if (edgeLeft != null) edgeLeft.color = outline;
            if (edgeRight != null) edgeRight.color = outline;
            if (edgeBottom != null) edgeBottom.color = outline;
            if (frontFace != null) frontFace.color = face;

            // Building bileşik görselin renklerini (inşa saydamlığı için) önbellekte tutar; yeniden okunsun
            if (refreshBuilding && building != null)
            {
                building.RefreshCompositeVisual();
            }
        }

        // =====================================================================
        // Komşu duvarlarla birleşme
        // =====================================================================

        private void Register()
        {
            if (building == null) return;

            registeredCell = building.BottomLeftCell;
            registered = true;
            wallsByCell[registeredCell] = this;
            RefreshNeighborhood(registeredCell);
        }

        private void Unregister()
        {
            if (!registered) return;
            registered = false;

            if (wallsByCell.TryGetValue(registeredCell, out Wall existing) && existing == this)
            {
                wallsByCell.Remove(registeredCell);
            }
            RefreshNeighborhood(registeredCell);
        }

        private static readonly Vector2Int[] NeighborOffsets =
        {
            Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right
        };

        private static void RefreshNeighborhood(Vector2Int cell)
        {
            if (wallsByCell.TryGetValue(cell, out Wall self) && self != null) self.UpdateEdges();
            for (int i = 0; i < NeighborOffsets.Length; i++)
            {
                if (wallsByCell.TryGetValue(cell + NeighborOffsets[i], out Wall n) && n != null) n.UpdateEdges();
            }
        }

        private bool HasConnectedNeighbor(Vector2Int offset)
        {
            return wallsByCell.TryGetValue(registeredCell + offset, out Wall n) && n != null && n != this && n.OwnerId == OwnerId;
        }

        /// <summary>Komşusu olmayan kenarlarda kontur, altında duvar yoksa ön yüz gösterilir (yan yana duvarlar tek parça görünür).</summary>
        private void UpdateEdges()
        {
            if (!registered) return;

            bool up = HasConnectedNeighbor(Vector2Int.up);
            bool down = HasConnectedNeighbor(Vector2Int.down);
            bool left = HasConnectedNeighbor(Vector2Int.left);
            bool right = HasConnectedNeighbor(Vector2Int.right);

            SetActive(edgeTop, !up);
            SetActive(edgeLeft, !left);
            SetActive(edgeRight, !right);
            SetActive(edgeBottom, !down);
            SetActive(frontFace, !down);
        }

        private static void SetActive(SpriteRenderer sr, bool active)
        {
            if (sr != null && sr.gameObject.activeSelf != active) sr.gameObject.SetActive(active);
        }

        /// <summary>Editör kurulum aracı (RTSWallSetupTools) prefab'ı oluştururken referansları ve kademe tablolarını bağlar.</summary>
        public void SetupPrefabReferences(
            SpriteRenderer fillRenderer,
            SpriteRenderer top,
            SpriteRenderer left,
            SpriteRenderer right,
            SpriteRenderer bottom,
            SpriteRenderer face,
            Sprite[] medievalSprites,
            Sprite[] sciFiSprites,
            Color[] medievalOutlines,
            Color[] medievalFaces,
            Color[] sciFiOutlines,
            Color[] sciFiFaces)
        {
            fill = fillRenderer;
            edgeTop = top;
            edgeLeft = left;
            edgeRight = right;
            edgeBottom = bottom;
            frontFace = face;
            medievalTierSprites = medievalSprites;
            sciFiTierSprites = sciFiSprites;
            medievalOutlineColors = medievalOutlines;
            medievalFaceColors = medievalFaces;
            sciFiOutlineColors = sciFiOutlines;
            sciFiFaceColors = sciFiFaces;
        }

        public static Wall FromBuilding(Building b)
        {
            return b != null ? b.GetComponent<Wall>() : null;
        }
    }
}
