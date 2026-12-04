using UnityEngine;

/// <summary>Participant start screen for the standard Cedar Valley game.</summary>
public sealed class StartMenuController : MonoBehaviour
{
    public const string ButtonLabel = "Start Game";
    public Rect ButtonRect { get; private set; }

    private bool launched;
    private bool focusPlaced;
    private Texture2D shade;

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

    public bool StartGame()
    {
        if (launched) return false;
        launched = true;
        GameModes.Start(GameMode.FullGame);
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

        float width = Mathf.Min(Screen.width - 48f, 320f * s);
        float height = Mathf.Max(48f, 60f * s);
        float titleY = (Screen.height - height - 112f * s) * .5f;
        ButtonRect = new Rect((Screen.width - width) * .5f, titleY + 112f * s, width, height);

        var title = new GUIStyle(FrostUi.Title) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        FrostUi.Text(new Rect(0, titleY, Screen.width, 44f * s), "Cascade Lab", title, FrostUi.Enamel);
        var sub = new GUIStyle(FrostUi.Caption) { alignment = TextAnchor.MiddleCenter };
        FrostUi.Text(new Rect(0, titleY + 46f * s, Screen.width, 20f * s), "SEARCH AND RESCUE", sub);
        FrostUi.Fill(new Rect(Screen.width * .5f - 50f * s, titleY + 74f * s, 100f * s, Mathf.Max(1f, s)), FrostUi.Amber);

        if (FrostUi.ButtonAt(ButtonRect, ButtonLabel, FrostUi.Kind.Primary, !launched)) StartGame();
        FrostUi.EndScreen();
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
