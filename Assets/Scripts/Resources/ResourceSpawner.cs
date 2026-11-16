using System;
using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using UnityEngine;

namespace RTS.Resources
{
    /// <summary>
    /// Deterministik kaynak dağılım kaydı (test edilebilir saf veri).
    /// </summary>
    public struct ResourceSpawnEntry
    {
        public int NodeId;
        public ResourceType Type;
        public Vector2Int Cell;
        public int InitialAmount;
    }

    /// <summary>
    /// Ortak int seed + System.Random ile tüm client'larda birebir aynı konumlarda
    /// kaynak düğümlerini üreten ve kalan miktarları Master Client yetkisiyle senkronlayan sınıf (FAZ 3, Kural 4 & 7).
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class ResourceSpawner : MonoBehaviourPun
    {
        public static ResourceSpawner Instance { get; private set; }

        [Header("Kaynak Prefabları (Assets/Prefabs/ResourceNodes)")]
        [SerializeField] private GameObject woodNodePrefab;
        [SerializeField] private GameObject foodNodePrefab;
        [SerializeField] private GameObject goldNodePrefab;

        [Header("Dağılım Sayıları")]
        [SerializeField] private int totalWoodNodes = 120;
        [SerializeField] private int totalFoodNodes = 20;
        [SerializeField] private int totalGoldNodes = 10;

        [Header("Başlangıç Çevresi Garanti Kaynaklar")]
        [SerializeField] private int guaranteedWoodPerBase = 8;
        [SerializeField] private int guaranteedFoodPerBase = 3;
        [SerializeField] private int guaranteedGoldPerBase = 1;

        [Header("Periyodik Kaynak Çıkış Ayarları (GameModeData ile Bağlı)")]
        [SerializeField, Min(1f)] private float spawnIntervalSeconds = 15f;
        [SerializeField, Min(0)] private int spawnAmountPerTick = 2;
        [SerializeField, Min(1)] private int maxActiveNodes = 150;

        [Header("Mesafe Kuralları ve Miktarlar")]
        [SerializeField] private int minDistanceFromStart = 4;
        [SerializeField] private int baseResourceMaxRadius = 8;
        [SerializeField] private int minSpacingBetweenResources = 2;
        // Düğüm miktarları ResourceNode.GetDefaultAmountForType ile belirlenir (eski *InitialAmount alanları kullanılmıyordu).

        private readonly Dictionary<int, ResourceNode> activeNodes = new Dictionary<int, ResourceNode>();

        /// <summary>
        /// Master Client: düğümden en son kaynak alan işçi ve zamanı. Bir kaynağı aynı anda yalnızca bir işçi toplar;
        /// başka bir işçinin isteği, son toplamadan <see cref="HarvestClaimWindowSeconds"/> geçmeden gelirse reddedilir
        /// (iki client'ın işçileri aynı kaynağa girdiğinde kaynak aynı anda iki kez toplanmasın).
        /// </summary>
        private readonly Dictionary<int, HarvestClaim> harvestClaims = new Dictionary<int, HarvestClaim>();

        private struct HarvestClaim
        {
            public int WorkerViewId;
            public float Time;
        }

        /// <summary>İşçinin toplama aralığından (WorkerData: 0.8 sn) kısa olmalı; aynı işçinin ardışık istekleri her zaman kabul edilir.</summary>
        public const float HarvestClaimWindowSeconds = 0.7f;

        private bool hasSpawned = false;
        private int lastUsedSeed = 0;
        private int nextRuntimeNodeId = 1000;
        private System.Random runtimeRng = new System.Random(12345);
        private Vector2Int cachedStartP1 = new Vector2Int(8, 8);
        private Vector2Int cachedStartP2 = new Vector2Int(55, 55);
        private float periodicSpawnTimer = 15f;
        private bool modeSettingsApplied = false;

        public IReadOnlyDictionary<int, ResourceNode> ActiveNodes => activeNodes;
        public bool HasSpawned => hasSpawned;
        public int LastUsedSeed => lastUsedSeed;
        public float SpawnIntervalSeconds => spawnIntervalSeconds;
        public int SpawnAmountPerTick => spawnAmountPerTick;
        public int MaxActiveNodes => maxActiveNodes;
        public int TotalWoodNodes => totalWoodNodes;
        public int TotalFoodNodes => totalFoodNodes;
        public int TotalGoldNodes => totalGoldNodes;

        private void Awake()
        {
            Instance = this;
            periodicSpawnTimer = spawnIntervalSeconds;

            // Tarım sistemi (FarmManager) bu objenin PhotonView'ını kullanarak RPC gönderir ve Game sahnesinde
            // bu objenin üzerinde hazır bulunur. Sahnede yoksa (çalışma zamanı otomatik kurulumu) yedek olarak eklenir.
            if (GetComponent<RTS.Farming.FarmManager>() == null)
            {
                gameObject.AddComponent<RTS.Farming.FarmManager>();
            }
        }

        private void Start()
        {
            if (!modeSettingsApplied && GameModeController.CurrentModeData != null)
            {
                ApplyModeSettings(GameModeController.CurrentModeData);
            }
        }

        private void Update()
        {
            if (!hasSpawned || spawnIntervalSeconds <= 0f || spawnAmountPerTick <= 0)
                return;

            // Kural 4: Yalnızca Master Client (veya OfflineMode) periyodik kaynak çıkışını tetikler
            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && !PhotonNetwork.IsMasterClient)
                return;

            periodicSpawnTimer -= Time.deltaTime;
            if (periodicSpawnTimer <= 0f)
            {
                periodicSpawnTimer = spawnIntervalSeconds;
                SpawnPeriodicNodesOnMaster();
            }
        }

        /// <summary>
        /// Aktif oyun modunun (GameModeData) kaynak çıkış sıklığı, tick başına adet,
        /// maksimum aktif düğüm ve başlangıç düğüm sayılarını spawner'a uygular.
        /// </summary>
        public void ApplyModeSettings(GameModeData modeData)
        {
            if (modeData == null)
                return;

            spawnIntervalSeconds = Mathf.Max(1f, modeData.spawnIntervalSeconds);
            spawnAmountPerTick = Mathf.Max(0, modeData.spawnAmountPerTick);
            maxActiveNodes = Mathf.Max(1, modeData.maxActiveNodes);

            if (modeData.initialWoodNodes > 0) totalWoodNodes = modeData.initialWoodNodes;
            if (modeData.initialFoodNodes > 0) totalFoodNodes = modeData.initialFoodNodes;
            if (modeData.initialGoldNodes > 0) totalGoldNodes = modeData.initialGoldNodes;

            if (modeData.guaranteedWoodNodes >= 0) guaranteedWoodPerBase = modeData.guaranteedWoodNodes;
            if (modeData.guaranteedFoodNodes >= 0) guaranteedFoodPerBase = modeData.guaranteedFoodNodes;
            if (modeData.guaranteedGoldNodes >= 0) guaranteedGoldPerBase = modeData.guaranteedGoldNodes;

            periodicSpawnTimer = spawnIntervalSeconds;
            modeSettingsApplied = true;
        }

        public void SetPrefabs(GameObject wood, GameObject food, GameObject gold)
        {
            woodNodePrefab = wood;
            foodNodePrefab = food;
            goldNodePrefab = gold;
        }

        /// <summary>
        /// GameBootstrap tarafından oda seed'i hazır olduğunda çağrılır.
        /// Tüm client'larda aynı seed ile çalışarak birebir aynı düğümleri oluşturur.
        /// </summary>
        public void SpawnResourcesWithSeed(int seed, Vector2Int startP1, Vector2Int startP2)
        {
            if (hasSpawned && lastUsedSeed == seed)
                return;

            if (!modeSettingsApplied && GameModeController.CurrentModeData != null)
            {
                ApplyModeSettings(GameModeController.CurrentModeData);
            }

            ClearExistingNodes();
            lastUsedSeed = seed;
            hasSpawned = true;
            cachedStartP1 = startP1;
            cachedStartP2 = startP2;
            runtimeRng = new System.Random(seed ^ 0x5A5A5A5A);
            periodicSpawnTimer = spawnIntervalSeconds;

            Vector2Int mapSize = GridManager.Instance != null ? GridManager.Instance.MapSize : new Vector2Int(64, 64);
            Func<Vector2Int, bool> walkableCheck = cell =>
                GridManager.Instance == null || GridManager.Instance.IsWalkable(cell);

            int effectiveMinDist = Mathf.Clamp(minDistanceFromStart, 3, 4);
            int effectiveMaxBaseRadius = Mathf.Clamp(baseResourceMaxRadius, 6, 8);
            int effectiveGuaranteedFood = Mathf.Max(1, guaranteedFoodPerBase);

            List<ResourceSpawnEntry> entries = GenerateDeterministicLayout(
                seed,
                mapSize,
                startP1,
                startP2,
                walkableCheck,
                totalWoodNodes,
                totalFoodNodes,
                totalGoldNodes,
                guaranteedWoodPerBase,
                effectiveGuaranteedFood,
                guaranteedGoldPerBase,
                effectiveMinDist,
                effectiveMaxBaseRadius,
                minSpacingBetweenResources,
                ResourceNode.GetDefaultAmountForType(ResourceType.Wood),
                ResourceNode.GetDefaultAmountForType(ResourceType.Food),
                ResourceNode.GetDefaultAmountForType(ResourceType.Gold));

            if (entries.Count > maxActiveNodes)
            {
                entries.RemoveRange(maxActiveNodes, entries.Count - maxActiveNodes);
            }

            int checksum = ComputeLayoutChecksum(entries);
            Debug.Log($"[ResourceSpawner] Seed={seed} ile {entries.Count} kaynak düğümü oluşturuldu. Deterministik Checksum={checksum}");

            nextRuntimeNodeId = entries.Count + 1;

            for (int i = 0; i < entries.Count; i++)
            {
                ResourceSpawnEntry entry = entries[i];
                SpawnNodeInstanceLocal(entry.NodeId, entry.Type, entry.Cell, entry.InitialAmount);
            }

            Physics2D.SyncTransforms();
        }

        private ResourceNode SpawnNodeInstanceLocal(int nodeId, ResourceType type, Vector2Int cell, int initialAmount)
        {
            GameObject prefab = GetPrefabForType(type);
            Vector2 worldPos = GridManager.Instance != null
                ? GridManager.Instance.CellToWorld(cell)
                : new Vector2(cell.x + 0.5f, cell.y + 0.5f);

            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, new Vector3(worldPos.x, worldPos.y, 0f), Quaternion.identity, transform);
            }
            else
            {
                go = new GameObject($"ResourceNode_{type}_{nodeId}");
                go.transform.SetParent(transform);
                go.transform.position = new Vector3(worldPos.x, worldPos.y, 0f);
                go.AddComponent<CircleCollider2D>().radius = 0.4f;
                go.AddComponent<ResourceNode>();
            }

            go.name = $"{type}_{nodeId}_({cell.x},{cell.y})";
            ResourceNode node = go.GetComponent<ResourceNode>();
            if (node == null) node = go.AddComponent<ResourceNode>();

            node.Initialize(nodeId, type, initialAmount, cell);
            activeNodes[nodeId] = node;

            if (GridManager.Instance != null)
            {
                GridManager.Instance.SetBlocked(cell, true);
            }

            return node;
        }

        /// <summary>
        /// Saf C# deterministik kaynak yerleşim algoritması. System.Random(seed) kullanır (Kural 7).
        /// Hem çalışma zamanında hem de EditMode testlerinde doğrudan çağrılabilir.
        /// </summary>
        public static List<ResourceSpawnEntry> GenerateDeterministicLayout(
            int seed,
            Vector2Int mapSize,
            Vector2Int startP1,
            Vector2Int startP2,
            Func<Vector2Int, bool> isTerrainWalkable,
            int totalWood = 120,
            int totalFood = 20,
            int totalGold = 10,
            int guaranteedWood = 8,
            int guaranteedFood = 1,
            int guaranteedGold = 1,
            int minDistFromBase = 5,
            int maxBaseRadius = 11,
            int minNodeSpacing = 2,
            int woodAmount = 200,
            int foodAmount = 300,
            int goldAmount = 500)
        {
            System.Random rng = new System.Random(seed);
            List<ResourceSpawnEntry> result = new List<ResourceSpawnEntry>(totalWood + totalFood + totalGold);
            HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();

            int nextId = 1;
            int woodPlaced = 0;
            int foodPlaced = 0;
            int goldPlaced = 0;

            bool IsCellValid(Vector2Int c, int spacing)
            {
                if (c.x < 1 || c.x >= mapSize.x - 1 || c.y < 1 || c.y >= mapSize.y - 1)
                    return false;

                // Başlangıç noktalarından minimum uzaklık (TownCenter + başlangıç birimleri için alan)
                if (Mathf.Max(Mathf.Abs(c.x - startP1.x), Mathf.Abs(c.y - startP1.y)) < minDistFromBase)
                    return false;
                if (Mathf.Max(Mathf.Abs(c.x - startP2.x), Mathf.Abs(c.y - startP2.y)) < minDistFromBase)
                    return false;

                if (isTerrainWalkable != null && !isTerrainWalkable(c))
                    return false;

                // Kaynaklar arası minimum aralık kontrolü
                for (int dx = -spacing + 1; dx <= spacing - 1; dx++)
                {
                    for (int dy = -spacing + 1; dy <= spacing - 1; dy++)
                    {
                        if (occupied.Contains(new Vector2Int(c.x + dx, c.y + dy)))
                            return false;
                    }
                }

                return true;
            }

            void PlaceAroundBase(Vector2Int baseCell, ResourceType type, int count, int amount)
            {
                List<Vector2Int> candidates = new List<Vector2Int>();
                for (int dx = -maxBaseRadius; dx <= maxBaseRadius; dx++)
                {
                    for (int dy = -maxBaseRadius; dy <= maxBaseRadius; dy++)
                    {
                        int chebyshev = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
                        if (chebyshev < minDistFromBase || chebyshev > maxBaseRadius)
                            continue;
                        candidates.Add(new Vector2Int(baseCell.x + dx, baseCell.y + dy));
                    }
                }

                // Deterministik Fisher-Yates karıştırma
                for (int i = candidates.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    Vector2Int tmp = candidates[i];
                    candidates[i] = candidates[j];
                    candidates[j] = tmp;
                }

                int placed = 0;
                for (int i = 0; i < candidates.Count && placed < count; i++)
                {
                    Vector2Int c = candidates[i];
                    if (IsCellValid(c, minNodeSpacing))
                    {
                        occupied.Add(c);
                        result.Add(new ResourceSpawnEntry
                        {
                            NodeId = nextId++,
                            Type = type,
                            Cell = c,
                            InitialAmount = amount
                        });
                        placed++;
                    }
                }
            }

            // 1. Her iki oyuncunun başlangıç üssü çevresinde garanti kaynaklar (8 ağaç + 1 çalı + 1 altın)
            PlaceAroundBase(startP1, ResourceType.Wood, guaranteedWood, woodAmount);
            PlaceAroundBase(startP1, ResourceType.Food, guaranteedFood, foodAmount);
            PlaceAroundBase(startP1, ResourceType.Gold, guaranteedGold, goldAmount);

            PlaceAroundBase(startP2, ResourceType.Wood, guaranteedWood, woodAmount);
            PlaceAroundBase(startP2, ResourceType.Food, guaranteedFood, foodAmount);
            PlaceAroundBase(startP2, ResourceType.Gold, guaranteedGold, goldAmount);

            for (int i = 0; i < result.Count; i++)
            {
                if (result[i].Type == ResourceType.Wood) woodPlaced++;
                else if (result[i].Type == ResourceType.Food) foodPlaced++;
                else if (result[i].Type == ResourceType.Gold) goldPlaced++;
            }

            // 2. Geriye kalan kaynakları harita geneline deterministik olarak dağıt
            void PlaceGlobal(ResourceType type, int remainingToPlace, int amount)
            {
                int attempts = 0;
                int maxAttempts = remainingToPlace * 80;
                int spacing = minNodeSpacing;

                while (remainingToPlace > 0 && attempts < maxAttempts)
                {
                    attempts++;
                    // Çok yoğun haritalarda son birkaç ağaç için gerekirse aralığı 1'e esnet
                    if (attempts > maxAttempts / 2) spacing = 1;

                    Vector2Int c = new Vector2Int(rng.Next(2, mapSize.x - 2), rng.Next(2, mapSize.y - 2));
                    if (IsCellValid(c, spacing))
                    {
                        occupied.Add(c);
                        result.Add(new ResourceSpawnEntry
                        {
                            NodeId = nextId++,
                            Type = type,
                            Cell = c,
                            InitialAmount = amount
                        });
                        remainingToPlace--;
                    }
                }
            }

            PlaceGlobal(ResourceType.Gold, Mathf.Max(0, totalGold - goldPlaced), goldAmount);
            PlaceGlobal(ResourceType.Food, Mathf.Max(0, totalFood - foodPlaced), foodAmount);
            PlaceGlobal(ResourceType.Wood, Mathf.Max(0, totalWood - woodPlaced), woodAmount);

            return result;
        }

        public static int ComputeLayoutChecksum(List<ResourceSpawnEntry> entries)
        {
            unchecked
            {
                int hash = 17;
                for (int i = 0; i < entries.Count; i++)
                {
                    hash = hash * 31 + entries[i].NodeId;
                    hash = hash * 31 + (int)entries[i].Type;
                    hash = hash * 31 + entries[i].Cell.x;
                    hash = hash * 31 + entries[i].Cell.y;
                }
                return hash;
            }
        }

        /// <summary>
        /// Bir işçi (WorkerGatherer) kaynak toplamak istediğinde çağrılır.
        /// Kural 4 gereği toplama isteği Master Client'a RPC ile iletilir.
        /// </summary>
        public void RequestHarvestFromNode(int nodeId, int requestedAmount, int workerPhotonViewId)
        {
            if (requestedAmount <= 0) return;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
            {
                photonView.RPC(nameof(RPC_RequestHarvestOnMaster), RpcTarget.MasterClient, nodeId, requestedAmount, workerPhotonViewId);
            }
            else
            {
                // OfflineMode veya tek oyunculu testte doğrudan Master mantığını çalıştır
                RPC_RequestHarvestOnMaster(nodeId, requestedAmount, workerPhotonViewId);
            }
        }

        /// <summary>
        /// [PunRPC] Yalnızca Master Client üzerinde çalışır (Kural 4).
        /// Kaynak düğümünün kalan miktarını kontrol eder, düşer ve yeni miktarı tüm client'lara yayar.
        /// </summary>
        [PunRPC]
        private void RPC_RequestHarvestOnMaster(int nodeId, int requestedAmount, int workerPhotonViewId)
        {
            if (PhotonNetwork.InRoom && !PhotonNetwork.IsMasterClient)
                return;

            if (!activeNodes.TryGetValue(nodeId, out ResourceNode node) || node == null || node.IsDepleted)
                return;

            // Kaynak şu anda başka bir işçi tarafından toplanıyor: istek reddedilir (işçi bekler veya başka kaynağa geçer)
            if (!TryClaimHarvest(nodeId, workerPhotonViewId, Time.time))
                return;

            int harvested = Mathf.Min(requestedAmount, node.RemainingAmount);
            int newRemaining = node.RemainingAmount - harvested;

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
            {
                photonView.RPC(nameof(RPC_SyncNodeAmount), RpcTarget.All, nodeId, newRemaining, harvested, workerPhotonViewId);
            }
            else
            {
                RPC_SyncNodeAmount(nodeId, newRemaining, harvested, workerPhotonViewId);
            }
        }

        /// <summary>
        /// Master Client: işçi bu düğümden şimdi kaynak alabilir mi? Aynı işçi her zaman alır; başka bir işçi ancak
        /// düğümün son toplanmasından <see cref="HarvestClaimWindowSeconds"/> sonra alır. Kabul edilirse sahiplik kaydedilir.
        /// </summary>
        public bool TryClaimHarvest(int nodeId, int workerPhotonViewId, float now)
        {
            if (harvestClaims.TryGetValue(nodeId, out HarvestClaim claim) &&
                claim.WorkerViewId != workerPhotonViewId &&
                now - claim.Time < HarvestClaimWindowSeconds)
            {
                return false;
            }

            harvestClaims[nodeId] = new HarvestClaim { WorkerViewId = workerPhotonViewId, Time = now };
            return true;
        }

        private void SpawnPeriodicNodesOnMaster()
        {
            for (int i = 0; i < spawnAmountPerTick; i++)
            {
                if (activeNodes.Count >= maxActiveNodes)
                    break;

                SpawnReplacementNodeOnMaster();
            }
        }

        private void SpawnReplacementNodeOnMaster()
        {
            if (activeNodes.Count >= maxActiveNodes)
                return;
            if (runtimeRng == null)
                runtimeRng = new System.Random(Environment.TickCount);

            // Ağırlıklı olasılık: %45 Wood (Odun), %40 Food (Besin), %15 Gold (Altın)
            int roll = runtimeRng.Next(100);
            ResourceType newType;
            if (roll < 45)
                newType = ResourceType.Wood;
            else if (roll < 85)
                newType = ResourceType.Food;
            else
                newType = ResourceType.Gold;

            if (!TryFindRandomRespawnCell(out Vector2Int spawnCell))
                return;

            int newId = ++nextRuntimeNodeId;
            int initialAmount = ResourceNode.GetDefaultAmountForType(newType);

            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
            {
                photonView.RPC(nameof(RPC_SpawnSingleNode), RpcTarget.All, newId, (int)newType, spawnCell.x, spawnCell.y, initialAmount);
            }
            else
            {
                RPC_SpawnSingleNode(newId, (int)newType, spawnCell.x, spawnCell.y, initialAmount);
            }
        }

        private bool TryFindRandomRespawnCell(out Vector2Int resultCell)
        {
            Vector2Int mapSize = GridManager.Instance != null ? GridManager.Instance.MapSize : new Vector2Int(64, 64);

            for (int attempt = 0; attempt < 120; attempt++)
            {
                Vector2Int candidate;

                // İlk denemelerin yarısında oyuncu üslerine nispeten yakın (4..16 hücre) noktaları dene ki
                // oyuncu yeni çıkan kaynakları haritada kolayca görüp toplayabilsin; diğer yarısında tüm haritayı dene
                if (attempt < 50 && runtimeRng.Next(100) < 55)
                {
                    Vector2Int baseCenter = (runtimeRng.Next(2) == 0) ? cachedStartP1 : cachedStartP2;
                    int dx = runtimeRng.Next(-14, 15);
                    int dy = runtimeRng.Next(-14, 15);
                    candidate = new Vector2Int(
                        Mathf.Clamp(baseCenter.x + dx, 2, mapSize.x - 3),
                        Mathf.Clamp(baseCenter.y + dy, 2, mapSize.y - 3));
                }
                else
                {
                    candidate = new Vector2Int(
                        runtimeRng.Next(2, mapSize.x - 2),
                        runtimeRng.Next(2, mapSize.y - 2));
                }

                // Başlangıç Town Center noktalarının hemen üstüne doğmasın
                if (Mathf.Max(Mathf.Abs(candidate.x - cachedStartP1.x), Mathf.Abs(candidate.y - cachedStartP1.y)) < 4)
                    continue;
                if (Mathf.Max(Mathf.Abs(candidate.x - cachedStartP2.x), Mathf.Abs(candidate.y - cachedStartP2.y)) < 4)
                    continue;

                if (GridManager.Instance != null && !GridManager.Instance.IsWalkable(candidate))
                    continue;

                // Tarlaların üzerine (yürünebilir zemin olsalar da) yeni kaynak doğmasın
                if (RTS.Farming.FarmManager.Instance != null && RTS.Farming.FarmManager.Instance.HasPlot(candidate))
                    continue;

                // Hücrede başka bir birim veya kaynak var mı kontrol et
                Vector2 worldPos = GridManager.Instance != null
                    ? GridManager.Instance.CellToWorld(candidate)
                    : new Vector2(candidate.x + 0.5f, candidate.y + 0.5f);

                if (Physics2D.OverlapCircle(worldPos, 0.45f) != null)
                    continue;

                resultCell = candidate;
                return true;
            }

            resultCell = Vector2Int.zero;
            return false;
        }

        [PunRPC]
        private void RPC_SpawnSingleNode(int nodeId, int resourceTypeInt, int cellX, int cellY, int initialAmount)
        {
            if (activeNodes.ContainsKey(nodeId))
                return;

            if (nodeId >= nextRuntimeNodeId)
                nextRuntimeNodeId = nodeId + 1;

            ResourceType type = (ResourceType)resourceTypeInt;
            Vector2Int cell = new Vector2Int(cellX, cellY);
            SpawnNodeInstanceLocal(nodeId, type, cell, initialAmount);
            Physics2D.SyncTransforms();
        }

        /// <summary>
        /// [PunRPC] Master Client tarafından tetiklenir ve odadaki TÜM client'larda (RpcTarget.All) çalışır.
        /// Düğümün kalan miktarını günceller, sıfırlandıysa düğümü yok eder ve toplayan işçiye miktarı teslim eder.
        /// </summary>
        [PunRPC]
        private void RPC_SyncNodeAmount(int nodeId, int newRemaining, int harvestedAmount, int workerPhotonViewId)
        {
            if (activeNodes.TryGetValue(nodeId, out ResourceNode node) && node != null)
            {
                node.SetRemainingAmount(newRemaining);
                if (newRemaining <= 0)
                {
                    activeNodes.Remove(nodeId);
                    harvestClaims.Remove(nodeId);
                }
            }

            // Toplayan işçinin sahibi olan client'ta işçinin taşıdığı kaynağa ekle
            PhotonView workerPv = PhotonView.Find(workerPhotonViewId);
            if (workerPv != null)
            {
                RTS.Units.Unit u = workerPv.GetComponent<RTS.Units.Unit>();
                bool isOwner = (u != null && u.IsMine) || workerPv.IsMine;
                if (isOwner)
                {
                    RTS.Units.WorkerGatherer gatherer = workerPv.GetComponent<RTS.Units.WorkerGatherer>();
                    if (gatherer != null)
                    {
                        gatherer.OnHarvestConfirmed(harvestedAmount);
                    }
                }
            }
        }

        /// <summary>
        /// Belirli bir türe ait ve verilen dünya konumuna en yakın tükenmemiş kaynak düğümünü bulur.
        /// </summary>
        public ResourceNode FindNearestNode(ResourceType type, Vector2 worldPos, float maxSearchDistance = 20f)
        {
            ResourceNode nearest = null;
            float bestDistSq = maxSearchDistance * maxSearchDistance;

            foreach (KeyValuePair<int, ResourceNode> kvp in activeNodes)
            {
                ResourceNode node = kvp.Value;
                if (node == null || node.IsDepleted || node.ResourceType != type)
                    continue;

                float dSq = ((Vector2)node.transform.position - worldPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearest = node;
                }
            }

            return nearest;
        }

        private GameObject GetPrefabForType(ResourceType type)
        {
            switch (type)
            {
                case ResourceType.Wood: return woodNodePrefab;
                case ResourceType.Food: return foodNodePrefab;
                case ResourceType.Gold: return goldNodePrefab;
                default: return woodNodePrefab;
            }
        }

        private void ClearExistingNodes()
        {
            foreach (KeyValuePair<int, ResourceNode> kvp in activeNodes)
            {
                if (kvp.Value != null)
                {
                    if (GridManager.Instance != null)
                        GridManager.Instance.SetBlocked(kvp.Value.GridCell, false);
                    Destroy(kvp.Value.gameObject);
                }
            }
            activeNodes.Clear();
            harvestClaims.Clear();
        }
    }
}

