using System.Collections.Generic;
using System.Text;
using CLSR.Simulation;
using UnityEngine;

// Emphasis inside explanations. Words between double asterisks are drawn in the interface's semibold face and
// its amber; the asterisks themselves are never shown. Only the guide, its survey note and Help draw text this way: their words
// are the game's own. Player-entered text and the general HUD labels stay plain. The same layout measures and
// draws, so wrapping, heights and highlights always agree.
internal static partial class FrostUi
{
    private readonly struct GuideRun
    {
        public readonly string Text;
        public readonly bool Strong;
        public readonly float X, Y, Width;
        public GuideRun(string text, bool strong, float x, float y, float width) { Text = text; Strong = strong; X = x; Y = y; Width = width; }
    }

    private sealed class GuideLayout
    {
        public readonly List<GuideRun> Runs = new List<GuideRun>();
        public GUIStyle Regular, Strong;
        public string Plain;
        public float Height, Line;
    }

    /// <summary>A blank line between two paragraphs, as a share of a full line.</summary>
    private const float ParagraphGap = .6f;
    private static readonly Dictionary<(string text, int width, int size, int language), GuideLayout> guideLayouts = new Dictionary<(string, int, int, int), GuideLayout>();

    /// <summary>The words as a player reads them.</summary>
    internal static string GuidePlain(string text) => text?.Replace("**", "") ?? "";

    internal static float GuideHeight(string text, GUIStyle style, float width) =>
        string.IsNullOrEmpty(text) ? 0f : LayOutGuide(text, style, width).Height;

    internal static void GuideText(Rect rect, string text, GUIStyle style, Color? color = null)
    {
        if (Event.current.type != EventType.Repaint || rect.width <= 0f || string.IsNullOrEmpty(text)) return;
        GuideLayout layout = LayOutGuide(text, style, rect.width);
        NoteText(layout.Plain, new Rect(rect.x, rect.y, rect.width, layout.Height), style);
        layout.Regular.normal.textColor = color ?? style.normal.textColor;
        layout.Strong.normal.textColor = Amber;
        foreach (GuideRun run in layout.Runs)
            (run.Strong ? layout.Strong : layout.Regular).Draw(new Rect(rect.x + run.X, rect.y + run.Y, run.Width + 4f, layout.Line), new GUIContent(run.Text), false, false, false, false);
    }

    /// <summary>Breaks the text into lines, and each line into stretches of one weight.</summary>
    private static GuideLayout LayOutGuide(string text, GUIStyle style, float width)
    {
        var key = (text, Mathf.FloorToInt(width), style.fontSize, Loc.Revision);
        if (guideLayouts.TryGetValue(key, out GuideLayout known)) return known;
        if (guideLayouts.Count >= 64) guideLayouts.Clear();
        GUIStyle Face(Font font) => new GUIStyle(style) { font = font, wordWrap = false, alignment = TextAnchor.UpperLeft };
        var layout = new GuideLayout { Regular = Face(style.font), Strong = Face(SansStrongFont), Plain = GuidePlain(text) };
        layout.Line = Measure("Ag", layout.Regular).y;
        float pitch = Measure("Ag\nAg", layout.Regular).y - layout.Line, space = Measure("a b", layout.Regular).x - Measure("ab", layout.Regular).x, y = 0f;

        var row = new List<GuideRun>();
        var word = new List<(string text, bool strong)>(); // more than one piece when the weight changes inside it: "**A1**."
        var letters = new StringBuilder();
        bool strong = false, gap = true; // whether a space stood before the word; an unspaced language joins its characters directly

        void EndRow()
        {
            layout.Runs.AddRange(row);
            layout.Height = y + layout.Line;
            y += pitch;
            row = new List<GuideRun>();
        }
        void EndPiece()
        {
            if (letters.Length > 0) word.Add((letters.ToString(), strong));
            letters.Clear();
        }
        // the row with the word at its end; words of one weight are measured and drawn as one stretch
        List<GuideRun> Extended()
        {
            var longer = new List<GuideRun>(row);
            for (int i = 0; i < word.Count; i++)
            {
                var (piece, heavy) = word[i];
                bool spaced = gap && i == 0 && longer.Count > 0;
                float x = 0f;
                if (longer.Count > 0)
                {
                    GuideRun last = longer[longer.Count - 1];
                    x = last.X + last.Width + (spaced ? space : 0f);
                    if (last.Strong == heavy)
                    {
                        piece = last.Text + (spaced ? " " : "") + piece;
                        x = last.X;
                        longer.RemoveAt(longer.Count - 1);
                    }
                }
                longer.Add(new GuideRun(piece, heavy, x, y, Measure(piece, heavy ? layout.Strong : layout.Regular).x));
            }
            return longer;
        }
        void EndWord()
        {
            EndPiece();
            if (word.Count == 0) return;
            List<GuideRun> longer = Extended();
            GuideRun end = longer[longer.Count - 1];
            if (row.Count > 0 && end.X + end.Width > width)
            {
                EndRow();
                longer = Extended();
            }
            row = longer;
            word.Clear();
        }

        // the same units that every other text of the language breaks at, each cut where the weight changes inside it
        void Unspaced(string paragraph)
        {
            var plain = new StringBuilder();
            var heavy = new List<bool>();
            for (int i = 0; i < paragraph.Length; i++)
            {
                if (paragraph[i] == '*' && i + 1 < paragraph.Length && paragraph[i + 1] == '*') { strong = !strong; i++; continue; }
                plain.Append(paragraph[i]);
                heavy.Add(strong);
            }
            bool after = strong;
            string words = plain.ToString();
            foreach (LineBreaks.Unit unit in LineBreaks.Units(words))
            {
                gap = unit.Spaced;
                for (int i = unit.Start; i < unit.Start + unit.Length; i++)
                {
                    if (letters.Length > 0 && heavy[i] != strong) EndPiece();
                    strong = heavy[i];
                    letters.Append(words[i]);
                }
                EndWord();
            }
            strong = after;
        }

        foreach (string paragraph in text.Split('\n'))
        {
            if (Loc.Current.Unspaced)
            {
                Unspaced(paragraph);
                if (row.Count > 0) EndRow();
                else y += pitch * ParagraphGap;
                continue;
            }
            for (int i = 0; i < paragraph.Length; i++)
            {
                if (paragraph[i] == ' ') EndWord();
                else if (paragraph[i] == '*' && i + 1 < paragraph.Length && paragraph[i + 1] == '*')
                {
                    EndPiece();
                    strong = !strong;
                    i++;
                }
                else letters.Append(paragraph[i]);
            }
            EndWord();
            if (row.Count > 0) EndRow();
            else y += pitch * ParagraphGap;
        }
        return guideLayouts[key] = layout;
    }
}
