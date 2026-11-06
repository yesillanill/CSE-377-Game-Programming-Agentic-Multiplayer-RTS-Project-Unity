using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using RTS.Resources;
using UnityEngine;

namespace RTS.Combat
{
    /// <summary>
    /// Oyuncuların teknoloji araştırmalarını (örn. Iron Weapons: piyade hasarı +%20)
    /// ve araştırma zamanlayıcısını yöneten sınıf (FAZ 5).
    /// </summary>
    public class ResearchManager : MonoBehaviour
    {
        public static ResearchManager Instance { get; private set; }

        private readonly Dictionary<int, HashSet<TechType>> researchedByPlayer = new Dictionary<int, HashSet<TechType>>();

        private bool isResearching = false;
        private TechType activeTech = TechType.None;
        private float researchTimer = 0f;
        private float researchDuration = 20f;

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

            researchTimer -= Time.deltaTime;
            OnResearchProgressChanged?.Invoke(activeTech, ResearchProgressNormalized);

            if (researchTimer <= 0f)
            {
                TechType completed = activeTech;
                isResearching = false;
                activeTech = TechType.None;
                researchTimer = 0f;

                int localPlayerId = ResourceManager.LocalPlayerActorNumber;
                UnlockTech(localPlayerId, completed);
            }
        }

        public bool StartResearch(TechType techType)
        {
            int localPlayerId = ResourceManager.LocalPlayerActorNumber;
            if (isResearching || HasTech(localPlayerId, techType))
                return false;

            TechData data = ResourceManager.Instance != null ? ResourceManager.Instance.GetTechData(techType) : null;
            researchDuration = data != null ? Mathf.Max(1f, data.researchTime) : 20f;
            researchTimer = researchDuration;
            activeTech = techType;
            isResearching = true;

            OnResearchProgressChanged?.Invoke(activeTech, 0f);
            return true;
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

        /// <summary>
        /// Verilen birim için teknoloji hasar çarpanını döndürür.
        /// Iron Weapons araştırıldıysa piyade (Spearman, Archer; Worker hariç) hasarı +%20 artar (FAZ 5).
        /// </summary>
        public float GetDamageMultiplier(int playerId, UnitData attackerData)
        {
            if (attackerData == null) return 1.0f;

            float multiplier = 1.0f;
            // Worker hariç piyadeler (Spearman ve Archer)
            bool isInfantryUnit = attackerData.isInfantry ||
                                  attackerData.unitType == UnitType.Spearman ||
                                  attackerData.unitType == UnitType.Archer;

            if (isInfantryUnit && attackerData.unitType != UnitType.Worker && HasTech(playerId, TechType.IronWeapons))
            {
                TechData tech = ResourceManager.Instance != null
                    ? ResourceManager.Instance.GetTechData(TechType.IronWeapons)
                    : null;
                float bonus = tech != null ? tech.infantryDamageBonusMultiplier : 0.20f;
                multiplier += bonus;
            }

            return multiplier;
        }
    }
}

