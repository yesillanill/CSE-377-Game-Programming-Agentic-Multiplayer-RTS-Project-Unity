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
        [SerializeField] private Transform visualTransform;
        [SerializeField] private SpriteRenderer mainSpriteRenderer;
        [SerializeField] private SpriteRenderer teamColorMarker;
        [SerializeField] private GameObject selectionRing;
        [SerializeField] private HealthBarView healthBar;

        private int ownerId = 1;
        private int currentHealth = 40;
        private UnitState currentState = UnitState.Idle;
        private bool isSelected = false;
        private bool isVisibleInFog = true;
        private bool fogVisibleRaw = true;
        private bool isHiddenInBuilding = false;
        private bool populationRegistered = false;
        private Collider2D unitCollider;

        // Tema (ThemeApplier) tarafından çalışma anında atanan görsel/isim geçersiz kılmaları
        private string themedDisplayNameOverride;
        private Sprite themedSpriteOverride;
        private Sprite themedRedTeamSpriteOverride;
        private Sprite themedPortraitOverride;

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
                // AmOwner (IsMine değil): rakip geçici olarak koptuğunda (inactive) PUN onun nesnelerinin kontrolünü
                // Master Client'a verir; sahiplik değişmez, böylece Master rakibin birimlerini kendi birimi sanmaz.
                if (photonView != null && photonView.AmOwner)
                    return true;
                return ownerId == ResourceManager.LocalPlayerActorNumber;
            }
        }

        /// <summary>
        /// Bu client birimi simüle eder mi (hareket, savaş, toplama, nüfus)? Çok oyunculu: IsMine ile aynı.
        /// VsAI: insan birimleri + bot takımının birimleri (hepsi bu makinede çalışır). Seçim / UI hâlâ IsMine kullanır.
        /// </summary>
        public bool HasAuthority => TeamContext.HasAuthority(ownerId, IsMine);

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(themedDisplayNameOverride))
                {
                    return themedDisplayNameOverride;
                }
                ThemeData activeTheme = GameModeController.CurrentTheme;
                if (activeTheme != null && unitData != null)
                {
                    return activeTheme.GetUnitDisplayName(unitData);
                }
                return unitData != null ? unitData.unitName : gameObject.name;
            }
        }

        public Sprite Icon
        {
            get
            {
                if (themedPortraitOverride != null) return themedPortraitOverride;
                if (themedSpriteOverride != null) return themedSpriteOverride;
                if (mainSpriteRenderer != null && mainSpriteRenderer.sprite != null) return mainSpriteRenderer.sprite;
                return unitData != null ? unitData.sprite : null;
            }
        }

        public int CurrentHealth => currentHealth;
        /// <summary>Oyun moduna göre ölçeklenmiş azami can (Sci-Fi birimleri Medieval'a göre daha dayanıklı).</summary>
        public int MaxHealth => UnitStatScaling.GetMaxHealth(unitData);
        public UnitState State => currentState;
        public bool IsAlive => currentHealth > 0;
        public bool IsVisibleInFog => isVisibleInFog;

        /// <summary>
        /// Birim bir binanın içinde mi (ör. madende çalışan işçi)? İçerideyken hiçbir client'ta görünmez,
        /// seçilemez, tıklanamaz ve düşmanlar tarafından hedeflenemez.
        /// </summary>
        public bool IsHiddenInBuilding => isHiddenInBuilding;
        public GameObject GameObject => gameObject;

        public Vector2 WorldPosition => transform.position;
        public Vector2Int GridCell => GridManager.Instance != null
            ? GridManager.Instance.WorldToCell(transform.position)
            : new Vector2Int(Mathf.FloorToInt(transform.position.x), Mathf.FloorToInt(transform.position.y));

        public Transform VisualTransform => visualTransform;
        public SpriteRenderer MainSpriteRenderer => mainSpriteRenderer;

        private void Awake()
        {
            unitCollider = GetComponent<Collider2D>();
            AutoBindReferences();
            if (unitData != null)
            {
                currentHealth = MaxHealth;
                if (unitData.sprite != null && mainSpriteRenderer != null && themedSpriteOverride == null)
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
            HealthBarView hb,
            Transform visualTr = null)
        {
            unitData = data;
            mainSpriteRenderer = mainSr;
            teamColorMarker = markerSr;
            selectionRing = ring;
            healthBar = hb;
            if (visualTr != null)
            {
                visualTransform = visualTr;
            }
            else if (mainSr != null && mainSr.transform != transform)
            {
                visualTransform = mainSr.transform;
            }
        }

        public void SetThemeOverrides(
            string displayName,
            Sprite spriteOverride,
            Sprite redTeamSpriteOverride,
            Sprite portraitOverride)
        {
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                themedDisplayNameOverride = displayName;
            }
            if (spriteOverride != null)
            {
                themedSpriteOverride = spriteOverride;
            }
            if (redTeamSpriteOverride != null)
            {
                themedRedTeamSpriteOverride = redTeamSpriteOverride;
            }
            if (portraitOverride != null)
            {
                themedPortraitOverride = portraitOverride;
            }

            ApplyTeamColor();
        }

        public Transform EnsureVisualChild()
        {
            AutoBindReferences();
            if (visualTransform != null && visualTransform != transform)
            {
                return visualTransform;
            }

            Transform existingVisual = transform.Find("Visual");
            if (existingVisual != null)
            {
                visualTransform = existingVisual;
                SpriteRenderer childSr = existingVisual.GetComponent<SpriteRenderer>();
                if (childSr != null)
                {
                    mainSpriteRenderer = childSr;
                }
                return visualTransform;
            }

            GameObject visualGo = new GameObject("Visual");
            visualGo.transform.SetParent(transform, false);
            visualGo.transform.localPosition = Vector3.zero;
            visualGo.transform.localRotation = Quaternion.identity;
            visualGo.transform.localScale = Vector3.one;
            visualTransform = visualGo.transform;

            SpriteRenderer rootSr = GetComponent<SpriteRenderer>();
            SpriteRenderer newSr = visualGo.AddComponent<SpriteRenderer>();
            if (rootSr != null)
            {
                newSr.sprite = rootSr.sprite;
                newSr.color = rootSr.color;
                newSr.flipX = rootSr.flipX;
                newSr.flipY = rootSr.flipY;
                newSr.sortingLayerID = rootSr.sortingLayerID;
                newSr.sortingOrder = rootSr.sortingOrder;
                newSr.sharedMaterial = rootSr.sharedMaterial;
                newSr.drawMode = rootSr.drawMode;
                newSr.size = rootSr.size;
                newSr.enabled = rootSr.enabled;
                rootSr.enabled = false;
            }

            mainSpriteRenderer = newSr;
            return visualTransform;
        }

        /// <summary>
        /// EditMode veya çevrimdışı testlerde sahipliği ve veriyi doğrudan atamak için kullanılır.
        /// </summary>
        public void InitializeForTest(UnitData data, int ownerActorId)
        {
            unitData = data;
            ownerId = ownerActorId;
            currentHealth = MaxHealth;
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

            if (HasAuthority && !populationRegistered && ResourceManager.Instance != null)
            {
                int pop = unitData != null ? unitData.populationCost : 1;
                // Nüfus sahibin takım ekonomisine yazılır (yerel birim → yerel ekonomi, bot birimi → bot ekonomisi)
                ResourceManager.Instance.EconomyFor(ownerId, IsMine).AddPopulation(pop);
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

            if (HasAuthority && populationRegistered && ResourceManager.Instance != null)
            {
                int pop = unitData != null ? unitData.populationCost : 1;
                ResourceManager.Instance.EconomyFor(ownerId, IsMine).AddPopulation(-pop);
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

            fogVisibleRaw = visible;

            // Binanın içindeki birim (madendeki işçi) kimseye görünmez
            bool show = visible && !isHiddenInBuilding;
            isVisibleInFog = show;

            if (mainSpriteRenderer != null) mainSpriteRenderer.enabled = show;
            if (teamColorMarker != null) teamColorMarker.enabled = show;
            if (healthBar != null) healthBar.SetFogVisibility(show);
            if (!show && selectionRing != null) selectionRing.SetActive(false);
        }

        /// <summary>
        /// Birimi bir binanın içine sokar / çıkarır (yalnızca birimi simüle eden client çağırır, diğerlerine RPC ile yayılır).
        /// İçerideyken görsel, can barı ve collider kapanır; birim seçimden düşer.
        /// HasAuthority: çok oyunculuda IsMine ile aynıdır; VsAI'da bot birimleri de (sağlık merkezi, kule, maden) binaya girebilir.
        /// </summary>
        public void SetHiddenInBuilding(bool hidden)
        {
            if (!HasAuthority || isHiddenInBuilding == hidden) return;

            ApplyHiddenInBuilding(hidden);

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.ViewID != 0)
            {
                photonView.RPC(nameof(RPC_SetHiddenInBuilding), RpcTarget.Others, hidden);
            }
        }

        /// <summary>
        /// [PunRPC] Birimin sahibi tarafından tetiklenir ve diğer client'larda (RpcTarget.Others) çalışır.
        /// </summary>
        [PunRPC]
        private void RPC_SetHiddenInBuilding(bool hidden)
        {
            ApplyHiddenInBuilding(hidden);
        }

        private void ApplyHiddenInBuilding(bool hidden)
        {
            isHiddenInBuilding = hidden;

            if (unitCollider == null) unitCollider = GetComponent<Collider2D>();
            if (unitCollider != null) unitCollider.enabled = !hidden;

            if (hidden && isSelected && SelectionManager.Instance != null)
            {
                SelectionManager.Instance.DeselectObject(this);
            }
            if (hidden) SetSelected(false);

            SetFogVisibility(fogVisibleRaw);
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
            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && !photonView.AmOwner)
                return;

            if (!IsAlive) return;

            // Zırh: hasarı alan birimin sahibi (bu client) kendi zırh kademesini uygular
            if (RTS.Combat.ResearchManager.Instance != null)
            {
                int armorLevel = RTS.Combat.ResearchManager.Instance.GetArmorLevelFor(ownerId, unitData);
                damageAmount = UpgradeCatalog.ApplyArmor(damageAmount, armorLevel);
            }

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

        /// <summary>
        /// Sağlık merkezi iyileştirmesi: birimi simüle eden client çağırır. Can en fazla azami cana çıkar ve tüm
        /// client'lara yayılır (RPC_SyncHealth). Ölü birim iyileştirilmez.
        /// </summary>
        public void SetHealthByHealing(int newHealth)
        {
            if (!HasAuthority || !IsAlive) return;
            newHealth = Mathf.Clamp(newHealth, 1, MaxHealth);
            if (newHealth <= currentHealth) return;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.ViewID != 0)
            {
                photonView.RPC(nameof(RPC_SyncHealth), RpcTarget.All, newHealth);
            }
            else
            {
                RPC_SyncHealth(newHealth);
            }
        }

        /// <summary>
        /// Salgın felaketi (DisasterManager): birimin SAHİBİ tarafından çağrılır.
        /// Zırh uygulanmadan can 0'a çekilir, tüm client'lara yayılır ve birim ağdan yok edilir.
        /// </summary>
        public void KillByDisaster()
        {
            if (!HasAuthority || !IsAlive) return;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null)
            {
                photonView.RPC(nameof(RPC_SyncHealth), RpcTarget.All, 0);
            }
            else
            {
                RPC_SyncHealth(0);
            }

            DestroySelfAuthorized();
        }

        /// <summary>Salgına yakalanan birimi yeşile boyar (yalnızca yerel görsel).</summary>
        public void SetPlagueTint(bool infected)
        {
            if (mainSpriteRenderer != null)
            {
                mainSpriteRenderer.color = infected ? new Color(0.55f, 0.95f, 0.45f, 1f) : Color.white;
            }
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

        public void ApplyTeamColor()
        {
            Color teamColor = TeamColorHelper.GetColor(ownerId);
            Sprite baseSprite = themedSpriteOverride != null
                ? themedSpriteOverride
                : (unitData != null ? unitData.sprite : null);
            Sprite redSprite = themedRedTeamSpriteOverride != null
                ? themedRedTeamSpriteOverride
                : (themedSpriteOverride != null ? null : (unitData != null ? unitData.redTeamSprite : null));

            if (mainSpriteRenderer != null)
            {
                Sprite targetSprite = (TeamColorHelper.IsSecondPlayer(ownerId) && redSprite != null) ? redSprite : baseSprite;
                if (targetSprite != null)
                {
                    mainSpriteRenderer.sprite = targetSprite;
                    mainSpriteRenderer.color = Color.white;
                }
            }

            if (teamColorMarker != null)
            {
                teamColorMarker.color = teamColor;
                bool hasDedicatedRedSprite = redSprite != null;
                if (hasDedicatedRedSprite)
                {
                    teamColorMarker.gameObject.SetActive(false);
                }
                else
                {
                    teamColorMarker.gameObject.SetActive(true);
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
            if (visualTransform == null)
            {
                Transform vTr = transform.Find("Visual");
                if (vTr != null) visualTransform = vTr;
            }

            if (mainSpriteRenderer == null)
            {
                if (visualTransform != null)
                {
                    mainSpriteRenderer = visualTransform.GetComponent<SpriteRenderer>();
                }
                if (mainSpriteRenderer == null)
                {
                    mainSpriteRenderer = GetComponent<SpriteRenderer>();
                }
            }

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
