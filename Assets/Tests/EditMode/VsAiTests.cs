#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using RTS.AI;
using RTS.Bot;
using RTS.Core;
using RTS.Fog;
using RTS.Networking;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// VsAI (AI rakip) testleri: TeamId tabanlı sahiplik / doğrulama, takım başına görünürlük, VsAI'da aiExec,
    /// bot karar kuralları (gateway kapalıyken kural katmanı) ve AiServiceLauncher çekirdeği (sahte process / probe).
    /// Çok oyunculu regresyon: aynı test koşusundaki mevcut testler (RTSEditModeTests, AiPlanApprovalTests ...) değişmeden geçmelidir.
    /// </summary>
    public class VsAiTests
    {
        private readonly List<Object> cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            TeamContext.ResetForNewMatch();
            for (int i = cleanup.Count - 1; i >= 0; i--) if (cleanup[i] != null) Object.DestroyImmediate(cleanup[i]);
            cleanup.Clear();
        }

        private UnitData Data(UnitType type, int vision = 4)
        {
            UnitData d = ScriptableObject.CreateInstance<UnitData>();
            d.unitType = type;
            d.visionRadius = vision;
            d.maxHealth = 50;
            cleanup.Add(d);
            return d;
        }

        private Unit SpawnUnit(UnitData data, int owner, Vector2 pos)
        {
            GameObject go = new GameObject($"U_{owner}_{data.unitType}");
            go.transform.position = new Vector3(pos.x + 0.5f, pos.y + 0.5f, 0f);
            Unit u = go.AddComponent<Unit>();
            u.InitializeForTest(data, owner);
            cleanup.Add(go);
            return u;
        }

        private VisibilityService MakeWorld(int size = 48)
        {
            GameObject gridGo = new GameObject("TestGrid");
            gridGo.AddComponent<GridManager>().InitializeForTest(new Vector2Int(size, size));
            cleanup.Add(gridGo);
            GameObject visGo = new GameObject("TestVis");
            VisibilityService vis = visGo.AddComponent<VisibilityService>();
            vis.InitializeGrid(new Vector2Int(size, size));
            cleanup.Add(visGo);
            return vis;
        }

        // ============================================================== TeamId sahiplik / validator
        [Test]
        public void BotUnit_IsNotMine_ButSimulatedLocallyOnlyInVsAI()
        {
            MakeWorld();
            Unit bot = SpawnUnit(Data(UnitType.Spearman), TeamContext.BotTeam, new Vector2(30, 30));
            Unit human = SpawnUnit(Data(UnitType.Spearman), TeamContext.HumanTeam, new Vector2(5, 5));

            TeamContext.SetForTests(false); // çok oyunculu / normal: davranış eskisiyle aynı
            Assert.IsFalse(bot.IsMine);
            Assert.IsFalse(bot.HasAuthority, "Normal maçta rakip birimi bu client'ta simüle edilmez");
            Assert.AreEqual(human.IsMine, human.HasAuthority);

            TeamContext.SetForTests(true);  // VsAI
            Assert.IsFalse(bot.IsMine, "İnsan oyuncu bot birimini seçemez / kontrol edemez");
            Assert.IsTrue(bot.HasAuthority, "VsAI'da bot birimi bu makinede simüle edilir");
            Assert.IsTrue(human.IsMine && human.HasAuthority);
        }

        [Test]
        public void HumanCommand_CannotMoveOrAttackWithBotUnits()
        {
            MakeWorld();
            TeamContext.SetForTests(true);
            Unit bot = SpawnUnit(Data(UnitType.Spearman), TeamContext.BotTeam, new Vector2(30, 30));
            Unit human = SpawnUnit(Data(UnitType.Spearman), TeamContext.HumanTeam, new Vector2(5, 5));

            ValidationResult move = GameCommands.RequestMove(new List<Unit> { bot }, new Vector2(10, 10));
            Assert.IsFalse(move.Ok);
            StringAssert.Contains("own units", move.Reason);

            ValidationResult attack = GameCommands.RequestAttack(new List<Unit> { bot }, human);
            Assert.IsFalse(attack.Ok, "İnsan, bot birimine saldırı emri veremez");
        }

        [Test]
        public void BotCommands_GoThroughValidatorAsBotTeam_AndCannotUseHumanUnits()
        {
            MakeWorld();
            TeamContext.SetForTests(true);
            Unit bot = SpawnUnit(Data(UnitType.Spearman), TeamContext.BotTeam, new Vector2(30, 30));
            Unit human = SpawnUnit(Data(UnitType.Spearman), TeamContext.HumanTeam, new Vector2(5, 5));
            string botRejection = null;
            System.Action<int, string> h = (team, reason) => botRejection = reason;
            GameCommands.OnTeamActionRejected += h;
            try
            {
                using (GameCommands.ActAs(TeamContext.BotTeam))
                {
                    Assert.AreEqual(TeamContext.BotTeam, GameCommands.ActingTeam);
                    Assert.IsFalse(GameCommands.RequestMove(new List<Unit> { human }, new Vector2(20, 20)).Ok, "Bot insan birimini yönetemez");
                    Assert.IsNotNull(botRejection, "Bot retleri HUD yerine OnTeamActionRejected'a gider");
                }
                Assert.AreEqual(ResourceManager.LocalPlayerActorNumber, GameCommands.ActingTeam, "Kapsam kapanınca yerel oyuncuya döner");
            }
            finally
            {
                GameCommands.OnTeamActionRejected -= h;
            }
        }

        [Test]
        public void ActAs_RejectsArbitraryTeamsOutsideVsAI()
        {
            TeamContext.SetForTests(false);
            Assert.Throws<System.InvalidOperationException>(() => GameCommands.ActAs(2).Dispose());
        }

        [Test]
        public void Validator_UsesTeamIdAsPlayerId()
        {
            PlayerState human = PlayerState.CreateWithDefaultCatalog(TeamContext.HumanTeam);
            human.CompletedBuildings.Add(BuildingType.Barracks);
            ValidationResult train = GameActionValidator.ValidateTrainUnit(human, UnitType.Spearman, 1, BuildingType.Barracks, true, TeamContext.BotTeam);
            Assert.IsFalse(train.Ok, "İnsan, botun binasında birim eğitemez");
            ValidationResult selfAttack = GameActionValidator.ValidateAttack(PlayerState.CreateWithDefaultCatalog(TeamContext.BotTeam), 1, true, TeamContext.BotTeam, Vector2Int.zero);
            Assert.IsFalse(selfAttack.Ok, "Bot kendi birimine saldıramaz");
        }

        [Test]
        public void TeamEconomies_AreSeparate()
        {
            GameObject go = new GameObject("RM");
            cleanup.Add(go);
            ResourceManager rm = go.AddComponent<ResourceManager>();
            rm.ConfigureForTests(200, 200, 100);
            Assert.IsTrue(rm.ForTeam(TeamContext.BotTeam).Spend(150, 0, 0));
            Assert.AreEqual(200, rm.Wood, "Botun harcaması yerel oyuncunun kaynağını etkilemez");
            Assert.AreEqual(50, rm.ForTeam(TeamContext.BotTeam).Wood);
            Assert.AreSame(rm.Local, rm.ForTeam(ResourceManager.LocalPlayerActorNumber));
        }

        // ============================================================== takım başına görünürlük
        [Test]
        public void Visibility_IsComputedPerTeam_BotNeverSeesHiddenHumanUnits()
        {
            VisibilityService vis = MakeWorld();
            TeamContext.SetForTests(true);
            vis.RegisterViewerTeam(TeamContext.BotTeam);

            SpawnUnit(Data(UnitType.Worker, 4), TeamContext.HumanTeam, new Vector2(4, 4));           // insan üssü
            SpawnUnit(Data(UnitType.Archer, 2), TeamContext.HumanTeam, new Vector2(4, 40));          // insanın GİZLİ birimi (botun görüşü dışında)
            SpawnUnit(Data(UnitType.Spearman, 4), TeamContext.BotTeam, new Vector2(40, 40));         // bot
            SpawnUnit(Data(UnitType.Cavalry, 1), TeamContext.HumanTeam, new Vector2(42, 40));        // botun gördüğü insan birimi (görüşü 1: botu görmez)

            vis.RecalculateVisibility(TeamContext.HumanTeam);

            List<VisibleEnemySummary> botSees = vis.GetVisibleEnemies(TeamContext.BotTeam);
            Assert.AreEqual(1, botSees.Count);
            Assert.AreEqual(UnitType.Cavalry, botSees[0].UnitType);
            foreach (VisibleEnemySummary s in botSees) Assert.AreNotEqual(UnitType.Archer, s.UnitType, "Bot, insanın gizli birimini göremez");
            foreach (Unit u in vis.GetVisibleEnemyUnits(TeamContext.BotTeam)) Assert.AreNotEqual(UnitType.Archer, u.Data.unitType);

            // İnsanın görüşü ayrı: bot (40,40) insanın görüşü dışında
            Assert.AreEqual(0, vis.GetVisibleEnemies(TeamContext.HumanTeam).Count);
            // Botun keşif durumu kendi ızgarasından: insan üssü bot için keşfedilmemiş
            Assert.AreEqual(FogState.Hidden, vis.GetCellFogState(TeamContext.BotTeam, new Vector2Int(4, 4)));
            Assert.AreEqual(FogState.Visible, vis.GetCellFogState(TeamContext.HumanTeam, new Vector2Int(4, 4)));
        }

        // ============================================================== aiExec / oda özellikleri
        [Test]
        public void VsAI_AiExecIsAlwaysTrue_AndMultiplayerUnchanged()
        {
            var off = new ExitGames.Client.Photon.Hashtable { { AiRoomSettings.ExecPropertyKey, false } };
            Assert.IsTrue(GameBootstrap.ResolveAiExecution(true, true, false, off), "VsAI: aiExec her zaman açık");
            Assert.IsTrue(GameBootstrap.ResolveAiExecution(true, true, false, null));
            Assert.IsFalse(GameBootstrap.ResolveAiExecution(false, false, true, off), "Çevrimiçi: yalnızca oda özelliği");
            Assert.IsTrue(GameBootstrap.ResolveAiExecution(false, false, false,
                new ExitGames.Client.Photon.Hashtable { { AiRoomSettings.ExecPropertyKey, true } }));

            Photon.Realtime.RoomOptions opts = LobbyManager.BuildVsAiRoomOptions(GameMode.SciFi);
            Assert.AreEqual(true, opts.CustomRoomProperties[AiRoomSettings.ExecPropertyKey]);
            Assert.AreEqual(TeamContext.MatchTypeVsAI, opts.CustomRoomProperties[TeamContext.MatchTypePropertyKey]);
            Assert.AreEqual("SciFi", opts.CustomRoomProperties[GameModeRegistry.RoomModePropertyKey]);
            Assert.IsTrue(TeamContext.ReadIsVsAI(opts.CustomRoomProperties));

            // Normal oda kurulumu VsAI işaretini taşımaz
            Assert.IsFalse(TeamContext.ReadIsVsAI(LobbyManager.BuildRoomOptions(GameMode.Medieval).CustomRoomProperties));
        }

        [Test]
        public void VsAI_CannotBeEnabledInOnlineRoom()
        {
            TeamContext.ResetForNewMatch();
            TeamContext.LockForMatch(true, offlineRoom: false);
            Assert.IsFalse(TeamContext.IsVsAI);
        }

        // Bot karar kuralları: VsAiBotTests.cs (güç karşılaştırması, harman, BotBuildPlanner, duvar, felaket, parite)

        // ============================================================== AiServiceLauncher çekirdeği (sahte nesnelerle)
        private sealed class FakeProbe : IAiHealthProbe, IAiShutdownClient
        {
            public bool GatewayUp;
            public bool LlmUp = true;
            public string Health = "{\"status\":\"ready\",\"laya\":\"ready\",\"llm\":\"ready\",\"device\":\"cuda\"}";
            public int ShutdownCalls;
            public Task<AiHealthResult> ProbeAsync(string url, CancellationToken ct)
            {
                bool up = url.Contains("11434") ? LlmUp : GatewayUp;
                return Task.FromResult(new AiHealthResult { Reachable = up, Body = up ? Health : null });
            }
            public Task<bool> RequestShutdownAsync(string url, string token, CancellationToken ct)
            {
                ShutdownCalls++;
                return Task.FromResult(!string.IsNullOrEmpty(token));
            }
        }

        private sealed class FakeProcess : IAiRunningProcess
        {
            public bool Exited; public int Kills;
            public int Id => 4242;
            public bool HasExited => Exited;
            public void KillTree() { Kills++; Exited = true; }
            public bool WaitForExit(int ms) => Exited;
        }

        private sealed class FakeRunner : IAiProcessRunner
        {
            public int Starts; public FakeProcess Last; public System.Action OnStart;
            public IAiRunningProcess Start(string exe, string args, string workDir, string logPath)
            {
                Starts++;
                OnStart?.Invoke();
                return Last = new FakeProcess();
            }
        }

        private static AiServiceLauncherCore MakeCore(FakeProbe probe, FakeRunner runner, float timeout, out string tempRoot)
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "rts_launcher_test_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "ai", ".venv", "Scripts"));
            File.WriteAllText(Path.Combine(tempRoot, "ai", ".venv", "Scripts", "python.exe"), "fake");
            AiServicesConfig cfg = new AiServicesConfig();
            cfg.llm.autoStart = false;
            cfg.gateway.startupTimeoutSeconds = timeout;
            return new AiServiceLauncherCore(cfg, probe, runner, probe, (t, ct) => Task.CompletedTask)
            {
                BaseDirectories = new[] { tempRoot },
                LogDirectory = Path.Combine(tempRoot, "logs"),
                TokenDirectory = Path.Combine(tempRoot, "tok"),
            };
        }

        [Test]
        public void Launcher_ServiceAlreadyRunning_DoesNotStartSecondProcess_AndDoesNotStopIt()
        {
            FakeProbe probe = new FakeProbe { GatewayUp = true };
            FakeRunner runner = new FakeRunner();
            AiServiceLauncherCore core = MakeCore(probe, runner, 5f, out string root);
            AiServiceState s = core.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.AreEqual(AiServiceState.Ready, s);
            Assert.AreEqual(0, runner.Starts, "Çalışan servis için ikinci process açılmaz");
            Assert.IsFalse(core.StartedGateway);
            core.StopStartedServices();
            Assert.AreEqual(0, probe.ShutdownCalls, "Başlatan olmayan örnek çıkışta servisi kapatmaz");
            Directory.Delete(root, true);
        }

        [Test]
        public void Launcher_TimesOutToFailed()
        {
            FakeProbe probe = new FakeProbe { GatewayUp = false };
            FakeRunner runner = new FakeRunner();
            AiServiceLauncherCore core = MakeCore(probe, runner, 0.2f, out string root);
            AiServiceState s = core.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.AreEqual(AiServiceState.Failed, s);
            Assert.AreEqual(1, runner.Starts);
            Directory.Delete(root, true);
        }

        [Test]
        public void Launcher_StartsWhenDown_ReportsDegraded_AndStopsOnlyWhatItStarted()
        {
            FakeProbe probe = new FakeProbe { GatewayUp = false, Health = "{\"laya\":\"failed\",\"llm\":\"ready\",\"device\":\"none\"}" };
            FakeRunner runner = new FakeRunner();
            runner.OnStart = () => probe.GatewayUp = true; // process başlayınca health cevap vermeye başlar
            AiServiceLauncherCore core = MakeCore(probe, runner, 5f, out string root);
            Assert.AreEqual(AiServiceState.Degraded, core.RunAsync(CancellationToken.None).GetAwaiter().GetResult());
            Assert.IsTrue(core.StartedGateway);
            core.StopStartedServices(10);
            Assert.AreEqual(1, probe.ShutdownCalls, "Önce token ile POST /shutdown denenir");
            Assert.AreEqual(1, runner.Last.Kills, "Kapanmazsa process ağacı sonlandırılır");
            Directory.Delete(root, true);
        }
    }
}
#endif
