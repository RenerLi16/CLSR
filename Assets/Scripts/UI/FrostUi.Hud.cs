using System;
using System.Collections.Generic;
using CLSR.Simulation;
using UnityEngine;

// The map-first planning interface: flat quiet surfaces, large unframed numerals, one directional
// action button and small icon controls. Screens opt in with FrostUi.Quiet after BeginScreen; setup
// and the prepared-plan mode keep their existing plates.
internal static partial class FrostUi
{
    /// <summary>Flat surfaces instead of framed plates, until <see cref="EndScreen"/>.</summary>
    internal static bool Quiet;

    internal static readonly Color QuietSurface = new Color32(17, 24, 30, 235);
    internal static readonly Color Teal = new Color32(96, 205, 190, 255);
    internal static readonly Color NextBlue = new Color32(136, 190, 245, 255);
    internal static readonly Color SpentGrey = new Color32(140, 153, 161, 255);
    internal static readonly Color ExpiredClay = new Color32(206, 170, 158, 255);
    private static readonly Color ActionFill = new Color32(231, 174, 97, 255);
    private static readonly Color ActionHover = new Color32(246, 197, 128, 255);
    private static readonly Color ActionDown = new Color32(201, 143, 68, 255);
    private static readonly Color ActionOff = new Color32(57, 69, 77, 240);

    internal static GUIStyle HudNumber, HudTimer, HudBranch, HudCount, HudStrong, HudText, HudSmall, HudAction;
    /// <summary>The player's name on hand-off and private screens, with the interface's own numerals.</summary>
    internal static GUIStyle QuietTitle { get { EnsureHud(); return quietTitle; } }
    private static GUIStyle quietTitle, ratingNumber, ratingLabel;
    private static float hudBuiltFor = -1f;
    private static int hudLanguage = -1;

    internal static void EnsureHud()
    {
        Ensure();
        float s = S;
        if (HudNumber != null && Mathf.Approximately(hudBuiltFor, s) && hudLanguage == Loc.Revision) return;
        hudBuiltFor = s;
        hudLanguage = Loc.Revision;
        GUIStyle Make(Font font, float size, int least, TextAnchor anchor, bool wrap = false) => new GUIStyle(GUIStyle.none)
        {
            font = font, fontSize = Mathf.Max(least, Mathf.RoundToInt(size * s)), wordWrap = wrap, alignment = anchor,
            normal = { textColor = Enamel }, richText = false, clipping = TextClipping.Overflow
        };
        HudNumber = Make(SansStrongFont, 27f, 28, TextAnchor.MiddleLeft);
        HudTimer = Make(SansStrongFont, 29f, 32, TextAnchor.MiddleCenter);
        HudBranch = Make(SansStrongFont, 13.5f, 14, TextAnchor.UpperLeft);
        HudCount = Make(SansStrongFont, 16.4f, 18, TextAnchor.UpperLeft);
        quietTitle = Make(SansStrongFont, 28f, 24, TextAnchor.UpperLeft);
        ratingNumber = Make(SansStrongFont, 16f, 17, TextAnchor.MiddleCenter);
        ratingLabel = Make(SansFont, 11.2f, 13, TextAnchor.UpperCenter, true);
        HudStrong = Make(SansStrongFont, 13f, 14, TextAnchor.UpperLeft, true);
        HudText = Make(SansFont, 11.5f, 13, TextAnchor.UpperLeft, true);
        HudSmall = Make(SansFont, 10.4f, 12, TextAnchor.UpperLeft);
        HudAction = Make(SansStrongFont, 14.5f, 15, TextAnchor.MiddleCenter);
    }

    private static readonly GUIContent scratch = new GUIContent();
    internal static Vector2 Measure(string text, GUIStyle style)
    {
        scratch.text = WithoutArrows(text);
        return style.CalcSize(scratch);
    }

    internal static float Height(string text, GUIStyle style, float width)
    {
        scratch.text = WithoutArrows(Wrapped(text, style, width));
        return style.CalcHeight(scratch, width);
    }

    private static readonly Dictionary<(string text, int width, int size, Font font), string> wraps = new Dictionary<(string, int, int, Font), string>();

    /// <summary>
    /// The text as it is measured and drawn in a column of this width. IMGUI breaks lines at spaces, so an unspaced language
    /// gets its line breaks here first (<see cref="LineBreaks"/>). Spaced languages and one-line labels come back unchanged.
    /// </summary>
    internal static string Wrapped(string text, GUIStyle style, float width)
    {
        if (!Loc.Current.Unspaced || !style.wordWrap || string.IsNullOrEmpty(text) || width < 8f || !LineBreaks.HasWide(text)) return text;
        var key = (text, Mathf.FloorToInt(width), style.fontSize, style.font);
        if (wraps.TryGetValue(key, out string known)) return known;
        if (wraps.Count >= 256) wraps.Clear();
        var line = new GUIStyle(style) { wordWrap = false };
        var content = new GUIContent();
        return wraps[key] = LineBreaks.Wrap(text, width - 1f, piece => { content.text = WithoutArrows(piece); return line.CalcSize(content).x; });
    }

    /// <summary>Unframed text over the map: a soft dark offset keeps it legible on snow.</summary>
    internal static void Shadowed(Rect rect, string text, GUIStyle style, Color? color = null)
    {
        if (Event.current.type != EventType.Repaint) return;
        float o = Mathf.Max(1f, Mathf.Round(1.2f * S));
        Text(new Rect(rect.x + o, rect.y + o, rect.width, rect.height), text, style, new Color(.03f, .05f, .07f, .85f));
        Text(rect, text, style, color ?? Enamel);
    }

    private static Texture2D scrim;
    /// <summary>One quiet gradient behind the header: dark at the window edge, clear over the map.</summary>
    internal static void TopScrim(float height)
    {
        if (Event.current.type != EventType.Repaint) return;
        if (scrim == null)
            scrim = ReviewStudyFlow.CreateMask(1, 64, (x, y) =>
            {
                float t = y / 63f; // texture row 63 is the top edge
                return (byte)Mathf.RoundToInt(255f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t * 1.55f)));
            });
        ReviewStudyFlow.DrawTexture(new Rect(0, 0, Screen.width, height), scrim, new Color(.055f, .08f, .10f, .86f));
    }

    // ------------------------------------------------------------------ the action button
    private static readonly Dictionary<Vector2Int, Texture2D> actionMasks = new Dictionary<Vector2Int, Texture2D>();

    private static Texture2D ActionMask(int w, int h)
    {
        var key = new Vector2Int(w, h);
        if (actionMasks.TryGetValue(key, out Texture2D mask) && mask != null) return mask;
        if (actionMasks.Count > 8)
        {
            foreach (Texture2D old in actionMasks.Values) if (old != null) UnityEngine.Object.Destroy(old);
            actionMasks.Clear();
        }
        float tip = h * .42f, r = h * .12f, mid = h * .5f, slope = Mathf.Sqrt(mid * mid + tip * tip);
        mask = ReviewStudyFlow.CreateMask(w, h, (x, y) =>
        {
            float px = x + .5f, py = Mathf.Abs(y + .5f - mid);
            float d = Mathf.Min(px, mid - py);
            if (px < r && py > mid - r) d = r - new Vector2(r - px, py - (mid - r)).magnitude;
            d = Mathf.Min(d, ((w - px) * mid - py * tip) / slope);
            return (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(d + .5f));
        });
        actionMasks[key] = mask;
        return mask;
    }

    /// <summary>The step's single directional button: one filled silhouette with its tip built in.</summary>
    internal static bool ActionButton(Rect rect, string label, bool enabled, out bool refused)
    {
        EnsureHud();
        rect = new Rect(Mathf.Round(rect.x), Mathf.Round(rect.y), Mathf.Round(rect.width), Mathf.Round(rect.height));
        int id = Register(rect, enabled);
        refused = PressedWhileOff(rect, id, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = Press(rect);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition), down = hover && Input.GetMouseButton(0);
            Texture2D mask = ActionMask((int)rect.width, (int)rect.height);
            if (IsFocused(id))
            {
                float o = Mathf.Max(3f, 3f * S);
                ReviewStudyFlow.DrawTexture(new Rect(rect.x - o, rect.y - o, rect.width + 2.4f * o, rect.height + 2f * o), mask, Enamel);
                float gap = o * .45f;
                ReviewStudyFlow.DrawTexture(new Rect(rect.x - gap, rect.y - gap, rect.width + 2.4f * gap, rect.height + 2f * gap), mask, FrostUiTheme.Coal);
            }
            Rect body = down ? new Rect(rect.x, rect.y + 1f, rect.width, rect.height) : rect;
            ReviewStudyFlow.DrawTexture(body, mask, !enabled ? ActionOff : down ? ActionDown : hover ? ActionHover : ActionFill);
            Text(new Rect(body.x + 8f * S, body.y, body.width - 8f * S - body.height * .42f, body.height), label, HudAction,
                enabled ? (Color)FrostUiTheme.Coal : new Color(.66f, .73f, .77f));
        }
        return clicked && enabled;
    }

    // ------------------------------------------------------------------ rating choices
    /// <summary>Every word of the label fits a cell of this width, so the label can wrap without breaking a word.</summary>
    internal static bool RatingFits(string label, float cell)
    {
        EnsureHud();
        if (cell < 76f) return false;
        if (Loc.Current.Unspaced) return Height(label, ratingLabel, cell - 10f * S) < ratingLabel.fontSize * 3.6f; // two lines at most
        foreach (string word in label.Split(' ')) if (Measure(word, ratingLabel).x > cell - 10f * S) return false;
        return true;
    }

    internal static float RatingHeight(string label, float width, bool list)
    {
        EnsureHud();
        if (!list) return ratingNumber.fontSize * 1.35f + Height(label, ratingLabel, width - 8f * S) + 15f * S;
        var left = new GUIStyle(ratingLabel) { alignment = TextAnchor.MiddleLeft };
        return Mathf.Max(SmallControlHeight, Height(label, left, width - RatingInset - 24f * S) + 12f * S);
    }

    private static float RatingInset => Mathf.Round(44f * S);

    /// <summary>One point of a scale: its number and its full label, before and after choosing. A tick marks the choice.</summary>
    internal static bool RatingAt(Rect rect, int number, string label, bool selected, bool list)
    {
        EnsureHud();
        int id = Register(rect, true);
        bool clicked = Press(rect);
        clicked |= TakeActivation(id, true);
        if (Event.current.type != EventType.Repaint) return clicked;
        float s = S;
        bool hover = !Inert && rect.Contains(Event.current.mousePosition);
        Fill(rect, selected ? SurfaceSelected : hover ? SurfaceHover : SurfaceRaised);
        Border(rect, selected ? Amber : Line, selected ? Mathf.Max(2f, 2f * s) : 1f);
        Color ink = selected ? Amber : Enamel;
        if (list)
        {
            Text(new Rect(rect.x, rect.y, RatingInset, rect.height), number.ToString(), ratingNumber, ink);
            Text(new Rect(rect.x + RatingInset, rect.y, rect.width - RatingInset - 24f * s, rect.height), label,
                new GUIStyle(ratingLabel) { alignment = TextAnchor.MiddleLeft });
            if (selected) Check(new Rect(rect.xMax - 22f * s, rect.center.y - 7f * s, 14f * s, 14f * s), Amber);
        }
        else
        {
            float line = ratingNumber.fontSize * 1.35f;
            Text(new Rect(rect.x, rect.y + 5f * s, rect.width, line), number.ToString(), ratingNumber, ink);
            Text(new Rect(rect.x + 4f * s, rect.y + 7f * s + line, rect.width - 8f * s, rect.height - line - 8f * s), label, ratingLabel);
            if (selected) Check(new Rect(rect.xMax - 17f * s, rect.y + 5f * s, 11f * s, 11f * s), Amber);
        }
        if (IsFocused(id)) FocusRing(rect);
        return clicked;
    }

    // ------------------------------------------------------------------ telescope panels (map-first screens)
    /// <summary>Compact field note in the corner, clear of the round picture.</summary>
    private static void QuietTelescopePlate(string who, string line, string valueLabel, string value)
    {
        EnsureHud();
        Rect box = QuietPlateRect(who, line, valueLabel != null);
        float s = S, pad = 9f * s, small = HudText.fontSize * 1.36f;
        Fill(box, QuietSurface);
        Text(new Rect(box.x + pad, box.y + pad * .7f, box.width, small), who, new GUIStyle(HudStrong) { wordWrap = false });
        float row = small;
        if (line != null)
        {
            Text(new Rect(box.x + pad, box.y + pad * .7f + row, box.width - 2f * pad, small), line, new GUIStyle(HudSmall), Frost);
            row += small;
        }
        if (valueLabel == null) return;
        Text(new Rect(box.x + pad, box.y + pad * .7f + row, box.width, HudCount.fontSize * 1.4f), valueLabel, new GUIStyle(HudSmall) { alignment = TextAnchor.MiddleLeft }, Enamel);
        Text(new Rect(box.x, box.y + pad * .7f + row, box.width - pad, HudCount.fontSize * 1.4f), value, new GUIStyle(HudCount) { alignment = TextAnchor.MiddleRight }, Amber);
    }

    internal static Rect QuietPlateRect(string who, string line, bool withValue)
    {
        EnsureHud();
        float s = S, pad = 9f * s, small = HudText.fontSize * 1.36f, margin = Mathf.Round(8f * s);
        float w = Mathf.Max(Measure(who, HudStrong).x, line != null ? Measure(line, HudSmall).x : 0f, 132f * s) + 2f * pad;
        return new Rect(margin, margin, Mathf.Round(w), Mathf.Round((line != null ? 2f : 1f) * small + 1.4f * pad + (withValue ? HudCount.fontSize * 1.4f : 0f)));
    }

    internal static Rect QuietClockRect
    {
        get
        {
            float s = S, w = Mathf.Round(104f * s), h = Mathf.Round(Mathf.Max(41f, 41f * s));
            return new Rect(Mathf.Round((Screen.width - w) * .5f), 0f, w, h);
        }
    }

    /// <summary>The ten-second countdown in fixed cells, so no digit moves as it runs.</summary>
    private static void QuietTelescopeClock(float secondsLeft, float totalSeconds)
    {
        EnsureHud();
        float s = S;
        int secs = Mathf.Clamp(Mathf.CeilToInt(secondsLeft), 0, 59);
        bool last = secs <= 3;
        Rect box = QuietClockRect;
        Fill(box, new Color(.045f, .065f, .08f, .94f));
        var digits = new GUIStyle(HudTimer) { fontSize = Mathf.RoundToInt(box.height * .60f) };
        float cell = Mathf.Ceil(Measure("0", digits).x + 1f), colon = Mathf.Ceil(cell * .62f), x = Mathf.Round(box.center.x - (3f * cell + colon) * .5f);
        foreach (char c in "0:" + secs.ToString("00"))
        {
            float w = c == ':' ? colon : cell;
            Text(new Rect(x, box.y, w, box.height - 6f * s), c.ToString(), digits, last ? Oxide : Enamel);
            x += w;
        }
        Rect bar = new Rect(box.x + 9f * s, box.yMax - 7f * s, box.width - 18f * s, Mathf.Max(2f, 3f * s));
        Fill(bar, FrostUiTheme.Steel);
        Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(secondsLeft / totalSeconds), bar.height), last ? Oxide : Amber);
    }

    internal static Rect QuietInstructionRect
    {
        get
        {
            float s = S, w = Mathf.Round(212f * s), h = Mathf.Round(27f * s);
            return new Rect(Screen.width - w - 8f * s, Screen.height - h - 8f * s, w, h);
        }
    }

    // ------------------------------------------------------------------ small controls
    internal enum Glyph { Plus, Minus, Fit, Help, Close }

    internal static bool IconButton(Rect rect, Glyph glyph, bool enabled, string hint = null)
    {
        EnsureHud();
        int id = Register(rect, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = Press(rect);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition), down = hover && Input.GetMouseButton(0);
            Fill(rect, down ? SurfaceSunken : hover ? SurfaceHover : QuietSurface);
            Color ink = enabled ? Enamel : new Color(.45f, .53f, .58f);
            Vector2 c = new Vector2(Mathf.Round(rect.center.x), Mathf.Round(rect.center.y));
            float r = Mathf.Round(rect.height * .2f), t = Mathf.Max(2f, Mathf.Round(rect.height * .065f));
            switch (glyph)
            {
                case Glyph.Plus:
                    Fill(new Rect(c.x - r, c.y - t * .5f, 2 * r, t), ink);
                    Fill(new Rect(c.x - t * .5f, c.y - r, t, 2 * r), ink);
                    break;
                case Glyph.Minus:
                    Fill(new Rect(c.x - r, c.y - t * .5f, 2 * r, t), ink);
                    break;
                case Glyph.Fit:
                    float arm = r * .8f;
                    for (int k = 0; k < 4; k++)
                    {
                        float sx = k % 2 == 0 ? -1f : 1f, sy = k < 2 ? -1f : 1f, x = c.x + sx * r, y = c.y + sy * r;
                        Fill(new Rect(sx < 0 ? x : x - arm, sy < 0 ? y : y - t, arm, t), ink);
                        Fill(new Rect(sx < 0 ? x : x - t, sy < 0 ? y : y - arm, t, arm), ink);
                    }
                    break;
                case Glyph.Close:
                    LineSegment(c + new Vector2(-r, -r) * .75f, c + new Vector2(r, r) * .75f, ink, t);
                    LineSegment(c + new Vector2(-r, r) * .75f, c + new Vector2(r, -r) * .75f, ink, t);
                    break;
                case Glyph.Help:
                    Text(rect, "?", new GUIStyle(HudNumber) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(rect.height * .56f) }, ink);
                    break;
            }
            if (IsFocused(id)) FocusRing(rect);
            if (hint != null && (hover || IsFocused(id)))
            {
                Vector2 size = Measure(hint, HudSmall);
                Rect tag = new Rect(rect.x - size.x - 22f * S, rect.center.y - size.y * .5f - 3f * S, size.x + 14f * S, size.y + 6f * S);
                Fill(tag, QuietSurface);
                Text(new Rect(tag.x + 7f * S, tag.y + 3f * S, size.x + 2, size.y), hint, HudSmall);
            }
        }
        return clicked && enabled;
    }

    /// <summary>
    /// A keyboard stop for something the map itself draws and clicks (a site, a branch label).
    /// Returns true when Enter or Space activates it; pointer input stays with the map.
    /// </summary>
    internal static bool KeyTarget(Rect rect, bool enabled, out bool focused)
    {
        int id = Register(rect, enabled);
        focused = enabled && IsFocused(id);
        return TakeActivation(id, enabled);
    }

    /// <summary>A small flat row with its own hover and focus state (plan chips, destination list).</summary>
    internal static bool FlatButton(Rect rect, string label, bool enabled, out bool hot, Color? accent = null, bool selected = false,
        TextAnchor anchor = TextAnchor.MiddleCenter, string detail = null, Font face = null)
    {
        EnsureHud();
        int id = Register(rect, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = Press(rect);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        bool hover = enabled && rect.Contains(Event.current.mousePosition);
        hot = enabled && (hover || IsFocused(id));
        if (Event.current.type == EventType.Repaint)
        {
            Fill(rect, selected ? SurfaceSelected : hover ? SurfaceHover : SurfaceRaised);
            float bar = accent.HasValue ? Mathf.Max(4f, 4f * S) : 0f;
            if (accent.HasValue) Fill(new Rect(rect.x, rect.y, bar, rect.height), accent.Value);
            var style = new GUIStyle(HudStrong) { alignment = anchor, wordWrap = false };
            if (face != null) style.font = face;
            float inset = 8f * S + bar;
            Color ink = !enabled ? Disabled : selected ? Amber : Enamel;
            Text(new Rect(rect.x + inset, rect.y, rect.width - inset - 8f * S, rect.height), label, style, ink);
            if (detail != null)
                Text(new Rect(rect.x + inset, rect.y, rect.width - inset - 8f * S, rect.height), detail,
                    new GUIStyle(HudText) { alignment = TextAnchor.MiddleRight, wordWrap = false }, enabled ? Frost : Disabled);
            if (IsFocused(id)) FocusRing(rect);
        }
        return clicked && enabled;
    }

    private static bool Held =>
#if UNITY_EDITOR
        GameViewInput.Held ||
#endif
        Input.GetMouseButton(0);

    /// <summary>A small round mark, filled or only its outline, with the soft shadow of text on the landscape.</summary>
    internal static void Ring(Rect rect, Color color, bool hollow)
    {
        if (Event.current.type != EventType.Repaint) return;
        Ensure();
        float o = Mathf.Max(1f, Mathf.Round(1.2f * S));
        ReviewStudyFlow.DrawTexture(new Rect(rect.x + o, rect.y + o, rect.width, rect.height), ring, new Color(.03f, .05f, .07f, .7f));
        ReviewStudyFlow.DrawTexture(rect, ring, color);
        float inner = Mathf.Max(1.5f, rect.width * .2f);
        if (hollow) ReviewStudyFlow.DrawTexture(new Rect(rect.x + inner, rect.y + inner, rect.width - 2f * inner, rect.height - 2f * inner), ring, new Color(.10f, .16f, .21f, 1f));
    }

    /// <summary>
    /// A control that its screen draws itself: the same place in the keyboard order, the same press, release and activation as
    /// every button here, and what a drawing needs to know about it.
    /// </summary>
    internal static bool Target(Rect rect, bool enabled, out bool hover, out bool down, out bool focused)
    {
        Ensure();
        int id = Register(rect, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = Press(rect);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        hover = enabled && !LanguagePicker.Open && rect.Contains(Event.current.mousePosition);
        down = hover && Held;
        focused = enabled && IsFocused(id);
        return clicked && enabled;
    }

    /// <summary>One solid rectangular action (start screen): fill changes on hover and press, ring only for keyboard focus.</summary>
    internal static bool SolidButton(Rect rect, string label, GUIStyle style, bool enabled)
    {
        Ensure();
        int id = Register(rect, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = Press(rect);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            bool down = hover && Held;
            Fill(rect, !enabled ? ActionOff : down ? ActionDown : hover ? ActionHover : ActionFill);
            Text(rect, label, style, enabled ? (Color)FrostUiTheme.Coal : new Color(.66f, .73f, .77f));
            if (IsFocused(id)) FocusRing(rect);
        }
        return clicked && enabled;
    }

    // ------------------------------------------------------------------ resource icons
    /// <summary>Logistics point states: each has its own fill or outline as well as its own colour.</summary>
    internal enum Lp { Left, Draft, Spent, Short, Expired }
    private static readonly Texture2D[] lpMasks = new Texture2D[5];

    internal static Color LpColor(Lp state) => state switch
    {
        Lp.Left => Teal, Lp.Draft => Amber, Lp.Spent => SpentGrey, Lp.Expired => ExpiredClay, _ => Oxide
    };

    internal static void LpIcon(Rect rect, Lp state)
    {
        if (Event.current.type != EventType.Repaint) return;
        ref Texture2D mask = ref lpMasks[(int)state];
        if (mask == null) mask = ReviewStudyFlow.CreateMask(48, 48, (x, y) => LpMask(state, x, y));
        ReviewStudyFlow.DrawTexture(rect, mask, LpColor(state));
    }

    // The game's stamped expedition token (octagon and pennant) in five states.
    private static byte LpMask(Lp state, int x, int y)
    {
        float dx = Mathf.Abs(x + .5f - 24f), dy = Mathf.Abs(y + .5f - 24f);
        float inside = 22.5f - Mathf.Max(Mathf.Max(dx, dy), (dx + dy) * .7071f);
        float body = Mathf.Clamp01(inside + .5f), ring = body * Mathf.Clamp01(3.6f - inside);
        float px = x + .5f, py = y + .5f;
        float pole = Mathf.Clamp01(px - 15f) * Mathf.Clamp01(18.5f - px) * Mathf.Clamp01(py - 11f) * Mathf.Clamp01(37f - py);
        float flag = Mathf.Clamp01(px - 18f) * Mathf.Clamp01(36f - Mathf.Abs(py - 30f) * 2.1f - px) * Mathf.Clamp01(37f - py) * Mathf.Clamp01(py - 23f);
        float mark = Mathf.Max(pole, flag);
        float slash = body * Mathf.Clamp01(2.4f - Mathf.Abs(px - py) * .7071f);
        float bar = Mathf.Clamp01(3.2f - Mathf.Abs(dy)) * Mathf.Clamp01(12f - dx); // a dash: gone without being used
        float value = state switch
        {
            Lp.Left => body * (1f - mark),
            Lp.Draft => Mathf.Max(Mathf.Max(ring, mark), body * .38f),
            Lp.Spent => ring * .85f,
            Lp.Expired => Mathf.Max(ring * .85f, body * bar),
            _ => Mathf.Max(ring, slash)
        };
        return (byte)Mathf.RoundToInt(255f * value);
    }
}
