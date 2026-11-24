using System;

namespace RTS.AI
{
    // =========================================================================================
    // Unity → AI Gateway veri sözleşmesi (JSON alan adları ai/mcp_server/session.py ile birebir aynıdır).
    // GÜVENLİK: Bu DTO'da rakibin kaynakları, teknolojisi, sisin altındaki birimleri veya üs konumu için
    // HİÇBİR alan yoktur. Görünür düşmanlar VisibilityService'ten (Kural 9) filtrelenmiş halde gelir.
    // Gateway bilinmeyen alanları reddeder (extra="forbid"), yani buraya gizli alan eklenirse istek başarısız olur.
    // =========================================================================================

    [Serializable]
    public class AiSafeSnapshot
    {
        public string match_id = "offline";
        public string game_mode = "Medieval";      // "Medieval" | "SciFi"
        public string ui_language = "en";          // "en" | "tr"
        public float game_time_seconds;
        public AiMapSize map_size = new AiMapSize();
        public string base_region = "Unknown";
        public AiResources resources = new AiResources();
        public AiPopulation population = new AiPopulation();
        public AiUnitGroup[] own_units = Array.Empty<AiUnitGroup>();
        public AiBuildingGroup[] own_buildings = Array.Empty<AiBuildingGroup>();
        public AiEnemyGroup[] visible_enemies = Array.Empty<AiEnemyGroup>();            // yalnızca şu an GÖRÜNÜR olanlar
        public AiEnemyGroup[] visible_enemy_buildings = Array.Empty<AiEnemyGroup>();    // yalnızca şu an GÖRÜNÜR olanlar
        public AiTechStatus tech = new AiTechStatus();
        public AiRecentEvent[] recent_events = Array.Empty<AiRecentEvent>();
    }

    [Serializable] public class AiMapSize { public int x = 64; public int y = 64; }

    [Serializable] public class AiResources { public int wood; public int food; public int gold; }

    [Serializable] public class AiPopulation { public int current; public int max; public int queued; }

    [Serializable]
    public class AiUnitGroup
    {
        public string type;          // Worker | Spearman | Archer | Cavalry
        public string display_name;  // aktif temadaki ad (ör. Marine)
        public int count;
        public string region = "Unknown";
        public int idle;
        public int wounded;          // canı %30'un altında, henüz iyileşmeye gitmemiş (HealthCenterRules)
        public int healing;          // sağlık merkezinde iyileşen veya merkeze yürüyen
    }

    [Serializable]
    public class AiBuildingGroup
    {
        public string type;
        public string display_name;
        public int count;
        public int under_construction;
        public int queued_units;
        public string region = "Unknown";
        // Bakım (BuildingMaintenanceRules): tamir edilebilir hasarlı (bakım işi yok, yanmıyor), tamir / yıkım süren binalar
        public int damaged;
        public int repairing;
        public int demolishing;
        public int min_hp_pct = 100;                           // tamamlanmış binaların en düşük can yüzdesi
        public AiResources repair_cost = new AiResources();    // en hasarlı tamir edilebilir binanın tamir ücreti (REPAIR bunu seçer)
    }

    [Serializable]
    public class AiEnemyGroup
    {
        public string type;
        public string display_name;
        public int count;
        public string region = "Unknown";
    }

    [Serializable]
    public class AiTechStatus
    {
        public int weapon_level;
        public int armor_level;
        public int wall_level;
        public string researching = string.Empty;
        public float research_progress;
        public string[] researched = Array.Empty<string>();
    }

    [Serializable]
    public class AiRecentEvent
    {
        public string type;          // UNIT_LOST, BUILDING_LOST, UNDER_ATTACK, ENEMY_SPOTTED, ...
        public string detail;
        public string region = "Unknown";
        public float seconds_ago;
    }

    // =========================================================================================
    // AI Gateway → Unity yanıtı
    // =========================================================================================

    [Serializable]
    public class AiAskRequest
    {
        public string question;
        public AiSafeSnapshot snapshot;
    }

    [Serializable]
    public class AiAskResponse
    {
        public string request_id;
        public string answer;
        public string language;
        public string category;          // strategy | knowledge | greeting | off_topic | cheat_attempt | error
        public float confidence;
        public bool limited_confidence;
        public bool has_plan;
        public AiActionPlan plan = new AiActionPlan();
        public string[] action_warnings = Array.Empty<string>();
        public AiRejectedAction[] rejected_actions = Array.Empty<AiRejectedAction>();
        public string[] tools_used = Array.Empty<string>();
        public AiToolLogEntry[] tool_log = Array.Empty<AiToolLogEntry>();
        public string[] sources = Array.Empty<string>();
        public int latency_ms;
        public int llm_calls;
        public string[] security_flags = Array.Empty<string>();
        public string phase;             // advisor katmanının oyun aşaması (strateji cevaplarında)
        public bool fast_route;          // genel soru: router LLM çağrısı atlandı
    }

    /// <summary>POST /v1/advise: anlık öneri (kurallar + Laya kNN belleği, LLM yok). Soru boş olabilir.</summary>
    [Serializable]
    public class AiAdviseRequest
    {
        public string question;
        public AiSafeSnapshot snapshot;
    }

    /// <summary>Üç karar başlığından biri (production / workers / army): seçilen seçenek + oyuncuya gösterilen gerekçe.</summary>
    [Serializable]
    public class AiAdviseHead
    {
        public string action;
        public string reason;
        public float confidence;
        public string source;   // laya_knn | rules (bellekte uygun komşu yoksa kural politikası)
    }

    [Serializable]
    public class AiAdviseResponse
    {
        public string request_id;
        public string answer;
        public string language;
        public string phase;           // EARLY_ECONOMY | UNDER_ATTACK | ARMY_ADVANTAGE | ENEMY_ARMY_DESTROYED | EXPAND ...
        public bool applicable;        // genel "ne yapmalıyım?" sorusu mu (yalnızca o zaman anlık kart gösterilir)
        public AiAdviseHead production = new AiAdviseHead();
        public AiAdviseHead workers = new AiAdviseHead();
        public AiAdviseHead army = new AiAdviseHead();
        public bool has_plan;
        public AiActionPlan plan = new AiActionPlan();
        public string[] action_warnings = Array.Empty<string>();
        public AiRejectedAction[] rejected_actions = Array.Empty<AiRejectedAction>();
        public int memory_size;
        public float laya_ms;
        public float latency_ms;
    }

    /// <summary>ai/agent/schemas/action_plan.schema.json ile aynı yapı.</summary>
    [Serializable]
    public class AiActionPlan
    {
        public string summary = string.Empty;
        public float confidence;
        public AiAction[] actions = Array.Empty<AiAction>();
    }

    [Serializable]
    public class AiAction
    {
        public string action_type;   // TRAIN_UNIT | BUILD | MOVE_GROUP | RESEARCH | ATTACK | GATHER
        public string unit_type;     // TRAIN_UNIT: eğitilecek tür; MOVE_GROUP / ATTACK: hangi birimler (boş = tüm savaşçılar)
        public string building_type;
        public string tech_line;     // weapon | armor | wall (sıradaki kademe)
        public int count;            // TRAIN_UNIT: adet; ATTACK: saldıracak birim sayısı; GATHER: işçi sayısı (1-20)
        public string target_zone;   // MOVE_GROUP / ATTACK: 3x3 bölge adı
        public string target_type;   // ATTACK: görünür düşman birim / bina türü (boş = bölgedeki herhangi bir görünür hedef)
        public string resource_type; // GATHER: Wood | Food | Gold
        public string reason;
    }

    [Serializable] public class AiRejectedAction { public string action_type; public string reason; }

    [Serializable]
    public class AiToolLogEntry
    {
        public string tool;
        public string args;
        public string status;
        public int duration_ms;
        public int result_count;
    }
}
