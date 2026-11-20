using System;
using System.IO;
using RTS.Core;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// AI plan kararlarını Application.persistentDataPath/ai_plan_decisions.jsonl dosyasına satır satır yazar
    /// (her satır bir <see cref="AiPlanDecisionRecord"/>). Invalid-action rate = toplam validator_rejected_count /
    /// toplam selected_count olarak bu dosyadan hesaplanabilir. Kayıt ayrıca <see cref="Recorded"/> olayıyla
    /// AI Gateway'in denetim günlüğüne (ai/logs/plan_decisions_*.jsonl) iletilir.
    /// </summary>
    public static class AiPlanDecisionLog
    {
        public const string FileName = "ai_plan_decisions.jsonl";

        public static event Action<AiPlanDecisionRecord> Recorded;

        public static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        public static void Write(AiPlanDecisionRecord record)
        {
            if (record == null) return;
            try
            {
                File.AppendAllText(FilePath, JsonUtility.ToJson(record) + "\n");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AiPlanDecisionLog] Kayıt yazılamadı: " + e.Message);
            }
            Recorded?.Invoke(record);
        }
    }

    /// <summary>
    /// Gerçek oyun katmanı: durum ResourceManager'dan (GameCommands'ın kullandığı aynı PlayerState), uygulama
    /// AiPlanExecutor → GameCommands → GameActionValidator → Photon yolundan yapılır.
    /// </summary>
    public sealed class GameCommandsAiGateway : IAiActionGateway, IAiMaintenanceGateway, IAiPlanWaitGateway
    {
        public AiMaintenanceTarget FindMaintenanceTarget(BuildingMaintenanceJob job, BuildingType type)
        {
            RTS.Buildings.Building b = AiPlanExecutor.FindMaintenanceTarget(job, type, out string reason, out RTS.Buildings.Building candidate);
            // İşçi bulunamasa da seçilecek binanın tamir ücreti verilir: plan doğrulaması ücreti işçiden ÖNCE kontrol eder
            RTS.Buildings.Building priced = b ?? candidate;
            ResourceCost cost = job == BuildingMaintenanceJob.Repair && priced != null ? priced.RepairCost : default;
            return b != null
                ? new AiMaintenanceTarget { Found = true, RepairCost = cost }
                : new AiMaintenanceTarget { Found = false, Reason = reason, RepairCost = cost };
        }

        public bool HasBuildingUnderConstruction(BuildingType type) => AiPlanExecutor.HasBuildingUnderConstruction(type);

        public int CountAllCombatUnits(UnitType filter) => AiPlanExecutor.CombatUnits(filter, includeBusyAttacking: true).Count;

        public int CountWorkersFreeSoon() => AiPlanExecutor.CountWorkersFreeSoon();

        public PlayerState CurrentState()
        {
            int localId = RTS.Resources.ResourceManager.LocalPlayerActorNumber;
            int queuedPop = RTS.Buildings.Building.GetQueuedPopulation(localId);
            return RTS.Resources.ResourceManager.Instance != null
                ? RTS.Resources.ResourceManager.Instance.BuildLocalPlayerState(queuedPop)
                : PlayerState.CreateWithDefaultCatalog(localId);
        }

        public bool IsResearching => RTS.Combat.ResearchManager.Instance != null && RTS.Combat.ResearchManager.Instance.IsResearching;

        public ValidationResult Execute(AiAction action)
        {
            AiPlanExecutor.ActionResult r = AiPlanExecutor.ExecuteOne(action);
            return r.Ok ? new ValidationResult { Ok = true, Reason = r.Message } : ValidationResult.Fail(r.Message);
        }

        public int CountCombatUnits(UnitType filter) => AiPlanExecutor.CombatUnits(filter).Count;

        public bool TryFindVisibleTarget(string zone, string targetType, out AiTargetInfo target)
        {
            ISelectable s = AiPlanExecutor.FindVisibleTarget(zone, targetType);
            target = s != null ? new AiTargetInfo { OwnerId = s.OwnerId, Cell = s.GridCell, Alive = s.IsAlive } : default;
            return s != null;
        }

        public int CountIdleWorkers() => AiPlanExecutor.IdleWorkers().Count;

        public bool HasExploredResource(ResourceType type) => AiPlanExecutor.FindExploredNode(type, Vector2.zero) != null;
    }
}
