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
