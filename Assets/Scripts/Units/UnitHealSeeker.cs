using System;
using RTS.Buildings;
using RTS.Combat;
using RTS.Core;
using UnityEngine;

namespace RTS.Units
{
    /// <summary>
    /// Birimin sağlık merkezine (BuildingType.HealthCenter) kendiliğinden gidip iyileşmesini yönetir. Tüm birim
    /// prefab'larında hazır bulunur; yalnızca birimi simüle eden client'ta çalışır.
    ///
    /// Kural (HealthCenterRules): canı %30'un ALTINA düşen ve o an aktif bir işle uğraşmayan (kaynak toplama, inşa,
    /// yangın söndürme, tarla / maden, savaş, kule görevi, yürüme emri) birim, kısa bir bekleme payından sonra kendi
    /// takımının en yakın uygun merkezine yürür. Merkez dolu / yoksa birkaç saniyede bir yeniden dener.
    /// Yoldayken oyuncu (veya bot / AI planı) başka bir emir verirse iyileşme yolculuğu iptal olur.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Unit))]
    public class UnitHealSeeker : MonoBehaviour
    {
        private enum Phase { None, Walking, Inside }

        /// <summary>Birimin iyileşme durumu değiştiğinde (yola çıktı / içeri girdi / çıktı / vazgeçti) tetiklenir.</summary>
        public static event Action<UnitHealSeeker> OnHealStateChanged;

        private const float RepathInterval = 1.5f;

        private Unit unit;
        private UnitMovement movement;
        private WorkerGatherer gatherer;

        private Phase phase = Phase.None;
        private HealthCenter target;
        private Vector2Int approachCell;
        private float idleSeconds;
        private float retryTimer;
        private float repathTimer;

        public Unit Unit => unit;
        public HealthCenter TargetCenter => phase != Phase.None ? target : null;
        /// <summary>Birim iyileşmek için bir merkeze yürüyor mu?</summary>
        public bool IsGoingToHeal => phase == Phase.Walking;
        /// <summary>Birim bir merkezin içinde iyileşiyor mu?</summary>
        public bool IsHealing => phase == Phase.Inside;
        public bool IsBusyHealing => phase != Phase.None;

        /// <summary>Birim iyileşme yolculuğunda veya merkezde mi? (Bot / AI planı bu birimlere emir vermez.)</summary>
        public static bool IsUnitBusyHealing(Unit u)
        {
            if (u == null) return false;
            if (u.State == UnitState.Healing) return true;
            UnitHealSeeker s = u.GetComponent<UnitHealSeeker>();
            return s != null && s.IsBusyHealing;
        }

        /// <summary>
        /// Birim iyileşmeye gitmeli mi / gidiyor mu? Canı eşiğin altında ve (zaten iyileşme yolundaysa ya da) kendisini
        /// kabul edecek bir merkez varsa true. Boştaki işçiye kendiliğinden (WorkerGatherer) veya bot kural katmanınca yeni
        /// iş verilmeden önce sorulur; aksi halde birim boşta bekleme süresi dolmadan yeniden işe döner ve hiç iyileşemezdi.
        /// </summary>
        public static bool WantsToHeal(Unit u)
        {
            if (u == null || !u.IsAlive || !HealthCenterRules.IsBelowThreshold(u.CurrentHealth, u.MaxHealth)) return false;
            if (IsUnitBusyHealing(u)) return true;
            return HealthCenter.FindBestFor(u) != null;
        }

        private void Awake()
        {
            unit = GetComponent<Unit>();
            movement = GetComponent<UnitMovement>();
            gatherer = GetComponent<WorkerGatherer>();
        }

        private void OnDisable()
        {
            if (phase == Phase.Walking && target != null) target.CancelReservation(unit);
            phase = Phase.None;
            target = null;
        }

        private void Update()
        {
            if (unit == null || !unit.IsAlive || !unit.HasAuthority || movement == null) return;

            float dt = Time.deltaTime;
            switch (phase)
            {
                case Phase.Inside:
                    // Merkez yıkıldıysa / birimi bıraktıysa (HealthCenter.Discharge normalde bildirir) durum temizlenir
                    if (target == null || !target.IsHealing(unit)) SetPhase(Phase.None, null);
                    return;
                case Phase.Walking:
                    TickWalking(dt);
                    return;
                default:
                    TickIdleCheck(dt);
                    return;
            }
        }

        // =====================================================================
        // Otomatik karar
        // =====================================================================

        private void TickIdleCheck(float dt)
        {
            if (!HealthCenterRules.IsBelowThreshold(unit.CurrentHealth, unit.MaxHealth))
            {
                idleSeconds = 0f;
                return;
            }

            bool idleNow = unit.State == UnitState.Idle && !movement.IsMoving && !HasWorkerJob() && !unit.IsHiddenInBuilding;
            idleSeconds = idleNow ? idleSeconds + dt : 0f;

            if (retryTimer > 0f)
            {
                retryTimer -= dt;
                return;
            }

            bool onTowerDuty = DefenseTower.FindTowerAssignedTo(unit) != null;
            if (!HealthCenterRules.CanAutoSeek(unit.State, movement.IsMoving, HasWorkerJob(), unit.IsHiddenInBuilding, onTowerDuty, idleSeconds))
                return;

            HealthCenter best = HealthCenter.FindBestFor(unit);
            if (best == null || !BeginTrip(best))
            {
                retryTimer = HealthCenterRules.RetrySeconds;
            }
        }

        private bool HasWorkerJob() => gatherer != null && gatherer.HasActiveJob;

        // =====================================================================
        // Yolculuk
        // =====================================================================

        /// <summary>
        /// Oyuncunun sağ tıkla verdiği "iyileş" emri (GameCommands.RequestHeal): yaralı birim eşiğe bakılmaksızın verilen
        /// merkeze gider. Birimin işi bırakılır. Tam canlıysa veya merkezde yer yoksa false.
        /// </summary>
        public bool RequestHealAt(HealthCenter center)
        {
            if (unit == null || !unit.IsAlive || !unit.HasAuthority || center == null) return false;
            if (unit.CurrentHealth >= unit.MaxHealth || unit.IsHiddenInBuilding) return false;
            if (phase == Phase.Inside) return true;
            if (phase == Phase.Walking && target == center) return true;
            if (!center.CanAccept(unit)) return false;

            if (phase == Phase.Walking) Abort(retryDelay: 0f);

            if (gatherer != null && gatherer.IsFirefighting) return false; // yangın söndüren işçi işi bitirene kadar bırakmaz
            if (gatherer != null && gatherer.HasActiveJob) gatherer.CancelJobs();
            UnitCombat combat = GetComponent<UnitCombat>();
            if (combat != null) combat.ClearTarget();

            return BeginTrip(center);
        }

        private bool BeginTrip(HealthCenter center)
        {
            if (center == null || !center.TryReserve(unit)) return false;
            target = center;
            SetPhase(Phase.Walking, center);
            SendToCenter();
            return true;
        }

        private void SendToCenter()
        {
            repathTimer = RepathInterval;
            if (target == null || target.Building == null) return;

            movement.MoveToFootprintNeighbor(target.Building.BottomLeftCell, target.Building.Footprint, changeUnitStateToMoving: false);
            approachCell = movement.CurrentTargetCell;
            unit.SetState(movement.IsMoving ? UnitState.Moving : UnitState.Idle);
        }

        private void TickWalking(float dt)
        {
            if (target == null || !target.IsOperational || !target.IsReservedFor(unit))
            {
                Abort(HealthCenterRules.RetrySeconds * 0.5f);
                return;
            }

            // Varış: birim binanın yanına ulaştı (oyuncu emri kontrolünden önce; varınca kendiliğinden iş bulsa bile girer)
            Building b = target.Building;
            Vector2Int fp = b.Footprint;
            float reach = Mathf.Max(fp.x, fp.y) * 0.71f + 0.9f;
            float dist = Vector2.Distance(unit.transform.position, b.transform.position);
            if (dist <= reach && !b.ContainsCell(unit.GridCell))
            {
                HealthCenter center = target;
                if (center.Admit(unit))
                {
                    SetPhase(Phase.Inside, center);
                }
                else
                {
                    Abort(HealthCenterRules.RetrySeconds);
                }
                return;
            }

            // Başka bir emir geldi (yürü / saldır / topla / inşa / kule): iyileşme yolculuğu iptal
            bool redirected = movement.CurrentTargetCell != approachCell;
            UnitState s = unit.State;
            if (redirected || s == UnitState.Attacking || s == UnitState.Gathering || s == UnitState.Building || s == UnitState.Garrisoned)
            {
                Abort(HealthCenterRules.RetrySeconds);
                return;
            }

            if (!movement.IsMoving)
            {
                repathTimer -= dt;
                if (repathTimer <= 0f) SendToCenter();
            }
        }

        private void Abort(float retryDelay)
        {
            if (target != null) target.CancelReservation(unit);
            idleSeconds = 0f;
            retryTimer = retryDelay;
            SetPhase(Phase.None, null);
        }

        /// <summary>HealthCenter birimi dışarı çıkardı (iyileşti veya bina yıkıldı).</summary>
        public void NotifyDischarged(HealthCenter center)
        {
            if (target != null && center != null && target != center) return;
            idleSeconds = 0f;
            retryTimer = 0.5f;
            SetPhase(Phase.None, null);
        }

        private void SetPhase(Phase newPhase, HealthCenter center)
        {
            bool changed = phase != newPhase || target != center;
            phase = newPhase;
            target = center;
            if (changed) OnHealStateChanged?.Invoke(this);
        }

        /// <summary>HUD için kısa durum metni (İngilizce anahtar; çeviri Loc.T ile yapılır). Boşta: boş metin.</summary>
        public string GetStatusKey()
        {
            switch (phase)
            {
                case Phase.Walking: return "Going to heal";
                case Phase.Inside: return "Healing";
                default: return string.Empty;
            }
        }
    }
}
