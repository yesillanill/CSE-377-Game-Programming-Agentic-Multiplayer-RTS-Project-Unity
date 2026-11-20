using System.Collections.Generic;
using RTS.AI;
using RTS.Buildings;
using RTS.Core;
using RTS.Disasters;
using RTS.Fog;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Bot
{
    /// <summary>
    /// Botun "gözü": karar girdilerini YALNIZCA iki kaynaktan üretir:
    ///  1. Botun kendi durumu (Unit/Building.GetXByOwner(botTeam), botun TeamEconomy'si, araştırmaları, tarlaları)
    ///  2. VisibilityService.GetVisibleEnemies(botTeam) / GetVisibleEnemyBuildings(botTeam) — botun KENDİ sis ızgarası.
    /// Felaket olayları yalnızca botun KENDİ takımına aitse kaydedilir (rakibin felaketi bota bilgi sızdırmaz).
    /// İnsan oyuncunun gizli birimleri, kaynakları, araştırmaları veya tüm harita bilgisi buraya hiçbir yoldan girmez.
    /// </summary>
    public class BotWorldScanner
    {
        private readonly int team;
        private readonly List<BotEventDto> events = new List<BotEventDto>();
        private readonly List<float> eventTimes = new List<float>();
        private BotConfig config = new BotConfig();

        /// <summary>Son görülen düşman konumu (dünya); duvar / kule yönü için. Yalnızca botun gördükleri.</summary>
        public Vector2? LastSeenEnemyPosition { get; private set; }
        /// <summary>Son saldırının geldiği konum (botun saldırıya uğrayan biriminin hücresi).</summary>
        public Vector2Int? LastAttackCell { get; private set; }

        public BotWorldScanner(int team) { this.team = team; }

        public int Team => team;
        public BotConfig Config { get => config; set => config = value ?? new BotConfig(); }

        /// <summary>Felaket ve bina kaybı olaylarına abone olur (yalnızca botun takımı kaydedilir).</summary>
        public void Subscribe()
        {
            DisasterManager.DisasterStarted += HandleDisasterStarted;
            DisasterManager.DisasterEnded += HandleDisasterEnded;
            Building.OnBuildingDestroyed += HandleBuildingDestroyed;
        }

        public void Unsubscribe()
        {
            DisasterManager.DisasterStarted -= HandleDisasterStarted;
            DisasterManager.DisasterEnded -= HandleDisasterEnded;
            Building.OnBuildingDestroyed -= HandleBuildingDestroyed;
        }

        private void HandleDisasterStarted(int t, DisasterType type, Vector2Int cell, string detail)
        {
            if (t != team) return; // rakibin felaketi bota bilgi sızdırmaz
            RecordEvent(type == DisasterType.Fire ? "FIRE" : "PLAGUE", cell, detail);
        }

        private void HandleDisasterEnded(int t, DisasterType type, int lost, string detail)
        {
            // Bina kaybı Building.OnBuildingDestroyed ile zaten kaydedilir; burada ek bir şey yapılmaz
        }

        private void HandleBuildingDestroyed(Building b)
        {
            // Botun kendi yıktığı bina kayıp sayılmaz (aksi halde heuristic onu hemen yeniden kurardı)
            if (b == null || b.OwnerId != team || b.Data == null || b.Data.buildingType == BuildingType.Wall || b.IsDemolished) return;
            RecordEvent("BUILDING_LOST", b.GridCell, b.Data.buildingType.ToString());
        }

        /// <summary>Bot olayları (saldırı altında, birim kaybı, yangın, salgın...). En fazla 8 tutulur.</summary>
        public void RecordEvent(string type, Vector2Int cell, string detail = "")
        {
            events.Add(new BotEventDto { type = type, region = AiSnapshotBuilder.RegionOf(cell), detail = detail ?? string.Empty });
            eventTimes.Add(Time.timeSinceLevelLoad);
            if (type == "UNDER_ATTACK") LastAttackCell = cell;
            while (events.Count > 8) { events.RemoveAt(0); eventTimes.RemoveAt(0); }
        }

        /// <summary>En kalabalık görünür düşman türü (eşitlikte alfabetik olarak büyük olan; Python max((n, ad)) ile aynı).</summary>
        public static string Dominant(Dictionary<string, int> counts)
        {
            string best = string.Empty;
            int bestN = -1;
            foreach (KeyValuePair<string, int> kv in counts)
            {
                if (kv.Value > bestN || (kv.Value == bestN && string.CompareOrdinal(kv.Key, best) > 0)) { best = kv.Key; bestN = kv.Value; }
            }
            return best;
        }

        public BotWorldView BuildView()
        {
            BotWorldView w = new BotWorldView { GameTime = Time.timeSinceLevelLoad };
            ResourceManager rm = ResourceManager.Instance;
            if (rm != null)
            {
                TeamEconomy eco = rm.ForTeam(team);
                w.Wood = eco.Wood; w.Food = eco.Food; w.Gold = eco.Gold;
                w.Population = eco.CurrentPopulation; w.PopulationCap = eco.MaxPopulation;
            }
            w.QueuedPopulation = Building.GetQueuedPopulation(team);

            Dictionary<string, (float hp, float dmg, int n)> ownStats = new Dictionary<string, (float, float, int)>();
            foreach (Unit u in Unit.GetUnitsByOwner(team))
            {
                if (u == null || !u.IsAlive || u.Data == null) continue;
                UnitType t = u.Data.unitType;
                if (HealthCenterRules.IsBelowThreshold(u.CurrentHealth, u.MaxHealth) && !UnitHealSeeker.IsUnitBusyHealing(u)) w.WoundedUnits++;
                if (t == UnitType.Worker || u.Data.canGatherAndBuild)
                {
                    w.Workers++;
                    if (u.State == UnitState.Idle && !u.IsHiddenInBuilding) w.IdleWorkers++;
                    continue;
                }
                if (u.State == UnitState.Idle) w.IdleCombatUnits++;
                if (t == UnitType.Spearman) w.Spearmen++;
                else if (t == UnitType.Archer) w.Archers++;
                else if (t == UnitType.Cavalry) w.Cavalry++;
                string key = t.ToString();
                ownStats[key] = (u.MaxHealth, UnitStatScaling.GetBaseDamage(u.Data),
                    (ownStats.TryGetValue(key, out var prev) ? prev.n : 0) + 1);
            }

            float worstRepairRatio = float.MaxValue;
            foreach (Building b in Building.GetBuildingsByOwner(team))
            {
                if (b == null || !b.IsAlive || b.Data == null) continue;
                bool done = b.IsConstructed;
                // Bakım adayları: tamamlanmış, yanmayan, bakım işi olmayan binalar (BuildingMaintenanceRules)
                if (done && !b.IsOnFire && !b.HasMaintenanceJob && b.IsDamaged)
                {
                    long hpPct100 = (long)b.CurrentHealth * 100L;
                    if (hpPct100 < (long)b.MaxHealth * BotPolicy.RepairBelowPercent)
                    {
                        w.DamagedBuildings++;
                        float ratio = b.CurrentHealth / (float)Mathf.Max(1, b.MaxHealth);
                        if (ratio < worstRepairRatio)
                        {
                            worstRepairRatio = ratio;
                            ResourceCost rc = b.RepairCost;
                            w.RepairWood = rc.Wood; w.RepairFood = rc.Food; w.RepairGold = rc.Gold;
                        }
                    }
                    if (hpPct100 < (long)b.MaxHealth * BotPolicy.CriticalBelowPercent &&
                        BuildingMaintenanceRules.CanDemolishType(b.Data.buildingType) && b.TrainingQueue.Count == 0)
                        w.CriticalBuildings++;
                }
                switch (b.Data.buildingType)
                {
                    case BuildingType.TownCenter: if (done) w.TownCenters++; break;
                    case BuildingType.House: w.Houses++; if (!done) w.HousePending = true; break;
                    case BuildingType.Barracks: w.BarracksCount++; if (done) w.BarracksReady = true; else w.BarracksPending = true; break;
                    case BuildingType.Stable: w.StableCount++; if (done) w.StableReady = true; else w.StablePending = true; break;
                    case BuildingType.Blacksmith: if (done) w.Blacksmiths++; else w.BlacksmithPending = true; break;
                    case BuildingType.Mine:
                        w.Mines++;
                        Mine m = b.GetComponent<Mine>();
                        if (m != null && m.HasWorker) w.StaffedMines++;
                        break;
                    case BuildingType.DefenseTower: w.Towers++; break;
                    case BuildingType.Wall: w.Walls++; break;
                    case BuildingType.HealthCenter: w.HealthCenters++; break;
                }
            }
            if (RTS.Farming.FarmManager.Instance != null)
                foreach (KeyValuePair<Vector2Int, RTS.Farming.FarmPlot> kv in RTS.Farming.FarmManager.Instance.Plots)
                    if (kv.Value != null && kv.Value.OwnerId == team) w.Farms++;

            if (RTS.Combat.ResearchManager.Instance != null)
            {
                w.WeaponLevel = RTS.Combat.ResearchManager.Instance.GetUpgradeLevel(team, UpgradeLine.Weapon);
                w.ArmorLevel = RTS.Combat.ResearchManager.Instance.GetUpgradeLevel(team, UpgradeLine.Armor);
            }

            // Görünür düşmanlar: YALNIZCA botun kendi ızgarası
            Dictionary<string, (float hp, float dmg, int n)> enemyStats = new Dictionary<string, (float, float, int)>();
            if (VisibilityService.Instance != null)
            {
                foreach (VisibleEnemySummary e in VisibilityService.Instance.GetVisibleEnemies(team))
                {
                    string k = e.UnitType.ToString();
                    w.VisibleEnemyUnits += e.Count;
                    w.EnemyUnits[k] = (w.EnemyUnits.TryGetValue(k, out int c) ? c : 0) + e.Count;
                    w.ZoneTotals[e.RegionName] = (w.ZoneTotals.TryGetValue(e.RegionName, out int z) ? z : 0) + e.Count;
                }
                Vector2 sum = Vector2.zero;
                int seen = 0;
                foreach (Unit e in VisibilityService.Instance.GetVisibleEnemyUnits(team))
                {
                    if (e == null || e.Data == null) continue;
                    sum += (Vector2)e.transform.position; seen++;
                    string k = e.Data.unitType.ToString();
                    enemyStats[k] = (e.MaxHealth, UnitStatScaling.GetBaseDamage(e.Data), (enemyStats.TryGetValue(k, out var p) ? p.n : 0) + 1);
                }
                foreach (Building b in VisibilityService.Instance.GetVisibleEnemyBuildings(team))
                {
                    if (b == null) continue;
                    string region = AiSnapshotBuilder.RegionOf(b.GridCell);
                    w.ZoneTotals[region] = (w.ZoneTotals.TryGetValue(region, out int z) ? z : 0) + 1;
                    sum += (Vector2)b.transform.position; seen++;
                }
                w.EnemySeen = seen > 0;
                if (seen > 0) LastSeenEnemyPosition = sum / seen;
            }
            List<KeyValuePair<string, int>> zones = new List<KeyValuePair<string, int>>(w.ZoneTotals);
            zones.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            for (int i = 0; i < zones.Count && i < 6; i++) w.VisibleEnemyZones.Add(zones[i].Key);
            w.DominantVisibleEnemyType = Dominant(w.EnemyUnits);

            // Güç: gerçek UnitData can / hasar değerleriyle (formül BotPolicy.UnitPower ile aynı)
            w.OwnPower = Power(ownStats, w.EnemyUnits, w.WeaponLevel, w.ArmorLevel);
            Dictionary<string, int> ownCounts = BotPolicy.OwnArmy(w);
            Dictionary<string, (float, float, int)> enemyArmy = new Dictionary<string, (float, float, int)>();
            foreach (var kv in enemyStats) if (kv.Key != "Worker") enemyArmy[kv.Key] = kv.Value;
            w.EnemyPower = enemyArmy.Count > 0 ? Power(enemyArmy, ownCounts, 0, 0) : 0f; // düşman teknolojisi bilinmez → 0

            // Son olaylar (son 90 sn içindeki saldırılar, yangın / salgın, kayıplar)
            float now = Time.timeSinceLevelLoad;
            for (int i = 0; i < events.Count; i++)
            {
                float ago = now - eventTimes[i];
                if (ago > 120f) continue;
                switch (events[i].type)
                {
                    case "UNDER_ATTACK": if (ago <= 90f) w.RecentAttacks++; break;
                    case "FIRE": w.Fires++; break;
                    case "PLAGUE": w.Plagues++; break;
                    case "UNIT_LOST": w.UnitsLost++; break;
                    case "BUILDING_LOST": if (!string.IsNullOrEmpty(events[i].detail)) w.LostBuildings.Add(events[i].detail); break;
                }
            }

            ComputeAllowed(w);
            return w;
        }

        private static float Power(Dictionary<string, (float hp, float dmg, int n)> army, Dictionary<string, int> opponents, int weapon, int armor)
        {
            float p = 0f;
            foreach (var kv in army)
                if (kv.Key != "Worker") p += BotPolicy.UnitPower(kv.Key, kv.Value.n, opponents, weapon, armor, kv.Value.hp, kv.Value.dmg);
            return p;
        }

        /// <summary>Sert kısıtlar: GameActionValidator'ın şu an kabul edeceği birim / bina seçenekleri (botun PlayerState'i ile).</summary>
        private void ComputeAllowed(BotWorldView w)
        {
            ResourceManager rm = ResourceManager.Instance;
            if (rm == null) return;
            PlayerState state = rm.BuildPlayerState(team, w.QueuedPopulation);
            w.AllowedUnits = new List<string>();
            foreach (var (id, type) in new[] { ("worker", UnitType.Worker), ("spearman", UnitType.Spearman), ("archer", UnitType.Archer), ("cavalry", UnitType.Cavalry) })
                if (GameActionValidator.ValidateTrainUnit(state, type, 1).Ok) w.AllowedUnits.Add(id);
            w.AllowedBuild = new List<string> { "none" };
            if (RTS.Farming.FarmManager.Instance != null && state.Wood >= RTS.Farming.FarmManager.PlotWoodCost) w.AllowedBuild.Add("farm");
            foreach (var (id, type) in new[] { ("house", BuildingType.House), ("mine", BuildingType.Mine), ("barracks", BuildingType.Barracks),
                         ("stable", BuildingType.Stable), ("tower", BuildingType.DefenseTower), ("wall", BuildingType.Wall),
                         ("health_center", BuildingType.HealthCenter) })
                if (GameActionValidator.ValidateBuildCost(state, type).Ok) w.AllowedBuild.Add(id);

            // Bakım: tamir ücreti ödenebiliyorsa / yıkılabilir kritik bina varsa (işçi kontrolü kural katmanında)
            w.AllowedMaintenance = new List<string> { "none" };
            if (w.DamagedBuildings > 0 && state.Wood >= w.RepairWood && state.Food >= w.RepairFood && state.Gold >= w.RepairGold)
                w.AllowedMaintenance.Add("repair");
            if (w.CriticalBuildings > 0) w.AllowedMaintenance.Add("demolish");
        }

        /// <summary>/bot/decide istek gövdesi (kısa ve güvenli; bkz. ai/decision/bot_decider.py).</summary>
        public BotDecideRequestDto BuildRequest(BotWorldView w)
        {
            BotDecideRequestDto r = new BotDecideRequestDto
            {
                match_id = "vsai_" + AiSnapshotBuilder.CurrentMatchId(),
                game_mode = GameModeController.CurrentModeType == GameMode.SciFi ? "SciFi" : "Medieval",
                game_time_seconds = Mathf.Max(0f, w.GameTime),
                resources = new BotResourcesDto { wood = w.Wood, food = w.Food, gold = w.Gold },
                population = new BotPopulationDto { current = w.Population, max = w.PopulationCap },
                combat_units = w.CombatUnits,
                idle_workers = w.IdleWorkers,
                wounded_units = w.WoundedUnits,
                damaged_buildings = w.DamagedBuildings,
                critical_buildings = w.CriticalBuildings,
                repair_cost = new BotResourcesDto { wood = w.RepairWood, food = w.RepairFood, gold = w.RepairGold },
                weapon_level = Mathf.Clamp(w.WeaponLevel, 0, 3),
                armor_level = Mathf.Clamp(w.ArmorLevel, 0, 4),
                own_power = Mathf.Max(-1f, w.OwnPower),
                enemy_power = w.EnemyPower > 0f ? w.EnemyPower : -1f,
                own_units = new[]
                {
                    new BotUnitCountDto { type = "Worker", count = w.Workers },
                    new BotUnitCountDto { type = "Spearman", count = w.Spearmen },
                    new BotUnitCountDto { type = "Archer", count = w.Archers },
                    new BotUnitCountDto { type = "Cavalry", count = w.Cavalry },
                },
                allowed_units = w.AllowedUnits != null ? w.AllowedUnits.ToArray() : new[] { "worker", "spearman", "archer", "cavalry" },
                allowed_build = w.AllowedBuild != null ? w.AllowedBuild.ToArray() : BotPolicy.Builds,
                allowed_maintenance = w.AllowedMaintenance != null ? w.AllowedMaintenance.ToArray() : new[] { "none" },
            };
            if (r.match_id.Length > 64) r.match_id = r.match_id.Substring(0, 64);

            List<BotBuildingCountDto> bl = new List<BotBuildingCountDto>();
            void Add(string type, int count, int pending) { if (count > 0) bl.Add(new BotBuildingCountDto { type = type, count = count, under_construction = pending }); }
            Add("TownCenter", w.TownCenters, 0);
            Add("House", w.Houses, w.HousePending ? 1 : 0);
            Add("Barracks", w.BarracksCount, w.BarracksPending ? 1 : 0);
            Add("Stable", w.StableCount, w.StablePending ? 1 : 0);
            Add("Blacksmith", w.Blacksmiths + (w.BlacksmithPending ? 1 : 0), w.BlacksmithPending ? 1 : 0);
            Add("Mine", w.Mines, 0);
            Add("DefenseTower", w.Towers, 0);
            Add("Wall", w.Walls, 0);
            Add("Farm", w.Farms, 0);
            Add("HealthCenter", w.HealthCenters, 0);
            r.own_buildings = bl.ToArray();

            if (RTS.Combat.ResearchManager.Instance != null)
            {
                List<string> techs = new List<string>();
                foreach (TechType t in RTS.Combat.ResearchManager.Instance.GetResearchedTechs(team))
                    if (techs.Count < 16) techs.Add(t.ToString());
                r.researched = techs.ToArray();
            }

            List<BotVisibleEnemyDto> enemies = new List<BotVisibleEnemyDto>();
            if (VisibilityService.Instance != null)
            {
                foreach (VisibleEnemySummary e in VisibilityService.Instance.GetVisibleEnemies(team))
                    if (enemies.Count < 24) enemies.Add(new BotVisibleEnemyDto { type = e.UnitType.ToString(), count = e.Count, region = e.RegionName });
                Dictionary<string, BotVisibleEnemyDto> bGroups = new Dictionary<string, BotVisibleEnemyDto>();
                foreach (Building b in VisibilityService.Instance.GetVisibleEnemyBuildings(team))
                {
                    if (b.Data == null) continue;
                    string key = b.Data.buildingType + "|" + AiSnapshotBuilder.RegionOf(b.GridCell);
                    if (bGroups.TryGetValue(key, out BotVisibleEnemyDto g)) g.count++;
                    else bGroups[key] = new BotVisibleEnemyDto { type = b.Data.buildingType.ToString(), count = 1, region = AiSnapshotBuilder.RegionOf(b.GridCell) };
                }
                foreach (BotVisibleEnemyDto g in bGroups.Values) if (enemies.Count < 32) enemies.Add(g);
            }
            r.visible_enemies = enemies.ToArray();

            List<BotEventDto> ev = new List<BotEventDto>();
            float now = Time.timeSinceLevelLoad;
            for (int i = events.Count - 1; i >= 0 && ev.Count < 8; i--)
            {
                float ago = now - eventTimes[i];
                if (ago > 120f) continue;
                ev.Add(new BotEventDto { type = events[i].type, region = events[i].region, seconds_ago = Mathf.Max(0f, ago), detail = events[i].detail ?? string.Empty });
            }
            r.recent_events = ev.ToArray();
            return r;
        }
    }
}
