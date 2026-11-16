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
    ///
    /// Takım başına görünürlük (VsAI): yerel oyuncunun ızgarası (fogGrid) render / seçim için eskisi gibi kullanılır.
    /// <see cref="RegisterViewerTeam"/> ile kaydedilen ek takımlar (VsAI botu) için AYRI bir ızgara hesaplanır; bu ızgara
    /// hiçbir sprite'ı açıp kapatmaz, yalnızca o takımın sorgularında (GetVisibleEnemies(botTeam) vb.) kullanılır.
    /// Böylece bot yalnızca kendi birimlerinin gördüğünü bilir; insanın keşfettiği / gördüğü hiçbir şey bota geçmez.
    /// Çok oyunculu modda ek takım kaydı yoktur ve tüm sorgular yerel ızgaraya düşer (davranış değişmez).
    /// </summary>
    public class VisibilityService : MonoBehaviour
    {
        public static VisibilityService Instance { get; private set; }

        [Header("Güncelleme Ayarları")]
        [SerializeField] private float recalculateInterval = 0.2f;
        [SerializeField] private bool enableFogOfWar = true;

        private FogState[,] fogGrid;
        private Vector2Int gridSize = new Vector2Int(64, 64);

        // Yerel olmayan takımların (VsAI botu) kendi sis ızgaraları
        private readonly Dictionary<int, FogState[,]> extraTeamGrids = new Dictionary<int, FogState[,]>();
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
            List<int> teams = new List<int>(extraTeamGrids.Keys);
            foreach (int t in teams) extraTeamGrids[t] = new FogState[gridSize.x, gridSize.y];
        }

        /// <summary>
        /// Yerel oyuncu dışında görünürlüğü hesaplanacak takım (VsAI botu). Idempotent.
        /// </summary>
        public void RegisterViewerTeam(int team)
        {
            if (team <= 0 || team == ResourceManager.LocalPlayerActorNumber || extraTeamGrids.ContainsKey(team)) return;
            extraTeamGrids[team] = new FogState[gridSize.x, gridSize.y];
            ComputeTeamGrid(team, extraTeamGrids[team]);
        }

        /// <summary>
        /// Takımın ızgarası: yerel oyuncu → fogGrid. VsAI botu → kendi ızgarası (gerekirse otomatik kaydedilir).
        /// Diğer durumlarda (çok oyunculu) eski davranış: yerel ızgara.
        /// </summary>
        private FogState[,] GridFor(int team)
        {
            if (team == ResourceManager.LocalPlayerActorNumber) return fogGrid;
            if (extraTeamGrids.TryGetValue(team, out FogState[,] g)) return g;
            if (TeamContext.IsBotTeam(team))
            {
                RegisterViewerTeam(team);
                return extraTeamGrids[team];
            }
            return fogGrid;
        }

        /// <summary>Ek takımın ızgarasını yalnızca o takımın birim / binalarına göre günceller (render yok).</summary>
        private void ComputeTeamGrid(int team, FogState[,] grid)
        {
            if (!enableFogOfWar)
            {
                for (int x = 0; x < gridSize.x; x++)
                    for (int y = 0; y < gridSize.y; y++)
                        grid[x, y] = FogState.Visible;
                return;
            }

            for (int x = 0; x < gridSize.x; x++)
                for (int y = 0; y < gridSize.y; y++)
                    if (grid[x, y] == FogState.Visible) grid[x, y] = FogState.Explored;

            for (int i = 0; i < trackedUnits.Count; i++)
            {
                Unit u = trackedUnits[i];
                if (u == null || !u.IsAlive || u.OwnerId != team) continue;
                RevealCircle(grid, u.GridCell, u.Data != null ? Mathf.Max(1, u.Data.visionRadius) : 5);
            }
            for (int i = 0; i < trackedBuildings.Count; i++)
            {
                Building b = trackedBuildings[i];
                if (b == null || !b.IsAlive || b.OwnerId != team) continue;
                Vector2Int c = new Vector2Int(b.BottomLeftCell.x + b.Footprint.x / 2, b.BottomLeftCell.y + b.Footprint.y / 2);
                RevealCircle(grid, c, b.Data != null ? Mathf.Max(2, b.Data.visionRadius) : 8);
            }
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

            // VsAI: botun kendi ızgarası (yerel ızgaradan ve render'dan bağımsız)
            foreach (KeyValuePair<int, FogState[,]> kvp in extraTeamGrids)
            {
                ComputeTeamGrid(kvp.Key, kvp.Value);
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
                        RevealCircle(fogGrid, u.GridCell, radius);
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
                        RevealCircle(fogGrid, centerCell, radius);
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

        private void RevealCircle(FogState[,] grid, Vector2Int center, int radius)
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
                        grid[x, y] = FogState.Visible;
                    }
                }
            }
        }

        /// <summary>Yerel oyuncunun ızgarasına göre hücre görünür mü? (Render, seçim ve oyuncu komutları.)</summary>
        public bool IsCellVisible(Vector2Int cell)
        {
            return IsCellVisibleIn(fogGrid, cell);
        }

        /// <summary>Verilen takımın kendi ızgarasına göre hücre görünür mü?</summary>
        public bool IsCellVisible(int team, Vector2Int cell)
        {
            return IsCellVisibleIn(GridFor(team), cell);
        }

        private bool IsCellVisibleIn(FogState[,] grid, Vector2Int cell)
        {
            if (!enableFogOfWar) return true;
            if (grid == null) return true;
            if (cell.x < 0 || cell.x >= gridSize.x || cell.y < 0 || cell.y >= gridSize.y)
                return false;

            return grid[cell.x, cell.y] == FogState.Visible;
        }

        public FogState GetCellFogState(Vector2Int cell)
        {
            return GetCellFogStateIn(fogGrid, cell);
        }

        /// <summary>Verilen takımın ızgarasında hücrenin sis durumu (keşif kontrolü bot için kendi ızgarasından yapılır).</summary>
        public FogState GetCellFogState(int team, Vector2Int cell)
        {
            return GetCellFogStateIn(GridFor(team), cell);
        }

        private FogState GetCellFogStateIn(FogState[,] grid, Vector2Int cell)
        {
            if (grid == null || cell.x < 0 || cell.x >= gridSize.x || cell.y < 0 || cell.y >= gridSize.y)
                return FogState.Hidden;

            return grid[cell.x, cell.y];
        }

        public bool IsBuildingFootprintVisible(Building b)
        {
            return IsBuildingFootprintVisibleIn(fogGrid, b);
        }

        public bool IsBuildingFootprintVisible(int team, Building b)
        {
            return IsBuildingFootprintVisibleIn(GridFor(team), b);
        }

        private bool IsBuildingFootprintVisibleIn(FogState[,] grid, Building b)
        {
            if (b == null) return false;
            Vector2Int bl = b.BottomLeftCell;
            Vector2Int fp = b.Footprint;
            for (int dx = 0; dx < fp.x; dx++)
            {
                for (int dy = 0; dy < fp.y; dy++)
                {
                    if (IsCellVisibleIn(grid, new Vector2Int(bl.x + dx, bl.y + dy)))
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
            FogState[,] grid = GridFor(playerId); // sorgulayan takımın KENDİ görüşü

            for (int i = 0; i < trackedUnits.Count; i++)
            {
                Unit u = trackedUnits[i];
                // Binanın içindeki birim (madendeki işçi) görülemez
                if (u == null || !u.IsAlive || u.OwnerId == playerId || u.IsHiddenInBuilding)
                    continue;

                Vector2Int cell = u.GridCell;
                if (!IsCellVisibleIn(grid, cell))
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
            FogState[,] grid = GridFor(playerId);
            for (int i = 0; i < trackedUnits.Count; i++)
            {
                Unit u = trackedUnits[i];
                // Binanın içindeki birimler (madendeki işçi) görülemez ve hedeflenemez
                if (u != null && u.IsAlive && !u.IsHiddenInBuilding && u.OwnerId != playerId && IsCellVisibleIn(grid, u.GridCell))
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
            FogState[,] grid = GridFor(playerId);
            for (int i = 0; i < trackedBuildings.Count; i++)
            {
                Building b = trackedBuildings[i];
                if (b != null && b.IsAlive && b.OwnerId != playerId && IsBuildingFootprintVisibleIn(grid, b))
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
