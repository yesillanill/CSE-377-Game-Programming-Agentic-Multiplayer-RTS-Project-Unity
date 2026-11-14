using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Savunma kulesi (BuildingType.DefenseTower) ve Sci-Fi tank roketleri kuralları.
    /// Saf C# olduğu için GameActionValidator, UnitCombat ve EditMode testleri tarafından kullanılabilir.
    ///
    /// Oynanış:
    ///  - Kule yalnızca altınla kurulur ve görevlendirilen tek asker varken menzildeki düşman birimlere ateş eder.
    ///  - Medieval: kuleyi yalnızca Archer yönetir, kuleye yalnızca Archer (uzaktan saldıran birim) saldırabilir.
    ///  - Sci-Fi: silahı piyade (Marine / Sniper) yönetir, silaha yalnızca Tank saldırabilir.
    ///  - Sci-Fi tankları ince roket ateşler; roketler arasında bekleme süresi vardır.
    /// Gerçek kurulum maliyeti TowerData.asset (BuildingData) içindedir; buradaki değer yalnızca varsayılan katalog içindir.
    /// Moda göre denge değerleri GameModeData'dan okunur (0 = buradaki moda özel varsayılan).
    /// </summary>
    public static class DefenseTowerRules
    {
        public const string BuildingId = "tower";
        public const string MedievalDisplayName = "Archer Tower";
        public const string SciFiDisplayName = "Rocket Turret";

        /// <summary>Kulenin altın cinsinden varsayılan kurulum maliyeti (odun / besin gerekmez).</summary>
        public const int DefaultGoldCost = 100;

        /// <summary>Kulede aynı anda görev yapabilecek asker sayısı.</summary>
        public const int MaxGarrison = 1;

        public static readonly Vector2Int DefaultFootprint = new Vector2Int(2, 2);

        // Moda özel varsayılanlar (GameModeData alanı 0 ise kullanılır)
        public const int MedievalDefaultDamage = 12;
        public const float MedievalDefaultRange = 6.5f;
        public const float MedievalDefaultCooldown = 1.6f;

        public const int SciFiDefaultDamage = 30;
        public const float SciFiDefaultRange = 7f;
        public const float SciFiDefaultCooldown = 3f;

        public const float DefaultTankRocketRange = 5f;
        public const float DefaultTankRocketCooldown = 2.5f;
        public const float DefaultTankRocketDamageMultiplier = 2f;

        // =====================================================================
        // Kule istatistikleri
        // =====================================================================

        public static int GetAttackDamage(GameMode mode, GameModeData data = null)
        {
            if (data != null && data.towerAttackDamage > 0) return data.towerAttackDamage;
            return mode == GameMode.SciFi ? SciFiDefaultDamage : MedievalDefaultDamage;
        }

        public static float GetAttackRange(GameMode mode, GameModeData data = null)
        {
            if (data != null && data.towerAttackRange > 0.5f) return data.towerAttackRange;
            return mode == GameMode.SciFi ? SciFiDefaultRange : MedievalDefaultRange;
        }

        public static float GetAttackCooldown(GameMode mode, GameModeData data = null)
        {
            if (data != null && data.towerAttackCooldown > 0.1f) return data.towerAttackCooldown;
            return mode == GameMode.SciFi ? SciFiDefaultCooldown : MedievalDefaultCooldown;
        }

        /// <summary>Aktif moddaki kule hasarı.</summary>
        public static int AttackDamage => GetAttackDamage(GameModeController.CurrentModeType, GameModeController.CurrentModeData);

        /// <summary>Aktif moddaki kule menzili (dünya birimi).</summary>
        public static float AttackRange => GetAttackRange(GameModeController.CurrentModeType, GameModeController.CurrentModeData);

        /// <summary>Aktif moddaki iki atış arası bekleme süresi (Sci-Fi'da roket dolum süresi).</summary>
        public static float AttackCooldown => GetAttackCooldown(GameModeController.CurrentModeType, GameModeController.CurrentModeData);

        /// <summary>Kulenin aktif moddaki adı (Medieval: Archer Tower, Sci-Fi: Rocket Turret).</summary>
        public static string DisplayName
        {
            get
            {
                ThemeData theme = GameModeController.CurrentTheme;
                string fallback = GetDefaultDisplayName(GameModeController.CurrentModeType);
                return theme != null ? theme.GetBuildingDisplayName(BuildingType.DefenseTower, fallback) : fallback;
            }
        }

        public static string GetDefaultDisplayName(GameMode mode)
        {
            return mode == GameMode.SciFi ? SciFiDisplayName : MedievalDisplayName;
        }

        // =====================================================================
        // Görevlendirme: kuleyi hangi asker yönetebilir?
        // =====================================================================

        /// <summary>
        /// Medieval: kulenin üstünde yalnızca okçu (Archer) durur.
        /// Sci-Fi: silahı piyade askerleri (Marine / Sniper) kullanır; işçi ve tank görevlendirilemez.
        /// </summary>
        public static bool CanGarrison(UnitType unitType, GameMode mode)
        {
            if (mode == GameMode.SciFi)
            {
                return unitType == UnitType.Spearman || unitType == UnitType.Archer;
            }
            return unitType == UnitType.Archer;
        }

        public static bool CanGarrison(UnitType unitType)
        {
            return CanGarrison(unitType, GameModeController.CurrentModeType);
        }

        /// <summary>Kuleyi yönetebilecek birimlerin HUD'da gösterilen adı (ör. "Archer", "Marine or Sniper").</summary>
        public static string GetGarrisonUnitLabel(GameMode mode)
        {
            ThemeData theme = GameModeController.CurrentTheme;
            string archer = theme != null ? theme.GetUnitDisplayName(UnitType.Archer, "Archer") : "Archer";
            if (mode != GameMode.SciFi) return archer;

            string spearman = theme != null ? theme.GetUnitDisplayName(UnitType.Spearman, "Spearman") : "Spearman";
            return $"{spearman} or {archer}";
        }

        /// <summary>Kuleye yalnızca izin verilen birimin girebileceğini anlatan uyarı (doğru "a/an" ile).</summary>
        public static string GetGarrisonRestrictionMessage(GameMode mode)
        {
            string label = GetGarrisonUnitLabel(mode);
            string article = !string.IsNullOrEmpty(label) && "AEIOUaeiou".IndexOf(label[0]) >= 0 ? "an" : "a";
            return $"Only {article} {label} can man the {DisplayName}.";
        }

        // =====================================================================
        // Saldırı kısıtı: kuleye kim saldırabilir?
        // =====================================================================

        /// <summary>
        /// Medieval'da kuleye yalnızca okçular (uzaktan saldıran birim), Sci-Fi'da silaha yalnızca tanklar saldırabilir.
        /// Diğer binalara saldırı kısıtı yoktur.
        /// </summary>
        public static bool CanUnitAttackBuilding(UnitType attackerType, BuildingType targetType, GameMode mode)
        {
            if (targetType != BuildingType.DefenseTower) return true;
            return attackerType == GetTowerAttackerType(mode);
        }

        public static bool CanUnitAttackBuilding(UnitType attackerType, BuildingType targetType)
        {
            return CanUnitAttackBuilding(attackerType, targetType, GameModeController.CurrentModeType);
        }

        /// <summary>Kuleye saldırabilen tek birim türü (Medieval: Archer, Sci-Fi: Cavalry = Tank).</summary>
        public static UnitType GetTowerAttackerType(GameMode mode)
        {
            return mode == GameMode.SciFi ? UnitType.Cavalry : UnitType.Archer;
        }

        /// <summary>Saldırı reddedildiğinde HUD'da gösterilen mesaj.</summary>
        public static string GetAttackRestrictionMessage(GameMode mode)
        {
            ThemeData theme = GameModeController.CurrentTheme;
            UnitType attacker = GetTowerAttackerType(mode);
            string fallbackUnit = mode == GameMode.SciFi ? "Tank" : "Archer";
            string unitName = theme != null ? theme.GetUnitDisplayName(attacker, fallbackUnit) : fallbackUnit;
            string towerName = theme != null
                ? theme.GetBuildingDisplayName(BuildingType.DefenseTower, GetDefaultDisplayName(mode))
                : GetDefaultDisplayName(mode);
            return $"Only {unitName}s can attack the {towerName}!";
        }

        // =====================================================================
        // Sci-Fi tank roketleri
        // =====================================================================

        /// <summary>Sci-Fi modunda Cavalry (Tank) saldırısı ince roket ateşleyerek yapılır.</summary>
        public static bool IsRocketTank(UnitType unitType, GameMode mode)
        {
            return mode == GameMode.SciFi && unitType == UnitType.Cavalry;
        }

        public static bool IsRocketTank(UnitData data)
        {
            return data != null && IsRocketTank(data.unitType, GameModeController.CurrentModeType);
        }

        public static float GetTankRocketRange(GameModeData data = null)
        {
            return data != null && data.tankRocketRange > 0.5f ? data.tankRocketRange : DefaultTankRocketRange;
        }

        public static float GetTankRocketCooldown(GameModeData data = null)
        {
            return data != null && data.tankRocketCooldown > 0.1f ? data.tankRocketCooldown : DefaultTankRocketCooldown;
        }

        public static float GetTankRocketDamageMultiplier(GameModeData data = null)
        {
            return data != null && data.tankRocketDamageMultiplier > 0.01f ? data.tankRocketDamageMultiplier : DefaultTankRocketDamageMultiplier;
        }

        public static float TankRocketRange => GetTankRocketRange(GameModeController.CurrentModeData);
        public static float TankRocketCooldown => GetTankRocketCooldown(GameModeController.CurrentModeData);
        public static float TankRocketDamageMultiplier => GetTankRocketDamageMultiplier(GameModeController.CurrentModeData);
    }
}
