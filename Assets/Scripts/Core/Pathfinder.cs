using System;
using System.Collections.Generic;
using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Sekiz yönlü (Octile Heuristic) ve Min-Heap tabanlı özel A* yol bulma sınıfı (FAZ 2).
    /// Hedef hücre yürünemez ise en yakın yürünebilir hücreye (GetNearestWalkable) yönlendirir.
    /// </summary>
    public static class Pathfinder
    {
        private const float StraightCost = 1.0f;
        private const float DiagonalCost = 1.41421356f;

        /// <summary>
        /// Aktif GridManager.Instance üzerinden A* yol araması yapar.
        /// </summary>
        public static List<Vector2Int> FindPath(Vector2Int startCell, Vector2Int targetCell)
        {
            if (GridManager.Instance == null)
                return new List<Vector2Int>();

            return FindPath(GridManager.Instance, startCell, targetCell);
        }

        /// <summary>
        /// Verilen IGridProvider (GridManager veya test grid'i) üzerinde A* yol araması yapar.
        /// </summary>
        public static List<Vector2Int> FindPath(IGridProvider grid, Vector2Int startCell, Vector2Int targetCell)
        {
            if (grid == null || !grid.IsInBounds(startCell))
                return new List<Vector2Int>();

            // Başlangıç hücresi engelli ise en yakın yürünebilir hücreden başla
            if (!grid.IsWalkable(startCell))
            {
                startCell = grid.GetNearestWalkable(startCell, 8);
                if (!grid.IsWalkable(startCell))
                    return new List<Vector2Int>();
            }

            // Hedef hücre yürünemez ise en yakın yürünebilir hücreyi hedef al
            if (!grid.IsWalkable(targetCell))
            {
                targetCell = grid.GetNearestWalkable(targetCell, 16);
                if (!grid.IsWalkable(targetCell))
                    return new List<Vector2Int>();
            }

            if (startCell == targetCell)
                return new List<Vector2Int>();

            MinHeap openSet = new MinHeap(128);
            HashSet<Vector2Int> closedSet = new HashSet<Vector2Int>();
            Dictionary<Vector2Int, Vector2Int> cameFrom = new Dictionary<Vector2Int, Vector2Int>();
            Dictionary<Vector2Int, float> gScore = new Dictionary<Vector2Int, float>();

            gScore[startCell] = 0f;
            openSet.Push(startCell, OctileHeuristic(startCell, targetCell));

            int maxIterations = grid.MapSize.x * grid.MapSize.y;
            int iterations = 0;

            while (openSet.Count > 0 && iterations < maxIterations)
            {
                Vector2Int current = openSet.Pop();

                if (current == targetCell)
                {
                    return ReconstructPath(cameFrom, current, startCell);
                }

                // Heap'teki eski (daha kötü skorlu) kopyalar atlanır ve deneme sınırına sayılmaz;
                // aksi halde uzun dolambaçlı yollar sınır dolduğu için bulunamıyordu.
                if (!closedSet.Add(current))
                    continue;

                iterations++;

                float currentG = gScore[current];
                List<Vector2Int> neighbors = grid.GetNeighbors(current);

                for (int i = 0; i < neighbors.Count; i++)
                {
                    Vector2Int neighbor = neighbors[i];
                    if (closedSet.Contains(neighbor))
                        continue;

                    bool isDiagonal = (neighbor.x != current.x) && (neighbor.y != current.y);
                    float stepCost = isDiagonal ? DiagonalCost : StraightCost;
                    float tentativeG = currentG + stepCost;

                    if (!gScore.TryGetValue(neighbor, out float existingG) || tentativeG < existingG)
                    {
                        cameFrom[neighbor] = current;
                        gScore[neighbor] = tentativeG;
                        float fScore = tentativeG + OctileHeuristic(neighbor, targetCell);
                        openSet.Push(neighbor, fScore);
                    }
                }
            }

            // Hedefe ulaşılabilir bir yol bulunamadı
            return new List<Vector2Int>();
        }

        /// <summary>
        /// 8 yönlü ızgara için Octile mesafe sezgiseli (heuristic).
        /// </summary>
        public static float OctileHeuristic(Vector2Int a, Vector2Int b)
        {
            int dx = Mathf.Abs(a.x - b.x);
            int dy = Mathf.Abs(a.y - b.y);
            int minD = Mathf.Min(dx, dy);
            int maxD = Mathf.Max(dx, dy);
            return DiagonalCost * minD + StraightCost * (maxD - minD);
        }

        private static List<Vector2Int> ReconstructPath(
            Dictionary<Vector2Int, Vector2Int> cameFrom,
            Vector2Int current,
            Vector2Int start)
        {
            List<Vector2Int> path = new List<Vector2Int>();
            while (current != start)
            {
                path.Add(current);
                current = cameFrom[current];
            }
            path.Reverse();
            return path;
        }

        /// <summary>
        /// .NET Standard 2.1 uyumlu hafif ikili Min-Heap (PriorityQueue).
        /// </summary>
        private class MinHeap
        {
            private struct Node
            {
                public Vector2Int Cell;
                public float Priority;
            }

            private Node[] items;
            private int count;

            public int Count => count;

            public MinHeap(int capacity)
            {
                items = new Node[Mathf.Max(16, capacity)];
                count = 0;
            }

            public void Push(Vector2Int cell, float priority)
            {
                if (count >= items.Length)
                {
                    Array.Resize(ref items, items.Length * 2);
                }

                items[count] = new Node { Cell = cell, Priority = priority };
                SiftUp(count);
                count++;
            }

            public Vector2Int Pop()
            {
                Vector2Int result = items[0].Cell;
                count--;
                if (count > 0)
                {
                    items[0] = items[count];
                    SiftDown(0);
                }
                return result;
            }

            private void SiftUp(int index)
            {
                while (index > 0)
                {
                    int parent = (index - 1) >> 1;
                    if (items[index].Priority >= items[parent].Priority)
                        break;

                    Node tmp = items[index];
                    items[index] = items[parent];
                    items[parent] = tmp;
                    index = parent;
                }
            }

            private void SiftDown(int index)
            {
                while (true)
                {
                    int left = (index << 1) + 1;
                    int right = left + 1;
                    int smallest = index;

                    if (left < count && items[left].Priority < items[smallest].Priority)
                        smallest = left;
                    if (right < count && items[right].Priority < items[smallest].Priority)
                        smallest = right;

                    if (smallest == index)
                        break;

                    Node tmp = items[index];
                    items[index] = items[smallest];
                    items[smallest] = tmp;
                    index = smallest;
                }
            }
        }
    }
}

