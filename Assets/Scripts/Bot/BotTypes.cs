using System;
using System.Collections.Generic;

namespace RTS.Bot
{
    // ============================================================================================================
    // POST /bot/decide sözleşmesi (ai/decision/bot_decider.py ile birebir; JsonUtility uyumlu: sözlük yok, diziler var).
    // İstekte YALNIZCA botun kendi durumu ve botun ŞU AN gördüğü düşmanlar bulunur; gizli bilgi alanı yoktur.
    // ============================================================================================================

    [Serializable] public class BotResourcesDto { public int wood; public int food; public int gold; }
    [Serializable] public class BotPopulationDto { public int current; public int max; }
    [Serializable] public class BotUnitCountDto { public string type; public int count; }
    [Serializable] public class BotBuildingCountDto { public string type; public int count; public int under_construction; }
    [Serializable] public class BotVisibleEnemyDto { public string type; public int count; public string region; }
    [Serializable] public class BotEventDto { public string type; public string region; public float seconds_ago; public string detail = ""; }

    [Serializable]
    public class BotDecideRequestDto
    {
        public string match_id = "vsai";
        public string game_mode = "Medieval";
        public float game_time_seconds;
        public BotResourcesDto resources = new BotResourcesDto();
        public BotPopulationDto population = new BotPopulationDto();
        public int combat_units;
        public int idle_workers;
        /// <summary>Canı sağlık merkezi eşiğinin (%30) altında olan ve henüz iyileşmeyen kendi birimleri.</summary>
        public int wounded_units;
        /// <summary>Bakım: tamamlanmış, yanmayan, bakım işi olmayan ve canı %60'ın altındaki kendi binaları.</summary>
        public int damaged_buildings;
        /// <summary>Bakım: canı %25'in altında, eğitim kuyruğu boş, Town Center olmayan (yıkılabilir) kendi binaları.</summary>
        public int critical_buildings;
        /// <summary>En hasarlı tamir adayının tamir ücreti.</summary>
        public BotResourcesDto repair_cost = new BotResourcesDto();
        public int weapon_level;
        public int armor_level;
        public float own_power = -1f;
        public float enemy_power = -1f;
        public BotUnitCountDto[] own_units = Array.Empty<BotUnitCountDto>();
        public BotBuildingCountDto[] own_buildings = Array.Empty<BotBuildingCountDto>();
        public string[] researched = Array.Empty<string>();
        public BotVisibleEnemyDto[] visible_enemies = Array.Empty<BotVisibleEnemyDto>();
        public BotEventDto[] recent_events = Array.Empty<BotEventDto>();
        /// <summary>Sert kısıtlar: GameActionValidator'ın şu an kabul edeceği seçenekler (diğerleri Laya'ya hiç sorulmaz).</summary>
        public string[] allowed_units = Array.Empty<string>();
        public string[] allowed_build = Array.Empty<string>();
        public string[] allowed_maintenance = Array.Empty<string>();
    }

    [Serializable] public class BotOptionDto { public string label; public float p; }

    [Serializable]
    public class BotAnswerDto
    {
        public string id;
        public string type;
        public string choice;
        public float p;
        public BotOptionDto[] options = Array.Empty<BotOptionDto>();
    }

    [Serializable]
    public class BotDecideResponseDto
    {
        public bool ok;
        public float laya_ms;
        public string model;
        public string device;
        public BotAnswerDto[] decisions = Array.Empty<BotAnswerDto>();   // Laya'nın ham olasılıkları (yalnızca sorulan sorular)
        public BotAnswerDto[] blended = Array.Empty<BotAnswerDto>();     // gateway'in Python heuristiğiyle harmanı (log/karşılaştırma)
        public string[] target_zones = Array.Empty<string>();
        public bool rag_used;
        public string[] rag_source_ids = Array.Empty<string>();
        public float rag_latency_ms;
        public float total_ms;
    }

    /// <summary>Botun güncel stratejik kararı (Laya + heuristic harmanı veya yalnızca heuristic).</summary>
    public class BotDecision
    {
        public string Strategy = "economy";      // economy | defend | attack | tech
        public string NextUnit = "worker";       // worker | spearman | archer | cavalry (Sci-Fi'da aynı id'ler)
        public string ThreatLevel = "low";       // low | medium | high
        public float AttackNowP = 0f;            // harmanlanmış attack_now olasılığı
        public string TargetZone = string.Empty; // yalnızca botun görünür düşman gördüğü bölgelerden biri
        public string BuildNext = "none";        // none | house | farm | mine | barracks | stable | tower | wall | health_center
        public string EconomyFocus = "food";     // food | wood | gold
        public string Maintenance = "none";      // none | repair | demolish (BuildingMaintenanceRules)
        public string Source = "rules";          // laya (harman) | rules (yalnızca heuristic)
        public float LayaMs;
        public bool RagUsed;
        public string[] RagSourceIds = Array.Empty<string>();
        public float RagLatencyMs;
        public readonly Dictionary<string, float> Confidence = new Dictionary<string, float>();

        public BotDecision Clone()
        {
            BotDecision d = new BotDecision
            {
                Strategy = Strategy, NextUnit = NextUnit, ThreatLevel = ThreatLevel, AttackNowP = AttackNowP,
                TargetZone = TargetZone, BuildNext = BuildNext, EconomyFocus = EconomyFocus, Maintenance = Maintenance,
                Source = Source, LayaMs = LayaMs,
                RagUsed = RagUsed, RagSourceIds = RagSourceIds, RagLatencyMs = RagLatencyMs
            };
            foreach (KeyValuePair<string, float> kv in Confidence) d.Confidence[kv.Key] = kv.Value;
            return d;
        }
    }

    /// <summary>
    /// Botun KENDİ ve GÖRÜNÜR bilgilerinin özeti (saf veri). Alanlar Python'daki bot_heuristic.facts() ile birebir aynıdır
    /// (heuristic paritesi: ai/decision/heuristic_parity.json).
    /// </summary>
    public class BotWorldView
    {
        public float GameTime;
        public int Wood, Food, Gold;
        public int Population, PopulationCap, QueuedPopulation;
        public int Workers, IdleWorkers;
        public int Spearmen, Archers, Cavalry;
        public int CombatUnits => Spearmen + Archers + Cavalry;
        public int IdleCombatUnits;
        public int TownCenters, Houses, BarracksCount, StableCount, Blacksmiths, Mines, StaffedMines, Farms, Towers, Walls, HealthCenters;
        /// <summary>Canı sağlık merkezi eşiğinin (%30) altında olan, merkezde / yolda olmayan kendi birimleri.</summary>
        public int WoundedUnits;
        public bool BarracksReady, StableReady;
        public bool HasTownCenter => TownCenters > 0;
        public bool HasBarracks => BarracksReady;
        public bool HasStable => StableReady;
        public bool HasBlacksmith => Blacksmiths > 0;
        public bool BarracksPending, StablePending, HousePending, BlacksmithPending;
        public int WeaponLevel, ArmorLevel;

        /// <summary>Bakım adayları (Python facts(): damaged_buildings / critical_buildings / repair_cost).</summary>
        public int DamagedBuildings, CriticalBuildings;
        public int RepairWood, RepairFood, RepairGold;

        /// <summary>Görünür düşman BİRİMLERİ (tür → adet); bina sayılmaz.</summary>
        public readonly Dictionary<string, int> EnemyUnits = new Dictionary<string, int>();
        public int VisibleEnemyUnits;
        public bool EnemySeen;                    // görünür düşman birimi veya binası var mı
        public string DominantVisibleEnemyType = string.Empty;
        public readonly List<string> VisibleEnemyZones = new List<string>();
        public readonly Dictionary<string, int> ZoneTotals = new Dictionary<string, int>();

        // Son olaylar (yalnızca botun kendi takımı)
        public int RecentAttacks;                 // UNDER_ATTACK (son 90 sn)
        public int Fires, Plagues, UnitsLost;
        public readonly List<string> LostBuildings = new List<string>();

        /// <summary>Güç (can × hasar × counter × teknoloji); -1 = hesaplanmadı (BotPolicy varsayılan tabloyla hesaplar).</summary>
        public float OwnPower = -1f, EnemyPower = -1f;

        /// <summary>Validator'ın şu an kabul edeceği seçenekler (null = kısıt yok; BotPolicy kendi kontrolünü de yapar).</summary>
        public List<string> AllowedUnits;
        public List<string> AllowedBuild;
        public List<string> AllowedMaintenance;
    }
}
