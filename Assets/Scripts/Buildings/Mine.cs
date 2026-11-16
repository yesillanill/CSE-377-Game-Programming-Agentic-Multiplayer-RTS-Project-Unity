using System;
using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using RTS.Localization;
using RTS.Resources;
using RTS.Units;
using TMPro;
using UnityEngine;

namespace RTS.Buildings
{
    /// <summary>Madendeki işçinin durumu (tüm client'lara RPC ile yayılır).</summary>
    public enum MineWorkerState : byte
    {
        /// <summary>Madene işçi atanmamış.</summary>
        None = 0,
        /// <summary>İşçi atandı, madene yürüyor.</summary>
        Assigned = 1,
        /// <summary>İşçi maden girişinde çalışıyor; maden altın üretiyor.</summary>
        Working = 2
    }

    /// <summary>
    /// Maden binasının (BuildingType.Mine) davranışı: tek işçi ataması / kaldırılması ve işçi çalıştığı sürece
    /// belirli aralıklarla (MineRules.CycleSeconds) sahibin ekonomisine altın eklenmesi.
    ///
    /// Ağ modeli: Ekonomi yereldir (ResourceManager), bu yüzden üretimi yalnızca binanın sahibinin client'ı yapar.
    /// İşçi durumu (yok / yolda / çalışıyor) diğer client'lara Building'in PhotonView'ı üzerinden RPC ile yayılır;
    /// böylece rakip de (sis izin verdiği sürece) madenin çalıştığını görür.
    ///
    /// Görsel parçalar (çalışma göstergesi, "+altın" yazısı) prefab'da hazır bulunur; çalışma zamanında obje oluşturulmaz.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Building))]
    public class Mine : MonoBehaviourPun
    {
        [Header("Prefab'daki Hazır Alt Objeler")]
        [Tooltip("İşçi çalışırken madenin üstünde salınan altın göstergesi.")]
        [SerializeField] private SpriteRenderer workingIndicator;
        [Tooltip("Her üretim turunda madenin üstünde yükselen \"+X Gold\" yazısı.")]
        [SerializeField] private TextMeshPro goldPopup;

        private const float PopupDuration = 0.9f;
        private const float PopupRise = 0.7f;

        private static readonly List<Mine> allMines = new List<Mine>();

        /// <summary>Bir madenin işçi durumu değiştiğinde (tüm client'larda) tetiklenir.</summary>
        public static event Action<Mine> OnMineStateChanged;

        /// <summary>Madenin bir üretim turu tamamlandığında (yalnızca sahibin client'ında) tetiklenir: (maden, altın).</summary>
        public static event Action<Mine, int> OnGoldProduced;

        private Building building;
        private WorkerGatherer assignedWorker; // Yalnızca sahibin client'ında anlamlıdır
        private MineWorkerState workerState = MineWorkerState.None;
        private float productionTimer;

        private Vector3 indicatorBaseLocalPos;
        private Vector3 popupBaseLocalPos;
        private Coroutine popupRoutine;

        public static IReadOnlyList<Mine> All => allMines;

        public Building Building => building;
        public bool IsMine => building != null && building.IsMine;
        /// <summary>Bu client madeni simüle eder mi (çok oyunculu: IsMine; VsAI: bot madenleri de)? Bkz. TeamContext.</summary>
        public bool HasAuthority => building != null && building.HasAuthority;
        public int OwnerId => building != null ? building.OwnerId : -1;

        /// <summary>Maden kurulmuş ve ayakta mı? (İnşa halindeki madene işçi atanamaz.)</summary>
        public bool IsOperational => building != null && building.IsAlive && building.IsConstructed;

        public MineWorkerState WorkerState => workerState;
        public bool HasWorker => workerState != MineWorkerState.None;
        public int WorkerCount => HasWorker ? 1 : 0;
        public bool IsProducing => workerState == MineWorkerState.Working && IsOperational;
        public WorkerGatherer AssignedWorker => assignedWorker;

        /// <summary>Sıradaki altın ödemesine kadarki ilerleme (0-1). Yalnızca sahibin client'ında anlamlıdır.</summary>
        public float ProductionProgress01 => IsProducing ? MineRules.Progress01(productionTimer) : 0f;

        /// <summary>Sıradaki altın ödemesine kalan süre (saniye).</summary>
        public float SecondsUntilNextGold => IsProducing ? Mathf.Max(0f, MineRules.CycleSeconds - productionTimer) : 0f;

        private bool IsNetworked => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.ViewID != 0;

        private void Awake()
        {
            building = GetComponent<Building>();

            if (workingIndicator != null)
            {
                indicatorBaseLocalPos = workingIndicator.transform.localPosition;
                workingIndicator.gameObject.SetActive(false);
            }

            if (goldPopup != null)
            {
                popupBaseLocalPos = goldPopup.transform.localPosition;
                goldPopup.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (!allMines.Contains(this)) allMines.Add(this);
        }

        private void Start()
        {
            // Çalışma göstergesi aktif temanın altın sprite'ını kullanır (Medieval: altın kayası, Sci-Fi: kristal)
            ThemeData theme = GameModeController.CurrentTheme;
            Sprite goldSprite = theme != null ? theme.GetResourceSprite(ResourceType.Gold) : null;
            if (workingIndicator != null && goldSprite != null)
            {
                Vector2 oldSize = workingIndicator.sprite != null ? (Vector2)workingIndicator.sprite.bounds.size : Vector2.zero;
                Vector3 oldScale = workingIndicator.transform.localScale;
                workingIndicator.sprite = goldSprite;

                // Yeni sprite eskisiyle aynı dünya boyutunda görünsün
                Vector2 newSize = goldSprite.bounds.size;
                if (oldSize.x > 0.0001f && newSize.x > 0.0001f)
                {
                    float k = oldSize.x / newSize.x;
                    workingIndicator.transform.localScale = new Vector3(oldScale.x * k, oldScale.y * k, oldScale.z);
                }
            }
        }

        private void OnDisable()
        {
            allMines.Remove(this);
        }

        private void OnDestroy()
        {
            allMines.Remove(this);

            // Maden yıkıldı: içindeki işçi serbest kalır
            WorkerGatherer worker = assignedWorker;
            assignedWorker = null;
            if (worker != null)
            {
                worker.NotifyMineLost(this);
            }
        }

        private void Update()
        {
            if (HasAuthority)
            {
                ValidateAssignedWorker();

                if (IsProducing)
                {
                    productionTimer += Time.deltaTime;
                    float cycle = MineRules.CycleSeconds;
                    if (productionTimer >= cycle)
                    {
                        productionTimer -= cycle;
                        ProduceGold();
                    }
                }
                else
                {
                    productionTimer = 0f;
                }
            }

            UpdateWorkingIndicator();
        }

        // =====================================================================
        // İşçi atama / kaldırma (yalnızca sahibin client'ı)
        // =====================================================================

        /// <summary>İşçi bu madene atanabilir mi? (Kendi kurulmuş madenimiz ve madende başka işçi yoksa.)</summary>
        public bool CanAcceptWorker(WorkerGatherer worker)
        {
            if (worker == null || !HasAuthority || !IsOperational) return false;
            ValidateAssignedWorker();
            return assignedWorker == null || assignedWorker == worker;
        }

        /// <summary>
        /// İşçiyi madene ayırır (WorkerGatherer.StartMineWork çağırır). Madende başka işçi varsa false döner.
        /// </summary>
        public bool TryReserve(WorkerGatherer worker)
        {
            if (!CanAcceptWorker(worker)) return false;

            assignedWorker = worker;
            if (workerState == MineWorkerState.None)
            {
                SetWorkerState(MineWorkerState.Assigned);
            }
            return true;
        }

        /// <summary>Atanan işçi maden girişine ulaştı: üretim başlar.</summary>
        public void NotifyWorkerArrived(WorkerGatherer worker)
        {
            if (worker == null || worker != assignedWorker) return;
            if (workerState != MineWorkerState.Working)
            {
                productionTimer = 0f;
                SetWorkerState(MineWorkerState.Working);
            }
        }

        /// <summary>İşçi madeni bıraktı (başka iş, ölüm, oyuncu komutu): maden boşalır ve üretim durur.</summary>
        public void Release(WorkerGatherer worker)
        {
            if (worker == null || worker != assignedWorker) return;
            assignedWorker = null;
            productionTimer = 0f;
            SetWorkerState(MineWorkerState.None);
        }

        /// <summary>Oyuncu "Remove Worker" dedi: işçi madenden çıkarılır ve girişin önünde boşta bekler.</summary>
        public bool RemoveWorker()
        {
            if (!HasAuthority) return false;
            ValidateAssignedWorker();

            WorkerGatherer worker = assignedWorker;
            if (worker == null) return false;

            worker.StopMineWork();
            // StopMineWork Release'i çağırır; yine de durum kesin olarak temizlensin
            Release(worker);
            return true;
        }

        /// <summary>İşçi öldüyse / başka işe geçtiyse ataması kendiliğinden düşer.</summary>
        private void ValidateAssignedWorker()
        {
            if (assignedWorker == null)
            {
                if (workerState != MineWorkerState.None)
                {
                    productionTimer = 0f;
                    SetWorkerState(MineWorkerState.None);
                }
                return;
            }

            if (!assignedWorker.isActiveAndEnabled || !assignedWorker.IsTargetingMine(this))
            {
                assignedWorker = null;
                productionTimer = 0f;
                SetWorkerState(MineWorkerState.None);
            }
        }

        // =====================================================================
        // Üretim
        // =====================================================================

        private void ProduceGold()
        {
            int amount = MineRules.GoldPerCycle;
            if (amount <= 0) return;

            if (ResourceManager.Instance != null)
            {
                // Altın madenin sahibinin takım ekonomisine yazılır (VsAI botu kendi ekonomisini doldurur)
                ResourceManager.Instance.EconomyFor(OwnerId, IsMine).Add(ResourceType.Gold, amount);
            }
            if (IsMine)
            {
                RTS.Stats.PlayerStatsTracker.NotifyResourceGathered(ResourceType.Gold, amount);
                ShowGoldPopup(amount);
            }
            OnGoldProduced?.Invoke(this, amount);
        }

        // =====================================================================
        // Ağ senkronizasyonu
        // =====================================================================

        private void SetWorkerState(MineWorkerState state)
        {
            if (workerState == state) return;

            // Sahibin client'ında hemen uygulanır, diğerlerine RPC ile yayılır
            ApplyWorkerState(state);

            if (IsNetworked && photonView.IsMine)
            {
                photonView.RPC(nameof(RPC_SetMineWorkerState), RpcTarget.Others, (byte)state);
            }
        }

        /// <summary>
        /// [PunRPC] Madenin sahibi tarafından tetiklenir ve diğer client'larda (RpcTarget.Others) çalışır.
        /// </summary>
        [PunRPC]
        private void RPC_SetMineWorkerState(byte state)
        {
            ApplyWorkerState((MineWorkerState)state);
        }

        private void ApplyWorkerState(MineWorkerState state)
        {
            if (workerState == state) return;
            workerState = state;
            UpdateWorkingIndicator();
            OnMineStateChanged?.Invoke(this);
        }

        // =====================================================================
        // Görseller (prefab'da hazır olan alt objeler)
        // =====================================================================

        private void UpdateWorkingIndicator()
        {
            if (workingIndicator == null) return;

            bool show = IsProducing && building != null && building.IsVisibleInFog;
            if (workingIndicator.gameObject.activeSelf != show)
            {
                workingIndicator.gameObject.SetActive(show);
            }

            if (show)
            {
                float bob = Mathf.Sin(Time.time * 4f) * 0.06f;
                workingIndicator.transform.localPosition = indicatorBaseLocalPos + new Vector3(0f, bob, 0f);
            }
        }

        private void ShowGoldPopup(int amount)
        {
            if (goldPopup == null || building == null || !building.IsVisibleInFog) return;

            if (popupRoutine != null)
            {
                StopCoroutine(popupRoutine);
            }
            popupRoutine = StartCoroutine(AnimateGoldPopup(amount));
        }

        private IEnumerator AnimateGoldPopup(int amount)
        {
            Transform tr = goldPopup.transform;
            Color baseColor = goldPopup.color;
            baseColor.a = 1f;

            goldPopup.text = $"+{amount} {Loc.T("Gold")}";
            goldPopup.color = baseColor;
            tr.localPosition = popupBaseLocalPos;
            goldPopup.gameObject.SetActive(true);

            float elapsed = 0f;
            while (elapsed < PopupDuration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / PopupDuration);
                tr.localPosition = popupBaseLocalPos + new Vector3(0f, t * PopupRise, 0f);
                goldPopup.color = new Color(baseColor.r, baseColor.g, baseColor.b, 1f - t * t);
                yield return null;
            }

            goldPopup.gameObject.SetActive(false);
            tr.localPosition = popupBaseLocalPos;
            popupRoutine = null;
        }

        /// <summary>Editör kurulum aracı (RTSMineSetupTools) prefab'ı oluştururken alt obje referanslarını bağlar.</summary>
        public void SetupPrefabReferences(SpriteRenderer indicator, TextMeshPro popup)
        {
            workingIndicator = indicator;
            goldPopup = popup;
        }

        // =====================================================================
        // Sorgular
        // =====================================================================

        public static Mine FromBuilding(Building b)
        {
            return b != null ? b.GetComponent<Mine>() : null;
        }

        /// <summary>
        /// Madene atanacak en uygun yerel işçiyi bulur: önce boşta olanlar, yoksa en yakın (yangın söndürmeyen,
        /// başka madende çalışmayan) işçi. Bulunamazsa null.
        /// </summary>
        public WorkerGatherer FindBestWorkerToAssign()
        {
            if (building == null) return null;

            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(OwnerId);
            Vector2 from = building.transform.position;

            WorkerGatherer bestIdle = null;
            float bestIdleDist = float.MaxValue;
            WorkerGatherer bestBusy = null;
            float bestBusyDist = float.MaxValue;

            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || !u.HasAuthority) continue;

                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg == null || wg.IsFirefighting || wg.IsMining) continue;

                float dSq = ((Vector2)u.transform.position - from).sqrMagnitude;
                if (u.State == UnitState.Idle)
                {
                    if (dSq < bestIdleDist)
                    {
                        bestIdleDist = dSq;
                        bestIdle = wg;
                    }
                }
                else if (dSq < bestBusyDist)
                {
                    bestBusyDist = dSq;
                    bestBusy = wg;
                }
            }

            return bestIdle != null ? bestIdle : bestBusy;
        }
    }
}
