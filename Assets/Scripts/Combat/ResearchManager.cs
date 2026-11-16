using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using RTS.Resources;
using UnityEngine;

namespace RTS.Combat
{
    /// <summary>
    /// Oyuncuların teknoloji araştırmalarını (silah ve zırh yükseltme kademeleri)
    /// ve araştırma zamanlayıcısını yöneten sınıf (FAZ 5).
    /// Kademe isimleri, maliyetleri ve etkileri <see cref="UpgradeCatalog"/> içindedir.
    ///
    /// Araştırma yereldir: saldıran birimin sahibi kendi silah kademesini hasara uygular,
    /// hasar alan birimin sahibi kendi zırh kademesini gelen hasara uygular (Kural 4 RPC akışı).
    /// </summary>
    public class ResearchManager : MonoBehaviour
    {
        public static ResearchManager Instance { get; private set; }

        private readonly Dictionary<int, HashSet<TechType>> researchedByPlayer = new Dictionary<int, HashSet<TechType>>();

        private bool isResearching = false;
        private TechType activeTech = TechType.None;
        private float researchTimer = 0f;
        private float researchDuration = 20f;

        // Araştırmayı yürüten bina ve iptalde iade edilecek maliyet
        private RTS.Buildings.Building researchBuilding;
        private bool hasResearchBuilding = false;
        private int refundWood;
        private int refundFood;
        private int refundGold;

        /// <summary>
        /// Yerel oyuncu dışındaki takımların (VsAI botu) süren araştırmaları. Yerel araştırma yukarıdaki alanlarda
        /// eskisi gibi tutulur (HUD ilerleme çubuğu yalnızca onu gösterir).
        /// </summary>
        private sealed class TeamResearch
        {
            public TechType Tech;
            public float Timer;
            public RTS.Buildings.Building Building;
            public int RefundWood, RefundFood, RefundGold;
        }

        private readonly Dictionary<int, TeamResearch> otherTeamResearch = new Dictionary<int, TeamResearch>();

        /// <summary>
        /// Araştırmayı yürüten bina yıkıldığı için araştırma iptal edildiğinde tetiklenir.
        /// </summary>
        public event Action<TechType> OnResearchCancelled;

        /// <summary>
        /// Bir teknoloji tamamlandığında tetiklenir: (playerId, techType).
        /// </summary>
        public event Action<int, TechType> OnTechResearched;

        /// <summary>
        /// Araştırma ilerlemesi değiştiğinde veya başladığında tetiklenir.
        /// </summary>
        public event Action<TechType, float> OnResearchProgressChanged;

        public bool IsResearching => isResearching;
        public TechType ActiveTech => activeTech;
        public float ResearchProgressNormalized =>
            isResearching && researchDuration > 0.01f
                ? Mathf.Clamp01(1f - (researchTimer / researchDuration))
                : 0f;

        private void Awake()
        {
            Instance = this;
        }

        private void Update()
        {
            TickOtherTeams(Time.deltaTime);

            if (!isResearching)
                return;

            // Araştırmayı yürüten bina yıkıldıysa araştırma iptal edilir ve kaynaklar iade edilir
            if (hasResearchBuilding && (researchBuilding == null || !researchBuilding.IsAlive))
            {
                CancelActiveResearch(refund: true);
                return;
            }

            researchTimer -= Time.deltaTime;
            OnResearchProgressChanged?.Invoke(activeTech, ResearchProgressNormalized);

            if (researchTimer <= 0f)
            {
                TechType completed = activeTech;
                ClearActiveResearchState();

                int localPlayerId = ResourceManager.LocalPlayerActorNumber;
                UnlockTech(localPlayerId, completed);
            }
        }

        /// <summary>
        /// Araştırmayı başlatır. <paramref name="researcherBuilding"/> verilirse araştırma o binaya bağlanır:
        /// bina tamamlanmadan yıkılırsa araştırma iptal edilir ve verilen maliyet iade edilir.
        /// </summary>
        public bool StartResearch(TechType techType, RTS.Buildings.Building researcherBuilding = null,
            int spentWood = 0, int spentFood = 0, int spentGold = 0)
        {
            int localPlayerId = ResourceManager.LocalPlayerActorNumber;
            if (isResearching || HasTech(localPlayerId, techType))
                return false;

            researchDuration = GetResearchDuration(techType);
            researchTimer = researchDuration;
            activeTech = techType;
            isResearching = true;

            researchBuilding = researcherBuilding;
            hasResearchBuilding = researcherBuilding != null;
            refundWood = spentWood;
            refundFood = spentFood;
            refundGold = spentGold;

            OnResearchProgressChanged?.Invoke(activeTech, 0f);
            return true;
        }

        /// <summary>Takımın sürmekte olan bir araştırması var mı? (Yerel oyuncu: eski IsResearching.)</summary>
        public bool IsResearchingFor(int team)
        {
            if (team == ResourceManager.LocalPlayerActorNumber) return isResearching;
            return otherTeamResearch.ContainsKey(team);
        }

        /// <summary>
        /// Takım adına araştırma başlatır. Yerel oyuncu için eski <see cref="StartResearch"/> çağrılır;
        /// diğer takımlar (VsAI botu) için ayrı bir sayaç tutulur, bitince UnlockTech(team, ...) çağrılır.
        /// </summary>
        public bool StartResearchForTeam(int team, TechType techType, RTS.Buildings.Building researcherBuilding,
            int spentWood, int spentFood, int spentGold)
        {
            if (team == ResourceManager.LocalPlayerActorNumber)
                return StartResearch(techType, researcherBuilding, spentWood, spentFood, spentGold);
            if (otherTeamResearch.ContainsKey(team) || HasTech(team, techType))
                return false;
            otherTeamResearch[team] = new TeamResearch
            {
                Tech = techType, Timer = GetResearchDuration(techType), Building = researcherBuilding,
                RefundWood = spentWood, RefundFood = spentFood, RefundGold = spentGold
            };
            return true;
        }

        private void TickOtherTeams(float dt)
        {
            if (otherTeamResearch.Count == 0) return;
            List<int> teams = new List<int>(otherTeamResearch.Keys);
            foreach (int team in teams)
            {
                TeamResearch r = otherTeamResearch[team];
                if (r.Building == null || !r.Building.IsAlive)
                {
                    // Bina yıkıldı: araştırma iptal, harcanan kaynak o takıma iade
                    if (ResourceManager.Instance != null)
                        ResourceManager.Instance.ForTeam(team).Add(r.RefundWood, r.RefundFood, r.RefundGold);
                    otherTeamResearch.Remove(team);
                    continue;
                }
                r.Timer -= dt;
                if (r.Timer <= 0f)
                {
                    otherTeamResearch.Remove(team);
                    UnlockTech(team, r.Tech);
                }
            }
        }

        /// <summary>Süren araştırmayı iptal eder; istenirse harcanan kaynakları iade eder.</summary>
        public void CancelActiveResearch(bool refund)
        {
            if (!isResearching) return;

            TechType cancelled = activeTech;
            if (refund && ResourceManager.Instance != null)
            {
                ResourceManager.Instance.Add(refundWood, refundFood, refundGold);
            }

            ClearActiveResearchState();
            OnResearchCancelled?.Invoke(cancelled);
        }

        private void ClearActiveResearchState()
        {
            isResearching = false;
            activeTech = TechType.None;
            researchTimer = 0f;
            researchBuilding = null;
            hasResearchBuilding = false;
            refundWood = refundFood = refundGold = 0;
        }

        private static float GetResearchDuration(TechType techType)
        {
            if (UpgradeCatalog.IsUpgradeTech(techType))
            {
                return Mathf.Max(1f, UpgradeCatalog.GetResearchTime(techType));
            }

            TechData data = ResourceManager.Instance != null ? ResourceManager.Instance.GetTechData(techType) : null;
            return data != null ? Mathf.Max(1f, data.researchTime) : 20f;
        }

        public void UnlockTech(int playerId, TechType techType)
        {
            if (!researchedByPlayer.TryGetValue(playerId, out HashSet<TechType> set))
            {
                set = new HashSet<TechType>();
                researchedByPlayer[playerId] = set;
            }

            if (set.Add(techType))
            {
                Debug.Log($"[ResearchManager] Oyuncu {playerId} için {techType} araştırması tamamlandı!");
                RTS.Stats.PlayerStatsTracker.NotifyTechResearched(playerId);
                OnTechResearched?.Invoke(playerId, techType);
            }
        }

        public bool HasTech(int playerId, TechType techType)
        {
            return researchedByPlayer.TryGetValue(playerId, out HashSet<TechType> set) && set.Contains(techType);
        }

        public IReadOnlyCollection<TechType> GetResearchedTechs(int playerId)
        {
            if (researchedByPlayer.TryGetValue(playerId, out HashSet<TechType> set))
                return set;
            return Array.Empty<TechType>();
        }

        // =====================================================================
        // Silah / Zırh kademeleri
        // =====================================================================

        /// <summary>
        /// Oyuncunun ilgili hattaki mevcut kademesi (art arda araştırılmış en yüksek kademe).
        /// Silah: 0 = başlangıç (Wood / Platinum). Zırh: 0 = zırh yok.
        /// </summary>
        public int GetUpgradeLevel(int playerId, UpgradeLine line)
        {
            int level = 0;
            int max = UpgradeCatalog.GetMaxLevel(line);
            while (level < max && HasTech(playerId, UpgradeCatalog.GetTech(line, level + 1)))
            {
                level++;
            }
            return level;
        }

        public int GetWeaponLevel(int playerId) => GetUpgradeLevel(playerId, UpgradeLine.Weapon);
        public int GetArmorLevel(int playerId) => GetUpgradeLevel(playerId, UpgradeLine.Armor);

        /// <summary>
        /// Verilen birim için silah kademesinden gelen hasar çarpanını döndürür (Worker hariç askeri birimler).
        /// </summary>
        public float GetDamageMultiplier(int playerId, UnitData attackerData)
        {
            if (!UpgradeCatalog.AppliesTo(attackerData)) return 1.0f;
            return UpgradeCatalog.GetWeaponDamageMultiplier(GetWeaponLevel(playerId));
        }

        /// <summary>
        /// Verilen birim için zırh kademesi (Worker hariç askeri birimler; diğerleri için 0).
        /// </summary>
        public int GetArmorLevelFor(int playerId, UnitData defenderData)
        {
            if (!UpgradeCatalog.AppliesTo(defenderData)) return 0;
            return GetArmorLevel(playerId);
        }
    }
}
