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

    /// <summary>Plays from the start menu and drives every mode (writes Logs/clsr-modes-verification.txt).</summary>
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

    /// <summary>Menu and alternative-mode screens in a small 960x600 Game view (Logs/clsr-modes-shots/*-small.png).</summary>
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

    // Keep direct-in-Editor play of the open scene (e.g. Cedar Valley) as the default afterwards.
    private static void Restore(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorSceneManager.playModeStartScene = null;
        EditorApplication.playModeStateChanged -= Restore;
    }
}
