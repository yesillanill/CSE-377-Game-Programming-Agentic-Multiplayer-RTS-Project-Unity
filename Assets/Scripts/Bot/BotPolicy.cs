using System;
using System.Collections.Generic;

namespace RTS.Bot
{
    /// <summary>Bot kararlarının yapılandırması (BotController Inspector'ından ayarlanır).</summary>
    [Serializable]
    public class BotConfig
    {
        /// <summary>final = w × Laya + (1 − w) × heuristic. Laya kullanılamıyorsa w = 0.</summary>
        public float BlendWeight = 0.4f;
        /// <summary>Saldırı ancak kendi gücü / görünür düşman gücü ≥ AttackRatio iken.</summary>
        public float AttackRatio = 1.3f;
        /// <summary>Saldırı için asgari ordu büyüklüğü.</summary>
        public int MinArmy = 4;
        /// <summary>Toplam kule üst sınırı.</summary>
        public int MaxTowers = 3;
        /// <summary>Kule + duvara ayrılabilecek kaynak oranı üst sınırı (toplam harcamaya göre).</summary>
        public float MaxDefenseShare = 0.25f;
        /// <summary>Duvar için asgari ekonomi (işçi sayısı).</summary>
        public int WallMinWorkers = 12;
        /// <summary>Bir duvar hattındaki en fazla segment.</summary>
        public int MaxWallSegments = 10;
    }

    /// <summary>
    /// Botun saf (Unity'siz, NUnit ile test edilen) karar kuralları. Python'daki ai/decision/bot_heuristic.py'nin
    /// birebir aynasıdır (aynı formüller, aynı sabitler; parite: ai/decision/heuristic_parity.json):
    ///  - Güç karşılaştırması: Σ(can × hasar × counter çarpanı (görünür düşman kompozisyonuna göre) × teknoloji bonusu).
    ///  - Sert kısıtlar: validator'ın reddedeceği / karşılanamayan seçenekler aday listesinden çıkarılır (Laya'ya sorulmaz).
    ///  - Utility (heuristic) dağılımı her soru için; nihai karar = w × Laya + (1 − w) × heuristic.
    ///  - Güvenlik filtresi: güç koşulu sağlanmadan saldırı yok; düşman gücü bilinmiyorsa önce keşif.
    /// </summary>
    public static class BotPolicy
    {
        public static readonly string[] Strategies = { "economy", "defend", "attack", "tech" };
        public static readonly string[] Units = { "worker", "spearman", "archer", "cavalry" };
        public static readonly string[] Threats = { "low", "medium", "high" };
        public static readonly string[] Builds = { "none", "house", "farm", "mine", "barracks", "stable", "tower", "wall", "health_center" };
        public static readonly string[] Focus = { "food", "wood", "gold" };
        public static readonly string[] Maintenance = { "none", "repair", "demolish" };

        /// <summary>Bot için "hasarlı" bina eşiği (%60; Python REPAIR_BELOW_PCT).</summary>
        public const int RepairBelowPercent = 60;
        /// <summary>Yıkılabilecek "kritik" bina eşiği (%25; Python CRITICAL_BELOW_PCT). Yangın canı bunun altına indiremez.</summary>
        public const int CriticalBelowPercent = 25;

        // Medieval temel değerler (rag/knowledge/units.json ile aynı). Oyunda BotWorldScanner gerçek UnitData değerleriyle
        // OwnPower / EnemyPower'ı hesaplayıp view'a yazar; bu tablo yalnızca değer verilmemişse (testler, parite) kullanılır.
        private static readonly Dictionary<string, (float hp, float dmg)> UnitStats = new Dictionary<string, (float, float)>
        {
            { "Worker", (40f, 3f) }, { "Spearman", (80f, 8f) }, { "Archer", (50f, 9f) }, { "Cavalry", (100f, 12f) },
        };
        private static readonly Dictionary<string, string> Counters = new Dictionary<string, string>
        {
            { "Spearman", "Cavalry" }, { "Archer", "Spearman" }, { "Cavalry", "Archer" },
        };
        private static readonly string[] Combat = { "Spearman", "Archer", "Cavalry" };
        private static readonly float[] WeaponMult = { 1.0f, 1.15f, 1.30f, 1.50f };
        private static readonly float[] ArmorRed = { 0f, 0.10f, 0.20f, 0.30f, 0.40f };

        private static readonly Dictionary<string, (int w, int f, int g)> Costs = new Dictionary<string, (int, int, int)>
        {
            { "worker", (0, 50, 0) }, { "spearman", (0, 60, 20) }, { "archer", (30, 40, 0) }, { "cavalry", (0, 80, 40) },
            { "house", (30, 0, 0) }, { "farm", (10, 0, 0) }, { "mine", (0, 0, 75) }, { "barracks", (100, 0, 0) },
            { "stable", (120, 0, 20) }, { "tower", (0, 0, 100) }, { "wall", (60, 0, 0) }, { "health_center", (100, 0, 50) },
        };

        /// <summary>
        /// /bot/decide istek gövdesinden görünüm (Python bot_heuristic.facts() aynası; parite testleri ve değerlendirme için).
        /// Boş allowed_* dizileri "kısıt yok" sayılır (Python'daki None).
        /// </summary>
        public static BotWorldView ViewFromRequest(BotDecideRequestDto r)
        {
            BotWorldView v = new BotWorldView
            {
                GameTime = r.game_time_seconds, Wood = r.resources.wood, Food = r.resources.food, Gold = r.resources.gold,
                Population = r.population.current, PopulationCap = r.population.max, IdleWorkers = r.idle_workers,
                WoundedUnits = r.wounded_units,
                DamagedBuildings = r.damaged_buildings, CriticalBuildings = r.critical_buildings,
                RepairWood = r.repair_cost != null ? r.repair_cost.wood : 0,
                RepairFood = r.repair_cost != null ? r.repair_cost.food : 0,
                RepairGold = r.repair_cost != null ? r.repair_cost.gold : 0,
                WeaponLevel = r.weapon_level, ArmorLevel = r.armor_level, OwnPower = r.own_power, EnemyPower = r.enemy_power,
            };
            foreach (BotUnitCountDto u in r.own_units ?? Array.Empty<BotUnitCountDto>())
            {
                if (u.type == "Worker") v.Workers += u.count;
                else if (u.type == "Spearman") v.Spearmen += u.count;
                else if (u.type == "Archer") v.Archers += u.count;
                else if (u.type == "Cavalry") v.Cavalry += u.count;
            }
            foreach (BotBuildingCountDto b in r.own_buildings ?? Array.Empty<BotBuildingCountDto>())
            {
                bool ready = b.count - b.under_construction > 0;
                switch (b.type)
                {
                    case "TownCenter": v.TownCenters += b.count; break;
                    case "House": v.Houses += b.count; break;
                    case "Barracks": v.BarracksCount += b.count; v.BarracksReady |= ready; break;
                    case "Stable": v.StableCount += b.count; v.StableReady |= ready; break;
                    case "Blacksmith": v.Blacksmiths += b.count; break;
                    case "Mine": v.Mines += b.count; break;
                    case "Farm": v.Farms += b.count; break;
                    case "DefenseTower": v.Towers += b.count; break;
                    case "Wall": v.Walls += b.count; break;
                    case "HealthCenter": v.HealthCenters += b.count; break;
                }
            }
            foreach (BotVisibleEnemyDto e in r.visible_enemies ?? Array.Empty<BotVisibleEnemyDto>())
            {
                v.EnemySeen = true;
                if (e.region != "Unknown") v.ZoneTotals[e.region] = (v.ZoneTotals.TryGetValue(e.region, out int z) ? z : 0) + e.count;
                if (!UnitStats.ContainsKey(e.type)) continue;
                v.EnemyUnits[e.type] = (v.EnemyUnits.TryGetValue(e.type, out int c) ? c : 0) + e.count;
                v.VisibleEnemyUnits += e.count;
            }
            List<KeyValuePair<string, int>> zones = new List<KeyValuePair<string, int>>(v.ZoneTotals);
            zones.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            for (int i = 0; i < zones.Count && i < 6; i++) v.VisibleEnemyZones.Add(zones[i].Key);
            v.DominantVisibleEnemyType = RTS.Bot.BotWorldScanner.Dominant(v.EnemyUnits);
            foreach (BotEventDto ev in r.recent_events ?? Array.Empty<BotEventDto>())
            {
                switch (ev.type)
                {
                    case "UNDER_ATTACK": if (ev.seconds_ago <= 90f) v.RecentAttacks++; break;
                    case "FIRE": v.Fires++; break;
                    case "PLAGUE": v.Plagues++; break;
                    case "UNIT_LOST": v.UnitsLost++; break;
                    case "BUILDING_LOST": if (!string.IsNullOrEmpty(ev.detail)) v.LostBuildings.Add(ev.detail); break;
                }
            }
            if (r.allowed_units != null && r.allowed_units.Length > 0) v.AllowedUnits = new List<string>(r.allowed_units);
            if (r.allowed_build != null && r.allowed_build.Length > 0) v.AllowedBuild = new List<string>(r.allowed_build);
            if (r.allowed_maintenance != null && r.allowed_maintenance.Length > 0) v.AllowedMaintenance = new List<string>(r.allowed_maintenance);
            return v;
        }

        // ============================================================================================= güç
        /// <summary>count × can × hasar × counter çarpanı (karşı kompozisyona göre) × teknoloji bonusu.</summary>
        public static float UnitPower(string unit, int count, IDictionary<string, int> opponents, int weapon = 0, int armor = 0,
            float? hpOverride = null, float? dmgOverride = null)
        {
            if (count <= 0 || !UnitStats.TryGetValue(unit, out var st)) return 0f;
            float hp = hpOverride ?? st.hp, dmg = dmgOverride ?? st.dmg;
            int total = 0;
            foreach (int n in opponents.Values) total += n;
            float mult;
            if (total > 0)
            {
                mult = 0f;
                foreach (KeyValuePair<string, int> e in opponents)
                {
                    float m = Counters.TryGetValue(unit, out string beats) && beats == e.Key ? 2f
                        : (Counters.TryGetValue(e.Key, out string eb) && eb == unit ? 0.5f : 1f);
                    mult += m * e.Value / total;
                }
            }
            else mult = 1f;
            float tech = WeaponMult[Math.Min(Math.Max(weapon, 0), 3)] / Math.Max(0.4f, 1f - ArmorRed[Math.Min(Math.Max(armor, 0), 4)]);
            return count * hp * dmg * mult * tech;
        }

        public static float ArmyPower(IDictionary<string, int> army, IDictionary<string, int> opponents, int weapon = 0, int armor = 0)
        {
            float p = 0f;
            foreach (KeyValuePair<string, int> kv in army)
                if (Array.IndexOf(Combat, kv.Key) >= 0) p += UnitPower(kv.Key, kv.Value, opponents, weapon, armor);
            return p;
        }

        public static Dictionary<string, int> OwnArmy(BotWorldView v) => new Dictionary<string, int>
            { { "Spearman", v.Spearmen }, { "Archer", v.Archers }, { "Cavalry", v.Cavalry } };

        /// <summary>Kendi / görünür düşman gücü; görünür düşman ordusu yoksa null (düşman gücü bilinmiyor).</summary>
        public static float? PowerRatio(BotWorldView v)
        {
            Dictionary<string, int> own = OwnArmy(v);
            float ownPower = v.OwnPower >= 0 ? v.OwnPower : ArmyPower(own, v.EnemyUnits, v.WeaponLevel, v.ArmorLevel);
            Dictionary<string, int> enemyArmy = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in v.EnemyUnits)
                if (Array.IndexOf(Combat, kv.Key) >= 0) enemyArmy[kv.Key] = kv.Value;
            float enemyPower = v.EnemyPower >= 0 ? v.EnemyPower : ArmyPower(enemyArmy, own);
            if (enemyPower <= 0f) return null;
            return ownPower / enemyPower;
        }

        // ============================================================================================= sert kısıtlar
        private static bool Affordable(BotWorldView v, string option)
        {
            var c = Costs[option];
            return v.Wood >= c.w && v.Food >= c.f && v.Gold >= c.g;
        }

        public static List<string> CandidateUnits(BotWorldView v)
        {
            List<string> outList = new List<string>();
            if (v.PopulationCap - v.Population <= 0) return outList;
            foreach (string u in Units)
            {
                bool needs = u == "worker" ? v.TownCenters > 0 : u == "cavalry" ? v.StableReady : v.BarracksReady;
                if (needs && Affordable(v, u)) outList.Add(u);
            }
            if (v.AllowedUnits != null) outList.RemoveAll(u => !v.AllowedUnits.Contains(u));
            return outList;
        }

        public static List<string> CandidateBuilds(BotWorldView v, BotConfig cfg)
        {
            List<string> outList = new List<string> { "none" };
            foreach (string b in Builds)
            {
                if (b == "none") continue;
                bool rule;
                switch (b)
                {
                    case "mine": rule = v.Mines < 3; break;
                    case "barracks": rule = v.BarracksCount == 0; break;
                    case "stable": rule = v.BarracksReady && v.StableCount == 0; break;
                    case "tower": rule = v.Towers < cfg.MaxTowers; break;
                    case "wall": rule = v.Walls == 0 && v.Workers >= 10; break;
                    case "health_center": rule = v.HealthCenters == 0 && v.BarracksReady; break;
                    default: rule = true; break;
                }
                if (rule && Affordable(v, b)) outList.Add(b);
            }
            if (v.AllowedBuild != null) outList.RemoveAll(b => b != "none" && !v.AllowedBuild.Contains(b));
            return outList;
        }

        /// <summary>
        /// Bakım adayları: repair = hasarlı bina var ve tamir ücreti karşılanıyor; demolish = kritik (Town Center olmayan)
        /// bina var. "none" her zaman (Python candidate_maintenance ile aynı).
        /// </summary>
        public static List<string> CandidateMaintenance(BotWorldView v)
        {
            List<string> outList = new List<string> { "none" };
            if (v.DamagedBuildings > 0 && v.Wood >= v.RepairWood && v.Food >= v.RepairFood && v.Gold >= v.RepairGold)
                outList.Add("repair");
            if (v.CriticalBuildings > 0) outList.Add("demolish");
            if (v.AllowedMaintenance != null) outList.RemoveAll(m => m != "none" && !v.AllowedMaintenance.Contains(m));
            return outList;
        }

        // ============================================================================================= utility
        private static Dictionary<string, float> Normalize(Dictionary<string, float> scores)
        {
            float total = 0f;
            foreach (float s in scores.Values) total += Math.Max(0f, s);
            Dictionary<string, float> outD = new Dictionary<string, float>();
            foreach (KeyValuePair<string, float> kv in scores)
                outD[kv.Key] = total <= 0f ? 1f / scores.Count : Math.Max(0f, kv.Value) / total;
            return outD;
        }

        public static string ThreatLabel(BotWorldView v, float? ratio)
        {
            if (v.RecentAttacks >= 2 || (ratio.HasValue && ratio.Value < 0.8f)) return "high";
            if (v.VisibleEnemyUnits > 0 || v.RecentAttacks >= 1) return "medium";
            return "low";
        }

        public static string CounterOf(string enemyUnitType)
        {
            switch (enemyUnitType)
            {
                case "Cavalry": return "spearman";
                case "Archer": return "cavalry";
                case "Spearman": return "archer";
                default: return string.Empty;
            }
        }

        /// <summary>Her soru için heuristic utility dağılımı (Python bot_heuristic.heuristic ile aynı).</summary>
        public static Dictionary<string, Dictionary<string, float>> Heuristic(BotWorldView v, BotConfig cfg)
        {
            cfg = cfg ?? new BotConfig();
            float? ratio = PowerRatio(v);
            string threat = ThreatLabel(v, ratio);
            int armyN = v.CombatUnits;
            bool armyOk = armyN >= cfg.MinArmy;
            bool attackOk = armyOk && ratio.HasValue && ratio.Value >= cfg.AttackRatio;
            var outD = new Dictionary<string, Dictionary<string, float>>();

            // strategy
            var s = new Dictionary<string, float> { { "economy", 1.0f }, { "defend", 0.3f }, { "attack", 0.05f }, { "tech", 0.1f } };
            if (v.Workers < 10) s["economy"] += 2.0f;
            if (threat == "high") s["defend"] += 2.5f;
            else if (threat == "medium") s["defend"] += 1.0f;
            if (attackOk) s["attack"] += 3.0f;
            else if (!ratio.HasValue && armyN >= cfg.MinArmy + 2) s["attack"] += 1.2f; // güç bilinmiyor: temkinli, önce keşif
            if (v.Blacksmiths > 0 && v.Workers >= 10 && v.Gold >= 100 && threat == "low") s["tech"] += 1.5f;
            outD["strategy"] = Normalize(s);

            // next_unit (yalnızca uygun adaylar)
            List<string> units = CandidateUnits(v);
            if (units.Count > 0)
            {
                var u = new Dictionary<string, float>();
                foreach (string k in units) u[k] = 0.2f;
                if (u.ContainsKey("worker"))
                    u["worker"] += v.Workers < 8 ? 3.0f : (v.Workers < 14 && threat == "low" ? 1.0f : 0f);
                string counter = CounterOf(v.DominantVisibleEnemyType);
                if (counter.Length > 0 && u.ContainsKey(counter))
                    u[counter] += v.Workers >= 6 || threat != "low" ? 3.0f : 1.0f;
                if (counter.Length == 0)
                {
                    if (u.ContainsKey("spearman") && v.Spearmen <= v.Archers) u["spearman"] += 1.0f;
                    else if (u.ContainsKey("archer")) u["archer"] += 1.0f;
                }
                if (v.Plagues > 0 || v.UnitsLost >= 2)
                {
                    List<string> keys = new List<string>(u.Keys);
                    foreach (string k in keys) u[k] += 0.3f; // kayıpları telafi et
                }
                outD["next_unit"] = Normalize(u);
            }

            // threat_level
            var t = new Dictionary<string, float>();
            foreach (string k in Threats) t[k] = k == threat ? 0.7f : 0.15f;
            outD["threat_level"] = t;

            // attack_now
            float pAttack = attackOk ? 0.85f : 0.1f;
            outD["attack_now"] = new Dictionary<string, float> { { "yes", pAttack }, { "no", 1f - pAttack } };

            // target_zone (en kalabalık görünür bölge önce)
            if (v.VisibleEnemyZones.Count > 0)
            {
                var z = new Dictionary<string, float>();
                foreach (string zone in v.VisibleEnemyZones)
                    z[zone] = (v.ZoneTotals.TryGetValue(zone, out int n) ? n : 0) + 0.5f;
                outD["target_zone"] = Normalize(z);
            }

            // build_next (yalnızca uygun adaylar)
            List<string> builds = CandidateBuilds(v, cfg);
            var b = new Dictionary<string, float>();
            foreach (string k in builds) b[k] = 0f;
            b["none"] = 0.6f;
            int freePop = v.PopulationCap - v.Population;
            if (b.ContainsKey("house") && freePop <= 3) b["house"] += 3.0f;
            if (b.ContainsKey("farm") && (v.Food < 150 || v.Fires > 0) && v.Farms < 8) b["farm"] += 2.6f;
            if (b.ContainsKey("mine") && v.Gold < 100 && v.Workers >= 6) b["mine"] += 2.3f;
            if (b.ContainsKey("barracks") && v.Workers >= 6) b["barracks"] += 2.7f;
            if (b.ContainsKey("stable") && v.Workers >= 12) b["stable"] += 1.4f;
            if (b.ContainsKey("tower") && (v.RecentAttacks >= 2 || threat == "high")) b["tower"] += 3.2f;
            if (b.ContainsKey("wall") && (v.RecentAttacks >= 1 || v.EnemySeen) && v.Workers >= 12) b["wall"] += 1.3f;
            // Sağlık merkezi: ordu varken yaralılar / kayıplar / saldırı varsa (yaralı birimler orada kendiliğinden iyileşir)
            if (b.ContainsKey("health_center") && v.CombatUnits >= 4 && (v.WoundedUnits >= 2 || v.RecentAttacks >= 1 || v.UnitsLost >= 1))
                b["health_center"] += 2.2f;
            foreach (string lost in v.LostBuildings) // yangın / saldırı ile kaybedileni yeniden kur
            {
                string key = lost == "House" ? "house" : lost == "Barracks" ? "barracks" : lost == "Stable" ? "stable"
                    : lost == "Mine" ? "mine" : lost == "DefenseTower" ? "tower" : lost == "HealthCenter" ? "health_center" : null;
                if (key != null && b.ContainsKey(key)) b[key] += 3.5f;
            }
            outD["build_next"] = Normalize(b);

            // economy_focus
            var e = new Dictionary<string, float>
            {
                { "food", 1.0f / (1f + v.Food / 100f) }, { "wood", 1.0f / (1f + v.Wood / 100f) }, { "gold", 0.6f / (1f + v.Gold / 100f) },
            };
            if (v.Plagues > 0 || v.UnitsLost >= 2) e["food"] += 0.6f;
            outD["economy_focus"] = Normalize(e);

            // maintenance: baskı yokken hasarlı binayı tamir et; ağır saldırıda zaten kaybedilecek kritik binayı %50 iade için yık
            var m = new Dictionary<string, float>();
            foreach (string k in CandidateMaintenance(v)) m[k] = 0f;
            m["none"] = 0.6f;
            if (m.ContainsKey("repair")) m["repair"] += threat != "high" ? 2.0f : 0.8f;
            if (m.ContainsKey("demolish") && threat == "high" && v.RecentAttacks >= 1) m["demolish"] += 2.8f;
            outD["maintenance"] = Normalize(m);
            return outD;
        }

        /// <summary>En yüksek olasılık; eşitlikte sözlükteki ilk seçenek (Python ile aynı, deterministik).</summary>
        public static string Argmax(Dictionary<string, float> dist)
        {
            string best = string.Empty;
            float bestP = -1f;
            foreach (KeyValuePair<string, float> kv in dist)
            {
                if (kv.Value > bestP + 1e-6f) { best = kv.Key; bestP = kv.Value; }
            }
            return best;
        }

        /// <summary>final = w × Laya + (1 − w) × heuristic (heuristic'in uygun seçenekleri üzerinde); Laya yoksa w = 0.</summary>
        public static Dictionary<string, float> Blend(Dictionary<string, float> laya, Dictionary<string, float> heur, float w)
        {
            if (laya == null || laya.Count == 0 || w <= 0f) return new Dictionary<string, float>(heur);
            float lsum = 0f;
            foreach (string k in heur.Keys) lsum += Math.Max(0f, laya.TryGetValue(k, out float p) ? p : 0f);
            Dictionary<string, float> outD = new Dictionary<string, float>();
            foreach (KeyValuePair<string, float> kv in heur)
            {
                float l = lsum > 0f ? Math.Max(0f, laya.TryGetValue(kv.Key, out float p) ? p : 0f) / lsum : 1f / heur.Count;
                outD[kv.Key] = w * l + (1f - w) * kv.Value;
            }
            return outD;
        }

        /// <summary>Gateway yanıtındaki Laya olasılıkları (soru → etiket → p). Yanıt yoksa boş.</summary>
        public static Dictionary<string, Dictionary<string, float>> LayaOptions(BotDecideResponseDto resp)
        {
            var outD = new Dictionary<string, Dictionary<string, float>>();
            if (resp == null || resp.decisions == null) return outD;
            foreach (BotAnswerDto a in resp.decisions)
            {
                if (a == null || string.IsNullOrEmpty(a.id) || a.options == null) continue;
                var d = new Dictionary<string, float>();
                foreach (BotOptionDto o in a.options) if (o != null && !string.IsNullOrEmpty(o.label)) d[o.label] = o.p;
                outD[a.id] = d;
            }
            return outD;
        }

        /// <summary>
        /// Nihai karar: her soru için heuristic ile Laya harmanı (Laya yoksa w = 0 → yalnızca heuristic), ardından güvenlik filtresi.
        /// Laya'nın hiç sormadığı / önermediği seçenekler aday değildir; target_zone yalnızca görünür bölgelerden olabilir.
        /// </summary>
        public static BotDecision Decide(BotWorldView v, BotConfig cfg, Dictionary<string, Dictionary<string, float>> laya, float w)
        {
            cfg = cfg ?? new BotConfig();
            var heur = Heuristic(v, cfg);
            bool layaUsed = laya != null && laya.Count > 0 && w > 0f;
            BotDecision d = new BotDecision { Source = layaUsed ? "laya" : "rules" };
            string Pick(string qid, string fallback)
            {
                if (!heur.TryGetValue(qid, out var h) || h.Count == 0) return fallback;
                Dictionary<string, float> l = null;
                if (layaUsed) laya.TryGetValue(qid, out l);
                var final = Blend(l, h, l != null ? w : 0f);
                string choice = Argmax(final);
                d.Confidence[qid] = final[choice];
                return choice;
            }
            d.Strategy = Pick("strategy", "economy");
            d.NextUnit = Pick("next_unit", "worker");
            d.ThreatLevel = Pick("threat_level", "low");
            d.BuildNext = Pick("build_next", "none");
            d.EconomyFocus = Pick("economy_focus", "food");
            d.TargetZone = Pick("target_zone", string.Empty);
            d.Maintenance = Pick("maintenance", "none");
            if (heur.TryGetValue("attack_now", out var ah))
            {
                Dictionary<string, float> al = null;
                if (layaUsed) laya.TryGetValue("attack_now", out al);
                d.AttackNowP = Blend(al, ah, al != null ? w : 0f)["yes"];
            }
            return Filter(d, v, cfg);
        }

        /// <summary>
        /// Güvenlik filtresi (sabit "ordu 6" eşiği yerine güç karşılaştırması):
        ///  - Saldırı ancak ordu ≥ MinArmy VE kendi gücü / görünür düşman gücü ≥ AttackRatio iken.
        ///  - Düşman gücü bilinmiyorsa (görünür ordu yok) ve ordu yeterliyse strateji "attack" kalır ama kural katmanı
        ///    yalnızca KEŞİF yapar (hızlı birim gönderir); ana ordu düşman görülmeden saldırmaz.
        ///  - target_zone yalnızca görünür bölgelerden.
        /// </summary>
        public static BotDecision Filter(BotDecision input, BotWorldView v, BotConfig cfg = null)
        {
            cfg = cfg ?? new BotConfig();
            BotDecision d = input.Clone();
            float? ratio = PowerRatio(v);
            bool armyOk = v.CombatUnits >= cfg.MinArmy;
            bool powerOk = ratio.HasValue && ratio.Value >= cfg.AttackRatio;
            if (d.Strategy == "attack")
            {
                if (!armyOk) d.Strategy = v.VisibleEnemyUnits > 0 ? "defend" : "economy";
                else if (ratio.HasValue && !powerOk) d.Strategy = "defend";
            }
            if (!v.VisibleEnemyZones.Contains(d.TargetZone)) d.TargetZone = v.VisibleEnemyZones.Count > 0 ? v.VisibleEnemyZones[0] : string.Empty;
            if (!powerOk || !armyOk) d.AttackNowP = Math.Min(d.AttackNowP, 0.49f);
            return d;
        }

        /// <summary>Bu tick'te saldırı mı keşif mi? (Kural katmanı kullanır; NUnit ile test edilir.)</summary>
        public static bool ShouldAttack(BotWorldView v, BotConfig cfg)
        {
            float? ratio = PowerRatio(v);
            return v.CombatUnits >= cfg.MinArmy && ratio.HasValue && ratio.Value >= cfg.AttackRatio;
        }

        public static bool ShouldScout(BotWorldView v, BotConfig cfg) => v.VisibleEnemyUnits == 0 && v.CombatUnits >= 1;

        /// <summary>Laya kararı tazeyse harman, değilse (gateway kapalı / zaman aşımı) yalnızca heuristic.</summary>
        public static BotDecision ChooseActiveDecision(Dictionary<string, Dictionary<string, float>> lastLaya, float lastLayaTime,
            float now, float maxAge, BotWorldView view, BotConfig cfg)
        {
            bool fresh = lastLaya != null && lastLaya.Count > 0 && now - lastLayaTime <= maxAge;
            return Decide(view, cfg, fresh ? lastLaya : null, fresh ? (cfg ?? new BotConfig()).BlendWeight : 0f);
        }
    }
}
