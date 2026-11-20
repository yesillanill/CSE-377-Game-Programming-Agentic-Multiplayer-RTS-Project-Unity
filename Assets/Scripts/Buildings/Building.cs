using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using RTS.Resources;
using RTS.UI;
using RTS.Units;
using UnityEngine;

namespace RTS.Buildings
{
    /// <summary>
    /// Tüm binaların (TownCenter, House, Barracks, Stable, Blacksmith, Mine, DefenseTower) çalışma zamanı davranışlarını yönetir (FAZ 4, FAZ 5, FAZ 6).
    /// İnşa ilerlemesi, footprint engellemesi, nüfus bonusu, birim üretim kuyruğu (max 5),
    /// rally point ve hasar RPC (Kural 4) sistemlerini içerir.
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class Building : MonoBehaviourPun, IPunInstantiateMagicCallback, ISelectable
    {
        public const int MaxTrainingQueueSize = 5;

        [Header("Bina Verisi (ScriptableObject - Kural 2)")]
        [SerializeField] private BuildingData buildingData;

        [Header("Alt Bileşen Referansları")]
        [SerializeField] private SpriteRenderer mainSpriteRenderer;
        [SerializeField] private GameObject selectionRing;
        [SerializeField] private HealthBarView healthBar;
        [SerializeField] private Transform spawnPoint;
        [SerializeField] private GameObject constructionVisual;

        [Header("Moda Özel Bileşik Görsel (Opsiyonel)")]
        [Tooltip("Belirtilen modda tek sprite yerine gösterilen çok parçalı görsel (ör. Medieval maden: taş + kütük çerçeve + siyah giriş). " +
                 "Bu modda ana SpriteRenderer gizlenir; diğer modlarda bu obje kapalı kalır ve temanın sprite'ı kullanılır.")]
        [SerializeField] private GameObject modeCompositeVisual;
        [SerializeField] private GameMode modeCompositeVisualMode = GameMode.Medieval;

        [Tooltip("Diğer modlar için ek bileşik görseller (ör. savunma kulesi: Medieval taş kule + okçu, Sci-Fi platform + dönen silah). " +
                 "Aktif modla eşleşen görsel açılır, diğerleri kapalı kalır.")]
        [SerializeField] private ModeCompositeVisual[] extraModeCompositeVisuals = new ModeCompositeVisual[0];

        /// <summary>Belirli bir modda ana sprite yerine gösterilen çok parçalı görsel.</summary>
        [Serializable]
        public struct ModeCompositeVisual
        {
            public GameObject root;
            public GameMode mode;
        }

        private SpriteRenderer[] compositeRenderers;
        private Color[] compositeBaseColors;
        private GameObject compositeRenderersOwner;

        private int ownerId = 1;
        private int currentHealth = 400;
        private int maxHealthOverride = 0; // > 0 ise BuildingData.maxHealth yerine kullanılır (ör. duvar malzeme kademesi)
        private bool isConstructed = true;
        private float constructionProgress = 1f;
        private bool isSelected = false;
        private bool isVisibleInFog = true;
        private bool populationCapGranted = false;
        private bool footprintRegistered = false;
        private Vector2Int bottomLeftCell;

        // Tema (ThemeApplier) tarafından atanan görsel/isim geçersiz kılmaları
        private string themedDisplayNameOverride;
        private Sprite themedSpriteOverride;
        private Sprite themedIconOverride;
        private float themedSpriteScale = 1f;

        // Birim üretim kuyruğu (max 5)
        private readonly List<UnitType> trainingQueue = new List<UnitType>(MaxTrainingQueueSize);
        private float currentTrainTimer = 0f;
        private float currentTrainDuration = 1f;
        private bool hasRallyPoint = false;
        private Vector2 rallyPointWorld;

        // İnşa ilerlemesi: can artışı ilerleme farkıyla eklenir (inşa sırasında alınan hasar silinmez),
        // ağ senkronu her karede değil belirli aralıklarla yapılır.
        private const float ConstructionSyncInterval = 0.25f;
        private const float ConstructionStartHealthRatio = 0.2f;
        private float constructionHpRemainder = 0f;
        private float nextConstructionSyncTime = 0f;
        private int lastNotifiedConstructionPct = -1;

        // Yangın felaketi (DisasterManager): durum tüm client'lara RPC ile yayılır, söndürme işi yerel sahipte sayılır
        private bool isOnFire = false;
        private float lastExtinguishWorkTime = -100f;
        private BuildingFireVisual fireVisual;

        // Yangın hasarı (BuildingMaintenanceRules.FireDamage*): sahibin client'ında birikir, can RPC_SyncHealth ile yayılır
        private float fireDamageRemainder;

        // Bakım işi (tamir / yıkım; BuildingMaintenanceRules): tek işçi, iş sahibin client'ında yürür.
        // Can değişimi tüm client'lara RPC_SyncHealth ile yayılır; iş durumu yalnızca sahibin HUD'u içindir.
        private const float HealthSyncInterval = 0.25f;
        private BuildingMaintenanceJob maintenanceJob = BuildingMaintenanceJob.None;
        private WorkerGatherer maintenanceWorker;
        private bool maintenanceWorkerArrived;
        private float maintenanceProgress;
        private float maintenanceDuration = 1f;
        private int repairHealthToAdd;
        private int repairHealthApplied;
        private ResourceCost repairPaid;
        private float nextHealthSyncTime;
        private bool isDemolished;

        // Oyuncuya göre bina kayıtları (Kural 9: düşman binaları dışarıya sadece VisibilityService üzerinden açılır)
        private static readonly Dictionary<int, List<Building>> buildingsByOwner = new Dictionary<int, List<Building>>();

        public static event Action<Building> OnBuildingSpawned;
        public static event Action<Building> OnBuildingCompleted;
        public static event Action<Building> OnBuildingDestroyed;
        public event Action<Building> OnQueueChanged;

        /// <summary>Can, inşa yüzdesi veya tamamlanma durumu değiştiğinde tetiklenir (HUD seçim paneli için).</summary>
        public event Action<Building> OnStateChanged;

        /// <summary>Bina tutuştuğunda veya yangın söndüğünde (tüm client'larda) tetiklenir.</summary>
        public static event Action<Building> OnFireStateChanged;

        /// <summary>Bakım işi başladı / işçi vardı / iş bitti veya iptal edildi (yalnızca sahibin client'ında).</summary>
        public static event Action<Building> OnMaintenanceChanged;

        /// <summary>Bina yıkım işiyle kaldırıldı (sahibin client'ında, yok edilmeden hemen önce): (bina, iade).</summary>
        public static event Action<Building, ResourceCost> OnDemolished;

        public BuildingData Data => buildingData;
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

        /// <summary>Bu client binayı simüle eder mi (eğitim kuyruğu, inşa, nüfus kapasitesi)? Bkz. Unit.HasAuthority.</summary>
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
                if (activeTheme != null && buildingData != null)
                {
                    return activeTheme.GetBuildingDisplayName(buildingData);
                }
                return buildingData != null ? buildingData.buildingName : gameObject.name;
            }
        }

        public Sprite Icon
        {
            get
            {
                if (themedIconOverride != null) return themedIconOverride;
                if (themedSpriteOverride != null) return themedSpriteOverride;
                if (mainSpriteRenderer != null && mainSpriteRenderer.sprite != null) return mainSpriteRenderer.sprite;
                return buildingData != null ? buildingData.sprite : null;
            }
        }

        public SpriteRenderer MainSpriteRenderer => mainSpriteRenderer;
        public int CurrentHealth => currentHealth;
        public int MaxHealth => maxHealthOverride > 0 ? maxHealthOverride : (buildingData != null ? buildingData.maxHealth : 400);
        public bool IsConstructed => isConstructed;
        public float ConstructionProgress => constructionProgress;
        public bool IsAlive => currentHealth > 0;
        public bool IsVisibleInFog => isVisibleInFog;
        public bool IsSelected => isSelected;
        public GameObject GameObject => gameObject;

        public bool IsOnFire => isOnFire;

        /// <summary>Son kısa süre içinde en az bir işçi bu binadaki yangını söndürmeye çalıştı mı?</summary>
        public bool IsBeingExtinguished => isOnFire && Time.time - lastExtinguishWorkTime <= 0.25f;

        /// <summary>Yürüyen bakım işi (yalnızca sahibin client'ında anlamlıdır).</summary>
        public BuildingMaintenanceJob MaintenanceJob => maintenanceJob;
        public bool HasMaintenanceJob => maintenanceJob != BuildingMaintenanceJob.None;
        public bool IsBeingRepaired => maintenanceJob == BuildingMaintenanceJob.Repair;
        public bool IsBeingDemolished => maintenanceJob == BuildingMaintenanceJob.Demolish;

        /// <summary>Bakım işçisi binaya ulaşıp çalışmaya başladı mı? (false: yolda.)</summary>
        public bool IsMaintenanceWorkerWorking => HasMaintenanceJob && maintenanceWorkerArrived;

        /// <summary>Bakım işi ilerlemesi 0-1 (işçi yoldayken 0).</summary>
        public float MaintenanceProgress => HasMaintenanceJob ? maintenanceProgress : 0f;

        /// <summary>İşin toplam çalışma süresi (saniye).</summary>
        public float MaintenanceDuration => maintenanceDuration;

        public WorkerGatherer MaintenanceWorker => HasMaintenanceJob ? maintenanceWorker : null;

        /// <summary>Bina yıkım işiyle kaldırıldı mı? (OnBuildingDestroyed dinleyicileri "kayıp" saymasın diye.)</summary>
        public bool IsDemolished => isDemolished;

        /// <summary>Kurulum maliyeti (BuildingData; yoksa sıfır).</summary>
        public ResourceCost BuildCost => buildingData != null
            ? new ResourceCost(buildingData.woodCost, buildingData.foodCost, buildingData.goldCost)
            : new ResourceCost(0, 0, 0);

        /// <summary>Hasarlı mı (tamamlanmış ve canı azami canın altında)?</summary>
        public bool IsDamaged => isConstructed && BuildingMaintenanceRules.IsDamaged(currentHealth, MaxHealth);

        /// <summary>Şu anki hasarın tamir ücreti.</summary>
        public ResourceCost RepairCost => BuildingMaintenanceRules.GetRepairCost(BuildCost, currentHealth, MaxHealth);

        /// <summary>Yıkılırsa geri verilecek kaynak (%50).</summary>
        public ResourceCost DemolishRefund => BuildingMaintenanceRules.GetDemolishRefund(BuildCost);

        public Vector2 WorldPosition => transform.position;
        public Vector2Int Footprint => buildingData != null ? buildingData.footprint : new Vector2Int(2, 2);
        public Vector2Int BottomLeftCell => bottomLeftCell;
        public Vector2Int GridCell => bottomLeftCell;

        public IReadOnlyList<UnitType> TrainingQueue => trainingQueue;
        public float TrainingProgressNormalized =>
            trainingQueue.Count > 0 && currentTrainDuration > 0.01f
                ? Mathf.Clamp01(1f - (currentTrainTimer / currentTrainDuration))
                : 0f;

        private void Awake()
        {
            AutoBindReferences();

            // Prefab'da ThemeApplier yoksa (ör. Blacksmith) aktif temanın görseli uygulanmazdı
            // (Sci-Fi'da Tech Lab yerine Medieval Blacksmith sprite'ı görünüyordu).
            if (GetComponent<ThemeApplier>() == null)
            {
                gameObject.AddComponent<ThemeApplier>();
            }

            if (buildingData != null)
            {
                currentHealth = buildingData.maxHealth;
                if (buildingData.sprite != null && mainSpriteRenderer != null && themedSpriteOverride == null)
                {
                    mainSpriteRenderer.sprite = buildingData.sprite;
                }
            }
            if (selectionRing != null)
                selectionRing.SetActive(false);

            // Bileşik görsel yalnızca kendi modunda açılır (diğer modda ilk karede bile görünmesin)
            SetCompositeVisualsActive(true);
        }

        /// <summary>Aktif modda ana sprite yerine bileşik görsel mi kullanılıyor?</summary>
        public bool UsesCompositeVisual => ActiveCompositeVisual != null;

        /// <summary>Aktif modla eşleşen bileşik görselin kökü (yoksa null; ana sprite kullanılır).</summary>
        public GameObject ActiveCompositeVisual
        {
            get
            {
                GameMode mode = GameModeController.CurrentModeType;
                if (modeCompositeVisual != null && modeCompositeVisualMode == mode)
                    return modeCompositeVisual;

                if (extraModeCompositeVisuals != null)
                {
                    for (int i = 0; i < extraModeCompositeVisuals.Length; i++)
                    {
                        if (extraModeCompositeVisuals[i].root != null && extraModeCompositeVisuals[i].mode == mode)
                            return extraModeCompositeVisuals[i].root;
                    }
                }
                return null;
            }
        }

        /// <summary>Aktif moddaki bileşik görseli (visible ise) açar, diğer modların bileşik görsellerini kapatır.</summary>
        private void SetCompositeVisualsActive(bool visible)
        {
            GameObject active = ActiveCompositeVisual;
            if (modeCompositeVisual != null)
            {
                bool show = visible && modeCompositeVisual == active;
                if (modeCompositeVisual.activeSelf != show) modeCompositeVisual.SetActive(show);
            }

            if (extraModeCompositeVisuals == null) return;
            for (int i = 0; i < extraModeCompositeVisuals.Length; i++)
            {
                GameObject root = extraModeCompositeVisuals[i].root;
                if (root == null || root == modeCompositeVisual) continue;
                bool show = visible && root == active;
                if (root.activeSelf != show) root.SetActive(show);
            }
        }

        private void Start()
        {
            InitializeFromNetworkOrDefaults();
            RegisterFootprintAndBuilding();
            ApplyTeamColorAndConstructionVisual();
            UpdateHealthBar();

            if (isConstructed)
            {
                GrantPopulationBonusIfMine();
            }

            OnBuildingSpawned?.Invoke(this);
        }

        private void OnDestroy()
        {
            // Tamir sürerken bina yıkıldı / sahne kapandı: yapılmamış kısmın ücreti iade edilir, işçi serbest kalır
            if (HasMaintenanceJob && !isDemolished)
            {
                EndMaintenance(refundRepair: true);
            }
            UnregisterFootprintAndBuilding();
            if (isSelected && SelectionManager.Instance != null)
            {
                SelectionManager.Instance.DeselectObject(this);
            }
            OnBuildingDestroyed?.Invoke(this);
        }

        private void Update()
        {
            if (!IsAlive || !HasAuthority)
                return;

            FlushPendingHealthSync();
            if (!isConstructed)
            {
                TickAbandonedConstruction();
                return;
            }

            ValidateMaintenanceWorker();
            TickUnitTrainingQueue();
        }

        /// <summary>Yarım kalan inşaat kontrol aralığı ve şantiyenin işçisiz kalması gereken süre (sn).</summary>
        public const float AbandonedConstructionCheckInterval = 1f;
        public const float AbandonedConstructionGraceSeconds = 3f;
        private float abandonedCheckTimer;

        /// <summary>
        /// Yarım kalan inşaat (AI planı veya oyuncu tarafından başlatılmış): şantiyede hiçbir işçi yoksa birkaç saniye sonra
        /// takımın en yakın boştaki TEK işçisi gönderilir (WorkerGatherer.TryResumeAbandonedConstruction). İnşaatçı ölünce,
        /// başka işe çekilince veya işçiler hiç gelemeyince bina sonsuza dek yarım kalıyordu.
        /// </summary>
        private void TickAbandonedConstruction()
        {
            abandonedCheckTimer += Time.deltaTime;
            if (abandonedCheckTimer < AbandonedConstructionCheckInterval) return;
            abandonedCheckTimer = 0f;

            if (WorkerGatherer.HasBuilderOrWillReturn(this))
            {
                unattendedSeconds = 0f;
                return;
            }
            unattendedSeconds += AbandonedConstructionCheckInterval;
            if (unattendedSeconds >= AbandonedConstructionGraceSeconds && WorkerGatherer.TryResumeAbandonedConstruction(this))
            {
                unattendedSeconds = 0f;
            }
        }

        private float unattendedSeconds;

        /// <summary>
        /// Photon callback: Bina PhotonNetwork.Instantiate ile oluşturulduğunda tüm client'larda çalışır.
        /// InstantiationData: [0] = ownerId (int), [1] = startConstructed (bool), [2] = bottomLeftX (int), [3] = bottomLeftY (int).
        /// </summary>
        public void OnPhotonInstantiate(PhotonMessageInfo info)
        {
            object[] data = info.photonView != null ? info.photonView.InstantiationData : null;
            if (data != null && data.Length >= 1 && data[0] is int customOwner)
            {
                ownerId = customOwner;
            }
            else if (info.Sender != null && info.Sender.ActorNumber > 0)
            {
                ownerId = info.Sender.ActorNumber;
            }

            if (data != null && data.Length >= 2 && data[1] is bool constructedFlag)
            {
                isConstructed = constructedFlag;
                constructionProgress = isConstructed ? 1f : 0f;
                if (!isConstructed)
                {
                    currentHealth = Mathf.Max(1, Mathf.RoundToInt(MaxHealth * ConstructionStartHealthRatio));
                }
            }

            if (data != null && data.Length >= 4 && data[2] is int bx && data[3] is int by)
            {
                bottomLeftCell = new Vector2Int(bx, by);
            }

            RegisterFootprintAndBuilding();
            ApplyTeamColorAndConstructionVisual();
        }

        public void SetupPrefabReferences(
            BuildingData data,
            SpriteRenderer mainSr,
            GameObject ring,
            HealthBarView hb,
            Transform spawnTr,
            GameObject constrVis)
        {
            buildingData = data;
            mainSpriteRenderer = mainSr;
            selectionRing = ring;
            healthBar = hb;
            spawnPoint = spawnTr;
            constructionVisual = constrVis;
        }

        /// <summary>Editör kurulum aracı için: verilen modda ana sprite yerine kullanılacak bileşik görseli atar.</summary>
        public void SetupModeCompositeVisual(GameObject compositeRoot, GameMode mode)
        {
            modeCompositeVisual = compositeRoot;
            modeCompositeVisualMode = mode;
            compositeRenderers = null;
            compositeBaseColors = null;
            compositeRenderersOwner = null;
        }

        /// <summary>
        /// Azami canı (ve güncel canı) değiştirir. Sahibin gönderdiği senkron değerlerle TÜM client'larda çağrılır
        /// (ör. Wall.RPC_SetWallTier); kendi başına ağ mesajı göndermez.
        /// </summary>
        public void ApplyMaxHealthOverride(int newMaxHealth, int newCurrentHealth)
        {
            maxHealthOverride = Mathf.Max(1, newMaxHealth);
            if (IsAlive)
            {
                currentHealth = Mathf.Clamp(newCurrentHealth, 1, maxHealthOverride);
            }
            UpdateHealthBar();
            OnStateChanged?.Invoke(this);
        }

        /// <summary>
        /// Bileşik görselin parçalarının rengi / sprite'ı dışarıdan değiştiğinde (ör. duvar malzemesi yükseldi) çağrılır:
        /// temel renkler yeniden okunur ve inşa saydamlığı tekrar uygulanır.
        /// </summary>
        public void RefreshCompositeVisual()
        {
            compositeRenderers = null;
            compositeBaseColors = null;
            compositeRenderersOwner = null;
            ApplyCompositeVisualState();
        }

        /// <summary>Editör kurulum aracı için: başka bir mod için ek bileşik görsel ekler (aynı moddaki eski kayıt değiştirilir).</summary>
        public void SetupExtraModeCompositeVisual(GameObject compositeRoot, GameMode mode)
        {
            List<ModeCompositeVisual> list = new List<ModeCompositeVisual>();
            if (extraModeCompositeVisuals != null)
            {
                for (int i = 0; i < extraModeCompositeVisuals.Length; i++)
                {
                    if (extraModeCompositeVisuals[i].root != null && extraModeCompositeVisuals[i].mode != mode)
                        list.Add(extraModeCompositeVisuals[i]);
                }
            }
            if (compositeRoot != null)
            {
                list.Add(new ModeCompositeVisual { root = compositeRoot, mode = mode });
            }
            extraModeCompositeVisuals = list.ToArray();
            compositeRenderers = null;
            compositeBaseColors = null;
            compositeRenderersOwner = null;
        }

        public void SetThemeOverrides(string displayName, Sprite spriteOverride, Sprite iconOverride, float spriteScale = 1f)
        {
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                themedDisplayNameOverride = displayName;
            }
            if (spriteOverride != null)
            {
                themedSpriteOverride = spriteOverride;
            }
            if (iconOverride != null)
            {
                themedIconOverride = iconOverride;
            }
            themedSpriteScale = Mathf.Max(0.1f, spriteScale);
            ApplyTeamColorAndConstructionVisual();
        }

        public void InitializeForTest(BuildingData data, int ownerActorId, Vector2Int cell, bool constructed = true)
        {
            buildingData = data;
            ownerId = ownerActorId;
            bottomLeftCell = cell;
            isConstructed = constructed;
            constructionProgress = constructed ? 1f : 0f;
            int maxHp = data != null ? data.maxHealth : 400;
            // Online akışla aynı: inşa halindeki bina azami canın %20'siyle başlar
            currentHealth = constructed ? maxHp : Mathf.Max(1, Mathf.RoundToInt(maxHp * ConstructionStartHealthRatio));
            RegisterFootprintAndBuilding();
        }

        private void InitializeFromNetworkOrDefaults()
        {
            object[] data = photonView != null ? photonView.InstantiationData : null;
            if (data != null && data.Length >= 1 && data[0] is int customOwner)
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

            if (data == null || data.Length < 4)
            {
                Vector2Int centerCell = GridManager.Instance != null
                    ? GridManager.Instance.WorldToCell(transform.position)
                    : new Vector2Int(Mathf.FloorToInt(transform.position.x), Mathf.FloorToInt(transform.position.y));
                bottomLeftCell = new Vector2Int(
                    centerCell.x - Footprint.x / 2,
                    centerCell.y - Footprint.y / 2);
            }

            Vector2 spawnPos = spawnPoint != null ? (Vector2)spawnPoint.position : (Vector2)transform.position + new Vector2(0f, -Footprint.y * 0.6f);
            rallyPointWorld = spawnPos + new Vector2(0f, -1.5f);
        }

        private void RegisterFootprintAndBuilding()
        {
            if (!buildingsByOwner.TryGetValue(ownerId, out List<Building> list))
            {
                list = new List<Building>();
                buildingsByOwner[ownerId] = list;
            }
            if (!list.Contains(this))
                list.Add(this);

            if (GridManager.Instance != null && !footprintRegistered)
            {
                GridManager.Instance.SetFootprintBlocked(bottomLeftCell, Footprint, true);
                footprintRegistered = true;
                EvictLocalUnitsFromFootprint();
            }

            if (RTS.Fog.VisibilityService.Instance != null)
            {
                RTS.Fog.VisibilityService.Instance.RegisterBuilding(this);
            }
        }

        private void UnregisterFootprintAndBuilding()
        {
            if (buildingsByOwner.TryGetValue(ownerId, out List<Building> list))
            {
                list.Remove(this);
            }

            if (GridManager.Instance != null && footprintRegistered)
            {
                GridManager.Instance.SetFootprintBlocked(bottomLeftCell, Footprint, false);
                footprintRegistered = false;
            }

            if (RTS.Fog.VisibilityService.Instance != null)
            {
                RTS.Fog.VisibilityService.Instance.UnregisterBuilding(this);
            }

            if (HasAuthority && populationCapGranted && ResourceManager.Instance != null && buildingData != null)
            {
                ResourceManager.Instance.EconomyFor(ownerId, IsMine).AddPopulationCap(-buildingData.populationBonus);
                populationCapGranted = false;
            }
        }

        /// <summary>Hücre bu binanın footprint alanı içinde mi?</summary>
        public bool ContainsCell(Vector2Int cell)
        {
            Vector2Int fp = Footprint;
            return cell.x >= bottomLeftCell.x && cell.x < bottomLeftCell.x + fp.x &&
                   cell.y >= bottomLeftCell.y && cell.y < bottomLeftCell.y + fp.y;
        }

        /// <summary>
        /// Footprint'in üzerinde kalan (bu client'a ait) birimleri en yakın boş komşu hücreye yürütür.
        /// Aksi halde bina, üstünde duran birimleri içine hapsederdi.
        /// </summary>
        private void EvictLocalUnitsFromFootprint()
        {
            if (GridManager.Instance == null) return;

            EvictUnitsOfOwner(ResourceManager.LocalPlayerActorNumber);
            // VsAI: bot birimleri de bu makinede simüle edilir; bina onların üstüne kurulursa onlar da dışarı yürür
            if (TeamContext.IsVsAI) EvictUnitsOfOwner(TeamContext.BotTeam);
        }

        private void EvictUnitsOfOwner(int owner)
        {
            IReadOnlyList<Unit> localUnits = Unit.GetUnitsByOwner(owner);
            for (int i = 0; i < localUnits.Count; i++)
            {
                Unit u = localUnits[i];
                if (u == null || !u.IsAlive || !u.HasAuthority) continue;

                Vector2Int cell = u.GridCell;
                if (!ContainsCell(cell)) continue;

                UnitMovement mv = u.GetComponent<UnitMovement>();
                if (mv == null) continue;

                Vector2Int exitCell = GridManager.Instance.GetNearestWalkableAroundFootprint(bottomLeftCell, Footprint, cell);
                mv.MoveToCell(exitCell, changeUnitStateToMoving: false, reserveCell: true);
            }
        }

        /// <summary>
        /// Oyuncunun tüm binalarının üretim kuyruklarındaki birimlerin toplam nüfus yükü.
        /// </summary>
        public static int GetQueuedPopulation(int requestedOwnerId)
        {
            int total = 0;
            IReadOnlyList<Building> list = GetBuildingsByOwner(requestedOwnerId);
            for (int i = 0; i < list.Count; i++)
            {
                Building b = list[i];
                if (b == null || !b.IsAlive) continue;

                for (int q = 0; q < b.trainingQueue.Count; q++)
                {
                    UnitData uData = ResourceManager.Instance != null ? ResourceManager.Instance.GetUnitData(b.trainingQueue[q]) : null;
                    total += uData != null ? Mathf.Max(0, uData.populationCost) : 1;
                }
            }
            return total;
        }

        public static IReadOnlyList<Building> GetBuildingsByOwner(int requestedOwnerId)
        {
            if (buildingsByOwner.TryGetValue(requestedOwnerId, out List<Building> list))
                return list;
            return Array.Empty<Building>();
        }

        public static Building FindNearestTownCenter(int requestedOwnerId, Vector2 fromWorldPos)
        {
            IReadOnlyList<Building> list = GetBuildingsByOwner(requestedOwnerId);
            Building best = null;
            float bestDistSq = float.MaxValue;

            for (int i = 0; i < list.Count; i++)
            {
                Building b = list[i];
                if (b == null || !b.IsAlive || !b.IsConstructed || b.Data == null || !b.Data.isResourceDropOff)
                    continue;

                float dSq = ((Vector2)b.transform.position - fromWorldPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = b;
                }
            }
            return best;
        }

        /// <summary>
        /// Worker (WorkerGatherer) binanın yanına gelip inşa ettiğinde çağrılır (FAZ 4).
        /// </summary>
        public void AddConstructionWork(float deltaSeconds)
        {
            if (isConstructed || !IsAlive || !HasAuthority)
                return;

            float totalTime = buildingData != null ? Mathf.Max(1f, buildingData.constructionTime) : 8f;
            float previousProgress = constructionProgress;
            float nextProgress = Mathf.Clamp01(previousProgress + (deltaSeconds / totalTime));
            bool completedNow = nextProgress >= 1f;

            // Can, mevcut cana ilerleme farkı kadar eklenir: inşa sırasında alınan hasar korunur
            float hpGain = (nextProgress - previousProgress) * MaxHealth * (1f - ConstructionStartHealthRatio) + constructionHpRemainder;
            int hpGainInt = completedNow ? Mathf.RoundToInt(hpGain) : Mathf.FloorToInt(hpGain);
            constructionHpRemainder = completedNow ? 0f : hpGain - hpGainInt;
            int targetHp = Mathf.Clamp(currentHealth + hpGainInt, 1, MaxHealth);

            // Sahibi durumu yerelde hemen uygular; diğer client'lara her karede değil aralıklarla yayınlar
            ApplyConstructionState(nextProgress, targetHp, completedNow);

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null &&
                (completedNow || Time.unscaledTime >= nextConstructionSyncTime))
            {
                nextConstructionSyncTime = Time.unscaledTime + ConstructionSyncInterval;
                photonView.RPC(nameof(RPC_SyncConstruction), RpcTarget.Others, nextProgress, targetHp, completedNow);
            }
        }

        /// <summary>
        /// [PunRPC] Binanın sahibi tarafından tetiklenir ve diğer client'larda (RpcTarget.Others) çalışır.
        /// İnşa yüzdesini, canını ve tamamlanma durumunu senkronlar.
        /// </summary>
        [PunRPC]
        private void RPC_SyncConstruction(float progress, int syncedHealth, bool completed)
        {
            ApplyConstructionState(progress, syncedHealth, completed);
        }

        private void ApplyConstructionState(float progress, int syncedHealth, bool completed)
        {
            constructionProgress = progress;
            bool healthChanged = currentHealth != syncedHealth;
            currentHealth = syncedHealth;
            bool wasConstructed = isConstructed;
            isConstructed = isConstructed || completed;

            ApplyTeamColorAndConstructionVisual();
            UpdateHealthBar();

            if (!wasConstructed && isConstructed)
            {
                if (GridManager.Instance != null)
                {
                    GridManager.Instance.SetFootprintBlocked(bottomLeftCell, Footprint, true);
                    footprintRegistered = true;
                }
                GrantPopulationBonusIfMine();
                OnBuildingCompleted?.Invoke(this);
            }

            int pct = Mathf.RoundToInt(constructionProgress * 100f);
            if (healthChanged || pct != lastNotifiedConstructionPct || wasConstructed != isConstructed)
            {
                lastNotifiedConstructionPct = pct;
                OnStateChanged?.Invoke(this);
            }
        }

        private void GrantPopulationBonusIfMine()
        {
            if (HasAuthority && !populationCapGranted && ResourceManager.Instance != null && buildingData != null && buildingData.populationBonus > 0)
            {
                ResourceManager.Instance.EconomyFor(ownerId, IsMine).AddPopulationCap(buildingData.populationBonus);
                populationCapGranted = true;
            }
        }

        /// <summary>
        /// GameCommands.RequestTrainUnit tarafından doğrulandıktan sonra çağrılır (FAZ 4).
        /// </summary>
        public bool EnqueueUnitTraining(UnitType unitType)
        {
            if (!HasAuthority || !isConstructed || trainingQueue.Count >= MaxTrainingQueueSize)
                return false;

            UnitData uData = ResourceManager.Instance != null ? ResourceManager.Instance.GetUnitData(unitType) : null;
            if (uData == null)
                return false;

            trainingQueue.Add(unitType);
            if (trainingQueue.Count == 1)
            {
                currentTrainDuration = Mathf.Max(0.5f, uData.trainingTime);
                currentTrainTimer = currentTrainDuration;
            }

            OnQueueChanged?.Invoke(this);
            return true;
        }

        public void SetRallyPoint(Vector2 worldPos)
        {
            if (!IsMine) return;
            hasRallyPoint = true;
            rallyPointWorld = worldPos;
        }

        private void TickUnitTrainingQueue()
        {
            if (trainingQueue.Count == 0)
                return;

            currentTrainTimer -= Time.deltaTime;
            if (currentTrainTimer > 0f)
                return;

            UnitType readyType = trainingQueue[0];
            UnitData uData = ResourceManager.Instance != null ? ResourceManager.Instance.GetUnitData(readyType) : null;

            // Nüfus doluysa yer açılana kadar beklet (sahibin takım ekonomisine göre)
            TeamEconomy eco = ResourceManager.Instance != null ? ResourceManager.Instance.EconomyFor(ownerId, IsMine) : null;
            if (eco != null && uData != null &&
                eco.CurrentPopulation + uData.populationCost > eco.MaxPopulation)
            {
                currentTrainTimer = 0.5f;
                return;
            }

            trainingQueue.RemoveAt(0);
            SpawnTrainedUnit(readyType, uData);

            if (trainingQueue.Count > 0)
            {
                UnitData nextData = ResourceManager.Instance != null ? ResourceManager.Instance.GetUnitData(trainingQueue[0]) : null;
                currentTrainDuration = nextData != null ? Mathf.Max(0.5f, nextData.trainingTime) : 4f;
                currentTrainTimer = currentTrainDuration;
            }
            else
            {
                currentTrainTimer = 0f;
            }

            OnQueueChanged?.Invoke(this);
        }

        private void SpawnTrainedUnit(UnitType unitType, UnitData uData)
        {
            Vector2 desiredWorld = spawnPoint != null
                ? (Vector2)spawnPoint.position
                : new Vector2(bottomLeftCell.x + Footprint.x * 0.5f, bottomLeftCell.y - 0.5f);

            Vector2Int spawnCell = GridManager.Instance != null
                ? GridManager.Instance.GetNearestWalkableAroundFootprint(bottomLeftCell, Footprint, GridManager.Instance.WorldToCell(desiredWorld))
                : new Vector2Int(bottomLeftCell.x, bottomLeftCell.y - 1);

            Vector2 finalSpawnWorld = GridManager.Instance != null
                ? GridManager.Instance.CellToWorld(spawnCell)
                : desiredWorld;

            string prefabPath = uData != null && !string.IsNullOrEmpty(uData.resourcePrefabPath)
                ? uData.resourcePrefabPath
                : $"Units/{unitType}";

            GameObject spawnedGo = null;
            if (PhotonNetwork.InRoom)
            {
                spawnedGo = PhotonNetwork.Instantiate(
                    prefabPath,
                    new Vector3(finalSpawnWorld.x, finalSpawnWorld.y, 0f),
                    Quaternion.identity,
                    0,
                    new object[] { ownerId });
            }
            else
            {
                GameObject prefab = UnityEngine.Resources.Load<GameObject>(prefabPath);
                if (prefab != null)
                {
                    spawnedGo = Instantiate(prefab, new Vector3(finalSpawnWorld.x, finalSpawnWorld.y, 0f), Quaternion.identity);
                }
            }

            if (spawnedGo != null)
            {
                RTS.Stats.PlayerStatsTracker.NotifyUnitTrained(ownerId);
            }

            if (spawnedGo != null)
            {
                UnitMovement mv = spawnedGo.GetComponent<UnitMovement>();
                if (mv != null)
                {
                    if (hasRallyPoint)
                    {
                        mv.MoveToWorldPosition(rallyPointWorld);
                    }
                    else
                    {
                        // Rally noktası yoksa doğum hücresini (doluysa en yakın boş hücreyi) rezerve et;
                        // aksi halde arka arkaya eğitilen birimler aynı hücrede üst üste kalırdı.
                        mv.MoveToCell(spawnCell, changeUnitStateToMoving: false, reserveCell: true);
                    }
                }
            }
        }

        /// <summary>
        /// Kural 4: Saldıranın client'ı bu metodu çağırarak hedef binanın sahibine RPC ile hasar isteği yollar.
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
        /// [PunRPC] Binanın SAHİBİ olan client üzerinde çalışır (Kural 4).
        /// Hasarı uygular, tüm client'lara yayar ve bina yıkıldıysa MatchManager'ı bilgilendirip binayı yok eder.
        /// </summary>
        [PunRPC]
        private void RPC_RequestDamageOnOwner(int damageAmount)
        {
            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && !photonView.AmOwner)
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
                if (RTS.Networking.MatchManager.Instance != null)
                {
                    RTS.Networking.MatchManager.Instance.NotifyBuildingDestroyed(this);
                }

                if (PhotonNetwork.InRoom && photonView != null && photonView.IsMine)
                {
                    PhotonNetwork.Destroy(gameObject);
                }
                else
                {
                    Destroy(gameObject);
                }
            }
        }

        /// <summary>
        /// [PunRPC] Binanın sahibi tarafından tetiklenir ve odadaki TÜM client'larda (RpcTarget.All) çalışır.
        /// </summary>
        [PunRPC]
        private void RPC_SyncHealth(int syncedHealth)
        {
            currentHealth = syncedHealth;
            UpdateHealthBar();
            OnStateChanged?.Invoke(this);

            if (currentHealth <= 0 && RTS.Networking.MatchManager.Instance != null)
            {
                RTS.Networking.MatchManager.Instance.NotifyBuildingDestroyed(this);
            }
        }

        // =====================================================================
        // Sahip tarafından değiştirilen can (yangın hasarı, tamir)
        // =====================================================================

        private bool healthSyncPending;

        /// <summary>
        /// Canı sahibin client'ında değiştirir; diğer client'lara RPC_SyncHealth ile en fazla 0.25 sn'de bir yayar
        /// (forceSync: hemen). Ertelenen son değer Update'te gönderilir, böylece uzak client'lar eski canda kalmaz.
        /// </summary>
        private void SetHealthAuthoritative(int newHealth, bool forceSync)
        {
            newHealth = Mathf.Clamp(newHealth, 0, MaxHealth);
            if (newHealth == currentHealth) return;

            currentHealth = newHealth;
            UpdateHealthBar();
            OnStateChanged?.Invoke(this);

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null)
            {
                healthSyncPending = true;
                if (forceSync) nextHealthSyncTime = 0f;
                FlushPendingHealthSync();
            }
        }

        private void FlushPendingHealthSync()
        {
            if (!healthSyncPending || Time.unscaledTime < nextHealthSyncTime) return;
            healthSyncPending = false;
            nextHealthSyncTime = Time.unscaledTime + HealthSyncInterval;
            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null)
            {
                photonView.RPC(nameof(RPC_SyncHealth), RpcTarget.Others, currentHealth);
            }
        }

        /// <summary>
        /// DisasterManager yanan binanın sahibinin client'ında her karede çağırır: bina saniyede azami canının %1.5'i kadar
        /// can kaybeder ama %25'in altına inmez (BuildingMaintenanceRules.HealthAfterFire).
        /// </summary>
        public void ApplyFireDamage(float deltaSeconds)
        {
            if (!HasAuthority || !IsAlive || !isOnFire || deltaSeconds <= 0f) return;

            fireDamageRemainder += BuildingMaintenanceRules.FireDamageFor(MaxHealth, deltaSeconds);
            int damage = Mathf.FloorToInt(fireDamageRemainder);
            if (damage <= 0) return;

            int next = BuildingMaintenanceRules.HealthAfterFire(currentHealth, MaxHealth, damage);
            // Taban cana inildiyse biriken hasar silinir (aksi halde sınırsız birikirdi)
            fireDamageRemainder = next == currentHealth ? 0f : fireDamageRemainder - damage;
            SetHealthAuthoritative(next, forceSync: false);
        }

        // =====================================================================
        // Bakım: tamir ve yıkım (tek işçi; GameCommands.RequestRepair / RequestDemolish doğrular ve öder)
        // =====================================================================

        private int lastNotifiedMaintenancePct = -1;

        /// <summary>
        /// Bakım işini başlatır (WorkerGatherer.StartMaintenance çağırır). Tamir ücreti çağıran tarafından ödenmiş olmalıdır
        /// (<paramref name="paidRepairCost"/>; iş yarıda kalırsa yapılmamış kısmı iade edilir).
        /// </summary>
        public bool BeginMaintenance(BuildingMaintenanceJob job, WorkerGatherer worker, ResourceCost paidRepairCost)
        {
            if (!HasAuthority || !IsAlive || !isConstructed || job == BuildingMaintenanceJob.None || worker == null || HasMaintenanceJob)
                return false;

            float constructionTime = buildingData != null ? buildingData.constructionTime : 8f;
            maintenanceJob = job;
            maintenanceWorker = worker;
            maintenanceWorkerArrived = false;
            maintenanceProgress = 0f;
            lastNotifiedMaintenancePct = -1;

            if (job == BuildingMaintenanceJob.Repair)
            {
                repairHealthToAdd = Mathf.Max(0, MaxHealth - currentHealth);
                repairHealthApplied = 0;
                repairPaid = paidRepairCost;
                maintenanceDuration = BuildingMaintenanceRules.GetRepairSeconds(constructionTime, currentHealth, MaxHealth);
            }
            else
            {
                repairHealthToAdd = 0;
                repairHealthApplied = 0;
                repairPaid = new ResourceCost(0, 0, 0);
                maintenanceDuration = BuildingMaintenanceRules.GetDemolishSeconds(constructionTime);
            }

            OnMaintenanceChanged?.Invoke(this);
            OnStateChanged?.Invoke(this);
            return true;
        }

        /// <summary>Bakım işçisi binaya ulaştı (iş süresi bundan sonra işler).</summary>
        public void NotifyMaintenanceWorkerArrived(WorkerGatherer worker)
        {
            if (!HasMaintenanceJob || worker != maintenanceWorker || maintenanceWorkerArrived) return;
            maintenanceWorkerArrived = true;
            OnMaintenanceChanged?.Invoke(this);
            OnStateChanged?.Invoke(this);
        }

        /// <summary>
        /// Bakım işçisi binanın yanında çalışırken her karede çağırır. İş bittiyse (veya bu işçi artık bu işte değilse)
        /// true döner. Tamir: can ilerlemeyle orantılı eklenir. Yıkım: bitince %50 iade edilir ve bina kaldırılır.
        /// </summary>
        public bool AddMaintenanceWork(WorkerGatherer worker, float deltaSeconds)
        {
            if (!HasMaintenanceJob || worker != maintenanceWorker || !HasAuthority || !IsAlive)
                return true;

            maintenanceWorkerArrived = true;
            maintenanceProgress = Mathf.Clamp01(maintenanceProgress + Mathf.Max(0f, deltaSeconds) / Mathf.Max(0.1f, maintenanceDuration));
            bool done = maintenanceProgress >= 1f;

            if (maintenanceJob == BuildingMaintenanceJob.Repair)
            {
                int target = BuildingMaintenanceRules.RepairHealthApplied(repairHealthToAdd, maintenanceProgress);
                int delta = target - repairHealthApplied;
                if (delta > 0)
                {
                    repairHealthApplied = target;
                    SetHealthAuthoritative(Mathf.Min(MaxHealth, currentHealth + delta), forceSync: done);
                }

                if (done)
                {
                    EndMaintenance(refundRepair: false);
                    return true;
                }
            }
            else if (done)
            {
                CompleteDemolition();
                return true;
            }

            int pct = Mathf.FloorToInt(maintenanceProgress * 100f);
            if (pct != lastNotifiedMaintenancePct)
            {
                lastNotifiedMaintenancePct = pct;
                OnStateChanged?.Invoke(this);
            }
            return false;
        }

        /// <summary>
        /// Bakım işini iptal eder (işçi başka işe geçti / öldü, oyuncu "İptal" dedi). Tamirde yapılmamış kısmın ücreti iade
        /// edilir; yıkımda bina olduğu gibi kalır. worker verilirse yalnızca o işçinin işiyse iptal edilir.
        /// </summary>
        public void CancelMaintenance(WorkerGatherer worker = null)
        {
            if (!HasMaintenanceJob) return;
            if (worker != null && worker != maintenanceWorker) return;
            EndMaintenance(refundRepair: true);
        }

        /// <summary>İşçi ölmüş / başka işe geçmiş ama binaya haber vermemişse iş kendiliğinden iptal edilir.</summary>
        private void ValidateMaintenanceWorker()
        {
            if (!HasMaintenanceJob) return;
            if (maintenanceWorker == null || !maintenanceWorker.IsTargetingMaintenance(this))
            {
                EndMaintenance(refundRepair: true);
            }
        }

        private void EndMaintenance(bool refundRepair)
        {
            if (!HasMaintenanceJob) return;

            if (refundRepair && maintenanceJob == BuildingMaintenanceJob.Repair && HasAuthority && ResourceManager.Instance != null)
            {
                ResourceCost refund = BuildingMaintenanceRules.GetRepairCancelRefund(repairPaid, maintenanceProgress);
                if (!refund.IsZero)
                {
                    ResourceManager.Instance.EconomyFor(ownerId, IsMine).Add(refund.Wood, refund.Food, refund.Gold);
                }
            }

            WorkerGatherer worker = maintenanceWorker;
            ResetMaintenanceState();
            if (worker != null) worker.NotifyMaintenanceEnded(this);

            OnMaintenanceChanged?.Invoke(this);
            OnStateChanged?.Invoke(this);
        }

        private void ResetMaintenanceState()
        {
            maintenanceJob = BuildingMaintenanceJob.None;
            maintenanceWorker = null;
            maintenanceWorkerArrived = false;
            maintenanceProgress = 0f;
            repairHealthToAdd = 0;
            repairHealthApplied = 0;
            repairPaid = new ResourceCost(0, 0, 0);
            lastNotifiedMaintenancePct = -1;
        }

        /// <summary>Yıkım bitti: kurulum maliyetinin %50'si sahibin takım ekonomisine iade edilir ve bina kaldırılır.</summary>
        private void CompleteDemolition()
        {
            ResourceCost refund = DemolishRefund;
            WorkerGatherer worker = maintenanceWorker;
            isDemolished = true;
            ResetMaintenanceState();

            if (ResourceManager.Instance != null && !refund.IsZero)
            {
                ResourceManager.Instance.EconomyFor(ownerId, IsMine).Add(refund.Wood, refund.Food, refund.Gold);
            }

            if (worker != null) worker.NotifyMaintenanceEnded(this);
            OnMaintenanceChanged?.Invoke(this);
            OnDemolished?.Invoke(this, refund);

            if (PhotonNetwork.InRoom && photonView != null && photonView.IsMine)
            {
                PhotonNetwork.Destroy(gameObject);
            }
            else
            {
                Destroy(gameObject);
            }
        }

        public void SetSelected(bool selected)
        {
            isSelected = selected && isVisibleInFog;
            if (selectionRing != null)
            {
                selectionRing.SetActive(isSelected);
            }
        }

        public void SetFogVisibility(bool visible)
        {
            if (IsMine)
            {
                visible = true;
            }

            isVisibleInFog = visible;
            bool composite = UsesCompositeVisual;
            if (mainSpriteRenderer != null) mainSpriteRenderer.enabled = visible && !composite;
            SetCompositeVisualsActive(visible);
            if (constructionVisual != null) constructionVisual.SetActive(visible && !isConstructed);
            if (healthBar != null) healthBar.SetFogVisibility(visible);
            if (!visible && selectionRing != null) selectionRing.SetActive(false);
            if (fireVisual != null) fireVisual.SetVisible(visible);
        }

        // =====================================================================
        // Yangın felaketi
        // =====================================================================

        /// <summary>
        /// Binanın sahibi (DisasterManager) tarafından çağrılır; yangın durumu odadaki tüm client'lara yayılır
        /// ki rakip de (sis izin verdiği sürece) yanan binayı görebilsin.
        /// </summary>
        public void SetOnFire(bool onFire)
        {
            if (!HasAuthority || isOnFire == onFire) return;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null)
            {
                photonView.RPC(nameof(RPC_SetFireState), RpcTarget.All, onFire);
            }
            else
            {
                RPC_SetFireState(onFire);
            }
        }

        /// <summary>
        /// [PunRPC] Binanın sahibi tarafından tetiklenir ve TÜM client'larda (RpcTarget.All) çalışır.
        /// Alev görselini açar / kapatır.
        /// </summary>
        [PunRPC]
        private void RPC_SetFireState(bool onFire)
        {
            if (isOnFire == onFire) return;
            isOnFire = onFire;
            fireDamageRemainder = 0f;

            if (onFire)
            {
                if (fireVisual == null)
                {
                    fireVisual = BuildingFireVisual.Create(this);
                }
                if (fireVisual != null) fireVisual.SetVisible(isVisibleInFog);
            }
            else if (fireVisual != null)
            {
                Destroy(fireVisual.gameObject);
                fireVisual = null;
            }

            OnFireStateChanged?.Invoke(this);
            OnStateChanged?.Invoke(this);
        }

        /// <summary>Söndürme yapan işçi (WorkerGatherer) her karede çağırır.</summary>
        public void ReportExtinguishWork()
        {
            if (isOnFire)
            {
                lastExtinguishWorkTime = Time.time;
            }
        }

        private void ApplyTeamColorAndConstructionVisual()
        {
            Color teamColor = TeamColorHelper.GetColor(ownerId);
            if (mainSpriteRenderer != null)
            {
                Sprite targetSprite = themedSpriteOverride != null
                    ? themedSpriteOverride
                    : (buildingData != null ? buildingData.sprite : null);
                if (targetSprite != null)
                {
                    mainSpriteRenderer.sprite = targetSprite;
                }
                mainSpriteRenderer.drawMode = SpriteDrawMode.Sliced;
                float scale = Mathf.Max(0.1f, themedSpriteScale);
                mainSpriteRenderer.size = new Vector2(Footprint.x * scale, Footprint.y * scale);

                Color baseCol = Color.white;
                if (!isConstructed)
                {
                    baseCol.a = Mathf.Lerp(0.45f, 0.9f, constructionProgress);
                }
                mainSpriteRenderer.color = baseCol;
                mainSpriteRenderer.enabled = isVisibleInFog && !UsesCompositeVisual;
            }

            ApplyCompositeVisualState();

            if (selectionRing != null)
            {
                SpriteRenderer ringSr = selectionRing.GetComponent<SpriteRenderer>();
                if (ringSr != null)
                {
                    Color rc = teamColor;
                    rc.a = 0.65f;
                    ringSr.color = rc;
                }
            }

            if (constructionVisual != null)
            {
                constructionVisual.SetActive(isVisibleInFog && !isConstructed);
            }
        }

        /// <summary>
        /// Bileşik görseli moda ve sise göre açar / kapatır; inşa sırasında ana sprite ile aynı saydamlığı uygular
        /// (parçaların kendi renkleri korunur, ör. siyah maden girişi siyah kalır).
        /// </summary>
        private void ApplyCompositeVisualState()
        {
            SetCompositeVisualsActive(isVisibleInFog);

            GameObject active = ActiveCompositeVisual;
            if (active == null) return;

            if (compositeRenderers == null || compositeRenderersOwner != active)
            {
                compositeRenderersOwner = active;
                compositeRenderers = active.GetComponentsInChildren<SpriteRenderer>(true);
                compositeBaseColors = new Color[compositeRenderers.Length];
                for (int i = 0; i < compositeRenderers.Length; i++)
                {
                    compositeBaseColors[i] = compositeRenderers[i] != null ? compositeRenderers[i].color : Color.white;
                }
            }

            float alphaFactor = isConstructed ? 1f : Mathf.Lerp(0.45f, 0.9f, constructionProgress);
            for (int i = 0; i < compositeRenderers.Length; i++)
            {
                SpriteRenderer sr = compositeRenderers[i];
                if (sr == null) continue;
                Color c = compositeBaseColors[i];
                c.a *= alphaFactor;
                sr.color = c;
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

            if (spawnPoint == null)
            {
                Transform spTr = transform.Find("SpawnPoint");
                if (spTr != null) spawnPoint = spTr;
            }

            if (constructionVisual == null)
            {
                Transform cvTr = transform.Find("ConstructionVisual");
                if (cvTr != null) constructionVisual = cvTr.gameObject;
            }

            if (healthBar == null)
                healthBar = GetComponentInChildren<HealthBarView>(true);
        }
    }
}

