using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// 文/A in the upper right corner of every screen, and the panel under it. There is one of it: whichever screen is up calls
/// <see cref="Guard"/> before anything of its own reads the event and <see cref="Draw"/> after everything else is drawn, so
/// it lies above dialogs, private covers and the guide, and takes the press before they do. While the panel is open it owns
/// every press and key. Choosing changes the words from the next pass on and nothing else: no clock, no step, no action.
/// </summary>
internal static class LanguagePicker
{
    private const string Letters = "文/A"; // the same in every language

    internal static bool Open { get; private set; }
    internal static Rect Rect { get; private set; }
    internal static Rect Panel { get; private set; }

    private static int row, pressed = -1;
    private static bool keys, buttonHeld, returning, aloneFocus;
    /// <summary>The press that closed the panel also owns its release.</summary>
    private static bool swallow;
    /// <summary>Focus as it was before the panel. It goes back only to the screen it came from.</summary>
    private static int focusBefore, screenBefore;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        Open = keys = buttonHeld = returning = aloneFocus = swallow = false;
        pressed = -1;
        Rect = Panel = default;
    }

    private static float RowHeight => Mathf.Max(44f, FrostUi.ControlHeight);
    private static Rect Row(int index) => new(Panel.x + 4f, Panel.y + 4f + index * RowHeight, Panel.width - 8f, RowHeight);

    private static int RowAt(Vector2 pointer)
    {
        for (int i = 0; i < Languages.All.Count; i++) if (Row(i).Contains(pointer)) return i;
        return -1;
    }

    /// <summary>The control or its open panel is under the pointer: the map there is not.</summary>
    internal static bool Covers(Vector2 pointer) => Open || Rect.Contains(pointer);

    /// <summary>Opens the panel from the keyboard, for a screen with its own order of stops.</summary>
    internal static void OpenByKeyboard() => Show(true);

    private static void Show(bool byKeyboard)
    {
        focusBefore = byKeyboard ? -1 : FrostUi.FocusIndex;
        screenBefore = FrostUi.FocusEpoch;
        FrostUi.HoldField(); // a browser's own text box would lie over the panel; its words and caret are kept
        Open = true;
        keys = byKeyboard;
        pressed = -1;
        row = 0;
        for (int i = 0; i < Languages.All.Count; i++) if (Languages.All[i] == Loc.Current) row = i;
    }

    private static void Close()
    {
        Open = false;
        returning = true;
    }

    private static void Choose(int index)
    {
        Language chosen = Languages.All[index];
        if (chosen.Available && chosen != Loc.Current)
        {
            FrostUi.HoldField(); // the other language may write in another kind of field
            LanguageSettings.Choose(chosen);
        }
        Close();
    }

    /// <summary>Before anything else on the screen reads the event. What belongs to the picker is used up here.</summary>
    internal static void Guard()
    {
        Event input = Event.current;
        if (swallow && input.isMouse)
        {
            if (input.type == EventType.MouseUp) swallow = false;
            input.Use();
            return;
        }
        if (!Open) { GuardButton(input); return; }
        if (input.isMouse || input.type == EventType.ScrollWheel)
        {
            int at = RowAt(input.mousePosition);
            if (input.type == EventType.MouseDown)
            {
                keys = false;
                pressed = input.button == 0 ? at : -1;
                if (!Panel.Contains(input.mousePosition)) { Close(); swallow = true; }
            }
            else if (input.type == EventType.MouseUp)
            {
                if (at >= 0 && at == pressed) Choose(at);
                pressed = -1;
            }
            input.Use();
            return;
        }
        if (input.type == EventType.KeyUp) { input.Use(); return; }
        if (input.type != EventType.KeyDown) return;
        int count = Languages.All.Count;
        switch (input.keyCode)
        {
            case KeyCode.Escape: keys = true; Close(); break;
            case KeyCode.DownArrow: row = (row + 1) % count; keys = true; break;
            case KeyCode.UpArrow: row = (row + count - 1) % count; keys = true; break;
            case KeyCode.Tab: row = (row + (input.shift ? count - 1 : 1)) % count; keys = true; break;
            case KeyCode.Return:
            case KeyCode.KeypadEnter:
            case KeyCode.Space: keys = true; Choose(row); break;
        }
        input.Use();
    }

    /// <summary>The button takes its own press, so nothing that shields the rest of a screen can shield it.</summary>
    private static void GuardButton(Event input)
    {
        if (input.type == EventType.MouseDown)
        {
            aloneFocus = false;
            if (input.button != 0 || GUIUtility.hotControl != 0 || !Rect.Contains(input.mousePosition)) return;
            buttonHeld = true;
            input.Use();
        }
        else if (buttonHeld && input.isMouse)
        {
            if (input.type == EventType.MouseUp)
            {
                buttonHeld = false;
                if (Rect.Contains(input.mousePosition)) Show(false);
            }
            input.Use();
        }
    }

    /// <summary>For a moment in which the rest of the screen takes no key at all: Tab finds the picker, Enter or Space opens it.</summary>
    internal static void GuardAlone()
    {
        Event input = Event.current;
        if (Open || input.type != EventType.KeyDown) return;
        if (input.keyCode == KeyCode.Tab) aloneFocus = !aloneFocus;
        else if (aloneFocus && (input.keyCode == KeyCode.Return || input.keyCode == KeyCode.KeypadEnter || input.keyCode == KeyCode.Space)) Show(true);
    }

    /// <summary>In the corner of the safe area, the same place on every screen. Call once the screen has begun.</summary>
    internal static void Place()
    {
        FrostUi.EnsureHud();
        float s = Mathf.Max(.8f, Mathf.Min(Screen.width / 1920f, Screen.height / 1080f));
        var letters = new GUIStyle(FrostUi.HudStrong) { font = FrostUi.WideFace(true), wordWrap = false };
        Vector2 size = FrostUi.Measure(Letters, letters) + new Vector2(24f, 14f) * s;
        Rect safe = Screen.safeArea; // measured from the bottom left
        float w = Mathf.Ceil(Mathf.Max(56f, size.x)), h = Mathf.Ceil(Mathf.Max(44f, size.y));
        Rect = new Rect(Mathf.Floor(safe.xMax - w - 14f), Mathf.Ceil(Screen.height - safe.yMax + 14f), w, h);
        float widest = 0f;
        foreach (Language language in Languages.All) widest = Mathf.Max(widest, FrostUi.Measure(language.SelfName, letters).x);
        float wide = Mathf.Ceil(Mathf.Max(168f, widest + 84f * s));
        Panel = new Rect(Rect.xMax - wide, Rect.yMax + 6f, wide, Languages.All.Count * RowHeight + 8f);
    }

    /// <summary>Last on the screen, just before <see cref="FrostUi.EndScreen"/>.</summary>
    /// <param name="focus">The screen's own order of stops has reached the picker.</param>
    /// <param name="alone">Nothing else on this screen takes keys now.</param>
    internal static void Draw(bool focus = false, bool alone = false)
    {
        Place();
        if (!alone) aloneFocus = false;
        FrostUi.Modal = FrostUi.Inert = false;
        int stop = FrostUi.ControlCount;
        if (FrostUi.KeyTarget(Rect, !alone, out bool focused)) Show(true);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = !Open && Rect.Contains(Event.current.mousePosition);
            FrostUi.Fill(Rect, Open ? FrostUi.SurfaceSelected : hover ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised);
            var letters = new GUIStyle(FrostUi.HudStrong) { font = FrostUi.WideFace(true), alignment = TextAnchor.MiddleCenter, wordWrap = false };
            FrostUi.Text(Rect, Letters, letters, Open ? FrostUi.Amber : FrostUi.Enamel);
            FrostUi.Border(Rect, Open ? FrostUi.Amber : FrostUi.Line);
            if (focused || focus && !Open || aloneFocus && !Open) FrostUi.FocusRing(Rect);
            if (Open) DrawPanel();
        }
        if (Open || !returning || Event.current.type != EventType.Repaint) return;
        // Keyboard: on to the button itself. Pointer: back to what had focus, unless another screen has opened meanwhile.
        returning = false;
        if (FrostUi.ReturnField()) return;
        if (keys && !focus && !alone) FrostUi.SetFocus(stop, true);
        else if (keys && alone) aloneFocus = true;
        else if (!keys && screenBefore == FrostUi.FocusEpoch) FrostUi.SetFocus(focusBefore, false);
    }

    private static void DrawPanel()
    {
        FrostUi.Fill(new Rect(Panel.x + 3f, Panel.y + 4f, Panel.width, Panel.height), new Color(0f, 0f, 0f, .28f));
        FrostUi.Fill(Panel, FrostUi.Surface);
        FrostUi.Border(Panel, FrostUi.Line);
        for (int i = 0; i < Languages.All.Count; i++)
        {
            Language language = Languages.All[i];
            Rect at = Row(i);
            bool active = language == Loc.Current, hover = at.Contains(Event.current.mousePosition);
            FrostUi.Fill(at, active ? FrostUi.SurfaceSelected : hover ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised);
            var letters = new GUIStyle(FrostUi.HudStrong)
                { font = FrostUi.FaceOf(language, true) ?? FrostUi.EnglishFace, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            FrostUi.Text(new Rect(at.x + 14f, at.y, at.width - 48f, at.height), language.SelfName, letters, active ? FrostUi.Amber : FrostUi.Enamel);
            if (active) FrostUi.Check(new Rect(at.xMax - 30f, at.center.y - 8f, 16f, 16f), FrostUi.Amber);
            if (keys && i == row) FrostUi.Border(at, FrostUi.Enamel, 2f);
        }
    }
}
