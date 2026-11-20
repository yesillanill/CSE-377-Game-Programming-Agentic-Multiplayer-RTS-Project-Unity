using System;
using System.Collections.Generic;
using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Bir binanın "dibi": footprint'e bitişik (1. halka) hücreler. İşçiler inşa, tamir, yıkım ve yangın söndürme işini
    /// yalnızca bu hücrelerden yapar (uzaktan çalışmaz). Kenar hücreleri köşe hücrelerinden önce tercih edilir.
    /// </summary>
    public static class BuildingAdjacency
    {
        /// <summary>Hücrenin footprint dikdörtgenine x / y eksenindeki boşluğu (içindeyse 0).</summary>
        private static int Gap(int c, int min, int size)
        {
            int max = min + size - 1;
            if (c < min) return min - c;
            if (c > max) return c - max;
            return 0;
        }

        /// <summary>Hücre binaya bitişik mi (kenar veya köşe; footprint'in içi değil)?</summary>
        public static bool IsAdjacent(Vector2Int cell, Vector2Int bottomLeft, Vector2Int footprint)
        {
            int gx = Gap(cell.x, bottomLeft.x, footprint.x);
            int gy = Gap(cell.y, bottomLeft.y, footprint.y);
            return Mathf.Max(gx, gy) == 1;
        }

        /// <summary>Hücre binanın bir KENARINA bitişik mi (köşe çaprazı değil)?</summary>
        public static bool IsSideAdjacent(Vector2Int cell, Vector2Int bottomLeft, Vector2Int footprint)
        {
            int gx = Gap(cell.x, bottomLeft.x, footprint.x);
            int gy = Gap(cell.y, bottomLeft.y, footprint.y);
            return (gx == 1 && gy == 0) || (gx == 0 && gy == 1);
        }

        /// <summary>Bitişik hücreler: önce kenarlar, sonra köşeler (2x2 bina: 8 kenar + 4 köşe = 12 hücre).</summary>
        public static List<Vector2Int> AdjacentCells(Vector2Int bottomLeft, Vector2Int footprint)
        {
            List<Vector2Int> sides = new List<Vector2Int>();
            List<Vector2Int> corners = new List<Vector2Int>(4);
            for (int x = bottomLeft.x - 1; x <= bottomLeft.x + footprint.x; x++)
            {
                for (int y = bottomLeft.y - 1; y <= bottomLeft.y + footprint.y; y++)
                {
                    Vector2Int c = new Vector2Int(x, y);
                    if (!IsAdjacent(c, bottomLeft, footprint)) continue;
                    (IsSideAdjacent(c, bottomLeft, footprint) ? sides : corners).Add(c);
                }
            }
            sides.AddRange(corners);
            return sides;
        }
    }

    /// <summary>
    /// Yangın felaketinin hedef seçimi ve yayılması (DisasterManager kullanır; saf C#, EditMode testli):
    ///  - Yangın rastgele bir binada çıkar. Town Center, başka aday bina varken daha düşük ağırlıkla seçilir (eskiden
    ///    maçın başında çoğu zaman tek tamamlanmış bina olduğu için yangın hep Town Center'da çıkıyordu).
    ///  - Yangın başladığında ilk binaya yakın (<see cref="ClusterRadiusCells"/> hücre içindeki) her bina
    ///    <see cref="ClusterIgniteChance"/> olasılıkla AYNI ANDA tutuşur (en fazla <see cref="MaxBurningBuildings"/> bina).
    ///  - Başında söndüren işçi olmayan yanan bina, her <see cref="SpreadIntervalSeconds"/> saniyede
    ///    <see cref="SpreadChanceUnattended"/> olasılıkla yakınındaki bir binaya sıçrar.
    /// </summary>
    public static class FireRules
    {
        /// <summary>Başka aday bina varken Town Center'ın seçim ağırlığı (diğer binalar 1).</summary>
        public const float TownCenterWeight = 0.25f;

        /// <summary>Aynı anda yanabilecek en fazla bina sayısı (takım başına).</summary>
        public const int MaxBurningBuildings = 3;

        /// <summary>İki binanın footprint'leri arasındaki en fazla boşluk (hücre): bu kadar yakın binalar "komşu" sayılır.</summary>
        public const int ClusterRadiusCells = 4;

        /// <summary>Yangın başlarken her komşu binanın da tutuşma olasılığı.</summary>
        public const float ClusterIgniteChance = 0.45f;

        /// <summary>Söndürülmeyen yangının sıçrama denemesi aralığı (saniye).</summary>
        public const float SpreadIntervalSeconds = 6f;

        /// <summary>Başında söndüren işçi olmayan yanan binanın her denemede komşuya sıçrama olasılığı.</summary>
        public const float SpreadChanceUnattended = 0.35f;

        public static float PickWeight(BuildingType type, bool hasOtherCandidates)
        {
            return type == BuildingType.TownCenter && hasOtherCandidates ? TownCenterWeight : 1f;
        }

        /// <summary>Ağırlıklı rastgele seçim; r01 ∈ [0, 1). Ağırlıklar boşsa / sıfırsa -1.</summary>
        public static int PickWeighted(IList<float> weights, float r01)
        {
            if (weights == null || weights.Count == 0) return -1;
            float total = 0f;
            for (int i = 0; i < weights.Count; i++) total += Mathf.Max(0f, weights[i]);
            if (total <= 0f) return -1;
            float t = Mathf.Clamp01(r01) * total;
            for (int i = 0; i < weights.Count; i++)
            {
                float w = Mathf.Max(0f, weights[i]);
                if (t < w) return i;
                t -= w;
            }
            // r01 = 1 sınırı: son pozitif ağırlık
            for (int i = weights.Count - 1; i >= 0; i--) if (weights[i] > 0f) return i;
            return -1;
        }

        /// <summary>İki footprint arasındaki boşluk (Chebyshev, hücre): bitişik = 0, bir hücre ara = 1.</summary>
        public static int FootprintGap(Vector2Int blA, Vector2Int fpA, Vector2Int blB, Vector2Int fpB)
        {
            int gx = Mathf.Max(0, Mathf.Max(blB.x - (blA.x + fpA.x), blA.x - (blB.x + fpB.x)));
            int gy = Mathf.Max(0, Mathf.Max(blB.y - (blA.y + fpA.y), blA.y - (blB.y + fpB.y)));
            return Mathf.Max(gx, gy);
        }

        public static bool AreNear(Vector2Int blA, Vector2Int fpA, Vector2Int blB, Vector2Int fpB)
        {
            return FootprintGap(blA, fpA, blB, fpB) <= ClusterRadiusCells;
        }

        /// <summary>
        /// Yangın başlangıcında tutuşacak binalar: önce <paramref name="primary"/>, sonra ona yakın adaylar yakından uzağa
        /// sırayla, her biri <see cref="ClusterIgniteChance"/> olasılıkla (en fazla <paramref name="maxBuildings"/>).
        /// </summary>
        public static List<int> ChooseCluster(IList<(Vector2Int bl, Vector2Int fp)> candidates, int primary, Func<float> random01,
            int maxBuildings = MaxBurningBuildings, float chance = ClusterIgniteChance)
        {
            List<int> chosen = new List<int>();
            if (candidates == null || primary < 0 || primary >= candidates.Count) return chosen;
            chosen.Add(primary);

            List<(int index, int gap)> near = new List<(int, int)>();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i == primary) continue;
                int gap = FootprintGap(candidates[primary].bl, candidates[primary].fp, candidates[i].bl, candidates[i].fp);
                if (gap <= ClusterRadiusCells) near.Add((i, gap));
            }
            near.Sort((a, b) => a.gap != b.gap ? a.gap.CompareTo(b.gap) : a.index.CompareTo(b.index));

            for (int k = 0; k < near.Count && chosen.Count < maxBuildings; k++)
            {
                if (random01() < chance) chosen.Add(near[k].index);
            }
            return chosen;
        }
    }
}
