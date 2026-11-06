using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using RTS.Resources;
using RTS.UI;
using UnityEngine;

namespace RTS.Units
{
    /// <summary>
    /// Tüm birimlerin (Worker, Spearman, Archer, Cavalry) temel sınıfı (FAZ 1, FAZ 5, FAZ 6).
    /// Sahiplik (OwnerId), can, durum (UnitState), takım rengi ve hasar RPC akışını (Kural 4) yönetir.
    /// Kural 9 gereği tüm birimlerin listesini doğrudan dışarıya açmaz; görünürlük VisibilityService üzerinden sorgulanır.
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class Unit : MonoBehaviourPun, IPunInstantiateMagicCallback, ISelectable
    {
        [Header("Birim Verisi (ScriptableObject - Kural 2)")]
        [SerializeField] private UnitData unitData;

        [Header("Alt Bileşen Referansları")]
        [SerializeField] private SpriteRenderer mainSpriteRenderer;
        [SerializeField] private SpriteRenderer teamColorMarker;
        [SerializeField] private GameObject selectionRing;
        [SerializeField] private HealthBarView healthBar;

        private int ownerId = 1;
        private int currentHealth = 40;
        private UnitState currentState = UnitState.Idle;
        private bool isSelected = false;
        private bool isVisibleInFog = true;
        private bool populationRegistered = false;
        private Collider2D unitCollider;

        // Sadece oyuncunun KENDİ birimlerine hızlı erişim için (Düşman listesi dışarıya açılmaz - Kural 9)
        private static readonly Dictionary<int, List<Unit>> ownUnitsByOwner = new Dictionary<int, List<Unit>>();

        public static event Action<Unit> OnUnitSpawned;
        public static event Action<Unit> OnUnitDied;
        public event Action<Unit> OnDamaged;

        public UnitData Data => unitData;
        public int OwnerId => ownerId;
        public bool IsMine
        {
            get
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode)
                    return ownerId == ResourceManager.LocalPlayerActorNumber || ownerId == 1;
                if (photonView != null && photonView.IsMine)
                    return true;
                return ownerId == ResourceManager.LocalPlayerActorNumber;
            }
        }
        public string DisplayName => unitData != null ? unitData.unitName : gameObject.name;
        public Sprite Icon => unitData != null && unitData.sprite != null
            ? unitData.sprite
            : (mainSpriteRenderer != null ? mainSpriteRenderer.sprite : null);
        public int CurrentHealth => currentHealth;
        public int MaxHealth => unitData != null ? unitData.maxHealth : 40;
        public UnitState State => currentState;
        public bool IsAlive => currentHealth > 0;
        public bool IsVisibleInFog => isVisibleInFog;
        public GameObject GameObject => gameObject;

        public Vector2 WorldPosition => transform.position;
        public Vector2Int GridCell => GridManager.Instance != null
            ? GridManager.Instance.WorldToCell(transform.position)
            : new Vector2Int(Mathf.FloorToInt(transform.position.x), Mathf.FloorToInt(transform.position.y));

        public SpriteRenderer MainSpriteRenderer => mainSpriteRenderer;

        private void Awake()
        {
            unitCollider = GetComponent<Collider2D>();
            AutoBindReferences();
            if (unitData != null)
            {
                currentHealth = unitData.maxHealth;
                if (unitData.sprite != null && mainSpriteRenderer != null)
                {
                    mainSpriteRenderer.sprite = unitData.sprite;
                }
            }
            if (selectionRing != null)
                selectionRing.SetActive(false);
        }

        private void Start()
        {
            InitializeOwnership();
            ApplyTeamColor();
            UpdateHealthBar();

            RegisterUnit();
            OnUnitSpawned?.Invoke(this);
        }

        private void OnDestroy()
        {
            UnregisterUnit();
            if (isSelected && SelectionManager.Instance != null)
            {
                SelectionManager.Instance.DeselectObject(this);
            }
            OnUnitDied?.Invoke(this);
        }

        /// <summary>
        /// Photon callback: Birim PhotonNetwork.Instantiate ile ağ üzerinde doğduğunda
        /// tüm client'larda otomatik olarak çağrılır. InstantiationData içinden varsa ownerId okur.
        /// </summary>
        public void OnPhotonInstantiate(PhotonMessageInfo info)
        {
            if (info.photonView != null && info.photonView.InstantiationData != null &&
                info.photonView.InstantiationData.Length > 0 && info.photonView.InstantiationData[0] is int customOwner)
            {
                ownerId = customOwner;
            }
            else if (info.Sender != null && info.Sender.ActorNumber > 0)
            {
                ownerId = info.Sender.ActorNumber;
            }
            else if (photonView != null && photonView.OwnerActorNr > 0)
            {
                ownerId = photonView.OwnerActorNr;
            }

            ApplyTeamColor();
            RegisterUnit();
        }

        public void SetOwnerImmediate(int newOwnerId)
        {
            if (newOwnerId > 0)
            {
                ownerId = newOwnerId;
            }
            ApplyTeamColor();
            RegisterUnit();
        }

        public void SetupPrefabReferences(
            UnitData data,
            SpriteRenderer mainSr,
            SpriteRenderer markerSr,
            GameObject ring,
            HealthBarView hb)
        {
            unitData = data;
            mainSpriteRenderer = mainSr;
            teamColorMarker = markerSr;
            selectionRing = ring;
            healthBar = hb;
        }

        /// <summary>
        /// EditMode veya çevrimdışı testlerde sahipliği ve veriyi doğrudan atamak için kullanılır.
        /// </summary>
        public void InitializeForTest(UnitData data, int ownerActorId)
        {
            unitData = data;
            ownerId = ownerActorId;
            currentHealth = data != null ? data.maxHealth : 40;
            RegisterUnit();
        }

        private void InitializeOwnership()
        {
            if (photonView != null && photonView.InstantiationData != null &&
                photonView.InstantiationData.Length > 0 && photonView.InstantiationData[0] is int customOwner)
            {
                ownerId = customOwner;
            }
            else if (photonView != null && photonView.OwnerActorNr > 0)
            {
                ownerId = photonView.OwnerActorNr;
            }
            else if (ownerId <= 0)
            {
                ownerId = ResourceManager.LocalPlayerActorNumber;
            }

            if (IsMine && !populationRegistered && ResourceManager.Instance != null)
            {
                int pop = unitData != null ? unitData.populationCost : 1;
                ResourceManager.Instance.AddPopulation(pop);
                populationRegistered = true;
            }
        }

        private void RegisterUnit()
        {
            if (!ownUnitsByOwner.TryGetValue(ownerId, out List<Unit> list))
            {
                list = new List<Unit>();
                ownUnitsByOwner[ownerId] = list;
            }
            if (!list.Contains(this))
                list.Add(this);

            if (RTS.Fog.VisibilityService.Instance != null)
            {
                RTS.Fog.VisibilityService.Instance.RegisterUnit(this);
            }
        }

        private void UnregisterUnit()
        {
            if (ownUnitsByOwner.TryGetValue(ownerId, out List<Unit> list))
            {
                list.Remove(this);
            }

            if (RTS.Fog.VisibilityService.Instance != null)
            {
                RTS.Fog.VisibilityService.Instance.UnregisterUnit(this);
            }

            if (IsMine && populationRegistered && ResourceManager.Instance != null)
            {
                int pop = unitData != null ? unitData.populationCost : 1;
                ResourceManager.Instance.AddPopulation(-pop);
                populationRegistered = false;
            }
        }

        /// <summary>
        /// Yalnızca belirtilen oyuncunun KENDİ birimlerini döndürür.
        /// Düşman birimleri için VisibilityService.GetVisibleEnemies / GetVisibleEnemyUnits kullanılmalıdır (Kural 9).
        /// </summary>
        public static IReadOnlyList<Unit> GetUnitsByOwner(int requestedOwnerId)
        {
            if (ownUnitsByOwner.TryGetValue(requestedOwnerId, out List<Unit> list))
                return list;
            return Array.Empty<Unit>();
        }

        public void SetState(UnitState newState)
        {
            currentState = newState;
        }

        public void SetSelected(bool selected)
        {
            isSelected = selected && isVisibleInFog;
            if (selectionRing != null)
            {
                selectionRing.SetActive(isSelected);
            }
        }

        /// <summary>
        /// Fog of War görünürlük durumu değiştiğinde VisibilityService tarafından çağrılır (FAZ 6).
        /// Düşman birimleri yalnızca Visible hücredeyken görünür ve seçilebilir/hedeflenebilir olur.
        /// </summary>
        public void SetFogVisibility(bool visible)
        {
            if (IsMine)
            {
                visible = true;
            }

            isVisibleInFog = visible;

            if (mainSpriteRenderer != null) mainSpriteRenderer.enabled = visible;
            if (teamColorMarker != null) teamColorMarker.enabled = visible;
            if (healthBar != null) healthBar.SetFogVisibility(visible);
            if (!visible && selectionRing != null) selectionRing.SetActive(false);
        }

        /// <summary>
        /// Kural 4: Saldıranın client'ı bu metodu çağırarak hedefin sahibine RPC ile hasar isteği yollar.
        /// </summary>
        public void RequestDamageFromAttacker(int damageAmount)
        {
            if (damageAmount <= 0 || !IsAlive) return;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.Owner != null)
            {
                photonView.RPC(nameof(RPC_RequestDamageOnOwner), photonView.Owner, damageAmount);
            }
            else
            {
                RPC_RequestDamageOnOwner(damageAmount);
            }
        }

        /// <summary>
        /// [PunRPC] Hedef birimin SAHİBİ olan client üzerinde çalışır (Kural 4).
        /// Hasarı uygular, güncel canı tüm client'lara yayar ve can 0'a düştüyse birimi ağdan yok eder.
        /// </summary>
        [PunRPC]
        private void RPC_RequestDamageOnOwner(int damageAmount)
        {
            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && !photonView.IsMine)
                return;

            if (!IsAlive) return;

            int newHealth = Mathf.Max(0, currentHealth - damageAmount);

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null)
            {
                photonView.RPC(nameof(RPC_SyncHealth), RpcTarget.All, newHealth);
            }
            else
            {
                RPC_SyncHealth(newHealth);
            }

            if (newHealth <= 0)
            {
                DestroySelfAuthorized();
            }
        }

        /// <summary>
        /// [PunRPC] Birimin sahibi tarafından tetiklenir ve odadaki TÜM client'larda (RpcTarget.All) çalışır.
        /// Can değerini ve can barını günceller.
        /// </summary>
        [PunRPC]
        private void RPC_SyncHealth(int syncedHealth)
        {
            currentHealth = syncedHealth;
            UpdateHealthBar();
            OnDamaged?.Invoke(this);
        }

        private void DestroySelfAuthorized()
        {
            if (PhotonNetwork.InRoom && photonView != null && photonView.IsMine)
            {
                PhotonNetwork.Destroy(gameObject);
            }
            else
            {
                Destroy(gameObject);
            }
        }

        private void ApplyTeamColor()
        {
            Color teamColor = TeamColorHelper.GetColor(ownerId);
            if (mainSpriteRenderer != null && unitData != null)
            {
                Sprite targetSprite = (ownerId == 2 && unitData.redTeamSprite != null)
                    ? unitData.redTeamSprite
                    : unitData.sprite;

                if (targetSprite != null)
                {
                    mainSpriteRenderer.sprite = targetSprite;
                    mainSpriteRenderer.color = Color.white;
                }
            }

            if (teamColorMarker != null)
            {
                teamColorMarker.color = teamColor;
                if (unitData != null && unitData.redTeamSprite != null)
                {
                    teamColorMarker.gameObject.SetActive(false);
                }
            }
        }

        private void UpdateHealthBar()
        {
            if (healthBar != null)
            {
                healthBar.UpdateHealth(currentHealth, MaxHealth);
            }
        }

        private void AutoBindReferences()
        {
            if (mainSpriteRenderer == null)
                mainSpriteRenderer = GetComponent<SpriteRenderer>();

            if (selectionRing == null)
            {
                Transform ringTr = transform.Find("SelectionRing");
                if (ringTr != null) selectionRing = ringTr.gameObject;
            }

            if (teamColorMarker == null)
            {
                Transform markerTr = transform.Find("TeamColorMarker");
                if (markerTr != null) teamColorMarker = markerTr.GetComponent<SpriteRenderer>();
            }

            if (healthBar == null)
                healthBar = GetComponentInChildren<HealthBarView>(true);
        }
    }
}

