using System.Collections.Generic;
using RTS.Buildings;
using RTS.Resources;
using RTS.Units;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace RTS.Core
{
    /// <summary>
    /// Yeni Input System (Mouse.current / Keyboard.current) ile sağ tık bağlamsal komutlarını
    /// (Move / Gather / Build / Attack / RallyPoint) ve bina yerleştirme hayalet (ghost) modunu
    /// yöneten sınıf (FAZ 2, FAZ 3, FAZ 4, FAZ 5).
    /// Tüm aksiyonları Kural 3 gereği yalnızca GameCommands üzerinden çağırır.
    /// </summary>
    public class CommandInput : MonoBehaviour
    {
        public static CommandInput Instance { get; private set; }

        private Camera mainCam;

        // Bina yerleştirme (hayalet önizleme) modu
        private bool isPlacingBuilding = false;
        private BuildingType placingBuildingType = BuildingType.None;
        private GameObject ghostObject;
        private SpriteRenderer ghostRenderer;
        private static Sprite fallbackGhostSprite;

        public bool IsPlacingBuilding => isPlacingBuilding;

        /// <summary>
        /// Yerleştirme modunun bittiği (bina kuruldu / iptal edildi) kare.
        /// SelectionManager aynı karedeki tıklama veya Esc girdisini ayrıca işlemesin diye kullanılır.
        /// </summary>
        public int LastPlacementEndFrame { get; private set; } = -1;

        private void Awake()
        {
            Instance = this;
            mainCam = Camera.main;
        }

        private void OnDestroy()
        {
            if (ghostObject != null)
            {
                Destroy(ghostObject);
            }
        }

        private void Update()
        {
            if (mainCam == null) mainCam = Camera.main;
            Mouse mouse = Mouse.current;
            if (mouse == null || mainCam == null) return;

            if (isPlacingBuilding)
            {
                UpdateBuildingPlacementGhost(mouse);
                return;
            }

            if (mouse.rightButton.wasPressedThisFrame)
            {
                Vector2 screenPos = mouse.position.ReadValue();
                bool overUI = SelectionManager.IsScreenPointOverUI(screenPos);
                if (!overUI)
                {
                    HandleRightClick(screenPos);
                }
            }
        }

        private void HandleRightClick(Vector2 screenPos)
        {
            if (mainCam == null) mainCam = Camera.main;
            if (mainCam == null) return;

            Vector3 world3 = mainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 0f));
            Vector2 worldPoint = new Vector2(world3.x, world3.y);
            ExecuteContextualCommandAtWorldPoint(worldPoint);
        }

        /// <summary>
        /// Düşman hedefinin yerel oyuncu tarafından görülüp görülmediği (Fog of War).
        /// Sisin içindeki düşmanlar tıklamayla hedeflenemez (hem komutu bozuyordu hem de yerlerini ele veriyordu).
        /// </summary>
        private static bool IsEnemyTargetVisible(ISelectable target)
        {
            RTS.Fog.VisibilityService vs = RTS.Fog.VisibilityService.Instance;
            if (vs == null || target == null) return true;
            if (target is Building b) return vs.IsBuildingFootprintVisible(b);
            return vs.IsCellVisible(target.GridCell);
        }

        /// <summary>
        /// Verilen dünya noktasındaki bağlamsal hedefleri bulur: görünür düşman, kendi tamamlanmamış binamız, açılmış kaynak.
        /// </summary>
        private static void ResolveContextTargets(
            Vector2 worldPoint,
            out ISelectable enemyTarget,
            out Building ownUnfinishedBuilding,
            out ResourceNode resourceNode)
        {
            enemyTarget = null;
            ownUnfinishedBuilding = null;
            resourceNode = null;

            Collider2D[] hits = Physics2D.OverlapPointAll(worldPoint);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;

                // 1. Düşman birim veya bina kontrolü (yalnızca sisin dışında görünenler)
                ISelectable selectable = col.GetComponentInParent<ISelectable>();
                if (selectable != null && selectable.IsAlive)
                {
                    if (!selectable.IsMine)
                    {
                        if (enemyTarget == null && IsEnemyTargetVisible(selectable))
                        {
                            enemyTarget = selectable;
                        }
                    }
                    else if (selectable is Building b && !b.IsConstructed)
                    {
                        ownUnfinishedBuilding = b;
                    }
                }

                // 2. Kaynak düğümü kontrolü (yalnızca Fog of War'da açılmış düğümler hedeflenebilir)
                ResourceNode node = col.GetComponentInParent<ResourceNode>();
                if (node != null && !node.IsDepleted && node.IsRevealed)
                {
                    resourceNode = node;
                }
            }

            // Fallback: Collider2D kaçırırsa doğrudan mesafe/koordinat ile kaynak düğümü ve görünür düşman ara
            if (resourceNode == null)
            {
                resourceNode = FindRevealedResourceNodeAt(worldPoint, 1.35f);
            }

            if (enemyTarget == null && RTS.Fog.VisibilityService.Instance != null)
            {
                int localId = ResourceManager.LocalPlayerActorNumber;
                List<Unit> visEnemies = RTS.Fog.VisibilityService.Instance.GetVisibleEnemyUnits(localId);
                float bestDistSq = 0.85f * 0.85f;
                for (int i = 0; i < visEnemies.Count; i++)
                {
                    Unit eu = visEnemies[i];
                    if (eu == null || !eu.IsAlive) continue;
                    float dSq = ((Vector2)eu.transform.position - worldPoint).sqrMagnitude;
                    if (dSq <= bestDistSq)
                    {
                        bestDistSq = dSq;
                        enemyTarget = eu;
                    }
                }

                if (enemyTarget == null)
                {
                    List<Building> visBuildings = RTS.Fog.VisibilityService.Instance.GetVisibleEnemyBuildings(localId);
                    for (int i = 0; i < visBuildings.Count; i++)
                    {
                        Building eb = visBuildings[i];
                        if (eb == null || !eb.IsAlive) continue;
                        Vector2 half = new Vector2(eb.Footprint.x * 0.5f, eb.Footprint.y * 0.5f);
                        Vector2 pos = eb.transform.position;
                        if (Mathf.Abs(worldPoint.x - pos.x) <= half.x && Mathf.Abs(worldPoint.y - pos.y) <= half.y)
                        {
                            enemyTarget = eb;
                            break;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Noktada saldırılabilir görünür düşman, inşa edilebilir kendi binamız veya toplanabilir kaynak var mı?
        /// (Sol tıkta boş zemine tıklamanın seçimi bırakması, hedefe tıklamanın ise komut vermesi için kullanılır.)
        /// </summary>
        public bool HasContextTargetAt(Vector2 worldPoint)
        {
            Physics2D.SyncTransforms();
            ResolveContextTargets(worldPoint, out ISelectable enemy, out Building ownUnfinished, out ResourceNode node);
            return enemy != null || ownUnfinished != null || node != null;
        }

        /// <summary>
        /// Verilen dünya koordinatında bağlama duyarlı komutu (Attack / AssistBuild / Gather / Move / RallyPoint) çalıştırır.
        /// Hem sağ tık hem de (birim seçiliyken) sol tık tarafından çağrılabilir.
        /// </summary>
        public void ExecuteContextualCommandAtWorldPoint(Vector2 worldPoint)
        {
            if (SelectionManager.Instance == null) return;

            Physics2D.SyncTransforms();

            List<Unit> selectedUnits = SelectionManager.Instance.GetSelectedUnits();
            List<Unit> selectedWorkers = SelectionManager.Instance.GetSelectedWorkers();

            // Hiçbir şey seçili değilken bir kaynak düğümüne tıklandıysa en yakın işçiyi otomatik seç ve gönder.
            // (Bina seçiliyken bu yapılmaz; o durumda tıklama Rally Point belirler.)
            if (selectedUnits.Count == 0 && SelectionManager.Instance.CurrentSelection.Count == 0)
            {
                ResourceNode directNode = FindRevealedResourceNodeAt(worldPoint, 1.1f);
                if (directNode != null)
                {
                    SelectionManager.Instance.SelectNearestFriendlyWorker(worldPoint);
                    selectedUnits = SelectionManager.Instance.GetSelectedUnits();
                    selectedWorkers = SelectionManager.Instance.GetSelectedWorkers();
                }
            }

            // Eğer yalnızca kendi binamız seçiliyse sağ/sol tık Rally Point belirler (FAZ 4)
            if (selectedUnits.Count == 0 && SelectionManager.Instance.CurrentSelection.Count > 0)
            {
                if (SelectionManager.Instance.CurrentSelection[0] is Building selectedBuilding &&
                    selectedBuilding.IsMine && selectedBuilding.IsConstructed)
                {
                    selectedBuilding.SetRallyPoint(worldPoint);
                }
                return;
            }

            if (selectedUnits.Count == 0)
                return;

            ResolveContextTargets(worldPoint, out ISelectable enemyTarget, out Building ownUnfinishedBuilding, out ResourceNode resourceNode);

            // Bağlama göre GameCommands çağrısı (Kural 3)
            if (enemyTarget != null)
            {
                GameCommands.RequestAttack(selectedUnits, enemyTarget);
            }
            else if (ownUnfinishedBuilding != null && selectedWorkers.Count > 0)
            {
                GameCommands.RequestAssistBuild(selectedWorkers, ownUnfinishedBuilding);
            }
            else if (resourceNode != null && selectedWorkers.Count > 0)
            {
                GameCommands.RequestGather(selectedWorkers, resourceNode);

                // Seçimde işçi olmayan savaş birimleri de varsa onları kaynağın yanına yürüt
                if (selectedUnits.Count > selectedWorkers.Count)
                {
                    List<Unit> nonWorkers = new List<Unit>();
                    for (int i = 0; i < selectedUnits.Count; i++)
                    {
                        if (!selectedWorkers.Contains(selectedUnits[i]))
                        {
                            nonWorkers.Add(selectedUnits[i]);
                        }
                    }
                    if (nonWorkers.Count > 0)
                    {
                        GameCommands.RequestMove(nonWorkers, resourceNode.transform.position);
                    }
                }
            }
            else
            {
                GameCommands.RequestMove(selectedUnits, worldPoint);
            }
        }

        public static ResourceNode FindRevealedResourceNodeAt(Vector2 worldPoint, float maxRadius = 1.0f)
        {
            if (ResourceSpawner.Instance == null)
                return null;

            ResourceNode bestNode = null;
            float bestDistSq = maxRadius * maxRadius;
            foreach (KeyValuePair<int, ResourceNode> kvp in ResourceSpawner.Instance.ActiveNodes)
            {
                ResourceNode n = kvp.Value;
                if (n == null || n.IsDepleted || !n.IsRevealed) continue;
                float dSq = ((Vector2)n.transform.position - worldPoint).sqrMagnitude;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    bestNode = n;
                }
            }
            return bestNode;
        }

        /// <summary>
        /// Komut panelinden bir bina inşa butonuna basıldığında çağrılır (FAZ 4).
        /// </summary>
        public void StartBuildingPlacement(BuildingType buildingType)
        {
            if (buildingType == BuildingType.None) return;

            placingBuildingType = buildingType;
            isPlacingBuilding = true;
            EnsureGhostCreated(buildingType);
        }

        public void CancelBuildingPlacement()
        {
            if (isPlacingBuilding)
            {
                LastPlacementEndFrame = Time.frameCount;
            }

            isPlacingBuilding = false;
            placingBuildingType = BuildingType.None;
            if (ghostObject != null)
            {
                ghostObject.SetActive(false);
            }
        }

        private static Sprite GetFallbackGhostSprite()
        {
            if (fallbackGhostSprite != null) return fallbackGhostSprite;

            Texture2D tex = new Texture2D(4, 4);
            Color[] cols = new Color[16];
            for (int i = 0; i < 16; i++) cols[i] = Color.white;
            tex.SetPixels(cols);
            tex.Apply();
            fallbackGhostSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f, 0, SpriteMeshType.FullRect);
            return fallbackGhostSprite;
        }

        private void EnsureGhostCreated(BuildingType buildingType)
        {
            if (ghostObject == null)
            {
                ghostObject = new GameObject("BuildingPlacementGhost");
                ghostRenderer = ghostObject.AddComponent<SpriteRenderer>();
                ghostRenderer.sortingLayerName = "UI-World";
                ghostRenderer.sortingOrder = 50;
            }

            BuildingData bData = ResourceManager.Instance != null
                ? ResourceManager.Instance.GetBuildingData(buildingType)
                : null;

            Vector2Int footprint = bData != null ? bData.footprint : new Vector2Int(2, 2);

            Sprite ghostSprite = bData != null ? bData.sprite : null;
            float spriteScale = 1f;
            ThemeData activeTheme = GameModeController.CurrentTheme;
            if (activeTheme != null && activeTheme.TryGetBuildingVisual(buildingType, out BuildingVisual bVis) && bVis != null)
            {
                if (bVis.sprite != null) ghostSprite = bVis.sprite;
                if (bVis.spriteScale > 0.01f) spriteScale = bVis.spriteScale;
            }

            // Önizleme, binanın kendisiyle aynı şekilde çizilir (Sliced + footprint boyutu);
            // eskiden localScale = footprint kullanıldığı için sprite'ın piksel/birim oranına göre yanlış boyutta görünebiliyordu.
            ghostRenderer.sprite = ghostSprite != null ? ghostSprite : GetFallbackGhostSprite();
            ghostRenderer.drawMode = SpriteDrawMode.Sliced;
            ghostRenderer.size = new Vector2(footprint.x * spriteScale, footprint.y * spriteScale);
            ghostObject.transform.localScale = Vector3.one;

            ghostObject.SetActive(true);
        }

        private static bool IsAreaExplored(Vector2Int originCell, Vector2Int footprint)
        {
            RTS.Fog.VisibilityService vs = RTS.Fog.VisibilityService.Instance;
            if (vs == null) return true;
            for (int dx = 0; dx < footprint.x; dx++)
            {
                for (int dy = 0; dy < footprint.y; dy++)
                {
                    if (vs.GetCellFogState(new Vector2Int(originCell.x + dx, originCell.y + dy)) == FogState.Hidden)
                        return false;
                }
            }
            return true;
        }

        private void UpdateBuildingPlacementGhost(Mouse mouse)
        {
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                CancelBuildingPlacement();
                return;
            }

            if (mouse.rightButton.wasPressedThisFrame)
            {
                CancelBuildingPlacement();
                return;
            }

            Vector2 screenPos = mouse.position.ReadValue();
            Vector3 world3 = mainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 0f));
            Vector2 worldPos = new Vector2(world3.x, world3.y);

            BuildingData bData = ResourceManager.Instance != null
                ? ResourceManager.Instance.GetBuildingData(placingBuildingType)
                : null;
            Vector2Int footprint = bData != null ? bData.footprint : new Vector2Int(2, 2);

            Vector2Int hoveredCell = GridManager.Instance != null
                ? GridManager.Instance.WorldToCell(worldPos)
                : new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));

            Vector2Int originCell = new Vector2Int(
                hoveredCell.x - footprint.x / 2,
                hoveredCell.y - footprint.y / 2);

            Vector2 snappedCenter = new Vector2(
                originCell.x + footprint.x * 0.5f,
                originCell.y + footprint.y * 0.5f);

            if (ghostObject != null)
            {
                ghostObject.transform.position = new Vector3(snappedCenter.x, snappedCenter.y, 0f);
            }

            bool areaWalkable = GridManager.Instance == null || GridManager.Instance.IsAreaWalkable(originCell, footprint);
            bool canAfford = bData == null || ResourceManager.Instance == null ||
                             ResourceManager.Instance.CanAfford(bData.woodCost, bData.foodCost, bData.goldCost);
            bool noEnemyInWay = !GameCommands.HasVisibleEnemyUnitInArea(originCell, footprint);
            bool areaExplored = IsAreaExplored(originCell, footprint);

            bool valid = areaWalkable && canAfford && noEnemyInWay && areaExplored;
            if (ghostRenderer != null)
            {
                ghostRenderer.color = valid
                    ? new Color(0.2f, 0.95f, 0.3f, 0.55f)
                    : new Color(0.95f, 0.2f, 0.2f, 0.55f);
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                bool overUI = SelectionManager.IsScreenPointOverUI(screenPos);
                if (overUI) return;

                List<Unit> selectedWorkers = SelectionManager.Instance != null
                    ? SelectionManager.Instance.GetSelectedWorkers()
                    : new List<Unit>();

                ValidationResult res = GameCommands.RequestBuild(selectedWorkers, placingBuildingType, originCell);
                if (res.Ok)
                {
                    CancelBuildingPlacement();
                }
            }
        }
    }
}
