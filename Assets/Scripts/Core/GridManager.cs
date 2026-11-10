using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace RTS.Core
{
    /// <summary>
    /// Pathfinder'ın hem sahnedeki GridManager hem de EditMode NUnit testlerindeki
    /// saf C# ızgara modelleriyle çalışabilmesini sağlayan arayüz.
    /// </summary>
    public interface IGridProvider
    {
        Vector2Int MapSize { get; }
        bool IsInBounds(Vector2Int cell);
        bool IsWalkable(Vector2Int cell);
        List<Vector2Int> GetNeighbors(Vector2Int cell);
        Vector2Int GetNearestWalkable(Vector2Int targetCell, int maxRadius = 32);
    }

    /// <summary>
    /// Tüm hücre dönüşümlerini, engel sorgularını ve komşuluk hesaplarını yöneten merkezi sınıf (Kural 8).
    /// Dinamik engeller (binalar, kaynak düğümleri) SetBlocked / SetFootprintBlocked ile işaretlenir.
    /// </summary>
    public class GridManager : MonoBehaviour, IGridProvider
    {
        public static GridManager Instance { get; private set; }

        [Header("Tilemap Referansları")]
        [SerializeField] private Tilemap groundTilemap;
        [SerializeField] private Tilemap obstaclesTilemap;

        [Header("Harita Ayarları")]
        [SerializeField] private Vector2Int mapSize = new Vector2Int(64, 64);
        [SerializeField] private bool drawUnwalkableGizmos = true;

        // Dinamik olarak kapatılan hücreler (binalar ve kaynak düğümleri)
        private readonly HashSet<Vector2Int> dynamicBlockedCells = new HashSet<Vector2Int>();

        // 8 yönlü hareket ofsetleri (4 ana yön + 4 çapraz yön)
        private static readonly Vector2Int[] Directions8 = new Vector2Int[]
        {
            new Vector2Int(0, 1),   // Kuzey
            new Vector2Int(1, 0),   // Doğu
            new Vector2Int(0, -1),  // Güney
            new Vector2Int(-1, 0),  // Batı
            new Vector2Int(1, 1),   // Kuzeydoğu
            new Vector2Int(1, -1),  // Güneydoğu
            new Vector2Int(-1, -1), // Güneybatı
            new Vector2Int(-1, 1)   // Kuzeybatı
        };

        public Vector2Int MapSize => mapSize;
        public Tilemap GroundTilemap => groundTilemap;
        public Tilemap ObstaclesTilemap => obstaclesTilemap;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            Physics2D.queriesHitTriggers = true;
            Physics2D.SyncTransforms();
            AutoFindTilemapsIfNeeded();
            CropTilemapsToPlayableBounds();
        }

        public void InitializeForTest(Vector2Int size)
        {
            Instance = this;
            mapSize = size;
            dynamicBlockedCells.Clear();
        }

        public void SetTilemaps(Tilemap ground, Tilemap obstacles)
        {
            groundTilemap = ground;
            obstaclesTilemap = obstacles;
            CropTilemapsToPlayableBounds();
        }

        /// <summary>
        /// Oyun alanı [0..mapSize.x-1, 0..mapSize.y-1] dışında kalan tüm fazla yeşil zemin ve engel tile'larını temizler.
        /// </summary>
        public void CropTilemapsToPlayableBounds()
        {
            CropSingleTilemap(groundTilemap);
            CropSingleTilemap(obstaclesTilemap);
            ClearLegacyCenterStoneStrip(obstaclesTilemap);
        }

        private static void ClearLegacyCenterStoneStrip(Tilemap tm)
        {
            if (tm == null) return;
            bool modified = false;
            for (int x = 28; x <= 35; x++)
            {
                for (int y = 31; y <= 32; y++)
                {
                    Vector3Int pos = new Vector3Int(x, y, 0);
                    if (tm.HasTile(pos))
                    {
                        tm.SetTile(pos, null);
                        modified = true;
                    }
                }
            }
            if (modified)
            {
                tm.CompressBounds();
            }
        }

        private void CropSingleTilemap(Tilemap tm)
        {
            if (tm == null) return;

            BoundsInt bounds = tm.cellBounds;
            bool modified = false;
            for (int x = bounds.xMin; x < bounds.xMax; x++)
            {
                for (int y = bounds.yMin; y < bounds.yMax; y++)
                {
                    if (x < 0 || x >= mapSize.x || y < 0 || y >= mapSize.y)
                    {
                        Vector3Int pos = new Vector3Int(x, y, 0);
                        if (tm.HasTile(pos))
                        {
                            tm.SetTile(pos, null);
                            modified = true;
                        }
                    }
                }
            }

            if (modified)
            {
                tm.CompressBounds();
            }
        }

        private void AutoFindTilemapsIfNeeded()
        {
            if (groundTilemap != null && obstaclesTilemap != null) return;

            Grid grid = FindAnyObjectByType<Grid>();
            if (grid != null)
            {
                Transform groundTr = grid.transform.Find("Ground");
                if (groundTr != null && groundTilemap == null)
                    groundTilemap = groundTr.GetComponent<Tilemap>();

                Transform obsTr = grid.transform.Find("Obstacles");
                if (obsTr != null && obstaclesTilemap == null)
                    obstaclesTilemap = obsTr.GetComponent<Tilemap>();
            }
        }

        /// <summary>
        /// Dünya koordinatını (Vector2) ızgara hücresine (Vector2Int) dönüştürür.
        /// </summary>
        public Vector2Int WorldToCell(Vector2 worldPos)
        {
            if (groundTilemap != null)
            {
                Vector3Int cell3 = groundTilemap.WorldToCell(new Vector3(worldPos.x, worldPos.y, 0f));
                return new Vector2Int(cell3.x, cell3.y);
            }
            return new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));
        }

        /// <summary>
        /// Izgara hücresinin (Vector2Int) dünya koordinatındaki merkez noktasını döndürür.
        /// </summary>
        public Vector2 CellToWorld(Vector2Int cell)
        {
            if (groundTilemap != null)
            {
                Vector3 world3 = groundTilemap.GetCellCenterWorld(new Vector3Int(cell.x, cell.y, 0));
                return new Vector2(world3.x, world3.y);
            }
            return new Vector2(cell.x + 0.5f, cell.y + 0.5f);
        }

        /// <summary>
        /// Verilen ızgara hücresi harita sınırları [0..mapSize.x-1, 0..mapSize.y-1] içinde mi?
        /// </summary>
        public bool IsInBounds(Vector2Int cell)
        {
            return cell.x >= 0 && cell.x < mapSize.x && cell.y >= 0 && cell.y < mapSize.y;
        }

        /// <summary>
        /// Hücre yürünebilir mi? Sınır dışıysa, Obstacles Tilemap'inde tile varsa veya
        /// SetBlocked ile işaretlenmişse false döner.
        /// </summary>
        public bool IsWalkable(Vector2Int cell)
        {
            if (!IsInBounds(cell))
                return false;

            if (dynamicBlockedCells.Contains(cell))
                return false;

            if (obstaclesTilemap != null && obstaclesTilemap.HasTile(new Vector3Int(cell.x, cell.y, 0)))
                return false;

            return true;
        }

        /// <summary>
        /// Tek bir hücreyi dinamik engel olarak işaretler veya açar (Kural 8).
        /// </summary>
        public void SetBlocked(Vector2Int cell, bool blocked)
        {
            if (blocked)
                dynamicBlockedCells.Add(cell);
            else
                dynamicBlockedCells.Remove(cell);
        }

        /// <summary>
        /// Birden fazla hücre kaplayan yapıların (bina footprint'i) tamamını bloklar veya açar.
        /// </summary>
        public void SetFootprintBlocked(Vector2Int bottomLeftCell, Vector2Int footprint, bool blocked)
        {
            for (int dx = 0; dx < footprint.x; dx++)
            {
                for (int dy = 0; dy < footprint.y; dy++)
                {
                    SetBlocked(new Vector2Int(bottomLeftCell.x + dx, bottomLeftCell.y + dy), blocked);
                }
            }
        }

        /// <summary>
        /// Verilen sol-alt hücreden başlayan footprint alanının tamamı yürünebilir ve sınır içinde mi?
        /// </summary>
        public bool IsAreaWalkable(Vector2Int bottomLeftCell, Vector2Int footprint)
        {
            for (int dx = 0; dx < footprint.x; dx++)
            {
                for (int dy = 0; dy < footprint.y; dy++)
                {
                    Vector2Int c = new Vector2Int(bottomLeftCell.x + dx, bottomLeftCell.y + dy);
                    if (!IsWalkable(c))
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 8 yönlü komşuları döndürür. Çapraz geçişlerde köşe kesmeyi (corner cutting) engeller:
        /// çapraz komşuya geçebilmek için iki dikey/yatay komşunun da yürünebilir olması şarttır.
        /// </summary>
        public List<Vector2Int> GetNeighbors(Vector2Int cell)
        {
            List<Vector2Int> neighbors = new List<Vector2Int>(8);

            for (int i = 0; i < Directions8.Length; i++)
            {
                Vector2Int dir = Directions8[i];
                Vector2Int next = cell + dir;

                if (!IsWalkable(next))
                    continue;

                // Çapraz hareket ise köşe kesmeyi engelle
                if (dir.x != 0 && dir.y != 0)
                {
                    Vector2Int sideA = new Vector2Int(cell.x + dir.x, cell.y);
                    Vector2Int sideB = new Vector2Int(cell.x, cell.y + dir.y);
                    if (!IsWalkable(sideA) || !IsWalkable(sideB))
                        continue;
                }

                neighbors.Add(next);
            }

            return neighbors;
        }

        /// <summary>
        /// Hedef hücre yürünemez ise halka halka (ring-by-ring) dışarı doğru arayarak
        /// en yakın yürünebilir hücreyi bulur.
        /// </summary>
        public Vector2Int GetNearestWalkable(Vector2Int targetCell, int maxRadius = 32)
        {
            if (IsWalkable(targetCell))
                return targetCell;

            for (int r = 1; r <= maxRadius; r++)
            {
                Vector2Int bestCell = targetCell;
                float bestDistSq = float.MaxValue;
                bool foundInRing = false;

                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        // Sadece mevcut halkanın kenarlarını kontrol et
                        if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r)
                            continue;

                        Vector2Int candidate = new Vector2Int(targetCell.x + dx, targetCell.y + dy);
                        if (IsWalkable(candidate))
                        {
                            float dSq = dx * dx + dy * dy;
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                bestCell = candidate;
                                foundInRing = true;
                            }
                        }
                    }
                }

                if (foundInRing)
                    return bestCell;
            }

            return targetCell;
        }

        /// <summary>
        /// Bir binanın veya kaynağın etrafındaki en yakın yürünebilir komşu hücreyi bulur.
        /// </summary>
        public Vector2Int GetNearestWalkableAroundFootprint(Vector2Int bottomLeftCell, Vector2Int footprint, Vector2Int fromCell)
        {
            Vector2Int best = fromCell;
            float bestDist = float.MaxValue;
            bool found = false;

            for (int x = bottomLeftCell.x - 1; x <= bottomLeftCell.x + footprint.x; x++)
            {
                for (int y = bottomLeftCell.y - 1; y <= bottomLeftCell.y + footprint.y; y++)
                {
                    bool inside = x >= bottomLeftCell.x && x < bottomLeftCell.x + footprint.x &&
                                  y >= bottomLeftCell.y && y < bottomLeftCell.y + footprint.y;
                    if (inside) continue;

                    Vector2Int candidate = new Vector2Int(x, y);
                    if (IsWalkable(candidate))
                    {
                        float d = (candidate - fromCell).sqrMagnitude;
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = candidate;
                            found = true;
                        }
                    }
                }
            }

            return found ? best : GetNearestWalkable(bottomLeftCell);
        }

        public void ClearAllDynamicBlocked()
        {
            dynamicBlockedCells.Clear();
        }

        private void OnDrawGizmos()
        {
            if (!drawUnwalkableGizmos) return;

            Gizmos.color = new Color(1f, 0.15f, 0.15f, 0.35f);
            for (int x = 0; x < mapSize.x; x++)
            {
                for (int y = 0; y < mapSize.y; y++)
                {
                    Vector2Int c = new Vector2Int(x, y);
                    if (!IsWalkable(c))
                    {
                        Vector2 center = CellToWorld(c);
                        Gizmos.DrawCube(new Vector3(center.x, center.y, 0f), new Vector3(0.9f, 0.9f, 0.1f));
                    }
                }
            }
        }
    }
}
