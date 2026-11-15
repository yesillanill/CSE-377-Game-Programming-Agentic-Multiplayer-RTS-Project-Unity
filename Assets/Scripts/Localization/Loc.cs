using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace RTS.Localization
{
    /// <summary>Oyunda seçilebilen diller. Sayısal değerler PlayerPrefs'e kaydedilir; sırası değiştirilmemelidir.</summary>
    public enum GameLanguage
    {
        English = 0,
        Turkish = 1
    }

    /// <summary>
    /// Oyunun basit, kod tabanlı yerelleştirme sistemi.
    /// <para>
    /// Anahtar olarak İngilizce metnin kendisi kullanılır: oyun mantığı (doğrulayıcı mesajları, tema adları, ağ üzerinden
    /// giden metinler, testler) İngilizce kalır; metin yalnızca ekrana yazılırken <see cref="T"/> / <see cref="F"/> ile çevrilir.
    /// Böylece dil değiştiğinde oyun durumu etkilenmez ve çevirisi olmayan bir metin İngilizce gösterilir.
    /// </para>
    /// <para>
    /// Birleştirilmiş metinler ("Population limit reached! (5/10)") için tabloda "{0}" yer tutuculu şablonlar bulunur;
    /// <see cref="T"/> tam eşleşme bulamazsa şablonlarla eşleştirir ve yakalanan parçaları da (ör. "Copper") çevirir.
    /// </para>
    /// Seçilen dil PlayerPrefs'e kaydedilir ve oyun yeniden açıldığında aynen uygulanır (varsayılan: İngilizce).
    /// </summary>
    public static class Loc
    {
        public const string LanguagePrefKey = "RTS_Language";
        public const GameLanguage DefaultLanguage = GameLanguage.English;

        private static bool loaded;
        private static GameLanguage current = DefaultLanguage;

        /// <summary>Dil değiştiğinde tetiklenir; açık olan tüm arayüzler metinlerini bu olayla yeniler.</summary>
        public static event Action LanguageChanged;

        public static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

        /// <summary>
        /// Etkin dil (oyunda ilk erişimde PlayerPrefs'ten okunur).
        /// Editörde oyun çalışmıyorken her zaman İngilizce'dir: sahne / prefab kuran editör araçları
        /// (ör. RTSAutoSetupHook, Apply UI Theme) metinleri sahneye kayıtlı dilden bağımsız olarak İngilizce kaydeder.
        /// </summary>
        public static GameLanguage Current
        {
            get
            {
#if UNITY_EDITOR
                if (InEditMode) return editModeLanguage;
#endif
                EnsureLoaded();
                return current;
            }
        }

        public static bool IsTurkish => Current == GameLanguage.Turkish;

#if UNITY_EDITOR
        // Edit modundaki dil yalnızca testler tarafından (SetLanguageWithoutSaving) değiştirilir; kayıtlı tercih okunmaz.
        private static GameLanguage editModeLanguage = GameLanguage.English;

        private static bool InEditMode
        {
            get
            {
                try
                {
                    return !Application.isPlaying;
                }
                catch (Exception)
                {
                    return false; // Unity dışında (ör. bağımsız test çalıştırıcısı) oyun modu varsayılır
                }
            }
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // "Enter Play Mode Options" ile domain reload kapalıysa statik durum oyunlar arasında taşınmasın
            loaded = false;
            current = DefaultLanguage;
            LanguageChanged = null;
            ClearCaches();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadOnStartup()
        {
            loaded = false;
            EnsureLoaded();
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;

            int saved = (int)DefaultLanguage;
            try
            {
                saved = PlayerPrefs.GetInt(LanguagePrefKey, (int)DefaultLanguage);
            }
            catch (Exception)
            {
                // PlayerPrefs bazı editör bağlamlarında (ör. serileştirme sırasında) okunamayabilir; varsayılan kullanılır.
            }

            current = Enum.IsDefined(typeof(GameLanguage), saved) ? (GameLanguage)saved : DefaultLanguage;
        }

        /// <summary>Dili değiştirir, kaydeder ve tüm dinleyicilere anında bildirir.</summary>
        public static void SetLanguage(GameLanguage language)
        {
            EnsureLoaded();
            if (!Enum.IsDefined(typeof(GameLanguage), language)) language = DefaultLanguage;

            PlayerPrefs.SetInt(LanguagePrefKey, (int)language);
            PlayerPrefs.Save();

            if (language == current) return;

            current = language;
            ClearCaches();
            LanguageChanged?.Invoke();
        }

        /// <summary>
        /// Kayıt yapmadan dili değiştirir (yalnızca testler / editör önizlemesi için).
        /// Edit modunda yalnızca edit modu dilini değiştirir; oyundaki kayıtlı tercihe dokunmaz.
        /// </summary>
        public static void SetLanguageWithoutSaving(GameLanguage language)
        {
#if UNITY_EDITOR
            if (InEditMode)
            {
                if (language == editModeLanguage) return;
                editModeLanguage = language;
                ClearCaches();
                LanguageChanged?.Invoke();
                return;
            }
#endif
            EnsureLoaded();
            if (language == current) return;
            current = language;
            ClearCaches();
            LanguageChanged?.Invoke();
        }

        // =====================================================================
        // Çeviri
        // =====================================================================

        /// <summary>İngilizce metni etkin dile çevirir. Çevirisi yoksa metnin kendisini döndürür.</summary>
        public static string T(string english)
        {
            if (string.IsNullOrEmpty(english)) return english;
            GameLanguage lang = Current;
            if (lang == GameLanguage.English) return english;
            return Translate(english, lang, 0);
        }

        /// <summary>
        /// Tabloya konması anlamsız kısa birimler için (ör. saniye: "s" / "sn") etkin dile göre doğrudan seçim yapar.
        /// </summary>
        public static string Pick(string english, string turkish)
        {
            return Current == GameLanguage.Turkish ? turkish : english;
        }

        /// <summary>Saniye cinsinden süreyi kısa biçimde yazar (EN: "45s" / "1:05", TR: "45 sn" / "1:05").</summary>
        public static string ShortSeconds(int totalSeconds)
        {
            if (totalSeconds < 0) totalSeconds = 0;
            if (totalSeconds >= 60) return (totalSeconds / 60) + ":" + (totalSeconds % 60).ToString("00", CultureInfo.InvariantCulture);
            return totalSeconds + Pick("s", " sn");
        }

        /// <summary>İngilizce biçim metnini çevirir ve <see cref="string.Format(string, object[])"/> uygular.</summary>
        public static string F(string englishFormat, params object[] args)
        {
            string format = T(englishFormat);
            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                // Hatalı bir çeviri / eksik argüman oyunu çökertmesin: İngilizce biçimle dene, o da olmazsa metni aynen döndür
                try
                {
                    return string.Format(CultureInfo.InvariantCulture, englishFormat, args);
                }
                catch (FormatException)
                {
                    return format;
                }
            }
        }

        /// <summary>Malzeme adlarında kullanılan önek: "Wood" kaynak olarak "Odun", malzeme olarak "Ahşap" çevrilir.</summary>
        public const string MaterialKeyPrefix = "material:";

        /// <summary>
        /// Yükseltme / duvar malzemesi adını çevirir. Tabloda "material:Ad" anahtarı varsa o kullanılır
        /// (ör. "Wood" → "Ahşap"), yoksa normal çeviri yapılır.
        /// </summary>
        public static string TMaterial(string english)
        {
            if (string.IsNullOrEmpty(english) || Current == GameLanguage.English) return english;
            if (LocalizationTable.Turkish.TryGetValue(MaterialKeyPrefix + english, out string material)) return material;
            return T(english);
        }

        /// <summary>Verilen dilde çeviri (etkin dilden bağımsız). Testler ve araçlar için.</summary>
        public static string TranslateTo(string english, GameLanguage language)
        {
            if (string.IsNullOrEmpty(english) || language == GameLanguage.English) return english;
            return Translate(english, language, 0);
        }

        /// <summary>Metnin tabloda birebir çevirisi var mı?</summary>
        public static bool HasExactTranslation(string english)
        {
            return !string.IsNullOrEmpty(english) && LocalizationTable.Turkish.ContainsKey(english);
        }

        /// <summary>Metnin herhangi bir dildeki karşılığı <paramref name="english"/> anahtarına mı ait? (LocalizedText için.)</summary>
        public static bool IsAnyTranslationOf(string text, string english)
        {
            if (text == null || english == null) return false;
            if (text == english) return true;
            string tr = TranslateTo(english, GameLanguage.Turkish);
            if (text == tr) return true;
            // Büyük harfle gösterilen metinler (Türkçe büyük harf dönüşümü uygulanmış hali)
            return text == ToUpperTurkishOutsideTags(tr);
        }

        // ---------------------------------------------------------------------

        private const int MaxRecursionDepth = 4;
        private const int MaxCacheSize = 4096;

        private sealed class Template
        {
            public Regex Pattern;
            public string Target;
            public int LiteralLength;
        }

        private static List<Template> turkishTemplates;
        private static readonly Dictionary<string, string> TemplateCache = new Dictionary<string, string>();
        private static readonly Regex PlaceholderRegex = new Regex(@"\{(\d+)\}", RegexOptions.Compiled);

        private static void ClearCaches()
        {
            TemplateCache.Clear();
        }

        private static string Translate(string english, GameLanguage lang, int depth)
        {
            if (lang != GameLanguage.Turkish) return english;

            if (LocalizationTable.Turkish.TryGetValue(english, out string exact))
                return exact;

            if (depth >= MaxRecursionDepth || !ContainsLetter(english))
                return english;

            if (depth == 0 && TemplateCache.TryGetValue(english, out string cached))
                return cached;

            string result = TranslateWithTemplates(english, lang, depth);

            if (depth == 0)
            {
                if (TemplateCache.Count >= MaxCacheSize) TemplateCache.Clear();
                TemplateCache[english] = result;
            }
            return result;
        }

        private static string TranslateWithTemplates(string english, GameLanguage lang, int depth)
        {
            List<Template> templates = GetTemplates();
            for (int i = 0; i < templates.Count; i++)
            {
                Template t = templates[i];
                Match m = t.Pattern.Match(english);
                if (!m.Success) continue;

                int argCount = m.Groups.Count - 1;
                object[] args = new object[argCount];
                for (int a = 0; a < argCount; a++)
                {
                    Group g = m.Groups["a" + a];
                    string raw = g.Success ? g.Value : string.Empty;
                    args[a] = Translate(raw, lang, depth + 1);
                }

                try
                {
                    return string.Format(CultureInfo.InvariantCulture, t.Target, args);
                }
                catch (FormatException)
                {
                    return english;
                }
            }
            return english;
        }

        private static List<Template> GetTemplates()
        {
            if (turkishTemplates != null) return turkishTemplates;

            List<Template> list = new List<Template>();
            foreach (KeyValuePair<string, string> kv in LocalizationTable.Turkish)
            {
                if (!PlaceholderRegex.IsMatch(kv.Key)) continue;
                Regex pattern = BuildPattern(kv.Key, out int literalLength, out int placeholderCount);
                if (pattern == null || literalLength < 2) continue;

                list.Add(new Template { Pattern = pattern, Target = kv.Value, LiteralLength = literalLength });
            }

            // En çok sabit karakter içeren (en belirgin) şablon önce denenir
            list.Sort((x, y) => y.LiteralLength.CompareTo(x.LiteralLength));
            turkishTemplates = list;
            return list;
        }

        /// <summary>"Population limit reached! ({0}/{1})" → ^Population\ limit\ reached!\ \((?&lt;a0&gt;.*?)/(?&lt;a1&gt;.*?)\)$</summary>
        private static Regex BuildPattern(string template, out int literalLength, out int placeholderCount)
        {
            StringBuilder sb = new StringBuilder("^");
            literalLength = 0;
            placeholderCount = 0;
            HashSet<int> seen = new HashSet<int>();

            int last = 0;
            foreach (Match m in PlaceholderRegex.Matches(template))
            {
                string literal = template.Substring(last, m.Index - last);
                literalLength += literal.Length;
                sb.Append(Regex.Escape(literal));

                int index = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                if (seen.Add(index))
                {
                    sb.Append("(?<a").Append(index).Append(">.*?)");
                    placeholderCount++;
                }
                else
                {
                    sb.Append(@"\k<a").Append(index).Append('>');
                }
                last = m.Index + m.Length;
            }

            string tail = template.Substring(last);
            literalLength += tail.Length;
            sb.Append(Regex.Escape(tail)).Append('$');

            // Yer tutucular 0..n-1 sıralı olmalı (args dizisi için)
            for (int i = 0; i < placeholderCount; i++)
            {
                if (!seen.Contains(i)) return null;
            }

            return new Regex(sb.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant);
        }

        private static bool ContainsLetter(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsLetter(s[i])) return true;
            }
            return false;
        }

        // =====================================================================
        // TextMeshPro yardımcıları
        // =====================================================================

        /// <summary>
        /// Çevrilmiş metni TMP bileşenine yazar. Bileşen "UpperCase" stilindeyse ve dil Türkçe ise
        /// 'i' harfi önceden 'İ' yapılır (TMP'nin büyük harf dönüşümü kültürden bağımsızdır ve "i"yi "I" yapar).
        /// </summary>
        public static void SetText(TMP_Text target, string localized)
        {
            if (target == null) return;
            target.text = PrepareForDisplay(target, localized);
        }

        public static string PrepareForDisplay(TMP_Text target, string localized)
        {
            if (localized == null) return string.Empty;
            if (target != null && IsTurkish && (target.fontStyle & FontStyles.UpperCase) != 0)
            {
                return ToUpperTurkishOutsideTags(localized);
            }
            return localized;
        }

        /// <summary>Zengin metin etiketlerine (&lt;color=...&gt;) dokunmadan Türkçe kurallarıyla büyük harfe çevirir.</summary>
        public static string ToUpperTurkishOutsideTags(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;

            StringBuilder sb = new StringBuilder(s.Length);
            bool inTag = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '<')
                {
                    // "<" ile başlayan ve kapanan bir etiket mi? (ör. "<b>", "</color>")
                    int close = s.IndexOf('>', i + 1);
                    inTag = close > i;
                }

                if (inTag)
                {
                    sb.Append(c);
                    if (c == '>') inTag = false;
                    continue;
                }

                sb.Append(char.ToUpper(c, TurkishCulture));
            }
            return sb.ToString();
        }
    }
}
