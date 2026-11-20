using System.Collections;
using System.Collections.Generic;
using RTS.Buildings;
using RTS.Combat;
using RTS.Core;
using RTS.Fog;
using RTS.Localization;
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

        [Header("Alt Panel - Seçim Bilgisi (SelectionInfo)")]
        [SerializeField] private GameObject selectionInfoRoot;
        [SerializeField] private Image portraitImage;
        [SerializeField] private TMP_Text selectionNameText;
        [SerializeField] private TMP_Text selectionStatsText;
        [SerializeField] private Slider selectionHealthSlider;

        [Header("Alt Panel - Komut Butonları")]
        [SerializeField] private Transform commandButtonGrid;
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

        private readonly List<GameObject> spawnedCommandButtons = new List<GameObject>();

        // Minimap noktaları her güncellemede silinip yeniden oluşturulmak yerine havuzdan kullanılır
        private readonly List<Image> minimapDotPool = new List<Image>();
        private int minimapDotsUsed;

        private ISelectable primarySelected;
        private bool primaryBuildingWasConstructed;
        private int currentSelectionCount;
        private Coroutine toastCoroutine;

        // Portre artık takım rengiyle boyanmaz; takım rengi bu çerçeveye uygulanır.
        private Image portraitFrame;

        // Dil değiştiğinde ekrandaki dinamik metinleri yeniden yazabilmek için son durumlar (İngilizce / ham veri)
        private string lastToastMessage;
        private bool hasMatchResult;
        private bool lastMatchLocalWinner;
        private string lastMatchTitle;
        private bool hasResearchProgress;
        private TechType lastResearchTech;
        private float lastResearchProgress;

        private void Awake()
        {
            Instance = this;

            // Görünüm sahneye kaydedilidir (Tools/RTS/Apply UI Theme To Scenes); burada sadece referanslar bağlanır.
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

            // Başlangıç birimleri HUD'un Start'ından önce seçilmiş olabilir (ör. offline modda spawn aynı karede olur);
            // boş listeyle yenilemek seçili birimleri HUD'da "No Selection" gibi gösterirdi.
            RefreshSelectionUI(SelectionManager.Instance != null
                ? new List<ISelectable>(SelectionManager.Instance.CurrentSelection)
                : new List<ISelectable>());
            RefreshTechBadge();
            RefreshThemeHudIcons();
        }

        private void OnDisable()
        {
            UnsubscribeEvents();
        }

        /// <summary>Kurulum aracı için. Çoklu seçim ızgarası kaldırıldığından (yerini sohbet paneli aldı) ikon prefab'ı artık kullanılmaz.</summary>
        public void SetPrefabs(GameObject iconPrefab, GameObject cmdBtnPrefab)
        {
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
                MatchManager.Instance.OnRematchStateChanged += HandleRematchStateChanged;
            }

            if (ResearchManager.Instance != null)
            {
                ResearchManager.Instance.OnTechResearched += HandleTechResearched;
                ResearchManager.Instance.OnResearchProgressChanged += HandleResearchProgress;
                ResearchManager.Instance.OnResearchCancelled += HandleResearchCancelled;
            }

            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.OnVisibilityUpdated += RefreshMinimapDots;
            }

            GameCommands.OnActionRejected += ShowWarningToast;
            Mine.OnMineStateChanged += HandleMineStateChanged;
            DefenseTower.OnTowerStateChanged += HandleTowerStateChanged;
            HealthCenter.OnHealthCenterChanged += HandleHealthCenterChanged;
            Building.OnMaintenanceChanged += HandleMaintenanceChanged;
            Building.OnDemolished += HandleBuildingDemolished;
            UnitHealSeeker.OnHealStateChanged += HandleHealStateChanged;
            Loc.LanguageChanged += HandleLanguageChanged;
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
                MatchManager.Instance.OnRematchStateChanged -= HandleRematchStateChanged;
            }

            if (ResearchManager.Instance != null)
            {
                ResearchManager.Instance.OnTechResearched -= HandleTechResearched;
                ResearchManager.Instance.OnResearchProgressChanged -= HandleResearchProgress;
                ResearchManager.Instance.OnResearchCancelled -= HandleResearchCancelled;
            }

            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.OnVisibilityUpdated -= RefreshMinimapDots;
            }

            GameCommands.OnActionRejected -= ShowWarningToast;
            Mine.OnMineStateChanged -= HandleMineStateChanged;
            DefenseTower.OnTowerStateChanged -= HandleTowerStateChanged;
            HealthCenter.OnHealthCenterChanged -= HandleHealthCenterChanged;
            Building.OnMaintenanceChanged -= HandleMaintenanceChanged;
            Building.OnDemolished -= HandleBuildingDemolished;
            UnitHealSeeker.OnHealStateChanged -= HandleHealStateChanged;
            Loc.LanguageChanged -= HandleLanguageChanged;
            UnbindPrimarySelectedEvents();
        }

        /// <summary>
        /// Dil değişti (oyun sürerken ayarlardan): seçim paneli, komut butonları, üst bar rozetleri,
        /// açık uyarı mesajı ve maç sonu paneli etkin dilde anında yeniden yazılır.
        /// </summary>
        private void HandleLanguageChanged()
        {
            if (SelectionManager.Instance != null)
            {
                RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
            }

            if (hasResearchProgress && ResearchManager.Instance != null && ResearchManager.Instance.IsResearching)
            {
                HandleResearchProgress(lastResearchTech, lastResearchProgress);
            }
            else
            {
                RefreshTechBadge();
            }

            WireMatchResultButtonLabels();
            RefreshPlayAgainButton();

            if (hasMatchResult)
            {
                ApplyMatchResultText();
            }

            if (toastCoroutine != null && warningToastText != null && !string.IsNullOrEmpty(lastToastMessage))
            {
                warningToastText.text = Loc.T(lastToastMessage);
            }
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
                string techName = UpgradeCatalog.GetTechDisplayName(GameModeController.CurrentModeType, techType);
                string effect = UpgradeCatalog.TryGetTier(techType, out UpgradeLine line, out int level)
                    ? " " + UpgradeCatalog.GetEffectDescription(line, level) + "."
                    : string.Empty;
                // Mesaj İngilizce kurulur; uyarı kutusu etkin dile çevirir (dil değişirse yeniden çevrilir)
                ShowWarningToast($"{techName} completed!{effect}");
                if (SelectionManager.Instance != null)
                {
                    RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
                }
            }
        }

        private void HandleResearchCancelled(TechType techType)
        {
            RefreshTechBadge();
            string techName = UpgradeCatalog.GetTechDisplayName(GameModeController.CurrentModeType, techType);
            ShowWarningToast($"{techName} cancelled: research building was destroyed. Resources refunded.");
            if (SelectionManager.Instance != null)
            {
                RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
            }
        }

        private void HandleResearchProgress(TechType techType, float progress)
        {
            if (techStatusText != null && ResearchManager.Instance != null && ResearchManager.Instance.IsResearching)
            {
                hasResearchProgress = true;
                lastResearchTech = techType;
                lastResearchProgress = progress;

                int pct = Mathf.RoundToInt(progress * 100f);
                string techName = UpgradeCatalog.GetTechDisplayName(GameModeController.CurrentModeType, techType);
                Loc.SetText(techStatusText, Loc.F("Researching: {0} ({1}%)", Loc.T(techName), pct));
            }
        }

        private void RefreshTechBadge()
        {
            if (techStatusText == null) return;

            if (ResearchManager.Instance == null)
            {
                techStatusText.text = string.Empty;
                return;
            }

            if (ResearchManager.Instance.IsResearching)
                return; // İlerleme metni HandleResearchProgress tarafından yazılır

            hasResearchProgress = false;

            // Mevcut silah ve zırh kademesi (örn. "Weapons: Copper  |  Armor: None")
            int localId = ResourceManager.LocalPlayerActorNumber;
            GameMode mode = GameModeController.CurrentModeType;
            int weaponLevel = ResearchManager.Instance.GetWeaponLevel(localId);
            int armorLevel = ResearchManager.Instance.GetArmorLevel(localId);
            int wallLevel = ResearchManager.Instance.GetUpgradeLevel(localId, UpgradeLine.Wall);
            Loc.SetText(techStatusText, Loc.F("Weapons: {0}  |  Armor: {1}  |  Walls: {2}",
                Loc.TMaterial(UpgradeCatalog.GetMaterialName(mode, UpgradeLine.Weapon, weaponLevel)),
                Loc.TMaterial(UpgradeCatalog.GetMaterialName(mode, UpgradeLine.Armor, armorLevel)),
                Loc.TMaterial(UpgradeCatalog.GetMaterialName(mode, UpgradeLine.Wall, wallLevel))));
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
            ClearContainerList(spawnedCommandButtons);

            currentSelectionCount = selectedList != null ? selectedList.Count : 0;

            if (selectedList == null || selectedList.Count == 0)
            {
                if (selectionNameText != null)
                {
                    selectionNameText.text = $"<color=#{ColorUtility.ToHtmlStringRGB(UITheme.TextMuted)}>{Loc.T("No Selection")}</color>";
                }
                if (selectionStatsText != null)
                {
                    selectionStatsText.text = $"<color=#{ColorUtility.ToHtmlStringRGB(UITheme.TextMuted)}><i>{Loc.T("Click a unit or drag to select a group.")}</i></color>";
                }
                if (portraitImage != null) portraitImage.enabled = false;
                if (portraitFrame != null) portraitFrame.color = UITheme.BorderStrong;
                if (selectionHealthSlider != null) selectionHealthSlider.gameObject.SetActive(false);
                return;
            }

            primarySelected = selectedList[0];
            BindPrimarySelectedEvents(primarySelected);
            UpdatePrimarySelectionPanel(primarySelected);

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
                b.OnStateChanged += OnPrimaryBuildingStateChanged;
                primaryBuildingWasConstructed = b.IsConstructed;
                primaryMaintenanceKey = MaintenanceButtonKey(b);
            }
        }

        private void UnbindPrimarySelectedEvents()
        {
            if (primarySelected is Unit u)
            {
                u.OnDamaged -= OnPrimaryUnitDamaged;
                // Birim bu arada yok edilmiş olabilir (ör. Play modundan çıkarken); yok edilmiş objede GetComponent hata verir
                WorkerGatherer wg = u != null ? u.GetComponent<WorkerGatherer>() : null;
                if (wg != null)
                {
                    wg.OnGatherStateChanged -= OnPrimaryWorkerGatherChanged;
                }
            }
            else if (primarySelected is Building b)
            {
                b.OnQueueChanged -= OnPrimaryBuildingQueueChanged;
                b.OnStateChanged -= OnPrimaryBuildingStateChanged;
            }
            primarySelected = null;
        }

        /// <summary>
        /// Seçili binanın canı / inşa yüzdesi değiştiğinde paneli günceller;
        /// inşa tamamlandıysa eğitim / araştırma butonlarının çıkması için seçim arayüzünü baştan kurar.
        /// </summary>
        private void OnPrimaryBuildingStateChanged(Building b)
        {
            if (primarySelected != (ISelectable)b) return;

            if (b.IsConstructed && !primaryBuildingWasConstructed)
            {
                primaryBuildingWasConstructed = true;
                if (SelectionManager.Instance != null)
                {
                    RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
                    return;
                }
            }

            // Hasar / tamir ücreti / bakım işi değişti: Tamir - Yık - İptal butonları yeniden kurulsun
            string key = MaintenanceButtonKey(b);
            if (key != primaryMaintenanceKey && SelectionManager.Instance != null)
            {
                primaryMaintenanceKey = key;
                RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
                return;
            }

            UpdatePrimarySelectionPanel(primarySelected);
        }

        private string primaryMaintenanceKey = string.Empty;

        /// <summary>Bakım butonlarını etkileyen durum (değişince butonlar yeniden kurulur; ilerleme yüzdesi dahil değildir).</summary>
        private static string MaintenanceButtonKey(Building b)
        {
            if (b == null || !b.IsMine || !b.IsConstructed) return string.Empty;
            ResourceCost c = b.RepairCost;
            return $"{b.IsDamaged}|{c.Wood}|{c.Food}|{c.Gold}|{(int)b.MaintenanceJob}|{b.IsMaintenanceWorkerWorking}|{b.IsOnFire}|{b.TrainingQueue.Count > 0}";
        }

        /// <summary>
        /// Seçili madenin işçi durumu değişti (veya seçili işçi bir madende çalışıyor):
        /// "Assign / Remove Worker" butonları ve durum satırı yenilensin.
        /// </summary>
        private void HandleMineStateChanged(Mine mine)
        {
            if (mine == null || primarySelected == null || SelectionManager.Instance == null) return;

            bool selectedIsThisMine = primarySelected is Building b && b == mine.Building;
            if (selectedIsThisMine)
            {
                RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
            }
            else if (primarySelected is Unit)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
        }

        /// <summary>
        /// Seçili kulenin asker durumu değişti (veya seçili asker bir kuleye gidiyor):
        /// "Assign / Remove Soldier" butonları ve durum satırı yenilensin.
        /// </summary>
        private void HandleTowerStateChanged(DefenseTower tower)
        {
            if (tower == null || primarySelected == null || SelectionManager.Instance == null) return;

            bool selectedIsThisTower = primarySelected is Building b && b == tower.Building;
            if (selectedIsThisTower)
            {
                RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
            }
            else if (primarySelected is Unit)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
        }

        /// <summary>Seçili sağlık merkezinin hasta / yolda sayısı değişti: durum satırı yenilensin.</summary>
        private void HandleHealthCenterChanged(HealthCenter center)
        {
            if (center == null || primarySelected == null) return;
            if (primarySelected is Building b && b == center.Building)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
        }

        /// <summary>
        /// Seçili binada tamir / yıkım başladı, işçi vardı veya iş bitti: butonlar (Tamir / Yık / İptal) ve durum satırı
        /// yenilensin. Seçili işçi bu işi yapıyorsa yalnızca paneli güncellenir.
        /// </summary>
        private void HandleMaintenanceChanged(Building building)
        {
            if (building == null || primarySelected == null || SelectionManager.Instance == null) return;
            if (primarySelected is Building b && b == building)
            {
                if (building.IsDemolished) return; // bina kaldırılıyor; seçim OnDestroy'da bırakılır
                RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
            }
            else if (primarySelected is Unit)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
        }

        /// <summary>Kendi binamızın yıkımı bitti: iade edilen kaynak kısa mesajla gösterilir.</summary>
        private void HandleBuildingDemolished(Building building, ResourceCost refund)
        {
            if (building == null || !building.IsMine) return;
            string name = Loc.T(building.DisplayName);
            string amount = refund.IsZero ? Loc.T("nothing") : FormatCostShort(refund.Wood, refund.Food, refund.Gold);
            ShowWarningToast(Loc.F("{0} demolished: +{1} refunded", name, amount));
        }

        /// <summary>Seçili birim iyileşmeye gitti / vazgeçti: durum satırı yenilensin.</summary>
        private void HandleHealStateChanged(UnitHealSeeker seeker)
        {
            if (seeker == null || primarySelected == null) return;
            if (primarySelected is Unit u && u == seeker.Unit)
            {
                UpdatePrimarySelectionPanel(primarySelected);
            }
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
            // Kuyruk boşalınca / dolunca "Yık" butonunun etkinliği değişir: bakım anahtarı kontrolü aynı yoldan yapılır
            OnPrimaryBuildingStateChanged(b);
        }

        private void UpdatePrimarySelectionPanel(ISelectable sel)
        {
            if (sel == null) return;

            if (portraitImage != null)
            {
                portraitImage.enabled = sel.Icon != null;
                portraitImage.sprite = sel.Icon;
                // Görsel kendi renkleriyle gösterilir (eskiden takım rengiyle çarpıldığı için mavimsi görünüyordu)
                portraitImage.color = Color.white;
                portraitImage.preserveAspect = true;
            }

            Color teamColor = TeamColorHelper.GetColor(sel.OwnerId);
            if (portraitFrame != null)
            {
                portraitFrame.color = teamColor;
            }

            if (selectionHealthSlider != null)
            {
                selectionHealthSlider.gameObject.SetActive(true);
                selectionHealthSlider.minValue = 0f;
                selectionHealthSlider.maxValue = Mathf.Max(1, sel.MaxHealth);
                selectionHealthSlider.value = sel.CurrentHealth;

                if (selectionHealthSlider.fillRect != null)
                {
                    Image fill = selectionHealthSlider.fillRect.GetComponent<Image>();
                    if (fill != null)
                    {
                        float ratio = sel.MaxHealth > 0 ? (float)sel.CurrentHealth / sel.MaxHealth : 0f;
                        fill.color = UITheme.HealthColor(ratio);
                    }
                }
            }

            string muted = ColorUtility.ToHtmlStringRGB(UITheme.TextMuted);
            string accent = ColorUtility.ToHtmlStringRGB(UITheme.Accent);

            // Satırlar etkin dilde kurulur (dil değişince HandleLanguageChanged paneli baştan yazar)
            List<string> lines = new List<string>(4)
            {
                $"<color=#{muted}>{Loc.T("HP")}</color>  {sel.CurrentHealth} / {sel.MaxHealth}"
            };

            if (sel is Unit u && u.Data != null)
            {
                // Yükseltme kademeleri yereldir: yalnızca kendi birimlerimiz için bilinir
                bool ownUnit = u.IsMine;
                float weaponMult = ownUnit && ResearchManager.Instance != null
                    ? ResearchManager.Instance.GetDamageMultiplier(u.OwnerId, u.Data)
                    : 1f;
                int effectiveDmg = UnitCombat.CalculateFinalDamage(u.Data, UnitType.None, weaponMult);
                lines[0] += $"     <color=#{muted}>{Loc.T("DMG")}</color>  {effectiveDmg}     <color=#{muted}>{Loc.T("SPD")}</color>  {u.Data.moveSpeed}";

                if (ownUnit && ResearchManager.Instance != null && UpgradeCatalog.AppliesTo(u.Data))
                {
                    GameMode mode = GameModeController.CurrentModeType;
                    int weaponLevel = ResearchManager.Instance.GetWeaponLevel(u.OwnerId);
                    int armorLevel = ResearchManager.Instance.GetArmorLevel(u.OwnerId);
                    int armorPct = Mathf.RoundToInt(UpgradeCatalog.GetArmorDamageReduction(armorLevel) * 100f);
                    string weaponName = Loc.TMaterial(UpgradeCatalog.GetMaterialName(mode, UpgradeLine.Weapon, weaponLevel));
                    string armorName = Loc.TMaterial(UpgradeCatalog.GetMaterialName(mode, UpgradeLine.Armor, armorLevel));
                    lines.Add($"<color=#{muted}>{Loc.T("WEAPON")}</color>  {weaponName}     <color=#{muted}>{Loc.T("ARMOR")}</color>  {armorName}" +
                              (armorPct > 0 ? $" <color=#{muted}>(-{armorPct}%)</color>" : string.Empty));
                }

                string counterLabel = Loc.T(GetCounterLabel(u.Data, GameModeController.CurrentTheme));
                if (!string.IsNullOrEmpty(counterLabel))
                {
                    lines.Add($"<color=#{accent}>{counterLabel}</color>");
                }

                // Sci-Fi tankı: roket hasarı, dolum süresi ve menzil
                if (DefenseTowerRules.IsRocketTank(u.Data))
                {
                    int rocketDmg = Mathf.Max(1, Mathf.RoundToInt(effectiveDmg * DefenseTowerRules.TankRocketDamageMultiplier));
                    string sec = Loc.Pick("s", " sn");
                    lines.Add($"<color=#{muted}>{Loc.T("ROCKET")}</color>  {Loc.F("{0} dmg", rocketDmg)}     " +
                              $"<color=#{muted}>{Loc.T("RELOAD")}</color>  {DefenseTowerRules.TankRocketCooldown:0.#}{sec}     " +
                              $"<color=#{muted}>{Loc.T("RANGE")}</color>  {DefenseTowerRules.TankRocketRange:0.#}");
                }

                // Kuleye görevlendirilen asker (kuleye giderken seçilebilir)
                DefenseTower assignedTower = u.IsMine ? DefenseTower.FindTowerAssignedTo(u) : null;
                if (assignedTower != null)
                {
                    string towerState = Loc.T(assignedTower.GetSoldierStatusText());
                    if (!string.IsNullOrEmpty(towerState))
                    {
                        lines.Add($"<color=#{accent}>{towerState}</color>");
                    }
                }

                WorkerGatherer wg = u.GetComponent<WorkerGatherer>();
                if (wg != null && wg.IsFirefighting)
                {
                    string fireHex = ColorUtility.ToHtmlStringRGB(DisasterPopup.FireBorderColor);
                    string fireState = Loc.T(wg.IsExtinguishing ? "Extinguishing fire" : "Running to the fire");
                    lines.Add($"<color=#{fireHex}>{fireState}</color>");
                }
                else if (wg != null && wg.IsDoingMaintenance && wg.MaintenanceBuilding != null)
                {
                    Building mb = wg.MaintenanceBuilding;
                    string jobLine = Loc.F(wg.MaintenanceStatusKey, Loc.T(mb.DisplayName));
                    string pctText = wg.IsWorkingOnMaintenance
                        ? $"  <color=#{muted}>{Mathf.FloorToInt(mb.MaintenanceProgress * 100f)}%</color>"
                        : string.Empty;
                    lines.Add($"<color=#{accent}>{jobLine}</color>{pctText}");
                }
                else if (wg != null && wg.IsMining)
                {
                    string goldHex = ColorUtility.ToHtmlStringRGB(UITheme.Gold);
                    string mineState = Loc.T(wg.MiningStatusText);
                    lines.Add($"<color=#{goldHex}>{mineState}</color>");
                }
                else if (wg != null && wg.IsFarming)
                {
                    lines.Add(Loc.T(wg.FarmingStatusText));
                }
                else if (wg != null && wg.IsActivelyGathering)
                {
                    string resourceName = Loc.T(wg.ActiveResourceType.ToString());
                    lines.Add($"{Loc.F("Gathering {0}", resourceName)}  <color=#{muted}>({wg.CarriedAmount}/{wg.MaxCapacity})</color>");
                }

                // Sağlık merkezine giden yaralı birim (içerideyken seçilemez)
                UnitHealSeeker healSeeker = u.IsMine ? u.GetComponent<UnitHealSeeker>() : null;
                if (healSeeker != null && healSeeker.IsGoingToHeal)
                {
                    string healHex = ColorUtility.ToHtmlStringRGB(UITheme.Success);
                    lines.Add($"<color=#{healHex}>{Loc.F("Going to the {0} to heal", Loc.T(HealthCenterRules.DisplayName))}</color>");
                }

                // Farklı türlerden birlikte taşınan yük (Town Center'da hepsi birlikte bırakılır)
                // Tek tür taşınırken toplama satırı zaten miktarı gösterir; satır yalnızca karışık yük veya başka iş sırasında eklenir
                if (wg != null && wg.CarriedAmount > 0 &&
                    (!wg.IsActivelyGathering || wg.GetCarriedAmount(wg.ActiveResourceType) != wg.CarriedAmount))
                {
                    string carry = "";
                    foreach (ResourceType rt in new[] { ResourceType.Wood, ResourceType.Food, ResourceType.Gold })
                    {
                        int amt = wg.GetCarriedAmount(rt);
                        if (amt <= 0) continue;
                        carry += (carry.Length > 0 ? ", " : "") + $"{amt} {Loc.T(rt.ToString())}";
                    }
                    if (carry.Length > 0)
                    {
                        lines.Add($"<color=#{muted}>{Loc.F("Carrying: {0}", carry)}</color>");
                    }
                }
            }
            else if (sel is Building b)
            {
                if (b.IsOnFire)
                {
                    string fireHex = ColorUtility.ToHtmlStringRGB(DisasterPopup.FireBorderColor);
                    lines.Add($"<color=#{fireHex}>{Loc.T("On fire!")}</color>");
                }

                if (!b.IsConstructed)
                {
                    int pct = Mathf.RoundToInt(b.ConstructionProgress * 100f);
                    lines.Add($"<color=#{accent}>{Loc.T("Under construction")}</color>  {pct}%");
                }
                else if (b.TrainingQueue.Count > 0)
                {
                    lines.Add($"<color=#{muted}>{Loc.T("Training queue")}</color>  {b.TrainingQueue.Count} / {Building.MaxTrainingQueueSize}");
                }

                // Tamir / yıkım durumu (yalnızca kendi binamız; iş sahibin client'ında yürür)
                if (b.IsMine && b.HasMaintenanceJob)
                {
                    string jobName = Loc.T(b.IsBeingRepaired ? "Repairing" : "Being demolished");
                    string jobState = b.IsMaintenanceWorkerWorking
                        ? $"{Mathf.FloorToInt(b.MaintenanceProgress * 100f)}%"
                        : $"<color=#{muted}>{Loc.T("Worker on the way")}</color>";
                    lines.Add($"<color=#{accent}>{jobName}</color>  {jobState}");
                }

                Mine mine = b.IsConstructed ? Mine.FromBuilding(b) : null;
                if (mine != null)
                {
                    string goldHex = ColorUtility.ToHtmlStringRGB(UITheme.Gold);
                    string workerLine = $"<color=#{muted}>{Loc.T("WORKER")}</color>  {mine.WorkerCount} / {MineRules.MaxWorkers}";
                    string rateText = Loc.F("+{0} gold / {1}s", MineRules.GoldPerCycle,
                        MineRules.CycleSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));

                    switch (mine.WorkerState)
                    {
                        case MineWorkerState.Working:
                            lines.Add($"{workerLine}     <color=#{goldHex}>{Loc.F("Producing {0}", rateText)}</color>");
                            break;
                        case MineWorkerState.Assigned:
                            lines.Add($"{workerLine}     <color=#{accent}>{Loc.T("Worker on the way")}</color>");
                            break;
                        default:
                            lines.Add($"{workerLine}     <color=#{muted}>{Loc.F("Idle - assign a worker ({0})", rateText)}</color>");
                            break;
                    }
                }

                HealthCenter healthCenter = b.IsConstructed ? HealthCenter.FromBuilding(b) : null;
                if (healthCenter != null)
                {
                    string healHex = ColorUtility.ToHtmlStringRGB(UITheme.Success);
                    int pct = HealthCenterRules.LowHealthThresholdPercent;
                    string patientLine = $"<color=#{muted}>{Loc.T("PATIENTS")}</color>  {healthCenter.PatientCount} / {HealthCenterRules.Capacity}";
                    if (healthCenter.PatientCount > 0)
                    {
                        lines.Add($"{patientLine}     <color=#{healHex}>{Loc.T("Healing")}</color>");
                    }
                    else if (b.IsMine && healthCenter.ReservedCount > 0)
                    {
                        lines.Add($"{patientLine}     <color=#{accent}>{Loc.F("{0} on the way", healthCenter.ReservedCount)}</color>");
                    }
                    else
                    {
                        lines.Add(patientLine);
                    }
                    lines.Add($"<color=#{muted}>{Loc.F("Units below {0}% HP come here when idle ({1}s)", pct, HealthCenterRules.HealSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))}</color>");
                }

                Wall wall = Wall.FromBuilding(b);
                if (wall != null)
                {
                    GameMode wallMode = GameModeController.CurrentModeType;
                    string material = Loc.TMaterial(WallRules.GetMaterialName(wallMode, wall.Tier));
                    string nextInfo = wall.Tier < WallRules.MaxLevel
                        ? $"     <color=#{muted}>{Loc.F("Next: {0} ({1} HP)", Loc.TMaterial(WallRules.GetMaterialName(wallMode, wall.Tier + 1)), WallRules.GetMaxHealth(wallMode, wall.Tier + 1))}</color>"
                        : $"     <color=#{muted}>{Loc.T("MAX")}</color>";
                    lines.Add($"<color=#{muted}>{Loc.T("MATERIAL")}</color>  {material}  <color=#{muted}>({wall.Tier + 1}/{WallRules.TierCount})</color>" +
                              (b.IsMine ? nextInfo : string.Empty));
                }

                DefenseTower tower = DefenseTower.FromBuilding(b);
                if (tower != null)
                {
                    GameMode mode = GameModeController.CurrentModeType;
                    string shotName = Loc.T(mode == GameMode.SciFi ? "rocket" : "arrow");
                    string statsText = Loc.F("{0} dmg {1} / {2}s, range {3}", DefenseTowerRules.AttackDamage, shotName,
                        DefenseTowerRules.AttackCooldown.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
                        DefenseTowerRules.AttackRange.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));

                    if (b.IsConstructed)
                    {
                        string soldierLine = $"<color=#{muted}>{Loc.T("SOLDIER")}</color>  {tower.GarrisonCount} / {DefenseTowerRules.MaxGarrison}";

                        switch (tower.GarrisonState)
                        {
                            case TowerGarrisonState.Manned:
                                lines.Add($"{soldierLine}     <color=#{accent}>{Loc.F("On duty - {0}", statsText)}</color>");
                                break;
                            case TowerGarrisonState.Assigned:
                                lines.Add($"{soldierLine}     <color=#{accent}>{Loc.T("Soldier on the way")}</color>");
                                break;
                            default:
                                lines.Add($"{soldierLine}     <color=#{muted}>{Loc.F("Unmanned - assign a {0}", Loc.T(DefenseTowerRules.GetGarrisonUnitLabel(mode)))}</color>");
                                break;
                        }
                    }

                    // Kuleye yalnızca belirli birim saldırabilir (Medieval: Archer, Sci-Fi: Tank)
                    lines.Add($"<color=#{muted}>{Loc.T(DefenseTowerRules.GetAttackRestrictionMessage(mode)).TrimEnd('!')}</color>");
                }
            }

            string shownName = Loc.T(sel.DisplayName);
            if (selectionStatsText != null)
            {
                if (selectionNameText != null)
                {
                    string extra = currentSelectionCount > 1
                        ? $"  <size=70%><color=#{muted}>{Loc.F("+{0} more", currentSelectionCount - 1)}</color></size>"
                        : string.Empty;
                    selectionNameText.text = $"<noparse>{shownName}</noparse>{extra}";
                }
                selectionStatsText.text = string.Join("\n", lines);
            }
            else if (selectionNameText != null)
            {
                // İstatistik alanı olmayan eski HUD: tüm satırlar tek satırda, renk etiketleri olmadan
                string details = System.Text.RegularExpressions.Regex.Replace(string.Join(" | ", lines), "<[^>]+>", string.Empty);
                selectionNameText.text = $"{shownName} ({details})";
            }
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
                // İnşa butonları: isim aktif temadan, maliyet BuildingData'dan okunur (kodda sabit fiyat tutulmaz).
                // Silah / zırh araştırma binası: Medieval'da Blacksmith, Sci-Fi'da Tech Lab.
                CreateBuildButton(BuildingType.House, "House", 30, 0, 0);
                CreateBuildButton(BuildingType.Barracks, "Barracks", 100, 0, 0);
                CreateBuildButton(BuildingType.Stable, "Stable", 120, 0, 20);
                CreateBuildButton(BuildingType.Blacksmith, "Blacksmith", 120, 0, 40);
                // Maden yalnızca altınla kurulur (Medieval: Mine, Sci-Fi: Gold Refinery)
                CreateBuildButton(BuildingType.Mine, "Mine", 0, 0, MineRules.DefaultGoldCost);
                // Savunma kulesi yalnızca altınla kurulur (Medieval: Archer Tower, Sci-Fi: Rocket Turret)
                CreateBuildButton(BuildingType.DefenseTower, DefenseTowerRules.GetDefaultDisplayName(GameModeController.CurrentModeType),
                    0, 0, DefenseTowerRules.DefaultGoldCost);
                // Sağlık merkezi: yaralı birimler (%30 altı) kendiliğinden gelip iyileşir (Medieval: Health Center, Sci-Fi: Med Bay)
                CreateBuildButton(BuildingType.HealthCenter, HealthCenterRules.GetDefaultDisplayName(GameModeController.CurrentModeType),
                    HealthCenterRules.DefaultWoodCost, HealthCenterRules.DefaultFoodCost, HealthCenterRules.DefaultGoldCost);
                // Duvar: güncel malzemeyle (Wood / Stone / Brick, Cement / Iron / Obsidian) çizilir, maliyet hep aynıdır
                CreateWallButton();
                CreateFarmButton();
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
                        string unitDisplayName = Loc.T(activeTheme != null
                            ? (uData != null ? activeTheme.GetUnitDisplayName(uData) : activeTheme.GetUnitDisplayName(uType, uType.ToString()))
                            : (uData != null && !string.IsNullOrWhiteSpace(uData.unitName) ? uData.unitName : uType.ToString()));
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

                // Maden: tek işçi atanabilir veya atanan işçi çıkarılabilir
                Mine mine = Mine.FromBuilding(b);
                if (mine != null)
                {
                    CreateMineWorkerButtons(mine);
                }

                // Savunma kulesi: tek asker görevlendirilebilir veya görevden alınabilir
                DefenseTower tower = DefenseTower.FromBuilding(b);
                if (tower != null)
                {
                    CreateTowerSoldierButtons(tower);
                }

                // Silah ve zırh yükseltmeleri: her hat için sıradaki kademe tek bir butonla gösterilir
                if (UpgradeCatalog.IsResearchBuilding(b.Data.buildingType))
                {
                    CreateUpgradeButton(b, UpgradeLine.Weapon);
                    CreateUpgradeButton(b, UpgradeLine.Armor);
                    CreateUpgradeButton(b, UpgradeLine.Wall);
                }

                // Tamir / yıkım (tek işçi): Town Center yıkılamaz, tamir yalnızca hasarlı binada
                CreateMaintenanceButtons(b);

                if (b.Data.researchableTechs != null)
                {
                    for (int i = 0; i < b.Data.researchableTechs.Length; i++)
                    {
                        TechType tType = b.Data.researchableTechs[i];
                        if (UpgradeCatalog.IsUpgradeTech(tType))
                            continue; // Yukarıda yükseltme butonu olarak gösterildi

                        bool alreadyDone = ResearchManager.Instance != null &&
                                           ResearchManager.Instance.HasTech(b.OwnerId, tType);

                        TechData tData = ResourceManager.Instance != null ? ResourceManager.Instance.GetTechData(tType) : null;
                        string techTitle = Loc.T(tData != null && !string.IsNullOrWhiteSpace(tData.techName) ? tData.techName : tType.ToString());
                        string techCost = tData != null ? FormatCostShort(tData.woodCost, tData.foodCost, tData.goldCost) : string.Empty;
                        string label = alreadyDone
                            ? $"{techTitle}\n({Loc.T("Done")})"
                            : $"{techTitle}\n({techCost})";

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

        /// <summary>
        /// Bir yükseltme hattının (silah / zırh) sıradaki kademesi için araştırma butonu oluşturur.
        /// Etiket örneği: "Copper / Weapons / 60F 80G". Hat tamamlandıysa veya başka araştırma sürüyorsa buton pasiftir.
        /// </summary>
        private void CreateUpgradeButton(Building building, UpgradeLine line)
        {
            ResearchManager rm = ResearchManager.Instance;
            GameMode mode = GameModeController.CurrentModeType;
            int currentLevel = rm != null ? rm.GetUpgradeLevel(building.OwnerId, line) : 0;
            int maxLevel = UpgradeCatalog.GetMaxLevel(line);
            string lineName = Loc.T(UpgradeCatalog.GetLineName(line));

            if (currentLevel >= maxLevel)
            {
                string maxName = Loc.TMaterial(UpgradeCatalog.GetMaterialName(mode, line, currentLevel));
                Button maxBtn = CreateCommandButton($"{maxName}\n{lineName}\n{Loc.T("MAX")}", () => { });
                if (maxBtn != null) maxBtn.interactable = false;
                return;
            }

            int nextLevel = currentLevel + 1;
            TechType nextTech = UpgradeCatalog.GetTech(line, nextLevel);
            string nextName = Loc.TMaterial(UpgradeCatalog.GetMaterialName(mode, line, nextLevel));

            bool busy = rm != null && rm.IsResearching;
            bool isResearchingThis = busy && rm.ActiveTech == nextTech;

            string status;
            if (isResearchingThis)
            {
                status = Loc.T("Researching...");
            }
            else if (busy)
            {
                status = Loc.T("Busy");
            }
            else
            {
                UpgradeCatalog.GetCost(nextTech, out int w, out int f, out int g);
                status = FormatCostShort(w, f, g);
            }

            Building capturedBuilding = building;
            TechType capturedTech = nextTech;
            Button btn = CreateCommandButton($"{nextName}\n{lineName}\n{status}", () =>
            {
                if (GameCommands.RequestResearch(capturedBuilding, capturedTech).Ok)
                {
                    if (SelectionManager.Instance != null)
                    {
                        RefreshSelectionUI(new List<ISelectable>(SelectionManager.Instance.CurrentSelection));
                    }
                }
            });

            if (btn != null && busy)
            {
                btn.interactable = false;
            }
        }

        /// <summary>
        /// Seçili binanın bakım butonları. İş yoksa: "Repair (ücret)" (hasarlıysa) ve "Demolish (+%50 iade)" (Town Center hariç).
        /// İş sürüyorsa: "Cancel Repair / Cancel Demolition". İşi en yakın uygun işçi yapar (GameCommands.PickMaintenanceWorker).
        /// </summary>
        private void CreateMaintenanceButtons(Building b)
        {
            Building captured = b;
            if (b.HasMaintenanceJob)
            {
                string label = Loc.T(b.IsBeingRepaired ? "Cancel Repair" : "Cancel Demolition");
                // İlerleme yüzdesi durum satırında; buton yalnızca iş durumu değişince yeniden kurulur
                string state = Loc.T(b.IsMaintenanceWorkerWorking ? "Working" : "On the way");
                CreateCommandButton($"{label}\n({state})", () => GameCommands.RequestCancelMaintenance(captured));
                return;
            }

            if (b.IsDamaged)
            {
                ResourceCost cost = b.RepairCost;
                string costText = FormatCostShort(cost.Wood, cost.Food, cost.Gold);
                if (string.IsNullOrEmpty(costText)) costText = Loc.T("Free");
                Button repairBtn = CreateCommandButton($"{Loc.T("Repair")}\n({costText})", () => GameCommands.RequestRepair(captured));
                if (repairBtn != null && b.IsOnFire) repairBtn.interactable = false;
            }

            BuildingType type = b.Data != null ? b.Data.buildingType : BuildingType.None;
            if (BuildingMaintenanceRules.CanDemolishType(type))
            {
                ResourceCost refund = b.DemolishRefund;
                string refundText = FormatCostShort(refund.Wood, refund.Food, refund.Gold);
                string sub = string.IsNullOrEmpty(refundText) ? Loc.T("No refund") : "+" + refundText;
                Button demolishBtn = CreateCommandButton($"{Loc.T("Demolish")}\n({sub})", () => GameCommands.RequestDemolish(captured));
                if (demolishBtn != null && (b.IsOnFire || b.TrainingQueue.Count > 0)) demolishBtn.interactable = false;
            }
        }

        /// <summary>
        /// Seçili madenin işçi butonları: işçi yoksa "Assign Worker" (en yakın boştaki işçiyi gönderir),
        /// varsa "Remove Worker" (işçiyi madenden çıkarır, üretim durur).
        /// </summary>
        private void CreateMineWorkerButtons(Mine mine)
        {
            Mine capturedMine = mine;
            if (mine.HasWorker)
            {
                string state = Loc.T(mine.WorkerState == MineWorkerState.Working ? "Mining" : "On the way");
                CreateCommandButton($"{Loc.T("Remove Worker")}\n({state})", () =>
                {
                    GameCommands.RequestRemoveMineWorker(capturedMine);
                });
            }
            else
            {
                CreateCommandButton($"{Loc.T("Assign Worker")}\n({Loc.F("{0} slot", MineRules.MaxWorkers)})", () =>
                {
                    GameCommands.RequestAssignWorkerToMine(capturedMine);
                });
            }
        }

        /// <summary>
        /// Seçili kulenin asker butonları: asker yoksa "Assign Soldier" (en yakın boştaki uygun askeri gönderir),
        /// varsa "Remove Soldier" (asker kuleden iner, kule ateş etmeyi bırakır).
        /// </summary>
        private void CreateTowerSoldierButtons(DefenseTower tower)
        {
            DefenseTower capturedTower = tower;
            if (tower.HasSoldier)
            {
                string state = Loc.T(tower.IsManned ? "On duty" : "On the way");
                CreateCommandButton($"{Loc.T("Remove Soldier")}\n({state})", () =>
                {
                    GameCommands.RequestRemoveTowerSoldier(capturedTower);
                });
            }
            else
            {
                string who = Loc.T(DefenseTowerRules.GetGarrisonUnitLabel(GameModeController.CurrentModeType));
                CreateCommandButton($"{Loc.T("Assign Soldier")}\n({who})", () =>
                {
                    GameCommands.RequestAssignSoldierToTower(capturedTower);
                });
            }
        }

        /// <summary>
        /// Duvar butonu: oyuncunun güncel duvar malzemesini gösterir (ör. "Stone Wall"). Basılınca duvar çizme modu açılır
        /// (sol tık / sürükle ile duvar hattı, sağ tık / Esc ile çıkış). Maliyet yükseltmeden bağımsızdır.
        /// </summary>
        private void CreateWallButton()
        {
            GameMode mode = GameModeController.CurrentModeType;
            int level = ResearchManager.Instance != null
                ? ResearchManager.Instance.GetUpgradeLevel(ResourceManager.LocalPlayerActorNumber, UpgradeLine.Wall)
                : 0;
            BuildingData data = ResourceManager.Instance != null ? ResourceManager.Instance.GetBuildingData(BuildingType.Wall) : null;
            string cost = data != null
                ? FormatCostShort(data.woodCost, data.foodCost, data.goldCost)
                : FormatCostShort(WallRules.DefaultWoodCost, 0, 0);
            if (string.IsNullOrEmpty(cost)) cost = Loc.T("Free");

            CreateCommandButton($"{Loc.T(WallRules.GetWallName(mode, level))}\n({cost})", () =>
            {
                if (CommandInput.Instance != null)
                    CommandInput.Instance.StartWallPlacement();
            });
        }

        private void CreateBuildButton(BuildingType buildingType, string fallbackName, int fallbackWood, int fallbackFood, int fallbackGold)
        {
            ThemeData activeTheme = GameModeController.CurrentTheme;
            string displayName = Loc.T(activeTheme != null ? activeTheme.GetBuildingDisplayName(buildingType, fallbackName) : fallbackName);
            BuildingData data = ResourceManager.Instance != null ? ResourceManager.Instance.GetBuildingData(buildingType) : null;
            string cost = data != null
                ? FormatCostShort(data.woodCost, data.foodCost, data.goldCost)
                : FormatCostShort(fallbackWood, fallbackFood, fallbackGold);
            if (string.IsNullOrEmpty(cost)) cost = Loc.T("Free");

            BuildingType captured = buildingType;
            CreateCommandButton($"{displayName}\n({cost})", () =>
            {
                if (CommandInput.Instance != null)
                    CommandInput.Instance.StartBuildingPlacement(captured);
            });
        }

        /// <summary>
        /// Tarla döşeme butonu: hücre başına odun maliyeti gösterilir. Basıldıktan sonra sol tık / sürükleme ile
        /// art arda tarla konur, sağ tık veya Esc ile çıkılır.
        /// </summary>
        private void CreateFarmButton()
        {
            string cost = FormatCostShort(RTS.Farming.FarmManager.PlotWoodCost, 0, 0);
            if (string.IsNullOrEmpty(cost)) cost = Loc.T("Free");

            CreateCommandButton($"{Loc.T(RTS.Farming.FarmManager.FarmDisplayName)}\n({cost})", () =>
            {
                if (CommandInput.Instance != null)
                    CommandInput.Instance.StartFarmPlacement();
            });
        }

        private string FormatCostShort(int w, int f, int g)
        {
            // Kaynak kısaltmaları dile göre: EN Wood/Food/Gold = W/F/G, TR Odun/Yiyecek/Altın = O/Y/A
            List<string> parts = new List<string>(3);
            if (w > 0) parts.Add(w + Loc.Pick("W", "O"));
            if (f > 0) parts.Add(f + Loc.Pick("F", "Y"));
            if (g > 0) parts.Add(g + Loc.Pick("G", "A"));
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
                HUDStyler.SetCommandButtonLabel(btn, text);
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

        /// <summary>
        /// Mesaj (doğrulayıcı / komut reddi gibi) İngilizce gelir ve burada etkin dile çevrilir;
        /// açıkken dil değişirse <see cref="HandleLanguageChanged"/> yeniden çevirir.
        /// </summary>
        private IEnumerator ToastRoutine(string message)
        {
            lastToastMessage = message;
            warningToastText.gameObject.SetActive(true);
            warningToastText.text = Loc.T(message);
            yield return new WaitForSecondsRealtime(2.5f);
            warningToastText.text = string.Empty;
            warningToastText.gameObject.SetActive(false);
            lastToastMessage = null;
            toastCoroutine = null;
        }

        private void HandleMatchEnded(bool isLocalWinner, string title)
        {
            if (matchResultPanel != null)
            {
                matchResultPanel.SetActive(true);
            }

            hasMatchResult = true;
            lastMatchLocalWinner = isLocalWinner;
            lastMatchTitle = title;
            ApplyMatchResultText();
            RefreshPlayAgainButton();
        }

        /// <summary>Maç sonucu başlığını ("VICTORY!" / "DEFEAT!") etkin dilde ve sonuç rengiyle yazar.</summary>
        private void ApplyMatchResultText()
        {
            bool isLocalWinner = lastMatchLocalWinner;
            if (matchResultText != null)
            {
                Loc.SetText(matchResultText, Loc.T(lastMatchTitle));
                Color resultColor = isLocalWinner
                    ? UITheme.Lighten(UITheme.Success, 0.25f)
                    : UITheme.Lighten(UITheme.Danger, 0.15f);
                matchResultText.enableVertexGradient = true;
                matchResultText.color = Color.white;
                matchResultText.colorGradient = new VertexGradient(
                    UITheme.Lighten(resultColor, 0.5f), UITheme.Lighten(resultColor, 0.5f), resultColor, resultColor);
            }
        }

        private void HandleRematchStateChanged(int votes, int needed)
        {
            RefreshPlayAgainButton();

            MatchManager mm = MatchManager.Instance;
            if (mm != null && mm.IsMatchEnded && mm.CanRematch && votes > 0 && !mm.HasLocalPlayerVotedRematch)
            {
                ShowWarningToast("Your opponent wants a rematch!");
            }
        }

        /// <summary>
        /// Maç sonu "Play Again" butonunun yazısını ve tıklanabilirliğini rövanş durumuna göre günceller:
        /// rakip ayrıldıysa pasif, oy verildiyse rakibi bekler.
        /// </summary>
        private void RefreshPlayAgainButton()
        {
            if (playAgainButton == null) return;

            MatchManager mm = MatchManager.Instance;
            string label = Loc.T("Play Again");
            bool interactable = true;

            if (mm != null)
            {
                if (!mm.CanRematch)
                {
                    label = Loc.T(mm.EndedByConnectionLoss ? "Connection Lost" : "Opponent Left");
                    interactable = false;
                }
                else if (mm.HasLocalPlayerVotedRematch)
                {
                    label = Loc.F("Waiting... ({0}/{1})", mm.RematchVoteCount, mm.RematchVotesNeeded);
                    interactable = false;
                }
                else if (mm.RematchVoteCount > 0)
                {
                    label = Loc.F("Accept Rematch ({0}/{1})", mm.RematchVoteCount, mm.RematchVotesNeeded);
                }
            }

            playAgainButton.interactable = interactable;
            TMP_Text lbl = playAgainButton.GetComponentInChildren<TMP_Text>(true);
            Loc.SetText(lbl, label);
        }

        /// <summary>
        /// Minimap üzerinde kendi birimlerimizi ve yalnızca GÖRÜNÜR (VisibilityService)
        /// düşman birim/binalarını çizer (FAZ 6 & Kural 9).
        /// </summary>
        private void RefreshMinimapDots()
        {
            if (minimapIconsContainer == null || GridManager.Instance == null || VisibilityService.Instance == null)
                return;

            minimapDotsUsed = 0;

            int localId = ResourceManager.LocalPlayerActorNumber;
            Vector2Int mapSize = GridManager.Instance.MapSize;
            Vector2 rectSize = minimapIconsContainer.rect.size;
            if (rectSize.x <= 1f || rectSize.y <= 1f)
            {
                rectSize = new Vector2(200f, 200f);
            }

            // Noktalar havuzdan kullanılır (her 0.2 sn'de tüm GameObject'leri silip yeniden üretmek yerine)
            void SpawnDot(Vector2Int cell, Color col, float dotSize)
            {
                Image img = GetPooledMinimapDot();
                RectTransform rt = img.rectTransform;
                rt.sizeDelta = new Vector2(dotSize, dotSize);

                float nx = Mathf.Clamp01((cell.x + 0.5f) / Mathf.Max(1f, mapSize.x));
                float ny = Mathf.Clamp01((cell.y + 0.5f) / Mathf.Max(1f, mapSize.y));
                rt.anchoredPosition = new Vector2(nx * rectSize.x, ny * rectSize.y);

                img.color = col;
            }

            Color myCol = TeamColorHelper.GetColor(localId);
            IReadOnlyList<Unit> myUnits = Unit.GetUnitsByOwner(localId);
            for (int i = 0; i < myUnits.Count; i++)
            {
                if (myUnits[i] != null && myUnits[i].IsAlive && !myUnits[i].IsHiddenInBuilding)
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

            // Bu güncellemede kullanılmayan havuz noktalarını gizle
            for (int i = minimapDotsUsed; i < minimapDotPool.Count; i++)
            {
                if (minimapDotPool[i] != null && minimapDotPool[i].gameObject.activeSelf)
                {
                    minimapDotPool[i].gameObject.SetActive(false);
                }
            }
        }

        private Image GetPooledMinimapDot()
        {
            // Yok edilmiş (ör. container değişmiş) havuz elemanlarını temizle
            while (minimapDotsUsed < minimapDotPool.Count && minimapDotPool[minimapDotsUsed] == null)
            {
                minimapDotPool.RemoveAt(minimapDotsUsed);
            }

            Image img;
            if (minimapDotsUsed < minimapDotPool.Count)
            {
                img = minimapDotPool[minimapDotsUsed];
            }
            else
            {
                GameObject dot = new GameObject("MinimapDot", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                dot.transform.SetParent(minimapIconsContainer, false);
                RectTransform rt = dot.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.zero;
                rt.pivot = new Vector2(0.5f, 0.5f);

                img = dot.GetComponent<Image>();
                img.raycastTarget = false;
                minimapDotPool.Add(img);
            }

            if (!img.gameObject.activeSelf) img.gameObject.SetActive(true);
            minimapDotsUsed++;
            return img;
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
        /// PopulationGroup/PopGroup, SelectionInfo, CommandPanel/ButtonGrid, MatchResultPanel).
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
                if (portraitFrame == null)
                {
                    Transform pf = selInfo.Find(HUDStyler.PortraitFrameName);
                    if (pf != null) portraitFrame = pf.GetComponent<Image>();
                }
            }
            else
            {
                Debug.LogWarning("[HUDController] SelectionInfo bulunamadı!");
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

        /// <summary>Maç sonu butonlarının sabit yazıları etkin dilde (Play Again durumu RefreshPlayAgainButton'da).</summary>
        private void WireMatchResultButtonLabels()
        {
            if (playAgainButton != null)
            {
                Loc.SetText(playAgainButton.GetComponentInChildren<TMP_Text>(true), Loc.T("Play Again"));
            }

            if (mainMenuButton != null)
            {
                Loc.SetText(mainMenuButton.GetComponentInChildren<TMP_Text>(true), Loc.T("Main Menu"));
            }
        }

        private void WireMatchResultAndPauseButtons(Transform root)
        {
            WireMatchResultButtonLabels();

            if (playAgainButton != null)
            {
                ClearClickListeners(playAgainButton);
                playAgainButton.onClick.AddListener(() =>
                {
                    if (MatchManager.Instance != null) MatchManager.Instance.OnPlayAgainClicked();
                });
            }

            if (mainMenuButton != null)
            {
                ClearClickListeners(mainMenuButton);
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
                    ClearClickListeners(pauseBtn);
                    pauseBtn.onClick.AddListener(() => pausePanel.gameObject.SetActive(!pausePanel.gameObject.activeSelf));
                }

                Transform resumeTr = FindDeepChild(pausePanel, "ResumeButton");
                if (resumeTr != null)
                {
                    Button resumeBtn = resumeTr.GetComponent<Button>();
                    if (resumeBtn != null)
                    {
                        ClearClickListeners(resumeBtn);
                        resumeBtn.onClick.AddListener(() => pausePanel.gameObject.SetActive(false));
                    }
                }

                Transform leaveTr = FindDeepChild(pausePanel, "LeaveMatchButton");
                if (leaveTr != null)
                {
                    Button leaveBtn = leaveTr.GetComponent<Button>();
                    if (leaveBtn != null)
                    {
                        ClearClickListeners(leaveBtn);
                        leaveBtn.onClick.AddListener(() =>
                        {
                            if (MatchManager.Instance != null) MatchManager.Instance.OnMainMenuClicked();
                        });
                    }
                }
            }
        }

        /// <summary>
        /// Butonun hem çalışma zamanı hem de sahnede kayıtlı (persistent) dinleyicilerini devre dışı bırakır.
        /// RemoveAllListeners kalıcı dinleyicileri silmez: ör. PauseButton'daki kayıtlı "PausePanel.SetActive(true)"
        /// ile eklenen aç/kapa dinleyicisi aynı tıklamada çalışıp paneli hemen geri kapatıyordu.
        /// </summary>
        private static void ClearClickListeners(Button button)
        {
            if (button == null) return;
            button.onClick.RemoveAllListeners();
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            {
                button.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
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
