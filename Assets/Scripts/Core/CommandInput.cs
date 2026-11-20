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

        [Header("Sahnede Hazır Objeler")]
        [Tooltip("Bina / tarla yerleştirme önizlemesi (Game sahnesinde hazır, kapalı). Atanmamışsa ilk kullanımda oluşturulur.")]
        [SerializeField] private SpriteRenderer placementGhost;

        // Bina yerleştirme (hayalet önizleme) modu
        private bool isPlacingBuilding = false;
        private BuildingType placingBuildingType = BuildingType.None;
        private GameObject ghostObject;
        private SpriteRenderer ghostRenderer;
        private static Sprite fallbackGhostSprite;

        // Tarla döşeme modu: sol tıkla (veya basılı tutup sürükleyerek) art arda tarla konur, sağ tık / Esc ile çıkılır
        private bool isPlacingFarm = false;
        private bool farmPaintStroke = false;
        private Vector2Int lastFarmPaintCell = new Vector2Int(int.MinValue, int.MinValue);

        // Duvar çizme modu: sol tıkla tek duvar, basılı tutup sürükleyerek birleşik duvar hattı; sağ tık / Esc ile çıkılır
        private bool isPlacingWall = false;
        private bool wallPaintStroke = false;
        private bool wallStrokeAssigned = false;
        private Vector2Int lastWallPaintCell = new Vector2Int(int.MinValue, int.MinValue);

        /// <summary>Bina, tarla veya duvar yerleştirme modunda mıyız? (SelectionManager bu sırada sol tıkı işlemez.)</summary>
        public bool IsPlacingBuilding => isPlacingBuilding || isPlacingFarm || isPlacingWall;
        public bool IsPlacingWall => isPlacingWall;
        public bool IsPlacingFarm => isPlacingFarm;

        /// <summary>
        /// Yerleştirme modunun bittiği (bina kuruldu / iptal edildi) kare.
        /// SelectionManager aynı karedeki tıklama veya Esc girdisini ayrıca işlemesin diye kullanılır.
        /// </summary>
        public int LastPlacementEndFrame { get; private set; } = -1;

        private void Awake()
        {
            Instance = this;
            mainCam = Camera.main;

            // Sahnedeki hazır önizleme objesi kullanılır (çalışma zamanında yeni obje oluşturulmaz)
            if (placementGhost != null)
            {
                ghostObject = placementGhost.gameObject;
                ghostRenderer = placementGhost;
                ghostObject.SetActive(false);
            }
        }

        /// <summary>Editör kurulum aracı sahnedeki hazır yerleştirme önizlemesini bağlar.</summary>
        public void SetupPlacementGhost(SpriteRenderer ghost)
        {
            placementGhost = ghost;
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

            if (isPlacingFarm)
            {
                UpdateFarmPlacement(mouse);
                return;
            }

            if (isPlacingWall)
            {
                UpdateWallPlacement(mouse);
                return;
            }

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
        /// Verilen dünya noktasındaki bağlamsal hedefleri bulur: görünür düşman, kendi tamamlanmamış binamız,
        /// kendi kurulmuş madenimiz (işçi ataması için), kendi kurulmuş kulemiz (asker görevlendirme için) ve açılmış kaynak.
        /// </summary>
        private static void ResolveContextTargets(
            Vector2 worldPoint,
            out ISelectable enemyTarget,
            out Building ownUnfinishedBuilding,
            out Mine ownMine,
            out DefenseTower ownTower,
            out ResourceNode resourceNode)
        {
            enemyTarget = null;
            ownUnfinishedBuilding = null;
            ownMine = null;
            ownTower = null;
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
                    else if (selectable is Building ownBuilding)
                    {
                        if (ownMine == null) ownMine = Mine.FromBuilding(ownBuilding);
                        if (ownTower == null) ownTower = DefenseTower.FromBuilding(ownBuilding);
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
            ResolveContextTargets(worldPoint, out ISelectable enemy, out Building ownUnfinished, out Mine ownMine, out DefenseTower ownTower, out ResourceNode node);
            if (enemy != null || ownUnfinished != null || node != null) return true;

            // Seçimde kuleyi yönetebilecek asker varsa kendi kulemiz (asker görevlendirme) bağlamsal hedeftir
            if (ownTower != null && HasSelectedGarrisonCandidate()) return true;

            // Seçimde yaralı birim varsa kendi sağlık merkezimiz (iyileşmeye gönderme) bağlamsal hedeftir
            if (HasSelectedWoundedUnit() && TryGetOwnHealthCenterAt(worldPoint, out _)) return true;

            // Seçimde işçi varsa kendi madenimiz (işçi ataması), tarlamız (ekim / hasat) ve hasarlı binamız (tamir) da bağlamsal hedeftir
            bool hasWorkers = SelectionManager.Instance != null && SelectionManager.Instance.GetSelectedWorkers().Count > 0;
            return hasWorkers && (ownMine != null || TryGetOwnFarmAt(worldPoint, out _) || TryGetOwnDamagedBuildingAt(worldPoint, out _));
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

            ResolveContextTargets(worldPoint, out ISelectable enemyTarget, out Building ownUnfinishedBuilding, out Mine ownMine, out DefenseTower ownTower, out ResourceNode resourceNode);

            // Bağlama göre GameCommands çağrısı (Kural 3)
            if (enemyTarget != null)
            {
                GameCommands.RequestAttack(selectedUnits, enemyTarget);
            }
            else if (ownUnfinishedBuilding != null && selectedWorkers.Count > 0)
            {
                GameCommands.RequestAssistBuild(selectedWorkers, ownUnfinishedBuilding);
            }
            else if (ownTower != null && HasSelectedGarrisonCandidate())
            {
                // Kendi kulemize tıklandı: en yakın uygun seçili asker kuleye görevlendirilir, diğerleri yanına yürür
                GameCommands.RequestGarrisonTower(selectedUnits, ownTower);
            }
            else if (HasSelectedWoundedUnit() && TryGetOwnHealthCenterAt(worldPoint, out HealthCenter ownHealthCenter))
            {
                // Kendi sağlık merkezimize tıklandı: seçili yaralı birimler içeri girip iyileşir, diğerleri yanına yürür
                GameCommands.RequestHeal(selectedUnits, ownHealthCenter);
            }
            else if (selectedWorkers.Count > 0 && TryGetOwnDamagedBuildingAt(worldPoint, out Building damagedBuilding))
            {
                // Kendi hasarlı binamıza tıklandı: seçili işçilerden binaya en yakını tamir eder (ücret hemen ödenir),
                // diğer seçili birimler emir almaz. Hasarlı madene işçi atamak için madenin "İşçi Ata" butonu kullanılır.
                GameCommands.RequestRepair(damagedBuilding, selectedWorkers);
            }
            else if (ownMine != null && selectedWorkers.Count > 0)
            {
                // Kendi madenimize tıklandı: en yakın seçili işçi madene atanır, diğerleri yanına yürür
                GameCommands.RequestMineWork(selectedWorkers, ownMine);

                if (selectedUnits.Count > selectedWorkers.Count)
                {
                    List<Unit> nonWorkers = new List<Unit>();
                    for (int i = 0; i < selectedUnits.Count; i++)
                    {
                        if (!selectedWorkers.Contains(selectedUnits[i])) nonWorkers.Add(selectedUnits[i]);
                    }
                    if (nonWorkers.Count > 0) GameCommands.RequestMove(nonWorkers, ownMine.transform.position);
                }
            }
            else if (resourceNode == null && selectedWorkers.Count > 0 && TryGetOwnFarmAt(worldPoint, out RTS.Farming.FarmPlot farmPlot))
            {
                // Kendi tarlamıza tıklandı: işçiler ekim / hasat yapar, diğer birimler tarlaya yürür
                GameCommands.RequestFarmWork(selectedWorkers, farmPlot);

                if (selectedUnits.Count > selectedWorkers.Count)
                {
                    List<Unit> nonWorkers = new List<Unit>();
                    for (int i = 0; i < selectedUnits.Count; i++)
                    {
                        if (!selectedWorkers.Contains(selectedUnits[i])) nonWorkers.Add(selectedUnits[i]);
                    }
                    if (nonWorkers.Count > 0) GameCommands.RequestMove(nonWorkers, worldPoint);
                }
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

        /// <summary>Seçimde kuleyi yönetebilecek (Medieval: Archer, Sci-Fi: Marine / Sniper) kendi askerimiz var mı?</summary>
        private static bool HasSelectedGarrisonCandidate()
        {
            if (SelectionManager.Instance == null) return false;
            List<Unit> units = SelectionManager.Instance.GetSelectedUnits();
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u != null && u.IsAlive && u.IsMine && u.Data != null && DefenseTowerRules.CanGarrison(u.Data.unitType))
                    return true;
            }
            return false;
        }

        /// <summary>Seçimde canı eksik (yaralı) kendi birimimiz var mı?</summary>
        private static bool HasSelectedWoundedUnit()
        {
            if (SelectionManager.Instance == null) return false;
            List<Unit> units = SelectionManager.Instance.GetSelectedUnits();
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u != null && u.IsAlive && u.IsMine && u.CurrentHealth < u.MaxHealth) return true;
            }
            return false;
        }

        /// <summary>Dünya noktasında yerel oyuncuya ait, kurulmuş bir sağlık merkezi var mı?</summary>
        public static bool TryGetOwnHealthCenterAt(Vector2 worldPoint, out HealthCenter center)
        {
            center = null;
            Collider2D[] hits = Physics2D.OverlapPointAll(worldPoint);
            for (int i = 0; i < hits.Length; i++)
            {
                Building b = hits[i] != null ? hits[i].GetComponentInParent<Building>() : null;
                if (b == null || !b.IsMine || !b.IsAlive || !b.IsConstructed) continue;
                center = HealthCenter.FromBuilding(b);
                if (center != null) return true;
            }
            return false;
        }

        /// <summary>
        /// Dünya noktasında yerel oyuncuya ait, tamamlanmış, hasarlı ve tamir işi başlatılabilecek (yanmayan, bakım işi
        /// olmayan) bir bina var mı? (Seçili işçiyle sağ tık = tamir.)
        /// </summary>
        public static bool TryGetOwnDamagedBuildingAt(Vector2 worldPoint, out Building building)
        {
            building = null;
            Collider2D[] hits = Physics2D.OverlapPointAll(worldPoint);
            for (int i = 0; i < hits.Length; i++)
            {
                Building b = hits[i] != null ? hits[i].GetComponentInParent<Building>() : null;
                if (b == null || !b.IsMine || !b.IsAlive || !b.IsDamaged || b.IsOnFire || b.HasMaintenanceJob) continue;
                building = b;
                return true;
            }
            return false;
        }

        /// <summary>Dünya noktasındaki hücrede yerel oyuncuya ait bir tarla var mı?</summary>
        public static bool TryGetOwnFarmAt(Vector2 worldPoint, out RTS.Farming.FarmPlot plot)
        {
            plot = null;
            RTS.Farming.FarmManager farms = RTS.Farming.FarmManager.Instance;
            if (farms == null || GridManager.Instance == null) return false;

            Vector2Int cell = GridManager.Instance.WorldToCell(worldPoint);
            return farms.TryGetPlot(cell, out plot) && plot.IsMine;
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

            // Duvar tek tek değil, çizme moduyla yerleştirilir
            if (buildingType == BuildingType.Wall)
            {
                StartWallPlacement();
                return;
            }

            isPlacingFarm = false;
            isPlacingWall = false;
            placingBuildingType = buildingType;
            isPlacingBuilding = true;
            EnsureGhostCreated(buildingType);
        }

        /// <summary>
        /// Komut panelindeki "Farm" butonuna basıldığında çağrılır. Mod, sağ tık / Esc ile çıkılana kadar açık kalır;
        /// böylece oyuncu sol tıkla veya basılı tutup sürükleyerek yan yana birden fazla tarla döşeyebilir.
        /// </summary>
        public void StartFarmPlacement()
        {
            isPlacingWall = false;
            isPlacingBuilding = false;
            placingBuildingType = BuildingType.None;
            isPlacingFarm = true;
            farmPaintStroke = false;
            lastFarmPaintCell = new Vector2Int(int.MinValue, int.MinValue);
            EnsureFarmGhostCreated();
        }

        public void CancelBuildingPlacement()
        {
            if (isPlacingBuilding || isPlacingFarm || isPlacingWall)
            {
                LastPlacementEndFrame = Time.frameCount;
            }

            isPlacingBuilding = false;
            isPlacingFarm = false;
            isPlacingWall = false;
            farmPaintStroke = false;
            wallPaintStroke = false;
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
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && !RTS.UI.UIInputGuard.IsTyping)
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

            bool areaWalkable = (GridManager.Instance == null || GridManager.Instance.IsAreaWalkable(originCell, footprint)) &&
                                (RTS.Farming.FarmManager.Instance == null || !RTS.Farming.FarmManager.Instance.IsAnyPlotInArea(originCell, footprint));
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

        // =====================================================================
        // Tarla döşeme modu
        // =====================================================================

        private void EnsureFarmGhostCreated()
        {
            if (ghostObject == null)
            {
                ghostObject = new GameObject("BuildingPlacementGhost");
                ghostRenderer = ghostObject.AddComponent<SpriteRenderer>();
                ghostRenderer.sortingLayerName = "UI-World";
                ghostRenderer.sortingOrder = 50;
            }

            EnvironmentVisualConfig visuals = RTS.Farming.FarmManager.Instance != null && RTS.Farming.FarmManager.Instance.Visuals != null
                ? RTS.Farming.FarmManager.Instance.Visuals
                : EnvironmentVisualConfig.Load();
            Sprite sprite = visuals != null && visuals.soilSingle != null ? visuals.soilSingle : GetFallbackGhostSprite();

            ghostRenderer.sprite = sprite;
            ghostRenderer.drawMode = SpriteDrawMode.Simple;
            Vector2 size = sprite.bounds.size;
            ghostObject.transform.localScale = new Vector3(
                size.x > 0.0001f ? 1f / size.x : 1f,
                size.y > 0.0001f ? 1f / size.y : 1f,
                1f);
            ghostObject.SetActive(true);
        }

        private void UpdateFarmPlacement(Mouse mouse)
        {
            if ((Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && !RTS.UI.UIInputGuard.IsTyping) || mouse.rightButton.wasPressedThisFrame)
            {
                CancelBuildingPlacement();
                return;
            }

            Vector2 screenPos = mouse.position.ReadValue();
            Vector3 world3 = mainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 0f));
            Vector2 worldPos = new Vector2(world3.x, world3.y);

            Vector2Int cell = GridManager.Instance != null
                ? GridManager.Instance.WorldToCell(worldPos)
                : new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));

            Vector2 cellCenter = GridManager.Instance != null
                ? GridManager.Instance.CellToWorld(cell)
                : new Vector2(cell.x + 0.5f, cell.y + 0.5f);

            if (ghostObject != null)
            {
                ghostObject.transform.position = new Vector3(cellCenter.x, cellCenter.y, 0f);
            }

            RTS.Farming.FarmManager farms = RTS.Farming.FarmManager.Instance;
            bool cellOk = farms != null && farms.CanPlaceFarmAt(cell, out _);
            bool canAfford = ResourceManager.Instance == null ||
                             ResourceManager.Instance.CanAfford(RTS.Farming.FarmManager.PlotWoodCost, 0, 0);
            if (ghostRenderer != null)
            {
                ghostRenderer.color = cellOk && canAfford
                    ? new Color(0.2f, 0.95f, 0.3f, 0.6f)
                    : new Color(0.95f, 0.2f, 0.2f, 0.6f);
            }

            // Sol tık: tek tarla koy; basılı tutup sürüklemek fare altındaki her yeni hücreye tarla döşer
            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (SelectionManager.IsScreenPointOverUI(screenPos))
                {
                    farmPaintStroke = false;
                    return;
                }

                farmPaintStroke = true;
                lastFarmPaintCell = cell;
                GameCommands.RequestPlaceFarm(cell, silent: false);
                return;
            }

            if (!mouse.leftButton.isPressed)
            {
                farmPaintStroke = false;
                return;
            }

            if (farmPaintStroke && cell != lastFarmPaintCell)
            {
                // Fare bir karede birden fazla hücre atladıysa aradaki hücreler de döşensin (boşluk kalmasın)
                Vector2Int from = lastFarmPaintCell;
                lastFarmPaintCell = cell;
                int steps = Mathf.Max(Mathf.Abs(cell.x - from.x), Mathf.Abs(cell.y - from.y));
                for (int i = 1; i <= steps; i++)
                {
                    float t = (float)i / steps;
                    Vector2Int c = new Vector2Int(
                        Mathf.RoundToInt(Mathf.Lerp(from.x, cell.x, t)),
                        Mathf.RoundToInt(Mathf.Lerp(from.y, cell.y, t)));
                    if (ResourceManager.Instance != null &&
                        !ResourceManager.Instance.CanAfford(RTS.Farming.FarmManager.PlotWoodCost, 0, 0))
                        break;
                    GameCommands.RequestPlaceFarm(c, silent: true);
                }
            }
        }

        // =====================================================================
        // Duvar çizme modu
        // =====================================================================

        /// <summary>
        /// Komut panelindeki "Wall" butonuna basıldığında çağrılır. Sol tıkla tek duvar, basılı tutup sürükleyerek
        /// birleşik duvar hattı çizilir; mod sağ tık / Esc ile çıkılana kadar açık kalır.
        /// Hattın yalnızca ilk parçasına işçi gönderilir; işçiler bitirdikleri duvardan yakındaki duvara kendiliğinden geçer.
        /// </summary>
        public void StartWallPlacement()
        {
            isPlacingBuilding = false;
            isPlacingFarm = false;
            placingBuildingType = BuildingType.None;
            isPlacingWall = true;
            wallPaintStroke = false;
            wallStrokeAssigned = false;
            lastWallPaintCell = new Vector2Int(int.MinValue, int.MinValue);
            EnsureWallGhostCreated();
        }

        /// <summary>Önizleme, yerel oyuncunun güncel duvar malzemesini (Wood / Stone / Brick, Cement / Iron / Obsidian) gösterir.</summary>
        private static Sprite GetWallGhostSprite()
        {
            BuildingData data = ResourceManager.Instance != null ? ResourceManager.Instance.GetBuildingData(BuildingType.Wall) : null;
            string path = data != null && !string.IsNullOrEmpty(data.resourcePrefabPath) ? data.resourcePrefabPath : "Buildings/Wall";
            GameObject prefab = UnityEngine.Resources.Load<GameObject>(path);
            Wall wallPrefab = prefab != null ? prefab.GetComponent<Wall>() : null;

            int level = RTS.Combat.ResearchManager.Instance != null
                ? RTS.Combat.ResearchManager.Instance.GetUpgradeLevel(ResourceManager.LocalPlayerActorNumber, UpgradeLine.Wall)
                : 0;

            Sprite sprite = wallPrefab != null ? wallPrefab.GetTierSprite(GameModeController.CurrentModeType, level) : null;
            if (sprite == null && data != null) sprite = data.sprite;
            return sprite;
        }

        private void EnsureWallGhostCreated()
        {
            if (ghostObject == null)
            {
                ghostObject = new GameObject("BuildingPlacementGhost");
                ghostRenderer = ghostObject.AddComponent<SpriteRenderer>();
                ghostRenderer.sortingLayerName = "UI-World";
                ghostRenderer.sortingOrder = 50;
            }

            Sprite sprite = GetWallGhostSprite();
            if (sprite == null) sprite = GetFallbackGhostSprite();

            ghostRenderer.sprite = sprite;
            ghostRenderer.drawMode = SpriteDrawMode.Simple;
            Vector2 size = sprite.bounds.size;
            ghostObject.transform.localScale = new Vector3(
                size.x > 0.0001f ? 1f / size.x : 1f,
                size.y > 0.0001f ? 1f / size.y : 1f,
                1f);
            ghostObject.SetActive(true);
        }

        private void UpdateWallPlacement(Mouse mouse)
        {
            if ((Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && !RTS.UI.UIInputGuard.IsTyping) || mouse.rightButton.wasPressedThisFrame)
            {
                CancelBuildingPlacement();
                return;
            }

            Vector2 screenPos = mouse.position.ReadValue();
            Vector3 world3 = mainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 0f));
            Vector2 worldPos = new Vector2(world3.x, world3.y);

            Vector2Int cell = GridManager.Instance != null
                ? GridManager.Instance.WorldToCell(worldPos)
                : new Vector2Int(Mathf.FloorToInt(worldPos.x), Mathf.FloorToInt(worldPos.y));

            Vector2 cellCenter = GridManager.Instance != null
                ? GridManager.Instance.CellToWorld(cell)
                : new Vector2(cell.x + 0.5f, cell.y + 0.5f);

            if (ghostObject != null)
            {
                ghostObject.transform.position = new Vector3(cellCenter.x, cellCenter.y, 0f);
            }

            BuildingData data = ResourceManager.Instance != null ? ResourceManager.Instance.GetBuildingData(BuildingType.Wall) : null;
            Vector2Int fp = WallRules.Footprint;
            bool cellOk = (GridManager.Instance == null || GridManager.Instance.IsAreaWalkable(cell, fp)) &&
                          (RTS.Farming.FarmManager.Instance == null || !RTS.Farming.FarmManager.Instance.IsAnyPlotInArea(cell, fp)) &&
                          !GameCommands.HasVisibleEnemyUnitInArea(cell, fp) &&
                          IsAreaExplored(cell, fp);
            bool canAfford = data == null || ResourceManager.Instance == null ||
                             ResourceManager.Instance.CanAfford(data.woodCost, data.foodCost, data.goldCost);
            if (ghostRenderer != null)
            {
                ghostRenderer.color = cellOk && canAfford
                    ? new Color(0.6f, 1f, 0.6f, 0.7f)
                    : new Color(1f, 0.35f, 0.35f, 0.7f);
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (SelectionManager.IsScreenPointOverUI(screenPos))
                {
                    wallPaintStroke = false;
                    return;
                }

                wallPaintStroke = true;
                wallStrokeAssigned = false;
                lastWallPaintCell = cell;
                PlaceWallAt(cell, silent: false);
                return;
            }

            if (!mouse.leftButton.isPressed)
            {
                wallPaintStroke = false;
                return;
            }

            if (wallPaintStroke && cell != lastWallPaintCell)
            {
                // Fare bir karede birden fazla hücre atladıysa aradaki hücreler 4-yönlü (kenardan bitişik) bir hatla
                // doldurulur; böylece çapraz boşluk kalmaz ve duvarlar birbirine bağlanır
                Vector2Int c = lastWallPaintCell;
                lastWallPaintCell = cell;
                int guard = 0;
                while (c != cell && guard++ < 256)
                {
                    Vector2Int d = cell - c;
                    if (Mathf.Abs(d.x) >= Mathf.Abs(d.y)) c.x += d.x > 0 ? 1 : -1;
                    else c.y += d.y > 0 ? 1 : -1;

                    if (data != null && ResourceManager.Instance != null &&
                        !ResourceManager.Instance.CanAfford(data.woodCost, data.foodCost, data.goldCost))
                        break;

                    PlaceWallAt(c, silent: true);
                }
            }
        }

        private void PlaceWallAt(Vector2Int cell, bool silent)
        {
            List<Unit> selectedWorkers = SelectionManager.Instance != null
                ? SelectionManager.Instance.GetSelectedWorkers()
                : new List<Unit>();

            ValidationResult res = GameCommands.RequestBuild(selectedWorkers, BuildingType.Wall, cell,
                assignWorkers: !wallStrokeAssigned, silent: silent);
            if (res.Ok)
            {
                wallStrokeAssigned = true;
            }
        }
    }
}
