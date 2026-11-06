using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using UnityEngine;

namespace RTS.Units
{
    /// <summary>
    /// Birimin A* yolunu takip ederek hücre merkezleri boyunca ilerlemesini sağlar (FAZ 2).
    /// Kural 4 gereği yalnızca sahibi olan client (IsMine) hareketi simüle eder;
    /// diğer client'lar konumu PhotonTransformView üzerinden alır.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class UnitMovement : MonoBehaviourPun
    {
        private Unit unit;
        private readonly List<Vector2Int> currentPath = new List<Vector2Int>();
        private int pathIndex = 0;
        private Vector2Int currentTargetCell;
        private bool isMoving = false;

        // Birimlerin aynı hedef hücreye üst üste binmesini önleyen statik hücre rezervasyon tablosu
        private static readonly Dictionary<Vector2Int, UnitMovement> reservedTargetCells =
            new Dictionary<Vector2Int, UnitMovement>();
        private Vector2Int? myReservedCell = null;

        public bool IsMoving => isMoving;
        public Vector2Int CurrentTargetCell => currentTargetCell;

        private void Awake()
        {
            unit = GetComponent<Unit>();
        }

        private void OnDestroy()
        {
            ReleaseReservation();
        }

        private void Update()
        {
            if (unit == null || !unit.IsAlive || !unit.IsMine)
                return;

            if (!isMoving || pathIndex >= currentPath.Count)
                return;

            Vector2Int nextCell = currentPath[pathIndex];

            // Yol üzerindeki sonraki hücre dinamik olarak kapandıysa yolu yeniden hesapla
            if (GridManager.Instance != null && !GridManager.Instance.IsWalkable(nextCell) && pathIndex < currentPath.Count - 1)
            {
                RecalculatePath(currentTargetCell);
                if (!isMoving || pathIndex >= currentPath.Count)
                    return;
                nextCell = currentPath[pathIndex];
            }

            Vector2 targetWorld = GridManager.Instance != null
                ? GridManager.Instance.CellToWorld(nextCell)
                : new Vector2(nextCell.x + 0.5f, nextCell.y + 0.5f);

            Vector2 currentPos = transform.position;
            Vector2 delta = targetWorld - currentPos;

            // Yöne göre sprite yatay çevirme (flipX)
            if (Mathf.Abs(delta.x) > 0.02f && unit.MainSpriteRenderer != null)
            {
                unit.MainSpriteRenderer.flipX = delta.x < 0f;
            }

            float speed = unit.Data != null ? unit.Data.moveSpeed : 2.5f;
            float step = speed * Time.deltaTime;

            if (delta.magnitude <= step)
            {
                transform.position = new Vector3(targetWorld.x, targetWorld.y, 0f);
                pathIndex++;

                if (pathIndex >= currentPath.Count)
                {
                    StopMoving(setIdleState: unit.State == UnitState.Moving);
                }
            }
            else
            {
                Vector2 nextPos = currentPos + delta.normalized * step;
                transform.position = new Vector3(nextPos.x, nextPos.y, 0f);
            }
        }

        /// <summary>
        /// Birimi belirtilen hedef hücreye (veya doluysa çevresindeki uygun hücreye) A* ile yönlendirir.
        /// </summary>
        public void MoveToCell(Vector2Int targetCell, bool changeUnitStateToMoving = true, bool reserveCell = true)
        {
            if (unit == null || !unit.IsMine)
                return;

            if (reserveCell)
            {
                targetCell = FindAndReserveFreeCell(targetCell);
            }
            else if (GridManager.Instance != null && !GridManager.Instance.IsWalkable(targetCell))
            {
                targetCell = GridManager.Instance.GetNearestWalkable(targetCell, 12);
            }

            currentTargetCell = targetCell;
            RecalculatePath(targetCell);

            if (changeUnitStateToMoving && isMoving)
            {
                unit.SetState(UnitState.Moving);
            }
        }

        public void MoveToWorldPosition(Vector2 worldPos, bool changeUnitStateToMoving = true, bool reserveCell = true)
        {
            Vector2Int cell = GridManager.Instance != null
                ? GridManager.Instance.WorldToCell(worldPos)
                : new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));

            MoveToCell(cell, changeUnitStateToMoving, reserveCell);
        }

        /// <summary>
        /// Bir kaynağın veya binanın footprint çevresindeki en yakın boş (başka birimce rezerve edilmemiş)
        /// yürünebilir komşu hücreyi bulur, rezerve eder ve birimi oraya yönlendirir.
        /// </summary>
        public Vector2Int MoveToFootprintNeighbor(Vector2Int bottomLeftCell, Vector2Int footprint, bool changeUnitStateToMoving = false)
        {
            if (unit == null || !unit.IsMine)
                return bottomLeftCell;

            Vector2Int chosenCell = FindAndReserveAroundFootprint(bottomLeftCell, footprint);
            currentTargetCell = chosenCell;
            RecalculatePath(chosenCell);

            if (changeUnitStateToMoving && isMoving)
            {
                unit.SetState(UnitState.Moving);
            }

            return chosenCell;
        }

        public void StopMoving(bool setIdleState = true)
        {
            isMoving = false;
            currentPath.Clear();
            pathIndex = 0;

            if (setIdleState && unit != null && unit.State == UnitState.Moving)
            {
                unit.SetState(UnitState.Idle);
            }
        }

        private void RecalculatePath(Vector2Int targetCell)
        {
            Vector2Int startCell = unit.GridCell;
            currentPath.Clear();
            pathIndex = 0;

            if (startCell == targetCell)
            {
                Vector2 targetWorld = GridManager.Instance != null
                    ? GridManager.Instance.CellToWorld(targetCell)
                    : new Vector2(targetCell.x + 0.5f, targetCell.y + 0.5f);

                if (Vector2.Distance(transform.position, targetWorld) > 0.08f)
                {
                    currentPath.Add(targetCell);
                    isMoving = true;
                }
                else
                {
                    isMoving = false;
                }
                return;
            }

            List<Vector2Int> path = Pathfinder.FindPath(startCell, targetCell);

            if (path != null && path.Count > 0)
            {
                currentPath.AddRange(path);
                isMoving = true;
            }
            else
            {
                isMoving = false;
            }
        }

        private Vector2Int FindAndReserveAroundFootprint(Vector2Int bottomLeftCell, Vector2Int footprint)
        {
            ReleaseReservation();

            if (GridManager.Instance == null)
                return bottomLeftCell;

            Vector2Int fromCell = unit.GridCell;

            for (int ring = 1; ring <= 3; ring++)
            {
                Vector2Int bestCandidate = fromCell;
                float bestDistSq = float.MaxValue;
                bool foundInRing = false;

                int minX = bottomLeftCell.x - ring;
                int maxX = bottomLeftCell.x + footprint.x - 1 + ring;
                int minY = bottomLeftCell.y - ring;
                int maxY = bottomLeftCell.y + footprint.y - 1 + ring;

                for (int x = minX; x <= maxX; x++)
                {
                    for (int y = minY; y <= maxY; y++)
                    {
                        bool onRingBorder = (x == minX || x == maxX || y == minY || y == maxY);
                        if (!onRingBorder)
                            continue;

                        Vector2Int candidate = new Vector2Int(x, y);
                        if (!GridManager.Instance.IsWalkable(candidate))
                            continue;

                        bool isFree = !reservedTargetCells.TryGetValue(candidate, out UnitMovement existing) ||
                                      existing == null || existing == this || !existing.gameObject.activeInHierarchy;

                        if (!isFree)
                            continue;

                        float dSq = (candidate - fromCell).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestCandidate = candidate;
                            foundInRing = true;
                        }
                    }
                }

                if (foundInRing)
                {
                    reservedTargetCells[bestCandidate] = this;
                    myReservedCell = bestCandidate;
                    return bestCandidate;
                }
            }

            return GridManager.Instance.GetNearestWalkableAroundFootprint(bottomLeftCell, footprint, fromCell);
        }

        private Vector2Int FindAndReserveFreeCell(Vector2Int desiredCell)
        {
            ReleaseReservation();

            if (GridManager.Instance == null)
                return desiredCell;

            for (int r = 0; r <= 8; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (r > 0 && Mathf.Abs(dx) != r && Mathf.Abs(dy) != r)
                            continue;

                        Vector2Int candidate = new Vector2Int(desiredCell.x + dx, desiredCell.y + dy);
                        if (!GridManager.Instance.IsWalkable(candidate))
                            continue;

                        if (!reservedTargetCells.TryGetValue(candidate, out UnitMovement existing) ||
                            existing == null || existing == this)
                        {
                            reservedTargetCells[candidate] = this;
                            myReservedCell = candidate;
                            return candidate;
                        }
                    }
                }
            }

            return GridManager.Instance.GetNearestWalkable(desiredCell, 10);
        }

        private void ReleaseReservation()
        {
            if (myReservedCell.HasValue)
            {
                if (reservedTargetCells.TryGetValue(myReservedCell.Value, out UnitMovement holder) && holder == this)
                {
                    reservedTargetCells.Remove(myReservedCell.Value);
                }
                myReservedCell = null;
            }
        }

        /// <summary>
        /// Birden fazla birimi hedef hücre çevresine spiral formasyonla dağıtmak için
        /// yürünebilir hedef hücre listesi döndürür (FAZ 2).
        /// </summary>
        public static List<Vector2Int> ComputeSpiralFormationCells(Vector2Int centerCell, int count)
        {
            List<Vector2Int> cells = new List<Vector2Int>(Mathf.Max(1, count));
            if (count <= 0) return cells;

            HashSet<Vector2Int> used = new HashSet<Vector2Int>();

            // Spiral halkalarla merkezden dışarı doğru yürünebilir hücreleri topla
            for (int r = 0; r <= 16 && cells.Count < count; r++)
            {
                for (int dx = -r; dx <= r && cells.Count < count; dx++)
                {
                    for (int dy = -r; dy <= r && cells.Count < count; dy++)
                    {
                        if (r > 0 && Mathf.Abs(dx) != r && Mathf.Abs(dy) != r)
                            continue;

                        Vector2Int candidate = new Vector2Int(centerCell.x + dx, centerCell.y + dy);
                        bool walkable = GridManager.Instance == null || GridManager.Instance.IsWalkable(candidate);
                        if (walkable && used.Add(candidate))
                        {
                            cells.Add(candidate);
                        }
                    }
                }
            }

            while (cells.Count < count)
            {
                cells.Add(centerCell);
            }

            return cells;
        }
    }
}

