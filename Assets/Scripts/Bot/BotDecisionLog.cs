using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RTS.Bot
{
    /// <summary>
    /// VsAI bot kararlarının JSONL günlüğü: Application.persistentDataPath/Logs/bot_decisions_yyyyMMdd.jsonl
    /// Her satır bir karar döngüsü: zaman, gecikme (ms), sorulan sorular, seçilen cevap + olasılık, (filtre sonrası)
    /// uygulanan karar, bu döngüde uygulanan komutlar ve GameActionValidator retleri. Gizli oyuncu verisi yazılmaz
    /// (istek zaten yalnızca botun kendi + görünür bilgisini içerir).
    /// </summary>
    public static class BotDecisionLog
    {
        [Serializable] public class AnswerRecord { public string id; public string choice; public float p; }

        [Serializable]
        public class Record
        {
            public string timestamp;
            public float game_time;
            public string source;          // laya | rules (basit mod)
            public int latency_ms;         // toplam karar gecikmesi: Unity → gateway → Unity (-1: istek yok)
            public float laya_ms;          // gateway'in ölçtüğü Laya ileri geçiş süresi
            public float gateway_total_ms; // gateway içi toplam (RAG + Laya + harman)
            public float blend_weight;     // w (0 = yalnızca heuristic)
            public bool rag_used;
            public string[] rag_source_ids = Array.Empty<string>();
            public float rag_latency_ms;
            public string error;           // timeout | unreachable | http_503 ... (yoksa boş)
            public string[] questions = Array.Empty<string>();
            public AnswerRecord[] answers = Array.Empty<AnswerRecord>();
            public string strategy, next_unit, threat_level, target_zone, build_next, economy_focus, maintenance;
            public float attack_now_p;
            public string[] commands = Array.Empty<string>();
            public string[] validator_rejections = Array.Empty<string>();
        }

        private static readonly object FileLock = new object();
        public static bool Enabled = true;

        public static string LogDirectory => Path.Combine(Application.persistentDataPath, "Logs");

        public static void Write(Record r)
        {
            if (!Enabled || r == null) return;
            try
            {
                string dir = LogDirectory;
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, $"bot_decisions_{DateTime.Now:yyyyMMdd}.jsonl");
                string line = JsonUtility.ToJson(r);
                lock (FileLock) File.AppendAllText(path, line + "\n");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BotDecisionLog] yazılamadı: " + e.Message);
            }
        }

        public static AnswerRecord[] FromResponse(BotDecideResponseDto resp)
        {
            if (resp == null || resp.decisions == null) return Array.Empty<AnswerRecord>();
            List<AnswerRecord> list = new List<AnswerRecord>();
            foreach (BotAnswerDto a in resp.decisions)
                if (a != null) list.Add(new AnswerRecord { id = a.id, choice = a.choice, p = a.p });
            return list.ToArray();
        }
    }
}
