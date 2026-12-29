using System.IO;
using CLSR.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Editor entry points for checking the start screen and game modes.</summary>
public static class CLSRModeVerification
{
    private const string MenuScenePath = "Assets/Scenes/StartMenu.unity";

    [MenuItem("Tools/CLSR Modes/Run v16 Data Checks")]
    public static void RunDataChecks()
    {
        var asset = AssetDatabase.LoadAssetAtPath<RescueScenarioData>("Assets/Scenario Data/S3_CedarValley.asset");
        string report = CedarV16Checks.Report(CedarV16Checks.Run(ScenarioController.ToSpec(asset)));
        string path = Path.GetFullPath("Logs/clsr-v16-checks.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, report);
        Debug.Log("[v16 checks]\n" + report);
    }

    /// <summary>Plays from the start menu and drives every mode (writes Logs/CedarRefinement/08/TAG/modes).</summary>
    [MenuItem("Tools/CLSR Modes/Run Play Mode Verification")]
    public static void RunPlayModeVerification()
    {
        if (EditorApplication.isPlaying) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        RunDataChecks();
        SessionState.SetBool("CLSR.RunModeVerification", true);
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScenePath);
        EditorApplication.playModeStateChanged -= Restore;
        EditorApplication.playModeStateChanged += Restore;
        EditorApplication.EnterPlaymode();
    }

    /// <summary>Menu and alternative-mode screens in a small 960x600 Game view (Logs/CedarRefinement/08/TAG/modes/*-small.png).</summary>
    [MenuItem("Tools/CLSR Modes/Capture Screens At 960x600")]
    public static void CaptureSmallScreens()
    {
        if (EditorApplication.isPlaying) return;
        PlayModeWindow.SetCustomRenderingResolution(960, 600, "CLSR 960x600");
        SessionState.SetBool("CLSR.RunModeVerification.ScreensOnly", true);
        RunPlayModeVerification();
    }

    /// <summary>Screen tour at 960x600, 1280x720 and 1920x1080 into Logs/clsr-ui-before/.</summary>
    [MenuItem("Tools/CLSR Modes/Capture UI Tour (before)")]
    public static void CaptureTourBefore() => CaptureTour("before");

    /// <summary>Screen tour at 960x600, 1280x720 and 1920x1080 into Logs/clsr-ui-after/.</summary>
    [MenuItem("Tools/CLSR Modes/Capture UI Tour (after)")]
    public static void CaptureTourAfter() => CaptureTour("after");

    /// <summary>Real mouse and keyboard input on the live map interface at three sizes (Logs/CedarRefinement/08/TAG/map).</summary>
    [MenuItem("Tools/CLSR Modes/Run Map Interaction Check")]
    public static void RunInteractionCheck() => PlayDriver("CLSR.HudInteraction");

    /// <summary>Start screen states and the practice-to-Cedar hand-over at four window shapes (Logs/CedarRefinement/08/TAG/landscape).</summary>
    [MenuItem("Tools/CLSR Modes/Run Menu And Landscape Check")]
    public static void RunLandscapeCheck() => PlayDriver("CLSR.Landscape");

    /// <summary>The whole guided practice with scripted pointer and keys, three sizes and conditions (Logs/CedarRefinement/08/TAG/practice).</summary>
    [MenuItem("Tools/CLSR Modes/Run Guided Practice Check")]
    public static void RunPracticeCheck() => PlayDriver("CLSR.Practice");

    /// <summary>Recorded sessions in every condition with real clicks, plus the driver's own account of them (Logs/CedarRefinement/08/TAG/research).</summary>
    [MenuItem("Tools/CLSR Modes/Run Research Data Check")]
    public static void RunResearchCheck() => PlayDriver("CLSR.ResearchRun");

    /// <summary>Two quick sessions: the second save is blocked, retried while blocked, then retried again.</summary>
    [MenuItem("Tools/CLSR Modes/Run Research Save Retry Check")]
    public static void RunRetryCheck()
    {
        SessionState.SetBool("CLSR.ResearchRun.RetryOnly", true);
        PlayDriver("CLSR.ResearchRun");
    }

    /// <summary>The scored path of the release board from the start menu, with real clicks, in all three conditions (Logs/CedarRefinement/18/study-path).</summary>
    [MenuItem("Tools/CLSR Modes/Run Release Study Path Check")]
    public static void RunReleasePathCheck() => PlayDriver("CLSR.StudyPath", CedarBalance.Release);

    /// <summary>The same for the earlier V3 game (Logs/CedarRefinement/11/study-path). The Editor goes back to its own board afterwards.</summary>
    [MenuItem("Tools/CLSR Modes/Run V3 Study Path Check")]
    public static void RunStudyPathCheck() => PlayDriver("CLSR.StudyPath", CedarBalance.Ruleset);

    /// <summary>The web build's support route in Play Mode against a stand-in on this computer: every outcome and lifecycle case (Logs/Cedar13/hosted-support).</summary>
    [MenuItem("Tools/CLSR Modes/Run Hosted Support Check (offline)")]
    public static void RunHostedCheck() => PlayDriver("CLSR.HostedSupport", CedarBalance.Ruleset); // its plans and prices are those of V3

    /// <summary>Every participant screen at three sizes with the text drawn on it, and the single-heading checks (Logs/CedarRefinement/08/TAG/tour).</summary>
    [MenuItem("Tools/CLSR Modes/Run UI Cleanup Check")]
    public static void RunCleanupCheck() => PlayDriver("CLSR.UiCleanup");

    /// <summary>Where recorded sessions of this Editor go.</summary>
    [MenuItem("Tools/CLSR Modes/Open Research Data Folder")]
    public static void OpenResearchFolder()
    {
        Directory.CreateDirectory(ReviewStudyFlow.ResearchFolder);
        EditorUtility.RevealInFinder(ReviewStudyFlow.ResearchFolder);
    }

    private const string BoardBefore = "CLSR.CheckBoard.Before";

    /// <param name="board">The board whose prices the driver expects, for this one run. Null: the one that is chosen now.</param>
    private static void PlayDriver(string flag, string board = null)
    {
        if (EditorApplication.isPlaying) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (board != null)
        {
            if (SessionState.GetString(BoardBefore, "*") == "*") SessionState.SetString(BoardBefore, SessionState.GetString(DevelopmentBoard.EditorKey, ""));
            SessionState.SetString(DevelopmentBoard.EditorKey, board);
        }
        SessionState.SetBool(flag, true);
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScenePath);
        EditorApplication.playModeStateChanged -= Restore;
        EditorApplication.playModeStateChanged += Restore;
        EditorApplication.EnterPlaymode();
    }

    private static void CaptureTour(string tag)
    {
        if (EditorApplication.isPlaying) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        SessionState.SetString("CLSR.UiCapture.Tag", tag);
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScenePath);
        EditorApplication.playModeStateChanged -= Restore;
        EditorApplication.playModeStateChanged += Restore;
        EditorApplication.EnterPlaymode();
    }

    /// <summary>Plays the normal build entry (the start menu) without changing the open scene.</summary>
    [MenuItem("Tools/CLSR Modes/Play From Start Menu")]
    public static void PlayFromMenu()
    {
        if (EditorApplication.isPlaying) return;
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScenePath);
        EditorApplication.playModeStateChanged -= Restore;
        EditorApplication.playModeStateChanged += Restore;
        EditorApplication.EnterPlaymode();
    }

    // Entering Play Mode reloads scripts and drops the subscription above; pick it up again.
    [InitializeOnLoadMethod]
    private static void KeepRestoring()
    {
        EditorApplication.playModeStateChanged -= Restore;
        EditorApplication.playModeStateChanged += Restore;
    }

    // Keep direct-in-Editor play of the open scene (e.g. Cedar Valley) as the default afterwards.
    private static void Restore(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorSceneManager.playModeStartScene = null;
        string board = SessionState.GetString(BoardBefore, "*");
        if (board == "*") return;
        SessionState.EraseString(BoardBefore);
        SessionState.SetString(DevelopmentBoard.EditorKey, board);
    }
}
