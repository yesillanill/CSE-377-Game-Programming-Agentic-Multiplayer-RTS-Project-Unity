using System;
using UnityEngine;

namespace RTS.Core
{
    public enum UpgradeLine
    {
        Weapon = 0,
        Armor = 1,
        /// <summary>Duvar malzemesi (Medieval: Wood → Stone → Brick, Sci-Fi: Cement → Iron → Obsidian), bkz. WallRules.</summary>
        Wall = 2
    }

    /// <summary>
    /// Silah ve zırh yükseltme kademelerinin tek kaynağı (saf C#, NUnit ile test edilebilir).
    ///
    /// Silah: oyuna kademe 0 ile başlanır, 3 yükseltme vardır.
    ///   Medieval: Wood (başlangıç) → Copper → Iron → Gold
    ///   Sci-Fi  : Platinum (başlangıç) → Meteorite → Obsidian → Titanium
    /// Zırh: oyunun başında zırh yoktur (kademe 0), aynı malzemelerle 4 yükseltme vardır.
    ///   Medieval: Wood → Copper → Iron → Gold
    ///   Sci-Fi  : Platinum → Meteorite → Obsidian → Titanium
    ///
    /// Duvar: başlangıç malzemesi kademe 0'dır, 2 yükseltme vardır (WallRules); her kademe duvar canını artırır.
    ///   Medieval: Wood → Stone → Brick
    ///   Sci-Fi  : Cement → Iron → Obsidian
    ///
    /// Her kademe bir öncekini gerektirir. Silah / zırh yükseltmeleri askeri birimlere (Worker hariç) uygulanır.
    /// Araştırmalar yalnızca Blacksmith (Sci-Fi: Tech Lab) binasında yapılır.
    /// </summary>
    public static class UpgradeCatalog
    {
        public const int MaxWeaponLevel = 3;
        public const int MaxArmorLevel = 4;

        private static readonly string[] MedievalMaterials = { "Wood", "Copper", "Iron", "Gold" };
        private static readonly string[] SciFiMaterials = { "Platinum", "Meteorite", "Obsidian", "Titanium" };

        private static readonly TechType[] WeaponTechs =
        {
            TechType.WeaponUpgrade1, TechType.WeaponUpgrade2, TechType.WeaponUpgrade3
        };

        private static readonly TechType[] ArmorTechs =
        {
            TechType.ArmorUpgrade1, TechType.ArmorUpgrade2, TechType.ArmorUpgrade3, TechType.ArmorUpgrade4
        };

        private static readonly TechType[] WallTechs =
        {
            TechType.WallUpgrade1, TechType.WallUpgrade2
        };

        /// <summary>Silah kademesine göre hasar çarpanı (indeks = kademe 0..3).</summary>
        private static readonly float[] WeaponDamageMultipliers = { 1.00f, 1.15f, 1.30f, 1.50f };

        /// <summary>Zırh kademesine göre alınan hasardaki azalma oranı (indeks = kademe 0..4).</summary>
        private static readonly float[] ArmorDamageReductions = { 0.00f, 0.10f, 0.20f, 0.30f, 0.40f };

        // Maliyet tabloları: (odun, yemek, altın, araştırma süresi sn) — indeks = kademe - 1
        private static readonly int[,] WeaponCosts =
        {
            { 0, 60, 80 },
            { 50, 100, 150 },
            { 100, 150, 250 }
        };
        private static readonly float[] WeaponResearchTimes = { 20f, 30f, 40f };

        private static readonly int[,] ArmorCosts =
        {
            { 60, 40, 0 },
            { 80, 80, 60 },
            { 120, 120, 140 },
            { 180, 160, 240 }
        };
        private static readonly float[] ArmorResearchTimes = { 15f, 25f, 35f, 45f };

        private static readonly int[,] WallCosts =
        {
            { 100, 0, 50 },
            { 150, 0, 120 }
        };
        private static readonly float[] WallResearchTimes = { 25f, 35f };

        /// <summary>
        /// Yükseltmelerin araştırıldığı tek bina: Medieval'da Blacksmith, Sci-Fi'da Tech Lab.
        /// Diğer binalarda (Town Center, Barracks, Stable...) araştırma yapılamaz.
        /// </summary>
        public static readonly BuildingType[] ResearchBuildings = { BuildingType.Blacksmith };

        // =====================================================================
        // Kademe / teknoloji eşlemesi
        // =====================================================================
        public static int GetMaxLevel(UpgradeLine line)
        {
            switch (line)
            {
                case UpgradeLine.Weapon: return MaxWeaponLevel;
                case UpgradeLine.Wall: return WallRules.MaxLevel;
                default: return MaxArmorLevel;
            }
        }

        private static TechType[] GetTechs(UpgradeLine line)
        {
            switch (line)
            {
                case UpgradeLine.Weapon: return WeaponTechs;
                case UpgradeLine.Wall: return WallTechs;
                default: return ArmorTechs;
            }
        }

        public static bool IsUpgradeTech(TechType tech)
        {
            return TryGetTier(tech, out _, out _);
        }

        public static bool TryGetTier(TechType tech, out UpgradeLine line, out int level)
        {
            int idx = Array.IndexOf(WeaponTechs, tech);
            if (idx >= 0)
            {
                line = UpgradeLine.Weapon;
                level = idx + 1;
                return true;
            }

            idx = Array.IndexOf(ArmorTechs, tech);
            if (idx >= 0)
            {
                line = UpgradeLine.Armor;
                level = idx + 1;
                return true;
            }

            idx = Array.IndexOf(WallTechs, tech);
            if (idx >= 0)
            {
                line = UpgradeLine.Wall;
                level = idx + 1;
                return true;
            }

            line = UpgradeLine.Weapon;
            level = 0;
            return false;
        }

        /// <summary>Verilen hattın verilen kademesine (1..max) ait teknolojiyi döndürür; geçersizse None.</summary>
        public static TechType GetTech(UpgradeLine line, int level)
        {
            TechType[] techs = GetTechs(line);
            return level >= 1 && level <= techs.Length ? techs[level - 1] : TechType.None;
        }

        public static bool IsResearchBuilding(BuildingType buildingType)
        {
            return Array.IndexOf(ResearchBuildings, buildingType) >= 0;
        }

        /// <summary>Yükseltmeler yalnızca askeri birimlere uygulanır (Worker hariç).</summary>
        public static bool AppliesTo(UnitData data)
        {
            return data != null && AppliesTo(data.unitType);
        }

        public static bool AppliesTo(UnitType unitType)
        {
            return unitType != UnitType.Worker && unitType != UnitType.None;
        }

        // =====================================================================
        // İsimler
        // =====================================================================
        private static string[] GetMaterials(GameMode mode)
        {
            return mode == GameMode.SciFi ? SciFiMaterials : MedievalMaterials;
        }

        /// <summary>
        /// Kademenin malzeme adı. Silah: kademe 0 = başlangıç malzemesi. Zırh: kademe 0 = "None".
        /// </summary>
        public static string GetMaterialName(GameMode mode, UpgradeLine line, int level)
        {
            if (line == UpgradeLine.Wall)
            {
                return WallRules.GetMaterialName(mode, level);
            }

            string[] materials = GetMaterials(mode);
            if (line == UpgradeLine.Weapon)
            {
                return materials[Mathf.Clamp(level, 0, MaxWeaponLevel)];
            }

            if (level <= 0) return "None";
            return materials[Mathf.Clamp(level - 1, 0, MaxArmorLevel - 1)];
        }

        public static string GetLineName(UpgradeLine line)
        {
            switch (line)
            {
                case UpgradeLine.Weapon: return "Weapons";
                case UpgradeLine.Wall: return "Walls";
                default: return "Armor";
            }
        }

        /// <summary>Örn. "Copper Weapons", "Titanium Armor".</summary>
        public static string GetTierDisplayName(GameMode mode, UpgradeLine line, int level)
        {
            if (line == UpgradeLine.Armor && level <= 0) return "No Armor";
            return GetMaterialName(mode, line, level) + " " + GetLineName(line);
        }

        public static string GetTechDisplayName(GameMode mode, TechType tech)
        {
            if (TryGetTier(tech, out UpgradeLine line, out int level))
            {
                return GetTierDisplayName(mode, line, level);
            }
            return tech.ToString();
        }

        /// <summary>Kademenin etkisini kısa metin olarak verir (örn. "+15% damage", "-20% damage taken").</summary>
        public static string GetEffectDescription(UpgradeLine line, int level)
        {
            if (line == UpgradeLine.Weapon)
            {
                int pct = Mathf.RoundToInt((GetWeaponDamageMultiplier(level) - 1f) * 100f);
                return $"+{pct}% damage";
            }
            if (line == UpgradeLine.Wall)
            {
                return $"walls {WallRules.GetMaxHealth(GameModeController.CurrentModeType, level)} HP";
            }
            int red = Mathf.RoundToInt(GetArmorDamageReduction(level) * 100f);
            return $"-{red}% damage taken";
        }

        // =====================================================================
        // Etkiler
        // =====================================================================
        public static float GetWeaponDamageMultiplier(int weaponLevel)
        {
            return WeaponDamageMultipliers[Mathf.Clamp(weaponLevel, 0, MaxWeaponLevel)];
        }

        public static float GetArmorDamageReduction(int armorLevel)
        {
            return ArmorDamageReductions[Mathf.Clamp(armorLevel, 0, MaxArmorLevel)];
        }

        /// <summary>Zırh kademesine göre gelen hasarı azaltır (en az 1 hasar her zaman geçer).</summary>
        public static int ApplyArmor(int incomingDamage, int armorLevel)
        {
            if (incomingDamage <= 0) return 0;
            float reduced = incomingDamage * (1f - GetArmorDamageReduction(armorLevel));
            return Mathf.Max(1, Mathf.RoundToInt(reduced));
        }

        // =====================================================================
        // Maliyet / süre / önkoşul
        // =====================================================================
        public static void GetCost(TechType tech, out int wood, out int food, out int gold)
        {
            wood = food = gold = 0;
            if (!TryGetTier(tech, out UpgradeLine line, out int level)) return;

            int[,] table = line == UpgradeLine.Weapon ? WeaponCosts : (line == UpgradeLine.Wall ? WallCosts : ArmorCosts);
            wood = table[level - 1, 0];
            food = table[level - 1, 1];
            gold = table[level - 1, 2];
        }

        public static float GetResearchTime(TechType tech)
        {
            if (!TryGetTier(tech, out UpgradeLine line, out int level)) return 20f;
            switch (line)
            {
                case UpgradeLine.Weapon: return WeaponResearchTimes[level - 1];
                case UpgradeLine.Wall: return WallResearchTimes[level - 1];
                default: return ArmorResearchTimes[level - 1];
            }
        }

        /// <summary>Kademe 1 önkoşulsuzdur; diğer kademeler aynı hattın bir önceki kademesini gerektirir.</summary>
        public static TechType GetPrerequisite(TechType tech)
        {
            if (!TryGetTier(tech, out UpgradeLine line, out int level) || level <= 1) return TechType.None;
            return GetTech(line, level - 1);
        }

        /// <summary>Doğrulayıcı (GameActionValidator) için teknoloji tanımı üretir.</summary>
        public static TechSpec CreateTechSpec(TechType tech)
        {
            GetCost(tech, out int wood, out int food, out int gold);
            TechType pre = GetPrerequisite(tech);
            return new TechSpec
            {
                TechType = tech,
                WoodCost = wood,
                FoodCost = food,
                GoldCost = gold,
                AllowedBuildings = (BuildingType[])ResearchBuildings.Clone(),
                Prerequisites = pre != TechType.None ? new[] { pre } : Array.Empty<TechType>()
            };
        }

        /// <summary>Tüm silah, zırh ve duvar yükseltmelerini verilen tabloya ekler (var olan kayıtların üzerine yazar).</summary>
        public static void RegisterAll(System.Collections.Generic.IDictionary<TechType, TechSpec> knownTechs)
        {
            if (knownTechs == null) return;
            for (int i = 0; i < WeaponTechs.Length; i++) knownTechs[WeaponTechs[i]] = CreateTechSpec(WeaponTechs[i]);
            for (int i = 0; i < ArmorTechs.Length; i++) knownTechs[ArmorTechs[i]] = CreateTechSpec(ArmorTechs[i]);
            for (int i = 0; i < WallTechs.Length; i++) knownTechs[WallTechs[i]] = CreateTechSpec(WallTechs[i]);
        }
    }

    /// <summary>
    /// Oyun moduna göre birim can / saldırı gücü ölçekleme yardımcıları.
    /// Medieval modunda birimler daha zayıf, Sci-Fi modunda daha güçlüdür (GameModeData çarpanları).
    /// </summary>
    public static class UnitStatScaling
    {
        public static float HealthMultiplier
        {
            get
            {
                GameModeData data = GameModeController.CurrentModeData;
                return data != null && data.unitHealthMultiplier > 0f ? data.unitHealthMultiplier : 1f;
            }
        }

        public static float DamageMultiplier
        {
            get
            {
                GameModeData data = GameModeController.CurrentModeData;
                return data != null && data.unitDamageMultiplier > 0f ? data.unitDamageMultiplier : 1f;
            }
        }

        public static int GetMaxHealth(UnitData data)
        {
            if (data == null) return 40;
            return Mathf.Max(1, Mathf.RoundToInt(data.maxHealth * HealthMultiplier));
        }

        /// <summary>Mod çarpanı uygulanmış (yükseltme ve counter hariç) temel saldırı gücü.</summary>
        public static float GetBaseDamage(UnitData data)
        {
            if (data == null) return 1f;
            return data.attackDamage * DamageMultiplier;
        }
    }
}
