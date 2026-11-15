#if UNITY_EDITOR
using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using RTS.Localization;
using TMPro;
using UnityEngine;

namespace RTS.Tests
{
    /// <summary>
    /// Dil sistemi (Loc / LocalizationTable / LocalizedText / LocalizedDropdown) için EditMode testleri.
    /// Testler dili kaydetmeden değiştirir ve sonunda önceki dili geri yükler (PlayerPrefs'e dokunulmaz).
    /// </summary>
    [TestFixture]
    public class LocalizationTests
    {
        private GameLanguage previous;

        [SetUp]
        public void SetUp()
        {
            previous = Loc.Current;
            Loc.SetLanguageWithoutSaving(GameLanguage.English);
        }

        [TearDown]
        public void TearDown()
        {
            Loc.SetLanguageWithoutSaving(previous);
        }

        [Test]
        public void English_ReturnsSourceText()
        {
            Assert.AreEqual("Settings", Loc.T("Settings"));
            Assert.AreEqual("Mode: Medieval", Loc.F("Mode: {0}", Loc.T("Medieval")));
            Assert.AreEqual("Wood", Loc.TMaterial("Wood"));
        }

        [Test]
        public void EditMode_IgnoresSavedLanguage_SoToolsBakeEnglish()
        {
            // Oyunda Türkçe seçilmiş olsa bile editör araçları sahneye İngilizce yazmalı
            bool hadKey = PlayerPrefs.HasKey(Loc.LanguagePrefKey);
            int saved = PlayerPrefs.GetInt(Loc.LanguagePrefKey, 0);
            try
            {
                PlayerPrefs.SetInt(Loc.LanguagePrefKey, (int)GameLanguage.Turkish);
                Assert.AreEqual(GameLanguage.English, Loc.Current);
                Assert.AreEqual("Main Menu", Loc.T("Main Menu"));
            }
            finally
            {
                if (hadKey) PlayerPrefs.SetInt(Loc.LanguagePrefKey, saved);
                else PlayerPrefs.DeleteKey(Loc.LanguagePrefKey);
            }
        }

        [Test]
        public void Turkish_TranslatesExactAndFormatted()
        {
            Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
            Assert.AreEqual("Ayarlar", Loc.T("Settings"));
            Assert.AreEqual("Mod: Bilim Kurgu", Loc.F("Mode: {0}", Loc.T("Sci-Fi")));
            Assert.AreEqual("Odun", Loc.T("Wood"));
            Assert.AreEqual("Ahşap", Loc.TMaterial("Wood"));
            Assert.AreEqual("Unknown text stays", Loc.T("Unknown text stays"));
        }

        [Test]
        public void Turkish_TranslatesComposedMessagesWithTemplates()
        {
            Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
            Assert.AreEqual("Nüfus sınırına ulaşıldı! (5/10)", Loc.T("Population limit reached! (5/10)"));
            Assert.AreEqual("Bakır Silahlar tamamlandı! +%15 hasar.", Loc.T("Copper Weapons completed! +15% damage."));
            Assert.AreEqual("Demir Silahlar tamamlandı!", Loc.T("Iron Weapons completed!"));
            Assert.AreEqual("Okçu Kulesi yalnızca Okçu tarafından kullanılabilir.", Loc.T("Only an Archer can man the Archer Tower."));
            Assert.AreEqual("Mızrakçı yalnızca Kışla binasında eğitilebilir.", Loc.T("Spearman can only be trained at Barracks."));
            Assert.AreEqual("Taş Duvar", Loc.T("Stone Wall"));
        }

        [Test]
        public void LanguageChanged_FiresOnlyOnRealChange()
        {
            int count = 0;
            Action handler = () => count++;
            Loc.LanguageChanged += handler;
            try
            {
                Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
                Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
                Loc.SetLanguageWithoutSaving(GameLanguage.English);
                Assert.AreEqual(2, count);
            }
            finally
            {
                Loc.LanguageChanged -= handler;
            }
        }

        [Test]
        public void Table_PlaceholdersMatchAndFormatsAreValid()
        {
            Regex ph = new Regex(@"\{(\d+)\}");
            object[] args = { "a", "b", "c", "d", "e", "f" };
            foreach (var kv in LocalizationTable.Turkish)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(kv.Value), "Boş çeviri: " + kv.Key);

                var en = new System.Collections.Generic.SortedSet<string>();
                foreach (Match m in ph.Matches(kv.Key)) en.Add(m.Groups[1].Value);
                var tr = new System.Collections.Generic.SortedSet<string>();
                foreach (Match m in ph.Matches(kv.Value)) tr.Add(m.Groups[1].Value);
                CollectionAssert.AreEqual(en, tr, "Yer tutucular uyuşmuyor: " + kv.Key);

                Assert.DoesNotThrow(() => string.Format(kv.Value, args), "Geçersiz biçim: " + kv.Value);
            }
        }

        [Test]
        public void Format_WithMissingArguments_DoesNotThrow()
        {
            Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
            Assert.DoesNotThrow(() => Loc.F("Mode: {0}"));
        }

        [Test]
        public void TurkishUpperCase_UsesDottedCapitalI_AndKeepsTags()
        {
            Assert.AreEqual("MÜZİK", Loc.ToUpperTurkishOutsideTags("Müzik"));
            Assert.AreEqual("<color=#aabbcc>KİŞİ</color> ILIK", Loc.ToUpperTurkishOutsideTags("<color=#aabbcc>Kişi</color> ılık"));
        }

        [Test]
        public void LocalizedText_UpdatesOnLanguageChange_AndIgnoresCodeChangedText()
        {
            GameObject go = new GameObject("LocalizedTextTest", typeof(RectTransform));
            try
            {
                TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
                tmp.text = "Play Again";
                LocalizedText lt = go.AddComponent<LocalizedText>();
                lt.SetKey("Play Again");

                Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
                lt.Apply();
                Assert.AreEqual("Tekrar Oyna", tmp.text);

                // Kod metni başka bir şeye çevirdiyse bileşen dokunmaz
                tmp.text = "Waiting... (1/2)";
                Loc.SetLanguageWithoutSaving(GameLanguage.English);
                lt.Apply();
                Assert.AreEqual("Waiting... (1/2)", tmp.text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void LocalizedDropdown_RelabelsOptionsAndKeepsValue()
        {
            GameObject go = new GameObject("LocalizedDropdownTest", typeof(RectTransform));
            LocalizedDropdown.TranslateInEditMode = true;
            try
            {
                TMP_Dropdown dd = go.AddComponent<TMP_Dropdown>();
                LocalizedDropdown.SetOptions(dd, new[] { "Public", "Private" }, 1);
                Assert.AreEqual("Private", dd.options[1].text);
                Assert.AreEqual(1, dd.value);

                Loc.SetLanguageWithoutSaving(GameLanguage.Turkish);
                LocalizedDropdown.SetOptions(dd, new[] { "Public", "Private" }, dd.value);
                Assert.AreEqual("Herkese Açık", dd.options[0].text);
                Assert.AreEqual("Özel", dd.options[1].text);
                Assert.AreEqual(1, dd.value);
            }
            finally
            {
                LocalizedDropdown.TranslateInEditMode = false;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
#endif
