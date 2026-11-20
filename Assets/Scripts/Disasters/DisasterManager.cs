using System;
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
    /// - Yangın: rastgele bir binada çıkar (Town Center daha düşük ağırlıkla; bkz. FireRules); yakındaki binalar da aynı anda
    ///   tutuşabilir ve söndürülmeyen yangın komşu binaya sıçrayabilir (takım başına en fazla 3 bina). Yangın sürdükçe
    ///   kaynakların toplam %10'u azar azar kaybolur. Tüm işçiler işini bırakıp yanan binalara dağılır (her binaya en az
    ///   bir işçi) ve yangın tamamen sönene kadar başka komut alamaz.
    ///   Söndürme, en az bir işçi binanın başında çalışırken belirli bir süre alır (işçi yoksa yangın çok yavaş kendiliğinden söner).
    /// - Salgın: belirli bir süre sürer ve bu sürede birimlerin 1, 2 veya 3 tanesi ölür.
    /// Yangın ve salgın birbirinden bağımsız takip edilir: çok nadiren (simultaneousDisasterChance) bir felaket sürerken
    /// diğeri de başlar ve iki popup alt alta gösterilir.
    /// Kayıplar popup'ta 0'dan başlayıp gerçekleştikçe artar; toplam kayıp felaket bitmeden bilinemez.
    /// Kural 4 gereği her client yalnızca KENDİ binalarını / birimlerini / kaynaklarını etkiler; yangın görseli RPC ile rakibe de yayılır.
    ///
    /// Takım tabanlı (TeamId): felaket durumu takım başına tutulur (<see cref="TeamState"/>). Çok oyunculu modda yalnızca
    /// yerel oyuncunun takımı vardır (davranış ve senkronizasyon aynen). VsAI'da bot takımı (TeamContext.BotTeam) için
    /// AYNI kurallarla, AYNI olasılık ve zamanlamayla ikinci bir durum çalışır: bot binaları yanar, birimleri salgından ölür,
    /// kayıp botun ekonomisinden düşer, botun işçileri (oyun mekaniği gereği) yangına koşar. Popup'lar yalnızca yerel takım için.
    /// Hedef seçimi: takımın kendi (HasAuthority) bina / birimleri. Rastgelelik: her client'ın yerel UnityEngine.Random'ı (değişmedi).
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

        /// <summary>Bir takımın felaket durumu (zamanlayıcı, yangın, salgın). Yerel takım popup gösterir, bot takımı göstermez.</summary>
        private sealed class TeamState
        {
            public int Team;
            public bool IsLocal;
            public float NextDisasterTimer;

            // Eşzamanlı (ikinci) felaket planı
            public bool OverlapPending;
            public DisasterType OverlapType;
            public float OverlapTimer;

            // Yangın durumu (aynı anda birden fazla bina yanabilir)
            public bool FireActive;
            public readonly List<FireSite> FireSites = new List<FireSite>();
            public float FireSpreadTimer;
            public int FireBuildingsLost;

            /// <summary>Hâlâ yanan ilk bina (yoksa null; eski tek-bina API'si için).</summary>
            public Building FireBuilding
            {
                get
                {
                    for (int i = 0; i < FireSites.Count; i++)
                        if (!FireSites[i].Done && FireSites[i].Building != null) return FireSites[i].Building;
                    return null;
                }
            }
            public readonly int[] FireLossPlanned = new int[3];   // Yangın sonunda ulaşılacak toplam kayıp (oyuncuya gösterilmez)
            public readonly int[] FireLossApplied = new int[3];   // Şu ana kadar silinmesi planlanan kısım
            public readonly int[] FireLossActual = new int[3];    // Gerçekten silinen (popup'ta gösterilen)

            // Salgın durumu
            public bool PlagueActive;
            public readonly List<Unit> PlagueVictims = new List<Unit>();
            public readonly List<float> PlagueDeathTimes = new List<float>();
            public readonly List<Unit> PlagueTintedUnits = new List<Unit>();
            public int PlagueDeathsDone;
            public int PlagueActualDeaths;
            public float PlagueElapsed;

            public bool HasActive => FireActive || PlagueActive;
            public bool IsActive(DisasterType type) => type == DisasterType.Fire ? FireActive : PlagueActive;
        }

        /// <summary>Yanan tek bir bina ve kalan söndürme işi.</summary>
        private sealed class FireSite
        {
            public Building Building;
            public string Type;
            public float RemainingWork;
            public bool Done;
            public bool Lost;
        }

        /// <summary>
        /// Felaket başladı: (takım, tür, hedef hücre, ayrıntı = yanan binanın türü). Bot ve AI Komutan kendi takımını dinler.
        /// Yangında TUTUŞAN HER BİNA için ayrı tetiklenir (aynı anda tutuşanlar ve sonradan sıçrayanlar dahil).
        /// </summary>
        public static event Action<int, DisasterType, Vector2Int, string> DisasterStarted;

        /// <summary>Felaket bitti: (takım, tür, binayı kaybettik mi / ölen birim sayısı, ayrıntı).</summary>
        public static event Action<int, DisasterType, int, string> DisasterEnded;

        private bool matchStarted;
        private readonly List<TeamState> teams = new List<TeamState>();
        private TeamState local;

        private TeamState Local
        {
            get
            {
                if (local == null)
                {
                    local = new TeamState { Team = ResourceManager.LocalPlayerActorNumber, IsLocal = true };
                    teams.Insert(0, local);
                }
                return local;
            }
        }

        public bool HasActiveDisaster => Local.HasActive;
        public bool IsFireActive => Local.FireActive;
        public bool IsPlagueActive => Local.PlagueActive;
        public Sprite PlagueIcon => plagueIcon;

        public bool IsActive(DisasterType type) => Local.IsActive(type);

        /// <summary>Takımın şu an yanan (ilk) binası (yoksa null). Bot karşı önlem için kullanır (yalnızca kendi takımı).</summary>
        public Building GetBurningBuilding(int team)
        {
            TeamState s = Find(team);
            return s != null && s.FireActive ? s.FireBuilding : null;
        }

        /// <summary>Takımın şu an yanan tüm binaları.</summary>
        public List<Building> GetBurningBuildings(int team)
        {
            List<Building> list = new List<Building>();
            TeamState s = Find(team);
            if (s == null || !s.FireActive) return list;
            for (int i = 0; i < s.FireSites.Count; i++)
            {
                FireSite f = s.FireSites[i];
                if (!f.Done && f.Building != null && f.Building.IsAlive && f.Building.IsOnFire) list.Add(f.Building);
            }
            return list;
        }

        /// <summary>Takımın verilen noktaya en yakın yanan binası (exclude hariç; yoksa null). Söndüren işçi bir yangın bitince buna geçer.</summary>
        public Building FindNearestBurningBuilding(int team, Vector2 from, Building exclude = null)
        {
            Building best = null;
            float bestSq = float.MaxValue;
            foreach (Building b in GetBurningBuildings(team))
            {
                if (b == exclude) continue;
                float sq = ((Vector2)b.transform.position - from).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = b; }
            }
            return best;
        }

        public bool IsPlagueActiveFor(int team)
        {
            TeamState s = Find(team);
            return s != null && s.PlagueActive;
        }

        private TeamState Find(int team)
        {
            for (int i = 0; i < teams.Count; i++) if (teams[i].Team == team) return teams[i];
            return null;
        }

        /// <summary>VsAI: bot takımı için aynı kurallarla felaket durumu ekler (idempotent).</summary>
        public void RegisterTeam(int team)
        {
            if (Find(team) != null || team == Local.Team) return;
            TeamState s = new TeamState { Team = team, IsLocal = false };
            if (matchStarted) s.NextDisasterTimer = RandomRange(firstDisasterDelayRange);
            teams.Add(s);
        }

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
            for (int i = 0; i < teams.Count; i++) teams[i].NextDisasterTimer = RandomRange(firstDisasterDelayRange);
            Local.NextDisasterTimer = RandomRange(firstDisasterDelayRange);
            // VsAI: bot takımı da aynı kurallarla felaketlere maruz kalır
            if (TeamContext.IsVsAI) RegisterTeam(TeamContext.BotTeam);
        }

        private void Update()
        {
            if (!matchStarted) return;

            if (MatchManager.Instance != null && MatchManager.Instance.IsMatchEnded)
            {
                AbortAllDisasters();
                return;
            }

            float dt = Time.deltaTime;
            TickDebugKeys();
            for (int i = 0; i < teams.Count; i++) TickTeam(teams[i], dt);
        }

        private void TickTeam(TeamState s, float dt)
        {
            if (s.FireActive) TickFire(s, dt);
            if (s.PlagueActive) TickPlague(s, dt);

            if (s.OverlapPending)
            {
                // İkinci felaket yalnızca ilki hâlâ sürüyorsa başlar ("aynı anda")
                if (!s.HasActive)
                {
                    s.OverlapPending = false;
                }
                else
                {
                    s.OverlapTimer -= dt;
                    if (s.OverlapTimer <= 0f)
                    {
                        s.OverlapPending = false;
                        if (!s.IsActive(s.OverlapType)) TryStart(s, s.OverlapType);
                    }
                }
            }

            if (s.HasActive) return;

            s.NextDisasterTimer -= dt;
            if (s.NextDisasterTimer > 0f) return;

            DisasterType first = UnityEngine.Random.value < 0.5f ? DisasterType.Fire : DisasterType.Plague;
            DisasterType second = Other(first);
            DisasterType? started = TryStart(s, first) ? first : (TryStart(s, second) ? second : (DisasterType?)null);

            if (!started.HasValue)
            {
                // Uygun hedef yok (ör. tamamlanmış bina veya yeterli birim yok): kısa süre sonra tekrar dene
                s.NextDisasterTimer = retryDelayWhenNoTarget;
                return;
            }

            // Çok nadiren diğer felaket de birkaç saniye sonra başlar
            if (UnityEngine.Random.value < simultaneousDisasterChance)
            {
                s.OverlapPending = true;
                s.OverlapType = Other(started.Value);
                s.OverlapTimer = RandomRange(simultaneousStartDelayRange);
            }
        }

        private bool TryStart(TeamState s, DisasterType type)
        {
            if (s.IsActive(type)) return false;
            return type == DisasterType.Fire ? TryStartFire(s) : TryStartPlague(s);
        }

        /// <summary>Test / debug: belirli bir takım için felaketi hemen başlatmayı dener (hedef yoksa false).</summary>
        public bool StartNow(int team, DisasterType type)
        {
            if (!matchStarted) matchStarted = true;
            if (Find(team) == null)
            {
                if (team == Local.Team) { /* yerel durum zaten var */ }
                else if (TeamContext.IsBotTeam(team)) RegisterTeam(team);
                else return false;
            }
            return TryStart(Find(team), type);
        }

        /// <summary>
        /// Debug kısayolu (yalnızca Editor / Development build): F8 = yerel yangın, F9 = yerel salgın,
        /// Shift+F8 / Shift+F9 = VsAI botunda yangın / salgın.
        /// </summary>
        private void TickDebugKeys()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            int team = shift && TeamContext.IsVsAI ? TeamContext.BotTeam : Local.Team;
            if (kb.f8Key.wasPressedThisFrame) Debug.Log($"[DisasterManager] DEBUG fire for team {team}: {StartNow(team, DisasterType.Fire)}");
            if (kb.f9Key.wasPressedThisFrame) Debug.Log($"[DisasterManager] DEBUG plague for team {team}: {StartNow(team, DisasterType.Plague)}");
#endif
        }

        private static DisasterType Other(DisasterType type)
        {
            return type == DisasterType.Fire ? DisasterType.Plague : DisasterType.Fire;
        }

        [ContextMenu("Debug/Start Fire Now")]
        public void DebugStartFireNow()
        {
            TryStart(Local, DisasterType.Fire);
        }

        [ContextMenu("Debug/Start Plague Now")]
        public void DebugStartPlagueNow()
        {
            TryStart(Local, DisasterType.Plague);
        }

        [ContextMenu("Debug/Start Fire And Plague Now")]
        public void DebugStartBothNow()
        {
            TryStart(Local, DisasterType.Fire);
            TryStart(Local, DisasterType.Plague);
        }

        [ContextMenu("Debug/VsAI Bot: Start Fire Now")]
        public void DebugStartBotFireNow() => StartNow(TeamContext.BotTeam, DisasterType.Fire);

        [ContextMenu("Debug/VsAI Bot: Start Plague Now")]
        public void DebugStartBotPlagueNow() => StartNow(TeamContext.BotTeam, DisasterType.Plague);

        // =====================================================================
        // Yangın
        // =====================================================================

        /// <summary>Takımın yangına aday binaları: kendi (bu client'ın simüle ettiği), tamamlanmış, yanmayan, duvar olmayan.</summary>
        public static List<Building> FireCandidates(int team)
        {
            IReadOnlyList<Building> own = Building.GetBuildingsByOwner(team);
            List<Building> candidates = new List<Building>(own.Count);
            for (int i = 0; i < own.Count; i++)
            {
                Building b = own[i];
                // Duvarlar yangına aday değildir (çok sayıda 1x1 duvar varken yangın hep duvarlara denk gelirdi)
                if (b != null && b.IsAlive && b.HasAuthority && b.IsConstructed && !b.IsOnFire &&
                    (b.Data == null || b.Data.buildingType != BuildingType.Wall))
                    candidates.Add(b);
            }
            return candidates;
        }

        private static TeamEconomy EconomyOf(TeamState s)
        {
            ResourceManager rm = ResourceManager.Instance;
            if (rm == null) return null;
            return s.IsLocal ? rm.Local : rm.ForTeam(s.Team);
        }

        private bool TryStartFire(TeamState s)
        {
            List<Building> candidates = FireCandidates(s.Team);
            if (candidates.Count == 0) return false;

            // Rastgele bina (başka aday varken Town Center daha düşük ağırlıkla), ardından yakın binalar aynı anda tutuşabilir
            bool hasNonTownCenter = candidates.Exists(b => b.Data == null || b.Data.buildingType != BuildingType.TownCenter);
            List<float> weights = new List<float>(candidates.Count);
            List<(Vector2Int bl, Vector2Int fp)> shapes = new List<(Vector2Int, Vector2Int)>(candidates.Count);
            foreach (Building b in candidates)
            {
                weights.Add(FireRules.PickWeight(b.Data != null ? b.Data.buildingType : BuildingType.None, hasNonTownCenter));
                shapes.Add((b.BottomLeftCell, b.Footprint));
            }
            int primary = FireRules.PickWeighted(weights, UnityEngine.Random.value);
            if (primary < 0) return false;
            List<int> cluster = FireRules.ChooseCluster(shapes, primary, () => UnityEngine.Random.value);
            return BeginFire(s, cluster.ConvertAll(i => candidates[i]));
        }

        /// <summary>
        /// Test / debug: verilen binalarda (takımın yangın adayları arasından) hemen yangın başlatır. Zaten yangın varsa
        /// veya binaların hiçbiri aday değilse false.
        /// </summary>
        public bool StartFireAt(int team, params Building[] buildings)
        {
            if (!matchStarted) matchStarted = true;
            if (Find(team) == null)
            {
                if (team == Local.Team) { }
                else if (TeamContext.IsBotTeam(team)) RegisterTeam(team);
                else return false;
            }
            TeamState s = Find(team);
            if (s == null || s.FireActive) return false;
            List<Building> candidates = FireCandidates(team);
            List<Building> chosen = new List<Building>();
            foreach (Building b in buildings)
                if (b != null && candidates.Contains(b) && !chosen.Contains(b)) chosen.Add(b);
            return chosen.Count > 0 && BeginFire(s, chosen);
        }

        private bool BeginFire(TeamState s, List<Building> buildings)
        {
            if (buildings == null || buildings.Count == 0) return false;
            s.FireSites.Clear();
            s.FireBuildingsLost = 0;
            s.FireSpreadTimer = FireRules.SpreadIntervalSeconds;

            // Toplam kayıp yangın başında belirlenir ama hemen silinmez: yangın ilerledikçe azar azar silinir
            TeamEconomy eco = EconomyOf(s);
            for (int i = 0; i < LossTypes.Length; i++)
            {
                int current = eco != null ? eco.GetAmount(LossTypes[i]) : 0;
                s.FireLossPlanned[i] = Mathf.RoundToInt(current * Mathf.Clamp01(fireResourceLossRatio));
                s.FireLossApplied[i] = 0;
                s.FireLossActual[i] = 0;
            }

            s.FireActive = true;
            foreach (Building b in buildings) IgniteSite(s, b);
            DispatchWorkersToFire(s);

            if (s.IsLocal)
            {
                DisasterPopup popup = DisasterPopup.GetOrCreate(DisasterType.Fire);
                if (popup != null)
                {
                    popup.ShowEvent(BuildFireTitle(s, false), BuildFireStatus(s), 0f);
                }
            }
            return true;
        }

        /// <summary>Bir binayı tutuşturur (yangın başında veya sıçramayla) ve olayı yayınlar.</summary>
        private void IgniteSite(TeamState s, Building b)
        {
            string type = b.Data != null ? b.Data.buildingType.ToString() : "Building";
            s.FireSites.Add(new FireSite { Building = b, Type = type, RemainingWork = Mathf.Max(1f, fireExtinguishDuration) });
            b.SetOnFire(true);
            Debug.Log($"[DisasterManager] Fire at {b.DisplayName} (team {s.Team})!");
            DisasterStarted?.Invoke(s.Team, DisasterType.Fire, b.GridCell, type);
        }

        /// <summary>
        /// Takımın tüm işçileri o anki işlerini bırakıp yanan binalara dağılır (oyun mekaniği; bot için de aynı):
        /// her yanan binaya önce ona en yakın işçi, kalan işçiler kendilerine en yakın yanan binaya. Başka binaya
        /// atanan söndürücü işçi oraya geçer (önceki işi yangın tamamen bitince sürdürülür).
        /// </summary>
        private void DispatchWorkersToFire(TeamState s)
        {
            List<Building> burning = GetBurningBuildings(s.Team);
            if (burning.Count == 0) return;

            List<WorkerGatherer> workers = new List<WorkerGatherer>();
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(s.Team);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive || !u.HasAuthority) continue;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null) workers.Add(wg);
            }

            Dictionary<WorkerGatherer, Building> assignment = new Dictionary<WorkerGatherer, Building>();
            foreach (Building b in burning)
            {
                WorkerGatherer nearest = null;
                float bestSq = float.MaxValue;
                foreach (WorkerGatherer wg in workers)
                {
                    if (assignment.ContainsKey(wg)) continue;
                    float sq = ((Vector2)wg.transform.position - (Vector2)b.transform.position).sqrMagnitude;
                    if (sq < bestSq) { bestSq = sq; nearest = wg; }
                }
                if (nearest != null) assignment[nearest] = b;
            }
            foreach (WorkerGatherer wg in workers)
            {
                if (assignment.ContainsKey(wg)) continue;
                Building nearestFire = FindNearestBurningBuilding(s.Team, wg.transform.position);
                if (nearestFire != null) assignment[wg] = nearestFire;
            }

            foreach (KeyValuePair<WorkerGatherer, Building> kv in assignment)
            {
                if (kv.Key.FirefightingTarget != kv.Value) kv.Key.StartFirefighting(kv.Value);
            }
        }

        private void TickFire(TeamState s, float dt)
        {
            float duration = Mathf.Max(1f, fireExtinguishDuration);
            float progressSum = 0f;
            bool anyBurning = false;
            for (int i = 0; i < s.FireSites.Count; i++)
            {
                FireSite f = s.FireSites[i];
                if (!f.Done)
                {
                    if (f.Building == null || !f.Building.IsAlive)
                    {
                        f.Done = true;
                        f.Lost = true;
                        s.FireBuildingsLost++;
                    }
                    else
                    {
                        float rate = f.Building.IsBeingExtinguished ? 1f : unattendedBurnOutRate;
                        f.RemainingWork -= dt * rate;

                        // Yangın binanın canını da azaltır (en fazla %75'ini; yangın tek başına binayı yıkmaz). Söndürülmeyen
                        // yangın daha uzun sürdüğü için daha çok hasar verir; kaybedilen can tamirle geri kazanılır.
                        f.Building.ApplyFireDamage(dt);

                        if (f.RemainingWork <= 0f)
                        {
                            f.Done = true;
                            f.Building.SetOnFire(false);
                        }
                    }
                }
                anyBurning |= !f.Done;
                progressSum += f.Done ? 1f : 1f - Mathf.Max(0f, f.RemainingWork) / duration;
            }

            // Kayıp, yanan binaların ortalama ilerlemesiyle azar azar silinir
            float progress = s.FireSites.Count > 0 ? progressSum / s.FireSites.Count : 1f;
            ApplyFireLossUpTo(s, anyBurning ? progress : 1f);

            if (!anyBurning)
            {
                int lost = s.FireBuildingsLost;
                string status = lost == 0 ? "Fire extinguished!"
                    : lost == s.FireSites.Count ? "The burning building was lost." : "The fire is out, but a building was lost.";
                List<string> types = new List<string>();
                foreach (FireSite f in s.FireSites) if (!types.Contains(f.Type)) types.Add(f.Type);
                EndFire(s, status, lost, string.Join(",", types));
                return;
            }

            TickFireSpread(s, dt);

            if (!s.IsLocal) return;
            DisasterPopup popup = DisasterPopup.Get(DisasterType.Fire);
            if (popup != null)
            {
                popup.UpdateEvent(BuildFireTitle(s, false), BuildFireStatus(s), progress);
            }
        }

        /// <summary>Yangın ilerlemesine (0-1) göre planlanan kaybın o ana kadarki kısmını takımın kaynaklarından siler.</summary>
        private void ApplyFireLossUpTo(TeamState s, float progress01)
        {
            TeamEconomy eco = EconomyOf(s);
            float p = Mathf.Clamp01(progress01);

            for (int i = 0; i < LossTypes.Length; i++)
            {
                int target = p >= 1f ? s.FireLossPlanned[i] : Mathf.FloorToInt(s.FireLossPlanned[i] * p);
                int delta = target - s.FireLossApplied[i];
                if (delta <= 0) continue;

                s.FireLossApplied[i] = target;
                if (eco != null)
                {
                    s.FireLossActual[i] += eco.RemoveUpTo(LossTypes[i], delta);
                }
            }
        }

        private void EndFire(TeamState s, string endStatus, int buildingLost, string buildingType)
        {
            // Toplam kayıp yalnızca felaket bittikten sonra gösterilir
            int lostWood = s.FireLossActual[0], lostFood = s.FireLossActual[1], lostGold = s.FireLossActual[2];
            string finalTitle = BuildFireTitle(true, lostWood, lostFood, lostGold);
            ClearFireState(s);

            if (s.IsLocal)
            {
                DisasterPopup popup = DisasterPopup.Get(DisasterType.Fire);
                if (popup != null)
                {
                    // Bitiş durumu İngilizce anahtarla tutulur; popup açıkken dil değişirse yeniden çevrilir
                    popup.EndEvent(finalTitle, Loc.T(endStatus), popupCloseDelayAfterEnd,
                        () => BuildFireTitle(true, lostWood, lostFood, lostGold),
                        () => Loc.T(endStatus));
                }
            }

            DisasterEnded?.Invoke(s.Team, DisasterType.Fire, buildingLost, buildingType);
            OnDisasterEnded(s);
        }

        private static void ClearFireState(TeamState s)
        {
            s.FireSites.Clear();
            s.FireBuildingsLost = 0;
            s.FireActive = false;
        }

        /// <summary>
        /// Başında söndüren işçi olmayan yanan bina, her FireRules.SpreadIntervalSeconds saniyede bir olasılıkla yakınındaki
        /// (yanmayan, aday) en yakın binaya sıçrar. Takım başına en fazla FireRules.MaxBurningBuildings bina yanar.
        /// </summary>
        private void TickFireSpread(TeamState s, float dt)
        {
            s.FireSpreadTimer -= dt;
            if (s.FireSpreadTimer > 0f) return;
            s.FireSpreadTimer = FireRules.SpreadIntervalSeconds;

            List<Building> burning = GetBurningBuildings(s.Team);
            if (burning.Count == 0 || burning.Count >= FireRules.MaxBurningBuildings) return;

            List<Building> candidates = FireCandidates(s.Team);
            bool spread = false;
            foreach (Building source in burning)
            {
                if (source.IsBeingExtinguished || UnityEngine.Random.value >= FireRules.SpreadChanceUnattended) continue;

                Building target = null;
                int bestGap = int.MaxValue;
                foreach (Building c in candidates)
                {
                    if (c.IsOnFire) continue;
                    int gap = FireRules.FootprintGap(source.BottomLeftCell, source.Footprint, c.BottomLeftCell, c.Footprint);
                    if (gap <= FireRules.ClusterRadiusCells && gap < bestGap) { bestGap = gap; target = c; }
                }
                if (target == null) continue;

                IgniteSite(s, target);
                spread = true;
                if (GetBurningBuildings(s.Team).Count >= FireRules.MaxBurningBuildings) break;
            }
            if (spread) DispatchWorkersToFire(s);
        }

        private string BuildFireTitle(TeamState s, bool ended)
        {
            return BuildFireTitle(ended, s.FireLossActual[0], s.FireLossActual[1], s.FireLossActual[2]);
        }

        private static string BuildFireTitle(bool ended, int wood, int food, int gold)
        {
            string loss = FormatResourceLoss(wood, food, gold);
            return ended ? Loc.F("The fire is out. Loss: {0}", loss) : Loc.F("There is a fire! Loss: {0}", loss);
        }

        private string BuildFireStatus(TeamState s)
        {
            // Birden fazla bina yanıyorsa adları virgülle, kalan süre en uzun süren yangına göre
            float remaining = 0f;
            bool working = false;
            List<string> names = new List<string>();
            foreach (FireSite f in s.FireSites)
            {
                if (f.Done || f.Building == null) continue;
                remaining = Mathf.Max(remaining, f.RemainingWork);
                working |= f.Building.IsBeingExtinguished;
                string n = Loc.T(f.Building.DisplayName);
                if (!names.Contains(n)) names.Add(n);
            }
            int secondsLeft = Mathf.CeilToInt(Mathf.Max(0f, remaining));
            string where = names.Count > 0 ? string.Join(", ", names) : Loc.T("Building");
            return working
                ? Loc.F("{0}  ·  Extinguishing: {1} left", where, FormatTime(secondsLeft))
                : Loc.F("{0}  ·  Workers on the way ({1} to put it out)", where, FormatTime(secondsLeft));
        }

        // =====================================================================
        // Salgın
        // =====================================================================

        private bool TryStartPlague(TeamState s)
        {
            List<Unit> alive = GetLivingUnits(s.Team);
            // Oyuncunun tüm ordusunu silmemek için en az bir birim hayatta kalır
            if (alive.Count < 2) return false;

            int minDeaths = Mathf.Max(1, plagueMinDeaths);
            int maxDeaths = Mathf.Max(minDeaths, plagueMaxDeaths);
            int deaths = Mathf.Min(UnityEngine.Random.Range(minDeaths, maxDeaths + 1), alive.Count - 1);

            s.PlagueVictims.Clear();
            s.PlagueDeathTimes.Clear();
            s.PlagueTintedUnits.Clear();
            s.PlagueDeathsDone = 0;
            s.PlagueActualDeaths = 0;
            s.PlagueElapsed = 0f;

            // Kimin öleceği belli olmasın diye tüm birimler salgın rengine boyanır
            for (int i = 0; i < alive.Count; i++)
            {
                alive[i].SetPlagueTint(true);
                s.PlagueTintedUnits.Add(alive[i]);
            }

            // Rastgele kurbanlar (Fisher-Yates)
            for (int i = alive.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (alive[i], alive[j]) = (alive[j], alive[i]);
            }

            float duration = Mathf.Max(3f, plagueDuration);
            for (int i = 0; i < deaths; i++)
            {
                s.PlagueVictims.Add(alive[i]);
                s.PlagueDeathTimes.Add(UnityEngine.Random.Range(duration * 0.15f, duration * 0.9f));
            }
            s.PlagueDeathTimes.Sort();

            s.PlagueActive = true;

            if (s.IsLocal)
            {
                DisasterPopup popup = DisasterPopup.GetOrCreate(DisasterType.Plague);
                if (popup != null)
                {
                    popup.ShowEvent(BuildPlagueTitle(s, false), BuildPlagueStatus(s), 0f);
                }
            }

            Debug.Log($"[DisasterManager] Plague started (team {s.Team})!");
            Vector2Int center = alive.Count > 0 ? alive[0].GridCell : Vector2Int.zero;
            DisasterStarted?.Invoke(s.Team, DisasterType.Plague, center, string.Empty);
            return true;
        }

        private void TickPlague(TeamState s, float dt)
        {
            float duration = Mathf.Max(3f, plagueDuration);
            s.PlagueElapsed += dt;

            while (s.PlagueDeathsDone < s.PlagueDeathTimes.Count && s.PlagueElapsed >= s.PlagueDeathTimes[s.PlagueDeathsDone])
            {
                KillPlagueVictim(s, s.PlagueDeathsDone);
                s.PlagueDeathsDone++;
            }

            if (s.PlagueElapsed >= duration)
            {
                // Güvenlik: zamanı gelmemiş ölüm kalmadığından emin ol
                while (s.PlagueDeathsDone < s.PlagueDeathTimes.Count)
                {
                    KillPlagueVictim(s, s.PlagueDeathsDone);
                    s.PlagueDeathsDone++;
                }
                EndPlague(s, "The plague is over.");
                return;
            }

            if (!s.IsLocal) return;
            DisasterPopup popup = DisasterPopup.Get(DisasterType.Plague);
            if (popup != null)
            {
                popup.UpdateEvent(BuildPlagueTitle(s, false), BuildPlagueStatus(s), s.PlagueElapsed / duration);
            }
        }

        private void KillPlagueVictim(TeamState s, int index)
        {
            Unit victim = index < s.PlagueVictims.Count ? s.PlagueVictims[index] : null;

            // Kurban bu arada başka sebepten öldüyse yerine rastgele başka bir birim seçilir
            if (victim == null || !victim.IsAlive)
            {
                List<Unit> alive = GetLivingUnits(s.Team);
                alive.RemoveAll(u => s.PlagueVictims.Contains(u));
                victim = alive.Count > 1 ? alive[UnityEngine.Random.Range(0, alive.Count)] : null;
                if (index < s.PlagueVictims.Count) s.PlagueVictims[index] = victim;
            }

            if (victim != null && victim.IsAlive)
            {
                Debug.Log($"[DisasterManager] {victim.DisplayName} died of the plague (team {s.Team}).");
                victim.KillByDisaster();
                s.PlagueActualDeaths++;
            }
        }

        private void EndPlague(TeamState s, string endStatus)
        {
            // Toplam kayıp yalnızca felaket bittikten sonra gösterilir
            int deaths = s.PlagueActualDeaths;
            string finalTitle = BuildPlagueTitle(true, deaths);
            ClearPlagueState(s);

            if (s.IsLocal)
            {
                DisasterPopup popup = DisasterPopup.Get(DisasterType.Plague);
                if (popup != null)
                {
                    popup.EndEvent(finalTitle, Loc.T(endStatus), popupCloseDelayAfterEnd,
                        () => BuildPlagueTitle(true, deaths),
                        () => Loc.T(endStatus));
                }
            }

            DisasterEnded?.Invoke(s.Team, DisasterType.Plague, deaths, string.Empty);
            OnDisasterEnded(s);
        }

        private static void ClearPlagueState(TeamState s)
        {
            for (int i = 0; i < s.PlagueTintedUnits.Count; i++)
            {
                if (s.PlagueTintedUnits[i] != null) s.PlagueTintedUnits[i].SetPlagueTint(false);
            }
            s.PlagueTintedUnits.Clear();
            s.PlagueVictims.Clear();
            s.PlagueDeathTimes.Clear();
            s.PlagueActive = false;
        }

        private string BuildPlagueTitle(TeamState s, bool ended)
        {
            return BuildPlagueTitle(ended, s.PlagueActualDeaths);
        }

        private static string BuildPlagueTitle(bool ended, int deaths)
        {
            string loss = deaths == 1 ? Loc.T("1 unit") : Loc.F("{0} units", deaths);
            return ended ? Loc.F("The plague is over. Loss: {0}", loss) : Loc.F("There is a plague! Loss: {0}", loss);
        }

        private string BuildPlagueStatus(TeamState s)
        {
            float duration = Mathf.Max(3f, plagueDuration);
            int secondsLeft = Mathf.CeilToInt(Mathf.Max(0f, duration - s.PlagueElapsed));
            return Loc.F("Time left: {0}", FormatTime(secondsLeft));
        }

        /// <summary>Takımın salgına aday birimleri: kendi (bu client'ın simüle ettiği) yaşayan birimleri.</summary>
        public static List<Unit> GetLivingUnits(int team)
        {
            IReadOnlyList<Unit> units = Unit.GetUnitsByOwner(team);
            List<Unit> alive = new List<Unit>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u != null && u.IsAlive && u.HasAuthority) alive.Add(u);
            }
            return alive;
        }

        // =====================================================================
        // Ortak
        // =====================================================================

        /// <summary>Bir felaket bittiğinde: hepsi bittiyse bir sonraki felaketin zamanı kurulur.</summary>
        private void OnDisasterEnded(TeamState s)
        {
            if (s.HasActive) return;

            s.OverlapPending = false;
            // Bir sonraki felaket, popup kapandıktan sonra rastgele bir sürede gelir
            s.NextDisasterTimer = popupCloseDelayAfterEnd + RandomRange(disasterIntervalRange);
        }

        /// <summary>Maç bittiğinde: yangını söndür, salgın renklerini temizle, popup'ları kapat.</summary>
        private void AbortAllDisasters()
        {
            bool any = false;
            for (int i = 0; i < teams.Count; i++)
            {
                TeamState s = teams[i];
                if (!s.HasActive && !s.OverlapPending) continue;
                any = true;
                foreach (FireSite f in s.FireSites)
                    if (f.Building != null && f.Building.IsOnFire) f.Building.SetOnFire(false);
                ClearFireState(s);
                ClearPlagueState(s);
                s.OverlapPending = false;
            }
            if (any) DisasterPopup.ForceHideAll();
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
            return UnityEngine.Random.Range(min, max);
        }
    }
}
