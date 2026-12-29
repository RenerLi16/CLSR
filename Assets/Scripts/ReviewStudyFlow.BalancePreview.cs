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
    /// <summary>The designer's file of a board. The preview is the only part of the game that reads one.</summary>
    private static string PresetPath(string board) => Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/MapBalance/CedarFour",
        CedarBalance.IsV5(board) ? "V5Dev" : board == CedarBalance.Candidate ? "V4Dev" : "V3", "preset.json"));
    /// <summary>The designer's values under the board's own name. V5 has one file, which carries the candidate's name; the game's rules still check both tables.</summary>
    private static CedarBalance ReadPreset(string board)
    {
        var preset = JsonUtility.FromJson<CedarBalance>(File.ReadAllText(PresetPath(board)));
        if (board == CedarBalance.Release && preset?.rulesetId == CedarBalance.FinalRound) preset.rulesetId = board;
        return preset;
    }
    private const string BoardFlag = BalanceFlag + ".Board";
    private const string CandidateMenu = "Tools/CLSR Modes/Price Candidate/Use in this Editor session";
    private const string FinalRoundMenu = "Tools/CLSR Modes/Final Round Candidate/Use in this Editor session";

    [MenuItem("Tools/CLSR Modes/Play Cedar V3 Balance")]
    private static void PlayBalancePreview() => PlayBalancePreview(CedarBalance.Ruleset);

    /// <summary>Scored rounds only, on the release board, V5.</summary>
    [MenuItem("Tools/CLSR Modes/Play Cedar V5 Balance (release)")]
    private static void PlayReleasePreview() => PlayBalancePreview(CedarBalance.Release);

    /// <summary>Scored rounds only, on the price candidate, without practice, AI or any record.</summary>
    [MenuItem("Tools/CLSR Modes/Price Candidate/Play balance only")]
    private static void PlayCandidatePreview() => PlayBalancePreview(CedarBalance.Candidate);

    /// <summary>The same on the final-round candidate of Cedar 17.</summary>
    [MenuItem("Tools/CLSR Modes/Final Round Candidate/Play balance only")]
    private static void PlayFinalRoundPreview() => PlayBalancePreview(CedarBalance.FinalRound);

    /// <summary>Whole games in Play Mode use the candidate until this is switched off or the Editor closes. Untick to return to the release board.</summary>
    [MenuItem(CandidateMenu)]
    private static void ToggleCandidate() => Toggle(CedarBalance.Candidate);

    [MenuItem(CandidateMenu, true)]
    private static bool ToggleCandidateReady() => Ticked(CandidateMenu, CedarBalance.Candidate);

    /// <summary>The same for the final-round candidate. Choosing one development board leaves the other.</summary>
    [MenuItem(FinalRoundMenu)]
    private static void ToggleFinalRound() => Toggle(CedarBalance.FinalRound);

    [MenuItem(FinalRoundMenu, true)]
    private static bool ToggleFinalRoundReady() => Ticked(FinalRoundMenu, CedarBalance.FinalRound);

    private static void Toggle(string board)
    {
        if (DevelopmentBoard.Ruleset == board) SessionState.EraseString(DevelopmentBoard.EditorKey);
        else SessionState.SetString(DevelopmentBoard.EditorKey, board);
        Debug.Log("[development board] Play Mode now uses " + DevelopmentBoard.Ruleset + ".");
    }

    private static bool Ticked(string menu, string board)
    {
        Menu.SetChecked(menu, DevelopmentBoard.Ruleset == board);
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    private static void PlayBalancePreview(string board)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/CedarValley.unity");
        if (!scene || !File.Exists(PresetPath(board)))
        {
            Debug.LogError("The balance preview requires the CedarValley scene and " + PresetPath(board));
            return;
        }
        var previous = EditorSceneManager.playModeStartScene;
        SessionState.SetString(PriorScene, previous ? AssetDatabase.GetAssetPath(previous) : "");
        SessionState.SetBool(BalanceFlag, true);
        SessionState.SetString(BoardFlag, board);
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
    public static void CheckCedarBalancePreview() => CheckPreview(CedarBalance.Ruleset);
    // The same for the final-round candidate, and for the release board: ReviewStudyFlow.CheckReleasePreview.
    public static void CheckFinalRoundPreview() => CheckPreview(CedarBalance.FinalRound);

    public static void CheckReleasePreview() => CheckPreview(CedarBalance.Release);

    private static void CheckPreview(string board)
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException("Use batch mode.");
        SessionState.SetBool(BalanceFlag + ".Check", true);
        SessionState.SetString(BalanceFlag + ".Expected", board);
        PlayBalancePreview(board);
        if (!SessionState.GetBool(BalanceFlag, false)) EditorApplication.Exit(1);
    }

    private static void CheckLoadedBalance()
    {
        try
        {
            var sim = active.scenario.Simulation;
            var view = sim.View();
            string board = SessionState.GetString(BalanceFlag + ".Expected", CedarBalance.Ruleset);
            var preset = ReadPreset(board);
            if (sim.Scenario.RulesetId != board || session.Board != board)
                throw new System.InvalidOperationException("The preview loaded " + sim.Scenario.RulesetId + " instead of " + board + ".");
            for (int i = 0; i < preset.ids.Length; i++)
                if (view.Get(preset.ids[i]).SiteCost != preset.costs[i] || sim.RemainingHere(preset.ids[i]) != preset.survivors[i])
                    throw new System.InvalidOperationException("The loaded map differs from the preset at " + preset.ids[i] + ".");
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
            Debug.Log("PASS " + board + " preview loaded in Play Mode.");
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
        string board = SessionState.GetString(BoardFlag, CedarBalance.Ruleset);
        SessionState.EraseString(BoardFlag);
        try
        {
            CedarBalance balance = ReadPreset(board);
            if (gameObject.scene.name == GameModes.CedarScene && balance != null &&
                scenario != null && scenario.UseFourRoundRules(balance))
            {
                // No practice fixture, study data, AI support or recording in the preview.
                session = new Session {
                    Condition = 1, ScenarioIndex = 0, Order = new[] { GameModes.CedarScene },
                    Mode = GameMode.OneScene, Preview = true, Board = balance.rulesetId, StartedAt = Time.realtimeSinceStartupAsDouble
                };
                Debug.Log("Cedar balance preview on " + balance.rulesetId + ". Scored rounds only. No AI or recording.");
                return;
            }
            Debug.LogError("The balance preview could not load. Stopping play.");
        }
        catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.ExitPlaymode();
    }
}
#endif
