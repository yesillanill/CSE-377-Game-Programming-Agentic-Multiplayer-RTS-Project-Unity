using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Farming
{
    /// <summary>
    /// Tarım sisteminin merkezi: tarla hücrelerinin kaydı, ağ senkronizasyonu, birleşik zemin görseli (auto-tiling)
    /// ve işçilerin otomatik ekim / hasat için iş araması.
    ///
    /// Ağ modeli: Her tarla bir oyuncuya aittir ve yalnızca o oyuncunun işçileri tarlada çalışır.
    /// Bu yüzden tarla durumunda sahibin client'ı yetkilidir (ResourceManager ekonomisi de yereldir):
    /// yerleştirme / ekim / hasat RPC ile tüm client'lara yayılır, büyüme ise ortak PhotonNetwork.Time'dan
    /// her client'ta yerel olarak hesaplanır.
    ///
    /// Bileşen ResourceSpawner ile aynı GameObject'e eklenir ve onun PhotonView'ı üzerinden RPC gönderir.
    /// </summary>
    [DisallowMultipleComponent]
    public class FarmManager : MonoBehaviourPun
    {
        public static FarmManager Instance { get; private set; }

        /// <summary>Hasat edilen besin = ekimde harcanan besin x 3 (net kâr 2x).</summary>
        public const int HarvestMultiplier = 3;

        public const int DefaultPlotWoodCost = 10;
        public const float DefaultGrowSeconds = 45f;

        /// <summary>İşçinin tohum ekme süresi (saniye).</summary>
        public const float PlantWorkSeconds = 1.2f;

        /// <summary>İşçinin olgun buğdayı biçme süresi (saniye).</summary>
        public const float HarvestWorkSeconds = 1.6f;

        /// <summary>Boşta bekleyen işçinin kendiliğinden tarla işi arayacağı yarıçap (dünya birimi).</summary>
        public const float IdleAutoFarmRadius = 14f;

        /// <summary>Tarlada çalışan işçinin sıradaki tarla işini arayacağı yarıçap (dünya birimi).</summary>
        public const float ContinueFarmRadius = 20f;

        private static readonly Color FallbackSoilColor = new Color(0.62f, 0.38f, 0.22f, 1f);
        private static Sprite fallbackSquareSprite;

        [Header("Sahne Referansları")]
        [Tooltip("Tarla ve buğday sprite'larını tutan konfigürasyon (Resources/Environment/EnvironmentVisualConfig).")]
        [SerializeField] private EnvironmentVisualConfig visuals;
        [Tooltip("Oyun sırasında konan tarla hücrelerinin altına ekleneceği sahne objesi (FarmPlots).")]
        [SerializeField] private Transform plotRoot;

        private readonly Dictionary<Vector2Int, FarmPlot> plots = new Dictionary<Vector2Int, FarmPlot>();
        private bool plotRootCreatedAtRuntime;

        /// <summary>Tarla eklendiğinde / durumu değiştiğinde tetiklenir (HUD vb. için).</summary>
        public static event Action OnFarmsChanged;

        public IReadOnlyDictionary<Vector2Int, FarmPlot> Plots => plots;

        // =====================================================================
        // Mod ayarları (GameModeData) - "x" besin katsayısı moda göre değişebilir
        // =====================================================================

        public static int PlotWoodCost
        {
            get
            {
                GameModeData data = GameModeController.CurrentModeData;
                return data != null ? Mathf.Max(0, data.farmPlotWoodCost) : DefaultPlotWoodCost;
            }
        }

        /// <summary>Tarım besin birimi "x": moda özel değer verilmemişse normal toplama miktarı kullanılır.</summary>
        public static int FoodUnit
        {
            get
            {
                GameModeData data = GameModeController.CurrentModeData;
                if (data != null && data.farmFoodUnit > 0) return data.farmFoodUnit;
                return ResourceNode.AmountPerGather;
            }
        }

        /// <summary>Bir buğday ekmenin besin maliyeti (1x).</summary>
        public static int SeedFoodCost => FoodUnit;

        /// <summary>Bir buğday hasadının verdiği besin (3x).</summary>
        public static int HarvestFoodYield => FoodUnit * HarvestMultiplier;

        public static float GrowSeconds
        {
            get
            {
                GameModeData data = GameModeController.CurrentModeData;
                return data != null && data.wheatGrowSeconds >= 1f ? data.wheatGrowSeconds : DefaultGrowSeconds;
            }
        }

        /// <summary>Tüm client'larda ortak zaman (çevrimdışında yerel zaman).</summary>
        public static double NetworkTime => PhotonNetwork.InRoom ? PhotonNetwork.Time : Time.timeAsDouble;

        /// <summary>Tarlanın aktif moddaki adı (Medieval: Farm, Sci-Fi: Hydro Farm).</summary>
        public static string FarmDisplayName =>
            GameModeController.CurrentModeType == GameMode.SciFi ? "Hydro Farm" : "Farm";

        private static bool IsNetworked => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;

            // Referanslar Game sahnesinde hazırdır; yalnızca sahnede atanmamışsa (otomatik kurulum) yedek olarak tamamlanır
            if (visuals == null)
            {
                visuals = EnvironmentVisualConfig.Load();
            }

            if (plotRoot == null)
            {
                plotRoot = new GameObject("FarmPlots").transform;
                plotRootCreatedAtRuntime = true;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (plotRootCreatedAtRuntime && plotRoot != null) Destroy(plotRoot.gameObject);
        }

        /// <summary>Tarla / buğday görsel konfigürasyonu (yerleştirme önizlemesi de kullanır).</summary>
        public EnvironmentVisualConfig Visuals => visuals;

        // =====================================================================
        // Sorgular
        // =====================================================================

        public bool HasPlot(Vector2Int cell) => plots.ContainsKey(cell);

        public bool TryGetPlot(Vector2Int cell, out FarmPlot plot)
        {
            if (plots.TryGetValue(cell, out plot) && plot != null) return true;
            plot = null;
            return false;
        }

        /// <summary>Verilen footprint alanında herhangi bir tarla var mı? (Binalar tarlanın üstüne kurulamaz.)</summary>
        public bool IsAnyPlotInArea(Vector2Int bottomLeft, Vector2Int footprint)
        {
            if (plots.Count == 0) return false;
            for (int dx = 0; dx < footprint.x; dx++)
            {
                for (int dy = 0; dy < footprint.y; dy++)
                {
                    if (plots.ContainsKey(new Vector2Int(bottomLeft.x + dx, bottomLeft.y + dy))) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Hücreye tarla konulabilir mi? (Sınır içi, engelsiz / binasız / kaynaksız, keşfedilmiş ve henüz tarla değil.)
        /// Odun maliyeti burada kontrol edilmez (GameCommands.RequestPlaceFarm yapar).
        /// </summary>
        public bool CanPlaceFarmAt(Vector2Int cell, out string reason)
        {
            return CanPlaceFarmAt(ResourceManager.LocalPlayerActorNumber, cell, out reason);
        }

        /// <summary>Takım için: keşif kontrolü o takımın KENDİ sis ızgarasından yapılır (VsAI botu insanın keşfini kullanamaz).</summary>
        public bool CanPlaceFarmAt(int team, Vector2Int cell, out string reason)
        {
            reason = null;
            GridManager grid = GridManager.Instance;

            if (grid != null && !grid.IsInBounds(cell))
            {
                reason = "Cannot place a farm outside the map.";
                return false;
            }

            if (plots.ContainsKey(cell))
            {
                reason = "There is already a farm here.";
                return false;
            }

            if (grid != null && !grid.IsWalkable(cell))
            {
                reason = "Farm must be placed on open ground.";
                return false;
            }

            RTS.Fog.VisibilityService vs = RTS.Fog.VisibilityService.Instance;
            if (vs != null && vs.GetCellFogState(team, cell) == FogState.Hidden)
            {
                reason = "Cannot place a farm in unexplored area.";
                return false;
            }

            return true;
        }

        // =====================================================================
        // Yerleştirme (sahibin client'ı başlatır, herkes uygular)
        // =====================================================================

        /// <summary>
        /// Yerel oyuncunun tarlasını tüm client'larda oluşturur. Doğrulama ve odun harcaması GameCommands'ta yapılır.
        /// </summary>
        public void PlaceLocalPlayerFarm(Vector2Int cell)
        {
            PlaceFarmFor(ResourceManager.LocalPlayerActorNumber, cell);
        }

        /// <summary>Takımın tarlasını oluşturur (VsAI botu GameCommands.ActAs kapsamında bunu kullanır).</summary>
        public void PlaceFarmFor(int owner, Vector2Int cell)
        {
            if (IsNetworked)
            {
                photonView.RPC(nameof(RPC_FarmPlace), RpcTarget.All, owner, cell.x, cell.y);
            }
            else
            {
                RPC_FarmPlace(owner, cell.x, cell.y);
            }
        }

        [PunRPC]
        private void RPC_FarmPlace(int ownerId, int x, int y)
        {
            Vector2Int cell = new Vector2Int(x, y);
            if (plots.ContainsKey(cell)) return; // Aynı hücreye eşzamanlı yerleştirme: ilk gelen kazanır

            GameObject go = new GameObject($"FarmPlot_{x}_{y}");
            go.transform.SetParent(plotRoot, false);
            Vector2 world = GridManager.Instance != null
                ? GridManager.Instance.CellToWorld(cell)
                : new Vector2(x + 0.5f, y + 0.5f);
            go.transform.position = new Vector3(world.x, world.y, 0f);

            FarmPlot plot = go.AddComponent<FarmPlot>();
            plot.Initialize(ownerId, cell, visuals != null ? visuals.wheatGrowthStages : null);
            plots[cell] = plot;

            RefreshSoilAround(cell);
            OnFarmsChanged?.Invoke();
        }

        // =====================================================================
        // Ekim / hasat (yalnızca sahibin işçileri çağırır)
        // =====================================================================

        /// <summary>Tarlaya buğday eker (besin maliyeti çağıran tarafından düşülmüş olmalıdır).</summary>
        public void PlantPlot(FarmPlot plot)
        {
            if (plot == null || !plot.HasAuthority || plot.IsPlanted) return;
            BroadcastPlotState(plot.Cell, true, NetworkTime);
        }

        /// <summary>Olgun buğdayı biçer; tarla boşalır. Başarılıysa true döner (verim çağıran işçiye eklenir).</summary>
        public bool HarvestPlot(FarmPlot plot)
        {
            if (plot == null || !plot.HasAuthority || !plot.IsRipe) return false;
            BroadcastPlotState(plot.Cell, false, 0d);
            return true;
        }

        private void BroadcastPlotState(Vector2Int cell, bool planted, double plantTime)
        {
            // Sahibin kendi client'ında durum hemen uygulanır (RPC'nin dönüşünü beklerken aynı tarla tekrar işlenmesin)
            RPC_FarmPlotState(cell.x, cell.y, planted, plantTime);

            if (IsNetworked)
            {
                photonView.RPC(nameof(RPC_FarmPlotState), RpcTarget.Others, cell.x, cell.y, planted, plantTime);
            }
        }

        [PunRPC]
        private void RPC_FarmPlotState(int x, int y, bool planted, double plantTime)
        {
            if (!plots.TryGetValue(new Vector2Int(x, y), out FarmPlot plot) || plot == null) return;
            plot.ApplyState(planted, plantTime);
            OnFarmsChanged?.Invoke();
        }

        // =====================================================================
        // İşçi iş araması
        // =====================================================================

        /// <summary>
        /// İşçi için en uygun tarla işini bulur: önce olgun buğday (hasat), besin yetiyorsa boş tarla (ekim).
        /// Başka bir işçinin yola çıktığı tarlalar atlanır. Bulunamazsa null.
        /// </summary>
        public FarmPlot FindFarmJob(int ownerId, Vector2 fromWorld, float maxDistance, WorkerGatherer requester)
        {
            if (plots.Count == 0) return null;

            // Tohum, tarla sahibinin takım ekonomisinden ödenir (yerel oyuncu için eski davranışla aynı)
            bool canAffordSeed = ResourceManager.Instance == null ||
                                 ResourceManager.Instance.ForTeam(ownerId).CanAfford(0, SeedFoodCost, 0);

            FarmPlot bestRipe = null;
            float bestRipeDist = maxDistance * maxDistance;
            FarmPlot bestEmpty = null;
            float bestEmptyDist = maxDistance * maxDistance;

            foreach (KeyValuePair<Vector2Int, FarmPlot> kvp in plots)
            {
                FarmPlot plot = kvp.Value;
                if (plot == null || plot.OwnerId != ownerId) continue;
                if (plot.IsReservedByOther(requester)) continue;

                float dSq = ((Vector2)plot.transform.position - fromWorld).sqrMagnitude;
                if (plot.IsRipe)
                {
                    if (dSq < bestRipeDist)
                    {
                        bestRipeDist = dSq;
                        bestRipe = plot;
                    }
                }
                else if (plot.IsEmpty && canAffordSeed)
                {
                    if (dSq < bestEmptyDist)
                    {
                        bestEmptyDist = dSq;
                        bestEmpty = plot;
                    }
                }
            }

            return bestRipe != null ? bestRipe : bestEmpty;
        }

        /// <summary>Tarlada işçinin yapabileceği bir iş var mı? (Olgun = hasat, boş + besin yeterli = ekim.)</summary>
        public static bool PlotNeedsWork(FarmPlot plot)
        {
            if (plot == null) return false;
            if (plot.IsRipe) return true;
            if (!plot.IsEmpty) return false;
            return ResourceManager.Instance == null || ResourceManager.Instance.ForTeam(plot.OwnerId).CanAfford(0, SeedFoodCost, 0);
        }

        // =====================================================================
        // Birleşik zemin görseli (auto-tiling)
        // =====================================================================

        private enum StripOrientation { Single, Horizontal, Vertical }

        /// <summary>
        /// Değişen hücrenin satırındaki ve sütunundaki tüm bitişik tarlaların görselini yeniler.
        /// (Bir tarlanın yönü bulunduğu yatay / dikey şeridin uzunluğuna bağlı olduğundan tüm şerit etkilenir.)
        /// </summary>
        private void RefreshSoilAround(Vector2Int changed)
        {
            HashSet<Vector2Int> toRefresh = new HashSet<Vector2Int>();
            CollectRun(changed, Vector2Int.right, toRefresh);
            CollectRun(changed, Vector2Int.up, toRefresh);

            // Şeritteki her hücrenin dikey/yatay komşuları da yön değiştirmiş olabilir
            List<Vector2Int> seeds = new List<Vector2Int>(toRefresh);
            for (int i = 0; i < seeds.Count; i++)
            {
                CollectRun(seeds[i], Vector2Int.right, toRefresh);
                CollectRun(seeds[i], Vector2Int.up, toRefresh);
            }

            foreach (Vector2Int c in toRefresh)
            {
                if (plots.TryGetValue(c, out FarmPlot plot) && plot != null)
                {
                    plot.SetSoilSprite(PickSoilSprite(c), FallbackSoilColor);
                }
            }
        }

        private void CollectRun(Vector2Int cell, Vector2Int axis, HashSet<Vector2Int> into)
        {
            into.Add(cell);
            for (Vector2Int c = cell + axis; plots.ContainsKey(c); c += axis) into.Add(c);
            for (Vector2Int c = cell - axis; plots.ContainsKey(c); c -= axis) into.Add(c);
        }

        private int RunLength(Vector2Int cell, Vector2Int axis)
        {
            int len = 1;
            for (Vector2Int c = cell + axis; plots.ContainsKey(c); c += axis) len++;
            for (Vector2Int c = cell - axis; plots.ContainsKey(c); c -= axis) len++;
            return len;
        }

        /// <summary>
        /// Hücrenin şerit yönü: daha uzun olan bitişik şerit (eşitlikte yatay). Bloklar böylece paralel sıralar halinde çizilir.
        /// </summary>
        private StripOrientation GetOrientation(Vector2Int cell)
        {
            if (!plots.ContainsKey(cell)) return StripOrientation.Single;
            int h = RunLength(cell, Vector2Int.right);
            int v = RunLength(cell, Vector2Int.up);
            if (h <= 1 && v <= 1) return StripOrientation.Single;
            return h >= v ? StripOrientation.Horizontal : StripOrientation.Vertical;
        }

        private Sprite PickSoilSprite(Vector2Int cell)
        {
            if (visuals == null) return null;

            StripOrientation o = GetOrientation(cell);
            if (o == StripOrientation.Horizontal)
            {
                bool left = GetOrientation(cell + Vector2Int.left) == StripOrientation.Horizontal;
                bool right = GetOrientation(cell + Vector2Int.right) == StripOrientation.Horizontal;
                if (left && right) return visuals.soilHorizontalMiddle;
                if (right) return visuals.soilHorizontalLeft;
                if (left) return visuals.soilHorizontalRight;
            }
            else if (o == StripOrientation.Vertical)
            {
                bool up = GetOrientation(cell + Vector2Int.up) == StripOrientation.Vertical;
                bool down = GetOrientation(cell + Vector2Int.down) == StripOrientation.Vertical;
                if (up && down) return visuals.soilVerticalMiddle;
                if (down) return visuals.soilVerticalTop;
                if (up) return visuals.soilVerticalBottom;
            }

            return visuals.soilSingle;
        }

        /// <summary>Görsel bulunamadığında kullanılan 1x1 beyaz kare sprite.</summary>
        public static Sprite GetFallbackSquareSprite()
        {
            if (fallbackSquareSprite != null) return fallbackSquareSprite;

            Texture2D tex = new Texture2D(4, 4) { filterMode = FilterMode.Point };
            Color[] cols = new Color[16];
            for (int i = 0; i < cols.Length; i++) cols[i] = Color.white;
            tex.SetPixels(cols);
            tex.Apply();
            fallbackSquareSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            return fallbackSquareSprite;
        }
    }
}
