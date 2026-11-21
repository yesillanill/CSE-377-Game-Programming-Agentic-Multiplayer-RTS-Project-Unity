using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RTS.Chat
{
    /// <summary>
    /// Oyuncu sohbeti için Türkçe + İngilizce küfür / hakaret filtresi (saf C#, Unity bağımlılığı yok).
    ///
    /// Metin önce normalleştirilir:
    ///   - küçük harfe çevrilir (İ → i), görünmez biçim karakterleri (sıfır genişlikli boşluk vb.) atılır,
    ///   - leetspeak çözülür (0→o, 1→i, 3→e, 4→a, 5→s, 7→t, @→a, $→s, harfler arasındaki ! → i),
    ///   - kelime İÇİNDEKİ noktalama yok sayılır ("a.m.k", "f*ck", "s-i-k-t-i-r"),
    ///   - tek harflik ardışık parçalar birleştirilir ("f u c k", "a m k"),
    ///   - harf tekrarları kısaltılır ("fuuuuck", "siiiktir").
    /// Sonra her kelime kural listesiyle karşılaştırılır. Türkçe kelimeler sondan eklemeli olduğu için çoğu kural
    /// "kök ile başlar" biçimindedir. Yanlış alarmları önlemek için kısa / çok anlamlı kökler (am, göt, piç, sık...)
    /// yalnızca tam kelime olarak ve ASCII'ye katlanmadan eşleşir: "I am", "got", "pic", "sık sık", "amin", "götür" engellenmez.
    /// </summary>
    public static class ChatProfanityFilter
    {
        private enum Kind { Exact, Prefix, Contains, Phrase }

        private sealed class Rule
        {
            public string Pattern;
            public Kind Kind;
            public bool Compact;   // boşluklar silinmiş tüm metinde de aranır ("fu ck")
            public bool NoDoubles; // desende çift harf yok → harf tekrarı tamamen kısaltılmış biçimle de karşılaştırılır
        }

        // Kural sözdizimi:
        //   kelime     → tam kelime          kök*   → kelime bu kökle başlar
        //   *parça*    → kelime içinde geçer  "a b"  → (boşluklu) art arda gelen kelimeler
        //   sonda +    → boşluksuz birleşik metinde de aranır ("fu ck you")
        //   başta ~    → Türkçe harfler ASCII'ye katlanmaz (göt ≠ got, piç ≠ pic, amın ≠ amin)
        // Türkçe karakterli kurallar varsayılan olarak ASCII karşılıklarıyla da eklenir (şerefsiz + serefsiz).
        private static readonly string[] TurkishRules =
        {
            "amk", "amq", "aq", "mk", "amcık*", "amcığ*", "amına*", "~amın", "~amını", "~amınız",
            "sik", "siki*", "sike*", "siktir*", "siktiğ*", "sikko", "*siktir*", "*sikeyim*+", "*sikerim*+", "sktr", "sktir",
            "*orospu*+", "*orosbu*", "*oruspu*", "*orspu*",
            "~piç*", "~oç", "~göt", "*götveren*", "götlek*", "götoş*",
            "yarra*", "yarak*", "*yarrak*+", "taşak*", "daşşak*",
            "pezevenk*+", "pezo", "kahpe*", "kaltak*", "kevaşe*", "fahişe*", "sürtük*", "gavat*", "puşt*", "ibne*", "lavuk",
            "şerefsiz*", "haysiyetsiz*", "namussuz*", "yavşak*", "dangalak*", "gerizekalı*", "salak*", "aptal*",
            "ahmak*", "beyinsiz*", "embesil*", "dallama*", "aşağılık*", "geber*",
            "it oğlu it", "belanı versin",
        };

        private static readonly string[] EnglishRules =
        {
            "*fuck*+", "fuk", "fck*", "fcuk*", "phuck*", "fking", "fkin", "stfu", "gtfo", "wtf", "motherf*",
            "*shit*", "sht", "*bitch*", "btch", "bastard*", "ass", "asses", "*asshole*", "asshat*", "*dumbass*", "jackass*",
            "dick", "dicks", "*dickhead*", "cock", "cocks", "*cocksucker*", "cunt*", "pussy*", "whore*", "slut*",
            "retard*", "fag", "fags", "faggot*", "nigger*", "nigga*", "wanker*", "twat", "prick", "douche*", "bollocks",
            "idiot*", "moron*", "imbecile*", "stupid", "kys", "kill yourself", "kill urself", "screw you", "piss off",
        };

        /// <summary>
        /// Türkçe karakter kullanmadan yazılmış masum kelimeler ("sıkıcı" → "sikici", "sıkıştı" → "sikisti").
        /// Kelime bunlardan biriyle başlıyorsa kelime kuralları uygulanmaz (birleşik metin / ifade kontrolü sürer).
        /// </summary>
        private static readonly string[] AllowedPrefixes =
        {
            "sikici", "sikinti", "sikildi", "sikilm", "sikilir", "sikilac", "sikilio", "sikiliyo",
            "sikisti", "sikistir", "sikisik", "sikism", "sikisac", "sikisiyo", "sikica",
        };

        private static readonly List<Rule> Rules = BuildRules();

        /// <summary>Metin küfür veya hakaret içeriyor mu?</summary>
        public static bool ContainsProfanity(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            List<string> tokens = Tokenize(text);
            if (tokens.Count == 0) return false;

            for (int t = 0; t < tokens.Count; t++)
            {
                string raw = tokens[t];
                string c2 = Collapse(raw, 2);
                // Tamamen kısaltılmış biçim yalnızca harf bilerek uzatıldıysa (3+ tekrar) kullanılır;
                // aksi halde meşru çift harfler bozulur ("sikke" → "sike", "shiitake" → "shitake").
                string c1 = HasStretchedLetter(raw) ? Collapse(raw, 1) : null;
                if (IsAllowed(c2)) continue;
                for (int r = 0; r < Rules.Count; r++)
                {
                    Rule rule = Rules[r];
                    if (rule.Kind == Kind.Phrase) continue;
                    if (Matches(rule, raw) || Matches(rule, c2) || (c1 != null && rule.NoDoubles && Matches(rule, c1))) return true;
                }
            }

            string joined = string.Concat(tokens);
            string joined2 = Collapse(joined, 2);
            string phrase = " " + string.Join(" ", tokens) + " ";
            bool stretched = HasStretchedLetter(joined);
            string joined1 = stretched ? Collapse(joined, 1) : joined2;
            string phrase1 = stretched ? Collapse(phrase, 1) : phrase;
            for (int r = 0; r < Rules.Count; r++)
            {
                Rule rule = Rules[r];
                if (rule.Compact && (joined2.Contains(rule.Pattern) || (rule.NoDoubles && joined1.Contains(rule.Pattern)))) return true;
                if (rule.Kind == Kind.Phrase)
                {
                    string needle = " " + rule.Pattern + " ";
                    if (phrase.Contains(needle) || (rule.NoDoubles && phrase1.Contains(needle))) return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------------------------- kurallar

        private static List<Rule> BuildRules()
        {
            List<Rule> list = new List<Rule>();
            HashSet<string> seen = new HashSet<string>();
            AddAll(TurkishRules, list, seen);
            AddAll(EnglishRules, list, seen);
            return list;
        }

        private static void AddAll(string[] specs, List<Rule> list, HashSet<string> seen)
        {
            foreach (string spec in specs)
            {
                string s = spec;
                bool fold = true, compact = false;
                if (s.StartsWith("~")) { fold = false; s = s.Substring(1); }
                if (s.EndsWith("+")) { compact = true; s = s.Substring(0, s.Length - 1); }

                Kind kind;
                if (s.IndexOf(' ') >= 0) kind = Kind.Phrase;
                else if (s.StartsWith("*") && s.EndsWith("*")) { kind = Kind.Contains; s = s.Trim('*'); }
                else if (s.EndsWith("*")) { kind = Kind.Prefix; s = s.TrimEnd('*'); }
                else kind = Kind.Exact;

                Add(list, seen, s, kind, compact);
                if (fold) Add(list, seen, FoldTurkish(s), kind, compact);
            }
        }

        private static void Add(List<Rule> list, HashSet<string> seen, string pattern, Kind kind, bool compact)
        {
            if (string.IsNullOrEmpty(pattern) || !seen.Add((int)kind + ":" + pattern)) return;
            list.Add(new Rule
            {
                Pattern = pattern,
                Kind = kind,
                Compact = compact,
                NoDoubles = Collapse(pattern, 1) == pattern,
            });
        }

        private static bool HasStretchedLetter(string s)
        {
            for (int i = 2; i < s.Length; i++)
            {
                if (s[i] == s[i - 1] && s[i] == s[i - 2]) return true;
            }
            return false;
        }

        private static bool IsAllowed(string token)
        {
            for (int i = 0; i < AllowedPrefixes.Length; i++)
            {
                if (token.StartsWith(AllowedPrefixes[i], System.StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool Matches(Rule rule, string token)
        {
            switch (rule.Kind)
            {
                case Kind.Exact: return token == rule.Pattern;
                case Kind.Prefix: return token.StartsWith(rule.Pattern, System.StringComparison.Ordinal);
                case Kind.Contains: return token.Contains(rule.Pattern);
                default: return false;
            }
        }

        // ------------------------------------------------------------------------------------- normalleştirme

        private static List<string> Tokenize(string text)
        {
            List<string> tokens = new List<string>();
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (IsInvisible(c)) continue;

                char mapped = MapWordChar(c);
                if (mapped == '\0' && c == '!' && sb.Length > 0 && NextIsWordChar(text, i + 1)) mapped = 'i'; // "b!tch"
                if (mapped != '\0')
                {
                    sb.Append(mapped);
                    continue;
                }
                if (IsJoiner(c) && sb.Length > 0 && NextIsWordChar(text, i + 1)) continue; // "a.m.k", "f*ck"
                Flush(sb, tokens);
            }
            Flush(sb, tokens);
            return MergeSingleLetterRuns(tokens);
        }

        private static void Flush(StringBuilder sb, List<string> tokens)
        {
            if (sb.Length == 0) return;
            tokens.Add(sb.ToString());
            sb.Length = 0;
        }

        /// <summary>"f u c k" → "fuck": en az iki tek harflik parça art arda gelirse birleştirilir.</summary>
        private static List<string> MergeSingleLetterRuns(List<string> tokens)
        {
            List<string> result = new List<string>(tokens.Count);
            StringBuilder run = new StringBuilder();
            int runCount = 0;
            for (int i = 0; i <= tokens.Count; i++)
            {
                if (i < tokens.Count && tokens[i].Length == 1)
                {
                    run.Append(tokens[i]);
                    runCount++;
                    continue;
                }
                if (runCount > 0) result.Add(run.ToString());
                run.Length = 0;
                runCount = 0;
                if (i < tokens.Count) result.Add(tokens[i]);
            }
            return result;
        }

        /// <summary>Harf (küçültülmüş) veya leetspeak karakteri ise karşılığını, değilse '\0' döner.</summary>
        private static char MapWordChar(char c)
        {
            if (c == 'İ') return 'i';
            if (char.IsLetter(c)) return char.ToLowerInvariant(c);
            switch (c)
            {
                case '0': return 'o';
                case '1': return 'i';
                case '3': return 'e';
                case '4': return 'a';
                case '5': return 's';
                case '7': return 't';
                case '@': return 'a';
                case '$': return 's';
                case '€': return 'e';
                default: return char.IsDigit(c) ? c : '\0';
            }
        }

        private static bool IsJoiner(char c)
        {
            switch (c)
            {
                case '.': case ',': case '-': case '_': case '*': case '\'': case '`': case '´':
                case '~': case '^': case '+': case '|': case '"': case '#': case '!':
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsInvisible(char c)
        {
            return CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format ||
                   CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;
        }

        private static bool NextIsWordChar(string text, int start)
        {
            for (int j = start; j < text.Length; j++)
            {
                char c = text[j];
                if (IsInvisible(c) || IsJoiner(c)) continue;
                return MapWordChar(c) != '\0';
            }
            return false;
        }

        /// <summary>Aynı harfin max'tan uzun tekrarlarını max'a indirir ("fuuuck", 1 → "fuck").</summary>
        private static string Collapse(string s, int max)
        {
            if (s.Length < 2) return s;
            StringBuilder sb = new StringBuilder(s.Length);
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                run = i > 0 && s[i] == s[i - 1] ? run + 1 : 1;
                if (run <= max) sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static string FoldTurkish(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case 'ç': sb.Append('c'); break;
                    case 'ğ': sb.Append('g'); break;
                    case 'ı': sb.Append('i'); break;
                    case 'ö': sb.Append('o'); break;
                    case 'ş': sb.Append('s'); break;
                    case 'ü': sb.Append('u'); break;
                    case 'â': sb.Append('a'); break;
                    case 'î': sb.Append('i'); break;
                    case 'û': sb.Append('u'); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
