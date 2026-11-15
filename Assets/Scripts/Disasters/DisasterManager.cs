using System.Collections.Generic;
using RTS.Buildings;
using RTS.Core;
using RTS.Localization;
using RTS.Networking;
using RTS.Resources;
using RTS.UI;
using RTS.Units;
using UnityEngine;

namespace RTS.Disasters
{
    public enum DisasterType
    {
        Fire = 0,
        Plague = 1
    }

    /// <summary>
    /// Her iki oyun modunda (Medieval / Sci-Fi) rastgele zamanlarda yerel oyuncunun başına gelen felaketleri yönetir.
    /// Game sahnesinde hazır bulunur; GameBootstrap dünya kurulumunu bitirince BeginMatch() ile zamanlayıcı başlar.
    /// - Yangın: rastgele bir binada çıkar; yangın sürdükçe kaynakların toplam %10'u azar azar kaybolur.
    ///   Tüm işçiler işini bırakıp yangını söndürmeye koşar ve yangın sönene kadar başka komut alamaz.
    ///   Söndürme, en az bir işçi binanın başında çalışırken belirli bir süre alır (işçi yoksa yangın çok yavaş kendiliğinden söner).
    /// - Salgın: belirli bir süre sürer ve bu sürede birimlerin 1, 2 veya 3 tanesi ölür.
    /// Yangın ve salgın birbirinden bağımsız takip edilir: çok nadiren (simultaneousDisasterChance) bir felaket sürerken
    /// diğeri de başlar ve iki popup alt alta gösterilir.
    /// Kayıplar popup'ta 0'dan başlayıp gerçekleştikçe artar; toplam kayıp felaket bitmeden bilinemez.
    /// Kural 4 gereği her client yalnızca KENDİ binalarını / birimlerini / kaynaklarını etkiler; yangın görseli RPC ile rakibe de yayılır.
    /// </summary>
    public class DisasterManager : MonoBehaviour
    {
        public static DisasterManager Instance { get; private set; }

        [Header("Zamanlama (saniye)")]
        [SerializeField] private Vector2 firstDisasterDelayRange = new Vector2(90f, 150f);
        [SerializeField] private Vector2 disasterIntervalRange = new Vector2(100f, 200f);
        [SerializeField] private float retryDelayWhenNoTarget = 20f;

        [Header("Eşzamanlı Felaket (çok nadir)")]
        [Tooltip("Bir felaket başladığında diğer türün de aynı anda başlama olasılığı.")]
        [SerializeField, Range(0f, 1f)] private float simultaneousDisasterChance = 0.08f;
        [Tooltip("İkinci felaketin, ilki başladıktan kaç saniye sonra başlayacağı (ilki hâlâ sürüyorsa).")]
        [SerializeField] private Vector2 simultaneousStartDelayRange = new Vector2(2f, 6f);

        [Header("Yangın")]
        [Tooltip("Yangın boyunca azar azar kaybedilecek toplam kaynak oranı.")]
        [SerializeField, Range(0f, 1f)] private float fireResourceLossRatio = 0.10f;
        [Tooltip("En az bir işçi söndürürken yangının sönmesi için gereken süre.")]
        [SerializeField] private float fireExtinguishDuration = 12f;
        [Tooltip("Başında işçi yokken yangının kendiliğinden sönme hızı (1 = işçiyle aynı hız).")]
        [SerializeField, Range(0f, 1f)] private float unattendedBurnOutRate = 0.2f;

        [Header("Salgın")]
        [SerializeField] private float plagueDuration = 20f;
        [SerializeField] private int plagueMinDeaths = 1;
        [SerializeField] private int plagueMaxDeaths = 3;

        [Header("Popup")]
        [Tooltip("Felaket bittikten sonra popup'ın kendiliğinden kapanma süresi.")]
        [SerializeField] private float popupCloseDelayAfterEnd = 3f;
        [Tooltip("Salgın popup'ında gösterilen ikon (Art/Flags/special_skull).")]
        [SerializeField] private Sprite plagueIcon;

        private static readonly ResourceType[] LossTypes = { ResourceType.Wood, ResourceType.Food, ResourceType.Gold };

        private bool matchStarted;
        private float nextDisasterTimer;

        // Eşzamanlı (ikinci) felaket planı
        private bool overlapPending;
        private DisasterType overlapType;
        private float overlapTimer;

        // Yangın durumu
        private bool fireActive;
        private Building fireBuilding;
        private float fireRemainingWork;
        private readonly int[] fireLossPlanned = new int[3];   // Yangın sonunda ulaşılacak toplam kayıp (oyuncuya gösterilmez)
        private readonly int[] fireLossApplied = new int[3];   // Şu ana kadar silinmesi planlanan kısım
        private readonly int[] fireLossActual = new int[3];    // Gerçekten silinen (popup'ta gösterilen)

        // Salgın durumu
        private bool plagueActive;
        private readonly List<Unit> plagueVictims = new List<Unit>();
        private readonly List<float> plagueDeathTimes = new List<float>();
        private readonly List<Unit> plagueTintedUnits = new List<Unit>();
        private int plagueDeathsDone;
        private int plagueActualDeaths;
        private float plagueElapsed;

        public bool HasActiveDisaster => fireActive || plagueActive;
        public bool IsFireActive => fireActive;
        public bool IsPlagueActive => plagueActive;
        public Sprite PlagueIcon => plagueIcon;

        public bool IsActive(DisasterType type) => type == DisasterType.Fire ? fireActive : plagueActive;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[DisasterManager] Sahnede birden fazla DisasterManager var; fazlası devre dışı bırakıldı.");
                enabled = false;
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// GameBootstrap.InitializeWorld tarafından, harita ve başlangıç birimleri oluşturulduktan sonra çağrılır.
        /// İlk felaketin zamanlayıcısı bu andan itibaren işler.
        /// </summary>
        public void BeginMatch()
        {
            if (matchStarted) return;
            matchStarted = true;
            nextDisasterTimer = RandomRange(firstDisasterDelayRange);
        }

        private void Update()
        {
            if (!matchStarted) return;

            if (MatchManager.Instance != null && MatchManager.Instance.IsMatchEnded)
            {
                if (HasActiveDisaster || overlapPending) AbortAllDisasters();
                return;
            }

            float dt = Time.deltaTime;

            if (fireActive) TickFire(dt);
            if (plagueActive) TickPlague(dt);

            if (overlapPending)
            {
                // İkinci felaket yalnızca ilki hâlâ sürüyorsa başlar ("aynı anda")
                if (!HasActiveDisaster)
                {
                    overlapPending = false;
                }
                else
                {
                    overlapTimer -= dt;
                    if (overlapTimer <= 0f)
                    {
                        overlapPending = false;
                        if (!IsActive(overlapType)) TryStart(overlapType);
                    }
                }
            }

            if (HasActiveDisaster) return;

            nextDisasterTimer -= dt;
            if (nextDisasterTimer > 0f) return;

            DisasterType first = Random.value < 0.5f ? DisasterType.Fire : DisasterType.Plague;
            DisasterType second = Other(first);
            DisasterType? started = TryStart(first) ? first : (TryStart(second) ? second : (DisasterType?)null);

            if (!started.HasValue)
            {
                // Uygun hedef yok (ör. tamamlanmış bina veya yeterli birim yok): kısa süre sonra tekrar dene
                nextDisasterTimer = retryDelayWhenNoTarget;
                return;
            }

            // Çok nadiren diğer felaket de birkaç saniye sonra başlar
            if (Random.value < simultaneousDisasterChance)
            {
                overlapPending = true;
                overlapType = Other(started.Value);
                overlapTimer = RandomRange(simultaneousStartDelayRange);
            }
        }

        private bool TryStart(DisasterType type)
        {
            if (IsActive(type)) return false;
            return type == DisasterType.Fire ? TryStartFire() : TryStartPlague();
        }

        private static DisasterType Other(DisasterType type)
        {
            return type == DisasterType.Fire ? DisasterType.Plague : DisasterType.Fire;
        }

        [ContextMenu("Debug/Start Fire Now")]
        public void DebugStartFireNow()
        {
            TryStart(DisasterType.Fire);
        }

        [ContextMenu("Debug/Start Plague Now")]
        public void DebugStartPlagueNow()
        {
            TryStart(DisasterType.Plague);
        }

        [ContextMenu("Debug/Start Fire And Plague Now")]
        public void DebugStartBothNow()
        {
            TryStart(DisasterType.Fire);
            TryStart(DisasterType.Plague);
        }

        // =====================================================================
        // Yangın
        // =====================================================================

        private bool TryStartFire()
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            IReadOnlyList<Building> own = Building.GetBuildingsByOwner(localId);
            List<Building> candidates = new List<Building>(own.Count);
            for (int i = 0; i < own.Count; i++)
            {
                Building b = own[i];
                // Duvarlar yangına aday değildir (çok sayıda 1x1 duvar varken yangın hep duvarlara denk gelirdi)
                if (b != null && b.IsAlive && b.IsMine && b.IsConstructed && !b.IsOnFire &&
                    (b.Data == null || b.Data.buildingType != BuildingType.Wall))
                    candidates.Add(b);
            }
            if (candidates.Count == 0) return false;

            fireBuilding = candidates[Random.Range(0, candidates.Count)];
            fireRemainingWork = Mathf.Max(1f, fireExtinguishDuration);

            // Toplam kayıp yangın başında belirlenir ama hemen silinmez: yangın ilerledikçe azar azar silinir
            ResourceManager rm = ResourceManager.Instance;
            for (int i = 0; i < LossTypes.Length; i++)
            {
                int current = rm != null ? rm.GetAmount(LossTypes[i]) : 0;
                fireLossPlanned[i] = Mathf.RoundToInt(current * Mathf.Clamp01(fireResourceLossRatio));
                fireLossApplied[i] = 0;
                fireLossActual[i] = 0;
            }

            fireActive = true;
            fireBuilding.SetOnFire(true);
            DispatchWorkersToFire(fireBuilding);

            DisasterPopup popup = DisasterPopup.GetOrCreate(DisasterType.Fire);
            if (popup != null)
            {
                popup.ShowEvent(BuildFireTitle(false), BuildFireStatus(), 0f);
            }

            Debug.Log($"[DisasterManager] Fire at {fireBuilding.DisplayName}!");
            return true;
        }

        /// <summary>Yerel oyuncunun tüm işçileri o anki işlerini bırakıp yanan binaya koşar.</summary>
        private static void DispatchWorkersToFire(Building burning)
        {
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(ResourceManager.LocalPlayerActorNumber);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || !u.IsMine) continue;

                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null)
                {
                    wg.StartFirefighting(burning);
                }
            }
        }

        private void TickFire(float dt)
        {
            if (fireBuilding == null || !fireBuilding.IsAlive)
            {
                ApplyFireLossUpTo(1f);
                EndFire("The burning building was lost.");
                return;
            }

            float rate = fireBuilding.IsBeingExtinguished ? 1f : unattendedBurnOutRate;
            fireRemainingWork -= dt * rate;

            float progress = 1f - Mathf.Max(0f, fireRemainingWork) / Mathf.Max(1f, fireExtinguishDuration);
            ApplyFireLossUpTo(progress);

            if (fireRemainingWork <= 0f)
            {
                fireBuilding.SetOnFire(false);
                EndFire("Fire extinguished!");
                return;
            }

            DisasterPopup popup = DisasterPopup.Get(DisasterType.Fire);
            if (popup != null)
            {
                popup.UpdateEvent(BuildFireTitle(false), BuildFireStatus(), progress);
            }
        }

        /// <summary>Yangın ilerlemesine (0-1) göre planlanan kaybın o ana kadarki kısmını kaynaklardan siler.</summary>
        private void ApplyFireLossUpTo(float progress01)
        {
            ResourceManager rm = ResourceManager.Instance;
            float p = Mathf.Clamp01(progress01);

            for (int i = 0; i < LossTypes.Length; i++)
            {
                int target = p >= 1f ? fireLossPlanned[i] : Mathf.FloorToInt(fireLossPlanned[i] * p);
                int delta = target - fireLossApplied[i];
                if (delta <= 0) continue;

                fireLossApplied[i] = target;
                if (rm != null)
                {
                    fireLossActual[i] += rm.RemoveUpTo(LossTypes[i], delta);
                }
            }
        }

        private void EndFire(string endStatus)
        {
            // Toplam kayıp yalnızca felaket bittikten sonra gösterilir
            int lostWood = fireLossActual[0], lostFood = fireLossActual[1], lostGold = fireLossActual[2];
            string finalTitle = BuildFireTitle(true, lostWood, lostFood, lostGold);
            ClearFireState();

            DisasterPopup popup = DisasterPopup.Get(DisasterType.Fire);
            if (popup != null)
            {
                // Bitiş durumu İngilizce anahtarla tutulur; popup açıkken dil değişirse yeniden çevrilir
                popup.EndEvent(finalTitle, Loc.T(endStatus), popupCloseDelayAfterEnd,
                    () => BuildFireTitle(true, lostWood, lostFood, lostGold),
                    () => Loc.T(endStatus));
            }

            OnDisasterEnded();
        }

        private void ClearFireState()
        {
            fireBuilding = null;
            fireActive = false;
        }

        private string BuildFireTitle(bool ended)
        {
            return BuildFireTitle(ended, fireLossActual[0], fireLossActual[1], fireLossActual[2]);
        }

        private static string BuildFireTitle(bool ended, int wood, int food, int gold)
        {
            string loss = FormatResourceLoss(wood, food, gold);
            return ended ? Loc.F("The fire is out. Loss: {0}", loss) : Loc.F("There is a fire! Loss: {0}", loss);
        }

        private string BuildFireStatus()
        {
            int secondsLeft = Mathf.CeilToInt(Mathf.Max(0f, fireRemainingWork));
            string where = Loc.T(fireBuilding != null ? fireBuilding.DisplayName : "Building");
            bool working = fireBuilding != null && fireBuilding.IsBeingExtinguished;
            return working
                ? Loc.F("{0}  ·  Extinguishing: {1} left", where, FormatTime(secondsLeft))
                : Loc.F("{0}  ·  Workers on the way ({1} to put it out)", where, FormatTime(secondsLeft));
        }

        // =====================================================================
        // Salgın
        // =====================================================================

        private bool TryStartPlague()
        {
            List<Unit> alive = GetLivingLocalUnits();
            // Oyuncunun tüm ordusunu silmemek için en az bir birim hayatta kalır
            if (alive.Count < 2) return false;

            int minDeaths = Mathf.Max(1, plagueMinDeaths);
            int maxDeaths = Mathf.Max(minDeaths, plagueMaxDeaths);
            int deaths = Mathf.Min(Random.Range(minDeaths, maxDeaths + 1), alive.Count - 1);

            plagueVictims.Clear();
            plagueDeathTimes.Clear();
            plagueTintedUnits.Clear();
            plagueDeathsDone = 0;
            plagueActualDeaths = 0;
            plagueElapsed = 0f;

            // Kimin öleceği belli olmasın diye tüm birimler salgın rengine boyanır
            for (int i = 0; i < alive.Count; i++)
            {
                alive[i].SetPlagueTint(true);
                plagueTintedUnits.Add(alive[i]);
            }

            // Rastgele kurbanlar (Fisher-Yates)
            for (int i = alive.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (alive[i], alive[j]) = (alive[j], alive[i]);
            }

            float duration = Mathf.Max(3f, plagueDuration);
            for (int i = 0; i < deaths; i++)
            {
                plagueVictims.Add(alive[i]);
                plagueDeathTimes.Add(Random.Range(duration * 0.15f, duration * 0.9f));
            }
            plagueDeathTimes.Sort();

            plagueActive = true;

            DisasterPopup popup = DisasterPopup.GetOrCreate(DisasterType.Plague);
            if (popup != null)
            {
                popup.ShowEvent(BuildPlagueTitle(false), BuildPlagueStatus(), 0f);
            }

            Debug.Log("[DisasterManager] Plague started!");
            return true;
        }

        private void TickPlague(float dt)
        {
            float duration = Mathf.Max(3f, plagueDuration);
            plagueElapsed += dt;

            while (plagueDeathsDone < plagueDeathTimes.Count && plagueElapsed >= plagueDeathTimes[plagueDeathsDone])
            {
                KillPlagueVictim(plagueDeathsDone);
                plagueDeathsDone++;
            }

            if (plagueElapsed >= duration)
            {
                // Güvenlik: zamanı gelmemiş ölüm kalmadığından emin ol
                while (plagueDeathsDone < plagueDeathTimes.Count)
                {
                    KillPlagueVictim(plagueDeathsDone);
                    plagueDeathsDone++;
                }
                EndPlague("The plague is over.");
                return;
            }

            DisasterPopup popup = DisasterPopup.Get(DisasterType.Plague);
            if (popup != null)
            {
                popup.UpdateEvent(BuildPlagueTitle(false), BuildPlagueStatus(), plagueElapsed / duration);
            }
        }

        private void KillPlagueVictim(int index)
        {
            Unit victim = index < plagueVictims.Count ? plagueVictims[index] : null;

            // Kurban bu arada başka sebepten öldüyse yerine rastgele başka bir birim seçilir
            if (victim == null || !victim.IsAlive)
            {
                List<Unit> alive = GetLivingLocalUnits();
                alive.RemoveAll(u => plagueVictims.Contains(u));
                victim = alive.Count > 1 ? alive[Random.Range(0, alive.Count)] : null;
                if (index < plagueVictims.Count) plagueVictims[index] = victim;
            }

            if (victim != null && victim.IsAlive)
            {
                Debug.Log($"[DisasterManager] {victim.DisplayName} died of the plague.");
                victim.KillByDisaster();
                plagueActualDeaths++;
            }
        }

        private void EndPlague(string endStatus)
        {
            // Toplam kayıp yalnızca felaket bittikten sonra gösterilir
            int deaths = plagueActualDeaths;
            string finalTitle = BuildPlagueTitle(true, deaths);
            ClearPlagueState();

            DisasterPopup popup = DisasterPopup.Get(DisasterType.Plague);
            if (popup != null)
            {
                popup.EndEvent(finalTitle, Loc.T(endStatus), popupCloseDelayAfterEnd,
                    () => BuildPlagueTitle(true, deaths),
                    () => Loc.T(endStatus));
            }

            OnDisasterEnded();
        }

        private void ClearPlagueState()
        {
            for (int i = 0; i < plagueTintedUnits.Count; i++)
            {
                if (plagueTintedUnits[i] != null) plagueTintedUnits[i].SetPlagueTint(false);
            }
            plagueTintedUnits.Clear();
            plagueVictims.Clear();
            plagueDeathTimes.Clear();
            plagueActive = false;
        }

        private string BuildPlagueTitle(bool ended)
        {
            return BuildPlagueTitle(ended, plagueActualDeaths);
        }

        private static string BuildPlagueTitle(bool ended, int deaths)
        {
            string loss = deaths == 1 ? Loc.T("1 unit") : Loc.F("{0} units", deaths);
            return ended ? Loc.F("The plague is over. Loss: {0}", loss) : Loc.F("There is a plague! Loss: {0}", loss);
        }

        private string BuildPlagueStatus()
        {
            float duration = Mathf.Max(3f, plagueDuration);
            int secondsLeft = Mathf.CeilToInt(Mathf.Max(0f, duration - plagueElapsed));
            return Loc.F("Time left: {0}", FormatTime(secondsLeft));
        }

        private static List<Unit> GetLivingLocalUnits()
        {
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(ResourceManager.LocalPlayerActorNumber);
            List<Unit> alive = new List<Unit>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u != null && u.IsAlive && u.IsMine) alive.Add(u);
            }
            return alive;
        }

        // =====================================================================
        // Ortak
        // =====================================================================

        /// <summary>Bir felaket bittiğinde: hepsi bittiyse bir sonraki felaketin zamanı kurulur.</summary>
        private void OnDisasterEnded()
        {
            if (HasActiveDisaster) return;

            overlapPending = false;
            // Bir sonraki felaket, popup kapandıktan sonra rastgele bir sürede gelir
            nextDisasterTimer = popupCloseDelayAfterEnd + RandomRange(disasterIntervalRange);
        }

        /// <summary>Maç bittiğinde: yangını söndür, salgın renklerini temizle, popup'ları kapat.</summary>
        private void AbortAllDisasters()
        {
            if (fireBuilding != null && fireBuilding.IsOnFire) fireBuilding.SetOnFire(false);
            ClearFireState();
            ClearPlagueState();
            overlapPending = false;
            DisasterPopup.ForceHideAll();
        }

        private static string FormatResourceLoss(int wood, int food, int gold)
        {
            ThemeData theme = GameModeController.CurrentTheme;
            return $"{wood} {Loc.T(ResourceName(theme, ResourceType.Wood))}, " +
                   $"{food} {Loc.T(ResourceName(theme, ResourceType.Food))}, " +
                   $"{gold} {Loc.T(ResourceName(theme, ResourceType.Gold))}";
        }

        private static string ResourceName(ThemeData theme, ResourceType type)
        {
            if (theme != null && theme.TryGetResourceVisual(type, out ResourceNodeVisual visual) &&
                !string.IsNullOrWhiteSpace(visual.displayName))
            {
                return visual.displayName;
            }
            return type.ToString();
        }

        private static string FormatTime(int totalSeconds)
        {
            return Loc.ShortSeconds(totalSeconds);
        }

        private static float RandomRange(Vector2 range)
        {
            float min = Mathf.Max(1f, Mathf.Min(range.x, range.y));
            float max = Mathf.Max(min, Mathf.Max(range.x, range.y));
            return Random.Range(min, max);
        }
    }
}
