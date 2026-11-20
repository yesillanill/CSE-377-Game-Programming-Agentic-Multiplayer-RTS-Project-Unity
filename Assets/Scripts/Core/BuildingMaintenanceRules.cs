using UnityEngine;

namespace RTS.Core
{
    /// <summary>Bir binada yürüyen bakım işi: yok, tamir veya yıkım.</summary>
    public enum BuildingMaintenanceJob
    {
        None = 0,
        Repair = 1,
        Demolish = 2
    }

    /// <summary>Kaynak üçlüsü (odun, yiyecek, altın); bakım maliyeti / iadesi için saf veri.</summary>
    public struct ResourceCost
    {
        public int Wood;
        public int Food;
        public int Gold;

        public ResourceCost(int wood, int food, int gold)
        {
            Wood = wood;
            Food = food;
            Gold = gold;
        }

        public bool IsZero => Wood <= 0 && Food <= 0 && Gold <= 0;
        public int Total => Wood + Food + Gold;

        public override string ToString() => $"{Wood} Wood, {Food} Food, {Gold} Gold";
    }

    /// <summary>
    /// Bina yıkma (demolish) ve tamir (repair) kuralları. Saf C# olduğu için GameCommands, Building, WorkerGatherer,
    /// HUD, AI snapshot / plan doğrulaması, VsAI botu ve EditMode testleri tarafından ortak kullanılır.
    ///
    /// Oynanış:
    ///  - Town Center hariç kendi tamamlanmış binalarımız yıkılabilir. Yıkım bir işçinin binanın yanında
    ///    <see cref="GetDemolishSeconds"/> süre çalışmasıyla biter ve kurulum maliyetinin %50'si (aşağı yuvarlanır) iade edilir.
    ///  - Hasar almış tamamlanmış binalar (Town Center dahil) tamir edilebilir. Tamir, eksik canın oranıyla orantılı bir
    ///    maliyeti (<see cref="GetRepairCost"/>) iş başlarken öder; bir işçi <see cref="GetRepairSeconds"/> süre çalışınca
    ///    bina tam cana döner. İş yarıda kalırsa yapılmamış kısmın ücreti iade edilir.
    ///  - Her iki iş için de tam olarak <see cref="WorkersPerJob"/> işçi gerekir; bir binada aynı anda tek bakım işi yürür.
    ///  - Yanan binada (yangın felaketi) bakım yapılamaz; önce yangın söndürülmelidir.
    ///  - Yangın binanın canını saniyede %<see cref="FireDamagePercentPerSecond"/> azaltır ama %<see cref="FireMinHealthPercent"/>
    ///    altına indirmez (yangın tek başına binayı yıkmaz); kaybedilen can sonradan tamirle geri kazanılır.
    /// </summary>
    public static class BuildingMaintenanceRules
    {
        /// <summary>Her bakım işi (tamir / yıkım) için gereken işçi sayısı.</summary>
        public const int WorkersPerJob = 1;

        /// <summary>Yıkılan binanın kurulum maliyetinden geri verilen oran (%50).</summary>
        public const int DemolishRefundPercent = 50;

        /// <summary>Tamir maliyeti: kurulum maliyeti × eksik can oranı × bu oran (%50; tam yıkık bina yarı fiyatına tamir olur).</summary>
        public const int RepairCostPercent = 50;

        /// <summary>Yıkım süresi = inşa süresi × bu çarpan (<see cref="MinDemolishSeconds"/>..<see cref="MaxDemolishSeconds"/>).</summary>
        public const float DemolishTimeFactor = 0.5f;
        public const float MinDemolishSeconds = 2f;
        public const float MaxDemolishSeconds = 8f;

        /// <summary>Tamir süresi = inşa süresi × eksik can oranı × bu çarpan (en az <see cref="MinRepairSeconds"/>).</summary>
        public const float RepairTimeFactor = 0.75f;
        public const float MinRepairSeconds = 2f;

        /// <summary>
        /// Kurulum maliyeti olmayan binaların (Town Center) tamir ücreti bu değer üzerinden hesaplanır;
        /// aksi halde ana bina bedavaya tamir edilirdi.
        /// </summary>
        public static readonly ResourceCost FreeBuildingRepairValue = new ResourceCost(200, 0, 50);

        /// <summary>Yanan bina saniyede azami canının bu yüzdesi kadar can kaybeder (söndürülse de söndürülmese de).</summary>
        public const float FireDamagePercentPerSecond = 1.5f;

        /// <summary>Yangın binanın canını bu yüzdenin altına indiremez: yangın tek başına binayı yıkmaz.</summary>
        public const int FireMinHealthPercent = 25;

        /// <summary>Yangının inebileceği en düşük can (azami canın %25'i, yukarı yuvarlanır; en az 1).</summary>
        public static int FireHealthFloor(int maxHealth)
        {
            if (maxHealth <= 0) return 0;
            return Mathf.Max(1, (int)(((long)maxHealth * FireMinHealthPercent + 99L) / 100L));
        }

        /// <summary>Verilen süre boyunca yanan binanın kaybedeceği can (kesirli; çağıran taraf biriktirir).</summary>
        public static float FireDamageFor(int maxHealth, float seconds)
        {
            return Mathf.Max(0, maxHealth) * FireDamagePercentPerSecond / 100f * Mathf.Max(0f, seconds);
        }

        /// <summary>
        /// Yangın hasarı uygulandıktan sonraki can: hasar kadar azalır ama <see cref="FireHealthFloor"/> altına inmez;
        /// can zaten tabanın altındaysa (ör. saldırıyla düştüyse) yangın ek hasar vermez.
        /// </summary>
        public static int HealthAfterFire(int currentHealth, int maxHealth, int damage)
        {
            if (currentHealth <= 0 || damage <= 0) return currentHealth;
            int floor = FireHealthFloor(maxHealth);
            if (currentHealth <= floor) return currentHealth;
            return Mathf.Max(floor, currentHealth - damage);
        }

        /// <summary>Bu bina türü yıkılabilir mi? (Town Center ve geçersiz tür hariç.)</summary>
        public static bool CanDemolishType(BuildingType type)
        {
            return type != BuildingType.None && type != BuildingType.TownCenter;
        }

        /// <summary>Yıkımda iade edilen kaynak: kurulum maliyetinin %50'si (her kaynak ayrı ayrı aşağı yuvarlanır).</summary>
        public static ResourceCost GetDemolishRefund(ResourceCost buildCost)
        {
            return new ResourceCost(
                Mathf.Max(0, buildCost.Wood) * DemolishRefundPercent / 100,
                Mathf.Max(0, buildCost.Food) * DemolishRefundPercent / 100,
                Mathf.Max(0, buildCost.Gold) * DemolishRefundPercent / 100);
        }

        /// <summary>Yıkım süresi (saniye): inşa süresinin yarısı, 2-8 sn aralığında.</summary>
        public static float GetDemolishSeconds(float constructionTime)
        {
            return Mathf.Clamp(Mathf.Max(0f, constructionTime) * DemolishTimeFactor, MinDemolishSeconds, MaxDemolishSeconds);
        }

        /// <summary>Bina hasarlı mı (tamir edilebilecek eksik can var mı)?</summary>
        public static bool IsDamaged(int currentHealth, int maxHealth)
        {
            return maxHealth > 0 && currentHealth > 0 && currentHealth < maxHealth;
        }

        /// <summary>Eksik can oranı (0 = tam can, 1 = hiç can yok).</summary>
        public static float MissingFraction(int currentHealth, int maxHealth)
        {
            if (maxHealth <= 0) return 0f;
            return Mathf.Clamp01((maxHealth - Mathf.Clamp(currentHealth, 0, maxHealth)) / (float)maxHealth);
        }

        /// <summary>
        /// Tamir maliyeti: kurulum maliyeti × eksik can oranı × %50, her kaynak YUKARI yuvarlanır (hasarlı binanın tamiri
        /// asla bedava olmaz). Kurulum maliyeti sıfır olan binalar için <see cref="FreeBuildingRepairValue"/> kullanılır.
        /// Hasar yoksa sıfır döner.
        /// </summary>
        public static ResourceCost GetRepairCost(ResourceCost buildCost, int currentHealth, int maxHealth)
        {
            if (!IsDamaged(currentHealth, maxHealth)) return new ResourceCost(0, 0, 0);

            ResourceCost value = buildCost.Total > 0 ? buildCost : FreeBuildingRepairValue;
            long missing = maxHealth - currentHealth;
            return new ResourceCost(
                CeilShare(value.Wood, missing, maxHealth),
                CeilShare(value.Food, missing, maxHealth),
                CeilShare(value.Gold, missing, maxHealth));
        }

        /// <summary>ceil(cost × missing / max × RepairCostPercent / 100) tam sayı aritmetiğiyle (float yuvarlama hatası yok).</summary>
        private static int CeilShare(int cost, long missing, int maxHealth)
        {
            if (cost <= 0 || missing <= 0) return 0;
            long numerator = cost * missing * RepairCostPercent;
            long denominator = (long)maxHealth * 100L;
            return (int)((numerator + denominator - 1) / denominator);
        }

        /// <summary>Tamir süresi (saniye): inşa süresi × eksik can oranı × 0.75, en az 2 sn.</summary>
        public static float GetRepairSeconds(float constructionTime, int currentHealth, int maxHealth)
        {
            float t = Mathf.Max(1f, constructionTime) * MissingFraction(currentHealth, maxHealth) * RepairTimeFactor;
            return Mathf.Max(MinRepairSeconds, t);
        }

        /// <summary>
        /// Tamir yarıda kalınca iade edilecek kısım: ödenen ücretin yapılmamış oranı (aşağı yuvarlanır, ödenenden fazla olmaz).
        /// </summary>
        public static ResourceCost GetRepairCancelRefund(ResourceCost paid, float progress01)
        {
            float remaining = 1f - Mathf.Clamp01(progress01);
            return new ResourceCost(
                Mathf.Clamp(Mathf.FloorToInt(paid.Wood * remaining), 0, Mathf.Max(0, paid.Wood)),
                Mathf.Clamp(Mathf.FloorToInt(paid.Food * remaining), 0, Mathf.Max(0, paid.Food)),
                Mathf.Clamp(Mathf.FloorToInt(paid.Gold * remaining), 0, Mathf.Max(0, paid.Gold)));
        }

        /// <summary>
        /// Tamir sırasında o ana kadar eklenmesi gereken can: toplam eklenecek canın ilerleme oranı kadarı
        /// (bitişte tamamı; aşağı yuvarlanır).
        /// </summary>
        public static int RepairHealthApplied(int totalToAdd, float progress01)
        {
            if (totalToAdd <= 0) return 0;
            if (progress01 >= 1f) return totalToAdd;
            return Mathf.Clamp(Mathf.FloorToInt(totalToAdd * Mathf.Clamp01(progress01)), 0, totalToAdd);
        }

        /// <summary>
        /// Yıkım isteğini doğrular (Town Center yok, bina tamamlanmış, yanmıyor, bakım işi yok, eğitim kuyruğu boş).
        /// Geçerliyse null, değilse İngilizce ret nedeni döner.
        /// </summary>
        public static string ValidateDemolish(BuildingType type, bool isAlive, bool isConstructed, bool isOnFire,
            BuildingMaintenanceJob currentJob, int trainingQueueCount)
        {
            if (!isAlive) return "Invalid building.";
            if (type == BuildingType.TownCenter) return "The Town Center cannot be demolished.";
            if (!CanDemolishType(type)) return "This building cannot be demolished.";
            if (!isConstructed) return "The building is not finished yet.";
            if (isOnFire) return "Put out the fire first.";
            if (currentJob == BuildingMaintenanceJob.Demolish) return "This building is already being demolished.";
            if (currentJob == BuildingMaintenanceJob.Repair) return "This building is being repaired.";
            if (trainingQueueCount > 0) return "Empty the training queue first.";
            return null;
        }

        /// <summary>
        /// Tamir isteğini doğrular (bina tamamlanmış, hasarlı, yanmıyor, bakım işi yok, kaynak yetiyor).
        /// Geçerliyse null, değilse İngilizce ret nedeni döner.
        /// </summary>
        public static string ValidateRepair(bool isAlive, bool isConstructed, bool isOnFire, BuildingMaintenanceJob currentJob,
            int currentHealth, int maxHealth, ResourceCost cost, int wood, int food, int gold)
        {
            if (!isAlive) return "Invalid building.";
            if (!isConstructed) return "The building is not finished yet.";
            if (isOnFire) return "Put out the fire first.";
            if (currentJob == BuildingMaintenanceJob.Repair) return "This building is already being repaired.";
            if (currentJob == BuildingMaintenanceJob.Demolish) return "This building is being demolished.";
            if (!IsDamaged(currentHealth, maxHealth)) return "This building is not damaged.";
            if (wood < cost.Wood || food < cost.Food || gold < cost.Gold)
                return $"Not enough resources to repair! Required: {cost.Wood} Wood, {cost.Food} Food, {cost.Gold} Gold.";
            return null;
        }
    }
}
