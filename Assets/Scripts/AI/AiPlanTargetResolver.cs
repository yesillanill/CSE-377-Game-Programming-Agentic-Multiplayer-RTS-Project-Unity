using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RTS.Buildings;
using RTS.Core;
using RTS.Fog;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// "Planı Uygula" sırasında kalan TEK gerçek belirsiz küçük seçim: hedef türü (target_type) boş bir ATTACK maddesinde,
    /// bölgede birden fazla GÖRÜNÜR düşman grubu varsa hangisinin hedefleneceği.
    ///
    /// Akış (uygulama hiçbir zaman ağ beklemez):
    ///  1. Plan kartı gösterilince <see cref="Prefetch"/> bu maddeler için POST /plan/resolve (Laya choice) gönderir
    ///     (zaman aşımı <see cref="TimeoutSeconds"/>). Seçenekler yalnızca yerel oyuncunun ŞU AN gördüğü gruplardır.
    ///  2. Cevap gelirse ipucu maddeye iliştirilir (<see cref="GetHint"/>). Gelmezse / gateway kapalıysa ipucu yoktur.
    ///  3. Uygula'da <see cref="AiPlanExecutor"/> ipucunu (hâlâ görünürse) kullanır; yoksa deterministik varsayılan:
    ///     bölge merkezine en yakın görünür hedef. Llama'ya uygulama sırasında hiç çağrı yapılmaz.
    /// </summary>
    public static class AiPlanTargetResolver
    {
        public const float TimeoutSeconds = 0.8f;

        private static readonly ConditionalWeakTable<AiAction, string> Hints = new ConditionalWeakTable<AiAction, string>();

        [Serializable] private class OptionDto { public string id; public int count; }
        [Serializable] private class RequestDto
        {
            public string kind = "attack_target";
            public string zone;
            public string attacker_type = "";
            public int attacker_count = 1;
            public OptionDto[] options;
        }
        [Serializable] private class ResponseDto { public bool ok; public float laya_ms; public string choice; public float p; }

        public static string GetHint(AiAction a)
        {
            return a != null && Hints.TryGetValue(a, out string v) ? v : null;
        }

        /// <summary>Test / deterministik varsayılan: bölgedeki görünür düşman grupları (tür → adet), yerel oyuncunun görüşüyle.</summary>
        public static Dictionary<string, int> VisibleGroupsInZone(string zone)
        {
            Dictionary<string, int> groups = new Dictionary<string, int>();
            VisibilityService vis = VisibilityService.Instance;
            if (vis == null || string.IsNullOrEmpty(zone)) return groups;
            int localId = ResourceManager.LocalPlayerActorNumber;
            foreach (Unit u in vis.GetVisibleEnemyUnits(localId))
            {
                if (u == null || u.Data == null || AiSnapshotBuilder.RegionOf(u.GridCell) != zone) continue;
                string k = u.Data.unitType.ToString();
                groups[k] = (groups.TryGetValue(k, out int c) ? c : 0) + 1;
            }
            foreach (Building b in vis.GetVisibleEnemyBuildings(localId))
            {
                if (b == null || b.Data == null || AiSnapshotBuilder.RegionOf(b.GridCell) != zone) continue;
                string k = b.Data.buildingType.ToString();
                groups[k] = (groups.TryGetValue(k, out int c) ? c : 0) + 1;
            }
            return groups;
        }

        /// <summary>Plan kartı gösterilirken çağrılır; gerekli olan maddeler için arka planda Laya'ya sorar.</summary>
        public static void Prefetch(IList<AiAction> actions)
        {
            AiGatewayClient client = AiGatewayClient.Instance;
            if (actions == null || client == null) return;
            if (AiServiceLauncher.Instance != null && !AiServiceLauncher.Instance.LayaUsable) return;

            foreach (AiAction a in actions)
            {
                if (a == null || a.action_type != "ATTACK" || !string.IsNullOrEmpty(a.target_type)) continue;
                Dictionary<string, int> groups = VisibleGroupsInZone(a.target_zone);
                if (groups.Count < 2) continue; // tek grup varsa belirsizlik yok → deterministik

                List<OptionDto> opts = new List<OptionDto>();
                foreach (KeyValuePair<string, int> kv in groups) if (opts.Count < 6) opts.Add(new OptionDto { id = kv.Key, count = kv.Value });
                RequestDto req = new RequestDto
                {
                    zone = a.target_zone,
                    attacker_type = AiPlanSchema.IsCombatUnit(AiPlanSchema.ToUnitType(a.unit_type)) ? a.unit_type : "",
                    attacker_count = Mathf.Clamp(a.count, 1, 20),
                    options = opts.ToArray()
                };
                AiAction captured = a;
                HashSet<string> allowed = new HashSet<string>(groups.Keys);
                client.PostShort("/plan/resolve", JsonUtility.ToJson(req), TimeoutSeconds, json =>
                {
                    ResponseDto r = null;
                    try { r = JsonUtility.FromJson<ResponseDto>(json); } catch (Exception) { /* yok say */ }
                    if (r != null && r.ok && allowed.Contains(r.choice))
                    {
                        Hints.Remove(captured);
                        Hints.Add(captured, r.choice);
                        Debug.Log($"[AI Plan] /plan/resolve: {captured.target_zone} → {r.choice} (p={r.p:0.00}, laya {r.laya_ms:0.0} ms)");
                    }
                }, (code, err) => Debug.Log($"[AI Plan] /plan/resolve kullanılamadı ({(code > 0 ? "HTTP " + code : err)}); deterministik hedef seçimi kullanılacak."));
            }
        }
    }
}
