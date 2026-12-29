using CLSR.Simulation;
#if CLSR_PRICE_CANDIDATE && CLSR_FINAL_ROUND_CANDIDATE
#error A build plays one board. Keep only one of CLSR_PRICE_CANDIDATE and CLSR_FINAL_ROUND_CANDIDATE.
#endif

/// <summary>
/// Which board a new game plays. Always the release board, V5, on one device and online, except where a developer has asked
/// for another: Tools > CLSR Modes > Price Candidate or Final Round Candidate in the Editor (until the Editor closes), an
/// Editor check of the earlier V3 game, or a local fixture build made for a development board. The choice is one name, so
/// two boards can never be chosen at once. No player, researcher setting, page address or study condition can choose a
/// board, and a release build cannot choose a development board (ClsrWebBuild). A game keeps the board that it started with.
/// </summary>
public static class DevelopmentBoard
{
    /// <summary>The board chosen for this Editor session, or empty for the release board.</summary>
    public const string EditorKey = "CLSR.DevelopmentBoard";
    public const string PriceDefine = "CLSR_PRICE_CANDIDATE", FinalRoundDefine = "CLSR_FINAL_ROUND_CANDIDATE";

    public static string Ruleset
    {
        get
        {
#if CLSR_FINAL_ROUND_CANDIDATE
            return CedarBalance.FinalRound;
#elif CLSR_PRICE_CANDIDATE
            return CedarBalance.Candidate;
#elif UNITY_EDITOR
            string chosen = UnityEditor.SessionState.GetString(EditorKey, "");
            return CedarBalance.IsBoard(chosen) ? chosen : CedarBalance.Release;
#else
            return CedarBalance.Release;
#endif
        }
    }

    public static bool Active => Ruleset != CedarBalance.Release;

    /// <summary>The define of a fixture build for a board, or null when the board has none.</summary>
    public static string DefineFor(string board) =>
        board == CedarBalance.Candidate ? PriceDefine : board == CedarBalance.FinalRound ? FinalRoundDefine : null;
}
