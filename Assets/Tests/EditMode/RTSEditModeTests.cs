#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// FAZ 2 (Pathfinder), FAZ 3 (Deterministik ResourceSpawner), FAZ 4 (GameActionValidator),
    /// FAZ 5 (Counter, Silah / Zırh Yükseltme Hasar Hesabı) ve FAZ 6 (VisibilityService / Fog of War)
    /// için kapsamlı NUnit EditMode testleri.
    /// </summary>
    [TestFixture]
    public class RTSEditModeTests
    {
        /// <summary>
        /// Pathfinder testleri için hafif, saf C# IGridProvider gerçeklemesi.
        /// </summary>
        private class MockGridProvider : IGridProvider
        {
            public Vector2Int MapSize { get; }
            private readonly HashSet<Vector2Int> blocked = new HashSet<Vector2Int>();

            private static readonly Vector2Int[] Dirs8 = new Vector2Int[]
            {
                new Vector2Int(0, 1), new Vector2Int(1, 0), new Vector2Int(0, -1), new Vector2Int(-1, 0),
                new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1), new Vector2Int(-1, 1)
            };

            public MockGridProvider(int width, int height)
            {
                MapSize = new Vector2Int(width, height);
            }

            public void SetBlocked(int x, int y, bool isBlocked = true)
            {
                Vector2Int c = new Vector2Int(x, y);
                if (isBlocked) blocked.Add(c);
                else blocked.Remove(c);
            }

            public bool IsInBounds(Vector2Int cell)
            {
                return cell.x >= 0 && cell.x < MapSize.x && cell.y >= 0 && cell.y < MapSize.y;
            }

            public bool IsWalkable(Vector2Int cell)
            {
                return IsInBounds(cell) && !blocked.Contains(cell);
            }

            public List<Vector2Int> GetNeighbors(Vector2Int cell)
            {
                List<Vector2Int> list = new List<Vector2Int>(8);
                for (int i = 0; i < Dirs8.Length; i++)
                {
                    Vector2Int d = Dirs8[i];
                    Vector2Int next = cell + d;
                    if (!IsWalkable(next)) continue;

                    // Çaprazda köşe kesme kontrolü
                    if (d.x != 0 && d.y != 0)
                    {
                        if (!IsWalkable(new Vector2Int(cell.x + d.x, cell.y)) ||
                            !IsWalkable(new Vector2Int(cell.x, cell.y + d.y)))
                            continue;
                    }
                    list.Add(next);
                }
                return list;
            }

            public Vector2Int GetNearestWalkable(Vector2Int targetCell, int maxRadius = 32)
            {
                if (IsWalkable(targetCell)) return targetCell;
                for (int r = 1; r <= maxRadius; r++)
                {
                    Vector2Int best = targetCell;
                    float bestDist = float.MaxValue;
                    bool found = false;
                    for (int dx = -r; dx <= r; dx++)
                    {
                        for (int dy = -r; dy <= r; dy++)
                        {
                            if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                            Vector2Int cand = new Vector2Int(targetCell.x + dx, targetCell.y + dy);
                            if (IsWalkable(cand))
                            {
                                float d = dx * dx + dy * dy;
                                if (d < bestDist)
                                {
                                    bestDist = d;
                                    best = cand;
                                    found = true;
                                }
                            }
                        }
                    }
                    if (found) return best;
                }
                return targetCell;
            }
        }

        // =====================================================================
        // FAZ 2: PATHFINDER TESTLERİ
        // =====================================================================

        [Test]
        public void Pathfinder_StraightLine_FindsOptimalPath()
        {
            MockGridProvider grid = new MockGridProvider(16, 16);
            Vector2Int start = new Vector2Int(2, 2);
            Vector2Int target = new Vector2Int(7, 2);

            List<Vector2Int> path = Pathfinder.FindPath(grid, start, target);

            Assert.IsNotNull(path);
            Assert.AreEqual(5, path.Count, "Düz yatay yolda tam 5 adım olmalı.");
            Assert.AreEqual(target, path[path.Count - 1]);
        }

        [Test]
        public void Pathfinder_ObstacleWall_NavigatesAroundObstacle()
        {
            MockGridProvider grid = new MockGridProvider(16, 16);
            // x=5 boyunca y=0..6 arası duvar ör
            for (int y = 0; y <= 6; y++)
            {
                grid.SetBlocked(5, y, true);
            }

            Vector2Int start = new Vector2Int(2, 2);
            Vector2Int target = new Vector2Int(8, 2);

            List<Vector2Int> path = Pathfinder.FindPath(grid, start, target);

            Assert.IsNotNull(path);
            Assert.IsTrue(path.Count > 0, "Engel etrafından dolaşan bir yol bulunmalı.");
            Assert.AreEqual(target, path[path.Count - 1]);

            for (int i = 0; i < path.Count; i++)
            {
                Assert.IsTrue(grid.IsWalkable(path[i]), $"Yol üzerindeki {path[i]} hücresi yürünebilir olmalı!");
            }
        }

        [Test]
        public void Pathfinder_CompletelyWalledOffStart_ReturnsEmptyPath()
        {
            MockGridProvider grid = new MockGridProvider(16, 16);
            Vector2Int start = new Vector2Int(2, 2);
            // Başlangıç hücresinin etrafını tamamen kapat
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    grid.SetBlocked(start.x + dx, start.y + dy, true);
                }
            }

            List<Vector2Int> path = Pathfinder.FindPath(grid, start, new Vector2Int(10, 10));

            Assert.IsNotNull(path);
            Assert.AreEqual(0, path.Count, "Ulaşılamaz hedef için boş yol dönmeli.");
        }

        [Test]
        public void Pathfinder_DiagonalCornerBlocked_DoesNotCutCorner()
        {
            MockGridProvider grid = new MockGridProvider(10, 10);
            // (2,2)'den (3,3)'e çapraz geçişte (3,2) engelini koy -> köşe kesmemeli!
            grid.SetBlocked(3, 2, true);

            List<Vector2Int> path = Pathfinder.FindPath(grid, new Vector2Int(2, 2), new Vector2Int(3, 3));

            Assert.IsNotNull(path);
            Assert.IsTrue(path.Count >= 2, "Köşe kesmeden önce (2,3) sonra (3,3) üzerinden en az 2 adımda gitmeli.");
            Assert.AreEqual(new Vector2Int(2, 3), path[0]);
            Assert.AreEqual(new Vector2Int(3, 3), path[1]);
        }

        // =====================================================================
        // FAZ 3: DETERMİNİSTİK RESOURCE SPAWNER TESTLERİ
        // =====================================================================

        [Test]
        public void ResourceSpawner_SameSeed_ProducesIdenticalLayout()
        {
            int seed = 987654321;
            Vector2Int mapSize = new Vector2Int(64, 64);
            Vector2Int p1 = new Vector2Int(8, 8);
            Vector2Int p2 = new Vector2Int(55, 55);

            List<ResourceSpawnEntry> layoutA = ResourceSpawner.GenerateDeterministicLayout(seed, mapSize, p1, p2, _ => true);
            List<ResourceSpawnEntry> layoutB = ResourceSpawner.GenerateDeterministicLayout(seed, mapSize, p1, p2, _ => true);

            Assert.AreEqual(layoutA.Count, layoutB.Count);
            Assert.AreEqual(150, layoutA.Count, "120 ağaç + 20 çalı + 10 altın = 150 kaynak düğümü üretilmeli.");
            Assert.AreEqual(
                ResourceSpawner.ComputeLayoutChecksum(layoutA),
                ResourceSpawner.ComputeLayoutChecksum(layoutB),
                "Aynı seed iki farklı client'ta birebir aynı koordinatları üretmeli.");
        }

        [Test]
        public void ConnectionLossRules_SilenceAndCountdown()
        {
            Assert.IsFalse(RTS.Networking.ConnectionLossRules.IsSilent(10000, 8000, 3f), "2 sn sessizlik eşiği (3 sn) aşmaz.");
            Assert.IsTrue(RTS.Networking.ConnectionLossRules.IsSilent(10000, 6500, 3f), "3.5 sn sessizlik bağlantı kopması sayılır.");
            Assert.IsTrue(RTS.Networking.ConnectionLossRules.IsSilent(int.MinValue + 2000, int.MaxValue - 2000, 3f),
                "Photon zamanı taşsa da (int wrap) fark doğru hesaplanır.");

            Assert.AreEqual(10, RTS.Networking.ConnectionLossRules.SecondsLeft(110f, 100f));
            Assert.AreEqual(10, RTS.Networking.ConnectionLossRules.SecondsLeft(110f, 100.2f), "Kesirli saniye yukarı yuvarlanır.");
            Assert.AreEqual(1, RTS.Networking.ConnectionLossRules.SecondsLeft(110f, 109.5f));
            Assert.AreEqual(0, RTS.Networking.ConnectionLossRules.SecondsLeft(110f, 111f), "Süre dolunca 0 (negatif değil).");
            Assert.AreEqual(10f, RTS.Networking.ConnectionLossRules.ReconnectCountdownSeconds);
        }

        [Test]
        public void LobbyRoomOptions_KeepDisconnectedPlayerSlotForReconnect()
        {
            Photon.Realtime.RoomOptions o = LobbyManager.BuildRoomOptions(GameMode.Medieval);
            Assert.Greater(o.PlayerTtl, (int)(RTS.Networking.ConnectionLossRules.ReconnectCountdownSeconds * 1000f),
                "Kopan oyuncunun odadaki yeri geri sayımdan uzun tutulmalı.");
            Assert.IsFalse(o.CleanupCacheOnLeave, "Kopma anında birim/binalar silinmemeli.");
        }

        [Test]
        public void ResourceSpawner_HarvestClaim_OneWorkerAtATimePerNode()
        {
            GameObject go = new GameObject("SpawnerClaimTest");
            try
            {
                ResourceSpawner spawner = go.AddComponent<ResourceSpawner>();
                const int node = 7, workerA = 1001, workerB = 1002;

                Assert.IsTrue(spawner.TryClaimHarvest(node, workerA, 10f), "Boş kaynağı ilk işçi toplar.");
                Assert.IsFalse(spawner.TryClaimHarvest(node, workerB, 10f), "Aynı anda ikinci işçi aynı kaynağı toplayamaz.");
                Assert.IsFalse(spawner.TryClaimHarvest(node, workerB, 10.5f), "Pencere dolmadan ikinci işçi yine reddedilir.");
                Assert.IsTrue(spawner.TryClaimHarvest(node, workerA, 10.3f), "Toplayan işçinin kendi ardışık istekleri kabul edilir.");
                Assert.IsTrue(spawner.TryClaimHarvest(99, workerB, 10.3f), "Başka bir kaynak bu kuraldan etkilenmez.");
                Assert.IsTrue(spawner.TryClaimHarvest(node, workerB, 10.3f + ResourceSpawner.HarvestClaimWindowSeconds + 0.01f),
                    "İlk işçi bıraktıktan sonra (pencere dolunca) kaynak sıradaki işçiye geçer.");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // =====================================================================
        // FAZ 4: GAME ACTION VALIDATOR TESTLERİ
        // =====================================================================

        [Test]
        public void Validator_InsufficientResources_FailsWithReason()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.CompletedBuildings.Add(BuildingType.Barracks);
            state.Food = 10; // Spearman için 60 yemek lazım
            state.Gold = 5;

            ValidationResult res = GameActionValidator.ValidateTrainUnit(state, UnitType.Spearman, 1, BuildingType.Barracks);

            Assert.IsFalse(res.Ok);
            Assert.IsNotEmpty(res.Reason);
        }

        [Test]
        public void Validator_WrongOrMissingBuilding_FailsWithReason()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.CompletedBuildings.Add(BuildingType.TownCenter);
            // Barracks yokken Spearman eğitilemez
            ValidationResult missingBuildingRes = GameActionValidator.ValidateTrainUnit(state, UnitType.Spearman, 1, BuildingType.Barracks);
            Assert.IsFalse(missingBuildingRes.Ok);

            // Barracks varken TownCenter üzerinden Spearman eğitilemez (yanlış bina)
            state.CompletedBuildings.Add(BuildingType.Barracks);
            ValidationResult wrongBuildingRes = GameActionValidator.ValidateTrainUnit(state, UnitType.Spearman, 1, BuildingType.TownCenter);
            Assert.IsFalse(wrongBuildingRes.Ok);
        }

        [Test]
        public void Validator_PopulationFull_FailsWithReason()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.CompletedBuildings.Add(BuildingType.TownCenter);
            state.CurrentPopulation = 10;
            state.MaxPopulation = 10;

            ValidationResult res = GameActionValidator.ValidateTrainUnit(state, UnitType.Worker, 1, BuildingType.TownCenter);

            Assert.IsFalse(res.Ok);
            Assert.IsTrue(res.Reason.Contains("Population"));
        }

        [Test]
        public void Validator_InvalidTrainCount_FailsWithReason()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.CompletedBuildings.Add(BuildingType.TownCenter);
            state.Food = 5000;
            state.MaxPopulation = 100;

            ValidationResult zeroRes = GameActionValidator.ValidateTrainUnit(state, UnitType.Worker, 0, BuildingType.TownCenter);
            ValidationResult overMaxRes = GameActionValidator.ValidateTrainUnit(state, UnitType.Worker, 25, BuildingType.TownCenter);

            Assert.IsFalse(zeroRes.Ok);
            Assert.IsFalse(overMaxRes.Ok);
        }

        [Test]
        public void Validator_UnknownUnitOrBuilding_FailsWithReason()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);

            ValidationResult unknownUnit = GameActionValidator.ValidateTrainUnit(state, UnitType.None, 1);
            ValidationResult unknownBuilding = GameActionValidator.ValidateBuild(state, BuildingType.None, new Vector2Int(10, 10));

            Assert.IsFalse(unknownUnit.Ok);
            Assert.IsFalse(unknownBuilding.Ok);
        }

        [Test]
        public void Validator_ValidRequests_Succeed()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.CompletedBuildings.Add(BuildingType.TownCenter);
            state.CompletedBuildings.Add(BuildingType.Barracks);
            state.Wood = 300;
            state.Food = 300;
            state.Gold = 300;
            state.CurrentPopulation = 5;
            state.MaxPopulation = 15;

            Assert.IsTrue(GameActionValidator.ValidateTrainUnit(state, UnitType.Spearman, 2, BuildingType.Barracks).Ok);
            Assert.IsTrue(GameActionValidator.ValidateBuild(state, BuildingType.House, new Vector2Int(12, 12), 1).Ok);
            Assert.IsTrue(GameActionValidator.ValidateMove(state, 3, true, new Vector2Int(20, 20)).Ok);
            Assert.IsTrue(GameActionValidator.ValidateBuild(state, BuildingType.Blacksmith, new Vector2Int(20, 12), 1).Ok);
            Assert.IsTrue(GameActionValidator.ValidateResearch(state, TechType.WeaponUpgrade1, BuildingType.Blacksmith).Ok);
            Assert.IsTrue(GameActionValidator.ValidateResearch(state, TechType.ArmorUpgrade1, BuildingType.Blacksmith).Ok);
        }

        // =====================================================================
        // FAZ 5: SAVAŞ COUNTER VE TEKNOLOJİ TESTLERİ
        // =====================================================================

        [Test]
        public void Combat_CounterBonusAndWeaponUpgrades_CalculatesCorrectly()
        {
            // Spearman vs Cavalry -> 8 * 2 = 16 hasar (başlangıç silahı: çarpan 1.0)
            int spearmanVsCav = UnitCombat.CalculateFinalDamagePure(
                UnitType.Spearman, 8, true, UnitType.Cavalry, 2.0f, UnitType.Cavalry, 1f);
            Assert.AreEqual(16, spearmanVsCav);

            // 1. silah yükseltmesi (Copper / Meteorite, +%15) -> 8 * 2 * 1.15 = 18.4 -> 18 hasar
            float tier1 = UpgradeCatalog.GetWeaponDamageMultiplier(1);
            int spearmanVsCavTier1 = UnitCombat.CalculateFinalDamagePure(
                UnitType.Spearman, 8, true, UnitType.Cavalry, 2.0f, UnitType.Cavalry, tier1);
            Assert.AreEqual(18, spearmanVsCavTier1);

            // Son silah kademesi (Gold / Titanium, +%50) -> 8 * 2 * 1.5 = 24 hasar
            int spearmanVsCavMax = UnitCombat.CalculateFinalDamagePure(
                UnitType.Spearman, 8, true, UnitType.Cavalry, 2.0f, UnitType.Cavalry,
                UpgradeCatalog.GetWeaponDamageMultiplier(UpgradeCatalog.MaxWeaponLevel));
            Assert.AreEqual(24, spearmanVsCavMax);

            // Worker silah yükseltmesi bonusu ALMAMALI (3 hasar sabit kalmalı)
            int workerWithUpgrade = UnitCombat.CalculateFinalDamagePure(
                UnitType.Worker, 3, false, UnitType.None, 1.0f, UnitType.Spearman,
                UpgradeCatalog.GetWeaponDamageMultiplier(UpgradeCatalog.MaxWeaponLevel));
            Assert.AreEqual(3, workerWithUpgrade);

            // 5 Spearman (toplam 400 HP, vuruş başına 5*16=80 hasar) vs 5 Cavalry (toplam 500 HP, vuruş başına 5*12=60 hasar):
            int totalSpearmanHp = 5 * 80;
            int totalCavalryHp = 5 * 100;
            int spearmanDpsPerVolley = 5 * spearmanVsCav;
            int cavalryDpsPerVolley = 5 * UnitCombat.CalculateFinalDamagePure(
                UnitType.Cavalry, 12, true, UnitType.Archer, 2.0f, UnitType.Spearman, 1f);

            while (totalSpearmanHp > 0 && totalCavalryHp > 0)
            {
                totalCavalryHp -= spearmanDpsPerVolley;
                if (totalCavalryHp <= 0) break;
                totalSpearmanHp -= cavalryDpsPerVolley;
            }

            Assert.IsTrue(totalSpearmanHp > 0 && totalCavalryHp <= 0, "5 Spearman 5 Cavalry'yi counter çarpanıyla belirgin şekilde yenmeli.");
        }

        [Test]
        public void Upgrades_TierNames_MatchModeMaterials()
        {
            // Medieval silah: Wood (başlangıç) -> Copper -> Iron -> Gold
            Assert.AreEqual("Wood", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Weapon, 0));
            Assert.AreEqual("Copper", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Weapon, 1));
            Assert.AreEqual("Iron", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Weapon, 2));
            Assert.AreEqual("Gold", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Weapon, 3));

            // Sci-Fi silah: Platinum (başlangıç) -> Meteorite -> Obsidian -> Titanium
            Assert.AreEqual("Platinum", UpgradeCatalog.GetMaterialName(GameMode.SciFi, UpgradeLine.Weapon, 0));
            Assert.AreEqual("Meteorite", UpgradeCatalog.GetMaterialName(GameMode.SciFi, UpgradeLine.Weapon, 1));
            Assert.AreEqual("Obsidian", UpgradeCatalog.GetMaterialName(GameMode.SciFi, UpgradeLine.Weapon, 2));
            Assert.AreEqual("Titanium", UpgradeCatalog.GetMaterialName(GameMode.SciFi, UpgradeLine.Weapon, 3));

            // Zırh: başlangıçta yok, toplam 4 yükseltme
            Assert.AreEqual(4, UpgradeCatalog.MaxArmorLevel);
            Assert.AreEqual("None", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Armor, 0));
            Assert.AreEqual("Wood", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Armor, 1));
            Assert.AreEqual("Gold", UpgradeCatalog.GetMaterialName(GameMode.Medieval, UpgradeLine.Armor, 4));
            Assert.AreEqual("Platinum", UpgradeCatalog.GetMaterialName(GameMode.SciFi, UpgradeLine.Armor, 1));
            Assert.AreEqual("Titanium", UpgradeCatalog.GetMaterialName(GameMode.SciFi, UpgradeLine.Armor, 4));
        }

        [Test]
        public void Upgrades_ArmorReducesDamage_AndTiersRequirePrevious()
        {
            Assert.AreEqual(20, UpgradeCatalog.ApplyArmor(20, 0), "Zırhsız birim tam hasar almalı.");
            Assert.AreEqual(12, UpgradeCatalog.ApplyArmor(20, UpgradeCatalog.MaxArmorLevel), "Son zırh kademesi hasarı %40 azaltmalı.");
            Assert.AreEqual(1, UpgradeCatalog.ApplyArmor(1, UpgradeCatalog.MaxArmorLevel), "En az 1 hasar her zaman geçmeli.");

            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.CompletedBuildings.Add(BuildingType.Blacksmith);
            state.Wood = 1000;
            state.Food = 1000;
            state.Gold = 1000;

            // 2. kademe, 1. kademe araştırılmadan başlatılamaz
            Assert.IsFalse(GameActionValidator.ValidateResearch(state, TechType.ArmorUpgrade2, BuildingType.Blacksmith).Ok);
            state.ResearchedTechs.Add(TechType.ArmorUpgrade1);
            Assert.IsTrue(GameActionValidator.ValidateResearch(state, TechType.ArmorUpgrade2, BuildingType.Blacksmith).Ok);

            // Yükseltmeler yalnızca Blacksmith (Sci-Fi: Tech Lab) binasında araştırılır; var olan binalarda yapılamaz
            Assert.IsTrue(GameActionValidator.ValidateResearch(state, TechType.WeaponUpgrade1, BuildingType.Blacksmith).Ok);
            Assert.IsFalse(GameActionValidator.ValidateResearch(state, TechType.WeaponUpgrade1, BuildingType.TownCenter).Ok);
            Assert.IsFalse(GameActionValidator.ValidateResearch(state, TechType.WeaponUpgrade1, BuildingType.Barracks).Ok);
            Assert.IsFalse(GameActionValidator.ValidateResearch(state, TechType.WeaponUpgrade1, BuildingType.Stable).Ok);
            Assert.IsFalse(GameActionValidator.ValidateResearch(state, TechType.WeaponUpgrade1, BuildingType.House).Ok);
            Assert.IsTrue(UpgradeCatalog.IsResearchBuilding(BuildingType.Blacksmith));
            Assert.IsFalse(UpgradeCatalog.IsResearchBuilding(BuildingType.Barracks));
        }

        // =====================================================================
        // FAZ 6: VISIBILITY SERVICE & FOG OF WAR TESTLERİ
        // =====================================================================

        [Test]
        public void VisibilityService_PureGridCalculation_ExcludesHiddenAndGroupsVisibleByRegion()
        {
            Vector2Int mapSize = new Vector2Int(64, 64);
            var friendlySources = new List<(Vector2Int cell, int visionRadius)>
            {
                (new Vector2Int(8, 8), 5)
            };

            var enemies = new List<(UnitType unitType, Vector2Int cell)>
            {
                (UnitType.Cavalry, new Vector2Int(50, 50)), // Gizli (Hidden)
                (UnitType.Spearman, new Vector2Int(10, 10)), // Görünür (Visible - SouthWest)
                (UnitType.Spearman, new Vector2Int(11, 9))   // Görünür (Visible - SouthWest)
            };

            List<VisibleEnemySummary> visible = VisibilityService.ComputeVisibleEnemiesPure(mapSize, friendlySources, enemies);

            Assert.AreEqual(1, visible.Count, "Gizli Cavalry listede olmamalı, 2 görünür Spearman aynı bölgede gruplanmalı.");
            Assert.AreEqual(UnitType.Spearman, visible[0].UnitType);
            Assert.AreEqual(2, visible[0].Count);
            Assert.AreEqual("SouthWest", visible[0].RegionName);
        }

        [Test]
        public void VisibilityService_HiddenEnemy_IsExcludedFromGetVisibleEnemies()
        {
            GameObject gridGo = new GameObject("TestGridManager");
            GridManager gm = gridGo.AddComponent<GridManager>();
            gm.InitializeForTest(new Vector2Int(64, 64));

            GameObject visGo = new GameObject("TestVisibilityService");
            VisibilityService vis = visGo.AddComponent<VisibilityService>();
            vis.InitializeGrid(new Vector2Int(64, 64));

            UnitData workerData = ScriptableObject.CreateInstance<UnitData>();
            workerData.unitType = UnitType.Worker;
            workerData.visionRadius = 5;
            workerData.maxHealth = 40;

            UnitData enemyCavData = ScriptableObject.CreateInstance<UnitData>();
            enemyCavData.unitType = UnitType.Cavalry;
            enemyCavData.visionRadius = 7;
            enemyCavData.maxHealth = 100;

            // Oyuncu 1 birimi (8, 8) konumunda
            GameObject p1UnitGo = new GameObject("P1_Worker");
            p1UnitGo.transform.position = new Vector3(8.5f, 8.5f, 0f);
            Unit p1Unit = p1UnitGo.AddComponent<Unit>();
            p1Unit.InitializeForTest(workerData, 1);

            // Oyuncu 2 (düşman) birimi (50, 50) konumunda (görüş alanı dışında - Hidden)
            GameObject p2EnemyGo = new GameObject("P2_Cavalry_Hidden");
            p2EnemyGo.transform.position = new Vector3(50.5f, 50.5f, 0f);
            Unit p2Enemy = p2EnemyGo.AddComponent<Unit>();
            p2Enemy.InitializeForTest(enemyCavData, 2);

            vis.RecalculateVisibility(1);

            List<VisibleEnemySummary> visibleSummary = vis.GetVisibleEnemies(1);
            Assert.AreEqual(0, visibleSummary.Count, "Görüş alanı dışındaki gizli düşman GetVisibleEnemies listesinde kesinlikle yer almamalı!");

            // Şimdi düşmanı Oyuncu 1'in görüş alanına (10, 10) sokalım
            p2EnemyGo.transform.position = new Vector3(10.5f, 10.5f, 0f);
            vis.RecalculateVisibility(1);

            List<VisibleEnemySummary> visibleAfterMove = vis.GetVisibleEnemies(1);
            Assert.AreEqual(1, visibleAfterMove.Count, "Görüş alanına giren düşman GetVisibleEnemies listesinde dönmeli!");
            Assert.AreEqual(UnitType.Cavalry, visibleAfterMove[0].UnitType);
            Assert.AreEqual(1, visibleAfterMove[0].Count);
            Assert.AreEqual("SouthWest", visibleAfterMove[0].RegionName);

            Object.DestroyImmediate(p1UnitGo);
            Object.DestroyImmediate(p2EnemyGo);
            Object.DestroyImmediate(visGo);
            Object.DestroyImmediate(gridGo);
            Object.DestroyImmediate(workerData);
            Object.DestroyImmediate(enemyCavData);
        }

        // =====================================================================
        // FAZ 7: OYUN MODU (MEDIEVAL / SCI-FI), TEMA, TANK YÖN VE ÖLÇEK TESTLERİ
        // =====================================================================

        [Test]
        public void GameModeRegistry_GetAndParse_HandlesValidAndFallbackInputs()
        {
            GameModeRegistry.Reload();

            GameModeData medieval = GameModeRegistry.Get(GameMode.Medieval);
            GameModeData scifi = GameModeRegistry.Get(GameMode.SciFi);

            Assert.IsNotNull(medieval);
            Assert.IsNotNull(scifi);
            Assert.AreEqual(GameMode.Medieval, medieval.mode);
            Assert.AreEqual(GameMode.SciFi, scifi.mode);

            Assert.AreEqual(GameMode.Medieval, GameModeRegistry.ParseMode("Medieval"));
            Assert.AreEqual(GameMode.SciFi, GameModeRegistry.ParseMode("SciFi"));
            Assert.AreEqual(GameMode.SciFi, GameModeRegistry.ParseMode("Sci-Fi"));
            Assert.AreEqual(GameMode.SciFi, GameModeRegistry.ParseMode("scifi"));

            // Null, boş veya geçersiz değerler Medieval'a düşmeli
            Assert.AreEqual(GameMode.Medieval, GameModeRegistry.ParseMode(null));
            Assert.AreEqual(GameMode.Medieval, GameModeRegistry.ParseMode(""));
            Assert.AreEqual(GameMode.Medieval, GameModeRegistry.ParseMode("   "));
            Assert.AreEqual(GameMode.Medieval, GameModeRegistry.ParseMode("UnknownModeXYZ"));
        }

        [Test]
        public void GameModeData_Defaults_SciFiHasSlowerResourceSpawnAndLowerMaxNodesThanMedieval()
        {
            GameModeData medieval = GameModeRegistry.Get(GameMode.Medieval);
            GameModeData scifi = GameModeRegistry.Get(GameMode.SciFi);

            Assert.IsNotNull(medieval);
            Assert.IsNotNull(scifi);
            Assert.Greater(scifi.spawnIntervalSeconds, medieval.spawnIntervalSeconds,
                "Sci-Fi kaynak çıkış aralığı Medieval'dan daha uzun (daha seyrek) olmalı.");
            Assert.LessOrEqual(scifi.maxActiveNodes, medieval.maxActiveNodes,
                "Sci-Fi maksimum aktif kaynak düğümü sayısı Medieval'dan küçük veya eşit olmalı.");
            Assert.LessOrEqual(scifi.spawnAmountPerTick, medieval.spawnAmountPerTick);
        }

        [Test]
        public void ThemeData_SciFiCavalryMapping_MapsToTankAndRotateToMovementWithoutChangingStatsOrCounters()
        {
            GameModeData scifiMode = GameModeRegistry.Get(GameMode.SciFi);
            Assert.IsNotNull(scifiMode);
            ThemeData sciFiTheme = scifiMode.theme;
            Assert.IsNotNull(sciFiTheme);

            bool found = sciFiTheme.TryGetUnitVisual("cavalry", UnitType.Cavalry, out UnitVisual cavalryVisual);
            Assert.IsTrue(found, "Sci-Fi ThemeData içinde 'cavalry' girdisi bulunmalı.");
            Assert.AreEqual("Tank", cavalryVisual.displayName);

            Assert.AreEqual("Tech Lab", sciFiTheme.GetBuildingDisplayName(BuildingType.Blacksmith, "Blacksmith"));
            Assert.AreEqual("Blacksmith", GameModeRegistry.Get(GameMode.Medieval).theme.GetBuildingDisplayName(BuildingType.Blacksmith, "?"));
            Assert.AreEqual(FacingMode.RotateToMovement, cavalryVisual.facingMode);

            // Sci-Fi birimleri Medieval birimlerine göre daha fazla can ve saldırı gücüne sahip olmalı
            GameModeData medievalMode = GameModeRegistry.Get(GameMode.Medieval);
            Assert.IsNotNull(medievalMode);
            Assert.Greater(scifiMode.unitHealthMultiplier, medievalMode.unitHealthMultiplier);
            Assert.Greater(scifiMode.unitDamageMultiplier, medievalMode.unitDamageMultiplier);

            // Maliyet ve counter ilişkisi (saf hesap) moddan bağımsız kalmalı
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            var cavCost = state.KnownUnits[UnitType.Cavalry];
            Assert.AreEqual(80, cavCost.FoodCost);
            Assert.AreEqual(40, cavCost.GoldCost);
            Assert.AreEqual(BuildingType.Stable, cavCost.RequiredBuilding);

            int spearmanVsTankDmg = UnitCombat.CalculateFinalDamagePure(
                UnitType.Spearman, 8, true, UnitType.Cavalry, 2.0f, UnitType.Cavalry, 1f);
            int tankVsSniperDmg = UnitCombat.CalculateFinalDamagePure(
                UnitType.Cavalry, 12, true, UnitType.Archer, 2.0f, UnitType.Archer, 1f);
            Assert.AreEqual(16, spearmanVsTankDmg);
            Assert.AreEqual(24, tankVsSniperDmg);

            UnitData spearmanData = ScriptableObject.CreateInstance<UnitData>();
            spearmanData.id = "spearman";
            spearmanData.unitType = UnitType.Spearman;
            spearmanData.hasCounterBonus = true;
            spearmanData.strongAgainst = UnitType.Cavalry;
            Assert.AreEqual("2x vs Tank", RTS.UI.HUDController.GetCounterLabel(spearmanData, sciFiTheme));
            Object.DestroyImmediate(spearmanData);
        }

        [Test]
        public void UnitMovement_CalculateTargetFacingAngle_ReturnsExpectedAnglesForDirectionsAndOffsets()
        {
            // Varsayılan sağa bakan sprite (offset = 0)
            Assert.AreEqual(0f, UnitMovement.CalculateTargetFacingAngle(new Vector2(1f, 0f), 0f), 0.01f);
            Assert.AreEqual(90f, UnitMovement.CalculateTargetFacingAngle(new Vector2(0f, 1f), 0f), 0.01f);
            Assert.AreEqual(180f, Mathf.Abs(UnitMovement.CalculateTargetFacingAngle(new Vector2(-1f, 0f), 0f)), 0.01f);
            Assert.AreEqual(-90f, UnitMovement.CalculateTargetFacingAngle(new Vector2(0f, -1f), 0f), 0.01f);

            // Yukarı (+Y) bakan sprite (offset = -90)
            Assert.AreEqual(-90f, UnitMovement.CalculateTargetFacingAngle(new Vector2(1f, 0f), -90f), 0.01f);
            Assert.AreEqual(0f, UnitMovement.CalculateTargetFacingAngle(new Vector2(0f, 1f), -90f), 0.01f);
            Assert.AreEqual(90f, UnitMovement.CalculateTargetFacingAngle(new Vector2(-1f, 0f), -90f), 0.01f);
            Assert.AreEqual(180f, Mathf.Abs(UnitMovement.CalculateTargetFacingAngle(new Vector2(0f, -1f), -90f)), 0.01f);
        }

        [Test]
        public void UnitMovement_RotateToMovement_RotatesOnlyVisualChildAndPreservesLastAngleWhenStopped()
        {
            GameObject unitGo = new GameObject("TestTankUnit");
            unitGo.AddComponent<Photon.Pun.PhotonView>();
            CircleCollider2D col = unitGo.AddComponent<CircleCollider2D>();
            Unit unit = unitGo.AddComponent<Unit>();
            UnitMovement movement = unitGo.AddComponent<UnitMovement>();

            Transform visualTr = unit.EnsureVisualChild();
            movement.ConfigureFacing(FacingMode.RotateToMovement, 0f, visualTr);
            movement.RotationSpeedDegreesPerSecond = 720f;

            // Yukarı (0, 1) yönüne dön (hedef açı 90 derece)
            movement.FaceTowards(new Vector2(0f, 1f), immediate: false);
            movement.TickVisualRotation(0.5f);

            // Kök obje asla dönmemeli; yalnızca Visual child dönmeli
            Assert.AreEqual(Quaternion.identity, unitGo.transform.localRotation);
            Assert.AreEqual(90f, UnitMovement.NormalizeAngle180(visualTr.localEulerAngles.z), 0.5f);

            // Birim durduğunda son baktığı açıyı korumalı
            movement.StopMoving();
            movement.TickVisualRotation(0.5f);
            Assert.AreEqual(90f, UnitMovement.NormalizeAngle180(visualTr.localEulerAngles.z), 0.5f);
            Assert.IsNotNull(col);

            Object.DestroyImmediate(unitGo);
        }

        [Test]
        public void ThemeApplier_NullSpriteFallback_PreservesDefaultSpriteWithoutThrowing()
        {
            GameObject unitGo = new GameObject("FallbackUnit");
            unitGo.AddComponent<Photon.Pun.PhotonView>();
            Unit unit = unitGo.AddComponent<Unit>();
            Transform visualTr = unit.EnsureVisualChild();
            SpriteRenderer sr = visualTr.GetComponent<SpriteRenderer>();

            Texture2D tex = new Texture2D(4, 4);
            Sprite defaultSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            sr.sprite = defaultSprite;

            UnitData data = ScriptableObject.CreateInstance<UnitData>();
            data.id = "cavalry";
            data.unitType = UnitType.Cavalry;
            data.unitName = "Cavalry";
            data.sprite = defaultSprite;
            unit.SetupPrefabReferences(data, sr, null, null, null, visualTr);

            ThemeApplier applier = unitGo.AddComponent<ThemeApplier>();
            applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Unit, "cavalry", visualTr, sr);

            // Sci-Fi temasında sprite null olsa bile hata fırlatmamalı ve varsayılan sprite korunmalı
            ThemeData sciFiTheme = GameModeData.CreateDefaultTheme(GameMode.SciFi);
            Assert.DoesNotThrow(() => applier.ApplyTheme(sciFiTheme));
            Assert.AreEqual(defaultSprite, sr.sprite, "Tema sprite'ı null olduğunda varsayılan sprite korunmalı.");
            Assert.AreEqual("Tank", unit.DisplayName, "Tema displayName'i ('Tank') uygulanmalı.");

            Object.DestroyImmediate(unitGo);
            Object.DestroyImmediate(data);
            Object.DestroyImmediate(sciFiTheme);
            Object.DestroyImmediate(defaultSprite);
            Object.DestroyImmediate(tex);
        }

        [Test]
        public void ThemeApplier_SpriteScale_UpdatesVisualScaleAndColliderProportionally()
        {
            GameObject unitGo = new GameObject("ScaledUnit");
            unitGo.AddComponent<Photon.Pun.PhotonView>();
            CircleCollider2D circleCol = unitGo.AddComponent<CircleCollider2D>();
            circleCol.radius = 0.4f;
            BoxCollider2D boxCol = unitGo.AddComponent<BoxCollider2D>();
            boxCol.size = new Vector2(1.0f, 2.0f);

            Unit unit = unitGo.AddComponent<Unit>();
            Transform visualTr = unit.EnsureVisualChild();
            SpriteRenderer sr = visualTr.GetComponent<SpriteRenderer>();

            UnitData data = ScriptableObject.CreateInstance<UnitData>();
            data.id = "cavalry";
            data.unitType = UnitType.Cavalry;
            unit.SetupPrefabReferences(data, sr, null, null, null, visualTr);

            ThemeApplier applier = unitGo.AddComponent<ThemeApplier>();
            applier.ConfigurePrefabReferences(ThemeApplier.TargetKind.Unit, "cavalry", visualTr, sr);

            ThemeData customTheme = GameModeData.CreateDefaultTheme(GameMode.SciFi);
            if (customTheme.TryGetUnitVisual("cavalry", UnitType.Cavalry, out UnitVisual tankVis))
            {
                tankVis.spriteScale = 1.5f;
            }

            applier.ApplyTheme(customTheme);

            Assert.AreEqual(1.5f, visualTr.localScale.x, 0.001f);
            Assert.AreEqual(1.5f, visualTr.localScale.y, 0.001f);
            Assert.AreEqual(0.4f * 1.5f, circleCol.radius, 0.001f);
            Assert.AreEqual(1.0f * 1.5f, boxCol.size.x, 0.001f);
            Assert.AreEqual(2.0f * 1.5f, boxCol.size.y, 0.001f);

            // İdempotent kontrol: tekrar çağrıldığında ölçek katlanmamalı
            applier.ApplyTheme(customTheme);
            Assert.AreEqual(0.4f * 1.5f, circleCol.radius, 0.001f);

            Object.DestroyImmediate(unitGo);
            Object.DestroyImmediate(data);
            Object.DestroyImmediate(customTheme);
        }

        [Test]
        public void LobbyManager_BuildRoomOptions_SetsModePropertyAndLobbyVisibility()
        {
            var opts = LobbyManager.BuildRoomOptions(GameMode.SciFi, 2);
            Assert.IsNotNull(opts.CustomRoomProperties);
            Assert.IsTrue(opts.CustomRoomProperties.ContainsKey("mode"));
            Assert.AreEqual("SciFi", opts.CustomRoomProperties["mode"]);
            Assert.IsNotNull(opts.CustomRoomPropertiesForLobby);
            CollectionAssert.Contains(opts.CustomRoomPropertiesForLobby, "mode");
        }

        [Test]
        public void LobbyManager_BuildRoomOptions_PublicRoomIsVisibleInList()
        {
            var opts = LobbyManager.BuildRoomOptions(GameMode.Medieval, 2, false, "My Room");
            Assert.IsTrue(opts.IsVisible, "Public oda lobi listesinde görünmeli.");
            Assert.IsTrue(opts.IsOpen);
            Assert.AreEqual(false, opts.CustomRoomProperties[LobbyManager.RoomPrivatePropertyKey]);
            Assert.AreEqual("My Room", opts.CustomRoomProperties[LobbyManager.RoomDisplayNamePropertyKey]);
            CollectionAssert.Contains(opts.CustomRoomPropertiesForLobby, LobbyManager.RoomDisplayNamePropertyKey);
        }

        [Test]
        public void LobbyManager_BuildRoomOptions_PrivateRoomIsHiddenButOpen()
        {
            var opts = LobbyManager.BuildRoomOptions(GameMode.SciFi, 2, true, "Secret");
            Assert.IsFalse(opts.IsVisible, "Private oda lobi listesinde görünmemeli.");
            Assert.IsTrue(opts.IsOpen, "Private odaya kodla katılınabilmeli (oda açık kalmalı).");
            Assert.AreEqual(true, opts.CustomRoomProperties[LobbyManager.RoomPrivatePropertyKey]);
        }

        [Test]
        public void LobbyManager_GenerateRoomCode_IsAlwaysFourDigits()
        {
            for (int i = 0; i < 500; i++)
            {
                string code = LobbyManager.GenerateRoomCode();
                Assert.AreEqual(LobbyManager.RoomCodeLength, code.Length, code);
                Assert.IsTrue(LobbyManager.IsValidRoomCode(code), code);
            }
        }

        [Test]
        public void LobbyManager_RoomCodeValidation_AcceptsOnlyFourDigits()
        {
            Assert.IsTrue(LobbyManager.IsValidRoomCode("0042"));
            Assert.IsTrue(LobbyManager.IsValidRoomCode("9999"));
            Assert.IsFalse(LobbyManager.IsValidRoomCode(null));
            Assert.IsFalse(LobbyManager.IsValidRoomCode(""));
            Assert.IsFalse(LobbyManager.IsValidRoomCode("123"));
            Assert.IsFalse(LobbyManager.IsValidRoomCode("12345"));
            Assert.IsFalse(LobbyManager.IsValidRoomCode("12a4"));
            Assert.IsFalse(LobbyManager.IsValidRoomCode("-123"));
            Assert.AreEqual("4821", LobbyManager.NormalizeRoomCode(" #48 21 "));
        }

        [Test]
        public void LobbyManager_GetRoomDisplayName_FallsBackToRoomName()
        {
            var props = new ExitGames.Client.Photon.Hashtable { { LobbyManager.RoomDisplayNamePropertyKey, "Arena" } };
            Assert.AreEqual("Arena", LobbyManager.GetRoomDisplayName(props, "1234"));
            Assert.AreEqual("1234", LobbyManager.GetRoomDisplayName(new ExitGames.Client.Photon.Hashtable(), "1234"));
            Assert.AreEqual("1234", LobbyManager.GetRoomDisplayName(null, "1234"));
        }

        // =====================================================================
        // HATA DÜZELTME REGRESYON TESTLERİ
        // =====================================================================

        [Test]
        public void PlayerSlots_OutsideOnlineRoom_MapsActorToSlotAndFindsOpponent()
        {
            PlayerSlots.Reset();

            Assert.AreEqual(1, PlayerSlots.GetSlot(1));
            Assert.AreEqual(2, PlayerSlots.GetSlot(2));
            Assert.AreEqual(0, PlayerSlots.GetSlot(3), "Çevrimdışında 1 ve 2 dışındaki ActorNumber'lar slot almaz.");
            Assert.AreEqual(2, PlayerSlots.GetOpponentActor(1));
            Assert.AreEqual(1, PlayerSlots.GetOpponentActor(2));

            Assert.AreEqual(TeamColorHelper.Player1Blue, TeamColorHelper.GetColor(1));
            Assert.AreEqual(TeamColorHelper.Player2Red, TeamColorHelper.GetColor(2));
            Assert.AreEqual(TeamColorHelper.NeutralColor, TeamColorHelper.GetColor(3));
            Assert.IsTrue(TeamColorHelper.IsSecondPlayer(2));
            Assert.IsFalse(TeamColorHelper.IsSecondPlayer(1));
        }

        [Test]
        public void Pathfinder_LongSerpentineMaze_FindsCompletePath()
        {
            // Yılan şeklinde koridor: her tek satır bir duvar, geçit sırayla sol / sağ uçta
            MockGridProvider grid = new MockGridProvider(20, 20);
            for (int y = 1; y < 20; y += 2)
            {
                int gapX = ((y / 2) % 2 == 0) ? 19 : 0;
                for (int x = 0; x < 20; x++)
                {
                    if (x != gapX) grid.SetBlocked(x, y, true);
                }
            }

            Vector2Int start = new Vector2Int(0, 0);
            Vector2Int target = new Vector2Int(0, 18);
            List<Vector2Int> path = Pathfinder.FindPath(grid, start, target);

            Assert.IsNotNull(path);
            Assert.IsTrue(path.Count > 100, $"Labirentte uzun bir yol bulunmalı (bulunan: {path.Count}).");
            Assert.AreEqual(target, path[path.Count - 1]);
            for (int i = 0; i < path.Count; i++)
            {
                Assert.IsTrue(grid.IsWalkable(path[i]), $"Yol üzerindeki {path[i]} hücresi yürünebilir olmalı!");
            }
        }

        [Test]
        public void Validator_BuildInUnexploredTerritory_Fails()
        {
            PlayerState state = PlayerState.CreateWithDefaultCatalog(1);
            state.Wood = 500;
            // Yalnızca x < 30 olan hücreler keşfedilmiş kabul edilsin
            state.IsCellExplored = c => c.x < 30;

            Assert.IsTrue(GameActionValidator.ValidateBuild(state, BuildingType.House, new Vector2Int(10, 10), 1).Ok);

            ValidationResult hidden = GameActionValidator.ValidateBuild(state, BuildingType.House, new Vector2Int(40, 10), 1);
            Assert.IsFalse(hidden.Ok);
            StringAssert.Contains("unexplored", hidden.Reason);

            // Footprint'in bir kısmı keşfedilmemişse de reddedilmeli (House 2x2: x=29..30)
            Assert.IsFalse(GameActionValidator.ValidateBuild(state, BuildingType.House, new Vector2Int(29, 10), 1).Ok);
        }

        [Test]
        public void Building_DamageTakenDuringConstruction_IsNotHealedByConstructionWork()
        {
            BuildingData data = ScriptableObject.CreateInstance<BuildingData>();
            data.buildingType = BuildingType.House;
            data.maxHealth = 200;
            data.constructionTime = 10f;
            data.footprint = new Vector2Int(2, 2);
            data.populationBonus = 0;

            GameObject go = new GameObject("TestHouseUnderConstruction");
            RTS.Buildings.Building b = go.AddComponent<RTS.Buildings.Building>();
            b.InitializeForTest(data, 1, new Vector2Int(40, 40), constructed: false);

            Assert.AreEqual(40, b.CurrentHealth, "İnşa halindeki bina azami canın %20'siyle başlamalı.");

            b.AddConstructionWork(5f); // %50 ilerleme → +80 can
            Assert.AreEqual(120, b.CurrentHealth);

            b.RequestDamageFromAttacker(30);
            Assert.AreEqual(90, b.CurrentHealth);

            b.AddConstructionWork(5f); // tamamlanır → +80 can, alınan 30 hasar korunur
            Assert.IsTrue(b.IsConstructed);
            Assert.AreEqual(170, b.CurrentHealth, "İnşa çalışması alınan hasarı silmemeli.");

            Object.DestroyImmediate(go);
            Object.DestroyImmediate(data);
        }
    }
}
#endif
