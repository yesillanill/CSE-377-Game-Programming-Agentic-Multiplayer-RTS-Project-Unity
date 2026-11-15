using RTS.Localization;
using RTS.Stats;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// Ana menüdeki Statistics penceresini yönetir: açma/kapama, değerleri <see cref="PlayerStats"/>'tan doldurma
    /// ve iki adımlı onayla istatistikleri sıfırlama. Pencerenin görünümü sahneye kayıtlıdır
    /// (Tools/RTS/Apply UI Theme To Scenes); bu sınıf yalnızca veriyi yazar.
    /// </summary>
    public class StatisticsMenuController : MonoBehaviour
    {
        /// <summary>Bölüm başlıkları; her bölümde <see cref="Tiles"/> içindeki 4 kutucuk bulunur.</summary>
        public static readonly string[] Sections = { "Matches", "Units & Buildings", "Resources Gathered", "Other" };

        /// <summary>Pencerede gösterilen istatistik kutucukları: (anahtar, etiket).</summary>
        public static readonly (string key, string label)[][] Tiles =
        {
            new[] { ("MatchesPlayed", "Matches Played"), ("MatchesWon", "Matches Won"), ("MatchesLost", "Matches Lost"), ("WinRate", "Win Rate") },
            new[] { ("UnitsTrained", "Units Trained"), ("EnemyUnitsDestroyed", "Enemy Units Destroyed"), ("UnitsLost", "Units Lost"), ("BuildingsBuilt", "Buildings Built") },
            new[] { ("WoodGathered", "Wood"), ("FoodGathered", "Food"), ("GoldGathered", "Gold"), ("TotalGathered", "Total Resources") },
            new[] { ("EnemyBuildingsDestroyed", "Enemy Buildings Destroyed"), ("TechsResearched", "Techs Researched"), ("BestWinStreak", "Best Win Streak"), ("TimePlayed", "Time Played") }
        };

        public const string TilePrefix = "Stat_";
        private const float ResetConfirmWindow = 3f;

        [SerializeField] private GameObject statisticsPanel;
        [SerializeField] private Button openButton;
        [SerializeField] private Button backButton;
        [SerializeField] private Button resetButton;
        [SerializeField] private RectTransform winRateFill;

        private TMP_Text resetLabel;
        private string resetDefaultText;
        private float resetConfirmUntil = -1f;

        public void Configure(GameObject panel, Button open, Button back, Button reset, RectTransform winFill)
        {
            statisticsPanel = panel;
            openButton = open;
            backButton = back;
            resetButton = reset;
            winRateFill = winFill;
        }

        private void Awake()
        {
            if (openButton != null) openButton.onClick.AddListener(Open);
            if (backButton != null) backButton.onClick.AddListener(Close);
            if (resetButton != null)
            {
                resetButton.onClick.AddListener(OnResetClicked);
                resetLabel = resetButton.GetComponentInChildren<TMP_Text>(true);
                // Varsayılan yazı İngilizce anahtar olarak tutulur (sahnedeki metin o an Türkçe olabilir)
                LocalizedText localized = resetLabel != null ? resetLabel.GetComponent<LocalizedText>() : null;
                resetDefaultText = localized != null && !string.IsNullOrEmpty(localized.Key) ? localized.Key : "Reset Statistics";
            }

            if (statisticsPanel != null) statisticsPanel.SetActive(false);
        }

        private void OnEnable()
        {
            PlayerStats.OnStatsChanged += HandleStatsChanged;
        }

        private void OnDisable()
        {
            PlayerStats.OnStatsChanged -= HandleStatsChanged;
        }

        private void Update()
        {
            if (resetConfirmUntil > 0f && Time.unscaledTime > resetConfirmUntil)
            {
                CancelResetConfirm();
            }

            Keyboard kb = Keyboard.current;
            if (statisticsPanel != null && statisticsPanel.activeSelf && kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                Close();
            }
        }

        public void Open()
        {
            if (statisticsPanel == null) return;
            PlayerStats.Load();
            statisticsPanel.transform.SetAsLastSibling();
            statisticsPanel.SetActive(true);
            CancelResetConfirm();
            Refresh();
        }

        public void Close()
        {
            CancelResetConfirm();
            if (statisticsPanel != null) statisticsPanel.SetActive(false);
        }

        private void OnResetClicked()
        {
            if (resetConfirmUntil > 0f)
            {
                CancelResetConfirm();
                PlayerStats.ResetAll();
                Refresh();
                return;
            }

            resetConfirmUntil = Time.unscaledTime + ResetConfirmWindow;
            if (resetLabel != null) Loc.SetText(resetLabel, Loc.T("Click again to confirm"));
        }

        private void CancelResetConfirm()
        {
            resetConfirmUntil = -1f;
            if (resetLabel != null && resetDefaultText != null) Loc.SetText(resetLabel, Loc.T(resetDefaultText));
        }

        private void HandleStatsChanged()
        {
            if (statisticsPanel != null && statisticsPanel.activeSelf) Refresh();
        }

        public void Refresh()
        {
            if (statisticsPanel == null) return;

            PlayerStatsData d = PlayerStats.Data;
            for (int s = 0; s < Tiles.Length; s++)
            {
                for (int i = 0; i < Tiles[s].Length; i++)
                {
                    string key = Tiles[s][i].key;
                    Transform tile = UIStyler.FindDeep(statisticsPanel.transform, TilePrefix + key);
                    if (tile == null) continue;
                    Transform valueTr = tile.Find("Value");
                    TMP_Text value = valueTr != null ? valueTr.GetComponent<TMP_Text>() : null;
                    if (value != null) value.text = GetValueText(d, key);
                }
            }

            if (winRateFill != null)
            {
                winRateFill.anchorMax = new Vector2(Mathf.Clamp01(d.WinRatePercent / 100f), 1f);
                winRateFill.offsetMax = Vector2.zero;
            }
        }

        /// <summary>Oynama süresini etkin dilde kısaltmalarla yazar (EN: "1h 05m", TR: "1sa 05dk").</summary>
        public static string FormatDurationLocalized(float seconds)
        {
            System.TimeSpan t = System.TimeSpan.FromSeconds(Mathf.Max(0f, seconds));
            string h = Loc.Pick("h", "sa"), m = Loc.Pick("m", "dk"), sec = Loc.Pick("s", "sn");
            if (t.TotalHours >= 1d) return $"{(int)t.TotalHours}{h} {t.Minutes:00}{m}";
            if (t.TotalMinutes >= 1d) return $"{t.Minutes}{m} {t.Seconds:00}{sec}";
            return $"{t.Seconds}{sec}";
        }

        public static string GetValueText(PlayerStatsData d, string key)
        {
            switch (key)
            {
                case "MatchesPlayed": return PlayerStats.FormatNumber(d.matchesPlayed);
                case "MatchesWon": return PlayerStats.FormatNumber(d.matchesWon);
                case "MatchesLost": return PlayerStats.FormatNumber(d.matchesLost);
                case "WinRate":
                    return d.matchesPlayed > 0
                        ? d.WinRatePercent.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%"
                        : "-";
                case "UnitsTrained": return PlayerStats.FormatNumber(d.unitsTrained);
                case "EnemyUnitsDestroyed": return PlayerStats.FormatNumber(d.enemyUnitsDestroyed);
                case "UnitsLost": return PlayerStats.FormatNumber(d.unitsLost);
                case "BuildingsBuilt": return PlayerStats.FormatNumber(d.buildingsBuilt);
                case "WoodGathered": return PlayerStats.FormatNumber(d.woodGathered);
                case "FoodGathered": return PlayerStats.FormatNumber(d.foodGathered);
                case "GoldGathered": return PlayerStats.FormatNumber(d.goldGathered);
                case "TotalGathered": return PlayerStats.FormatNumber(d.TotalResourcesGathered);
                case "EnemyBuildingsDestroyed": return PlayerStats.FormatNumber(d.enemyBuildingsDestroyed);
                case "TechsResearched": return PlayerStats.FormatNumber(d.techsResearched);
                case "BestWinStreak": return PlayerStats.FormatNumber(d.bestWinStreak);
                case "TimePlayed": return FormatDurationLocalized(d.totalPlayTimeSeconds);
                default: return "-";
            }
        }
    }
}
