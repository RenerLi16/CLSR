using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The game's one visual language for IMGUI screens (start menu, standard review flow, v16 flow).
/// Coal/steel surfaces, enamel primary text, frost secondary text, amber for the current action or
/// selection, oxide for warnings, rescue green for outcomes. Josefin Slab for titles, headings and
/// prominent numbers; Open Sans for everything players read or answer. Sizes, padding and control
/// states live here and nowhere else.
///
/// Keyboard: Tab / Shift+Tab (or Down / Up) move focus through the visible controls in the order
/// they are drawn; Enter or Space activates the focused control; Left / Right step a focused
/// slider. Focus is an enamel ring around a control; a committed choice is amber with a check
/// mark. Each screen calls <see cref="BeginScreen"/> at the top of OnGUI and
/// <see cref="EndScreen"/> at the end.
/// </summary>
internal static class FrostUi
{
    // ------------------------------------------------------------------ palette
    internal static readonly Color Surface = new Color32(16, 22, 27, 247);
    internal static readonly Color SurfaceRaised = new Color32(27, 37, 44, 252);
    internal static readonly Color SurfaceHover = new Color32(36, 49, 58, 252);
    internal static readonly Color SurfaceSunken = new Color32(10, 15, 19, 245);
    internal static readonly Color SurfaceSelected = new Color32(48, 40, 27, 252);
    internal static readonly Color Line = new Color32(70, 87, 97, 255);
    internal static readonly Color LineStrong = new Color32(124, 146, 158, 255);
    internal static readonly Color Enamel = FrostUiTheme.Enamel;
    internal static readonly Color Frost = FrostUiTheme.Frost;
    internal static readonly Color Amber = FrostUiTheme.Amber;
    internal static readonly Color Oxide = FrostUiTheme.Oxide;
    internal static readonly Color Rescued = FrostUiTheme.Rescued;
    internal static readonly Color Disabled = new Color32(128, 146, 156, 255);

    internal enum Tone { Info, Action, Warning, Success }
    internal enum Kind { Primary, Secondary, Quiet }

    // ------------------------------------------------------------------ scale and spacing
    internal static float S => ScaleForScreen(.62f);
    internal static float ScaleForScreen(float minimum) =>
        Mathf.Max(minimum, Mathf.Min(Screen.width / 1060f, Screen.height / 620f));
    internal static float Pad => Mathf.Round(16f * S);
    internal static float Gap => Mathf.Round(8f * S);
    internal static float ControlHeight => Mathf.Max(34f, Mathf.Round(38f * S));
    internal static float SmallControlHeight => Mathf.Max(30f, Mathf.Round(32f * S));

    // ------------------------------------------------------------------ layout width
    // IMGUI's layout pass hands out placeholder rectangles, so text heights are measured against
    // the width of the column being drawn, which each panel sets before laying out its content.
    private static readonly Stack<float> widths = new Stack<float>();
    internal static float ContentWidth = 320f;

    /// <summary>Set the column width for the controls that follow (call before a GUILayout area).</summary>
    internal static void Column(float width)
    {
        widths.Clear();
        ContentWidth = Mathf.Max(40f, width);
    }

    internal static void Indent(float pixels)
    {
        widths.Push(ContentWidth);
        ContentWidth = Mathf.Max(40f, ContentWidth - pixels);
    }

    internal static void Outdent()
    {
        if (widths.Count > 0) ContentWidth = widths.Pop();
    }

    // ------------------------------------------------------------------ fonts and text roles
    private static Font slab, sans, sansStrong;
    internal static Font SlabFont => slab ??= Resources.Load<Font>("CLSRFonts/JosefinSlab-SemiBold") ?? ReviewStudyFlow.StudyFont;
    internal static Font SansFont => sans ??= Resources.Load<Font>("CLSRFonts/OpenSans-Regular") ?? SlabFont;
    internal static Font SansStrongFont => sansStrong ??= Resources.Load<Font>("CLSRFonts/OpenSans-SemiBold") ?? SansFont;

    internal static GUIStyle Title, Heading, Number, Body, BodyStrong, Secondary, Caption, ButtonLabel, OptionLabel,
        StatusText, FieldText, Mono;
    private static float builtFor = -1f;
    private static Texture2D plate, glass, ring;

    internal static void Ensure()
    {
        float s = S;
        if (Title != null && Mathf.Approximately(builtFor, s) && plate != null) return;
        builtFor = s;
        GUIStyle Make(Font font, float size, Color color, bool wrap = true, TextAnchor anchor = TextAnchor.UpperLeft) =>
            new GUIStyle(GUIStyle.none)
            {
                font = font, fontSize = Mathf.Max(11, Mathf.RoundToInt(size * s)), wordWrap = wrap, richText = false,
                alignment = anchor, normal = { textColor = color }, padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Clip
            };
        Title = Make(SlabFont, 31f, Enamel);
        Heading = Make(SlabFont, 24f, Enamel);
        Number = Make(SlabFont, 40f, Enamel, false, TextAnchor.MiddleLeft);
        Body = Make(SansFont, 15f, Enamel);
        Body.fontSize = Mathf.Max(13, Body.fontSize);
        BodyStrong = new GUIStyle(Body) { font = SansStrongFont };
        Secondary = Make(SansFont, 13.5f, Frost);
        Secondary.fontSize = Mathf.Max(12, Secondary.fontSize);
        Caption = Make(SansStrongFont, 11.5f, Frost);
        Caption.fontSize = Mathf.Max(11, Caption.fontSize);
        ButtonLabel = Make(SansStrongFont, 15f, Enamel, true, TextAnchor.MiddleCenter);
        ButtonLabel.fontSize = Mathf.Max(13, ButtonLabel.fontSize);
        OptionLabel = new GUIStyle(Body) { alignment = TextAnchor.MiddleLeft };
        StatusText = new GUIStyle(BodyStrong);
        FieldText = new GUIStyle(GUI.skin.textArea)
        {
            font = SansFont, fontSize = Body.fontSize, wordWrap = true,
            normal = { textColor = Enamel, background = Solid(SurfaceSunken) },
            focused = { textColor = Enamel, background = Solid(SurfaceSunken) },
            hover = { textColor = Enamel, background = Solid(SurfaceSunken) },
            active = { textColor = Enamel, background = Solid(SurfaceSunken) },
            padding = new RectOffset(10, 10, 8, 8)
        };
        Mono = new GUIStyle(Body);
        if (plate == null) plate = ReviewStudyFlow.CreateDispatchFrame();
        if (glass == null) glass = ReviewStudyFlow.CreateTooltipFrame();
        if (ring == null)
            ring = ReviewStudyFlow.CreateMask(32, 32, (x, y) =>
            {
                float d = Mathf.Sqrt((x - 15.5f) * (x - 15.5f) + (y - 15.5f) * (y - 15.5f));
                return d <= 15.5f ? (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(15.8f - d)) : (byte)0;
            });
    }

    private static readonly Dictionary<Color, Texture2D> solids = new Dictionary<Color, Texture2D>();
    private static Texture2D Solid(Color color)
    {
        if (solids.TryGetValue(color, out Texture2D texture) && texture != null) return texture;
        texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixel(0, 0, color);
        texture.Apply();
        solids[color] = texture;
        return texture;
    }

    // ------------------------------------------------------------------ keyboard focus
    private static int index, lastCount, focus = -1, activate = -1, stepSlider;
    private static bool focusVisible;
    private static string focusTextField;

    /// <summary>Call first in OnGUI. Handles Tab / arrows / Enter / Space for the controls drawn below.</summary>
    internal static void BeginScreen()
    {
        Ensure();
        index = 0;
        Event input = Event.current;
        if (input.type == EventType.MouseDown) focusVisible = false;
        if (input.type != EventType.KeyDown || lastCount == 0) return;
        bool typing = GUIUtility.keyboardControl != 0 && focusTextField != null;
        switch (input.keyCode)
        {
            case KeyCode.Tab:
                Move(input.shift ? -1 : 1);
                input.Use();
                break;
            case KeyCode.DownArrow when !typing:
                Move(1);
                input.Use();
                break;
            case KeyCode.UpArrow when !typing:
                Move(-1);
                input.Use();
                break;
            case KeyCode.LeftArrow when !typing && focus >= 0:
                stepSlider = -1;
                break;
            case KeyCode.RightArrow when !typing && focus >= 0:
                stepSlider = 1;
                break;
            case KeyCode.Return when !typing:
            case KeyCode.KeypadEnter when !typing:
            case KeyCode.Space when !typing:
                if (focus >= 0 && focus < lastCount)
                {
                    activate = focus;
                    focusVisible = true;
                    input.Use();
                }
                break;
            case KeyCode.Escape when typing:
                GUIUtility.keyboardControl = 0;
                focusTextField = null;
                input.Use();
                break;
        }
    }

    private static void Move(int direction)
    {
        focusVisible = true;
        focus = focus < 0 ? (direction > 0 ? 0 : lastCount - 1) : (focus + direction + lastCount) % lastCount;
        GUIUtility.keyboardControl = 0;
        focusTextField = null;
    }

    /// <summary>Call last in OnGUI.</summary>
    internal static void EndScreen()
    {
        if (Event.current.type == EventType.Repaint || Event.current.type == EventType.Layout) lastCount = index;
        if (Event.current.type == EventType.KeyDown || Event.current.type == EventType.Used)
        {
            activate = -1;
            stepSlider = 0;
        }
        if (focus >= lastCount) focus = -1;
    }

    internal static int FocusIndex => focus;

    /// <summary>Put keyboard focus on a control index (drawing order); visible draws the ring now.</summary>
    internal static void SetFocus(int id, bool visible)
    {
        focus = id;
        focusVisible = visible;
    }

    /// <summary>Forget focus (a new screen or a new private turn starts at the top).</summary>
    internal static void ResetFocus()
    {
        focus = -1;
        activate = -1;
        focusVisible = false;
        focusTextField = null;
        GUIUtility.keyboardControl = 0;
    }

    private static int Register(Rect rect, bool enabled)
    {
        int id = index++;
        Event input = Event.current;
        if (enabled && input.type == EventType.MouseDown && rect.Contains(input.mousePosition)) focus = id;
        return id;
    }

    private static bool IsFocused(int id) => focusVisible && focus == id;

    private static bool TakeActivation(int id, bool enabled)
    {
        if (activate != id || !enabled) return false;
        activate = -1;
        return true;
    }

    // ------------------------------------------------------------------ primitives
    internal static void Fill(Rect rect, Color color)
    {
        if (Event.current.type == EventType.Repaint && rect.width > 0 && rect.height > 0)
            ReviewStudyFlow.FillRect(rect, color);
    }

    internal static void Border(Rect r, Color color, float width = 1f)
    {
        Fill(new Rect(r.x, r.y, r.width, width), color);
        Fill(new Rect(r.x, r.yMax - width, r.width, width), color);
        Fill(new Rect(r.x, r.y, width, r.height), color);
        Fill(new Rect(r.xMax - width, r.y, width, r.height), color);
    }

    internal static void LineSegment(Vector2 a, Vector2 b, Color color, float width)
    {
        if (Event.current.type != EventType.Repaint) return;
        Vector2 d = b - a;
        Matrix4x4 matrix = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        ReviewStudyFlow.FillRect(new Rect(a.x, a.y - width / 2f, d.magnitude, width), color);
        GUI.matrix = matrix;
    }

    internal static void Check(Rect box, Color color)
    {
        float w = Mathf.Max(2f, box.height * .16f);
        Vector2 a = new(box.x + box.width * .18f, box.y + box.height * .55f);
        Vector2 b = new(box.x + box.width * .42f, box.y + box.height * .78f);
        Vector2 c = new(box.x + box.width * .84f, box.y + box.height * .24f);
        LineSegment(a, b, color, w);
        LineSegment(b, c, color, w);
    }

    internal static void Text(Rect rect, string text, GUIStyle style, Color? color = null)
    {
        if (Event.current.type != EventType.Repaint || rect.width <= 0) return;
        Color previous = style.normal.textColor;
        if (color.HasValue) style.normal.textColor = color.Value;
        style.Draw(rect, new GUIContent(text), false, false, false, false);
        style.normal.textColor = previous;
    }

    /// <summary>Text on the map: always on a solid chip, never only an outline over snow.</summary>
    internal static Rect Chip(Vector2 anchor, string text, Color accent, GUIStyle style = null, bool alignRight = false)
    {
        style ??= Caption;
        Vector2 size = style.CalcSize(new GUIContent(text));
        float px = 7f * S, py = 3f * S;
        Rect rect = new(anchor.x - (alignRight ? size.x + 2 * px : 0), anchor.y, size.x + 2 * px, size.y + 2 * py);
        Fill(rect, new Color(.06f, .09f, .11f, .92f));
        Fill(new Rect(rect.x, rect.y, Mathf.Max(2f, 3f * S), rect.height), accent);
        Text(new Rect(rect.x + px + 1f * S, rect.y + py, size.x + 2, size.y), text, style, Enamel);
        return rect;
    }

    /// <summary>An opaque panel: coal surface with the frost etched edge.</summary>
    internal static void Panel(Rect rect)
    {
        Ensure();
        Fill(rect, Surface);
        if (Event.current.type == EventType.Repaint) ReviewStudyFlow.DrawFrame(rect, glass, 22f * S);
    }

    // ------------------------------------------------------------------ text roles (layout)
    internal static void TitleText(string text) => GUILayout.Label(text, Title);

    internal static void HeadingText(string text)
    {
        GUILayout.Label(text, Heading);
        GUILayout.Space(Gap * .75f);
    }

    internal static void BodyText(string text, bool strong = false)
    {
        GUILayout.Label(text, strong ? BodyStrong : Body);
        GUILayout.Space(Gap * .75f);
    }

    internal static void SecondaryText(string text)
    {
        GUILayout.Label(text, Secondary);
        GUILayout.Space(Gap * .5f);
    }

    /// <summary>Short all-caps label for a group, with a hairline rule.</summary>
    internal static void Section(string caption)
    {
        GUILayout.Space(Gap);
        GUILayout.Label(caption.ToUpperInvariant(), Caption);
        Rect rule = GUILayoutUtility.GetRect(1f, Mathf.Max(1f, S), GUILayout.ExpandWidth(true));
        Fill(new Rect(rule.x, rule.y + 2f, rule.width, 1f), Line);
        GUILayout.Space(Gap * .75f);
    }

    /// <summary>A boxed message: Info (frost bar), Action (amber), Warning (oxide), Success (green).</summary>
    internal static void Status(string text, Tone tone = Tone.Info)
    {
        Ensure();
        var content = new GUIContent(text);
        float pad = 10f * S;
        GUIStyle style = tone == Tone.Info ? Body : StatusText;
        float height = style.CalcHeight(content, Mathf.Max(10f, ContentWidth - 2 * pad - 4f * S)) + 2 * pad;
        Rect box = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        Color accent = tone == Tone.Action ? Amber : tone == Tone.Warning ? Oxide : tone == Tone.Success ? Rescued : Frost;
        Fill(box, SurfaceSunken);
        Fill(new Rect(box.x, box.y, Mathf.Max(3f, 4f * S), box.height), accent);
        Text(new Rect(box.x + pad + 4f * S, box.y + pad, box.width - 2 * pad - 4f * S, box.height - 2 * pad), text, style,
            tone == Tone.Info ? Enamel : accent);
        GUILayout.Space(Gap);
    }

    // ------------------------------------------------------------------ buttons
    internal static bool Button(string label, Kind kind = Kind.Secondary, bool enabled = true, string disabledReason = null,
        float minHeight = 0f)
    {
        Ensure();
        var content = new GUIContent(label);
        float textHeight = ButtonLabel.CalcHeight(content, ContentWidth - 28f * S) + 14f * S;
        Rect rect = GUILayoutUtility.GetRect(1f, Mathf.Max(minHeight > 0 ? minHeight : ControlHeight, textHeight),
            GUILayout.ExpandWidth(true));
        bool clicked = ButtonAt(rect, label, kind, enabled);
        if (!enabled && !string.IsNullOrEmpty(disabledReason))
        {
            GUILayout.Space(2f * S);
            GUILayout.Label(disabledReason, Secondary);
        }
        GUILayout.Space(Gap * .75f);
        return clicked;
    }

    /// <summary>A frost plate button at a fixed rectangle. Primary: amber rail and label.</summary>
    internal static bool ButtonAt(Rect rect, string label, Kind kind = Kind.Secondary, bool enabled = true, GUIStyle labelStyle = null)
    {
        Ensure();
        int id = Register(rect, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        if (Event.current.type == EventType.Repaint)
        {
            float s = S;
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            bool down = hover && Input.GetMouseButton(0);
            Rect body = down ? new Rect(rect.x, rect.y + 1.5f, rect.width, rect.height) : rect;
            Fill(new Rect(body.x + 3, body.y + 3, body.width - 6, body.height - 6),
                !enabled ? SurfaceSunken : down ? SurfaceSunken : hover ? SurfaceHover : SurfaceRaised);
            Color tint = !enabled ? new Color(1f, 1f, 1f, .45f) : hover || kind == Kind.Primary ? Color.white : new Color(.82f, .88f, .91f, .95f);
            if (kind != Kind.Quiet) ReviewStudyFlow.DrawFrame(body, plate, 12f * s, tint);
            else Border(body, enabled ? Line : new Color(Line.r, Line.g, Line.b, .5f));
            if (kind == Kind.Primary && enabled)
                Fill(new Rect(body.x + 14f * s, body.yMax - 6f * s, body.width - 28f * s, Mathf.Max(2f, 2f * s)), Amber);
            Color text = !enabled ? Disabled : kind == Kind.Primary ? Enamel : Enamel;
            Text(new Rect(body.x + 12f * s, body.y + 2f, body.width - 24f * s, body.height - 4f), label, labelStyle ?? ButtonLabel, text);
            if (IsFocused(id)) FocusRing(rect);
        }
        return clicked && enabled;
    }

    internal static void FocusRing(Rect rect)
    {
        float o = 3f * S;
        Border(new Rect(rect.x - o, rect.y - o, rect.width + 2 * o, rect.height + 2 * o), Enamel, Mathf.Max(2f, 2f * S));
    }

    // ------------------------------------------------------------------ options, checkboxes
    /// <summary>A radio-style choice row. Selected: amber dot, amber edge and a check mark.</summary>
    internal static bool Option(string label, bool selected, bool enabled = true, string detail = null)
    {
        Ensure();
        float s = S;
        float indicator = 18f * s, left = 14f * s + indicator + 10f * s, right = 34f * s;
        var content = new GUIContent(label);
        float width = Mathf.Max(20f, ContentWidth - left - right);
        float h = (detail != null ? BodyStrong : OptionLabel).CalcHeight(content, width) +
                  (detail != null ? Secondary.CalcHeight(new GUIContent(detail), width) + 2f * s : 0f) + 14f * s;
        Rect probe = GUILayoutUtility.GetRect(1f, Mathf.Max(SmallControlHeight, h), GUILayout.ExpandWidth(true));
        bool clicked = OptionAt(probe, label, selected, enabled, detail);
        GUILayout.Space(Gap * .5f);
        return clicked;
    }

    /// <summary>A compact choice for a row of short labels (Plan A / Plan B): centred label, check when chosen.</summary>
    internal static bool ChipOptionAt(Rect rect, string label, bool selected, bool enabled = true)
    {
        Ensure();
        float s = S;
        int id = Register(rect, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            Fill(rect, selected ? SurfaceSelected : hover ? SurfaceHover : SurfaceRaised);
            Border(rect, selected ? Amber : Line, selected ? Mathf.Max(1.5f, 1.5f * s) : 1f);
            GUIStyle style = selected ? new GUIStyle(BodyStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false }
                                      : new GUIStyle(OptionLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            float tw = style.CalcSize(new GUIContent(label)).x, check = selected ? 16f * s : 0f;
            float x = rect.center.x - (tw + check) * .5f;
            if (selected) Check(new Rect(x - 2f * s, rect.center.y - 7f * s, 14f * s, 14f * s), Amber);
            Text(new Rect(x + check, rect.y, tw + 4, rect.height), label, style, !enabled ? Disabled : selected ? Amber : Enamel);
            if (IsFocused(id)) FocusRing(rect);
        }
        return clicked && enabled;
    }

    internal static bool OptionAt(Rect rect, string label, bool selected, bool enabled = true, string detail = null, bool square = false)
    {
        Ensure();
        float s = S;
        int id = Register(rect, enabled);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
        GUI.enabled = was;
        clicked |= TakeActivation(id, enabled);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            Fill(rect, selected ? SurfaceSelected : hover ? SurfaceHover : SurfaceRaised);
            Border(rect, selected ? Amber : Line, selected ? Mathf.Max(1.5f, 1.5f * s) : 1f);
            float indicator = 18f * s;
            Rect mark = new(rect.x + 12f * s, rect.y + Mathf.Min(rect.height * .5f, 18f * s) - indicator * .5f + (rect.height > 44f * s ? 4f * s : 0f), indicator, indicator);
            if (rect.height <= 44f * s) mark.y = rect.center.y - indicator * .5f;
            if (square)
            {
                Fill(mark, selected ? Amber : SurfaceSunken);
                Border(mark, selected ? Amber : LineStrong, Mathf.Max(1.5f, 1.5f * s));
                if (selected) Check(new Rect(mark.x + 2, mark.y + 2, mark.width - 4, mark.height - 4), FrostUiTheme.Coal);
            }
            else
            {
                ReviewStudyFlow.DrawTexture(mark, ring, selected ? Amber : LineStrong);
                float inner = indicator * .72f;
                ReviewStudyFlow.DrawTexture(new Rect(mark.center.x - inner / 2, mark.center.y - inner / 2, inner, inner), ring,
                    selected ? SurfaceSelected : SurfaceSunken);
                if (selected)
                {
                    float dot = indicator * .42f;
                    ReviewStudyFlow.DrawTexture(new Rect(mark.center.x - dot / 2, mark.center.y - dot / 2, dot, dot), ring, Amber);
                }
            }
            float left = mark.xMax + 10f * s, right = 34f * s;
            Rect labelRect = new(left, rect.y + 7f * s, rect.xMax - left - right, rect.height - 14f * s);
            float labelHeight = OptionLabel.CalcHeight(new GUIContent(label), labelRect.width);
            if (detail == null) labelRect = new Rect(labelRect.x, rect.center.y - labelHeight / 2f, labelRect.width, labelHeight + 2);
            Text(labelRect, label, detail == null ? OptionLabel : BodyStrong, enabled ? Enamel : Disabled);
            if (detail != null)
                Text(new Rect(left, rect.y + 7f * s + BodyStrong.CalcHeight(new GUIContent(label), labelRect.width) + 2f * s,
                    rect.xMax - left - right, rect.height), detail, Secondary);
            if (selected && !square)
                Check(new Rect(rect.xMax - 26f * s, rect.center.y - 8f * s, 16f * s, 16f * s), Amber);
            if (IsFocused(id)) FocusRing(rect);
        }
        return clicked && enabled;
    }

    internal static bool Checkbox(string label, bool value, bool enabled = true)
    {
        Ensure();
        float s = S;
        var content = new GUIContent(label);
        float h = OptionLabel.CalcHeight(content, Mathf.Max(20f, ContentWidth - 74f * s)) + 14f * s;
        Rect probe = GUILayoutUtility.GetRect(1f, Mathf.Max(SmallControlHeight, h), GUILayout.ExpandWidth(true));
        bool clicked = OptionAt(probe, label, value, enabled, null, square: true);
        GUILayout.Space(Gap * .5f);
        return clicked ? !value : value;
    }

    // ------------------------------------------------------------------ slider and text field
    private static int sliderHot = -1;

    /// <summary>Horizontal slider with snapping; draggable, clickable and Left/Right when focused.</summary>
    internal static float Slider(float value, float min, float max, float step, string label)
    {
        Ensure();
        float s = S;
        GUILayout.Label(label, BodyStrong);
        GUILayout.Space(4f * s);
        Rect rect = GUILayoutUtility.GetRect(1f, 30f * s, GUILayout.ExpandWidth(true));
        int id = Register(rect, true);
        Event input = Event.current;
        Rect track = new(rect.x + 10f * s, rect.center.y - 3f * s, rect.width - 20f * s, 6f * s);
        float Pick(Vector2 p) => Mathf.Lerp(min, max, Mathf.InverseLerp(track.x, track.xMax, p.x));
        if (input.type == EventType.MouseDown && input.button == 0 && rect.Contains(input.mousePosition))
        {
            sliderHot = id;
            value = Pick(input.mousePosition);
            input.Use();
        }
        else if (input.type == EventType.MouseDrag && sliderHot == id)
        {
            value = Pick(input.mousePosition);
            input.Use();
        }
        else if (input.type == EventType.MouseUp && sliderHot == id) sliderHot = -1;
        if (focus == id && stepSlider != 0 && input.type == EventType.KeyDown)
        {
            value += stepSlider * step;
            input.Use();
        }
        value = Mathf.Clamp(Mathf.Round(value / step) * step, min, max);
        if (input.type == EventType.Repaint)
        {
            float t = Mathf.InverseLerp(min, max, value);
            Fill(track, SurfaceSunken);
            Border(track, Line);
            Fill(new Rect(track.x, track.y, track.width * t, track.height), Amber);
            float knob = 18f * s;
            Rect thumb = new(track.x + track.width * t - knob / 2, track.center.y - knob / 2, knob, knob);
            ReviewStudyFlow.DrawTexture(thumb, ring, Enamel);
            ReviewStudyFlow.DrawTexture(new Rect(thumb.x + 3, thumb.y + 3, thumb.width - 6, thumb.height - 6), ring, Amber);
            if (IsFocused(id)) FocusRing(rect);
        }
        GUILayout.Space(Gap);
        return value;
    }

    internal static string TextArea(string name, string value, int limit, float minHeight)
    {
        Ensure();
        float fieldHeight = Mathf.Max(minHeight * S, FieldText.CalcHeight(new GUIContent(value ?? ""), ContentWidth) + 8f);
        Rect rect = GUILayoutUtility.GetRect(1f, fieldHeight, GUILayout.ExpandWidth(true));
        int id = Register(rect, true);
        if (focus == id && focusVisible && focusTextField != name && Event.current.type == EventType.Repaint)
        {
            focusTextField = name;
            GUI.FocusControl(name);
        }
        GUI.SetNextControlName(name);
        string result = GUI.TextArea(rect, value ?? "", limit, FieldText);
        if (Event.current.type == EventType.Repaint)
        {
            bool editing = GUI.GetNameOfFocusedControl() == name;
            if (editing) focusTextField = name;
            Border(rect, editing ? Amber : Line, editing ? Mathf.Max(1.5f, 1.5f * S) : 1f);
            if (IsFocused(id) && !editing) FocusRing(rect);
        }
        GUILayout.Label((result?.Length ?? 0) + " / " + limit + " characters", Secondary);
        GUILayout.Space(Gap);
        return result;
    }

    // ------------------------------------------------------------------ map navigation
    /// <summary>The single zoom group: top-right of the usable map area, order − Reset +.</summary>
    /// <summary>The zoom group: a vertical + / Reset / − stack at the map's right edge, vertically centred,
    /// clear of the timer (top right) and the primary action (bottom right).</summary>
    internal static Rect ZoomRect(Rect map)
    {
        // fixed width (no style lookup) so pointer tests outside OnGUI see the same rect; fits "Reset" at the minimum font size
        float s = S, w = Mathf.Max(74f * s, 62f), h = 3 * SmallControlHeight + 2 * 4f * s;
        return new Rect(map.xMax - w - 10f * s, map.center.y - h * .5f, w, h);
    }

    internal static void ZoomGroup(Rect map, GraphCameraFraming framing)
    {
        if (framing == null || map.width < 220f * S || map.height < 160f * S) return;
        Rect bar = ZoomRect(map);
        float s = S, button = SmallControlHeight, gap = 4f * s;
        Fill(new Rect(bar.x - 4f * s, bar.y - 4f * s, bar.width + 8f * s, bar.height + 8f * s), new Color(.06f, .09f, .11f, .86f));
        if (ButtonAt(new Rect(bar.x, bar.y, bar.width, button), "+", Kind.Secondary, framing.CanZoomIn)) framing.ZoomIn();
        if (ButtonAt(new Rect(bar.x, bar.y + button + gap, bar.width, button), "Reset", Kind.Secondary,
                !framing.IsDefaultView)) framing.ResetView();
        if (ButtonAt(new Rect(bar.x, bar.yMax - button, bar.width, button), "−", Kind.Secondary, framing.CanZoomOut)) framing.ZoomOut();
    }

    // ------------------------------------------------------------------ private hand-off
    /// <summary>The opaque pass-the-device screen shared by every mode. Returns true when Ready is pressed.</summary>
    internal static bool Handoff(int playerNumber, string purpose, string note = null)
    {
        Ensure();
        float s = S;
        Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
        float w = Mathf.Min(620f * s, Screen.width - 32f), h = (note == null ? 250f : 290f) * s;
        Rect box = new((Screen.width - w) * .5f, (Screen.height - h) * .5f, w, h);
        Panel(box);
        float x = box.x + 28f * s, width = box.width - 56f * s, y = box.y + 24f * s;
        Text(new Rect(x, y, width, 20f * s), purpose.ToUpperInvariant(), Caption);
        y += 26f * s;
        Text(new Rect(x, y, width, 46f * s), "Player " + playerNumber, Title, Amber);
        y += 48f * s;
        Text(new Rect(x, y, width, 48f * s), "Pass the device to Player " + playerNumber + ". Other players, please look away.", Body);
        y += Body.CalcHeight(new GUIContent("Pass the device to Player " + playerNumber + ". Other players, please look away."), width) + 8f * s;
        if (note != null) Text(new Rect(x, y, width, 40f * s), note, Secondary);
        Rect ready = new(box.center.x - 110f * s, box.yMax - 24f * s - ControlHeight, 220f * s, ControlHeight);
        return ButtonAt(ready, "Ready", Kind.Primary);
    }

    // ------------------------------------------------------------------ telescope
    /// <summary>Top-left plate: who is looking at what, and one short private line.</summary>
    internal static void TelescopePlate(string who, string line, string valueLabel = null, string value = null)
    {
        Ensure();
        float s = S, p = Pad;
        float w = Mathf.Min(340f * s, Screen.width * .42f), h = (valueLabel != null ? 104f : 76f) * s;
        Rect plateRect = new(p, p, w, h);
        Panel(plateRect);
        Text(new Rect(plateRect.x + 16f * s, plateRect.y + 13f * s, w - 32f * s, 18f * s), who.ToUpperInvariant(), Caption);
        Text(new Rect(plateRect.x + 16f * s, plateRect.y + 35f * s, w - 32f * s, 24f * s), line, Body);
        if (valueLabel != null)
        {
            Text(new Rect(plateRect.x + 16f * s, plateRect.y + 66f * s, w - 100f * s, 24f * s), valueLabel, BodyStrong);
            Text(new Rect(plateRect.xMax - 80f * s, plateRect.y + 56f * s, 64f * s, 40f * s), value, Number, Amber);
        }
    }

    /// <summary>Countdown at top centre, clear of the sight.</summary>
    internal static void TelescopeClock(float secondsLeft, float totalSeconds)
    {
        Ensure();
        float s = S;
        int secs = Mathf.CeilToInt(secondsLeft);
        Rect box = new(Screen.width * .5f - 70f * s, Pad, 140f * s, 58f * s);
        Fill(box, new Color(.06f, .09f, .11f, .9f));
        var clock = new GUIStyle(Number) { alignment = TextAnchor.MiddleCenter };
        Text(new Rect(box.x, box.y + 2f * s, box.width, 42f * s), "0:" + secs.ToString("00"), clock, secs <= 3 ? Oxide : Enamel);
        float frac = Mathf.Clamp01(secondsLeft / totalSeconds);
        Fill(new Rect(box.x + 12f * s, box.yMax - 10f * s, box.width - 24f * s, 3f * s), FrostUiTheme.Steel);
        Fill(new Rect(box.x + 12f * s, box.yMax - 10f * s, (box.width - 24f * s) * frac, 3f * s), secs <= 3 ? Oxide : Amber);
    }

    internal static Rect DialRect
    {
        get
        {
            float s = S, h = Mathf.Min(Screen.height * .58f, 520f * s), w = 46f * s;
            return new Rect(Screen.width - Pad - w - 12f * s, (Screen.height - h) * .5f, w, h);
        }
    }

    internal static void TelescopeInstruction(Rect dial)
    {
        Ensure();
        float s = S;
        Rect box = new(dial.x - 250f * s, dial.yMax + 34f * s, 236f * s, 28f * s);
        if (box.yMax > Screen.height - 4f) box.y = Screen.height - 4f - box.height;
        Fill(box, new Color(.06f, .09f, .11f, .88f));
        Text(new Rect(box.x + 10f * s, box.y + 5f * s, box.width - 16f * s, box.height), "Drag the wheel or scroll to focus", Secondary, Enamel);
    }

    private static Texture2D dialShade;

    /// <summary>The edge-on ridged focus wheel (same drawing for both modes).</summary>
    internal static void FocusDial(Rect dial, bool usable, float wheelAngle, float near, float far, float current)
    {
        if (Event.current.type != EventType.Repaint) return;
        Ensure();
        float s = S;
        Rect housing = new(dial.x - 9f * s, dial.y - 30f * s, dial.width + 18f * s, dial.height + 60f * s);
        Panel(housing);
        var cap = new GUIStyle(Caption) { alignment = TextAnchor.MiddleCenter };
        Text(new Rect(housing.x, housing.y + 7f * s, housing.width, 16f * s), "FAR", cap);
        Text(new Rect(housing.x, housing.yMax - 24f * s, housing.width, 16f * s), "NEAR", cap);
        if (dialShade == null)
            dialShade = ReviewStudyFlow.CreateMask(4, 128, (x, y) =>
                (byte)Mathf.RoundToInt(255f * Mathf.Sqrt(Mathf.Max(0f, Mathf.Sin(Mathf.PI * (y + .5f) / 128f)))));
        Fill(dial, new Color(.06f, .07f, .08f, 1f));
        ReviewStudyFlow.DrawTexture(dial, dialShade, new Color(.30f, .33f, .36f, 1f));
        const int ridges = 60;
        float radius = dial.height * .5f, cy = dial.center.y, arc = 2f * Mathf.PI / ridges;
        for (int k = 0; k < ridges; k++)
        {
            float theta = Mathf.Repeat(k * arc + wheelAngle + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
            float c = Mathf.Cos(theta);
            if (c <= .04f) continue;
            float y = cy - radius * Mathf.Sin(theta);
            float thick = Mathf.Max(1f, radius * arc * .42f * c);
            float lit = .35f + .65f * c;
            Color ridge = usable ? new Color(.78f * lit, .82f * lit, .85f * lit, 1f) : new Color(.5f * lit, .53f * lit, .56f * lit, 1f);
            Fill(new Rect(dial.x + 2f * s, y - thick * .5f, dial.width - 4f * s, thick), ridge);
            Fill(new Rect(dial.x + 2f * s, y + thick * .5f, dial.width - 4f * s, Mathf.Max(1f, thick * .35f)), new Color(0f, 0f, 0f, .45f * c));
        }
        Fill(new Rect(dial.x - 7f * s, cy - 1.5f * s, 6f * s, 3f * s), Amber);
        float frac = Mathf.InverseLerp(near, far, current);
        Fill(new Rect(dial.xMax + 3f * s, dial.y, 2f * s, dial.height), FrostUiTheme.Steel);
        Fill(new Rect(dial.xMax + 1f * s, dial.yMax - frac * dial.height - 2f * s, 6f * s, 4f * s), Enamel);
    }
}
