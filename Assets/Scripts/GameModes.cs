using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Game modes used by participant sessions and development tools.</summary>
public enum GameMode
{
    /// <summary>No menu selection (a gameplay scene was opened directly in the Editor). Behaves as Full Game.</summary>
    None,
    /// <summary>The standard game: setup, practice, then the four-round Cedar Valley run (the only scored map).</summary>
    FullGame,
    /// <summary>The same standard game (Cedar Valley is the only scored map in both standard modes).</summary>
    OneScene,
    /// <summary>Cedar Valley with the v16 rules: prepared three-day plans and one paid scouting decision.</summary>
    CedarV16,
}

/// <summary>
/// The selected mode for the current run. Set by the start menu, carried across scene loads,
/// and cleared when a run returns to the menu.
/// </summary>
public static class GameModes
{
    public const string MenuScene = "StartMenu";
    public const string CedarScene = "CedarValley";
    public const string BlackridgeScene = "BlackridgeStorm";

    // Cedar Valley is the only scored map. The Blackridge scene and art stay in the project but are
    // not part of any participant run, order randomization, transition or progress indicator.
    private static readonly string[] FullGameScenarios = { CedarScene };
    private static readonly string[] OneSceneScenarios = { CedarScene };

    public static GameMode Current { get; private set; } = GameMode.None;
    /// <summary>Increments every time a mode starts, so a stale screen can tell it belongs to an older run.</summary>
    public static int RunNumber { get; private set; }

    /// <summary>
    /// The researcher's own way in: Setup shows the condition, countdown and recording settings. Players who
    /// press Start Game never see them. A scene opened directly in the Editor counts as the researcher's way in.
    /// </summary>
    public static bool ResearcherSetup { get; private set; } = true;

    private static bool leavingForMenu;

    /// <summary>Called by the menu once it is showing.</summary>
    internal static void MenuShown() => leavingForMenu = false;

    public static bool IsStandard => Current != GameMode.CedarV16;

    /// <summary>Scored scenarios for the standard modes: Cedar Valley only.</summary>
    public static string[] StandardScenarios() =>
        (string[])(Current == GameMode.OneScene ? OneSceneScenarios : FullGameScenarios).Clone();

    public static string Code(GameMode mode) => mode switch
    {
        GameMode.FullGame => "full_game",
        GameMode.OneScene => "one_scene_game",
        GameMode.CedarV16 => "one_scene_game_alternative_v16",
        _ => "direct_scene_play",
    };

    public static string Title(GameMode mode) => mode switch
    {
        GameMode.OneScene => Loc.T("mode.1296", "One Scene Game"),
        GameMode.CedarV16 => Loc.T("alternate.648", "One Scene Game — Alternative Version"),
        _ => Loc.T("mode.1297", "Full Game"),
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetOnPlay()
    {
        Current = GameMode.None;
        ResearcherSetup = true;
        RunNumber = 0;
        leavingForMenu = false;
    }

    /// <summary>Starts exactly one mode: every mode begins in the existing Cedar Valley scene.</summary>
    public static void Start(GameMode mode, bool researcher = false)
    {
        Current = mode;
        ResearcherSetup = researcher;
        RunNumber++;
        SceneManager.LoadScene(CedarScene);
    }

    /// <summary>
    /// Three players on three devices. The room is full and its practice has begun; the condition, the recording and every
    /// rule of the run were decided by the service. There is no setup screen on this path.
    /// </summary>
    internal static void StartOnline(CLSR.Online.OnlineSession room)
    {
        Current = GameMode.FullGame;
        ResearcherSetup = false;
        RunNumber++;
        SceneManager.LoadScene(ReviewStudyFlow.OpenOnline(room));
    }

    /// <summary>Ends the run, clears every mode's static state and shows the start menu.</summary>
    public static void ReturnToMenu()
    {
        if (leavingForMenu) return; // repeated clicks while the menu loads
        leavingForMenu = true;
        ReturnToMenuStateOnly();
        // Specialised builds without the menu (the Cedar-only web performance build) go back to
        // Cedar setup, exactly as before the menu existed.
        if (Application.CanStreamedLevelBeLoaded(MenuScene)) SceneManager.LoadScene(MenuScene);
        else
        {
            leavingForMenu = false;
            SceneManager.LoadScene(CedarScene);
        }
    }

    /// <summary>Clears the mode and every static session (scenario order, day, pool, trial, cards, votes, timers, scores).</summary>
    public static void ReturnToMenuStateOnly()
    {
        Current = GameMode.None;
        ResearcherSetup = true;
        ReviewStudyFlow.ResetForMenu();
        CedarV16Flow.ResetForMenu();
    }
}
