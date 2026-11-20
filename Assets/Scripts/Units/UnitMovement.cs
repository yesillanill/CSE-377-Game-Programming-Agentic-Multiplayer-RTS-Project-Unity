using System.Collections.Generic;
using Photon.Pun;
using RTS.Core;
using UnityEngine;

namespace RTS.Units
{
    /// <summary>
    /// Birimin A* yolunu takip ederek hücre merkezleri boyunca ilerlemesini sağlar (FAZ 2).
    /// Kural 4 gereği yalnızca sahibi olan client (IsMine) hareketi simüle eder;
    /// diğer client'lar konumu PhotonTransformView üzerinden alır.
    /// Yön yönetimi (FlipX veya RotateToMovement) yalnızca Visual alt objesini etkiler;
    /// kök obje, collider, sağlık barı, seçim halkası ve PhotonTransformView asla dönmez.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class UnitMovement : MonoBehaviourPun
    {
        [Header("Görsel Yön (Facing) Ayarları")]
        [SerializeField] private Transform visualTransform;
        [SerializeField] private FacingMode facingMode = FacingMode.FlipX;
        [SerializeField] private float spriteForwardAngleOffset = 0f;
        [SerializeField, Min(30f)] private float rotationSpeedDegreesPerSecond = 540f;

        private Unit unit;
        private readonly List<Vector2Int> currentPath = new List<Vector2Int>();
        private int pathIndex = 0;
        private Vector2Int currentTargetCell;
        private bool isMoving = false;

        private float currentFacingAngle = 0f;
        private float targetFacingAngle = 0f;
        private bool hasFacingAngle = false;
        private Vector3 lastObservedPosition;
        private bool hasObservedPosition = false;

        // Birimlerin aynı hedef hücreye üst üste binmesini önleyen statik hücre rezervasyon tablosu
        private static readonly Dictionary<Vector2Int, UnitMovement> reservedTargetCells =
            new Dictionary<Vector2Int, UnitMovement>();
        private Vector2Int? myReservedCell = null;

        public bool IsMoving => isMoving;
        public Vector2Int CurrentTargetCell => currentTargetCell;
        public Transform VisualTransform => visualTransform;
        public FacingMode CurrentFacingMode => facingMode;
        public float SpriteForwardAngleOffset => spriteForwardAngleOffset;
        public float RotationSpeedDegreesPerSecond
        {
            get => rotationSpeedDegreesPerSecond;
            set => rotationSpeedDegreesPerSecond = Mathf.Max(30f, value);
        }
        public float CurrentFacingAngle => currentFacingAngle;
        public float TargetFacingAngle => targetFacingAngle;

        private void Awake()
        {
            unit = GetComponent<Unit>();
            EnsureVisualBinding();
            lastObservedPosition = transform.position;
            hasObservedPosition = true;
        }

        private void OnDestroy()
        {
            ReleaseReservation();
        }

        private void Update()
        {
            if (unit == null || !unit.IsAlive)
                return;

            // Uzaktaki istemci (remote client): konumu PhotonTransformView günceller;
            // hareket deltasından yönü hesapla (ekstra RPC kullanılmaz).
            if (!unit.HasAuthority) // VsAI: bot birimleri de bu makinede simüle edilir
            {
                TickRemoteMovementFacing(Time.deltaTime);
                return;
            }

            if (isMoving && pathIndex < currentPath.Count)
            {
                Vector2Int nextCell = currentPath[pathIndex];

                // Yol üzerindeki sonraki hücre dinamik olarak kapandıysa yolu yeniden hesapla
                if (GridManager.Instance != null && !GridManager.Instance.IsWalkable(nextCell) && pathIndex < currentPath.Count - 1)
                {
                    RecalculatePath(currentTargetCell);
                    if (!isMoving || pathIndex >= currentPath.Count)
                    {
                        TickVisualRotation(Time.deltaTime);
                        return;
                    }
                    nextCell = currentPath[pathIndex];
                }

                Vector2 targetWorld = GridManager.Instance != null
                    ? GridManager.Instance.CellToWorld(nextCell)
                    : new Vector2(nextCell.x + 0.5f, nextCell.y + 0.5f);

                Vector2 currentPos = transform.position;
                Vector2 delta = targetWorld - currentPos;

                if (delta.sqrMagnitude > 0.0001f)
                {
                    FaceTowards(delta);
                }

                float speed = unit.Data != null ? unit.Data.moveSpeed : 2.5f;
                float step = speed * Time.deltaTime;

                if (delta.magnitude <= step)
                {
                    transform.position = new Vector3(targetWorld.x, targetWorld.y, 0f);
                    pathIndex++;

                    if (pathIndex >= currentPath.Count)
                    {
                        StopMoving(setIdleState: unit.State == UnitState.Moving);
                    }
                }
                else
                {
                    Vector2 nextPos = currentPos + delta.normalized * step;
                    transform.position = new Vector3(nextPos.x, nextPos.y, 0f);
                }
            }

            TickVisualRotation(Time.deltaTime);
        }

        private void TickRemoteMovementFacing(float deltaTime)
        {
            if (!hasObservedPosition)
            {
                lastObservedPosition = transform.position;
                hasObservedPosition = true;
                return;
            }

            Vector2 delta = (Vector2)(transform.position - lastObservedPosition);
            lastObservedPosition = transform.position;

            // Küçük ağ titreşimlerini (jitter) yok say; anlamlı hareket varsa yönü güncelle
            if (delta.sqrMagnitude >= 0.000025f)
            {
                FaceTowards(delta);
            }

            TickVisualRotation(deltaTime);
        }

        /// <summary>
        /// ThemeApplier veya testler tarafından birimin yön modunu (FlipX / RotateToMovement) ve
        /// varsayılan ileri açı ofsetini yapılandırmak için çağrılır.
        /// </summary>
        public void ConfigureFacing(FacingMode mode, float forwardAngleOffset = 0f, Transform customVisual = null)
        {
            facingMode = mode;
            spriteForwardAngleOffset = forwardAngleOffset;
            if (customVisual != null)
            {
                visualTransform = customVisual;
            }

            EnsureVisualBinding();

            if (facingMode == FacingMode.FlipX)
            {
                if (visualTransform != null && visualTransform != transform)
                {
                    visualTransform.localRotation = Quaternion.identity;
                }
                currentFacingAngle = 0f;
                targetFacingAngle = 0f;
                hasFacingAngle = false;
            }
            else
            {
                SpriteRenderer sr = GetVisualSpriteRenderer();
                if (sr != null)
                {
                    sr.flipX = false;
                }
                if (visualTransform != null && visualTransform != transform)
                {
                    currentFacingAngle = NormalizeAngle180(visualTransform.localEulerAngles.z);
                }
            }
        }

        /// <summary>
        /// Birimin görselini verilen dünya yön vektörüne çevirir.
        /// FlipX modunda yatay flip uygular; RotateToMovement modunda yalnızca Visual alt objesinin
        /// hedef Z açısını günceller (veya immediate=true ise anında döndürür).
        /// </summary>
        public void FaceTowards(Vector2 worldDirection, bool immediate = false)
        {
            if (worldDirection.sqrMagnitude < 0.000001f)
            {
                return;
            }

            EnsureVisualBinding();

            if (facingMode == FacingMode.FlipX)
            {
                if (visualTransform != null && visualTransform != transform && visualTransform.localRotation != Quaternion.identity)
                {
                    visualTransform.localRotation = Quaternion.identity;
                }

                SpriteRenderer sr = GetVisualSpriteRenderer();
                if (sr != null && Mathf.Abs(worldDirection.x) > 0.02f)
                {
                    sr.flipX = worldDirection.x < 0f;
                }
            }
            else
            {
                SpriteRenderer sr = GetVisualSpriteRenderer();
                if (sr != null && sr.flipX)
                {
                    sr.flipX = false;
                }

                targetFacingAngle = CalculateTargetFacingAngle(worldDirection, spriteForwardAngleOffset);
                if (!hasFacingAngle || immediate)
                {
                    currentFacingAngle = targetFacingAngle;
                    hasFacingAngle = true;
                    ApplyAngleToVisualOnly(currentFacingAngle);
                }
            }
        }

        /// <summary>
        /// Görsel verilen dünya yönüne (tolerans dahilinde) dönmüş mü? FlipX modunda her zaman true.
        /// Sci-Fi tankı namlusu hedefe dönmeden roket ateşlemesin diye kullanılır.
        /// </summary>
        public bool IsFacingWithin(Vector2 worldDirection, float toleranceDegrees)
        {
            if (facingMode != FacingMode.RotateToMovement || worldDirection.sqrMagnitude < 0.000001f)
            {
                return true;
            }

            if (!hasFacingAngle)
            {
                return false;
            }

            float desired = CalculateTargetFacingAngle(worldDirection, spriteForwardAngleOffset);
            return Mathf.Abs(Mathf.DeltaAngle(currentFacingAngle, desired)) <= toleranceDegrees;
        }

        /// <summary>Görselin şu an baktığı dünya yönü (RotateToMovement'ta Visual açısı, FlipX'te sağ/sol).</summary>
        public Vector2 GetFacingDirection()
        {
            if (facingMode == FacingMode.RotateToMovement && hasFacingAngle)
            {
                float rad = (currentFacingAngle - spriteForwardAngleOffset) * Mathf.Deg2Rad;
                return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            }

            SpriteRenderer sr = GetVisualSpriteRenderer();
            return sr != null && sr.flipX ? Vector2.left : Vector2.right;
        }

        /// <summary>
        /// RotateToMovement modunda Visual alt objesini hedef açıya doğru yumuşakça döndürür.
        /// Birim durduğunda son baktığı açıyı korur; kök obje (transform) asla döndürülmez.
        /// </summary>
        public void TickVisualRotation(float deltaTime)
        {
            // Kök objenin rotasyonu her zaman sıfır kalmalı (collider, healthbar, selection ring etkilenmez)
            if (transform.localRotation != Quaternion.identity)
            {
                transform.localRotation = Quaternion.identity;
            }

            if (facingMode != FacingMode.RotateToMovement)
            {
                if (visualTransform != null && visualTransform != transform && visualTransform.localRotation != Quaternion.identity)
                {
                    visualTransform.localRotation = Quaternion.identity;
                }
                return;
            }

            if (!hasFacingAngle)
            {
                return;
            }

            currentFacingAngle = StepFacingAngle(currentFacingAngle, targetFacingAngle, rotationSpeedDegreesPerSecond, deltaTime);
            ApplyAngleToVisualOnly(currentFacingAngle);
        }

        private void ApplyAngleToVisualOnly(float angleDeg)
        {
            EnsureVisualBinding();
            if (visualTransform != null && visualTransform != transform)
            {
                visualTransform.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
            }
        }

        private void EnsureVisualBinding()
        {
            if (unit == null)
            {
                unit = GetComponent<Unit>();
            }

            if (visualTransform != null && visualTransform != transform)
            {
                return;
            }

            if (unit != null && unit.VisualTransform != null && unit.VisualTransform != transform)
            {
                visualTransform = unit.VisualTransform;
                return;
            }

            Transform found = transform.Find("Visual");
            if (found != null)
            {
                visualTransform = found;
                return;
            }

            if (unit != null)
            {
                visualTransform = unit.EnsureVisualChild();
            }
        }

        private SpriteRenderer GetVisualSpriteRenderer()
        {
            if (unit != null && unit.MainSpriteRenderer != null)
            {
                return unit.MainSpriteRenderer;
            }
            if (visualTransform != null)
            {
                return visualTransform.GetComponent<SpriteRenderer>();
            }
            return GetComponent<SpriteRenderer>();
        }

        /// <summary>
        /// Saf (pure) açı hesaplama fonksiyonu (EditMode testlerinde doğrudan çağrılabilir).
        /// Sağ (1,0) -> 0 + offset, Yukarı (0,1) -> 90 + offset, Sol (-1,0) -> 180 + offset, Aşağı (0,-1) -> -90 + offset.
        /// Sonuç (-180, 180] aralığına normalize edilir.
        /// </summary>
        public static float CalculateTargetFacingAngle(Vector2 movementDirection, float spriteForwardAngleOffset = 0f)
        {
            if (movementDirection.sqrMagnitude < 0.000001f)
            {
                return NormalizeAngle180(spriteForwardAngleOffset);
            }

            float rawAngleDeg = Mathf.Atan2(movementDirection.y, movementDirection.x) * Mathf.Rad2Deg;
            return NormalizeAngle180(rawAngleDeg + spriteForwardAngleOffset);
        }

        /// <summary>
        /// Saf (pure) yumuşak açı ilerletme fonksiyonu (Mathf.MoveTowardsAngle tabanlı).
        /// </summary>
        public static float StepFacingAngle(float currentAngleDeg, float targetAngleDeg, float rotationSpeedDegPerSec, float deltaTime)
        {
            if (deltaTime <= 0f || rotationSpeedDegPerSec <= 0f)
            {
                return NormalizeAngle180(currentAngleDeg);
            }

            float stepped = Mathf.MoveTowardsAngle(currentAngleDeg, targetAngleDeg, rotationSpeedDegPerSec * deltaTime);
            return NormalizeAngle180(stepped);
        }

        public static float NormalizeAngle180(float angleDeg)
        {
            angleDeg %= 360f;
            if (angleDeg > 180f) angleDeg -= 360f;
            if (angleDeg <= -180f) angleDeg += 360f;
            return angleDeg;
        }

        /// <summary>
        /// Birimi belirtilen hedef hücreye (veya doluysa çevresindeki uygun hücreye) A* ile yönlendirir.
        /// </summary>
        public void MoveToCell(Vector2Int targetCell, bool changeUnitStateToMoving = true, bool reserveCell = true)
        {
            if (unit == null || !unit.HasAuthority)
                return;

            if (reserveCell)
            {
                targetCell = FindAndReserveFreeCell(targetCell);
            }
            else if (GridManager.Instance != null && !GridManager.Instance.IsWalkable(targetCell))
            {
                targetCell = GridManager.Instance.GetNearestWalkable(targetCell, 12);
            }

            currentTargetCell = targetCell;
            RecalculatePath(targetCell);

            if (changeUnitStateToMoving && isMoving)
            {
                unit.SetState(UnitState.Moving);
            }
        }

        public void MoveToWorldPosition(Vector2 worldPos, bool changeUnitStateToMoving = true, bool reserveCell = true)
        {
            Vector2Int cell = GridManager.Instance != null
                ? GridManager.Instance.WorldToCell(worldPos)
                : new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));

            MoveToCell(cell, changeUnitStateToMoving, reserveCell);
        }

        /// <summary>
        /// Bir kaynağın veya binanın footprint çevresindeki en yakın boş (başka birimce rezerve edilmemiş)
        /// yürünebilir komşu hücreyi bulur, rezerve eder ve birimi oraya yönlendirir.
        /// </summary>
        public Vector2Int MoveToFootprintNeighbor(Vector2Int bottomLeftCell, Vector2Int footprint, bool changeUnitStateToMoving = false)
        {
            if (unit == null || !unit.HasAuthority)
                return bottomLeftCell;

            Vector2Int chosenCell = FindAndReserveAroundFootprint(bottomLeftCell, footprint);
            currentTargetCell = chosenCell;
            RecalculatePath(chosenCell);

            if (changeUnitStateToMoving && isMoving)
            {
                unit.SetState(UnitState.Moving);
            }

            return chosenCell;
        }

        /// <summary>
        /// Birimi binanın DİBİNE (footprint'e bitişik 1. halka hücrelerinden birine; önce kenarlar, sonra köşeler) yürütür.
        /// Hücre rezerve edilir ve oraya yol bulunabildiği doğrulanır. Bitişik hücrelerin hepsi doluysa / ulaşılamazsa birim
        /// yakındaki (2-3. halka) boş bir hücrede bekler ve false döner; çağıran taraf kısa aralıklarla yeniden dener.
        /// </summary>
        public bool MoveToBuildingSide(Vector2Int bottomLeftCell, Vector2Int footprint)
        {
            if (unit == null || !unit.HasAuthority) return false;

            Vector2Int? side = FindAndReserveAdjacent(bottomLeftCell, footprint);
            if (side.HasValue)
            {
                currentTargetCell = side.Value;
                RecalculatePath(side.Value);
                return true;
            }

            MoveToFootprintNeighbor(bottomLeftCell, footprint, changeUnitStateToMoving: false);
            return false;
        }

        private Vector2Int? FindAndReserveAdjacent(Vector2Int bottomLeftCell, Vector2Int footprint)
        {
            ReleaseReservation();
            if (GridManager.Instance == null) return null;

            Vector2Int fromCell = unit.GridCell;
            List<Vector2Int> cells = BuildingAdjacency.AdjacentCells(bottomLeftCell, footprint);
            List<(Vector2Int cell, int rank)> free = new List<(Vector2Int, int)>(cells.Count);
            for (int i = 0; i < cells.Count; i++)
            {
                Vector2Int c = cells[i];
                if (!GridManager.Instance.IsWalkable(c)) continue;
                if (reservedTargetCells.TryGetValue(c, out UnitMovement holder) && holder != null && holder != this &&
                    holder.gameObject.activeInHierarchy) continue;
                // Kenar hücreleri köşelerden önce; aynı türde en yakını önce
                int rank = (BuildingAdjacency.IsSideAdjacent(c, bottomLeftCell, footprint) ? 0 : 100000) + (c - fromCell).sqrMagnitude;
                free.Add((c, rank));
            }
            free.Sort((a, b) => a.rank.CompareTo(b.rank));

            for (int i = 0; i < free.Count; i++)
            {
                Vector2Int c = free[i].cell;
                // Ulaşılamayan hücre (ör. duvarla çevrili kenar) seçilmez; aksi halde işçi sonsuza dek beklerdi
                if (c != fromCell)
                {
                    List<Vector2Int> path = Pathfinder.FindPath(fromCell, c);
                    if (path == null || path.Count == 0) continue;
                }
                reservedTargetCells[c] = this;
                myReservedCell = c;
                return c;
            }
            return null;
        }

        /// <summary>
        /// Birimi yürütmeden doğrudan verilen dünya konumuna taşır (ör. işçinin madene girmesi / çıkması).
        /// Hareket durur ve hedef hücre rezervasyonu bırakılır; diğer client'lar konumu PhotonTransformView ile alır.
        /// </summary>
        public void PlaceAt(Vector2 worldPos)
        {
            if (unit == null || !unit.HasAuthority) return;

            StopMoving(setIdleState: false);
            ReleaseReservation();
            transform.position = new Vector3(worldPos.x, worldPos.y, 0f);
            currentTargetCell = GridManager.Instance != null
                ? GridManager.Instance.WorldToCell(worldPos)
                : new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));
        }

        public void StopMoving(bool setIdleState = true)
        {
            isMoving = false;
            currentPath.Clear();
            pathIndex = 0;

            if (setIdleState && unit != null && unit.State == UnitState.Moving)
            {
                unit.SetState(UnitState.Idle);
            }
        }

        private void RecalculatePath(Vector2Int targetCell)
        {
            Vector2Int startCell = unit.GridCell;
            currentPath.Clear();
            pathIndex = 0;

            if (startCell == targetCell)
            {
                Vector2 targetWorld = GridManager.Instance != null
                    ? GridManager.Instance.CellToWorld(targetCell)
                    : new Vector2(targetCell.x + 0.5f, targetCell.y + 0.5f);

                if (Vector2.Distance(transform.position, targetWorld) > 0.08f)
                {
                    currentPath.Add(targetCell);
                    isMoving = true;
                }
                else
                {
                    isMoving = false;
                }
                return;
            }

            List<Vector2Int> path = Pathfinder.FindPath(startCell, targetCell);

            if (path != null && path.Count > 0)
            {
                currentPath.AddRange(path);
                isMoving = true;
            }
            else
            {
                isMoving = false;
            }
        }

        private Vector2Int FindAndReserveAroundFootprint(Vector2Int bottomLeftCell, Vector2Int footprint)
        {
            ReleaseReservation();

            if (GridManager.Instance == null)
                return bottomLeftCell;

            Vector2Int fromCell = unit.GridCell;

            for (int ring = 1; ring <= 3; ring++)
            {
                Vector2Int bestCandidate = fromCell;
                float bestDistSq = float.MaxValue;
                bool foundInRing = false;

                int minX = bottomLeftCell.x - ring;
                int maxX = bottomLeftCell.x + footprint.x - 1 + ring;
                int minY = bottomLeftCell.y - ring;
                int maxY = bottomLeftCell.y + footprint.y - 1 + ring;

                for (int x = minX; x <= maxX; x++)
                {
                    for (int y = minY; y <= maxY; y++)
                    {
                        bool onRingBorder = (x == minX || x == maxX || y == minY || y == maxY);
                        if (!onRingBorder)
                            continue;

                        Vector2Int candidate = new Vector2Int(x, y);
                        if (!GridManager.Instance.IsWalkable(candidate))
                            continue;

                        bool isFree = !reservedTargetCells.TryGetValue(candidate, out UnitMovement existing) ||
                                      existing == null || existing == this || !existing.gameObject.activeInHierarchy;

                        if (!isFree)
                            continue;

                        float dSq = (candidate - fromCell).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestCandidate = candidate;
                            foundInRing = true;
                        }
                    }
                }

                if (foundInRing)
                {
                    reservedTargetCells[bestCandidate] = this;
                    myReservedCell = bestCandidate;
                    return bestCandidate;
                }
            }

            return GridManager.Instance.GetNearestWalkableAroundFootprint(bottomLeftCell, footprint, fromCell);
        }

        private Vector2Int FindAndReserveFreeCell(Vector2Int desiredCell)
        {
            ReleaseReservation();

            if (GridManager.Instance == null)
                return desiredCell;

            for (int r = 0; r <= 8; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (r > 0 && Mathf.Abs(dx) != r && Mathf.Abs(dy) != r)
                            continue;

                        Vector2Int candidate = new Vector2Int(desiredCell.x + dx, desiredCell.y + dy);
                        if (!GridManager.Instance.IsWalkable(candidate))
                            continue;

                        if (!reservedTargetCells.TryGetValue(candidate, out UnitMovement existing) ||
                            existing == null || existing == this)
                        {
                            reservedTargetCells[candidate] = this;
                            myReservedCell = candidate;
                            return candidate;
                        }
                    }
                }
            }

            return GridManager.Instance.GetNearestWalkable(desiredCell, 10);
        }

        private void ReleaseReservation()
        {
            if (myReservedCell.HasValue)
            {
                if (reservedTargetCells.TryGetValue(myReservedCell.Value, out UnitMovement holder) && holder == this)
                {
                    reservedTargetCells.Remove(myReservedCell.Value);
                }
                myReservedCell = null;
            }
        }

        /// <summary>
        /// Birden fazla birimi hedef hücre çevresine spiral formasyonla dağıtmak için
        /// yürünebilir hedef hücre listesi döndürür (FAZ 2).
        /// </summary>
        public static List<Vector2Int> ComputeSpiralFormationCells(Vector2Int centerCell, int count)
        {
            List<Vector2Int> cells = new List<Vector2Int>(Mathf.Max(1, count));
            if (count <= 0) return cells;

            HashSet<Vector2Int> used = new HashSet<Vector2Int>();

            // Spiral halkalarla merkezden dışarı doğru yürünebilir hücreleri topla
            for (int r = 0; r <= 16 && cells.Count < count; r++)
            {
                for (int dx = -r; dx <= r && cells.Count < count; dx++)
                {
                    for (int dy = -r; dy <= r && cells.Count < count; dy++)
                    {
                        if (r > 0 && Mathf.Abs(dx) != r && Mathf.Abs(dy) != r)
                            continue;

                        Vector2Int candidate = new Vector2Int(centerCell.x + dx, centerCell.y + dy);
                        bool walkable = GridManager.Instance == null || GridManager.Instance.IsWalkable(candidate);
                        if (walkable && used.Add(candidate))
                        {
                            cells.Add(candidate);
                        }
                    }
                }
            }

            while (cells.Count < count)
            {
                cells.Add(centerCell);
            }

            return cells;
        }
    }
}
