using CLSR.Simulation;
using UnityEngine;

// The language control at the upper right of the start screen: a small button and the panel under it. While the panel is
// open it owns every press and key, so nothing underneath can start the game or open the setup.
public sealed partial class StartMenuController
{
    private const string LanguageLabel = "文/A"; // the same in every language
    /// <summary>The drawing order of the menu's controls: Start Game, researcher setup, language.</summary>
    private const int LanguageStop = 2;

    public Rect LanguageRect { get; private set; }
    public Rect LanguagePanel { get; private set; }
    public bool LanguageOpen { get; private set; }

    private int languageRow, languagePressed = -1;
    private bool languageKeys, languageReturn;
    /// <summary>The press that closed the panel also owns its release.</summary>
    private bool languageSwallow;

    private float LanguageRowHeight => Mathf.Max(44f, FrostUi.ControlHeight);
    private Rect LanguageRow(int index) => new(LanguagePanel.x + 4f, LanguagePanel.y + 4f + index * LanguageRowHeight, LanguagePanel.width - 8f, LanguageRowHeight);

    private int LanguageRowAt(Vector2 pointer)
    {
        for (int i = 0; i < Languages.All.Count; i++) if (LanguageRow(i).Contains(pointer)) return i;
        return -1;
    }

    private void OpenLanguages(bool byKeyboard)
    {
        LanguageOpen = true;
        languageKeys = byKeyboard;
        languagePressed = -1;
        languageRow = 0;
        for (int i = 0; i < Languages.All.Count; i++) if (Languages.All[i] == Loc.Current) languageRow = i;
    }

    private void CloseLanguages()
    {
        LanguageOpen = false;
        languageReturn = true;
    }

    private void ChooseLanguage(int index)
    {
        Language chosen = Languages.All[index];
        if (chosen.Available && chosen != Loc.Current) LanguageSettings.Choose(chosen);
        CloseLanguages();
    }

    /// <summary>Before anything else on the screen reads the event.</summary>
    private void GuardLanguageInput()
    {
        Event input = Event.current;
        if (languageSwallow && input.isMouse)
        {
            if (input.type == EventType.MouseUp) languageSwallow = false;
            input.Use();
            return;
        }
        if (!LanguageOpen) return;
        if (input.isMouse || input.type == EventType.ScrollWheel)
        {
            int row = LanguageRowAt(input.mousePosition);
            if (input.type == EventType.MouseDown)
            {
                languageKeys = false;
                languagePressed = input.button == 0 ? row : -1;
                if (!LanguagePanel.Contains(input.mousePosition)) { CloseLanguages(); languageSwallow = true; }
            }
            else if (input.type == EventType.MouseUp)
            {
                if (row >= 0 && row == languagePressed) ChooseLanguage(row);
                languagePressed = -1;
            }
            input.Use();
            return;
        }
        if (input.type != EventType.KeyDown) return;
        int count = Languages.All.Count;
        switch (input.keyCode)
        {
            case KeyCode.Escape: languageKeys = true; CloseLanguages(); break;
            case KeyCode.DownArrow: languageRow = (languageRow + 1) % count; languageKeys = true; break;
            case KeyCode.UpArrow: languageRow = (languageRow + count - 1) % count; languageKeys = true; break;
            case KeyCode.Tab: languageRow = (languageRow + (input.shift ? count - 1 : 1)) % count; languageKeys = true; break;
            case KeyCode.Return:
            case KeyCode.KeypadEnter:
            case KeyCode.Space: languageKeys = true; ChooseLanguage(languageRow); break;
        }
        input.Use();
    }

    /// <summary>In the corner of the safe area, with the inset of the researcher entry.</summary>
    private void DrawLanguageButton(float s)
    {
        Font face = FrostUi.WideFace(true);
        var letters = new GUIStyle(FrostUi.HudStrong) { font = face, wordWrap = false };
        Vector2 size = FrostUi.Measure(LanguageLabel, letters) + new Vector2(24f, 14f) * Mathf.Max(.8f, s);
        Rect safe = Screen.safeArea; // measured from the bottom left
        float w = Mathf.Ceil(Mathf.Max(56f, size.x)), h = Mathf.Ceil(Mathf.Max(44f, size.y));
        LanguageRect = new Rect(Mathf.Floor(safe.xMax - w - 14f), Mathf.Ceil(Screen.height - safe.yMax + 14f), w, h);
        if (FrostUi.FlatButton(LanguageRect, LanguageLabel, !launched, out _, selected: LanguageOpen, face: face)) OpenLanguages(FrostUi.ByKeyboard);
        FrostUi.Border(LanguageRect, LanguageOpen ? FrostUi.Amber : FrostUi.Line);
    }

    private void PlaceLanguagePanel(float s)
    {
        var letters = new GUIStyle(FrostUi.HudStrong) { font = FrostUi.WideFace(true), wordWrap = false };
        float widest = 0f;
        foreach (Language language in Languages.All) widest = Mathf.Max(widest, FrostUi.Measure(language.SelfName, letters).x);
        float w = Mathf.Ceil(Mathf.Max(168f, widest + 84f * Mathf.Max(.8f, s)));
        LanguagePanel = new Rect(LanguageRect.xMax - w, LanguageRect.yMax + 6f, w, Languages.All.Count * LanguageRowHeight + 8f);
    }

    private void DrawLanguagePanel()
    {
        if (Event.current.type != EventType.Repaint) return;
        FrostUi.Fill(new Rect(LanguagePanel.x + 3f, LanguagePanel.y + 4f, LanguagePanel.width, LanguagePanel.height), new Color(0f, 0f, 0f, .28f));
        FrostUi.Fill(LanguagePanel, FrostUi.Surface);
        FrostUi.Border(LanguagePanel, FrostUi.Line);
        for (int i = 0; i < Languages.All.Count; i++)
        {
            Language language = Languages.All[i];
            Rect row = LanguageRow(i);
            bool active = language == Loc.Current, hover = row.Contains(Event.current.mousePosition);
            FrostUi.Fill(row, active ? FrostUi.SurfaceSelected : hover ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised);
            var letters = new GUIStyle(FrostUi.HudStrong)
                { font = FrostUi.FaceOf(language, true) ?? FrostUi.EnglishFace, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            FrostUi.Text(new Rect(row.x + 14f, row.y, row.width - 48f, row.height), language.SelfName, letters, active ? FrostUi.Amber : FrostUi.Enamel);
            if (active) FrostUi.Check(new Rect(row.xMax - 30f, row.center.y - 8f, 16f, 16f), FrostUi.Amber);
            if (languageKeys && i == languageRow) FrostUi.Border(row, FrostUi.Enamel, 2f);
        }
    }

    /// <summary>Keyboard focus goes back to the button once the menu's own controls are counted again.</summary>
    private void ReturnLanguageFocus()
    {
        if (!languageReturn || LanguageOpen || Event.current.type != EventType.Repaint) return;
        languageReturn = false;
        FrostUi.SetFocus(LanguageStop, languageKeys);
    }
}
