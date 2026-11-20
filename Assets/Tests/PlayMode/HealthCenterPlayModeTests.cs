#if RTS_PLAYMODE_TESTS
// Sağlık merkezi (Health Center / Med Bay) uçtan uca oynanış testleri: Game sahnesi yüklenir, merkez oyuncunun komut
// yolundan (GameCommands.RequestBuild → işçiler inşa eder) kurulur ve yaralı birimlerin davranışı gerçek bileşenlerle
// (UnitHealSeeker, HealthCenter, UnitMovement, WorkerGatherer, BotController) doğrulanır.
// RTS_PLAYMODE_TESTS define'ı yalnızca test kopyasında açıktır (bkz. GameplayPlayModeTests.cs başlığı).
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Photon.Pun;
using RTS.Bot;
using RTS.Buildings;
using RTS.Core;
using RTS.Networking;
using RTS.Resources;
using RTS.Units;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RTS.Tests
{
    [TestFixture]
    public class HealthCenterPlayModeTests
    {
        private const float TimeScale = 10f;

        private static int LocalId => ResourceManager.LocalPlayerActorNumber;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            yield break;
        }

        // ------------------------------------------------------------------------------------------ yardımcılar
        private static IEnumerator LoadGame(bool vsAi)
        {
            Time.timeScale = 1f;
            if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable
                {
                    { TeamContext.MatchTypePropertyKey, vsAi ? TeamContext.MatchTypeVsAI : "Normal" }
                });
            }
            SceneManager.LoadScene("Game");
            yield return null;

            if (TeamContext.IsVsAI != vsAi && PhotonNetwork.InRoom)
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable
                {
                    { TeamContext.MatchTypePropertyKey, vsAi ? TeamContext.MatchTypeVsAI : "Normal" }
                });
                SceneManager.LoadScene("Game");
                yield return null;
            }

            yield return WaitFor(() =>
                GameBootstrap.Instance != null &&
                Building.GetBuildingsByOwner(LocalId).Count > 0 &&
                Unit.GetUnitsByOwner(LocalId).Count >= 5 &&
                (!vsAi || Building.GetBuildingsByOwner(TeamContext.BotTeam).Count > 0),
                30f, "initial spawn");
            // Rastgele felaketler (yangında tüm işçiler koşar, salgın işçi öldürür) inşaat / iyileşme sürelerini bozmasın
            if (RTS.Disasters.DisasterManager.Instance != null) RTS.Disasters.DisasterManager.Instance.enabled = false;
            Time.timeScale = TimeScale;
        }

        private static IEnumerator WaitFor(Func<bool> condition, float gameSeconds, string what)
        {
            float deadline = Time.time + gameSeconds;
            float realDeadline = Time.realtimeSinceStartup + Mathf.Max(30f, gameSeconds * 2f);
            while (!condition())
            {
                if (Time.time > deadline || Time.realtimeSinceStartup > realDeadline)
                    Assert.Fail($"Timed out waiting for: {what}");
                yield return null;
            }
        }

        private static Building OwnTownCenter(int owner)
        {
            foreach (Building b in Building.GetBuildingsByOwner(owner))
                if (b != null && b.IsAlive && b.Data != null && b.Data.buildingType == BuildingType.TownCenter) return b;
            return null;
        }

        private static List<Unit> OwnUnits(int owner, UnitType type)
        {
            List<Unit> list = new List<Unit>();
            foreach (Unit u in Unit.GetUnitsByOwner(owner))
                if (u != null && u.IsAlive && u.Data != null && u.Data.unitType == type) list.Add(u);
            return list;
        }

        /// <summary>Takımın işçileriyle üssün yanına sağlık merkezi kurar ve inşaatın bitmesini bekler.</summary>
        private static IEnumerator BuildHealthCenter(int owner, Action<HealthCenter> done)
        {
            ResourceManager.Instance.ForTeam(owner).Add(ResourceType.Wood, 300);
            ResourceManager.Instance.ForTeam(owner).Add(ResourceType.Gold, 200);

            List<Unit> workers = OwnUnits(owner, UnitType.Worker);
            Building tc = OwnTownCenter(owner);
            Assert.IsNotNull(tc, "town center");
            Vector2Int center = tc.BottomLeftCell + tc.Footprint / 2;

            bool placed = false;
            using (owner == LocalId ? null : GameCommands.ActAs(owner))
            {
                for (int radius = 4; radius <= 12 && !placed; radius++)
                    for (int dx = -radius; dx <= radius && !placed; dx++)
                        for (int dy = -radius; dy <= radius && !placed; dy++)
                        {
                            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;
                            placed = GameCommands.RequestBuild(workers, BuildingType.HealthCenter,
                                new Vector2Int(center.x + dx, center.y + dy), silent: true).Ok;
                        }
            }
            Assert.IsTrue(placed, "a Health Center site near the base was accepted");

            HealthCenter hc = null;
            yield return WaitFor(() =>
            {
                foreach (HealthCenter c in HealthCenter.All)
                    if (c != null && c.OwnerId == owner && c.IsOperational) { hc = c; return true; }
                return false;
            }, 240f, "Health Center construction completed");
            done(hc);
        }

        /// <summary>Birimin canını azami canın verilen oranına düşürür (gerçek hasar yolu: RequestDamageFromAttacker).</summary>
        private static void Wound(Unit u, float fraction)
        {
            int target = Mathf.Max(1, Mathf.FloorToInt(u.MaxHealth * fraction));
            u.RequestDamageFromAttacker(u.CurrentHealth - target);
            Assert.IsTrue(HealthCenterRules.IsBelowThreshold(u.CurrentHealth, u.MaxHealth), $"wounded to {u.CurrentHealth}/{u.MaxHealth}");
        }

        // ------------------------------------------------------------------------------------------ testler
        [UnityTest]
        public IEnumerator Prefabs_HealthCenterAndUnitsAreBaked()
        {
            yield return LoadGame(vsAi: false);
            BuildingData data = ResourceManager.Instance.GetBuildingData(BuildingType.HealthCenter);
            Assert.IsNotNull(data, "HealthCenterData is in the building catalog (Resources/BuildingData)");
            GameObject prefab = UnityEngine.Resources.Load<GameObject>(data.resourcePrefabPath);
            Assert.IsNotNull(prefab?.GetComponent<HealthCenter>(), "HealthCenter prefab");
            foreach (Unit u in Unit.GetUnitsByOwner(LocalId))
                Assert.IsNotNull(u.GetComponent<UnitHealSeeker>(), $"{u.name} has UnitHealSeeker");
        }

        [UnityTest]
        public IEnumerator WoundedIdleUnit_EntersHealthCenter_HidesForHealSeconds_AndLeavesAtFullHealth()
        {
            yield return LoadGame(vsAi: false);
            HealthCenter hc = null;
            yield return BuildHealthCenter(LocalId, c => hc = c);

            Unit s = OwnUnits(LocalId, UnitType.Spearman)[0];
            UnitHealSeeker seeker = s.GetComponent<UnitHealSeeker>();
            yield return WaitFor(() => s.State == UnitState.Idle, 20f, "spearman idle");
            Wound(s, 0.2f);
            int woundedHp = s.CurrentHealth;

            yield return WaitFor(() => seeker.IsGoingToHeal || s.IsHiddenInBuilding, 10f, "wounded idle spearman sets off to heal");
            yield return WaitFor(() => s.IsHiddenInBuilding, 60f, "spearman enters the Health Center");
            float entered = Time.time;
            Assert.AreEqual(UnitState.Healing, s.State);
            Assert.AreEqual(1, hc.PatientCount);
            Assert.IsFalse(s.IsVisibleInFog, "hidden on the map while inside");
            Assert.IsFalse(s.GetComponent<Collider2D>().enabled, "cannot be clicked / hit while inside");
            Assert.AreEqual(woundedHp, s.CurrentHealth, 2, "healing starts inside, not on the way");

            yield return WaitFor(() => !s.IsHiddenInBuilding, 30f, "spearman comes out");
            float stayed = Time.time - entered;
            Assert.That(stayed, Is.InRange(HealthCenterRules.HealSeconds - 0.3f, HealthCenterRules.HealSeconds + 1.5f), "stay ≈ HealSeconds");
            Assert.AreEqual(s.MaxHealth, s.CurrentHealth, "full health after healing");
            Assert.AreEqual(UnitState.Idle, s.State);
            Assert.IsFalse(hc.Building.ContainsCell(s.GridCell), "placed outside the footprint");
            Assert.AreEqual(0, hc.PatientCount);
            Assert.IsFalse(seeker.IsBusyHealing);
        }

        [UnityTest]
        public IEnumerator BusyWorker_KeepsGathering_ThenHealsWhenItsJobEnds()
        {
            yield return LoadGame(vsAi: false);
            HealthCenter hc = null;
            yield return BuildHealthCenter(LocalId, c => hc = c);

            Unit w = OwnUnits(LocalId, UnitType.Worker)[0];
            WorkerGatherer wg = w.GetComponent<WorkerGatherer>();
            ResourceNode node = null;
            float best = float.MaxValue;
            foreach (KeyValuePair<int, ResourceNode> kv in ResourceSpawner.Instance.ActiveNodes)
            {
                ResourceNode n = kv.Value;
                if (n == null || n.IsDepleted || n.ResourceType != ResourceType.Wood) continue;
                float sq = ((Vector2)n.transform.position - (Vector2)w.transform.position).sqrMagnitude;
                if (sq < best) { best = sq; node = n; }
            }
            Assert.IsTrue(GameCommands.RequestGather(new List<Unit> { w }, node).Ok, "gather order");
            yield return WaitFor(() => wg.HasActiveJob && w.State == UnitState.Gathering, 20f, "worker gathering");

            Wound(w, 0.2f);
            float until = Time.time + 6f;
            while (Time.time < until)
            {
                Assert.IsFalse(w.IsHiddenInBuilding || w.GetComponent<UnitHealSeeker>().IsBusyHealing,
                    "a worker with an active job is not pulled off it");
                yield return null;
            }
            Assert.IsTrue(wg.HasActiveJob, "still gathering");

            // İş biter (oyuncu işçiyi bırakır): boşta kalan yaralı işçi merkeze gider
            wg.CancelJobs();
            w.GetComponent<UnitMovement>().StopMoving();
            w.SetState(UnitState.Idle);
            yield return WaitFor(() => w.IsHiddenInBuilding, 60f, "idle wounded worker enters the Health Center");
            yield return WaitFor(() => !w.IsHiddenInBuilding, 30f, "worker comes out");
            Assert.AreEqual(w.MaxHealth, w.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator PlayerMoveOrder_CancelsTheHealTrip_AndFreesTheSlot()
        {
            yield return LoadGame(vsAi: false);
            HealthCenter hc = null;
            yield return BuildHealthCenter(LocalId, c => hc = c);

            Unit s = OwnUnits(LocalId, UnitType.Spearman)[0];
            UnitHealSeeker seeker = s.GetComponent<UnitHealSeeker>();
            yield return WaitFor(() => s.State == UnitState.Idle, 20f, "spearman idle");
            Time.timeScale = 1f; // yolculuğu yakalamak için
            Wound(s, 0.2f);
            yield return WaitFor(() => seeker.IsGoingToHeal, 10f, "spearman sets off to heal");
            Assert.AreEqual(1, hc.ReservedCount, "slot reserved while walking");

            Vector2 away = (Vector2)OwnTownCenter(LocalId).transform.position + new Vector2(-6f, -6f);
            Assert.IsTrue(GameCommands.RequestMove(new List<Unit> { s }, away).Ok);
            yield return null;
            yield return null;
            Assert.IsFalse(seeker.IsGoingToHeal, "player order wins over the heal trip");
            Assert.AreEqual(0, hc.ReservedCount, "reservation released");
            Assert.IsFalse(s.IsHiddenInBuilding);
        }

        [UnityTest]
        public IEnumerator RightClickHeal_SendsAUnitAboveTheThreshold()
        {
            yield return LoadGame(vsAi: false);
            HealthCenter hc = null;
            yield return BuildHealthCenter(LocalId, c => hc = c);

            Unit s = OwnUnits(LocalId, UnitType.Spearman)[0];
            Wound(s, 0.2f);
            // Eşiğin üstüne çıkar (ör. %60): kendiliğinden gitmez ama oyuncu emriyle gider
            s.SetHealthByHealing(Mathf.CeilToInt(s.MaxHealth * 0.6f));
            Assert.IsFalse(HealthCenterRules.IsBelowThreshold(s.CurrentHealth, s.MaxHealth));
            Assert.IsTrue(GameCommands.RequestHeal(new List<Unit> { s }, hc).Ok);
            yield return WaitFor(() => s.IsHiddenInBuilding, 60f, "ordered unit enters");
            yield return WaitFor(() => !s.IsHiddenInBuilding, 30f, "ordered unit comes out");
            Assert.AreEqual(s.MaxHealth, s.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator DestroyedHealthCenter_ReleasesPatientsWithTheirCurrentHealth()
        {
            yield return LoadGame(vsAi: false);
            HealthCenter hc = null;
            yield return BuildHealthCenter(LocalId, c => hc = c);

            Unit s = OwnUnits(LocalId, UnitType.Spearman)[0];
            yield return WaitFor(() => s.State == UnitState.Idle, 20f, "spearman idle");
            Wound(s, 0.2f);
            yield return WaitFor(() => s.IsHiddenInBuilding, 60f, "spearman enters");
            Time.timeScale = 1f;

            Building b = hc.Building;
            b.RequestDamageFromAttacker(b.CurrentHealth + 1000);
            yield return null;
            yield return null;
            Assert.IsTrue(b == null || !b.IsAlive, "Health Center destroyed");
            Assert.IsTrue(s != null && s.IsAlive);
            Assert.IsFalse(s.IsHiddenInBuilding, "patient is back on the map");
            Assert.Less(s.CurrentHealth, s.MaxHealth, "not fully healed");
            Assert.AreNotEqual(UnitState.Healing, s.State);
        }

        [UnityTest]
        public IEnumerator Healing_IsNotReportedToTheAiCommanderAsAnAttack()
        {
            yield return LoadGame(vsAi: false);
            Assert.IsNotNull(RTS.AI.AiEventRecorder.Instance, "AiEventRecorder in the Game scene");
            Unit u = OwnUnits(LocalId, UnitType.Spearman)[0];

            int Attacks()
            {
                int n = 0;
                foreach (RTS.AI.AiRecentEvent e in RTS.AI.AiEventRecorder.Instance.GetRecent()) if (e.type == "UNDER_ATTACK") n++;
                return n;
            }

            RTS.AI.AiEventRecorder.Instance.Clear();
            Wound(u, 0.2f);
            yield return null;
            Assert.AreEqual(1, Attacks(), "real damage is recorded");

            // Clear() sıfırlar ve throttle'ı kaldırır: iyileşme (can artışı) saldırı sayılsaydı yeni bir kayıt görünürdü
            RTS.AI.AiEventRecorder.Instance.Clear();
            u.SetHealthByHealing(u.MaxHealth);
            yield return null;
            Assert.AreEqual(u.MaxHealth, u.CurrentHealth);
            Assert.AreEqual(0, Attacks(), "healing is not an attack (UNDER_ATTACK would mislead the AI Commander)");

            u.RequestDamageFromAttacker(5);
            yield return null;
            Assert.AreEqual(1, Attacks(), "damage after healing is recorded again");
        }

        [UnityTest]
        public IEnumerator VsAi_BotUnitsAlsoHealInTheirOwnHealthCenter()
        {
            yield return LoadGame(vsAi: true);
            // Bot karar katmanı testin birimine emir vermesin (iyileşme bileşenleri yine çalışır)
            foreach (BotController bc in UnityEngine.Object.FindObjectsByType<BotController>(FindObjectsSortMode.None)) bc.enabled = false;

            int bot = TeamContext.BotTeam;
            HealthCenter hc = null;
            yield return BuildHealthCenter(bot, c => hc = c);
            Assert.AreEqual(bot, hc.OwnerId);

            Unit s = OwnUnits(bot, UnitType.Spearman)[0];
            yield return WaitFor(() => s.State == UnitState.Idle, 20f, "bot spearman idle");
            Wound(s, 0.2f);
            yield return WaitFor(() => s.IsHiddenInBuilding, 60f, "bot spearman enters its Health Center");
            Assert.IsFalse(s.IsVisibleInFog, "hidden from the human player too");
            yield return WaitFor(() => !s.IsHiddenInBuilding, 30f, "bot spearman comes out");
            Assert.AreEqual(s.MaxHealth, s.CurrentHealth);

            // İnsan birimleri rakibin merkezini kullanamaz
            Unit mine = OwnUnits(LocalId, UnitType.Spearman)[0];
            Assert.IsFalse(hc.CanAccept(mine), "enemy Health Center rejects other teams");
        }
    }
}
#endif
