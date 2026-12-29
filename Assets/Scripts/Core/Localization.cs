using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>
    /// One interface language. To add another: an entry in <see cref="Languages.All"/>, its fonts and catalog under
    /// Assets/Resources, and backend/stage5/resources/display_CODE.json (zh_Hans, with an underscore) for the support messages. Tools/Localization/README.md
    /// has the steps and the check.
    /// </summary>
    public sealed class Language
    {
        /// <summary>Stable code: saved locally and sent with a support request.</summary>
        public string Code;
        /// <summary>The language's own name, shown the same in every language.</summary>
        public string SelfName;
        /// <summary>Resources paths. No catalog means the wording in the code itself (English).</summary>
        public string Catalog, RegularFont, StrongFont;
        public bool Available = true;
        /// <summary>Written without spaces: lines may break between characters.</summary>
        public bool Unspaced;
        /// <summary>Small quantities in sentences are digits, not words, and a count belongs inside its phrase.</summary>
        public bool Digits;
        /// <summary>Typed through an input method, which a browser build cannot offer inside the canvas.</summary>
        public bool InputMethod;
        public bool IsSource => Catalog == null;
    }

    public static class Languages
    {
        public static readonly Language English = new Language { Code = "en", SelfName = "English" };
        public static readonly Language SimplifiedChinese = new Language
        {
            Code = "zh-Hans", SelfName = "简体中文", Catalog = "CLSRText/zh-Hans",
            RegularFont = "CLSRFonts/NotoSansSC-Regular", StrongFont = "CLSRFonts/NotoSansSC-Bold",
            Unspaced = true, Digits = true, InputMethod = true,
        };
        /// <summary>In the order of the menu.</summary>
        public static readonly IReadOnlyList<Language> All = new[] { English, SimplifiedChinese };

        /// <summary>The language with this code, or English for anything unknown or not available.</summary>
        public static Language Find(string code) => All.FirstOrDefault(l => l.Available && l.Code == code) ?? English;
    }

    /// <summary>
    /// The words on screen. The code holds the English template beside its key; every other language comes whole from its
    /// catalog. Slots are {0} in argument order, or {name}: names stand for the arguments in the order in which they first
    /// appear in the English template, so a translation may reorder, repeat or leave out a slot. Text is for reading
    /// only: rules, records, anchors and requests use IDs and codes, never a translated label.
    /// </summary>
    public static class Loc
    {
        private static Dictionary<string, string> catalog = new Dictionary<string, string>();
        private static readonly HashSet<string> missing = new HashSet<string>();

        public static Language Current { get; private set; } = Languages.English;
        public static string Code => Current.Code;
        /// <summary>Changes with the language: whatever was built or measured under another value is out of date.</summary>
        public static int Revision { get; private set; }
        /// <summary>Told once about each key the current catalog lacks.</summary>
        public static Action<string> OnMissing;

        /// <summary>Switches the language. A catalog that cannot be used leaves English in force and returns false.</summary>
        public static bool Use(Language language, string catalogText)
        {
            Revision++;
            missing.Clear();
            Dictionary<string, string> words = language.IsSource ? new Dictionary<string, string>() : Parse(catalogText);
            bool usable = language.IsSource || words.Count > 0;
            Current = usable ? language : Languages.English;
            catalog = usable ? words : new Dictionary<string, string>();
            return usable;
        }

        /// <summary>
        /// What <paramref name="build"/> says in another language, without any change to the screen. For a message that is decided
        /// once and may then be read in every language. The game's own thread only, like everything here.
        /// </summary>
        public static string Speaking(Wording words, Func<string> build)
        {
            Language language = Current;
            Dictionary<string, string> before = catalog;
            Current = words.Language;
            catalog = words.Entries;
            try { return build(); }
            finally { Current = language; catalog = before; }
        }

        /// <summary>UTF-8 lines "key, tab, text" with \n for a line break. A line that starts with # is a comment.</summary>
        public static Dictionary<string, string> Parse(string text)
        {
            var words = new Dictionary<string, string>();
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.TrimEnd('\r').TrimStart('\uFEFF');
                int tab = line.IndexOf('\t');
                if (tab <= 0 || line[0] == '#') continue;
                words[line.Substring(0, tab)] = line.Substring(tab + 1).Replace("\\n", "\n");
            }
            return words;
        }

        /// <summary>The text for a key in the current language.</summary>
        public static string T(string key, string english, params object[] args)
        {
            if (Current.IsSource) return Fill(english, english, args);
            if (catalog.TryGetValue(key, out string template)) return Fill(template, english, args);
            if (missing.Add(key)) OnMissing?.Invoke(key);
            return Fill(english, english, args);
        }

        /// <summary>For text that must never fall back to English, such as a support message: false when the catalog lacks it.</summary>
        public static bool TryT(string key, string english, out string text, params object[] args)
        {
            text = null;
            if (!Has(key)) return false;
            text = T(key, english, args);
            return true;
        }

        public static bool Has(string key) => Current.IsSource || catalog.ContainsKey(key);
        /// <summary>The catalog's template itself, or null.</summary>
        public static string Template(string key) => catalog.TryGetValue(key, out string template) ? template : null;

        internal static string Fill(string template, string english, object[] args)
        {
            if (args == null || args.Length == 0 || template.IndexOf('{') < 0) return template;
            List<string> names = null;
            var text = new StringBuilder(template.Length + 16);
            for (int at = 0; at < template.Length;)
            {
                int open = template.IndexOf('{', at), close = open < 0 ? -1 : template.IndexOf('}', open);
                if (close < 0) { text.Append(template, at, template.Length - at); break; }
                text.Append(template, at, open - at);
                string slot = template.Substring(open + 1, close - open - 1), format = null;
                int colon = slot.IndexOf(':');
                if (colon >= 0) { format = slot.Substring(colon + 1); slot = slot.Substring(0, colon); }
                if (!int.TryParse(slot, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                {
                    names ??= SlotNames(english);
                    index = names.IndexOf(slot);
                }
                if (index < 0 || index >= args.Length) throw new FormatException("No value for slot {" + slot + "} in: " + template);
                object value = args[index];
                text.Append(value is IFormattable number ? number.ToString(format, CultureInfo.InvariantCulture) : value?.ToString());
                at = close + 1;
            }
            return text.ToString();
        }

        /// <summary>The names in a template, each once, in order.</summary>
        public static List<string> SlotNames(string template)
        {
            var names = new List<string>();
            for (int open = template.IndexOf('{'); open >= 0; open = template.IndexOf('{', open + 1))
            {
                int close = template.IndexOf('}', open);
                if (close < 0) break;
                string name = template.Substring(open + 1, close - open - 1).Split(':')[0];
                if (!names.Contains(name)) names.Add(name);
            }
            return names;
        }

        // ------------------------------------------------------------------ small pieces of sentences
        /// <summary>"A1, A2 and A3" in a sentence, in the order given.</summary>
        public static string List(IEnumerable<string> items)
        {
            string[] all = items.ToArray();
            if (all.Length < 2) return string.Concat(all);
            if (all.Length == 2) return T("arg.pair", "{a} and {b}", all[0], all[1]);
            return T("arg.list", "{first}, {middle} and {last}", all[0], Joined(all.Skip(1).Take(all.Length - 2)), all[all.Length - 1]);
        }

        /// <summary>"A1, A2, A3" on compact labels.</summary>
        public static string Joined(IEnumerable<string> items) => string.Join(T("list.comma", ", "), items);

        private static readonly string[] Words = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };
        /// <summary>A small quantity inside a sentence: a word in English, a digit where the language uses digits.</summary>
        public static string Number(int value) =>
            !Current.Digits && value >= 0 && value < Words.Length ? Words[value] : value.ToString(CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ names and notes stored with a map
        /// <summary>
        /// Text stored in scenario data, translated as a whole by the key in <see cref="AuthoredText"/>. Anything without
        /// a key, such as a site ID, stays as it is.
        /// </summary>
        public static string Authored(string stored) =>
            string.IsNullOrEmpty(stored) ? stored : Current.IsSource || !AuthoredText.Keys.TryGetValue(AuthoredText.Plain(stored), out string key) ? AuthoredText.Shown(stored) : T(key, stored);

        /// <summary>A branch name inside a sentence or on a map, by its stored name.</summary>
        public static string Branch(string stored) => Authored(stored);
    }

    /// <summary>
    /// The words of one language as a value. A server that speaks to three players at once uses this instead of
    /// <see cref="Loc"/>, whose current language belongs to a whole process.
    /// </summary>
    public sealed class Wording
    {
        private readonly Dictionary<string, string> words;

        public Wording(Language language, string catalogText)
        {
            Language = language;
            words = language.IsSource ? new Dictionary<string, string>() : Loc.Parse(catalogText);
            if (!language.IsSource && words.Count == 0) throw new ArgumentException("The catalog for " + language.Code + " is empty.");
        }

        public Language Language { get; }
        internal Dictionary<string, string> Entries => words;
        public bool Has(string key) => Language.IsSource || words.ContainsKey(key);
        public string Template(string key) => words.TryGetValue(key, out string template) ? template : null;

        /// <summary>The text for a key. A missing translation is an error here, never English by accident.</summary>
        public string T(string key, string english, params object[] args)
        {
            if (Language.IsSource) return Loc.Fill(english, english, args);
            if (!words.TryGetValue(key, out string template)) throw new KeyNotFoundException("No " + Language.Code + " text for " + key + ".");
            return Loc.Fill(template, english, args);
        }

        /// <summary>The same sentence list as <see cref="Loc.List"/>.</summary>
        public string List(IEnumerable<string> items)
        {
            string[] all = items.ToArray();
            if (all.Length < 2) return string.Concat(all);
            if (all.Length == 2) return T("arg.pair", "{a} and {b}", all[0], all[1]);
            return T("arg.list", "{first}, {middle} and {last}", all[0], string.Join(T("list.comma", ", "), all.Skip(1).Take(all.Length - 2)), all[all.Length - 1]);
        }
    }

    /// <summary>Where the lines of an unspaced language may break. Drawing, heights and hit areas all use this.</summary>
    public static class LineBreaks
    {
        // never first on a line, and never last on one
        private const string Closing = "，。、；：？！）》」』】〕”’％…·,.;:?!)]}%";
        private const string Opening = "（《「『【〔“‘([{";

        /// <summary>A stretch that stays on one line, and whether a space stood before it.</summary>
        public readonly struct Unit
        {
            public readonly int Start, Length;
            public readonly bool Spaced;
            public Unit(int start, int length, bool spaced) { Start = start; Length = length; Spaced = spaced; }
        }

        public static bool IsWide(char c) =>
            c >= '\u2E80' && c <= '\u9FFF' || c >= '\uF900' && c <= '\uFAFF' || c >= '\uFF00' && c <= '\uFF60' || c >= '\uAC00' && c <= '\uD7AF';

        public static bool HasWide(string text)
        {
            if (text != null) foreach (char c in text) if (IsWide(c) || char.IsSurrogate(c)) return true;
            return false;
        }

        /// <summary>
        /// The units of one paragraph. Chinese characters stand alone; Latin words, IDs, clock values and counters stay whole;
        /// an amount keeps its unit ("2 LP", "3 人") and a letter its branch ("A 支线"); punctuation stays with its neighbour.
        /// </summary>
        public static List<Unit> Units(string text)
        {
            var units = new List<Unit>();
            int i = 0;
            bool spaced = false;
            while (i < text.Length)
            {
                if (text[i] == ' ') { spaced = true; i++; continue; }
                int start = i;
                while (i < text.Length && Opening.IndexOf(text[i]) >= 0) i++;
                if (i < text.Length) i = Word(text, i);
                for (;;)
                {
                    while (i < text.Length && Closing.IndexOf(text[i]) >= 0) i++;
                    if (!KeepsNext(text, start, i)) break;
                    i = Word(text, i + 1); // across the space
                    if (i < text.Length && (text[i - 1] == '回' && text[i] == '合' || text[i - 1] == '段' && text[i] == '路')) i++;
                }
                units.Add(new Unit(start, i - start, spaced));
                spaced = false;
            }
            // Never one character alone on the last line: it takes its neighbour along.
            int last = units.Count - 1;
            if (last >= 2 && !units[last].Spaced && IsWide(text[units[last].Start]) && IsWide(text[units[last - 1].Start]))
            {
                units[last - 1] = new Unit(units[last - 1].Start, units[last].Start + units[last].Length - units[last - 1].Start, units[last - 1].Spaced);
                units.RemoveAt(last);
            }
            return units;
        }

        /// <summary>The end of the character or unspaced word at <paramref name="i"/>.</summary>
        private static int Word(string text, int i)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length) return i + 2;
            if (text[i] == '玩' && i + 1 < text.Length && text[i + 1] == '家') return i + 2;
            if (IsWide(text[i])) return i + 1;
            while (i < text.Length && text[i] != ' ' && !IsWide(text[i]) && !char.IsSurrogate(text[i]) && Opening.IndexOf(text[i]) < 0) i++;
            return i;
        }

        /// <summary>"2" before " LP" or " 人", "第" before " 2", "A" before " 支线": the space inside does not break.</summary>
        private static bool KeepsNext(string text, int start, int end)
        {
            if (end >= text.Length - 1 || text[end] != ' ' || text[end + 1] == ' ' || end == start) return false;
            char last = text[end - 1], next = text[end + 1];
            if (last == '第' || last == '家' && end >= 2 && text[end - 2] == '玩') return char.IsDigit(next); // "第 2", "玩家 3"
            bool letter = end - start == 1 && last >= 'A' && last <= 'Z';
            if (letter) return IsWide(next);
            if (!char.IsDigit(last)) return false;
            return IsWide(next) && "人个段秒回天支次轮名点票张".IndexOf(next) >= 0 || string.CompareOrdinal(text, end + 1, "EP", 0, 2) == 0 || string.CompareOrdinal(text, end + 1, "LP", 0, 2) == 0;
        }

        /// <summary>The text with a line break wherever a line of <paramref name="width"/> is full.</summary>
        public static string Wrap(string text, float width, Func<string, float> measure)
        {
            var wrapped = new StringBuilder(text.Length + 8);
            string[] paragraphs = text.Split('\n');
            for (int p = 0; p < paragraphs.Length; p++)
            {
                if (p > 0) wrapped.Append('\n');
                string paragraph = paragraphs[p];
                int line = -1, end = 0;
                foreach (Unit unit in Units(paragraph))
                {
                    if (line >= 0 && measure(paragraph.Substring(line, unit.Start + unit.Length - line)) > width)
                    {
                        wrapped.Append(paragraph, line, end - line).Append('\n');
                        line = -1;
                    }
                    if (line < 0) line = unit.Start;
                    end = unit.Start + unit.Length;
                }
                if (line >= 0) wrapped.Append(paragraph, line, end - line);
            }
            return wrapped.ToString();
        }
    }
}
