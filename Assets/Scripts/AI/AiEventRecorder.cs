using System.Collections.Generic;
using RTS.Buildings;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// AI Komutan'ın get_recent_events aracı için "güvenli" son olayları tutan halka tampon.
    /// Yalnızca yerel oyuncunun kendi birim/binalarıyla ilgili olaylar ve O ANDA GÖRÜNÜR olan düşman bilgisi kaydedilir:
    /// sis altındaki bir düşman birimin ölümü veya hareketi asla kaydedilmez (Kural 9).
    /// Game sahnesinde (AI_Systems objesinde) hazır bulunur.
    /// </summary>
    public class AiEventRecorder : MonoBehaviour
    {
        public static AiEventRecorder Instance { get; private set; }

        private const int Capacity = 40;
        private const float AttackThrottleSeconds = 10f;
        private const float SpottedThrottleSeconds = 20f;

        private struct Entry
        {
            public string Type;
            public string Detail;
            public string Region;
            public float Time;
        }

        private readonly List<Entry> entries = new List<Entry>(Capacity);
        private readonly Dictionary<string, float> throttle = new Dictionary<string, float>();
        private readonly HashSet<Unit> trackedOwnUnits = new HashSet<Unit>();
        // Unit.OnDamaged her can senkronunda (iyileşme dahil) tetiklenir; UNDER_ATTACK yalnızca can AZALDIĞINDA kaydedilir
        private readonly Dictionary<Unit, int> lastOwnHealth = new Dictionary<Unit, int>();
        private readonly HashSet<string> lastVisibleEnemyKeys = new HashSet<string>();

        private void Awake()
        {
            Instance = this;
        }

        private void OnEnable()
        {
            Unit.OnUnitSpawned += HandleUnitSpawned;
            Unit.OnUnitDied += HandleUnitDied;
            Building.OnBuildingDestroyed += HandleBuildingDestroyed;
            Building.OnBuildingCompleted += HandleBuildingCompleted;
            RTS.Disasters.DisasterManager.DisasterStarted += HandleDisasterStarted;
        }

        /// <summary>
        /// Felaket (yangın / salgın) YALNIZCA yerel oyuncunun kendi takımına aitse kaydedilir (Commander snapshot'ı:
        /// recent_events "DISASTER"). VsAI'da botun felaketleri insanın snapshot'ına girmez.
        /// </summary>
        private void HandleDisasterStarted(int team, RTS.Disasters.DisasterType type, Vector2Int cell, string detail)
        {
            if (team != ResourceManager.LocalPlayerActorNumber) return;
            string what = type == RTS.Disasters.DisasterType.Fire
                ? (string.IsNullOrEmpty(detail) ? "Fire" : "Fire at " + detail)
                : "Plague";
            Record("DISASTER", what, cell);
        }

        private void Start()
        {
            if (ResearchManager.Instance != null) ResearchManager.Instance.OnTechResearched += HandleTechResearched;
            if (VisibilityService.Instance != null) VisibilityService.Instance.OnVisibilityUpdated += HandleVisibilityUpdated;
        }

        private void OnDisable()
        {
            Unit.OnUnitSpawned -= HandleUnitSpawned;
            Unit.OnUnitDied -= HandleUnitDied;
            Building.OnBuildingDestroyed -= HandleBuildingDestroyed;
            Building.OnBuildingCompleted -= HandleBuildingCompleted;
            RTS.Disasters.DisasterManager.DisasterStarted -= HandleDisasterStarted;
            if (ResearchManager.Instance != null) ResearchManager.Instance.OnTechResearched -= HandleTechResearched;
            if (VisibilityService.Instance != null) VisibilityService.Instance.OnVisibilityUpdated -= HandleVisibilityUpdated;

            foreach (Unit u in trackedOwnUnits)
            {
                if (u != null) u.OnDamaged -= HandleOwnUnitDamaged;
            }
            trackedOwnUnits.Clear();
            lastOwnHealth.Clear();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Maç yeniden başladığında (rövanş) eski olaylar temizlenir.</summary>
        public void Clear()
        {
            entries.Clear();
            throttle.Clear();
            lastVisibleEnemyKeys.Clear();
        }

        public void Record(string type, string detail, Vector2Int cell)
        {
            Record(type, detail, AiSnapshotBuilder.RegionOf(cell));
        }

        public void Record(string type, string detail, string region)
        {
            if (entries.Count >= Capacity) entries.RemoveAt(0);
            entries.Add(new Entry { Type = type, Detail = detail ?? string.Empty, Region = region ?? "Unknown", Time = Time.time });
        }

        /// <summary>Son <paramref name="maxAgeSeconds"/> saniyedeki olayları yeni → eski sırasıyla döndürür.</summary>
        public AiRecentEvent[] GetRecent(float maxAgeSeconds = 300f, int max = 20)
        {
            List<AiRecentEvent> result = new List<AiRecentEvent>();
            float now = Time.time;
            for (int i = entries.Count - 1; i >= 0 && result.Count < max; i--)
            {
                float age = now - entries[i].Time;
                if (age > maxAgeSeconds) break;
                result.Add(new AiRecentEvent
                {
                    type = entries[i].Type,
                    detail = entries[i].Detail,
                    region = entries[i].Region,
                    seconds_ago = Mathf.Round(age)
                });
            }
            return result.ToArray();
        }

        private bool Throttled(string key, float seconds)
        {
            if (throttle.TryGetValue(key, out float last) && Time.time - last < seconds) return true;
            throttle[key] = Time.time;
            return false;
        }

        private static string UnitTypeName(Unit u) => u != null && u.Data != null ? u.Data.unitType.ToString() : "Unit";

        private void HandleUnitSpawned(Unit u)
        {
            if (u == null || !u.IsMine || trackedOwnUnits.Contains(u)) return;
            trackedOwnUnits.Add(u);
            u.OnDamaged += HandleOwnUnitDamaged;
            if (Time.timeSinceLevelLoad > 5f) // başlangıç birimleri olay sayılmaz
            {
                Record("UNIT_TRAINED", UnitTypeName(u), u.GridCell);
            }
        }

        private void HandleOwnUnitDamaged(Unit u)
        {
            if (u == null) return;
            if (!IsAttackDamage(u)) return;
            string region = AiSnapshotBuilder.RegionOf(u.GridCell);
            if (!Throttled("attack:" + region, AttackThrottleSeconds))
            {
                Record("UNDER_ATTACK", UnitTypeName(u), region);
            }
        }

        /// <summary>
        /// Can senkronu gerçek bir hasar mı? Can önceki değerden (ilk kayıtta azami candan) DÜŞMÜŞ olmalı. Sağlık merkezindeki
        /// iyileşme (can artışı) ve salgının öldürmesi (DISASTER olarak ayrıca kaydedilir) saldırı sayılmaz.
        /// </summary>
        private bool IsAttackDamage(Unit u)
        {
            int previous = lastOwnHealth.TryGetValue(u, out int p) ? p : u.MaxHealth;
            int current = u.CurrentHealth;
            lastOwnHealth[u] = current;
            if (current >= previous) return false;
            if (current <= 0 && RTS.Disasters.DisasterManager.Instance != null &&
                RTS.Disasters.DisasterManager.Instance.IsPlagueActiveFor(ResourceManager.LocalPlayerActorNumber)) return false;
            return true;
        }

        private void HandleUnitDied(Unit u)
        {
            if (u == null) return;
            if (u.IsMine)
            {
                u.OnDamaged -= HandleOwnUnitDamaged;
                trackedOwnUnits.Remove(u);
                lastOwnHealth.Remove(u);
                Record("UNIT_LOST", UnitTypeName(u), u.GridCell);
                return;
            }

            // Düşman ölümü yalnızca o hücre şu an görünürse kaydedilir (sis altındaki kayıp sızdırılmaz)
            if (u.OwnerId != ResourceManager.LocalPlayerActorNumber && VisibilityService.Instance != null &&
                VisibilityService.Instance.IsCellVisible(u.GridCell))
            {
                Record("ENEMY_UNIT_KILLED", UnitTypeName(u), u.GridCell);
            }
        }

        private void HandleBuildingDestroyed(Building b)
        {
            // Oyuncunun kendi yıktığı bina "kayıp" değildir (Commander yeniden kurmayı önermesin)
            if (b != null && b.IsMine && b.Data != null && !b.IsDemolished)
            {
                Record("BUILDING_LOST", b.Data.buildingType.ToString(), b.GridCell);
            }
        }

        private void HandleBuildingCompleted(Building b)
        {
            if (b != null && b.IsMine && b.Data != null && Time.timeSinceLevelLoad > 5f)
            {
                Record("BUILDING_COMPLETED", b.Data.buildingType.ToString(), b.GridCell);
            }
        }

        private void HandleTechResearched(int playerId, TechType tech)
        {
            if (playerId == ResourceManager.LocalPlayerActorNumber)
            {
                Record("RESEARCH_COMPLETED", tech.ToString(), "Unknown");
            }
        }

        /// <summary>Görünür düşman grubu (tür + bölge) ilk kez belirdiğinde ENEMY_SPOTTED kaydedilir.</summary>
        private void HandleVisibilityUpdated()
        {
            if (VisibilityService.Instance == null) return;
            List<VisibleEnemySummary> visible = VisibilityService.Instance.GetVisibleEnemies(ResourceManager.LocalPlayerActorNumber);
            HashSet<string> current = new HashSet<string>();
            for (int i = 0; i < visible.Count; i++)
            {
                string key = visible[i].UnitType + "@" + visible[i].RegionName;
                current.Add(key);
                if (!lastVisibleEnemyKeys.Contains(key) && !Throttled("spotted:" + key, SpottedThrottleSeconds))
                {
                    Record("ENEMY_SPOTTED", $"{visible[i].Count} {visible[i].UnitType}", visible[i].RegionName);
                }
            }
            lastVisibleEnemyKeys.Clear();
            lastVisibleEnemyKeys.UnionWith(current);
        }
    }
}
