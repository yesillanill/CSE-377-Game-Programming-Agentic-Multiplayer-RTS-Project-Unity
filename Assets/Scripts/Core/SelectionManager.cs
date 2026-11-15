using System;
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
    /// Yeni Input System (Mouse.current / Keyboard.current) ile birim ve bina seçimini yöneten sınıf (FAZ 2).
    /// Sol tık tekli seçim, sürükle-bırak kutu seçimi (Physics2D.OverlapAreaAll), Shift ile çoklu ekleme,
    /// çift tıkla ekrandaki aynı tür birimleri seçme ve OnSelectionChanged event yayınını içerir.
    /// </summary>
    public class SelectionManager : MonoBehaviour
    {
        public static SelectionManager Instance { get; private set; }

        [Header("UI Referansları")]
        [SerializeField] private RectTransform selectionBoxRect;
        [SerializeField] private Canvas hudCanvas;

        [Header("Seçim Ayarları")]
        [SerializeField] private float dragThresholdPixels = 10f;
        [SerializeField] private float doubleClickMaxInterval = 0.32f;

        private readonly List<ISelectable> currentSelection = new List<ISelectable>();
        private Camera mainCam;

        private bool isPointerDownInWorld = false;
        private bool isDraggingBox = false;
        private Vector2 mouseDownScreenPos;

        private float lastClickTime = -10f;
        private ISelectable lastClickedSelectable = null;

        /// <summary>
        /// Seçili birim/bina listesi değiştiğinde tetiklenir (Kural 6).
        /// </summary>
        public event Action<List<ISelectable>> OnSelectionChanged;

        public IReadOnlyList<ISelectable> CurrentSelection => currentSelection;

        private void Awake()
        {
            Instance = this;
            mainCam = Camera.main;
            if (selectionBoxRect != null)
            {
                selectionBoxRect.gameObject.SetActive(false);
            }
        }

        public void SetSelectionBoxReferences(RectTransform boxRect, Canvas canvas)
        {
            selectionBoxRect = boxRect;
            hudCanvas = canvas;
            if (selectionBoxRect != null)
            {
                selectionBoxRect.gameObject.SetActive(false);
            }
        }

        private bool selectionVisualsDirty;

        /// <summary>
        /// Seçili bir nesnenin görünümü (tema ikonu / adı) seçildikten sonra değiştiğinde çağrılır
        /// (ör. birim doğar doğmaz seçilir, ThemeApplier temayı bir sonraki adımda uygular).
        /// HUD karenin sonunda bir kez yenilenir.
        /// </summary>
        public void NotifySelectedVisualChanged(ISelectable obj)
        {
            if (obj != null && currentSelection.Contains(obj))
            {
                selectionVisualsDirty = true;
            }
        }

        private void LateUpdate()
        {
            if (!selectionVisualsDirty) return;
            selectionVisualsDirty = false;
            NotifySelectionChanged();
        }

        private void Update()
        {
            if (mainCam == null) mainCam = Camera.main;
            Mouse mouse = Mouse.current;
            if (mouse == null || mainCam == null) return;

            // Eğer bina yerleştirme (hayalet önizleme) modundaysak sol tık seçim yapmasın
            // Yerleştirme modu bu karede bittiyse (bina kuruldu veya Esc/sağ tık ile iptal edildi)
            // aynı tıklama/tuş seçimi değiştirmesin (CommandInput ile çalışma sırası tanımsızdır).
            if (CommandInput.Instance != null &&
                (CommandInput.Instance.IsPlacingBuilding || CommandInput.Instance.LastPlacementEndFrame == Time.frameCount))
            {
                if (isDraggingBox) CancelBoxDrag();
                isPointerDownInWorld = false;
                return;
            }

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && !RTS.UI.UIInputGuard.IsTyping && currentSelection.Count > 0)
            {
                ClearSelection();
                return;
            }

            Vector2 mousePos = mouse.position.ReadValue();

            if (mouse.leftButton.wasPressedThisFrame)
            {
                bool overUI = IsScreenPointOverUI(mousePos);
                if (!overUI)
                {
                    isPointerDownInWorld = true;
                    isDraggingBox = false;
                    mouseDownScreenPos = mousePos;
                }
                else
                {
                    isPointerDownInWorld = false;
                }
            }

            if (isPointerDownInWorld && mouse.leftButton.isPressed)
            {
                if (!isDraggingBox && Vector2.Distance(mouseDownScreenPos, mousePos) >= dragThresholdPixels)
                {
                    isDraggingBox = true;
                    if (selectionBoxRect != null)
                    {
                        selectionBoxRect.gameObject.SetActive(true);
                    }
                }

                if (isDraggingBox)
                {
                    UpdateSelectionBoxVisual(mouseDownScreenPos, mousePos);
                }
            }

            if (isPointerDownInWorld && mouse.leftButton.wasReleasedThisFrame)
            {
                bool shiftHeld = Keyboard.current != null &&
                                 (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

                if (isDraggingBox)
                {
                    PerformBoxSelection(mouseDownScreenPos, mousePos, shiftHeld);
                    CancelBoxDrag();
                }
                else
                {
                    PerformSingleOrDoubleClickSelection(mousePos, shiftHeld);
                }

                isPointerDownInWorld = false;
            }
        }

        private void PerformSingleOrDoubleClickSelection(Vector2 screenPos, bool shiftHeld)
        {
            Physics2D.SyncTransforms();

            Vector3 world3 = mainCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, 0f));
            Vector2 worldPoint = new Vector2(world3.x, world3.y);

            // Eğer tıklanan noktada görünür bir kaynak düğümü varsa (ve işçi kaynağın dibinde duruyorsa bile)
            // doğrudan kaynak toplama komutunu tetikle
            if (!shiftHeld && CommandInput.Instance != null)
            {
                ResourceNode clickedNode = CommandInput.FindRevealedResourceNodeAt(worldPoint, 0.85f);
                if (clickedNode != null)
                {
                    // Yalnızca hiç birim seçili değilken en yakın işçiyi seç; asker seçiliyse seçimi bozma
                    if (GetSelectedUnits().Count == 0)
                    {
                        SelectNearestFriendlyWorker(worldPoint);
                    }

                    if (GetSelectedUnits().Count > 0)
                    {
                        CommandInput.Instance.ExecuteContextualCommandAtWorldPoint(worldPoint);
                        lastClickedSelectable = null;
                        return;
                    }
                }
            }

            Collider2D[] hits = Physics2D.OverlapPointAll(worldPoint);
            ISelectable hitSelectable = null;

            for (int i = 0; i < hits.Length; i++)
            {
                ISelectable candidate = hits[i].GetComponentInParent<ISelectable>();
                if (candidate != null && candidate.IsAlive && candidate.IsMine)
                {
                    hitSelectable = candidate;
                    // Birimleri binalara göre önceliklendir
                    if (candidate is Unit) break;
                }
            }

            if (hitSelectable == null)
            {
                hitSelectable = FindFriendlySelectableAtPointFallback(worldPoint);
            }

            if (hitSelectable == null)
            {
                // Seçili birimler varken sol tıklamak bağlamsal komut verir: görünür düşmana saldırı, kaynağa toplama,
                // kendi yarım binamıza inşa yardımı; boş zemine tıklamak ise birimleri o noktaya yürütür.
                // (Seçimi bırakmak için Esc kullanılır.)
                if (!shiftHeld && GetSelectedUnits().Count > 0 && CommandInput.Instance != null)
                {
                    CommandInput.Instance.ExecuteContextualCommandAtWorldPoint(worldPoint);
                    lastClickedSelectable = null;
                    return;
                }

                if (!shiftHeld)
                {
                    ClearSelection();
                }
                lastClickedSelectable = null;
                return;
            }

            float now = Time.unscaledTime;
            bool isDoubleClick = (hitSelectable == lastClickedSelectable) &&
                                 (now - lastClickTime <= doubleClickMaxInterval);

            lastClickTime = now;
            lastClickedSelectable = hitSelectable;

            if (isDoubleClick && hitSelectable is Unit clickedUnit && clickedUnit.Data != null)
            {
                SelectSameUnitTypeOnScreen(clickedUnit.Data.unitType, shiftHeld);
                return;
            }

            if (!shiftHeld)
            {
                ClearSelectionSilent();
                AddToSelectionSilent(hitSelectable);
                NotifySelectionChanged();
            }
            else
            {
                if (currentSelection.Contains(hitSelectable))
                {
                    hitSelectable.SetSelected(false);
                    currentSelection.Remove(hitSelectable);
                }
                else
                {
                    AddToSelectionSilent(hitSelectable);
                }
                NotifySelectionChanged();
            }
        }

        private ISelectable FindFriendlySelectableAtPointFallback(Vector2 worldPoint)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;

            // 1. Önce kendi birimlerimizi kontrol et (0.65 birim yarıçap)
            IReadOnlyList<Unit> myUnits = Unit.GetUnitsByOwner(localId);
            Unit bestUnit = null;
            float bestDistSq = 0.65f * 0.65f;
            for (int i = 0; i < myUnits.Count; i++)
            {
                Unit u = myUnits[i];
                if (u == null || !u.IsAlive || !u.IsMine || u.IsHiddenInBuilding) continue;
                float dSq = ((Vector2)u.transform.position - worldPoint).sqrMagnitude;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    bestUnit = u;
                }
            }
            if (bestUnit != null) return bestUnit;

            // 2. Kendi binalarımızı footprint sınırlarıyla kontrol et
            IReadOnlyList<Building> myBuildings = Building.GetBuildingsByOwner(localId);
            for (int i = 0; i < myBuildings.Count; i++)
            {
                Building b = myBuildings[i];
                if (b == null || !b.IsAlive || !b.IsMine) continue;
                Vector2 half = new Vector2(b.Footprint.x * 0.5f, b.Footprint.y * 0.5f);
                Vector2 pos = b.transform.position;
                if (Mathf.Abs(worldPoint.x - pos.x) <= half.x && Mathf.Abs(worldPoint.y - pos.y) <= half.y)
                {
                    return b;
                }
            }

            return null;
        }

        private void SelectSameUnitTypeOnScreen(UnitType unitType, bool shiftHeld)
        {
            if (!shiftHeld)
            {
                ClearSelectionSilent();
            }

            IReadOnlyList<Unit> myUnits = Unit.GetUnitsByOwner(ResourceManager.LocalPlayerActorNumber);
            for (int i = 0; i < myUnits.Count; i++)
            {
                Unit u = myUnits[i];
                if (u == null || !u.IsAlive || u.Data == null || u.Data.unitType != unitType)
                    continue;

                Vector3 vp = mainCam.WorldToViewportPoint(u.transform.position);
                if (vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f)
                {
                    AddToSelectionSilent(u);
                }
            }

            NotifySelectionChanged();
        }

        private void PerformBoxSelection(Vector2 startScreen, Vector2 endScreen, bool shiftHeld)
        {
            Physics2D.SyncTransforms();

            Vector2 worldA = mainCam.ScreenToWorldPoint(new Vector3(startScreen.x, startScreen.y, 0f));
            Vector2 worldB = mainCam.ScreenToWorldPoint(new Vector3(endScreen.x, endScreen.y, 0f));

            Collider2D[] colliders = Physics2D.OverlapAreaAll(worldA, worldB);

            if (!shiftHeld)
            {
                ClearSelectionSilent();
            }

            List<Unit> foundUnits = new List<Unit>();
            List<ISelectable> foundBuildings = new List<ISelectable>();

            for (int i = 0; i < colliders.Length; i++)
            {
                ISelectable sel = colliders[i].GetComponentInParent<ISelectable>();
                if (sel == null || !sel.IsAlive || !sel.IsMine)
                    continue;

                if (sel is Unit u)
                {
                    if (!foundUnits.Contains(u)) foundUnits.Add(u);
                }
                else if (!foundBuildings.Contains(sel))
                {
                    foundBuildings.Add(sel);
                }
            }

            // Doğrudan koordinat kontrolü (Box2D collider gecikmelerine karşı %100 garantili)
            Vector2 minW = Vector2.Min(worldA, worldB);
            Vector2 maxW = Vector2.Max(worldA, worldB);
            int localId = ResourceManager.LocalPlayerActorNumber;
            IReadOnlyList<Unit> myUnits = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < myUnits.Count; i++)
            {
                Unit u = myUnits[i];
                if (u == null || !u.IsAlive || !u.IsMine) continue;
                Vector2 pos = u.transform.position;
                if (pos.x >= minW.x && pos.x <= maxW.x && pos.y >= minW.y && pos.y <= maxW.y)
                {
                    if (!foundUnits.Contains(u)) foundUnits.Add(u);
                }
            }

            // Kutu içinde birim varsa birimleri seç; birim yoksa kutudaki binaları seç
            if (foundUnits.Count > 0)
            {
                for (int i = 0; i < foundUnits.Count; i++)
                {
                    AddToSelectionSilent(foundUnits[i]);
                }
            }
            else
            {
                for (int i = 0; i < foundBuildings.Count; i++)
                {
                    AddToSelectionSilent(foundBuildings[i]);
                }
            }

            NotifySelectionChanged();
        }

        private void UpdateSelectionBoxVisual(Vector2 startScreen, Vector2 currentScreen)
        {
            if (selectionBoxRect == null) return;

            Vector2 min = Vector2.Min(startScreen, currentScreen);
            Vector2 max = Vector2.Max(startScreen, currentScreen);
            Vector2 size = max - min;

            float scaleFactor = hudCanvas != null ? hudCanvas.scaleFactor : 1f;
            if (scaleFactor <= 0.001f) scaleFactor = 1f;

            selectionBoxRect.anchorMin = Vector2.zero;
            selectionBoxRect.anchorMax = Vector2.zero;
            selectionBoxRect.pivot = Vector2.zero;
            selectionBoxRect.anchoredPosition = min / scaleFactor;
            selectionBoxRect.sizeDelta = size / scaleFactor;
        }

        private void CancelBoxDrag()
        {
            isDraggingBox = false;
            if (selectionBoxRect != null)
            {
                selectionBoxRect.gameObject.SetActive(false);
            }
        }

        public void ClearSelection()
        {
            ClearSelectionSilent();
            NotifySelectionChanged();
        }

        public void SelectUnits(List<Unit> units)
        {
            if (units == null) return;
            ClearSelectionSilent();
            for (int i = 0; i < units.Count; i++)
            {
                AddToSelectionSilent(units[i]);
            }
            NotifySelectionChanged();
        }

        public Unit SelectNearestFriendlyWorker(Vector2 nearWorldPoint)
        {
            int localId = ResourceManager.LocalPlayerActorNumber;
            IReadOnlyList<Unit> myUnits = Unit.GetUnitsByOwner(localId);
            Unit bestWorker = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < myUnits.Count; i++)
            {
                Unit u = myUnits[i];
                if (u == null || !u.IsAlive || !u.IsMine || u.IsHiddenInBuilding) continue;
                bool isWorker = (u.Data != null && (u.Data.canGatherAndBuild || u.Data.unitType == UnitType.Worker)) ||
                                u.GetComponent<WorkerGatherer>() != null;
                if (!isWorker) continue;

                float distSq = ((Vector2)u.transform.position - nearWorldPoint).sqrMagnitude;
                // Boşta (Idle) olan işçileri önceliklendir
                float penalty = u.State == UnitState.Idle ? 0f : 100f;
                if (distSq + penalty < bestScore)
                {
                    bestScore = distSq + penalty;
                    bestWorker = u;
                }
            }

            if (bestWorker != null)
            {
                ClearSelectionSilent();
                AddToSelectionSilent(bestWorker);
                NotifySelectionChanged();
            }

            return bestWorker;
        }

        /// <summary>
        /// Yeni Input System ile uyumlu, pointerId hatası üretmeyen UI Raycast kontrolü.
        /// </summary>
        public static bool IsScreenPointOverUI(Vector2 screenPos)
        {
            if (EventSystem.current == null)
                return false;

            PointerEventData eventData = new PointerEventData(EventSystem.current)
            {
                position = screenPos
            };
            List<RaycastResult> results = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, results);
            return results.Count > 0;
        }

        public void DeselectObject(ISelectable obj)
        {
            if (obj == null) return;
            if (currentSelection.Remove(obj))
            {
                obj.SetSelected(false);
                NotifySelectionChanged();
            }
        }

        public List<Unit> GetSelectedUnits()
        {
            List<Unit> units = new List<Unit>();
            for (int i = currentSelection.Count - 1; i >= 0; i--)
            {
                if (currentSelection[i] == null || !currentSelection[i].IsAlive)
                {
                    currentSelection.RemoveAt(i);
                    continue;
                }
                if (currentSelection[i] is Unit u && u.IsMine)
                {
                    units.Add(u);
                }
            }
            return units;
        }

        public List<Unit> GetSelectedWorkers()
        {
            List<Unit> workers = new List<Unit>();
            List<Unit> units = GetSelectedUnits();
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u.Data != null && (u.Data.canGatherAndBuild || u.Data.unitType == UnitType.Worker))
                {
                    workers.Add(u);
                }
                else if (u.GetComponent<WorkerGatherer>() != null)
                {
                    workers.Add(u);
                }
            }
            return workers;
        }

        private void ClearSelectionSilent()
        {
            for (int i = 0; i < currentSelection.Count; i++)
            {
                if (currentSelection[i] != null)
                {
                    currentSelection[i].SetSelected(false);
                }
            }
            currentSelection.Clear();
        }

        private void AddToSelectionSilent(ISelectable sel)
        {
            if (sel == null || !sel.IsAlive || !sel.IsMine) return;
            // Binanın içindeki birimler (madendeki işçi) seçilemez; maden seçilip "Remove Worker" ile çıkarılır
            if (sel is Unit hiddenCheck && hiddenCheck.IsHiddenInBuilding) return;
            if (!currentSelection.Contains(sel))
            {
                currentSelection.Add(sel);
                sel.SetSelected(true);
            }
        }

        private void NotifySelectionChanged()
        {
            OnSelectionChanged?.Invoke(new List<ISelectable>(currentSelection));
        }
    }
}

