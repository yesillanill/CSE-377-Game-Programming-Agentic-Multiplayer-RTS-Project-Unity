#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using RTS.AI;
using RTS.Core;

namespace RTS.Tests
{
    /// <summary>
    /// AI plan onayı (oda ayarı aiExec, madde madde seçim, sıralı doğrula-uygula, çift uygulama engeli) EditMode testleri.
    /// Oyun katmanı yerine sahte bir IAiActionGateway kullanılır: Execute çağrıları sayılır ve harcama PlayerState'e işlenir,
    /// böylece GameCommands çağrısı olup olmadığı ve sıralı doğrulamanın güncel kaynakları gördüğü test edilebilir.
    /// </summary>
    [TestFixture]
    public class AiPlanApprovalTests
    {
        /// <summary>Sahte komut katmanı: GameCommands yerine geçer, maliyetleri durumdan düşer.</summary>
        private sealed class FakeGateway : IAiActionGateway
        {
            public readonly PlayerState State;
            public readonly List<AiAction> Executed = new List<AiAction>();
            public bool Researching;

            // Dünya durumu (gerçekte VisibilityService / birim listeleri / ResourceSpawner'dan gelir)
            public int CombatUnits = 5;
            public int IdleWorkers = 3;
            public readonly HashSet<string> VisibleTargets = new HashSet<string>(); // "zone|type" ve "zone|"
            public readonly HashSet<ResourceType> ExploredResources = new HashSet<ResourceType>();

            public void AddVisibleTarget(string zone, string type)
            {
                VisibleTargets.Add(zone + "|" + type);
                VisibleTargets.Add(zone + "|");
            }

            public FakeGateway(PlayerState state) { State = state; }

            public PlayerState CurrentState() => State;
            public bool IsResearching => Researching;

            public ValidationResult Execute(AiAction a)
            {
                Executed.Add(a);
                switch (a.action_type)
                {
                    case "TRAIN_UNIT":
                        UnitSpec u = State.KnownUnits[AiPlanSchema.ToUnitType(a.unit_type)];
                        State.Wood -= u.WoodCost * a.count;
                        State.Food -= u.FoodCost * a.count;
                        State.Gold -= u.GoldCost * a.count;
                        State.CurrentPopulation += u.PopulationCost * a.count;
                        break;
                    case "BUILD":
                        BuildingSpec b = State.KnownBuildings[AiPlanSchema.ToBuildingType(a.building_type)];
                        State.Wood -= b.WoodCost; State.Food -= b.FoodCost; State.Gold -= b.GoldCost;
                        break; // bina inşa halinde başlar: CompletedBuildings'e eklenmez
                    case "RESEARCH":
                        Researching = true;
                        break;
                    case "ATTACK":
                        CombatUnits -= a.count; // saldırıya gönderilen birimler başka maddede kullanılamaz
                        break;
                    case "GATHER":
                        IdleWorkers -= a.count;
                        break;
                }
                return ValidationResult.Success();
            }

            public int CountCombatUnits(UnitType filter) => CombatUnits;

            public bool TryFindVisibleTarget(string zone, string targetType, out AiTargetInfo target)
            {
                bool visible = VisibleTargets.Contains(zone + "|" + (targetType ?? string.Empty));
                target = visible ? new AiTargetInfo { OwnerId = 2, Cell = new UnityEngine.Vector2Int(10, 10), Alive = true } : default;
                return visible;
            }

            public int CountIdleWorkers() => IdleWorkers;

            public bool HasExploredResource(ResourceType type) => ExploredResources.Contains(type);
        }

        private readonly List<AiPlanDecisionRecord> records = new List<AiPlanDecisionRecord>();

        private static AiAction Train(string unit, int count) =>
            new AiAction { action_type = "TRAIN_UNIT", unit_type = unit, count = count, reason = "test" };

        private static AiAction Build(string building) =>
            new AiAction { action_type = "BUILD", building_type = building, reason = "test" };

        private static AiAction Research(string line) =>
            new AiAction { action_type = "RESEARCH", tech_line = line, reason = "test" };

        private static AiAction Attack(string zone, string targetType, int count) =>
            new AiAction { action_type = "ATTACK", target_zone = zone, target_type = targetType, count = count, reason = "test" };

        private static AiAction Gather(string resource, int count) =>
            new AiAction { action_type = "GATHER", resource_type = resource, count = count, reason = "test" };

        private AiPlanSession Session(params AiAction[] actions) =>
            new AiPlanSession("test-req", actions, "test-match", r => records.Add(r));

        private static PlayerState StateWith(int wood, int food, int gold, params BuildingType[] completed)
        {
            PlayerState s = PlayerState.CreateWithDefaultCatalog(1);
            s.Wood = wood; s.Food = food; s.Gold = gold;
            s.CurrentPopulation = 5; s.MaxPopulation = 25;
            s.CompletedBuildings.Add(BuildingType.TownCenter);
            foreach (BuildingType b in completed) s.CompletedBuildings.Add(b);
            return s;
        }

        [SetUp]
        public void SetUp()
        {
            records.Clear();
            AiPlanSchema.MaxActions = AiPlanSchema.DefaultMaxActions;
        }

        // ------------------------------------------------------------------ aiExec = false (danışma)

        [Test]
        public void AdviceOnly_ApplyNeverCallsTheCommandLayer()
        {
            FakeGateway gw = new FakeGateway(StateWith(1000, 1000, 1000, BuildingType.Barracks));
            AiPlanSession session = Session(Train("Spearman", 2), Build("House"));

            List<AiPlanItemResult> results = session.Apply(new List<bool> { true, true }, executionAllowed: false, gw);

            Assert.IsNull(results);
            Assert.AreEqual(0, gw.Executed.Count, "aiExec kapalıyken GameCommands katmanı çağrılmamalı");
            Assert.AreEqual(1000, gw.State.Food);
        }

        [Test]
        public void AdviceOnly_IsRecordedAndClosesThePlan()
        {
            AiPlanSession session = Session(Train("Spearman", 1));
            session.MarkAdviceOnly();

            Assert.IsTrue(session.IsDecided);
            Assert.AreEqual("ADVICE_ONLY", records[0].decision);
            Assert.IsFalse(records[0].ai_exec);
            Assert.IsNull(session.Apply(new List<bool> { true }, true, new FakeGateway(StateWith(999, 999, 999, BuildingType.Barracks))));
        }

        // ------------------------------------------------------------------ aiExec = true (onaylı uygulama)

        [Test]
        public void OnlySelectedItemsAreApplied()
        {
            FakeGateway gw = new FakeGateway(StateWith(1000, 1000, 1000, BuildingType.Barracks, BuildingType.Blacksmith));
            AiPlanSession session = Session(Train("Spearman", 2), Build("House"), Research("armor"));

            List<AiPlanItemResult> r = session.Apply(new List<bool> { true, false, true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.Applied, r[0].Status);
            Assert.AreEqual(AiPlanItemStatus.NotSelected, r[1].Status);
            Assert.AreEqual(AiPlanItemStatus.Applied, r[2].Status);
            Assert.AreEqual(2, gw.Executed.Count);
            Assert.IsFalse(gw.Executed.Exists(a => a.action_type == "BUILD"), "seçilmeyen madde uygulanmamalı");
            Assert.AreEqual("PARTIAL_APPROVE", records[0].decision);
            Assert.AreEqual(2, records[0].selected_count);
            Assert.AreEqual(2, records[0].applied_count);
        }

        [Test]
        public void NothingSelected_ChangesNoState()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500, BuildingType.Barracks));
            List<AiPlanItemResult> r = Session(Train("Spearman", 1), Build("House")).Apply(new List<bool> { false, false }, true, gw);

            Assert.AreEqual(0, gw.Executed.Count);
            Assert.AreEqual(500, gw.State.Wood);
            Assert.AreEqual(AiPlanItemStatus.NotSelected, r[0].Status);
            Assert.AreEqual(AiPlanItemStatus.NotSelected, r[1].Status);
        }

        [Test]
        public void SequentialValidation_SecondItemRejectedWhenResourcesOnlyCoverTheFirst()
        {
            // 1 Spearman = 60 yiyecek + 20 altın; kaynak yalnızca birine yetiyor
            FakeGateway gw = new FakeGateway(StateWith(0, 60, 20, BuildingType.Barracks));
            List<AiPlanItemResult> r = Session(Train("Spearman", 1), Train("Spearman", 1)).Apply(new List<bool> { true, true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.Applied, r[0].Status);
            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, r[1].Status);
            StringAssert.StartsWith("Not enough resources", r[1].Reason);
            Assert.AreEqual(1, gw.Executed.Count);
            Assert.AreEqual("FULL_APPROVE", records[0].decision);
            Assert.AreEqual(1, records[0].validator_rejected_count);
        }

        [Test]
        public void Dependency_TrainWithoutSelectingBuildIsRejectedForMissingBuilding()
        {
            FakeGateway gw = new FakeGateway(StateWith(1000, 1000, 1000)); // Barracks yok
            List<AiPlanItemResult> r = Session(Build("Barracks"), Train("Spearman", 4)).Apply(new List<bool> { false, true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.NotSelected, r[0].Status);
            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, r[1].Status);
            StringAssert.Contains("Required building (Barracks)", r[1].Reason);
            Assert.AreEqual(0, gw.Executed.Count);
        }

        [Test]
        public void Research_RequiresCompletedResearchBuilding()
        {
            FakeGateway gw = new FakeGateway(StateWith(1000, 1000, 1000));
            List<AiPlanItemResult> r = Session(Research("weapon")).Apply(new List<bool> { true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, r[0].Status);
            StringAssert.Contains("Required building (Blacksmith)", r[0].Reason);
        }

        [Test]
        public void SamePlanCannotBeAppliedTwice()
        {
            FakeGateway gw = new FakeGateway(StateWith(1000, 1000, 1000, BuildingType.Barracks));
            AiPlanSession session = Session(Train("Spearman", 1));

            Assert.IsNotNull(session.Apply(new List<bool> { true }, true, gw));
            Assert.IsNull(session.Apply(new List<bool> { true }, true, gw), "ikinci uygulama engellenmeli");
            Assert.IsFalse(session.Reject(true), "karara bağlanmış plan reddedilemez");
            Assert.AreEqual(1, gw.Executed.Count);
            Assert.AreEqual(1, records.Count);
        }

        [Test]
        public void Reject_ChangesNothingAndCannotBeAppliedAfterwards()
        {
            FakeGateway gw = new FakeGateway(StateWith(1000, 1000, 1000, BuildingType.Barracks));
            AiPlanSession session = Session(Train("Spearman", 3), Build("House"));

            Assert.IsTrue(session.Reject(true));
            Assert.IsNull(session.Apply(new List<bool> { true, true }, true, gw));
            Assert.AreEqual(0, gw.Executed.Count);
            Assert.AreEqual(1000, gw.State.Food);
            Assert.AreEqual("REJECT", records[0].decision);
        }

        // ------------------------------------------------------------------ şema

        [Test]
        public void Schema_RejectsUnknownActionType()
        {
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "SPAWN_ANYTHING", unit_type = "Cavalry", count = 5, reason = "r" }));
            CollectionAssert.AreEqual(new[] { "TRAIN_UNIT", "BUILD", "MOVE_GROUP", "RESEARCH", "ATTACK", "GATHER", "REPAIR", "DEMOLISH" }, AiPlanSchema.ActionTypes);
        }

        [Test]
        public void Schema_AcceptsAttackAndGather()
        {
            Assert.IsNull(AiPlanSchema.ValidateAction(Attack("West", "Cavalry", 3)));
            Assert.IsNull(AiPlanSchema.ValidateAction(Attack("North", null, 2)));
            Assert.IsNull(AiPlanSchema.ValidateAction(Gather("Gold", 2)));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(Attack("EnemyBase", null, 2)));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(Attack("West", "Dragon", 2)));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(Gather("Stone", 2)));
        }

        [Test]
        public void Schema_RejectsMoreThanMaxItems()
        {
            AiAction[] nine = new AiAction[9];
            for (int i = 0; i < nine.Length; i++) nine[i] = Build("House");
            List<AiAction> valid = new List<AiAction>();
            List<AiPlanSchema.Rejection> rejected = AiPlanSchema.Filter(new AiActionPlan { actions = nine }, valid);

            Assert.AreEqual(8, AiPlanSchema.DefaultMaxActions);
            Assert.AreEqual(8, valid.Count);
            Assert.AreEqual(1, rejected.Count);
        }

        [Test]
        public void Schema_RejectsCountOutOfRange()
        {
            foreach (int bad in new[] { 0, 21 })
            {
                Assert.IsNotNull(AiPlanSchema.ValidateAction(Train("Spearman", bad)), "TRAIN " + bad);
                Assert.IsNotNull(AiPlanSchema.ValidateAction(Attack("West", null, bad)), "ATTACK " + bad);
                Assert.IsNotNull(AiPlanSchema.ValidateAction(Gather("Wood", bad)), "GATHER " + bad);
            }
        }

        // ------------------------------------------------------------------ ATTACK / GATHER doğrulaması

        [Test]
        public void Attack_HiddenTargetIsRejected_VisibleTargetIsApplied()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500));
            gw.AddVisibleTarget("West", "Cavalry"); // NorthEast sis altında: görünür hedef yok

            List<AiPlanItemResult> r = Session(Attack("NorthEast", "TownCenter", 2), Attack("West", "Cavalry", 3))
                .Apply(new List<bool> { true, true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, r[0].Status);
            Assert.AreEqual("Target is not visible.", r[0].Reason);
            Assert.AreEqual(AiPlanItemStatus.Applied, r[1].Status);
            Assert.AreEqual(1, gw.Executed.Count, "sis altındaki hedef için GameCommands çağrılmamalı");
        }

        [Test]
        public void Attack_RequiresEnoughCombatUnits()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500)) { CombatUnits = 2 };
            gw.AddVisibleTarget("West", "Cavalry");
            List<AiPlanItemResult> r = Session(Attack("West", "Cavalry", 3)).Apply(new List<bool> { true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, r[0].Status);
            StringAssert.StartsWith("Not enough combat units", r[0].Reason);
        }

        [Test]
        public void Attack_WorkersCannotBeSentAsAttackers()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500));
            gw.AddVisibleTarget("West", "Cavalry");
            AiAction a = Attack("West", "Cavalry", 2);
            a.unit_type = "Worker";
            List<AiPlanItemResult> r = Session(a).Apply(new List<bool> { true }, true, gw);

            Assert.AreEqual("Only combat units can attack.", r[0].Reason);
        }

        [Test]
        public void Gather_RejectedWithoutEnoughIdleWorkers()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500)) { IdleWorkers = 1 };
            gw.ExploredResources.Add(ResourceType.Wood);
            List<AiPlanItemResult> r = Session(Gather("Wood", 3)).Apply(new List<bool> { true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, r[0].Status);
            StringAssert.StartsWith("Not enough idle workers", r[0].Reason);
            Assert.AreEqual(0, gw.Executed.Count);
        }

        [Test]
        public void Gather_RejectedForUnexploredResource_AppliedForExplored()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500)) { IdleWorkers = 4 };
            gw.ExploredResources.Add(ResourceType.Wood); // altın kaynağı henüz keşfedilmedi

            List<AiPlanItemResult> r = Session(Gather("Gold", 2), Gather("Wood", 2)).Apply(new List<bool> { true, true }, true, gw);

            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, r[0].Status);
            Assert.AreEqual("No explored Gold source found.", r[0].Reason);
            Assert.AreEqual(AiPlanItemStatus.Applied, r[1].Status);
            Assert.AreEqual(1, gw.Executed.Count);
            Assert.AreEqual("GATHER", gw.Executed[0].action_type);
        }

        // ------------------------------------------------------------------ sıralı uygulama (bekleme)

        [Test]
        public void InOrder_SecondGatherWaitsForFreeWorkers_ThenApplies()
        {
            // 3 işçi, her biri 2 işçi isteyen 2 madde: ilki hemen uygulanır, ikincisi işçiler boşa çıkınca
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500)) { IdleWorkers = 3 };
            gw.ExploredResources.Add(ResourceType.Wood);
            gw.ExploredResources.Add(ResourceType.Food);
            AiPlanSession session = Session(Gather("Wood", 2), Gather("Food", 2));

            Assert.IsTrue(session.Begin(new List<bool> { true, true }, true));
            Assert.IsFalse(session.Step(gw, 0f), "ikinci madde beklemeli");
            Assert.AreEqual(AiPlanItemStatus.Applied, session.Results[0].Status);
            Assert.AreEqual(AiPlanItemStatus.Waiting, session.Results[1].Status);
            StringAssert.StartsWith("Not enough idle workers", session.Results[1].Reason);
            Assert.AreEqual(0, records.Count, "uygulama bitmeden karar kaydı yazılmaz");

            gw.IdleWorkers += 2; // ör. inşaatı biten işçiler boşa çıktı
            Assert.IsTrue(session.Step(gw, 5f));
            Assert.AreEqual(AiPlanItemStatus.Applied, session.Results[1].Status);
            Assert.AreEqual(2, gw.Executed.Count);
            Assert.AreEqual("FULL_APPROVE", records[0].decision);
            Assert.AreEqual(2, records[0].applied_count);
        }

        [Test]
        public void InOrder_LaterItemsWaitForTheirTurn()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500)) { IdleWorkers = 1 };
            gw.ExploredResources.Add(ResourceType.Wood);
            AiPlanSession session = Session(Gather("Wood", 2), Train("Worker", 1));

            session.Begin(new List<bool> { true, true }, true);
            Assert.IsFalse(session.Step(gw, 0f));
            Assert.AreEqual(AiPlanItemStatus.Waiting, session.Results[0].Status);
            Assert.AreEqual(AiPlanItemStatus.Pending, session.Results[1].Status, "sıradaki madde öne geçmez");
            Assert.AreEqual(0, gw.Executed.Count);
        }

        [Test]
        public void InOrder_WaitingItemIsRejectedAfterTimeout_AndNextItemRuns()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500)) { IdleWorkers = 1 };
            gw.ExploredResources.Add(ResourceType.Wood);
            AiPlanSession session = Session(Gather("Wood", 2), Train("Worker", 1));

            session.Begin(new List<bool> { true, true }, true);
            Assert.IsFalse(session.Step(gw, 0f));
            Assert.IsFalse(session.Step(gw, AiPlanSession.DefaultWaitSeconds - 1f));
            Assert.IsTrue(session.Step(gw, AiPlanSession.DefaultWaitSeconds + 1f));
            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, session.Results[0].Status);
            Assert.AreEqual(AiPlanItemStatus.Applied, session.Results[1].Status);
            Assert.AreEqual(1, records[0].validator_rejected_count);
        }

        [Test]
        public void InOrder_PermanentFailureIsRejectedAtOnce()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500)) { IdleWorkers = 4 };
            gw.ExploredResources.Add(ResourceType.Wood); // altın keşfedilmedi: beklemek düzeltmez
            AiPlanSession session = Session(Gather("Gold", 2), Gather("Wood", 2));

            session.Begin(new List<bool> { true, true }, true);
            Assert.IsTrue(session.Step(gw, 0f));
            Assert.AreEqual(AiPlanItemStatus.ValidatorRejected, session.Results[0].Status);
            Assert.AreEqual(AiPlanItemStatus.Applied, session.Results[1].Status);
        }

        [Test]
        public void InOrder_BeginRefusedWhenExecutionNotAllowedOrAlreadyDecided()
        {
            AiPlanSession session = Session(Train("Worker", 1));
            Assert.IsFalse(session.Begin(new List<bool> { true }, false));
            Assert.IsTrue(session.Begin(new List<bool> { true }, true));
            Assert.IsFalse(session.Begin(new List<bool> { true }, true), "ikinci uygulama engellenmeli");
        }

        [Test]
        public void TransientFailureClassification()
        {
            Assert.IsTrue(AiPlanSession.IsTransientFailure("Not enough idle workers (have 1, need 2)."));
            Assert.IsTrue(AiPlanSession.IsTransientFailure("Not enough resources! Required: 50 Wood, 0 Food, 0 Gold."));
            Assert.IsTrue(AiPlanSession.IsTransientFailure("Population limit reached! (25/25)"));
            Assert.IsTrue(AiPlanSession.IsTransientFailure("Required building (Barracks) is missing or not completed."));
            Assert.IsFalse(AiPlanSession.IsTransientFailure("No explored Gold source found."));
            Assert.IsFalse(AiPlanSession.IsTransientFailure("Target is not visible."));
            Assert.IsFalse(AiPlanSession.IsTransientFailure(null));
            Assert.IsTrue(AiPlanSession.IsTransientFailure(AiPlanExecutor.NoFreeBuilderMessage),
                "all workers on earlier constructions: the next BUILD waits for one to finish");
        }

        [Test]
        public void Build_DoesNotPullWorkersOffAnotherConstruction()
        {
            Assert.IsTrue(AiPlanExecutor.IsFreeForNewConstruction(false, false, false), "idle / gathering workers can build");
            Assert.IsFalse(AiPlanExecutor.IsFreeForNewConstruction(true, false, false), "builders of the previous BUILD stay on their site");
            Assert.IsFalse(AiPlanExecutor.IsFreeForNewConstruction(false, true, false), "repair / demolish workers keep their job");
            Assert.IsFalse(AiPlanExecutor.IsFreeForNewConstruction(false, false, true), "firefighters keep fighting the fire");
        }

        [Test]
        public void LaterItems_DoNotTakeUnitsFromEarlierItems()
        {
            // Önceki ATTACK'ın askerleri saldırı sürdükçe ayrılmış kalır; hedef ölüp Idle olunca yeniden kullanılabilir
            Assert.IsTrue(AiPlanExecutor.IsClaimStillActive(AiPlanExecutor.UnitClaim.Attack, true, UnitState.Attacking));
            Assert.IsFalse(AiPlanExecutor.IsClaimStillActive(AiPlanExecutor.UnitClaim.Attack, true, UnitState.Idle));
            Assert.IsFalse(AiPlanExecutor.IsClaimStillActive(AiPlanExecutor.UnitClaim.Attack, true, UnitState.Moving),
                "player re-ordered the unit: claim released");
            Assert.IsFalse(AiPlanExecutor.IsClaimStillActive(AiPlanExecutor.UnitClaim.Attack, false, UnitState.Attacking));
            Assert.IsTrue(AiPlanExecutor.IsClaimStillActive(AiPlanExecutor.UnitClaim.Work, true, UnitState.Gathering));
            Assert.IsFalse(AiPlanExecutor.IsClaimStillActive(AiPlanExecutor.UnitClaim.Work, true, UnitState.Idle));

            // İşçi önceliği: boştaki < oyuncunun işindeki < önceki plan maddesinin işe gönderdiği
            Assert.Less(AiPlanExecutor.WorkerTier(true, false), AiPlanExecutor.WorkerTier(false, false));
            Assert.Less(AiPlanExecutor.WorkerTier(false, false), AiPlanExecutor.WorkerTier(false, true));

            // Ayrılmış birimler yüzünden uygulanamayan madde bekler (iptal olmaz)
            Assert.IsTrue(AiPlanSession.IsTransientFailure(AiPlanExecutor.UnitsBusyAttackingMessage));
            Assert.IsTrue(AiPlanSession.IsTransientFailure("Not enough combat units (have 0, need 2)."));
        }

        [Test]
        public void DecisionRecord_IncludesNewActionTypes()
        {
            FakeGateway gw = new FakeGateway(StateWith(500, 500, 500));
            gw.AddVisibleTarget("West", "Cavalry");
            gw.ExploredResources.Add(ResourceType.Food);
            Session(Attack("West", "Cavalry", 2), Gather("Food", 1), Train("Spearman", 1))
                .Apply(new List<bool> { true, true, false }, true, gw);

            CollectionAssert.AreEqual(new[] { "ATTACK", "GATHER", "TRAIN_UNIT" }, records[0].action_types);
            Assert.AreEqual("PARTIAL_APPROVE", records[0].decision);
            Assert.AreEqual(2, records[0].applied_count);
        }

        // ------------------------------------------------------------------ soru kapısı (cooldown yok)

        [Test]
        public void QuestionGate_NoCooldown_SecondQuestionAllowedRightAfterAnswer()
        {
            AiQuestionGate gate = new AiQuestionGate();
            Assert.IsTrue(gate.TryBegin(), "ilk soru");
            Assert.IsFalse(gate.TryBegin(), "cevap beklenirken ikinci soru engellenir");
            gate.Complete(); // ilk cevap geldi
            Assert.IsTrue(gate.TryBegin(), "cevap gelir gelmez (süre beklemeden) ikinci soru gönderilebilir");
            gate.Complete();
            Assert.IsFalse(gate.IsWaitingForAnswer);
        }

        // ------------------------------------------------------------------ oda ayarı

        [Test]
        public void RoomSetting_DefaultsToOffAndLocksForTheMatch()
        {
            Assert.IsFalse(AiRoomSettings.ReadFromRoom(null));
            Assert.IsFalse(AiRoomSettings.ReadFromRoom(new ExitGames.Client.Photon.Hashtable()));
            Assert.IsFalse(AiRoomSettings.ReadFromRoom(new ExitGames.Client.Photon.Hashtable { { AiRoomSettings.ExecPropertyKey, "yes" } }));
            Assert.IsTrue(AiRoomSettings.ReadFromRoom(new ExitGames.Client.Photon.Hashtable { { AiRoomSettings.ExecPropertyKey, true } }));

            try
            {
                AiRoomSettings.ResetForNewMatch();
                AiRoomSettings.LockForMatch(true);
                AiRoomSettings.LockForMatch(false); // maç içinde değiştirilemez
                Assert.IsTrue(AiRoomSettings.ExecutionAllowed);
                Assert.IsTrue(AiRoomSettings.IsLocked);
            }
            finally
            {
                AiRoomSettings.ResetForNewMatch();
            }
        }
    }
}
#endif
