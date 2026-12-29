using CLSR.Simulation;
using UnityEngine;

/// <summary>Participant start screen for the standard Cedar Valley game.</summary>
public sealed partial class StartMenuController : MonoBehaviour
{
    public static string ButtonLabel => Loc.T("menu.start", "Start Game");
    public static string ResearcherLabel => Loc.T("menu.setup", "Researcher setup");
    public Rect ButtonRect { get; private set; }
    public Rect ResearcherRect { get; private set; }

    private bool launched;
    private bool focusPlaced;
    private Texture2D shade, roomShade;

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
        if (roomShade != null) Destroy(roomShade);
        CLSR.Online.RoomBrowser.CloseField();
    }

    /// <param name="researcher">Open the researcher's setup instead of the participant's start page.</param>
    public bool StartGame(bool researcher = false)
    {
        if (launched) return false;
        launched = true;
        GameModes.Start(GameMode.FullGame, researcher);
        return true;
    }

    private void OnGUI()
    {
#if UNITY_EDITOR
        GameViewInput.Run(DrawMenu);
#else
        DrawMenu();
#endif
    }

    private void DrawMenu()
    {
        LanguagePicker.Guard();
        GuardRoomInput();
        FrostUi.EnsureHud();
        FrostUi.BeginScreen();
        if (!focusPlaced)
        {
            FrostUi.SetFocus(0, false); // Enter works at once; the focus ring appears with keyboard use
            focusPlaced = true;
        }
        float w = Screen.width, h = Screen.height;
        // 1 at 1920x1080; the smaller side decides, with a floor that keeps 960x600 readable
        float s = Mathf.Max(.5f, Mathf.Min(w / 1920f, h / 1080f));
        if (Event.current.type == EventType.Repaint) DrawBackground(w, h);
        EnsureStyles(s);

        // ---- centred column measured from the real glyphs
        float maxWidth = w - 48f;
        var name = new GUIContent(GameTitle);
        Vector2 titleSize = title.CalcSize(name);
        if (titleSize.x > maxWidth)
        {
            title.fontSize = Mathf.FloorToInt(title.fontSize * maxWidth / titleSize.x);
            titleSize = title.CalcSize(name);
        }
        float tracking = Mathf.Round(5f * s);
        float subHeight = subtitleHeight; // the tallest of all languages, so the name above it never moves
        float titleGap = 6f * s, buttonGap = 74f * s;
        float buttonWidth = Mathf.Min(maxWidth, Mathf.Max(220f, 320f * s)), buttonHeight = Mathf.Max(48f, 72f * s);
        float total = titleSize.y + titleGap + subHeight + buttonGap + buttonHeight;
        float y = Mathf.Round(RoomsOpen ? Mathf.Min((h - total) * .46f, h * .045f) : (h - total) * .46f);
        TitleRect = new Rect((w - titleSize.x) * .5f, y, titleSize.x, titleSize.y);
        Lettering(TitleRect, GameTitle, title, 0f, s);
        float subWidth = TrackedWidth(Subtitle, subtitle, tracking);
        SubtitleRect = new Rect((w - subWidth) * .5f, TitleRect.yMax + titleGap, subWidth, subHeight);
        Lettering(SubtitleRect, Subtitle, subtitle, tracking, s);

        ButtonRect = new Rect(Mathf.Round((w - buttonWidth) * .5f), Mathf.Round(SubtitleRect.yMax + buttonGap), buttonWidth, buttonHeight);
        if (RoomsOpen)
        {
            DrawRooms(SubtitleRect.yMax + 14f * s);
            LanguagePicker.Draw();
            FrostUi.EndScreen();
            return;
        }
        if (FrostUi.SolidButton(ButtonRect, ButtonLabel, button, !launched)) PressStart();
        // for the person running the session: quiet, apart from the players' one button, and after it in keyboard order
        Vector2 link = FrostUi.Measure(ResearcherLabel, FrostUi.HudSmall) + new Vector2(24f, 14f) * Mathf.Max(.8f, s);
        ResearcherRect = new Rect(w - link.x - 14f, h - link.y - 14f, link.x, link.y);
        if (FrostUi.FlatButton(ResearcherRect, ResearcherLabel, !launched, out _)) StartGame(true);
        LanguagePicker.Draw();
        FrostUi.EndScreen();
    }

    // ------------------------------------------------------------------ pieces
    private static string GameTitle => Loc.T("menu.title", "Cascade Lab");
    private static string Subtitle => Loc.T("menu.subtitle", "SEARCH AND RESCUE");
    /// <summary>Measured lettering bounds (pixels, y down), for layout checks.</summary>
    public Rect TitleRect { get; private set; }
    public Rect SubtitleRect { get; private set; }

    private GUIStyle title, subtitle, button;
    private float stylesFor = -1f, subtitleHeight;
    private int stylesLanguage = -1;
    private Texture2D still;
    private bool stillLoaded;

    private void EnsureStyles(float s)
    {
        if (title != null && Mathf.Approximately(stylesFor, s) && stylesLanguage == Loc.Revision) return;
        stylesFor = s;
        stylesLanguage = Loc.Revision;
        GUIStyle Make(Font font, float size) => new GUIStyle(GUIStyle.none)
        {
            font = font, fontSize = Mathf.RoundToInt(size), alignment = TextAnchor.MiddleCenter, wordWrap = false,
            clipping = TextClipping.Overflow, normal = { textColor = FrostUi.Enamel },
        };
        title = Make(FrostUi.NameFace, 104f * s); // a name, not a word: the same letters, size and place in every language
        subtitle = Make(FrostUi.SansStrongFont, Mathf.Max(17f, 33f * s));
        subtitleHeight = 0f;
        foreach (Language language in Languages.All)
            subtitleHeight = Mathf.Max(subtitleHeight, new GUIStyle(subtitle) { font = FrostUi.FaceOf(language, true) ?? FrostUi.EnglishFace }.CalcSize(new GUIContent("H")).y);
        button = Make(FrostUi.SansStrongFont, Mathf.Max(18f, 28f * s));
    }

    // The valley still covers the window and crops to its shape, never stretching. A soft dark
    // band behind the lettering keeps contrast without a panel.
    private void DrawBackground(float w, float h)
    {
        FrostUi.Fill(new Rect(0, 0, w, h), FrostUiTheme.Coal);
        if (!stillLoaded) { still = Resources.Load<Texture2D>("CLSRMenu/CedarValleyTitle"); stillLoaded = true; }
        if (still != null)
        {
            float image = still.width / (float)still.height, window = w / h;
            Rect uv = window >= image
                ? new Rect(0f, (1f - image / window) * .42f, 1f, image / window) // wider: keep the horizon, trim sky and ice
                : new Rect((1f - window / image) * .5f, 0f, window / image, 1f);
            GUI.DrawTextureWithTexCoords(new Rect(0, 0, w, h), still, uv, false);
        }
        Texture2D tone = RoomsOpen ? roomShade ??= Shade(.22f, .42f, .60f, .42f) : shade ??= Shade(.08f, .37f, .42f, .27f);
        Color previous = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, still != null ? 1f : .55f);
        GUI.DrawTexture(new Rect(0, 0, w, h), tone);
        GUI.color = previous;
    }

    private static float TrackedWidth(string text, GUIStyle style, float tracking)
    {
        float width = 0f;
        foreach (char c in text) width += Advance(c, style) + tracking;
        return width - tracking;
    }

    // IMGUI has no letter spacing; advances come from pairs so the style's own side bearings hold.
    private static float Advance(char c, GUIStyle style) =>
        style.CalcSize(new GUIContent("H" + c + "H")).x - style.CalcSize(new GUIContent("HH")).x;

    private static void Lettering(Rect rect, string text, GUIStyle style, float tracking, float s)
    {
        if (Event.current.type != EventType.Repaint) return;
        void Draw(Vector2 offset, Color color)
        {
            Rect at = rect;
            at.position += offset;
            if (tracking <= 0f) { FrostUi.Text(at, text, style, color); return; }
            float x = at.x;
            foreach (char c in text)
            {
                float advance = Advance(c, style);
                FrostUi.Text(new Rect(x, at.y, advance, at.height), c.ToString(), style, color);
                x += advance + tracking;
            }
        }
        float d = Mathf.Max(1f, 2f * s);
        Draw(new Vector2(0f, d), new Color(.05f, .08f, .11f, .55f));
        Draw(Vector2.zero, FrostUi.Enamel);
    }

    /// <summary>
    /// One tone across the whole screen: <paramref name="least"/> everywhere, up to <paramref name="more"/> on top of it around
    /// the height <paramref name="at"/> (0 is the top), fading over <paramref name="spread"/>. The rooms have more small text and
    /// further down than the start page, so theirs is deeper and wider. It has no edge anywhere.
    /// </summary>
    private static Texture2D Shade(float least, float more, float at, float spread)
    {
        const int n = 128;
        var shade = new Texture2D(1, n, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < n; y++)
        {
            float t = 1f - y / (n - 1f); // 0 at the top of the screen
            float band = Mathf.Exp(-Mathf.Pow((t - at) / spread, 2f));
            float edge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.72f, 1f, t)) * .16f;
            shade.SetPixel(0, y, new Color(.035f, .070f, .115f, Mathf.Clamp01(least + more * band + edge)));
        }
        shade.Apply(false, true);
        return shade;
    }
}
