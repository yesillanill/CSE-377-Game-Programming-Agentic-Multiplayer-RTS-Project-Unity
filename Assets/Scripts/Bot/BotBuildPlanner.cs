using System;
using System.Collections.Generic;
using RTS.Core;
using UnityEngine;

namespace RTS.Bot
{
    /// <summary>
    /// Botun bina önceliklendirmesi (saf; NUnit ile test edilir).
    /// İhtiyaç puanları heuristic'ten gelir (yemek açığı → Farm, altın açığı → Mine, tehdit → Tower/Wall, nüfus → House,
    /// üretim → Barracks/Stable, yangında kaybedilen → yeniden inşa) ve Laya'nın build_next olasılıklarıyla harmanlanır
    /// (BotPolicy.Blend). Üst sınırlar: kule sayısı (MaxTowers) ve kule+duvara ayrılan kaynak oranı (MaxDefenseShare),
    /// duvar için asgari ekonomi. Uygun olmayan seçenekler (BotPolicy.CandidateBuilds) hiç aday olmaz.
    /// </summary>
    public static class BotBuildPlanner
    {
        /// <summary>
        /// Şimdi kurulacak bina ("none" = bekle). defenseSpent / totalSpent: botun bu maçta kule+duvara ve toplamda harcadığı kaynak.
        /// </summary>
        public static string Plan(BotWorldView v, BotConfig cfg, Dictionary<string, float> layaBuild, float w,
            int defenseSpent = 0, int totalSpent = 0)
        {
            cfg = cfg ?? new BotConfig();
            var heur = BotPolicy.Heuristic(v, cfg);
            if (!heur.TryGetValue("build_next", out var scores)) return "none";
            Dictionary<string, float> final = BotPolicy.Blend(layaBuild, scores, layaBuild != null ? w : 0f);

            // Savunma kaynak oranı sınırı: aşıldıysa kule / duvar aday dışı
            float share = totalSpent > 0 ? (float)defenseSpent / totalSpent : 0f;
            if (share > cfg.MaxDefenseShare)
            {
                final.Remove("tower");
                final.Remove("wall");
            }
            if (v.Towers >= cfg.MaxTowers) final.Remove("tower");
            if (v.Workers < cfg.WallMinWorkers) final.Remove("wall");
            return final.Count == 0 ? "none" : BotPolicy.Argmax(final);
        }

        /// <summary>Puan tablosu (log ve testler için): seçenek → harmanlanmış puan.</summary>
        public static Dictionary<string, float> Scores(BotWorldView v, BotConfig cfg)
        {
            var heur = BotPolicy.Heuristic(v, cfg ?? new BotConfig());
            return heur.TryGetValue("build_next", out var s) ? s : new Dictionary<string, float>();
        }

        /// <summary>
        /// Merkez çevresinde halka halka arayıp ilk uygun yeri döndürür (deterministik). canPlace: footprint alanı uygun mu
        /// (yürünebilir + validator + keşfedilmiş — çağıran takımın KENDİ sis ızgarasıyla).
        /// </summary>
        public static bool FindSite(Vector2Int center, Vector2Int footprint, int minRadius, int maxRadius,
            Func<Vector2Int, bool> canPlace, out Vector2Int origin)
        {
            for (int radius = minRadius; radius <= maxRadius; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue; // yalnızca halka
                        Vector2Int cell = new Vector2Int(center.x + dx, center.y + dy);
                        if (canPlace(cell)) { origin = cell; return true; }
                    }
                }
            }
            origin = center;
            return false;
        }

        /// <summary>
        /// Kule yeri için hedef nokta: son saldırıların yönü (varsa), yoksa korunacak ekonomi binası (maden / tarla),
        /// yoksa düşmanın bilinen yaklaşma yönü. Üssün o tarafında, merkezden 'distance' hücre uzakta.
        /// </summary>
        public static Vector2Int TowerAnchor(Vector2Int baseCenter, Vector2 threatDirection, Vector2Int? protect, int distance = 5)
        {
            if (threatDirection.sqrMagnitude > 0.01f)
            {
                Vector2 d = threatDirection.normalized * distance;
                return baseCenter + new Vector2Int(Mathf.RoundToInt(d.x), Mathf.RoundToInt(d.y));
            }
            return protect ?? baseCenter;
        }
    }

    /// <summary>
    /// Basit ve sağlam duvar yerleşimi (saf; NUnit ile test edilir):
    ///  1. Üs merkezinden düşmanın bilinen yaklaşma yönüne (son görülen düşman / rakip başlangıç yönü / yoksa harita merkezi)
    ///     ±55°'lik, 'radius' yarıçaplı bir yay seçilir (darboğaz hattı).
    ///  2. Yayın ortasında en az 2 hücrelik KAPI bırakılır; kendi birimlerinin kaynak yolu hücreleri (keepOpen) duvar olmaz.
    ///  3. Yalnızca yürünebilir ve botun keşfettiği hücreler.
    ///  4. Pathfinding ile doğrulanır: duvarlar engel sayılarak üssün içinden yayın dışına yol kalmalı; kalmıyorsa kapı
    ///     genişletilir, yine olmazsa plan iptal edilir (boş liste).
    /// </summary>
    public static class BotWallPlanner
    {
        /// <summary>Var olan bir grid'e ek engeller ekleyen sanal grid (Pathfinder doğrulaması için).</summary>
        public sealed class BlockedGrid : IGridProvider
        {
            private readonly IGridProvider inner;
            private readonly HashSet<Vector2Int> blocked;
            public BlockedGrid(IGridProvider inner, HashSet<Vector2Int> blocked) { this.inner = inner; this.blocked = blocked; }
            public Vector2Int MapSize => inner.MapSize;
            public bool IsInBounds(Vector2Int c) => inner.IsInBounds(c);
            public bool IsWalkable(Vector2Int c) => inner.IsWalkable(c) && !blocked.Contains(c);
            public List<Vector2Int> GetNeighbors(Vector2Int c)
            {
                List<Vector2Int> n = inner.GetNeighbors(c);
                n.RemoveAll(x => blocked.Contains(x));
                return n;
            }
            public Vector2Int GetNearestWalkable(Vector2Int target, int maxRadius = 32)
            {
                if (IsWalkable(target)) return target;
                for (int r = 1; r <= maxRadius; r++)
                    for (int dx = -r; dx <= r; dx++)
                        for (int dy = -r; dy <= r; dy++)
                        {
                            Vector2Int c = new Vector2Int(target.x + dx, target.y + dy);
                            if (IsInBounds(c) && IsWalkable(c)) return c;
                        }
                return target;
            }
        }

        public static List<Vector2Int> Plan(IGridProvider grid, Vector2Int baseCenter, Vector2 threatDirection, int radius,
            int maxSegments, Func<Vector2Int, bool> isExplored, ICollection<Vector2Int> keepOpen)
        {
            List<Vector2Int> result = new List<Vector2Int>();
            if (grid == null || radius < 3) return result;
            Vector2 dir = threatDirection.sqrMagnitude > 0.01f ? threatDirection.normalized
                : ((Vector2)(grid.MapSize / 2 - baseCenter)).normalized;
            if (dir.sqrMagnitude < 0.01f) dir = Vector2.up;
            float dirAngle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

            // 1) yay hücreleri (açıya göre sıralı)
            List<(float angle, Vector2Int cell)> arc = new List<(float, Vector2Int)>();
            for (int dx = -radius - 1; dx <= radius + 1; dx++)
            {
                for (int dy = -radius - 1; dy <= radius + 1; dy++)
                {
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (Mathf.Abs(dist - radius) > 0.5f) continue;
                    float a = Mathf.DeltaAngle(dirAngle, Mathf.Atan2(dy, dx) * Mathf.Rad2Deg);
                    if (Mathf.Abs(a) > 55f) continue;
                    arc.Add((a, new Vector2Int(baseCenter.x + dx, baseCenter.y + dy)));
                }
            }
            arc.Sort((x, y) => x.angle.CompareTo(y.angle));
            if (arc.Count < 4) return result;

            // 2) kapı: yayın ortasındaki (açısı 0'a en yakın) 2 hücre
            int gateWidth = 2;
            for (int attempt = 0; attempt < 3; attempt++, gateWidth += 2)
            {
                HashSet<Vector2Int> gate = GateCells(arc, gateWidth);
                result.Clear();
                foreach (var (_, cell) in arc)
                {
                    if (gate.Contains(cell)) continue;
                    if (keepOpen != null && keepOpen.Contains(cell)) continue;
                    if (!grid.IsInBounds(cell) || !grid.IsWalkable(cell)) continue;
                    if (isExplored != null && !isExplored(cell)) continue;
                    result.Add(cell);
                }
                // segment sayısı sınırı: kapıya yakın olanlar öncelikli (darboğazı oluşturan kısım)
                if (result.Count > maxSegments)
                {
                    result.Sort((p, q) => AngleOf(p, baseCenter, dirAngle).CompareTo(AngleOf(q, baseCenter, dirAngle)));
                    result.RemoveRange(maxSegments, result.Count - maxSegments);
                }
                if (HasExit(grid, baseCenter, dir, radius, result)) return result;
            }
            result.Clear(); // güvenli bir kapı bulunamadı: duvar kurulmaz
            return result;
        }

        private static float AngleOf(Vector2Int cell, Vector2Int center, float dirAngle)
        {
            Vector2Int d = cell - center;
            return Mathf.Abs(Mathf.DeltaAngle(dirAngle, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg));
        }

        private static HashSet<Vector2Int> GateCells(List<(float angle, Vector2Int cell)> arc, int width)
        {
            List<(float, Vector2Int)> byCenter = new List<(float, Vector2Int)>(arc);
            byCenter.Sort((x, y) => Mathf.Abs(x.Item1).CompareTo(Mathf.Abs(y.Item1)));
            HashSet<Vector2Int> gate = new HashSet<Vector2Int>();
            for (int i = 0; i < byCenter.Count && gate.Count < width; i++) gate.Add(byCenter[i].Item2);
            return gate;
        }

        /// <summary>Duvarlar engel sayılarak üssün içinden yayın dışına (tehdit yönünde) yol kalıyor mu?</summary>
        public static bool HasExit(IGridProvider grid, Vector2Int baseCenter, Vector2 dir, int radius, ICollection<Vector2Int> walls)
        {
            BlockedGrid g = new BlockedGrid(grid, new HashSet<Vector2Int>(walls));
            Vector2Int inside = g.GetNearestWalkable(baseCenter, 4);
            Vector2 outsideF = (Vector2)baseCenter + dir.normalized * (radius + 4);
            Vector2Int outside = new Vector2Int(Mathf.RoundToInt(outsideF.x), Mathf.RoundToInt(outsideF.y));
            outside = new Vector2Int(Mathf.Clamp(outside.x, 0, grid.MapSize.x - 1), Mathf.Clamp(outside.y, 0, grid.MapSize.y - 1));
            outside = g.GetNearestWalkable(outside, 6);
            if (!g.IsWalkable(inside) || !g.IsWalkable(outside)) return false;
            List<Vector2Int> path = Pathfinder.FindPath(g, inside, outside);
            return path != null && path.Count > 0;
        }

        /// <summary>Bir yolun (ör. işçi → kaynak) duvarlarla tamamen kapanıp kapanmadığını kontrol eder.</summary>
        public static bool PathStillOpen(IGridProvider grid, Vector2Int from, Vector2Int to, ICollection<Vector2Int> walls)
        {
            BlockedGrid g = new BlockedGrid(grid, new HashSet<Vector2Int>(walls));
            List<Vector2Int> path = Pathfinder.FindPath(g, g.GetNearestWalkable(from, 4), g.GetNearestWalkable(to, 4));
            return path != null && path.Count > 0;
        }
    }
}
