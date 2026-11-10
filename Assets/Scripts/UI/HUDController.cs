using System.Collections;
using System.Collections.Generic;
using RTS.Buildings;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
using RTS.Networking;
using RTS.Resources;
using RTS.Units;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Oyun içi HUD arayüzünü C# event'lerine abone olarak yöneten kontrolcü (FAZ 3, FAZ 4, FAZ 5, FAZ 6, Kural 6).
    /// Update içinde UI sorgulaması yapmaz; yalnızca olay (event) tetiklendiğinde ilgili bileşenleri günceller.
    /// </summary>
    public class HUDController : MonoBehaviour
    {
        public static HUDController Instance { get; private set; }

        [Header("Üst Bar (Kaynaklar ve Nüfus)")]
        [SerializeField] private TMP_Text woodValueText;
        [SerializeField] private TMP_Text foodValueText;
        [SerializeField] private TMP_Text goldValueText;
        [SerializeField] private TMP_Text popValueText;
        [SerializeField] private TMP_Text techStatusText;

        [Header("Aktif Oyun Modu Etiketi (Kapatılabilir)")]
        [SerializeField] private bool showModeLabelInHud = true;
        [SerializeField] private TMP_Text modeStatusText;

        [Header("Alt Panel - Seçim Bilgisi (SelectionInfo)")]
        [SerializeField] private GameObject selectionInfoRoot;
        [SerializeField] private Image portraitImage;
        [SerializeField] private TMP_Text selectionNameText;
        [SerializeField] private TMP_Text selectionStatsText;
        [SerializeField] private Slider selectionHealthSlider;

        [Header("Alt Panel - Çoklu Seçim ve Komut Butonları")]
        [SerializeField] private Transform multiSelectGrid;
        [SerializeField] private Transform commandButtonGrid;
        [SerializeField] private GameObject unitIconPrefab;
        [SerializeField] private GameObject commandButtonPrefab;

        [Header("Uyarı / Red Bildirimi (Validator Ret Mesajı)")]
        [SerializeField] private TMP_Text warningToastText;

        [Header("Maç Sonucu Paneli (MatchResultPanel)")]
        [SerializeField] private GameObject matchResultPanel;
        [SerializeField] private TMP_Text matchResultText;
        [SerializeField] private Button playAgainButton;
        [SerializeField] private Button mainMenuButton;

        [Header("Minimap İkon Katmanı (FAZ 6)")]
        [SerializeField] private RectTransform minimapRect;
        [SerializeField] private RectTransform minimapIconsContainer;

        private readonly List<GameObject> spawnedMultiIcons = new List<GameObject>();
        private readonly List<GameObject> spawnedCommandButtons = new List<GameObject>();
        private readonly List<GameObject> spawnedMinimapDots = new List<GameObject>();

        private ISelectable primarySelected;
        private Coroutine toastCoroutine;

        private void Awake()
        {
            Instance = this;
            AutoBindHUDByNames();
        }

        private void OnEnable()
        {
            SubscribeEvents();
        }

        private void Start()
        {
            SubscribeEvents();

            if (ResourceManager.Instance != null)
            {
                ResourceManager.Instance.NotifyAll();
            }

            RefreshSelectionUI(new List<ISelectable>());
            RefreshTechBadge();
            RefreshModeBadge();
            RefreshThemeHudIcons();
        }

        private void OnDisable()
        {
            UnsubscribeEvents();
        }

        public void SetPrefabs(GameObject iconPrefab, GameObject cmdBtnPrefab)
        {
            unitIconPrefab = iconPrefab;
            commandButtonPrefab = cmdBtnPrefab;
        }

        private void SubscribeEvents()
        {
            UnsubscribeEvents();

            if (ResourceManager.Instance != null)
            {
                ResourceManager.Instance.OnResourcesChanged += HandleResourcesChanged;
                ResourceManager.Instance.OnPopulationChanged += HandlePopulationChanged;
            }

            if (SelectionManager.Instance != null)
            {
                SelectionManager.Instance.OnSelectionChanged += RefreshSelectionUI;
            }

            if (MatchManager.Instance != null)
            {
                MatchManager.Instance.OnMatchEnded += HandleMatchEnded;
            }

            if (ResearchManager.Instance != null)
            {
                ResearchManager.Instance.OnTechResearched += HandleTechResearched;
                ResearchManager.Instance.OnResearchProgressChanged += HandleResearchProgress;
            }

            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.OnVisibilityUpdated += RefreshMinimapDots;
            }

            GameCommands.OnActionRejected += ShowWarningToast;
        }

        private void UnsubscribeEvents()
        {
            if (ResourceManager.Instance != null)
            {
                ResourceManager.Instance.OnResourcesChanged -= HandleResourcesChanged;
                ResourceManager.Instance.OnPopulationChanged -= HandlePopulationChanged;
            }

            if (SelectionManager.Instance != null)
            {
                SelectionManager.Instance.OnSelectionChanged -= RefreshSelectionUI;
            }

            if (MatchManager.Instance != null)
            {
                MatchManager.Instance.OnMatchEnded -= HandleMatchEnded;
            }

            if (ResearchManager.Instance != null)
            {
                ResearchManager.Instance.OnTechResearched -= HandleTechResearched;
                ResearchManager.Instance.OnResearchProgressChanged -= HandleResearchProgress;
            }

            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.OnVisibilityUpdated -= RefreshMinimapDots;
            }

            GameCommands.OnActionRejected -= ShowWarningToast;
            UnbindPrimarySelectedEvents();
        }

        private void HandleResourcesChanged(int wood, int food, int gold)
        {
            if (woodValueText != null) woodValueText.text = wood.ToString();
            if (foodValueText != null) foodValueText.text = food.ToString();
            if (goldValueText != null) goldValueText.text = gold.ToString();
        }

        private void HandlePopulationChanged(int current, int max)
        {
            if (popValueText != null) popValueText.text = $"{current} / {max}";
        }

        private void HandleTechResearched(int playerId, TechType techType)
        {
            if (playerId == ResourceManager.LocalPlayerActorNumber)
            {
                RefreshTechBadge();
                ShowWarningToast($"{techType} completed! Infantry damage +20%.");
                if (SelectionManager.Instance != null)
                {
                    RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
                }
            }
        }

        private void HandleResearchProgress(TechType techType, float progress)
        {
            if (techStatusText != null && ResearchManager.Instance != null && ResearchManager.Instance.IsResearching)
            {
                int pct = Mathf.RoundToInt(progress * 100f);
                techStatusText.text = $"Researching: {techType} ({pct}%)";
            }
        }

        private void RefreshTechBadge()
        {
            if (techStatusText == null) return;

            int localId = ResourceManager.LocalPlayerActorNumber;
            if (ResearchManager.Instance != null && ResearchManager.Instance.HasTech(localId, TechType.IronWeapons))
            {
                techStatusText.text = "Tech: Iron Weapons (+20% Damage)";
            }
            else if (ResearchManager.Instance == null || !ResearchManager.Instance.IsResearching)
            {
                techStatusText.text = string.Empty;
            }
        }

        public void SetShowModeLabel(bool show)
        {
            showModeLabelInHud = show;
            RefreshModeBadge();
        }

        public void RefreshModeBadge()
        {
            if (modeStatusText == null)
                return;

            modeStatusText.gameObject.SetActive(showModeLabelInHud);
            if (!showModeLabelInHud)
                return;

            GameModeData modeData = GameModeController.CurrentModeData;
            string modeName = modeData != null && !string.IsNullOrWhiteSpace(modeData.displayName)
                ? modeData.displayName
                : GameModeRegistry.GetDisplayName(GameModeController.CurrentModeType);
            modeStatusText.text = $"Mode: {modeName}";
        }

        public void RefreshThemeHudIcons()
        {
            ThemeData activeTheme = GameModeController.CurrentTheme;
            if (activeTheme == null)
                return;

            GameObject canvasGo = GameObject.Find("HUD_Canvas");
            Transform root = canvasGo != null ? canvasGo.transform : transform;

            TryApplyGroupIcon(root, "WoodGroup", activeTheme.woodHudIcon);
            TryApplyGroupIcon(root, "FoodGroup", activeTheme.foodHudIcon);
            TryApplyGroupIcon(root, "GoldGroup", activeTheme.goldHudIcon);
            TryApplyGroupIcon(root, "PopulationGroup", activeTheme.populationHudIcon);
            TryApplyGroupIcon(root, "PopGroup", activeTheme.populationHudIcon);
        }

        private static void TryApplyGroupIcon(Transform root, string groupName, Sprite iconSprite)
        {
            if (root == null || iconSprite == null)
                return;

            Transform grp = FindDeepChild(root, groupName);
            if (grp == null)
                return;

            Transform iconTr = grp.Find("Icon");
            Image img = iconTr != null ? iconTr.GetComponent<Image>() : grp.GetComponentInChildren<Image>();
            if (img != null)
            {
                img.sprite = iconSprite;
            }
        }

        /// <summary>
        /// Birimin counter hedefini aktif temanın displayName'ini kullanarak döndürür
        /// (ör. Sci-Fi modda Spearman/Marine için "2x vs Tank", Cavalry/Tank için "2x vs Sniper").
        /// </summary>
        public static string GetCounterLabel(UnitData attackerData, ThemeData theme)
        {
            if (attackerData == null)
                return string.Empty;

            UnitType counteredType = UnitType.None;
            if (attackerData.hasCounterBonus && attackerData.strongAgainst != UnitType.None)
            {
                counteredType = attackerData.strongAgainst;
            }
            else if (attackerData.unitType == UnitType.Spearman)
            {
                counteredType = UnitType.Cavalry;
            }
            else if (attackerData.unitType == UnitType.Cavalry)
            {
                counteredType = UnitType.Archer;
            }
            else if (attackerData.unitType == UnitType.Archer)
            {
                counteredType = UnitType.Spearman;
            }

            if (counteredType == UnitType.None)
                return string.Empty;

            string targetName = theme != null
                ? theme.GetUnitDisplayName(counteredType, counteredType.ToString())
                : counteredType.ToString();

            return $"2x vs {targetName}";
        }

        private void RefreshSelectionUI(List<ISelectable> selectedList)
        {
            UnbindPrimarySelectedEvents();
            ClearContainerList(spawnedMultiIcons);
            ClearContainerList(spawnedCommandButtons);

            if (selectedList == null || selectedList.Count == 0)
            {
                if (selectionNameText != null) selectionNameText.text = "No Selection";
                if (selectionStatsText != null) selectionStatsText.text = string.Empty;
                if (portraitImage != null) portraitImage.enabled = false;
                if (selectionHealthSlider != null) selectionHealthSlider.gameObject.SetActive(false);
                return;
            }

            primarySelected = selectedList[0];
            BindPrimarySelectedEvents(primarySelected);
            UpdatePrimarySelectionPanel(primarySelected);

            // Çoklu seçim ikonları (MultiSelectGrid)
            if (multiSelectGrid != null)
            {
                for (int i = 0; i < selectedList.Count; i++)
                {
                    ISelectable item = selectedList[i];
                    if (item == null) continue;
                    CreateMultiSelectIcon(item);
                }
            }

            // Bağlamsal komut butonları (CommandPanel / ButtonGrid)
            PopulateCommandButtons(selectedList);
        }

        private void BindPrimarySelectedEvents(ISelectable sel)
        {
            if (sel is Unit u)
            {
                u.OnDamaged += OnPrimaryUnitDamaged;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null)
                {
                    wg.OnGatherStateChanged += OnPrimaryWorkerGatherChanged;
                }
            }
            else if (sel is Building b)
            {
                b.OnQueueChanged += OnPrimaryBuildingQueueChanged;
            }
        }

        private void UnbindPrimarySelectedEvents()
        {
            if (primarySelected is Unit u)
            {
                u.OnDamaged -= OnPrimaryUnitDamaged;
                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null)
                {
                    wg.OnGatherStateChanged -= OnPrimaryWorkerGatherChanged;
                }
            }
            else if (primarySelected is Building b)
            {
                b.OnQueueChanged -= OnPrimaryBuildingQueueChanged;
            }
            primarySelected = null;
        }

        private void OnPrimaryUnitDamaged(Unit u)
        {
            if (primarySelected == (ISelectable)u)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
        }

        private void OnPrimaryWorkerGatherChanged(WorkerGatherer wg)
        {
            if (primarySelected != null)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
        }

        private void OnPrimaryBuildingQueueChanged(Building b)
        {
            if (primarySelected == (ISelectable)b)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
        }

        private void UpdatePrimarySelectionPanel(ISelectable sel)
        {
            if (sel == null) return;

            if (portraitImage != null)
            {
                portraitImage.enabled = sel.Icon != null;
                portraitImage.sprite = sel.Icon;
                portraitImage.color = TeamColorHelper.GetColor(sel.OwnerId);
            }

            if (selectionHealthSlider != null)
            {
                selectionHealthSlider.gameObject.SetActive(true);
                selectionHealthSlider.minValue = 0f;
                selectionHealthSlider.maxValue = Mathf.Max(1, sel.MaxHealth);
                selectionHealthSlider.value = sel.CurrentHealth;
            }

            string details = $"HP: {sel.CurrentHealth}/{sel.MaxHealth}";
            if (sel is Unit u && u.Data != null)
            {
                bool hasIron = ResearchManager.Instance != null &&
                               ResearchManager.Instance.HasTech(u.OwnerId, TechType.IronWeapons);
                int effectiveDmg = UnitCombat.CalculateFinalDamage(u.Data, UnitType.None, hasIron);
                details += $" | Dmg: {effectiveDmg} | Spd: {u.Data.moveSpeed}";

                string counterLabel = GetCounterLabel(u.Data, GameModeController.CurrentTheme);
                if (!string.IsNullOrEmpty(counterLabel))
                {
                    details += $" | {counterLabel}";
                }

                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null && wg.IsActivelyGathering)
                {
                    details += $" | Gathering {wg.ActiveResourceType} ({wg.CarriedAmount}/{wg.MaxCapacity})";
                }
            }
            else if (sel is Building b)
            {
                if (!b.IsConstructed)
                {
                    details += $" | Building: {Mathf.RoundToInt(b.ConstructionProgress * 100f)}%";
                }
                else if (b.TrainingQueue.Count > 0)
                {
                    details += $" | Queue: {b.TrainingQueue.Count}/{Building.MaxTrainingQueueSize}";
                }
            }

            if (selectionStatsText != null)
            {
                if (selectionNameText != null) selectionNameText.text = sel.DisplayName;
                selectionStatsText.text = details;
            }
            else if (selectionNameText != null)
            {
                selectionNameText.text = $"{sel.DisplayName} ({details})";
            }
        }

        private void CreateMultiSelectIcon(ISelectable item)
        {
            GameObject go;
            if (unitIconPrefab != null)
            {
                go = Instantiate(unitIconPrefab, multiSelectGrid);
            }
            else
            {
                go = new GameObject($"Icon_{item.DisplayName}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                go.transform.SetParent(multiSelectGrid, false);
            }

            Image img = go.GetComponent<Image>();
            if (img != null)
            {
                if (item.Icon != null) img.sprite = item.Icon;
                img.color = TeamColorHelper.GetColor(item.OwnerId);
            }

            TMP_Text label = go.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.text = item.DisplayName.Length > 3 ? item.DisplayName.Substring(0, 3) : item.DisplayName;
            }

            spawnedMultiIcons.Add(go);
        }

        private void PopulateCommandButtons(List<ISelectable> selectedList)
        {
            if (commandButtonGrid == null || selectedList == null || selectedList.Count == 0)
                return;

            // 1. Seçili birimler arasında Worker varsa Bina İnşa butonlarını göster
            bool hasWorker = false;
            for (int i = 0; i < selectedList.Count; i++)
            {
                if (selectedList[i] is Unit u && u.IsMine &&
                    ((u.Data != null && (u.Data.canGatherAndBuild || u.Data.unitType == UnitType.Worker)) ||
                     u.GetComponent<WorkerGatherer>() != null))
                {
                    hasWorker = true;
                    break;
                }
            }

            if (hasWorker)
            {
                ThemeData activeTheme = GameModeController.CurrentTheme;
                string houseName = activeTheme != null ? activeTheme.GetBuildingDisplayName(BuildingType.House, "House") : "House";
                string barracksName = activeTheme != null ? activeTheme.GetBuildingDisplayName(BuildingType.Barracks, "Barracks") : "Barracks";
                string stableName = activeTheme != null ? activeTheme.GetBuildingDisplayName(BuildingType.Stable, "Stable") : "Stable";

                CreateCommandButton($"{houseName}\n(30 Wood)", () =>
                {
                    if (CommandInput.Instance != null)
                        CommandInput.Instance.StartBuildingPlacement(BuildingType.House);
                });

                CreateCommandButton($"{barracksName}\n(100 Wood)", () =>
                {
                    if (CommandInput.Instance != null)
                        CommandInput.Instance.StartBuildingPlacement(BuildingType.Barracks);
                });

                CreateCommandButton($"{stableName}\n(120W 20G)", () =>
                {
                    if (CommandInput.Instance != null)
                        CommandInput.Instance.StartBuildingPlacement(BuildingType.Stable);
                });
                return;
            }

            // 2. Seçili obje tamamlanmış bir bina ise birim eğitimi ve teknoloji araştırma butonlarını göster
            if (selectedList[0] is Building b && b.IsMine && b.IsConstructed && b.Data != null)
            {
                if (b.Data.trainableUnits != null)
                {
                    ThemeData activeTheme = GameModeController.CurrentTheme;
                    for (int i = 0; i < b.Data.trainableUnits.Length; i++)
                    {
                        UnitType uType = b.Data.trainableUnits[i];
                        UnitData uData = ResourceManager.Instance != null ? ResourceManager.Instance.GetUnitData(uType) : null;
                        string unitDisplayName = activeTheme != null
                            ? (uData != null ? activeTheme.GetUnitDisplayName(uData) : activeTheme.GetUnitDisplayName(uType, uType.ToString()))
                            : (uData != null && !string.IsNullOrWhiteSpace(uData.unitName) ? uData.unitName : uType.ToString());
                        string costStr = uData != null ? FormatCostShort(uData.woodCost, uData.foodCost, uData.goldCost) : "";
                        string btnTitle = $"{unitDisplayName}\n({costStr})";

                        Building capturedBuilding = b;
                        UnitType capturedType = uType;
                        CreateCommandButton(btnTitle, () =>
                        {
                            GameCommands.RequestTrainUnit(capturedBuilding, capturedType, 1);
                            UpdatePrimarySelectionPanel(capturedBuilding);
                        });
                    }
                }

                if (b.Data.researchableTechs != null)
                {
                    for (int i = 0; i < b.Data.researchableTechs.Length; i++)
                    {
                        TechType tType = b.Data.researchableTechs[i];
                        bool alreadyDone = ResearchManager.Instance != null &&
                                           ResearchManager.Instance.HasTech(b.OwnerId, tType);

                        string label = alreadyDone
                            ? $"{tType}\n(Done)"
                            : $"Iron Wpn\n(50F 100G)";

                        Building capturedBuilding = b;
                        TechType capturedTech = tType;
                        Button btn = CreateCommandButton(label, () =>
                        {
                            GameCommands.RequestResearch(capturedBuilding, capturedTech);
                        });
                        if (btn != null && alreadyDone)
                        {
                            btn.interactable = false;
                        }
                    }
                }
            }
        }

        private string FormatCostShort(int w, int f, int g)
        {
            List<string> parts = new List<string>(3);
            if (w > 0) parts.Add($"{w}W");
            if (f > 0) parts.Add($"{f}F");
            if (g > 0) parts.Add($"{g}G");
            return string.Join(" ", parts);
        }

        private Button CreateCommandButton(string text, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go;
            if (commandButtonPrefab != null)
            {
                go = Instantiate(commandButtonPrefab, commandButtonGrid);
            }
            else
            {
                go = new GameObject("CmdButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                go.transform.SetParent(commandButtonGrid, false);
                Image bg = go.GetComponent<Image>();
                bg.color = new Color(0.20f, 0.24f, 0.32f, 0.95f);

                GameObject txtGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(go.transform, false);
                RectTransform rt = txtGo.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;

                TextMeshProUGUI tmp = txtGo.GetComponent<TextMeshProUGUI>();
                tmp.fontSize = 14f;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = Color.white;
            }

            TMP_Text label = go.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.text = text;
            }

            Button btn = go.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(onClick);
            }

            spawnedCommandButtons.Add(go);
            return btn;
        }

        public void ShowWarningToast(string message)
        {
            if (warningToastText == null) return;

            if (toastCoroutine != null)
            {
                StopCoroutine(toastCoroutine);
            }
            toastCoroutine = StartCoroutine(ToastRoutine(message));
        }

        private IEnumerator ToastRoutine(string message)
        {
            warningToastText.gameObject.SetActive(true);
            warningToastText.text = message;
            yield return new WaitForSecondsRealtime(2.5f);
            warningToastText.text = string.Empty;
            warningToastText.gameObject.SetActive(false);
            toastCoroutine = null;
        }

        private void HandleMatchEnded(bool isLocalWinner, string title)
        {
            if (matchResultPanel != null)
            {
                matchResultPanel.SetActive(true);
            }

            if (matchResultText != null)
            {
                matchResultText.text = title;
                matchResultText.color = isLocalWinner
                    ? new Color(0.25f, 0.95f, 0.35f, 1f)
                    : new Color(0.95f, 0.25f, 0.25f, 1f);
            }
        }

        /// <summary>
        /// Minimap üzerinde kendi birimlerimizi ve yalnızca GÖRÜNÜR (VisibilityService)
        /// düşman birim/binalarını çizer (FAZ 6 & Kural 9).
        /// </summary>
        private void RefreshMinimapDots()
        {
            if (minimapIconsContainer == null || GridManager.Instance == null || VisibilityService.Instance == null)
                return;

            ClearContainerList(spawnedMinimapDots);

            int localId = ResourceManager.LocalPlayerActorNumber;
            Vector2Int mapSize = GridManager.Instance.MapSize;
            Vector2 rectSize = minimapIconsContainer.rect.size;
            if (rectSize.x <= 1f || rectSize.y <= 1f)
            {
                rectSize = new Vector2(200f, 200f);
            }

            void SpawnDot(Vector2Int cell, Color col, float dotSize)
            {
                GameObject dot = new GameObject("MinimapDot", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                dot.transform.SetParent(minimapIconsContainer, false);
                RectTransform rt = dot.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.zero;
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(dotSize, dotSize);

                float nx = Mathf.Clamp01((cell.x + 0.5f) / Mathf.Max(1f, mapSize.x));
                float ny = Mathf.Clamp01((cell.y + 0.5f) / Mathf.Max(1f, mapSize.y));
                rt.anchoredPosition = new Vector2(nx * rectSize.x, ny * rectSize.y);

                Image img = dot.GetComponent<Image>();
                img.color = col;
                img.raycastTarget = false;
                spawnedMinimapDots.Add(dot);
            }

            Color myCol = TeamColorHelper.GetColor(localId);
            IReadOnlyList<Unit> myUnits = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < myUnits.Count; i++)
            {
                if (myUnits[i] != null && myUnits[i].IsAlive)
                    SpawnDot(myUnits[i].GridCell, myCol, 5f);
            }

            IReadOnlyList<Building> myBuildings = Building.GetBuildingsByOwner(localId);
            for (int i = 0; i < myBuildings.Count; i++)
            {
                if (myBuildings[i] != null && myBuildings[i].IsAlive)
                    SpawnDot(myBuildings[i].GridCell, myCol, 8f);
            }

            // Kural 9 & FAZ 6: Düşman ikonları yalnızca görünürken çizilir
            List<Unit> visibleEnemies = VisibilityService.Instance.GetVisibleEnemyUnits(localId);
            for (int i = 0; i < visibleEnemies.Count; i++)
            {
                Unit enemy = visibleEnemies[i];
                if (enemy != null && enemy.IsAlive)
                {
                    SpawnDot(enemy.GridCell, TeamColorHelper.GetColor(enemy.OwnerId), 5f);
                }
            }

            List<Building> visibleEnemyBuildings = VisibilityService.Instance.GetVisibleEnemyBuildings(localId);
            for (int i = 0; i < visibleEnemyBuildings.Count; i++)
            {
                Building b = visibleEnemyBuildings[i];
                if (b != null && b.IsAlive)
                {
                    SpawnDot(b.GridCell, TeamColorHelper.GetColor(b.OwnerId), 8f);
                }
            }
        }

        private void ClearContainerList(List<GameObject> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null)
                {
                    Destroy(list[i]);
                }
            }
            list.Clear();
        }

        /// <summary>
        /// Sahnedeki mevcut HUD objelerini isimle bulur (TopBar, WoodGroup, FoodGroup, GoldGroup,
        /// PopulationGroup/PopGroup, SelectionInfo, MultiSelectGrid, CommandPanel/ButtonGrid, MatchResultPanel).
        /// Bulamadığında uyarı loglar.
        /// </summary>
        public void AutoBindHUDByNames()
        {
            GameObject canvasGo = GameObject.Find("HUD_Canvas");
            if (canvasGo == null)
            {
                Canvas anyCanvas = FindAnyObjectByType<Canvas>();
                if (anyCanvas != null) canvasGo = anyCanvas.gameObject;
            }

            if (canvasGo == null)
            {
                Debug.LogWarning("[HUDController] HUD_Canvas sahnede bulunamadı!");
                return;
            }

            Transform root = canvasGo.transform;

            Transform topBar = FindDeepChild(root, "TopBar");
            if (topBar == null) Debug.LogWarning("[HUDController] TopBar bulunamadı!");

            BindResourceGroupText(root, "WoodGroup", ref woodValueText);
            BindResourceGroupText(root, "FoodGroup", ref foodValueText);
            BindResourceGroupText(root, "GoldGroup", ref goldValueText);

            Transform popGroup = FindDeepChild(root, "PopulationGroup");
            if (popGroup == null) popGroup = FindDeepChild(root, "PopGroup");
            if (popGroup != null && popValueText == null)
            {
                Transform val = popGroup.Find("Value");
                if (val != null) popValueText = val.GetComponent<TMP_Text>();
                if (popValueText == null) popValueText = popGroup.GetComponentInChildren<TMP_Text>();
            }
            else if (popGroup == null)
            {
                Debug.LogWarning("[HUDController] PopulationGroup / PopGroup bulunamadı!");
            }

            Transform selInfo = FindDeepChild(root, "SelectionInfo");
            if (selInfo != null)
            {
                selectionInfoRoot = selInfo.gameObject;
                if (portraitImage == null)
                {
                    Transform p = selInfo.Find("Portrait");
                    if (p != null) portraitImage = p.GetComponent<Image>();
                }
                if (selectionNameText == null)
                {
                    Transform n = selInfo.Find("NameText");
                    if (n != null) selectionNameText = n.GetComponent<TMP_Text>();
                }
                if (selectionStatsText == null)
                {
                    Transform s = selInfo.Find("StatsText");
                    if (s != null) selectionStatsText = s.GetComponent<TMP_Text>();
                }
                if (selectionHealthSlider == null)
                {
                    selectionHealthSlider = selInfo.GetComponentInChildren<Slider>(true);
                }
            }
            else
            {
                Debug.LogWarning("[HUDController] SelectionInfo bulunamadı!");
            }

            if (multiSelectGrid == null)
            {
                Transform mg = FindDeepChild(root, "MultiSelectGrid");
                if (mg != null) multiSelectGrid = mg;
                else Debug.LogWarning("[HUDController] MultiSelectGrid bulunamadı!");
            }

            if (commandButtonGrid == null)
            {
                Transform bg = FindDeepChild(root, "ButtonGrid");
                if (bg == null) bg = FindDeepChild(root, "CommandPanel");
                if (bg != null) commandButtonGrid = bg;
                else Debug.LogWarning("[HUDController] CommandPanel / ButtonGrid bulunamadı!");
            }

            if (matchResultPanel == null)
            {
                Transform mrp = FindDeepChild(root, "MatchResultPanel");
                if (mrp != null)
                {
                    matchResultPanel = mrp.gameObject;
                    Transform mrt = FindDeepChild(mrp, "MatchResultText");
                    if (mrt != null) matchResultText = mrt.GetComponent<TMP_Text>();

                    Transform exitBtn = FindDeepChild(mrp, "ExitButton");
                    if (exitBtn != null) mainMenuButton = exitBtn.GetComponent<Button>();

                    Transform playAgainBtn = FindDeepChild(mrp, "PlayAgainButton");
                    if (playAgainBtn != null) playAgainButton = playAgainBtn.GetComponent<Button>();
                }
                else
                {
                    Debug.LogWarning("[HUDController] MatchResultPanel bulunamadı!");
                }
            }

            if (warningToastText == null)
            {
                Transform toast = FindDeepChild(root, "WarningToastText");
                if (toast != null) warningToastText = toast.GetComponent<TMP_Text>();
            }

            if (techStatusText == null)
            {
                Transform techTr = FindDeepChild(root, "TechStatusText");
                if (techTr != null) techStatusText = techTr.GetComponent<TMP_Text>();
            }

            if (modeStatusText == null)
            {
                Transform modeTr = FindDeepChild(root, "ModeStatusText");
                if (modeTr != null)
                {
                    modeStatusText = modeTr.GetComponent<TMP_Text>();
                }
                else if (showModeLabelInHud && topBar != null)
                {
                    GameObject modeBadgeGo = new GameObject("ModeStatusText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    modeBadgeGo.transform.SetParent(topBar, false);
                    RectTransform rt = modeBadgeGo.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(1f, 0.5f);
                    rt.anchorMax = new Vector2(1f, 0.5f);
                    rt.pivot = new Vector2(1f, 0.5f);
                    rt.anchoredPosition = new Vector2(-115f, 0f);
                    rt.sizeDelta = new Vector2(180f, 32f);

                    TextMeshProUGUI tmp = modeBadgeGo.GetComponent<TextMeshProUGUI>();
                    tmp.fontSize = 15f;
                    tmp.alignment = TextAlignmentOptions.Right;
                    tmp.color = new Color(0.85f, 0.92f, 1f, 0.9f);
                    tmp.raycastTarget = false;
                    modeStatusText = tmp;
                }
            }

            if (minimapRect == null)
            {
                Transform mm = FindDeepChild(root, "Minimap");
                if (mm != null) minimapRect = mm as RectTransform;
            }

            if (minimapIconsContainer == null)
            {
                Transform mic = FindDeepChild(root, "MinimapIconsContainer");
                if (mic != null) minimapIconsContainer = mic as RectTransform;
                else if (minimapRect != null) minimapIconsContainer = minimapRect;
            }

            WireMatchResultAndPauseButtons(root);
        }

        private void WireMatchResultAndPauseButtons(Transform root)
        {
            if (playAgainButton != null)
            {
                TMP_Text playAgainLbl = playAgainButton.GetComponentInChildren<TMP_Text>(true);
                if (playAgainLbl != null) playAgainLbl.text = "Play Again";

                playAgainButton.onClick.RemoveAllListeners();
                playAgainButton.onClick.AddListener(() =>
                {
                    if (MatchManager.Instance != null) MatchManager.Instance.OnPlayAgainClicked();
                });
            }

            if (mainMenuButton != null)
            {
                TMP_Text mainMenuLbl = mainMenuButton.GetComponentInChildren<TMP_Text>(true);
                if (mainMenuLbl != null) mainMenuLbl.text = "Main Menu";

                mainMenuButton.onClick.RemoveAllListeners();
                mainMenuButton.onClick.AddListener(() =>
                {
                    if (MatchManager.Instance != null) MatchManager.Instance.OnMainMenuClicked();
                });
            }

            // Mevcut PausePanel butonlarını bozmadan çalışma zamanı işlevlerini bağla
            Transform pausePanel = FindDeepChild(root, "PausePanel");
            Transform pauseBtnTr = FindDeepChild(root, "PauseButton");
            if (pausePanel != null && pauseBtnTr != null)
            {
                Button pauseBtn = pauseBtnTr.GetComponent<Button>();
                if (pauseBtn != null)
                {
                    pauseBtn.onClick.RemoveAllListeners();
                    pauseBtn.onClick.AddListener(() => pausePanel.gameObject.SetActive(!pausePanel.gameObject.activeSelf));
                }

                Transform resumeTr = FindDeepChild(pausePanel, "ResumeButton");
                if (resumeTr != null)
                {
                    Button resumeBtn = resumeTr.GetComponent<Button>();
                    if (resumeBtn != null)
                    {
                        resumeBtn.onClick.RemoveAllListeners();
                        resumeBtn.onClick.AddListener(() => pausePanel.gameObject.SetActive(false));
                    }
                }

                Transform leaveTr = FindDeepChild(pausePanel, "LeaveMatchButton");
                if (leaveTr != null)
                {
                    Button leaveBtn = leaveTr.GetComponent<Button>();
                    if (leaveBtn != null)
                    {
                        leaveBtn.onClick.RemoveAllListeners();
                        leaveBtn.onClick.AddListener(() =>
                        {
                            if (MatchManager.Instance != null) MatchManager.Instance.OnMainMenuClicked();
                        });
                    }
                }
            }
        }

        private void BindResourceGroupText(Transform root, string groupName, ref TMP_Text targetText)
        {
            if (targetText != null) return;
            Transform grp = FindDeepChild(root, groupName);
            if (grp == null)
            {
                Debug.LogWarning($"[HUDController] {groupName} bulunamadı!");
                return;
            }
            Transform val = grp.Find("Value");
            if (val != null) targetText = val.GetComponent<TMP_Text>();
            if (targetText == null) targetText = grp.GetComponentInChildren<TMP_Text>();
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            if (parent == null) return null;
            if (parent.name == targetName) return parent;

            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindDeepChild(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
