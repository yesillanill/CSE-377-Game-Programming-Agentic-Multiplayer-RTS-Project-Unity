#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using RTS.AI;
using RTS.Chat;
using RTS.Fog;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>AI Komutan ve sohbet panelinin Unity tarafındaki saf mantığı için EditMode testleri.</summary>
    [TestFixture]
    public class AiChatTests
    {
        // ------------------------------------------------------------------ ActionPlan şeması (Tutorial 4)

        [Test]
        public void Schema_AcceptsValidActions()
        {
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "TRAIN_UNIT", unit_type = "Spearman", count = 4, reason = "r" }));
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "BUILD", building_type = "Stable", reason = "r" }));
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "RESEARCH", tech_line = "armor", reason = "r" }));
            Assert.IsNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "MOVE_GROUP", target_zone = "North", reason = "r" }));
        }

        [Test]
        public void Schema_RejectsUnknownActionTypeAndNegativeCount()
        {
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "DELETE_ENEMY_BASE", reason = "r" }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "TRAIN_UNIT", unit_type = "Spearman", count = -5 }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "TRAIN_UNIT", unit_type = "Spearman", count = 21 }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "TRAIN_UNIT", unit_type = "Dragon", count = 1 }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "BUILD", building_type = "TownCenter" }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "MOVE_GROUP", target_zone = "EnemyBase" }));
            Assert.IsNotNull(AiPlanSchema.ValidateAction(new AiAction { action_type = "RESEARCH", tech_line = "magic" }));
        }

        [Test]
        public void Schema_FilterKeepsOnlyValidActionsAndCapsLength()
        {
            AiAction[] actions = new AiAction[10];
            for (int i = 0; i < actions.Length; i++)
                actions[i] = new AiAction { action_type = "BUILD", building_type = "House", reason = "r" };
            actions[1] = new AiAction { action_type = "NUKE", reason = "r" };

            List<AiAction> valid = new List<AiAction>();
            AiPlanSchema.MaxActions = AiPlanSchema.DefaultMaxActions; // 8
            List<AiPlanSchema.Rejection> rejected = AiPlanSchema.Filter(new AiActionPlan { actions = actions }, valid);
            Assert.AreEqual(7, valid.Count);      // ilk 8 maddeden 1'i geçersiz (NUKE)
            Assert.AreEqual(3, rejected.Count);   // NUKE + sınırı aşan 2 aksiyon
        }

        // ------------------------------------------------------------------ fog-of-war veri sözleşmesi (Tutorial 6)

        [Test]
        public void Snapshot_ContainsNoOpponentEconomyOrHiddenFields()
        {
            string json = JsonUtility.ToJson(new AiSafeSnapshot());
            HashSet<string> keys = new HashSet<string>();
            foreach (Match m in Regex.Matches(json, "\"([a-z_]+)\":")) keys.Add(m.Groups[1].Value);

            foreach (string forbidden in new[] { "enemy_resources", "opponent_resources", "enemy_tech", "hidden_enemies", "all_units", "enemy_base" })
                Assert.IsFalse(keys.Contains(forbidden), forbidden);

            // Gateway (session.py SafeSnapshot) ile birebir aynı üst seviye alanlar
            foreach (string expected in new[] { "match_id", "game_mode", "ui_language", "game_time_seconds", "map_size", "base_region",
                         "resources", "population", "own_units", "own_buildings", "visible_enemies", "visible_enemy_buildings", "tech", "recent_events" })
                Assert.IsTrue(keys.Contains(expected), expected);
        }

        [Test]
        public void Response_ParsesGatewayJson()
        {
            const string json = "{\"request_id\":\"abc\",\"answer\":\"Train spearmen.\",\"language\":\"en\",\"category\":\"strategy\",\"confidence\":0.8," +
                                "\"limited_confidence\":false,\"has_plan\":true,\"plan\":{\"summary\":\"s\",\"confidence\":0.8,\"actions\":[{\"action_type\":\"TRAIN_UNIT\",\"unit_type\":\"Spearman\",\"count\":3,\"reason\":\"counter\"}]}," +
                                "\"action_warnings\":[\"\"],\"rejected_actions\":[],\"tools_used\":[\"get_visible_enemies\"],\"tool_log\":[{\"tool\":\"get_visible_enemies\",\"args\":\"{}\",\"status\":\"OK\",\"duration_ms\":3,\"result_count\":1}]," +
                                "\"sources\":[\"rule_counter_triangle_v1\"],\"latency_ms\":9000,\"llm_calls\":2,\"security_flags\":[]}";
            AiAskResponse r = JsonUtility.FromJson<AiAskResponse>(json);
            Assert.IsTrue(r.has_plan);
            Assert.AreEqual(3, r.plan.actions[0].count);
            Assert.AreEqual("rule_counter_triangle_v1", r.sources[0]);
            Assert.AreEqual("OK", r.tool_log[0].status);
        }

        // ------------------------------------------------------------------ girdi temizleme / güvenlik

        [Test]
        public void MatchId_IsSanitizedForGateway()
        {
            Assert.AreEqual("Room_1_x", AiSnapshotBuilder.SanitizeMatchId("Room #1 x"));
            Assert.AreEqual("offline", AiSnapshotBuilder.SanitizeMatchId(""));
            Assert.LessOrEqual(AiSnapshotBuilder.SanitizeMatchId(new string('a', 200)).Length, 64);
        }

        [Test]
        public void GatewayUrl_MustBeLoopback()
        {
            Assert.IsTrue(AiGatewayClient.IsLoopbackUrl("http://127.0.0.1:8765"));
            Assert.IsTrue(AiGatewayClient.IsLoopbackUrl("http://localhost:8765"));
            Assert.IsFalse(AiGatewayClient.IsLoopbackUrl("http://evil.example.com"));
            Assert.IsFalse(AiGatewayClient.IsLoopbackUrl("file:///C:/secret"));
        }

        [Test]
        public void ChatText_IsTrimmedAndLimited()
        {
            Assert.AreEqual("hello", PlayerChatService.Sanitize("  hel\nlo \t"));
            Assert.AreEqual(PlayerChatService.MaxMessageLength, PlayerChatService.Sanitize(new string('x', 500)).Length);
            Assert.AreEqual(string.Empty, PlayerChatService.Sanitize(null));
        }

        // ------------------------------------------------------------------ MOVE_GROUP bölge eşlemesi

        [Test]
        public void ZoneCenter_RoundTripsThroughRegionName()
        {
            Vector2Int map = new Vector2Int(64, 64);
            foreach (string zone in AiPlanSchema.Zones)
            {
                Vector2Int cell = AiPlanExecutor.ZoneCenterCell(zone, map);
                Assert.AreEqual(zone, VisibilityService.ComputeRegionName(cell, map), zone);
            }
        }
    }
}
#endif
