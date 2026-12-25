#if UNITY_EDITOR
using System.IO;
using CLSR.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public sealed partial class ReviewStudyFlow
{
    private const string BalanceFlag = "CLSR.CedarV3.Preview";
    private const string PriorScene = BalanceFlag + ".StartScene";
    private static string BalancePath => Path.GetFullPath(Path.Combine(Application.dataPath,
        "../Tools/MapBalance/CedarFour/V3/preset.json"));

    [MenuItem("Tools/CLSR Modes/Play Cedar V3 Balance")]
    private static void PlayBalancePreview()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/CedarValley.unity");
        if (!scene || !File.Exists(BalancePath))
        {
            Debug.LogError("Cedar V3 requires the CedarValley scene and " + BalancePath);
            return;
        }
        var previous = EditorSceneManager.playModeStartScene;
        SessionState.SetString(PriorScene, previous ? AssetDatabase.GetAssetPath(previous) : "");
        SessionState.SetBool(BalanceFlag, true);
        EditorSceneManager.playModeStartScene = scene;
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void WatchPreviewExit()
    {
        EditorApplication.playModeStateChanged -= RestorePreviewStartScene;
        EditorApplication.playModeStateChanged += RestorePreviewStartScene;
    }

    // A batch smoke test uses the real scene, serializer and lookout, with no study record.
    // Call with -batchmode -nographics -executeMethod ReviewStudyFlow.CheckCedarBalancePreview.
    public static void CheckCedarBalancePreview()
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException("Use batch mode.");
        SessionState.SetBool(BalanceFlag + ".Check", true);
        PlayBalancePreview();
        if (!SessionState.GetBool(BalanceFlag, false)) EditorApplication.Exit(1);
    }

    private static void CheckLoadedBalance()
    {
        try
        {
            var sim = active.scenario.Simulation;
            var view = sim.View();
            if (!BalancePreview || session.Condition != 1 || session.Research != null || session.Log != null ||
                sim.Pool != 2 || sim.Scenario.TotalSurvivors != 21 || active.History != null)
                throw new System.InvalidOperationException("Unexpected preview state.");
            foreach (var node in view.Nodes)
            {
                var marker = active.Lookout.Site(node.Id);
                if (node.BranchEstimate.HasValue || !node.SiteCost.HasValue || !marker ||
                    marker.Capacity < sim.RemainingHere(node.Id))
                    throw new System.InvalidOperationException("Check lookout and public information for " + node.Id);
            }
            Debug.Log("PASS Cedar V3 preview loaded in Play Mode.");
            EditorApplication.Exit(0);
        }
        catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    private static void RestorePreviewStartScene(PlayModeStateChange change)
    {
        if (Application.isBatchMode && SessionState.GetBool(BalanceFlag + ".Check", false))
        {
            if (change == PlayModeStateChange.EnteredPlayMode) EditorApplication.delayCall += CheckLoadedBalance;
            if (change == PlayModeStateChange.EnteredEditMode) EditorApplication.Exit(1);
        }
        if (change != PlayModeStateChange.EnteredEditMode) return;
        string path = SessionState.GetString(PriorScene, "*");
        if (path == "*") return;
        SessionState.EraseString(PriorScene);
        SessionState.EraseBool(BalanceFlag);
        EditorSceneManager.playModeStartScene = path.Length == 0 ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
    }

    private void ConsumeBalancePreview()
    {
        if (session != null || !SessionState.GetBool(BalanceFlag, false)) return;
        SessionState.EraseBool(BalanceFlag);
        try
        {
            var balance = JsonUtility.FromJson<CedarBalance>(File.ReadAllText(BalancePath));
            if (gameObject.scene.name == GameModes.CedarScene && balance != null &&
                scenario != null && scenario.UseFourRoundRules(balance))
            {
                // No practice fixture, study data, AI support or recording in the preview.
                session = new Session {
                    Condition = 1, ScenarioIndex = 0, Order = new[] { GameModes.CedarScene },
                    Mode = GameMode.OneScene, Preview = true, StartedAt = Time.realtimeSinceStartupAsDouble
                };
                Debug.Log("Cedar V3 balance preview. Scored rounds only. No AI or recording.");
                return;
            }
            Debug.LogError("Cedar V3 could not load the preview. Stopping play.");
        }
        catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.ExitPlaymode();
    }
}
#endif
