using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Combat;
using RTS.Core;
using RTS.Units;
using TMPro;
using UnityEngine;

namespace RTS.Buildings
{
    /// <summary>
    /// Sağlık merkezinin (BuildingType.HealthCenter; Medieval: Health Center, Sci-Fi: Med Bay) davranışı.
    ///
    /// Akış (yalnızca binayı simüle eden client; çok oyunculu: sahibi, VsAI: bot binaları da):
    ///  1. Canı eşiğin altına düşen boştaki birim (UnitHealSeeker) <see cref="TryReserve"/> ile yer ayırır ve binaya yürür.
    ///  2. Binaya varınca <see cref="Admit"/>: birim gizlenir (Unit.SetHiddenInBuilding), durumu Healing olur.
    ///  3. İçerideyken canı HealthCenterRules.HealSeconds boyunca kademeli dolar (Unit.SetHealthByHealing → tüm client'lar).
    ///  4. Süre dolunca birim binanın önünde tekrar belirir ve boşta bekler.
    /// Bina yıkılırsa içerideki birimler (o anki canlarıyla) dışarı çıkar, yoldakilerin rezervasyonu düşer.
    ///
    /// İçerideki hasta sayısı diğer client'lara Building'in PhotonView'ı üzerinden RPC ile yayılır; böylece rakip de
    /// (sis izin verdiği sürece) merkezin çalıştığını görür. Görsel gösterge prefab'da hazırdır.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Building))]
    public class HealthCenter : MonoBehaviourPun
    {
        [Header("Prefab'daki Hazır Alt Objeler")]
        [Tooltip("İçeride iyileşen birim varken binanın üstünde atan yeşil artı işareti.")]
        [SerializeField] private TextMeshPro healingIndicator;

        /// <summary>Can güncellemesinin ağa gönderilme aralığı (her karede RPC yollamamak için).</summary>
        private const float HealSyncInterval = 0.5f;

        private sealed class Patient
        {
            public Unit Unit;
            public int StartHealth;
            public float Elapsed;
            public float SyncTimer;
        }

        private static readonly List<HealthCenter> allCenters = new List<HealthCenter>();

        /// <summary>Hasta / rezervasyon sayısı değişince (tüm client'larda) tetiklenir; HUD yenilenir.</summary>
        public static event Action<HealthCenter> OnHealthCenterChanged;

        /// <summary>Bir birim tam canla merkezden çıktığında (yalnızca simüle eden client'ta) tetiklenir.</summary>
        public static event Action<HealthCenter, Unit> OnUnitHealed;

        private Building building;
        private readonly List<Patient> patients = new List<Patient>();   // yalnızca simüle eden client
        private readonly List<Unit> reserved = new List<Unit>();         // yalnızca simüle eden client
        private int syncedPatientCount;                                  // tüm client'lar (gösterge / HUD)

        private Vector2Int cachedBottomLeft;
        private Vector2Int cachedFootprint;
        private Vector3 indicatorBaseScale = Vector3.one;

        public static IReadOnlyList<HealthCenter> All => allCenters;

        public Building Building => building;
        public int OwnerId => building != null ? building.OwnerId : -1;
        public bool IsMine => building != null && building.IsMine;
        /// <summary>Bu client merkezi simüle eder mi (çok oyunculu: IsMine; VsAI: bot merkezleri de)?</summary>
        public bool HasAuthority => building != null && building.HasAuthority;

        /// <summary>Kurulmuş ve ayakta mı? (Yapım halindeki merkez hasta kabul etmez.)</summary>
        public bool IsOperational => building != null && building.IsAlive && building.IsConstructed;

        /// <summary>İçeride iyileşen birim sayısı (simüle eden client'ta yerel liste, diğerlerinde RPC ile gelen değer).</summary>
        public int PatientCount => HasAuthority ? patients.Count : syncedPatientCount;

        /// <summary>Merkeze yürüyen (yer ayırmış) birim sayısı (yalnızca simüle eden client'ta anlamlıdır).</summary>
        public int ReservedCount => reserved.Count;

        public bool HasRoom => HealthCenterRules.HasRoom(patients.Count, reserved.Count);

        private bool IsNetworked => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && photonView != null && photonView.ViewID != 0;

        private void Awake()
        {
            building = GetComponent<Building>();
            if (healingIndicator != null)
            {
                indicatorBaseScale = healingIndicator.transform.localScale;
                healingIndicator.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (!allCenters.Contains(this)) allCenters.Add(this);
        }

        private void OnDisable()
        {
            allCenters.Remove(this);
        }

        private void OnDestroy()
        {
            allCenters.Remove(this);

            // Bina yıkıldı: içerideki birimler o anki canlarıyla dışarı çıkar, yoldakilerin yeri düşer
            if (patients.Count > 0)
            {
                Patient[] inside = patients.ToArray();
                patients.Clear();
                for (int i = 0; i < inside.Length; i++)
                {
                    if (inside[i].Unit != null) Discharge(inside[i].Unit, healed: false);
                }
            }
            reserved.Clear();
        }

        private void Update()
        {
            if (building != null && building.IsAlive)
            {
                cachedBottomLeft = building.BottomLeftCell;
                cachedFootprint = building.Footprint;
            }

            if (HasAuthority)
            {
                ValidateReservations();
                TickPatients(Time.deltaTime);
            }

            UpdateIndicator();
        }

        // =====================================================================
        // Rezervasyon / kabul / taburcu (yalnızca simüle eden client)
        // =====================================================================

        /// <summary>Birim bu merkeze kabul edilebilir mi? (Aynı takım, kurulmuş merkez, boş yer.)</summary>
        public bool CanAccept(Unit unit)
        {
            if (unit == null || !unit.IsAlive || !HasAuthority || !IsOperational) return false;
            if (unit.OwnerId != OwnerId) return false;
            if (IsReservedFor(unit) || IsHealing(unit)) return true;
            return HasRoom;
        }

        /// <summary>Birime yer ayırır (birim binaya yürürken kapasite dolmasın diye). Başarısızsa false.</summary>
        public bool TryReserve(Unit unit)
        {
            if (!CanAccept(unit)) return false;
            if (IsReservedFor(unit) || IsHealing(unit)) return true;
            reserved.Add(unit);
            NotifyChanged();
            return true;
        }

        /// <summary>Birim yoldan döndü (oyuncu emri, ölüm, bina yıkımı): yer serbest kalır.</summary>
        public void CancelReservation(Unit unit)
        {
            if (unit != null && reserved.Remove(unit)) NotifyChanged();
        }

        public bool IsReservedFor(Unit unit) => unit != null && reserved.Contains(unit);

        public bool IsHealing(Unit unit)
        {
            if (unit == null) return false;
            for (int i = 0; i < patients.Count; i++)
            {
                if (patients[i].Unit == unit) return true;
            }
            return false;
        }

        /// <summary>Birim merkeze vardı: içeri girer (gizlenir) ve iyileşmeye başlar.</summary>
        public bool Admit(Unit unit)
        {
            if (!CanAccept(unit)) return false;
            if (IsHealing(unit)) return true;

            reserved.Remove(unit);

            UnitCombat combat = unit.GetComponent<UnitCombat>();
            if (combat != null) combat.ClearTarget();

            UnitMovement mv = unit.GetComponent<UnitMovement>();
            if (mv != null) mv.PlaceAt(transform.position);

            patients.Add(new Patient { Unit = unit, StartHealth = unit.CurrentHealth, Elapsed = 0f, SyncTimer = 0f });

            unit.SetHiddenInBuilding(true);
            unit.SetState(UnitState.Healing);

            SyncPatientCount();
            NotifyChanged();
            return true;
        }

        private void TickPatients(float dt)
        {
            for (int i = patients.Count - 1; i >= 0; i--)
            {
                Patient p = patients[i];
                if (p.Unit == null || !p.Unit.IsAlive)
                {
                    patients.RemoveAt(i);
                    SyncPatientCount();
                    NotifyChanged();
                    continue;
                }

                // Güvenlik: birim bir sebeple görünür olduysa tekrar içeri alınır, durumu korunur
                if (!p.Unit.IsHiddenInBuilding) p.Unit.SetHiddenInBuilding(true);
                if (p.Unit.State != UnitState.Healing) p.Unit.SetState(UnitState.Healing);

                p.Elapsed += dt;
                p.SyncTimer -= dt;
                int max = p.Unit.MaxHealth;
                bool done = p.Elapsed >= HealthCenterRules.HealSeconds;

                if (done || p.SyncTimer <= 0f)
                {
                    p.SyncTimer = HealSyncInterval;
                    int target = done ? max : HealthCenterRules.HealthAt(p.StartHealth, max, p.Elapsed);
                    if (target > p.Unit.CurrentHealth) p.Unit.SetHealthByHealing(target);
                }

                if (done)
                {
                    patients.RemoveAt(i);
                    Discharge(p.Unit, healed: true);
                    SyncPatientCount();
                    NotifyChanged();
                }
            }
        }

        /// <summary>
        /// Birim merkezden çıkar: binanın önündeki (doluysa en yakın boş) hücrede tekrar görünür olur ve boşta bekler.
        /// Bina yıkılmış olsa bile son bilinen footprint kullanılır.
        /// </summary>
        private void Discharge(Unit unit, bool healed)
        {
            if (unit == null) return;

            Vector2Int bl = cachedBottomLeft;
            Vector2Int fp = cachedFootprint;
            if (fp.x <= 0 || fp.y <= 0)
            {
                bl = building != null ? building.BottomLeftCell : unit.GridCell;
                fp = building != null ? building.Footprint : HealthCenterRules.DefaultFootprint;
            }

            Vector2Int front = new Vector2Int(bl.x + fp.x / 2, bl.y - 1);
            GridManager grid = GridManager.Instance;
            Vector2Int exitCell = grid != null ? grid.GetNearestWalkableAroundFootprint(bl, fp, front) : front;
            Vector2 exitWorld = grid != null ? grid.CellToWorld(exitCell) : new Vector2(exitCell.x + 0.5f, exitCell.y + 0.5f);

            UnitMovement mv = unit.GetComponent<UnitMovement>();
            if (mv != null) mv.PlaceAt(exitWorld);

            if (unit.IsAlive)
            {
                unit.SetHiddenInBuilding(false);
                unit.SetState(UnitState.Idle);
            }

            UnitHealSeeker seeker = unit.GetComponent<UnitHealSeeker>();
            if (seeker != null) seeker.NotifyDischarged(this);

            if (healed && unit.IsAlive) OnUnitHealed?.Invoke(this, unit);
        }

        /// <summary>Yolda ölen / başka işe geçen / bileşeni kapanan birimlerin rezervasyonu kendiliğinden düşer.</summary>
        private void ValidateReservations()
        {
            bool changed = false;
            for (int i = reserved.Count - 1; i >= 0; i--)
            {
                Unit u = reserved[i];
                UnitHealSeeker seeker = u != null ? u.GetComponent<UnitHealSeeker>() : null;
                if (u == null || !u.IsAlive || seeker == null || !seeker.isActiveAndEnabled || seeker.TargetCenter != this)
                {
                    reserved.RemoveAt(i);
                    changed = true;
                }
            }

            if (!IsOperational && reserved.Count > 0)
            {
                reserved.Clear();
                changed = true;
            }

            if (changed) NotifyChanged();
        }

        // =====================================================================
        // Ağ senkronizasyonu
        // =====================================================================

        private void SyncPatientCount()
        {
            int count = patients.Count;
            if (syncedPatientCount == count) return;
            syncedPatientCount = count;

            if (IsNetworked && photonView.IsMine)
            {
                photonView.RPC(nameof(RPC_SetPatientCount), RpcTarget.Others, (byte)Mathf.Clamp(count, 0, 255));
            }
        }

        /// <summary>[PunRPC] Merkezin sahibi tarafından tetiklenir ve diğer client'larda (RpcTarget.Others) çalışır.</summary>
        [PunRPC]
        private void RPC_SetPatientCount(byte count)
        {
            if (syncedPatientCount == count) return;
            syncedPatientCount = count;
            NotifyChanged();
        }

        private void NotifyChanged()
        {
            OnHealthCenterChanged?.Invoke(this);
        }

        // =====================================================================
        // Görsel (prefab'da hazır gösterge)
        // =====================================================================

        private void UpdateIndicator()
        {
            if (healingIndicator == null) return;

            bool show = PatientCount > 0 && building != null && building.IsAlive && building.IsVisibleInFog;
            if (healingIndicator.gameObject.activeSelf != show)
            {
                healingIndicator.gameObject.SetActive(show);
            }

            if (show)
            {
                float pulse = 1f + Mathf.Sin(Time.time * 5f) * 0.12f;
                healingIndicator.transform.localScale = indicatorBaseScale * pulse;
            }
        }

        /// <summary>Editör kurulum aracı (RTSHealthCenterSetupTools) prefab'ı oluştururken alt obje referansını bağlar.</summary>
        public void SetupPrefabReferences(TextMeshPro indicator)
        {
            healingIndicator = indicator;
        }

        // =====================================================================
        // Sorgular
        // =====================================================================

        public static HealthCenter FromBuilding(Building b)
        {
            return b != null ? b.GetComponent<HealthCenter>() : null;
        }

        /// <summary>
        /// Birim için en uygun merkez: aynı takımın, kurulmuş ve yeri olan merkezlerinden birime en yakını (yoksa null).
        /// Yalnızca birimi simüle eden client'ta anlamlıdır.
        /// </summary>
        public static HealthCenter FindBestFor(Unit unit)
        {
            if (unit == null) return null;
            Vector2 from = unit.transform.position;
            HealthCenter best = null;
            float bestSq = float.MaxValue;
            for (int i = 0; i < allCenters.Count; i++)
            {
                HealthCenter hc = allCenters[i];
                if (hc == null || !hc.CanAccept(unit)) continue;
                float sq = ((Vector2)hc.transform.position - from).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = hc;
                }
            }
            return best;
        }

        /// <summary>Verilen takımın tamamlanmış merkez sayısı (HUD / bot / AI özeti için).</summary>
        public static int CountOperational(int ownerId)
        {
            int n = 0;
            for (int i = 0; i < allCenters.Count; i++)
            {
                HealthCenter hc = allCenters[i];
                if (hc != null && hc.OwnerId == ownerId && hc.IsOperational) n++;
            }
            return n;
        }
    }
}
