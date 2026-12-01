using UnityEngine;

/// <summary>
/// The start scene: the game title and exactly three stacked buttons, drawn with the shared
/// <see cref="FrostUi"/> kit so the menu sets the typography and button states used after it.
/// Mouse: hover highlights, press shows the pressed plate, release launches. Keyboard: Up/Down or
/// Tab/Shift+Tab move the enamel focus ring, Enter or Space launches. One activation launches
/// exactly one mode; later input is ignored while the next scene loads.
/// </summary>
public sealed class StartMenuController : MonoBehaviour
{
    public static readonly string[] Labels =
    {
        "Full Game",
        "One Scene Game",
        "One Scene Game — Alternative Version",
    };

    public static readonly GameMode[] Modes = { GameMode.FullGame, GameMode.OneScene, GameMode.CedarV16 };

    private bool launched;
    private bool focusPlaced;
    private GUIStyle menuLabel;
    private Texture2D shade;

    /// <summary>Last laid-out button rectangles (GUI coordinates); used by the self-check.</summary>
    public Rect[] ButtonRects { get; } = new Rect[3];
    public int Focused => FrostUi.FocusIndex;
    public bool Launched => launched;
    /// <summary>The one font size all three labels share (fitted to the longest label).</summary>
    public int LabelFontSize => menuLabel?.fontSize ?? 0;

    private void Awake()
    {
        if (GameModes.Current != GameMode.None) GameModes.ReturnToMenuStateOnly();
        GameModes.MenuShown();
        FrostUi.ResetFocus();
        if (Camera.main == null)
        {
            var go = new GameObject("Menu Camera");
            var camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = FrostUiTheme.Coal;
            camera.cullingMask = 0;
            go.tag = "MainCamera";
        }
    }

    private void OnDestroy()
    {
        if (shade != null) Destroy(shade);
    }

    /// <summary>Launches a menu entry exactly once (mouse, keyboard and tests all come through here).</summary>
    public bool Activate(int index)
    {
        if (launched || index < 0 || index >= Modes.Length) return false;
        launched = true;
        FrostUi.SetFocus(index, false);
        GameModes.Start(Modes[index]);
        return true;
    }

    private void OnGUI()
    {
        FrostUi.BeginScreen();
        if (!focusPlaced)
        {
            FrostUi.SetFocus(0, true); // Enter works at once; the ring shows where it will go
            focusPlaced = true;
        }
        float s = FrostUi.S;
        Event input = Event.current;
        if (input.type == EventType.Repaint)
        {
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
            EnsureShade();
            Color previous = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, .55f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), shade);
            GUI.color = previous;
        }

        float width = Mathf.Min(Screen.width - 48f, 560f * s);
        float height = Mathf.Max(48f, 60f * s);
        float gap = Mathf.Max(12f, 16f * s);
        float top = Screen.height * .5f - (3f * height + 2f * gap) * .5f + 30f * s;
        for (int i = 0; i < 3; i++)
            ButtonRects[i] = new Rect((Screen.width - width) * .5f, top + i * (height + gap), width, height);
        FitLabels(width - 40f * s, s);

        // title (not a control)
        var title = new GUIStyle(FrostUi.Title) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        float titleY = ButtonRects[0].y - 112f * s;
        FrostUi.Text(new Rect(0, titleY, Screen.width, 44f * s), "Cascade Lab", title, FrostUi.Enamel);
        var sub = new GUIStyle(FrostUi.Caption) { alignment = TextAnchor.MiddleCenter };
        FrostUi.Text(new Rect(0, titleY + 46f * s, Screen.width, 20f * s), "SEARCH AND RESCUE", sub);
        FrostUi.Fill(new Rect(Screen.width * .5f - 50f * s, titleY + 74f * s, 100f * s, Mathf.Max(1f, s)), FrostUi.Amber);

        for (int i = 0; i < 3; i++)
            if (FrostUi.ButtonAt(ButtonRects[i], Labels[i], FrostUi.Kind.Secondary, !launched, menuLabel)) Activate(i);

        var hint = new GUIStyle(FrostUi.Secondary) { alignment = TextAnchor.MiddleCenter };
        FrostUi.Text(new Rect(0, ButtonRects[2].yMax + 26f * s, Screen.width, 20f * s),
            "Arrow keys or Tab to move · Enter to start", hint);
        FrostUi.EndScreen();
    }

    /// <summary>One shared size for all three labels, the largest at which the longest fits on one line.</summary>
    private void FitLabels(float available, float s)
    {
        int size = Mathf.Max(14, Mathf.RoundToInt(19f * s));
        menuLabel = new GUIStyle(FrostUi.ButtonLabel) { fontSize = size, wordWrap = false };
        string longest = Labels[2];
        while (size > 13 && menuLabel.CalcSize(new GUIContent(longest)).x > available)
            menuLabel.fontSize = --size;
        menuLabel.wordWrap = true; // last resort at extreme widths: wrap rather than clip
    }

    private void EnsureShade()
    {
        if (shade != null) return;
        shade = new Texture2D(1, 64, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < 64; y++)
        {
            float t = y / 63f;
            shade.SetPixel(0, y, Color32.Lerp(FrostUiTheme.Coal, new Color32(40, 58, 70, 255), t * t));
        }
        shade.Apply(false, true);
    }
}
