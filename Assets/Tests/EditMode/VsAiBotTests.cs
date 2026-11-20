#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RTS.AI;
using RTS.Bot;
using RTS.Buildings;
using RTS.Core;
using RTS.Disasters;
using RTS.Networking;
using RTS.Units;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RTS.Tests
{
    /// <summary>
    /// Bölüm 3-6 testleri: VsAI'da Commander plan akışı (çok oyunculuyla aynı), BotBuildPlanner, duvar yerleşimi,
    /// felaketlerin bot takımına uygulanması ve botun yangın tepkisi, güç karşılaştırması, gateway kapalıyken heuristic,
    /// C# ↔ Python heuristic paritesi (ai/decision/heuristic_parity.json).
    /// </summary>
    public class VsAiBotTests
    {
        private readonly List<Object> cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            TeamContext.ResetForNewMatch();
            for (int i = cleanup.Count - 1; i >= 0; i--) if (cleanup[i] != null) Object.DestroyImmediate(cleanup[i]);
            cleanup.Clear();
        }

        // ============================================================== yardımcılar
        private static BotWorldView View(int workers = 10, int wood = 200, int food = 200, int gold = 100)
        {
            return new BotWorldView
            {
                Workers = workers, Wood = wood, Food = food, Gold = gold, Population = workers, PopulationCap = 25,
                TownCenters = 1, BarracksCount = 1, BarracksReady = true,
            };
        }

        private static void SeeEnemies(BotWorldView v, string zone, params (string type, int n)[] groups)
        {
            foreach (var (type, n) in groups)
            {
                v.EnemyUnits[type] = (v.EnemyUnits.TryGetValue(type, out int c) ? c : 0) + n;
                v.VisibleEnemyUnits += n;
                v.ZoneTotals[zone] = (v.ZoneTotals.TryGetValue(zone, out int z) ? z : 0) + n;
            }
            v.EnemySeen = true;
            if (!v.VisibleEnemyZones.Contains(zone)) v.VisibleEnemyZones.Add(zone);
            v.DominantVisibleEnemyType = BotWorldScanner.Dominant(v.EnemyUnits);
        }

        private sealed class CountingGateway : IAiActionGateway
        {
            public readonly List<AiAction> Executed = new List<AiAction>();
            private readonly PlayerState state;
            public CountingGateway() { state = PlayerState.CreateWithDefaultCatalog(1); state.Wood = state.Food = state.Gold = 1000; state.CompletedBuildings.Add(BuildingType.TownCenter); }
            public PlayerState CurrentState() => state;
            public bool IsResearching => false;
            public ValidationResult Execute(AiAction a) { Executed.Add(a); return ValidationResult.Success(); }
            public int CountCombatUnits(UnitType filter) => 5;
            public bool TryFindVisibleTarget(string zone, string targetType, out AiTargetInfo t) { t = default; return false; }
            public int CountIdleWorkers() => 3;
            public bool HasExploredResource(ResourceType type) => true;
        }

        private static List<AiAction> Plan() => new List<AiAction>
        {
            new AiAction { action_type = "TRAIN_UNIT", unit_type = "Worker", count = 2, reason = "economy" },
            new AiAction { action_type = "BUILD", building_type = "Farm", reason = "food" },
            new AiAction { action_type = "BUILD", building_type = "Wall", reason = "defense" },
        };

        // ============================================================== Bölüm 3: Commander plan akışı (VsAI = çok oyunculu)
        [Test]
        public void VsAI_PlanIsNeverAppliedWithoutApplyClick_AndOnlySelectedItems()
        {
            Assert.IsTrue(GameBootstrap.ResolveAiExecution(true, true, false, null), "VsAI: aiExec açık = uygulama İZNİ");
            CountingGateway gw = new CountingGateway();
            AiPlanSession session = new AiPlanSession("vsai_req", Plan(), "vsai", _ => { });
            Assert.AreEqual(0, gw.Executed.Count, "Plan geldi ama 'Seçilenleri Uygula'ya basılmadı: hiçbir komut yok");

            List<AiPlanItemResult> results = session.Apply(new List<bool> { false, true, false }, true, gw);
            Assert.AreEqual(1, gw.Executed.Count, "Yalnızca seçili madde uygulanır");
            Assert.AreEqual("BUILD", gw.Executed[0].action_type);
            Assert.AreEqual(AiPlanItemStatus.NotSelected, results[0].Status);
            Assert.AreEqual(AiPlanItemStatus.Applied, results[1].Status);
            Assert.IsNull(session.Apply(new List<bool> { true, true, true }, true, gw), "Çift uygulama engeli");
            Assert.AreEqual(1, gw.Executed.Count);
        }

        [Test]
        public void VsAI_RejectChangesNothing()
        {
            CountingGateway gw = new CountingGateway();
            AiPlanSession session = new AiPlanSession("vsai_rej", Plan(), "vsai", _ => { });
            Assert.IsTrue(session.Reject(true));
            Assert.IsNull(session.Apply(new List<bool> { true, true, true }, true, gw));
            Assert.AreEqual(0, gw.Executed.Count);
        }

        [Test]
        public void VsAI_And_Multiplayer_UseTheSamePanelFlow()
        {
            // Aynı plan, aynı seçim: VsAI (aiExec sabit açık) ve çok oyunculu (aiExec açık) aynı sonucu verir
            var vsai = new CountingGateway();
            var mp = new CountingGateway();
            new AiPlanSession("a", Plan(), "vsai", _ => { }).Apply(new List<bool> { true, false, true }, GameBootstrap.ResolveAiExecution(true, true, false, null), vsai);
            new AiPlanSession("b", Plan(), "room", _ => { }).Apply(new List<bool> { true, false, true }, GameBootstrap.ResolveAiExecution(false, false, false,
                new ExitGames.Client.Photon.Hashtable { { AiRoomSettings.ExecPropertyKey, true } }), mp);
            Assert.AreEqual(mp.Executed.Count, vsai.Executed.Count);
            // Plan uygulama yolu VsAI'dan bağımsızdır ("always applied" metni ve otomatik uygulama yok). VsAI'ya özel tek
            // davranış sohbet sekmelerinin gizlenmesidir (yalnızca AI Komutan); plan onay / uygulama metotları aynı kalır.
            string panel = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Chat", "ChatPanelController.cs"));
            StringAssert.DoesNotContain("always applied", panel);
            int a = panel.IndexOf("private void ApplySelected", StringComparison.Ordinal);
            int b = panel.IndexOf("private void RejectPlan", StringComparison.Ordinal);
            Assert.IsTrue(a > 0 && b > a);
            string applyPath = panel.Substring(a, panel.IndexOf("}", b, StringComparison.Ordinal) - a);
            StringAssert.DoesNotContain("IsVsAi", applyPath);
            StringAssert.DoesNotContain("aiOnly", applyPath);
            StringAssert.Contains("AiRoomSettings.ExecutionAllowed", applyPath);
            Assert.IsFalse(RTS.Localization.LocalizationTable.Turkish.ContainsKey("Single player against the AI opponent. AI plans are always applied."));
        }

        [Test]
        public void VsAI_ChatIsAiCommanderOnly_AndNoOpponentStatusBadge()
        {
            // Sohbet paneli VsAI'da yalnızca AI Komutan sekmesinde kalır; sekme şeridi gizlenir (ApplyAiOnlyMode)
            string panel = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Chat", "ChatPanelController.cs"));
            StringAssert.Contains("private void ApplyAiOnlyMode()", panel);
            StringAssert.Contains("if (aiOnly) tab = Tab.Ai;", panel);
            // HUD'daki "AI opponent: simple mode" göstergesi kaldırıldı
            Assert.IsNull(Type.GetType("RTS.Bot.BotStatusBadge, Assembly-CSharp"));
            Assert.IsFalse(RTS.Localization.LocalizationTable.Turkish.ContainsKey("AI opponent: simple mode"));
        }

        [Test]
        public void CommanderSchema_SupportsMineTowerWallFarm()
        {
            foreach (string b in new[] { "Mine", "DefenseTower", "Wall", "Farm" })
                Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "BUILD", building_type = b, reason = "x" }), b);
            PlayerState poor = PlayerState.CreateWithDefaultCatalog(1);
            poor.Wood = 5;
            Assert.IsFalse(AiActionRules.Validate(new AiAction { action_type = "BUILD", building_type = "Farm", reason = "x" }, poor, false).Ok,
                "Tarla için oyuncu kuralıyla aynı odun maliyeti");
        }

        [Test]
        public void BotDecisions_AreAppliedWithoutApproval_Regression()
        {
            // Bot kendi kararlarını onay nesnesi olmadan doğrudan GameCommands (ActAs) ile uygular
            GameObject gridGo = new GameObject("Grid"); cleanup.Add(gridGo);
            gridGo.AddComponent<GridManager>().InitializeForTest(new Vector2Int(32, 32));
            TeamContext.SetForTests(true);
            UnitData d = ScriptableObject.CreateInstance<UnitData>(); cleanup.Add(d);
            d.unitType = UnitType.Spearman; d.maxHealth = 50;
            GameObject go = new GameObject("BotSpear"); cleanup.Add(go);
            go.transform.position = new Vector3(10.5f, 10.5f, 0f);
            Unit u = go.AddComponent<Unit>();
            u.InitializeForTest(d, TeamContext.BotTeam);
            using (GameCommands.ActAs(TeamContext.BotTeam))
            {
                Assert.IsTrue(GameCommands.RequestMove(new List<Unit> { u }, new Vector2(14f, 14f)).Ok);
            }
            string rules = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Bot", "BotRuleLayer.cs"));
            StringAssert.DoesNotContain("AiPlanSession", rules, "Bot onay akışı kullanmaz");
        }

        // ============================================================== Bölüm 4: BotBuildPlanner
        [Test]
        public void Planner_FoodDeficit_Farm()
        {
            Assert.AreEqual("farm", BotBuildPlanner.Plan(View(food: 40), new BotConfig(), null, 0f));
        }

        [Test]
        public void Planner_GoldDeficit_Mine_OnlyOnExploredGround()
        {
            BotWorldView v = View(wood: 300, food: 300, gold: 80);
            Assert.AreEqual("mine", BotBuildPlanner.Plan(v, new BotConfig(), null, 0f));
            // Yerleşim: yalnızca botun keşfettiği hücreler (validator IsCellExplored = takımın kendi ızgarası)
            HashSet<Vector2Int> explored = new HashSet<Vector2Int>();
            for (int x = 14; x < 20; x++) for (int y = 10; y < 14; y++) explored.Add(new Vector2Int(x, y));
            PlayerState s = PlayerState.CreateWithDefaultCatalog(TeamContext.BotTeam);
            s.Gold = 200;
            s.IsCellExplored = explored.Contains;
            Assert.IsTrue(BotBuildPlanner.FindSite(new Vector2Int(10, 10), new Vector2Int(2, 2), 1, 12,
                c => GameActionValidator.ValidateBuild(s, BuildingType.Mine, c, TeamContext.BotTeam).Ok, out Vector2Int origin));
            Assert.IsTrue(explored.Contains(origin) && explored.Contains(origin + Vector2Int.one));
            s.IsCellExplored = _ => false;
            Assert.IsFalse(BotBuildPlanner.FindSite(new Vector2Int(10, 10), new Vector2Int(2, 2), 1, 12,
                c => GameActionValidator.ValidateBuild(s, BuildingType.Mine, c, TeamContext.BotTeam).Ok, out _), "Keşfedilmemiş zemine maden yok");
        }

        [Test]
        public void Planner_RepeatedAttacks_RaiseTowerPriority_AndCapsHold()
        {
            BotWorldView calm = View(wood: 100, food: 300, gold: 150);
            BotWorldView attacked = View(wood: 100, food: 300, gold: 150);
            attacked.RecentAttacks = 2;
            Assert.Greater(BotBuildPlanner.Scores(attacked, new BotConfig())["tower"], BotBuildPlanner.Scores(calm, new BotConfig())["tower"]);
            Assert.AreEqual("tower", BotBuildPlanner.Plan(attacked, new BotConfig(), null, 0f));

            attacked.Towers = 3;
            Assert.AreNotEqual("tower", BotBuildPlanner.Plan(attacked, new BotConfig { MaxTowers = 3 }, null, 0f), "Kule üst sınırı");
            attacked.Towers = 0;
            Assert.AreNotEqual("tower", BotBuildPlanner.Plan(attacked, new BotConfig(), null, 0f, defenseSpent: 500, totalSpent: 1000),
                "Savunma kaynak oranı sınırı (%25)");
        }

        [Test]
        public void Planner_BlendsLayaBuildNext_WithWeight()
        {
            BotWorldView v = View(wood: 300, food: 300, gold: 300);
            var laya = new Dictionary<string, float> { { "stable", 1f } };
            string withLaya = BotBuildPlanner.Plan(v, new BotConfig(), laya, 0.9f);
            Assert.AreEqual("stable", withLaya, "w yüksekse Laya seçimi ağır basar");
            Assert.AreNotEqual("stable", BotBuildPlanner.Plan(v, new BotConfig(), laya, 0f), "w = 0: yalnızca heuristic");
        }

        // ============================================================== Bölüm 4: duvar
        private sealed class TestGrid : IGridProvider
        {
            public readonly HashSet<Vector2Int> Blocked = new HashSet<Vector2Int>();
            public Vector2Int MapSize { get; } = new Vector2Int(40, 40);
            public bool IsInBounds(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < 40 && c.y < 40;
            public bool IsWalkable(Vector2Int c) => IsInBounds(c) && !Blocked.Contains(c);
            public List<Vector2Int> GetNeighbors(Vector2Int c)
            {
                List<Vector2Int> n = new List<Vector2Int>();
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        Vector2Int x = new Vector2Int(c.x + dx, c.y + dy);
                        if (!IsWalkable(x)) continue;
                        if (dx != 0 && dy != 0 && (!IsWalkable(new Vector2Int(c.x + dx, c.y)) || !IsWalkable(new Vector2Int(c.x, c.y + dy)))) continue;
                        n.Add(x);
                    }
                return n;
            }
            public Vector2Int GetNearestWalkable(Vector2Int t, int maxRadius = 32)
            {
                if (IsWalkable(t)) return t;
                for (int r = 1; r <= maxRadius; r++)
                    for (int dx = -r; dx <= r; dx++)
                        for (int dy = -r; dy <= r; dy++)
                        {
                            Vector2Int c = new Vector2Int(t.x + dx, t.y + dy);
                            if (IsWalkable(c)) return c;
                        }
                return t;
            }
        }

        [Test]
        public void Wall_LeavesAnExit_AndKeepsWorkerResourcePathOpen()
        {
            TestGrid grid = new TestGrid();
            Vector2Int baseCenter = new Vector2Int(10, 10);
            for (int x = 9; x <= 11; x++) for (int y = 9; y <= 11; y++) grid.Blocked.Add(new Vector2Int(x, y)); // şehir merkezi
            Vector2Int resource = new Vector2Int(22, 22);
            HashSet<Vector2Int> keepOpen = new HashSet<Vector2Int>(Pathfinder.FindPath(grid, new Vector2Int(12, 12), resource));
            Assert.Greater(keepOpen.Count, 0);

            List<Vector2Int> walls = BotWallPlanner.Plan(grid, baseCenter, new Vector2(1f, 1f), 7, 12, _ => true, keepOpen);
            Assert.Greater(walls.Count, 3, "Bir yay / darboğaz hattı oluşmalı");
            foreach (Vector2Int c in walls) Assert.IsFalse(keepOpen.Contains(c), "Duvar işçinin kaynak yoluna konmaz");
            Assert.IsTrue(BotWallPlanner.HasExit(grid, baseCenter, new Vector2(1f, 1f), 7, walls), "Üssün içinden dışına yol kalmalı");
            Assert.IsTrue(BotWallPlanner.PathStillOpen(grid, new Vector2Int(12, 12), resource, walls), "Kaynak yolu tamamen kapanmamalı");
        }

        [Test]
        public void Wall_NotBuiltOnUnexploredGround()
        {
            List<Vector2Int> walls = BotWallPlanner.Plan(new TestGrid(), new Vector2Int(10, 10), Vector2.right, 7, 12, _ => false, null);
            Assert.AreEqual(0, walls.Count);
        }

        // ============================================================== Bölüm 5: felaketler
        private Building SpawnBuilding(int owner, BuildingType type, Vector2Int cell)
        {
            BuildingData data = ScriptableObject.CreateInstance<BuildingData>(); cleanup.Add(data);
            data.buildingType = type; data.maxHealth = 300; data.footprint = new Vector2Int(2, 2); data.populationBonus = 0;
            GameObject go = new GameObject($"B_{owner}_{type}"); cleanup.Add(go);
            Building b = go.AddComponent<Building>();
            b.InitializeForTest(data, owner, cell, constructed: true);
            return b;
        }

        [Test]
        public void Disaster_VsAI_TargetsBothTeams_MultiplayerUnchanged()
        {
            Building bot = SpawnBuilding(TeamContext.BotTeam, BuildingType.Barracks, new Vector2Int(30, 30));
            Building wall = SpawnBuilding(TeamContext.BotTeam, BuildingType.Wall, new Vector2Int(26, 26));

            TeamContext.SetForTests(false); // çok oyunculu: rakibin binası bu client'ta asla hedef olmaz (eski davranış)
            CollectionAssert.DoesNotContain(DisasterManager.FireCandidates(TeamContext.BotTeam), bot);

            TeamContext.SetForTests(true);  // VsAI: bot binaları aynı kurallarla hedef olabilir (duvarlar hariç)
            List<Building> cands = DisasterManager.FireCandidates(TeamContext.BotTeam);
            CollectionAssert.Contains(cands, bot);
            CollectionAssert.DoesNotContain(cands, wall);

            GameObject dmGo = new GameObject("DM"); cleanup.Add(dmGo);
            DisasterManager dm = dmGo.AddComponent<DisasterManager>();
            int seenTeam = -1;
            Action<int, DisasterType, Vector2Int, string> h = (t, type, c, detail) => seenTeam = t;
            DisasterManager.DisasterStarted += h;
            try
            {
                Assert.IsTrue(dm.StartNow(TeamContext.BotTeam, DisasterType.Fire));
                Assert.AreEqual(TeamContext.BotTeam, seenTeam);
                Assert.AreSame(bot, dm.GetBurningBuilding(TeamContext.BotTeam));
                Assert.IsTrue(bot.IsOnFire);
                Assert.IsFalse(dm.IsFireActive, "Yerel oyuncunun yangın durumu / popup'ı etkilenmez");
            }
            finally
            {
                DisasterManager.DisasterStarted -= h;
            }
        }

        [Test]
        public void Disaster_BotSendsAWorkerToItsBurningBuilding()
        {
            GameObject gridGo = new GameObject("Grid"); cleanup.Add(gridGo);
            gridGo.AddComponent<GridManager>().InitializeForTest(new Vector2Int(48, 48));
            TeamContext.SetForTests(true);
            Building bot = SpawnBuilding(TeamContext.BotTeam, BuildingType.House, new Vector2Int(30, 30));
            GameObject dmGo = new GameObject("DM"); cleanup.Add(dmGo);
            DisasterManager dm = dmGo.AddComponent<DisasterManager>();
            Assert.IsTrue(dm.StartNow(TeamContext.BotTeam, DisasterType.Fire));

            // Bot karşı önlemi: hiçbir işçi söndürmüyorsa en yakın işçiyi gönderir (onarım mekaniği yoktur)
            BotRuleLayer rules = new BotRuleLayer(TeamContext.BotTeam, new BotWorldScanner(TeamContext.BotTeam));
            Assert.IsFalse(rules.RespondToFire(new List<Unit>()), "İşçi yoksa görev atanamaz");
            Assert.AreSame(bot, dm.GetBurningBuilding(TeamContext.BotTeam));
            // Yanıp yıkılan bina heuristic'te yeniden inşa önceliği alır
            BotWorldView v = View(workers: 8, wood: 300);
            v.BarracksCount = 0; v.BarracksReady = false;
            v.Fires = 1; v.LostBuildings.Add("Barracks");
            Assert.AreEqual("barracks", BotBuildPlanner.Plan(v, new BotConfig(), null, 0f));
        }

        // ============================================================== Bölüm 6: güç karşılaştırması
        [Test]
        public void Power_WeakArmyDoesNotAttack_StrongArmyAttacks_UnknownEnemyScouts()
        {
            BotConfig cfg = new BotConfig();
            BotWorldView weak = View(); weak.Spearmen = 2;
            SeeEnemies(weak, "West", ("Archer", 8));
            Assert.IsFalse(BotPolicy.ShouldAttack(weak, cfg));
            Assert.AreNotEqual("attack", BotPolicy.Decide(weak, cfg, new Dictionary<string, Dictionary<string, float>>
                { { "strategy", new Dictionary<string, float> { { "attack", 1f } } } }, 1f).Strategy, "Laya 'attack' dese bile güç yetersiz");

            BotWorldView strong = View(); strong.Cavalry = 10;
            SeeEnemies(strong, "West", ("Archer", 4));
            Assert.IsTrue(BotPolicy.ShouldAttack(strong, cfg));
            Assert.AreEqual("attack", BotPolicy.Decide(strong, cfg, null, 0f).Strategy);

            BotWorldView fog = View(); fog.Spearmen = 6;
            Assert.IsFalse(BotPolicy.ShouldAttack(fog, cfg), "Düşman gücü bilinmiyor: saldırı yok");
            Assert.IsTrue(BotPolicy.ShouldScout(fog, cfg), "Önce keşif");
            Assert.IsNull(BotPolicy.PowerRatio(fog));
        }

        [Test]
        public void GatewayDown_HeuristicStillPlansFarmMineTowerWall()
        {
            BotConfig cfg = new BotConfig();
            Assert.AreEqual("rules", BotPolicy.ChooseActiveDecision(null, -999f, 100f, 12f, View(), cfg).Source);
            Assert.AreEqual("farm", BotBuildPlanner.Plan(View(food: 40), cfg, null, 0f));
            Assert.AreEqual("mine", BotBuildPlanner.Plan(View(wood: 300, food: 300, gold: 80), cfg, null, 0f));
            BotWorldView threat = View(wood: 100, food: 300, gold: 150); threat.RecentAttacks = 2;
            Assert.AreEqual("tower", BotBuildPlanner.Plan(threat, cfg, null, 0f));
            BotWorldView wallCase = View(workers: 14, wood: 300, food: 300, gold: 40);
            wallCase.Population = 14; wallCase.Farms = 8; wallCase.Mines = 3; wallCase.StableCount = 1; wallCase.StableReady = true;
            SeeEnemies(wallCase, "North", ("Worker", 1));
            Assert.AreEqual("wall", BotBuildPlanner.Plan(wallCase, cfg, null, 0f));
        }

        [Test]
        public void HardConstraints_RemoveOptionsTheValidatorWouldReject()
        {
            BotWorldView v = View(wood: 20, food: 55, gold: 0);
            v.BarracksCount = 0; v.BarracksReady = false;
            CollectionAssert.AreEqual(new[] { "worker" }, BotPolicy.CandidateUnits(v));
            List<string> b = BotPolicy.CandidateBuilds(v, new BotConfig());
            CollectionAssert.DoesNotContain(b, "mine");
            CollectionAssert.DoesNotContain(b, "tower");
            CollectionAssert.DoesNotContain(b, "barracks");
            v.AllowedBuild = new List<string> { "none" };
            CollectionAssert.AreEqual(new[] { "none" }, BotPolicy.CandidateBuilds(v, new BotConfig()));
        }

        // ============================================================== C# ↔ Python heuristic paritesi
        [Serializable] private class ExpectedDto { public string id; public string choice; }
        [Serializable] private class CaseDto { public string name; public BotDecideRequestDto request; public ExpectedDto[] expected; }
        [Serializable] private class FixtureDto { public CaseDto[] cases; }

        [Test]
        public void Heuristic_MatchesPythonParityFixture()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "ai", "decision", "heuristic_parity.json"));
            if (!File.Exists(path)) Assert.Ignore("ai/decision/heuristic_parity.json not found next to the Unity project");
            FixtureDto fx = JsonUtility.FromJson<FixtureDto>(File.ReadAllText(path));
            Assert.GreaterOrEqual(fx.cases.Length, 6);
            foreach (CaseDto c in fx.cases)
            {
                var heur = BotPolicy.Heuristic(BotPolicy.ViewFromRequest(c.request), new BotConfig());
                foreach (ExpectedDto e in c.expected)
                    Assert.AreEqual(e.choice, BotPolicy.Argmax(heur[e.id]), $"{c.name}/{e.id}");
            }
        }
    }
}
#endif
