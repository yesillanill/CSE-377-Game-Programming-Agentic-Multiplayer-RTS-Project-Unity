#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using RTS.Core;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// "Binanın dibi" (BuildingAdjacency) ve yangın hedef seçimi / yayılması (FireRules) için EditMode testleri.
    /// </summary>
    [TestFixture]
    public class FireRulesTests
    {
        private static readonly Vector2Int Bl = new Vector2Int(10, 10);
        private static readonly Vector2Int Fp2 = new Vector2Int(2, 2);

        // ============================================================== binanın dibi
        [Test]
        public void Adjacency_OnlyTheFirstRingAroundTheFootprintCounts()
        {
            Assert.IsTrue(BuildingAdjacency.IsAdjacent(new Vector2Int(9, 10), Bl, Fp2), "left side");
            Assert.IsTrue(BuildingAdjacency.IsAdjacent(new Vector2Int(12, 11), Bl, Fp2), "right side");
            Assert.IsTrue(BuildingAdjacency.IsAdjacent(new Vector2Int(11, 12), Bl, Fp2), "top side");
            Assert.IsTrue(BuildingAdjacency.IsAdjacent(new Vector2Int(9, 9), Bl, Fp2), "corner");
            Assert.IsFalse(BuildingAdjacency.IsAdjacent(new Vector2Int(10, 10), Bl, Fp2), "inside the footprint");
            Assert.IsFalse(BuildingAdjacency.IsAdjacent(new Vector2Int(8, 10), Bl, Fp2), "two cells away");
            Assert.IsFalse(BuildingAdjacency.IsAdjacent(new Vector2Int(13, 13), Bl, Fp2), "second ring corner");
        }

        [Test]
        public void Adjacency_SidesComeBeforeCorners()
        {
            List<Vector2Int> cells = BuildingAdjacency.AdjacentCells(Bl, Fp2);
            Assert.AreEqual(12, cells.Count, "2x2: 8 side + 4 corner cells");
            for (int i = 0; i < 8; i++) Assert.IsTrue(BuildingAdjacency.IsSideAdjacent(cells[i], Bl, Fp2), $"side {i}");
            for (int i = 8; i < 12; i++) Assert.IsFalse(BuildingAdjacency.IsSideAdjacent(cells[i], Bl, Fp2), $"corner {i}");
            Assert.AreEqual(8, BuildingAdjacency.AdjacentCells(Bl, Vector2Int.one).Count, "1x1 wall");
            Assert.AreEqual(16, BuildingAdjacency.AdjacentCells(Bl, new Vector2Int(3, 3)).Count, "3x3");
            foreach (Vector2Int c in cells) Assert.IsTrue(BuildingAdjacency.IsAdjacent(c, Bl, Fp2));
        }

        // ============================================================== hedef seçimi
        [Test]
        public void TownCenter_IsPickedLessOftenWhenOtherBuildingsExist()
        {
            Assert.AreEqual(1f, FireRules.PickWeight(BuildingType.TownCenter, false), "only the TC: it can still burn");
            Assert.AreEqual(FireRules.TownCenterWeight, FireRules.PickWeight(BuildingType.TownCenter, true));
            Assert.AreEqual(1f, FireRules.PickWeight(BuildingType.House, true));

            // TC + 3 houses: TC share = 0.25 / 3.25 ≈ 7.7% instead of 25%
            List<float> w = new List<float> { 0.25f, 1f, 1f, 1f };
            int tc = 0;
            const int n = 4000;
            for (int i = 0; i < n; i++) if (FireRules.PickWeighted(w, (i + 0.5f) / n) == 0) tc++;
            Assert.AreEqual(0.25f / 3.25f, tc / (float)n, 0.01f);
        }

        [Test]
        public void PickWeighted_EdgeCases()
        {
            Assert.AreEqual(-1, FireRules.PickWeighted(new List<float>(), 0.5f));
            Assert.AreEqual(-1, FireRules.PickWeighted(new List<float> { 0f, 0f }, 0.5f));
            Assert.AreEqual(1, FireRules.PickWeighted(new List<float> { 0f, 2f }, 0f));
            Assert.AreEqual(1, FireRules.PickWeighted(new List<float> { 1f, 1f }, 1f), "r = 1 picks the last positive weight");
            Assert.AreEqual(0, FireRules.PickWeighted(new List<float> { 1f, 1f }, 0.49f));
        }

        // ============================================================== yakınlık ve aynı anda tutuşma
        [Test]
        public void FootprintGap_CountsEmptyCellsBetweenBuildings()
        {
            Assert.AreEqual(0, FireRules.FootprintGap(Bl, Fp2, new Vector2Int(12, 10), Fp2), "touching");
            Assert.AreEqual(1, FireRules.FootprintGap(Bl, Fp2, new Vector2Int(13, 10), Fp2), "one empty column");
            Assert.AreEqual(4, FireRules.FootprintGap(Bl, Fp2, new Vector2Int(10, 16), Fp2));
            Assert.AreEqual(5, FireRules.FootprintGap(Bl, Fp2, new Vector2Int(17, 17), Fp2), "diagonal: the larger axis gap");
            Assert.IsTrue(FireRules.AreNear(Bl, Fp2, new Vector2Int(10, 16), Fp2));
            Assert.IsFalse(FireRules.AreNear(Bl, Fp2, new Vector2Int(17, 17), Fp2));
            Assert.AreEqual(FireRules.FootprintGap(Bl, Fp2, new Vector2Int(3, 3), new Vector2Int(3, 3)),
                FireRules.FootprintGap(new Vector2Int(3, 3), new Vector2Int(3, 3), Bl, Fp2), "symmetric");
        }

        [Test]
        public void Cluster_NearBuildingsMayIgniteTogether_FarOnesNever_AtMostThree()
        {
            var shapes = new List<(Vector2Int bl, Vector2Int fp)>
            {
                (Bl, Fp2),                          // 0 primary
                (new Vector2Int(13, 10), Fp2),      // 1 gap 1
                (new Vector2Int(10, 14), Fp2),      // 2 gap 2
                (new Vector2Int(6, 10), Fp2),       // 3 gap 2
                (new Vector2Int(30, 30), Fp2),      // 4 far away
            };
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, FireRules.ChooseCluster(shapes, 0, () => 0f),
                "always-ignite random: nearest first, capped at MaxBurningBuildings");
            CollectionAssert.AreEqual(new[] { 0 }, FireRules.ChooseCluster(shapes, 0, () => 0.99f), "never-ignite random: only the primary");
            CollectionAssert.AreEqual(new[] { 4 }, FireRules.ChooseCluster(shapes, 4, () => 0f), "isolated building burns alone");

            // Alternating random: 1 ignites (0.1), 2 does not (0.9), 3 ignites (0.1)
            float[] seq = { 0.1f, 0.9f, 0.1f };
            int k = 0;
            CollectionAssert.AreEqual(new[] { 0, 1, 3 }, FireRules.ChooseCluster(shapes, 0, () => seq[k++ % seq.Length]));
            Assert.IsEmpty(FireRules.ChooseCluster(shapes, 9, () => 0f));
        }

        [Test]
        public void SpreadSettings_AreSane()
        {
            Assert.GreaterOrEqual(FireRules.MaxBurningBuildings, 2, "several buildings can burn at once");
            Assert.That(FireRules.ClusterIgniteChance, Is.InRange(0.01f, 0.99f));
            Assert.That(FireRules.SpreadChanceUnattended, Is.InRange(0.01f, 0.99f));
            Assert.Greater(FireRules.SpreadIntervalSeconds, 0f);
        }
    }
}
#endif
