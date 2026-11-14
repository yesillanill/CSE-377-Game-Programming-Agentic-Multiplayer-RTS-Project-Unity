using System;
using System.Collections.Generic;
using RTS.Buildings;
using RTS.Core;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Fog
{
    /// <summary>
    /// VisibilityService.GetVisibleEnemies(playerId) tarafından döndürülen görünür düşman özeti (FAZ 6 & Kural 9).
    /// </summary>
    [Serializable]
    public struct VisibleEnemySummary
    {
        public UnitType UnitType;
        public int Count;
        public string RegionName;
        public Vector2Int SampleCell;
    }

    /// <summary>
    /// Hücre bazlı Savaş Sisi (Hidden / Explored / Visible) durumunu hesaplayan ve
    /// düşman bilgisi için tek doğru kaynak (Single Source of Truth - Kural 9) olan servis (FAZ 6).
    /// Her 0.2 saniyede bir yerel oyuncunun birim ve binalarının visionRadius'una göre güncellenir.
    /// </summary>
    public class VisibilityService : MonoBehaviour
    {
        public static VisibilityService Instance { get; private set; }

        [Header("Güncelleme Ayarları")]
        [SerializeField] private float recalculateInterval = 0.2f;
        [SerializeField] private bool enableFogOfWar = true;

        private FogState[,] fogGrid;
        private Vector2Int gridSize = new Vector2Int(64, 64);
        private float timer = 0f;

        // Sahnedeki tüm aktif birim ve binaların dahili kaydı (Kural 9: dışarıya doğrudan açılmaz!)
        private readonly List<Unit> trackedUnits = new List<Unit>();
        private readonly List<Building> trackedBuildings = new List<Building>();

        public event Action OnVisibilityUpdated;

        public Vector2Int GridSize => gridSize;

        private void Awake()
        {
            Instance = this;
            InitializeGrid(GridManager.Instance != null ? GridManager.Instance.MapSize : new Vector2Int(64, 64));
        }

        public void InitializeGrid(Vector2Int size)
        {
            Instance = this;
            gridSize = new Vector2Int(Mathf.Max(1, size.x), Mathf.Max(1, size.y));
            fogGrid = new FogState[gridSize.x, gridSize.y];
        }

        private void Update()
        {
            timer -= Time.deltaTime;
            if (timer <= 0f)
            {
                timer = recalculateInterval;
                RecalculateVisibility(ResourceManager.LocalPlayerActorNumber);
            }
        }

        public void RegisterUnit(Unit u)
        {
            if (u != null && !trackedUnits.Contains(u))
            {
                trackedUnits.Add(u);
                UpdateSingleUnitVisibility(u);
            }
        }

        public void UnregisterUnit(Unit u)
        {
            if (u != null)
            {
                trackedUnits.Remove(u);
            }
        }

        public void RegisterBuilding(Building b)
        {
            if (b != null && !trackedBuildings.Contains(b))
            {
                trackedBuildings.Add(b);
                UpdateSingleBuildingVisibility(b);
            }
        }

        public void UnregisterBuilding(Building b)
        {
            if (b != null)
            {
                trackedBuildings.Remove(b);
            }
        }

        /// <summary>
        /// Belirtilen oyuncunun kendi birim ve binalarının görüş yarıçapına (visionRadius) göre
        /// tüm haritanın Hidden / Explored / Visible durumunu günceller.
        /// </summary>
        public void RecalculateVisibility(int viewerPlayerId)
        {
            if (GridManager.Instance != null && GridManager.Instance.MapSize != gridSize)
            {
                InitializeGrid(GridManager.Instance.MapSize);
            }

            if (fogGrid == null)
            {
                InitializeGrid(gridSize);
            }

            if (!enableFogOfWar)
            {
                for (int x = 0; x < gridSize.x; x++)
                    for (int y = 0; y < gridSize.y; y++)
                        fogGrid[x, y] = FogState.Visible;
            }
            else
            {
                // 1. Önceki Visible hücreleri Explored durumuna düşür
                for (int x = 0; x < gridSize.x; x++)
                {
                    for (int y = 0; y < gridSize.y; y++)
                    {
                        if (fogGrid[x, y] == FogState.Visible)
                        {
                            fogGrid[x, y] = FogState.Explored;
                        }
                    }
                }

                // 2. Oyuncunun kendi birimlerinin görüş alanını Visible yap
                for (int i = trackedUnits.Count - 1; i >= 0; i--)
                {
                    Unit u = trackedUnits[i];
                    if (u == null || !u.IsAlive)
                    {
                        trackedUnits.RemoveAt(i);
                        continue;
                    }

                    if (u.OwnerId == viewerPlayerId)
                    {
                        int radius = u.Data != null ? Mathf.Max(1, u.Data.visionRadius) : 5;
                        RevealCircle(u.GridCell, radius);
                    }
                }

                // 3. Oyuncunun kendi binalarının görüş alanını Visible yap
                for (int i = trackedBuildings.Count - 1; i >= 0; i--)
                {
                    Building b = trackedBuildings[i];
                    if (b == null || !b.IsAlive)
                    {
                        trackedBuildings.RemoveAt(i);
                        continue;
                    }

                    if (b.OwnerId == viewerPlayerId)
                    {
                        int radius = b.Data != null ? Mathf.Max(2, b.Data.visionRadius) : 8;
                        Vector2Int centerCell = new Vector2Int(
                            b.BottomLeftCell.x + b.Footprint.x / 2,
                            b.BottomLeftCell.y + b.Footprint.y / 2);
                        RevealCircle(centerCell, radius);
                    }
                }
            }

            // 4. Düşman birim ve binaların SpriteRenderer / HealthBar görünürlüğünü güncelle
            for (int i = 0; i < trackedUnits.Count; i++)
            {
                Unit u = trackedUnits[i];
                if (u != null && u.IsAlive)
                {
                    bool vis = (u.OwnerId == viewerPlayerId) || IsCellVisible(u.GridCell);
                    u.SetFogVisibility(vis);
                }
            }

            for (int i = 0; i < trackedBuildings.Count; i++)
            {
                Building b = trackedBuildings[i];
                if (b != null && b.IsAlive)
                {
                    bool vis = (b.OwnerId == viewerPlayerId) || IsBuildingFootprintVisible(b);
                    b.SetFogVisibility(vis);
                }
            }

            // 5. Kaynak düğümlerinin (Ağaç, Çalı, Altın) Fog of War görünürlüğünü güncelle
            if (ResourceSpawner.Instance != null && ResourceSpawner.Instance.ActiveNodes != null)
            {
                foreach (var kvp in ResourceSpawner.Instance.ActiveNodes)
                {
                    ResourceNode node = kvp.Value;
                    if (node != null && !node.IsDepleted)
                    {
                        node.SetFogState(GetCellFogState(node.GridCell));
                    }
                }
            }

            OnVisibilityUpdated?.Invoke();
        }

        private void RevealCircle(Vector2Int center, int radius)
        {
            int rSq = radius * radius;
            int minX = Mathf.Max(0, center.x - radius);
            int maxX = Mathf.Min(gridSize.x - 1, center.x + radius);
            int minY = Mathf.Max(0, center.y - radius);
            int maxY = Mathf.Min(gridSize.y - 1, center.y + radius);

            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    int dx = x - center.x;
                    int dy = y - center.y;
                    if (dx * dx + dy * dy <= rSq)
                    {
                        fogGrid[x, y] = FogState.Visible;
                    }
                }
            }
        }

        public bool IsCellVisible(Vector2Int cell)
        {
            if (!enableFogOfWar) return true;
            if (fogGrid == null) return true;
            if (cell.x < 0 || cell.x >= gridSize.x || cell.y < 0 || cell.y >= gridSize.y)
                return false;

            return fogGrid[cell.x, cell.y] == FogState.Visible;
        }

        public FogState GetCellFogState(Vector2Int cell)
        {
            if (fogGrid == null || cell.x < 0 || cell.x >= gridSize.x || cell.y < 0 || cell.y >= gridSize.y)
                return FogState.Hidden;

            return fogGrid[cell.x, cell.y];
        }

        public bool IsBuildingFootprintVisible(Building b)
        {
            if (b == null) return false;
            Vector2Int bl = b.BottomLeftCell;
            Vector2Int fp = b.Footprint;
            for (int dx = 0; dx < fp.x; dx++)
            {
                for (int dy = 0; dy < fp.y; dy++)
                {
                    if (IsCellVisible(new Vector2Int(bl.x + dx, bl.y + dy)))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Kural 9 & FAZ 6: Belirtilen oyuncu için o anda görünür olan düşman birimlerinin
        /// (tür, adet, 3x3 bölge adı ve örnek hücre) özet listesini döndürür.
        /// Gizli (Hidden/Explored) hücredeki düşmanlar kesinlikle bu listede yer almaz.
        /// </summary>
        public List<VisibleEnemySummary> GetVisibleEnemies(int playerId)
        {
            List<VisibleEnemySummary> summaries = new List<VisibleEnemySummary>();
            Dictionary<(UnitType, string), (int count, Vector2Int cell)> grouped =
                new Dictionary<(UnitType, string), (int count, Vector2Int cell)>();

            for (int i = 0; i < trackedUnits.Count; i++)
            {
                Unit u = trackedUnits[i];
                if (u == null || !u.IsAlive || u.OwnerId == playerId)
                    continue;

                Vector2Int cell = u.GridCell;
                if (!IsCellVisible(cell))
                    continue;

                UnitType type = u.Data != null ? u.Data.unitType : UnitType.Worker;
                string region = GetRegionName(cell);
                var key = (type, region);

                if (grouped.TryGetValue(key, out var existing))
                {
                    grouped[key] = (existing.count + 1, existing.cell);
                }
                else
                {
                    grouped[key] = (1, cell);
                }
            }

            foreach (var kvp in grouped)
            {
                summaries.Add(new VisibleEnemySummary
                {
                    UnitType = kvp.Key.Item1,
                    RegionName = kvp.Key.Item2,
                    Count = kvp.Value.count,
                    SampleCell = kvp.Value.cell
                });
            }

            return summaries;
        }

        /// <summary>
        /// Belirtilen oyuncu için yalnızca görünür (Visible) hücrelerdeki düşman Unit referanslarını döndürür (Kural 9).
        /// Otomatik hedefleme (UnitCombat) ve Minimap bu metodu kullanır.
        /// </summary>
        public List<Unit> GetVisibleEnemyUnits(int playerId)
        {
            List<Unit> visibleEnemies = new List<Unit>();
            for (int i = 0; i < trackedUnits.Count; i++)
            {
                Unit u = trackedUnits[i];
                // Binanın içindeki birimler (madendeki işçi) görülemez ve hedeflenemez
                if (u != null && u.IsAlive && !u.IsHiddenInBuilding && u.OwnerId != playerId && IsCellVisible(u.GridCell))
                {
                    visibleEnemies.Add(u);
                }
            }
            return visibleEnemies;
        }

        /// <summary>
        /// Belirtilen oyuncu için yalnızca görünür (Visible) hücrelerdeki düşman binalarını döndürür (FAZ 6).
        /// </summary>
        public List<Building> GetVisibleEnemyBuildings(int playerId)
        {
            List<Building> visibleBuildings = new List<Building>();
            for (int i = 0; i < trackedBuildings.Count; i++)
            {
                Building b = trackedBuildings[i];
                if (b != null && b.IsAlive && b.OwnerId != playerId && IsBuildingFootprintVisible(b))
                {
                    visibleBuildings.Add(b);
                }
            }
            return visibleBuildings;
        }

        /// <summary>
        /// Haritayı 3x3 bölge ızgarasına bölerek hücrenin bölge adını döndürür:
        /// NorthWest, North, NorthEast, West, Center, East, SouthWest, South, SouthEast (FAZ 6).
        /// </summary>
        public string GetRegionName(Vector2Int cell)
        {
            return ComputeRegionName(cell, gridSize);
        }

        public static string ComputeRegionName(Vector2Int cell, Vector2Int mapSize)
        {
            int col = Mathf.Clamp((cell.x * 3) / Mathf.Max(1, mapSize.x), 0, 2);
            int row = Mathf.Clamp((cell.y * 3) / Mathf.Max(1, mapSize.y), 0, 2);

            string[,] names = new string[3, 3]
            {
                { "SouthWest", "West",   "NorthWest" },
                { "South",     "Center", "North"     },
                { "SouthEast", "East",   "NorthEast" }
            };

            return names[col, row];
        }

        /// <summary>
        /// Saf C# görünürlük matrisi ve düşman özeti hesaplayıcısı (NUnit testlerinde ve doğrulamada kullanılır).
        /// </summary>
        public static List<VisibleEnemySummary> ComputeVisibleEnemiesPure(
            Vector2Int mapSize,
            IReadOnlyList<(Vector2Int cell, int visionRadius)> friendlyVisionSources,
            IReadOnlyList<(UnitType unitType, Vector2Int cell)> allEnemyUnits)
        {
            bool[,] visibleMap = new bool[mapSize.x, mapSize.y];

            if (friendlyVisionSources != null)
            {
                for (int i = 0; i < friendlyVisionSources.Count; i++)
                {
                    Vector2Int center = friendlyVisionSources[i].cell;
                    int r = Mathf.Max(1, friendlyVisionSources[i].visionRadius);
                    int rSq = r * r;
                    int minX = Mathf.Max(0, center.x - r);
                    int maxX = Mathf.Min(mapSize.x - 1, center.x + r);
                    int minY = Mathf.Max(0, center.y - r);
                    int maxY = Mathf.Min(mapSize.y - 1, center.y + r);

                    for (int x = minX; x <= maxX; x++)
                    {
                        for (int y = minY; y <= maxY; y++)
                        {
                            int dx = x - center.x;
                            int dy = y - center.y;
                            if (dx * dx + dy * dy <= rSq)
                            {
                                visibleMap[x, y] = true;
                            }
                        }
                    }
                }
            }

            Dictionary<(UnitType, string), (int count, Vector2Int sampleCell)> grouped =
                new Dictionary<(UnitType, string), (int count, Vector2Int sampleCell)>();

            if (allEnemyUnits != null)
            {
                for (int i = 0; i < allEnemyUnits.Count; i++)
                {
                    Vector2Int c = allEnemyUnits[i].cell;
                    if (c.x < 0 || c.x >= mapSize.x || c.y < 0 || c.y >= mapSize.y)
                        continue;
                    if (!visibleMap[c.x, c.y])
                        continue;

                    string region = ComputeRegionName(c, mapSize);
                    var key = (allEnemyUnits[i].unitType, region);
                    if (grouped.TryGetValue(key, out var existing))
                        grouped[key] = (existing.count + 1, existing.sampleCell);
                    else
                        grouped[key] = (1, c);
                }
            }

            List<VisibleEnemySummary> result = new List<VisibleEnemySummary>();
            foreach (var kvp in grouped)
            {
                result.Add(new VisibleEnemySummary
                {
                    UnitType = kvp.Key.Item1,
                    RegionName = kvp.Key.Item2,
                    Count = kvp.Value.count,
                    SampleCell = kvp.Value.sampleCell
                });
            }
            return result;
        }

        private void UpdateSingleUnitVisibility(Unit u)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            if (u.OwnerId == localId)
            {
                u.SetFogVisibility(true);
            }
            else
            {
                u.SetFogVisibility(IsCellVisible(u.GridCell));
            }
        }

        private void UpdateSingleBuildingVisibility(Building b)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            if (b.OwnerId == localId)
            {
                b.SetFogVisibility(true);
            }
            else
            {
                b.SetFogVisibility(IsBuildingFootprintVisible(b));
            }
        }
    }
}
