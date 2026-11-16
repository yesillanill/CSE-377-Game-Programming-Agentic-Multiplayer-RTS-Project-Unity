using System.Collections.Generic;
using Photon.Pun;
using RTS.Buildings;
using RTS.Core;
using RTS.Resources;
using RTS.Units;
using UnityEngine;

namespace RTS.Networking
{
    /// <summary>
    /// Oyun başladığında yerel oyuncunun ActorNumber kimliğine (1 veya 2) göre
    /// StartPoint_P1 veya StartPoint_P2 çevresinde 1 TownCenter + 3 Worker + 2 Spearman
    /// oluşturan ve kamerayı üsse odaklayan sınıf (FAZ 1, Kural 1 & Kural 5).
    /// </summary>
    public class PlayerSpawner : MonoBehaviour
    {
        public static PlayerSpawner Instance { get; private set; }

        [Header("Başlangıç Noktaları")]
        [SerializeField] private Transform startPointP1;
        [SerializeField] private Transform startPointP2;

        [Header("Başlangıç Birim Sayıları (FAZ 1)")]
        [SerializeField] private int initialWorkerCount = 3;
        [SerializeField] private int initialSpearmanCount = 2;

        private bool hasSpawnedLocalPlayer = false;

        private void Awake()
        {
            Instance = this;
            AutoFindStartPoints();
        }

        public void SetStartPoints(Transform p1, Transform p2)
        {
            startPointP1 = p1;
            startPointP2 = p2;
        }

        private void AutoFindStartPoints()
        {
            if (startPointP1 == null)
            {
                GameObject go1 = GameObject.Find("StartPoint_P1");
                if (go1 != null) startPointP1 = go1.transform;
            }
            if (startPointP2 == null)
            {
                GameObject go2 = GameObject.Find("StartPoint_P2");
                if (go2 != null) startPointP2 = go2.transform;
            }
        }

        /// <summary>
        /// Oyuncu sırasına (slot 1 / slot 2) göre başlangıç hücresini döndürür.
        /// ActorNumber değil slot verilmelidir (bkz. <see cref="PlayerSlots"/>).
        /// </summary>
        public Vector2Int GetStartCell(int playerSlot)
        {
            AutoFindStartPoints();
            Transform targetTr = (playerSlot == 2) ? startPointP2 : startPointP1;

            if (targetTr != null)
            {
                if (GridManager.Instance != null)
                    return GridManager.Instance.WorldToCell(targetTr.position);
                return new Vector2Int(Mathf.FloorToInt(targetTr.position.x), Mathf.FloorToInt(targetTr.position.y));
            }

            return (playerSlot == 2) ? new Vector2Int(55, 55) : new Vector2Int(8, 8);
        }

        /// <summary>
        /// GameBootstrap tarafından çağrılır. Yerel oyuncunun başlangıç TownCenter ve 5 birimini üretir.
        /// </summary>
        public void SpawnLocalPlayerInitialEntities()
        {
            if (hasSpawnedLocalPlayer) return;
            hasSpawnedLocalPlayer = true;

            int actorNumber = ResourceManager.LocalPlayerActorNumber;
            int slot = PlayerSlots.GetSlot(actorNumber);
            SpawnTeamInitialEntities(actorNumber, slot == 2 ? 2 : 1, isLocalPlayer: true);
        }

        private readonly HashSet<int> spawnedTeams = new HashSet<int>();

        /// <summary>
        /// Bir takımın başlangıç TownCenter + Worker + Spearman birimlerini verilen başlangıç noktasında üretir.
        /// VsAI: GameBootstrap bot takımı (2) için slot 2 ile çağırır; sahiplik InstantiationData[0] = takım ile verilir.
        /// Seçim ve kamera odağı yalnızca yerel oyuncu için yapılır.
        /// </summary>
        public void SpawnTeamInitialEntities(int actorNumber, int slot, bool isLocalPlayer)
        {
            if (!spawnedTeams.Add(actorNumber)) return;
            Vector2Int baseCell = GetStartCell(slot == 2 ? 2 : 1);

            if (GridManager.Instance != null)
            {
                baseCell = GridManager.Instance.GetNearestWalkable(baseCell, 8);
            }

            // 1. TownCenter (3x3 footprint) oluştur
            Vector2Int tcFootprint = new Vector2Int(3, 3);
            BuildingData tcData = ResourceManager.Instance != null
                ? ResourceManager.Instance.GetBuildingData(BuildingType.TownCenter)
                : null;
            if (tcData != null) tcFootprint = tcData.footprint;

            Vector2Int tcOriginCell = new Vector2Int(baseCell.x - tcFootprint.x / 2, baseCell.y - tcFootprint.y / 2);
            Vector2 tcWorldCenter = new Vector2(
                tcOriginCell.x + tcFootprint.x * 0.5f,
                tcOriginCell.y + tcFootprint.y * 0.5f);

            SpawnBuildingNetworkOrLocal("Buildings/TownCenter", tcWorldCenter, actorNumber, tcOriginCell, tcData);

            if (GridManager.Instance != null)
            {
                GridManager.Instance.SetFootprintBlocked(tcOriginCell, tcFootprint, true);
            }

            // 2. TownCenter etrafındaki boş yürünebilir hücreleri bul ve 3 Worker + 2 Spearman doğur
            List<Vector2Int> spawnCells = CollectFreeCellsAroundFootprint(tcOriginCell, tcFootprint, initialWorkerCount + initialSpearmanCount);
            List<Unit> spawnedWorkers = new List<Unit>(initialWorkerCount);

            int cellIdx = 0;
            for (int i = 0; i < initialWorkerCount; i++)
            {
                Vector2Int c = spawnCells[cellIdx++];
                Vector2 pos = GridManager.Instance != null ? GridManager.Instance.CellToWorld(c) : new Vector2(c.x + 0.5f, c.y + 0.5f);
                Unit w = SpawnUnitNetworkOrLocal("Units/Worker", pos, actorNumber);
                if (w != null) spawnedWorkers.Add(w);
            }

            for (int i = 0; i < initialSpearmanCount; i++)
            {
                Vector2Int c = spawnCells[cellIdx++];
                Vector2 pos = GridManager.Instance != null ? GridManager.Instance.CellToWorld(c) : new Vector2(c.x + 0.5f, c.y + 0.5f);
                SpawnUnitNetworkOrLocal("Units/Spearman", pos, actorNumber);
            }

            Physics2D.SyncTransforms();

            if (!isLocalPlayer) return; // bot: seçim / kamera yok

            // 3. Başlangıçta işçileri otomatik seç ki oyuncu hemen hareket veya kaynak toplama komutu verebilsin
            if (SelectionManager.Instance != null && spawnedWorkers.Count > 0)
            {
                SelectionManager.Instance.SelectUnits(spawnedWorkers);
            }

            // 4. Kamerayı yerel oyuncunun kendi üssüne odakla
            if (CameraController.Instance != null)
            {
                CameraController.Instance.FocusOn(tcWorldCenter);
            }
        }

        private List<Vector2Int> CollectFreeCellsAroundFootprint(Vector2Int bottomLeft, Vector2Int footprint, int neededCount)
        {
            List<Vector2Int> result = new List<Vector2Int>(neededCount);

            for (int expand = 1; expand <= 6 && result.Count < neededCount; expand++)
            {
                for (int x = bottomLeft.x - expand; x < bottomLeft.x + footprint.x + expand && result.Count < neededCount; x++)
                {
                    for (int y = bottomLeft.y - expand; y < bottomLeft.y + footprint.y + expand && result.Count < neededCount; y++)
                    {
                        bool insideFootprint = x >= bottomLeft.x && x < bottomLeft.x + footprint.x &&
                                               y >= bottomLeft.y && y < bottomLeft.y + footprint.y;
                        if (insideFootprint) continue;

                        Vector2Int c = new Vector2Int(x, y);
                        bool walkable = GridManager.Instance == null || GridManager.Instance.IsWalkable(c);
                        if (walkable && !result.Contains(c))
                        {
                            result.Add(c);
                        }
                    }
                }
            }

            while (result.Count < neededCount)
            {
                result.Add(new Vector2Int(bottomLeft.x - 1, bottomLeft.y - 1 - result.Count));
            }

            return result;
        }

        private void SpawnBuildingNetworkOrLocal(
            string resourcePath,
            Vector2 worldPos,
            int ownerActorId,
            Vector2Int bottomLeftCell,
            BuildingData data)
        {
            if (PhotonNetwork.InRoom)
            {
                PhotonNetwork.Instantiate(
                    resourcePath,
                    new Vector3(worldPos.x, worldPos.y, 0f),
                    Quaternion.identity,
                    0,
                    new object[] { ownerActorId, true, bottomLeftCell.x, bottomLeftCell.y });
            }
            else
            {
                GameObject prefab = UnityEngine.Resources.Load<GameObject>(resourcePath);
                if (prefab != null)
                {
                    GameObject go = Instantiate(prefab, new Vector3(worldPos.x, worldPos.y, 0f), Quaternion.identity);
                    Building b = go.GetComponent<Building>();
                    if (b != null) b.InitializeForTest(data, ownerActorId, bottomLeftCell, constructed: true);
                }
            }
        }

        private Unit SpawnUnitNetworkOrLocal(string resourcePath, Vector2 worldPos, int ownerActorId)
        {
            GameObject spawnedGo = null;
            if (PhotonNetwork.InRoom)
            {
                spawnedGo = PhotonNetwork.Instantiate(
                    resourcePath,
                    new Vector3(worldPos.x, worldPos.y, 0f),
                    Quaternion.identity,
                    0,
                    new object[] { ownerActorId });
            }
            else
            {
                GameObject prefab = UnityEngine.Resources.Load<GameObject>(resourcePath);
                if (prefab != null)
                {
                    spawnedGo = Instantiate(prefab, new Vector3(worldPos.x, worldPos.y, 0f), Quaternion.identity);
                }
            }

            if (spawnedGo != null)
            {
                Unit u = spawnedGo.GetComponent<Unit>();
                if (u != null)
                {
                    u.SetOwnerImmediate(ownerActorId);
                    return u;
                }
            }
            return null;
        }
    }
}

