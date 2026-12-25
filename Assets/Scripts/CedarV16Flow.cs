using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// "One Scene Game — Alternative Version": Cedar Valley with the v16 rules. Three players make
/// one decision before the first dispatch: a prepared three-day plan card and whether to pay one
/// logistics point to verify Cliff Pass. The decision resolves once, then the fixed schedule plays
/// out over three days. Attached by ReviewStudyFlow.Attach instead of the standard review flow, so
/// the standard Lite dispatch board never exists in this mode and cannot take input, draw or deploy.
/// The scene's rules are replaced in memory by the v16 field (pool 6, cap 5, 2 expeditions,
/// no day-1 report); reloading the scene restores the authored Cedar rules for the standard modes.
/// </summary>
public sealed partial class CedarV16Flow : MonoBehaviour
{
    private enum Step
    {
        Setup, Brief, Handoff, Sighting, Observation, Vote, Tentative, Support, Discuss,
        Captain, Confirm, Schedule, Day, Final, Complete
    }

    /// <summary>Verification hook: fixes the next run's trial, letters, condition and timers.</summary>
    public sealed class RunRequest
    {
        public CedarV16Trial? Trial;
        public int? Seed;
        public bool? Shuffle;
        public int? Condition;
        public bool? SkipTimers;
    }

    private static string[] Conditions => new[] { Loc.T("condition.413", "Random"), Loc.T("condition.414", "No AI"), Loc.T("condition.415", "Direct Recommendation"), Loc.T("condition.416", "Constructive Dissent") };
    private static string[] TrialChoices => new[] { Loc.T("condition.413", "Random"), Loc.T("setupOld.843", "Three-plan trial"), Loc.T("setupOld.844", "Two-plan trial") };
    private const int CaptainSlot = 2; // Player 3 confirms the final decision (reference: the third player is captain)

    private static CedarV16Flow active;
    public static RunRequest Pending;

    public static bool IsActive => active != null;
    public static CedarV16Flow Active => active;

    public static bool TryGetMapRect(out Rect rect)
    {
        if (active != null && active.MapVisible)
        {
            rect = active.MapRect;
            return true;
        }
        rect = default;
        return false;
    }

    /// <summary>Clears every v16 run value when a run returns to the start menu.</summary>
    public static void ResetForMenu()
    {
        Pending = null;
        if (active != null) active.ClearRun();
    }

    // ----- scene
    private RescueGameController game;
    private ScenarioController scenario;
    private GraphCameraFraming mapCamera;
    private ScenarioSpec authored;

    // ----- run
    private Step step = Step.Setup;
    private int setupCondition, setupTrial;
    private bool setupShuffle = true, setupSkipTimers, setupWriteLog;
    private int condition;
    private string conditionSource = "", trialSource = "";
    private CedarV16Trial trial;
    private CedarV16Deck deck;
    private bool skipTimers, writeLog;
    private ResearchLog log;
    private double startedAt;
    private string logPath;
    private int runNumber;

    private int? budgetAnswer1, budgetAnswer2;
    private bool budgetChecked;

    private int player, round;
    private readonly CedarV16Vote[] votes1 = new CedarV16Vote[3];
    private readonly CedarV16Vote[] votes2 = new CedarV16Vote[3];
    private CedarV16Vote draft;
    private bool observationDone;
    private CedarV16Tally tally1, tally2;
    private string supportTitle, supportText;
    private List<string> supportFlags = new List<string>();

    private bool captainScout;
    private int captainLetter = -1;
    private bool committed;
    private bool finalScout;
    private int finalLetter = -1;
    private Leg[][] schedule;
    private string scheduleSource = "";
    private bool scoutCharged, verifiedOccupied;
    private ScenarioSpec field;
    private CedarV16Replay reference;
    private int daysRun;
    private readonly List<DayOutcome> outcomes = new List<DayOutcome>();
    private readonly List<int> poolBefore = new List<int>();
    private int finalRescued = -1;

    private float phaseEnds;
    private int lastAdvanceFrame = -1;
    private int inspectLetter = -1;
    private Vector2 scroll;
    private string error;

    public string StepName => step.ToString();
    public CedarV16Trial Trial => trial;
    public CedarV16Deck Deck => deck;
    public int Condition => condition;
    public int Player => player;
    public int Round => round;
    public bool Committed => committed;
    public int DaysRun => daysRun;
    public int FinalRescued => finalRescued;
    public string SupportText => supportText;
    public Leg[][] ExecutedSchedule => schedule;
    public bool ScoutCharged => scoutCharged;
    public CedarV16Tally Tally1 => tally1;
    public CedarV16Tally Tally2 => tally2;
    public int ReferenceTotal => reference?.Total ?? -1;
    public int PoolNow => scenario != null && scenario.Simulation != null ? scenario.Simulation.Pool : -1;
    public int StartingPool => field?.TotalPoints ?? -1;
    public string LogPath => logPath;
    public ResearchLog Log => log;

    private void Awake()
    {
        FrostUi.ResetFocus();
        game = GetComponent<RescueGameController>();
        scenario = GetComponent<ScenarioController>();
        DesignerView.TruthVisible = false;
        runNumber = GameModes.RunNumber;
        ReadCommandLine();
    }

    private void OnEnable()
    {
        active = this;
        GraphCameraFraming.AllowWheelZoomAt = pointer => active == this && MapVisible && MapRect.Contains(pointer) &&
                                                      !OverMapControls(pointer);
        BranchSign.ContentOverride = SignText;
    }

    private void OnDisable()
    {
        AbortSighting();
        if (active != this) return;
        active = null;
        GraphCameraFraming.AllowWheelZoomAt = null;
        BranchSign.ContentOverride = null;
    }

    private void OnDestroy()
    {
        DestroyTextures();
    }

    /// <summary>Map signs carry this mode's public briefing (never the standard reports or any total).</summary>
    private string SignText(string branch, bool expanded)
    {
        string body;
        switch (branch)
        {
            case "North Ridge": body = Loc.T("setupOld.845", "Camp briefing: about 3–5 people\nSupply camp at N3: +5 points the next day"); break;
            case "West Woods": body = Loc.T("setupOld.846", "Camp briefing: about 4–6 people"); break;
            case "River Road": body = Loc.T("setupOld.848", "Camp briefing: about 5–7 people\nOne riverbank section unconfirmed"); break;
            case "Cliff Pass":
                body = deck == null ? Loc.T("setupOld.849", "Doubtful area: scouting can verify it") :
                    trial == CedarV16Trial.NeedProbe ? Loc.T("setupOld.850", "Old record: faint echo near the C3 upper tents\nScouting can verify it (1 point)") :
                    Loc.T("setupOld.851", "Aerial photo: no clear figures\nScouting can verify it (1 point)");
                break;
            default: body = ""; break;
        }
        if (!expanded)
        {
            int cut = body.IndexOf('\n');
            if (cut > 0) body = body.Substring(0, cut);
        }
        return "<b>" + Loc.Branch(branch).ToUpperInvariant() + "</b>\n<color=#C8C8C8>" + body + "</color>";
    }

    private void ReadCommandLine()
    {
        string[] args;
        try { args = Environment.GetCommandLineArgs(); }
        catch (NotSupportedException) { return; }
        for (int i = 0; i + 1 < args.Length; i++)
        {
            string key = args[i], value = args[i + 1];
            if (key == "-clsrV16Trial" && CedarV16.TryParse(value, out CedarV16Trial parsed))
                (Pending ??= new RunRequest()).Trial = parsed;
            else if (key == "-clsrV16Seed" && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed))
                (Pending ??= new RunRequest()).Seed = seed;
            else if (key == "-clsrV16Letters")
                (Pending ??= new RunRequest()).Shuffle = !string.Equals(value, "fixed", StringComparison.OrdinalIgnoreCase);
        }
    }

    private bool leaving;

    private void ClearRun()
    {
        leaving = true;
        AbortSighting();
        step = Step.Setup;
        deck = null;
        log = null;
        schedule = null;
        reference = null;
        field = null;
        committed = scoutCharged = verifiedOccupied = false;
        Array.Clear(votes1, 0, 3);
        Array.Clear(votes2, 0, 3);
        draft = null;
        tally1 = tally2 = null;
        supportText = supportTitle = null;
        outcomes.Clear();
        poolBefore.Clear();
        daysRun = 0;
        finalRescued = -1;
    }

    // =================================================================== run start

    /// <summary>Starts one v16 trial with the setup choices (or a verification request).</summary>
    public void BeginTrial()
    {
        if (step != Step.Setup) return;
        authored ??= scenario.Spec;
        RunRequest request = Pending;
        Pending = null;

        int chosenCondition = request?.Condition ?? setupCondition;
        condition = chosenCondition == 0 ? UnityEngine.Random.Range(1, 4) : chosenCondition;
        conditionSource = request?.Condition != null ? "verification_request" : chosenCondition == 0 ? "random" : "reviewer_selected";

        if (request?.Trial != null) { trial = request.Trial.Value; trialSource = "verification_request"; }
        else if (setupTrial == 0) { trial = UnityEngine.Random.Range(0, 2) == 0 ? CedarV16Trial.NeedProbe : CedarV16Trial.NoNeedProbe; trialSource = "random"; }
        else { trial = setupTrial == 1 ? CedarV16Trial.NeedProbe : CedarV16Trial.NoNeedProbe; trialSource = "reviewer_selected"; }

        int seed = request?.Seed ?? UnityEngine.Random.Range(1, int.MaxValue);
        bool shuffle = request?.Shuffle ?? setupShuffle;
        deck = CedarV16Deck.Create(trial, seed, shuffle);
        skipTimers = request?.SkipTimers ?? setupSkipTimers;
        writeLog = ReviewStudyFlowLogAvailable && setupWriteLog;

        // the v16 field: authored Cedar nodes, pool 6, no day-1 report
        field = CedarV16.Derive(authored, CedarV16.StartPool);
        scenario.UseDerivedRules(field);
        game.RestartGame();

        startedAt = Time.realtimeSinceStartupAsDouble;
        log = new ResearchLog("clsr-v16-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
                              Guid.NewGuid().ToString("N").Substring(0, 6));
        logPath = null;
        LogEvent("session_start", "game_mode", GameModes.Code(GameMode.CedarV16), "rules_version", CedarV16.Version,
            "condition", StudyProtocol.ConditionCode(condition), "condition_source", conditionSource,
            "trial", CedarV16.Code(trial), "trial_source", trialSource, "letter_seed", seed, "letters_shuffled", shuffle,
            "cards", deck.Describe(), "start_pool", CedarV16.StartPool, "scout_cost", CedarV16.ScoutCost,
            "daily_cap", CedarV16.DailyCap, "max_expeditions", CedarV16.MaxExpeditions,
            "prior_percent", CedarV16.PriorPercent(trial), "timers_skipped", skipTimers,
            "support_source", condition == 1 ? "neutral_recap" : "offline_template",
            "build", Application.version, "platform", Application.platform.ToString());
        Go(Step.Brief);
    }

    private static bool ReviewStudyFlowLogAvailable =>
        Application.isEditor || (Debug.isDebugBuild && Application.platform != RuntimePlatform.WebGLPlayer);

    // =================================================================== actions (UI and self-test)

    public bool AnswerBudget(int first, int second)
    {
        if (step != Step.Brief) return false;
        budgetAnswer1 = first;
        budgetAnswer2 = second;
        budgetChecked = true;
        LogEvent("budget_check", "answer_no_scouting", first, "correct_no_scouting", first == CedarV16.BudgetWithoutScouting,
            "answer_with_scouting", second, "correct_with_scouting", second == CedarV16.BudgetWithScouting);
        return true;
    }

    public bool FinishBrief()
    {
        if (step != Step.Brief || !budgetChecked) return false;
        round = 1;
        player = 0;
        StartTurn();
        return true;
    }

    private void StartTurn()
    {
        draft = new CedarV16Vote();
        observationDone = false;
        inspectLetter = -1;
        error = null;
        GetMapCamera()?.ResetView();
        Go(Step.Handoff);
    }

    /// <summary>The device is with the next player: round 1 starts with their telescope look.</summary>
    public bool TakeDevice()
    {
        if (step != Step.Handoff) return false;
        if (round == 1) BeginSighting();
        else Go(Step.Vote);
        return true;
    }

    public bool FinishObservation()
    {
        if (step != Step.Observation) return false;
        observationDone = true;
        Go(Step.Vote);
        return true;
    }

    public bool SetDraft(int letter, bool? scout, int confidence)
    {
        if (step != Step.Vote || draft == null) return false;
        if (letter >= 0 && letter < deck.Count) draft.Letter = letter;
        if (scout.HasValue) draft.Scout = scout;
        draft.Confidence = Mathf.Clamp(confidence, 0, 100);
        return true;
    }

    public bool SubmitVote()
    {
        if (step != Step.Vote || draft == null || !draft.Complete) return false;
        CedarV16Vote[] target = round == 1 ? votes1 : votes2;
        if (target[player] != null) return false;
        target[player] = draft.Clone();
        LogEvent("vote", "round", round, "player_slot", player + 1, "plan_letter", CedarV16Deck.LetterName(draft.Letter),
            "plan_id", deck.Card(draft.Letter).Id, "plan_tag", deck.Card(draft.Letter).Tag, "scout", draft.Scout.Value,
            "confidence", draft.Confidence);
        draft = null;
        inspectLetter = -1;
        if (player < 2)
        {
            player++;
            StartTurn();
            return true;
        }
        if (round == 1)
        {
            tally1 = CedarV16.Aggregate(votes1, deck.Count);
            LogEvent("tentative_decision", "plan_letter", CedarV16Deck.LetterName(tally1.Letter),
                "plan_id", deck.Card(tally1.Letter).Id, "plan_tag", deck.Card(tally1.Letter).Tag, "scout", tally1.Scout,
                "scout_yes", tally1.ScoutYes, "scout_no", tally1.ScoutNo, "plan_counts", Counts(tally1),
                "plan_tie_broken", tally1.CardTieBroken, "scout_tie_broken", tally1.ScoutTieBroken);
            Timed(Step.Tentative, StudyProtocol.InitialDiscussionSeconds);
        }
        else
        {
            tally2 = CedarV16.Aggregate(votes2, deck.Count);
            captainScout = tally2.Scout;
            captainLetter = tally2.Letter;
            LogEvent("second_round_result", "plan_letter", CedarV16Deck.LetterName(tally2.Letter),
                "plan_id", deck.Card(tally2.Letter).Id, "scout", tally2.Scout, "scout_yes", tally2.ScoutYes,
                "scout_no", tally2.ScoutNo, "plan_counts", Counts(tally2),
                "plan_tie_broken", tally2.CardTieBroken, "scout_tie_broken", tally2.ScoutTieBroken);
            Go(Step.Captain);
        }
        return true;
    }

    private string Counts(CedarV16Tally tally)
    {
        var parts = new List<string>();
        for (int i = 0; i < tally.LetterCounts.Length; i++) parts.Add(CedarV16Deck.LetterName(i) + ":" + tally.LetterCounts[i]);
        return string.Join(",", parts);
    }

    public bool ShowSupport()
    {
        if (step != Step.Tentative || SecondsLeft > 0) return false;
        string letter = CedarV16Deck.LetterName(tally1.Letter);
        CedarV16Card card = deck.Card(tally1.Letter);
        supportTitle = CedarV16Messages.Title(condition);
        supportText = CedarV16Messages.Text(condition, trial, tally1.Scout, letter, card.Tag);
        // The wording checks read the English source; the shown text comes from the same catalog entry.
        supportFlags = CedarV16Messages.Validate(condition,
            CedarV16Messages.Build(condition, trial, tally1.Scout, letter, card.Tag), letter, tally1.Scout);
        LogEvent("support_shown", "condition", StudyProtocol.ConditionCode(condition), "label", supportTitle,
            "message", supportText, "length", supportText.Length, "flags", string.Join(",", supportFlags),
            "tentative_plan_id", card.Id, "tentative_plan_tag", card.Tag, "tentative_scout", tally1.Scout,
            "counts_as_ai_message", condition != 1, "reading_seconds", skipTimers ? 0 : StudyProtocol.InterventionReadingSeconds);
        if (supportFlags.Count > 0) Debug.LogWarning("v16 support message flags: " + string.Join(",", supportFlags));
        Timed(Step.Support, StudyProtocol.InterventionReadingSeconds);
        return true;
    }

    public bool FinishSupport()
    {
        if (step != Step.Support || SecondsLeft > 0) return false;
        LogEvent("support_closed");
        Timed(Step.Discuss, StudyProtocol.FurtherDiscussionSeconds);
        return true;
    }

    public bool StartSecondVotes()
    {
        if (step != Step.Discuss || SecondsLeft > 0) return false;
        round = 2;
        player = 0;
        StartTurn();
        return true;
    }

    public bool SetCaptain(bool scout, int letter)
    {
        if (step != Step.Captain) return false;
        captainScout = scout;
        if (letter >= 0 && letter < deck.Count) captainLetter = letter;
        return true;
    }

    public bool ReviewConsequences()
    {
        if (step != Step.Captain || captainLetter < 0) return false;
        Go(Step.Confirm);
        return true;
    }

    public bool BackToCaptain()
    {
        if (step != Step.Confirm || committed) return false;
        Go(Step.Captain);
        return true;
    }

    /// <summary>Resolves the final decision exactly once: charges scouting if chosen and fixes the schedule.</summary>
    public bool Commit()
    {
        if (step != Step.Confirm || committed) return false;
        committed = true;
        finalScout = captainScout;
        finalLetter = captainLetter;
        CedarV16Card card = deck.Card(finalLetter);
        LogEvent("final_decision", "captain_slot", CaptainSlot + 1, "scout", finalScout,
            "plan_letter", CedarV16Deck.LetterName(finalLetter), "plan_id", card.Id, "plan_tag", card.Tag,
            "matches_second_round", finalScout == tally2.Scout && finalLetter == tally2.Letter);

        if (finalScout)
        {
            int before = scenario.Simulation.Pool;
            ScenarioSpec charged = CedarV16.Derive(authored, CedarV16.StartPool - CedarV16.ScoutCost);
            scenario.UseDerivedRules(charged);
            game.RestartGame();
            scoutCharged = true;
            verifiedOccupied = CedarV16.VerifiedAreaOccupied(field, trial);
            schedule = CedarV16.ScoutSchedule(field, trial);
            scheduleSource = verifiedOccupied ? "scout_occupied" :
                trial == CedarV16Trial.NeedProbe ? "scout_upper_tents_empty" : "scout_cliff_empty";
            reference = CedarV16.Replay(charged, schedule);
            LogEvent("scouting_charged", "cost", CedarV16.ScoutCost, "pool_before", before,
                "pool_after", scenario.Simulation.Pool, "verified_area", CedarV16.VerifiedAreaName,
                "occupied", verifiedOccupied);
        }
        else
        {
            schedule = card.Days;
            scheduleSource = "plan_card";
            reference = CedarV16.Replay(field, schedule);
        }
        LogEvent("executed_schedule", "source", scheduleSource, "schedule", CedarV16.Short(schedule),
            "points", CedarV16.TotalPoints(schedule), "reference_replay_total", reference.Total,
            "reference_replay_legal", reference.Legal);
        if (!reference.Legal) Debug.LogError("v16 schedule is not legal: " + reference.Error);
        Go(Step.Schedule);
        return true;
    }

    /// <summary>Runs the next fixed day (once per day). Never opens a dispatch editor.</summary>
    public bool RunNextDay()
    {
        if (!committed || (step != Step.Schedule && step != Step.Day) || daysRun >= CedarV16.Days) return false;
        // One advance per frame: a double-click or a repeated UI event cannot skip a day's results.
        if (lastAdvanceFrame == Time.frameCount) return false;
        lastAdvanceFrame = Time.frameCount;
        RescueSimulation sim = scenario.Simulation;
        if (sim.Day != daysRun + 1 || sim.GameOver) return false;
        if (sim.HasPendingBranchReports) sim.AcknowledgeBranchReports();
        Leg[] legs = schedule[daysRun];
        var assignments = legs.Select(l => new ExpeditionAssignment { targetNodeId = l.Target, assignedGroups = l.Points }).ToList();
        int before = sim.Pool;
        if (!game.TrySetPlan(assignments))
        {
            error = Loc.T("v16.dispatchFailure", "The prepared schedule could not be dispatched ({reason}).", sim.Validate(legs));
            Debug.LogError("v16 day " + (daysRun + 1) + " rejected: " + sim.Validate(legs));
            return false;
        }
        game.ConfirmPlan();
        DayOutcome outcome = game.LastOutcome;
        if (outcome == null || outcome.Day != daysRun + 1) return false;
        outcomes.Add(outcome);
        poolBefore.Add(before);
        daysRun++;
        LogEvent("day_resolved", "day", outcome.Day, "plan", (IReadOnlyList<Leg>)legs.ToList(),
            "points_spent", outcome.PointsSpent, "rescued", outcome.Rescued, "total_rescued", sim.TotalRescued,
            "pool_before", before, "points_arriving", outcome.PointsArrived, "game_over", outcome.GameOver);
        Go(Step.Day);
        return true;
    }

    public bool ShowFinal()
    {
        if (step != Step.Day || daysRun < CedarV16.Days) return false;
        finalRescued = scenario.Simulation.TotalRescued;
        LogEvent("session_complete", "rescued", finalRescued, "reference_replay_total", reference.Total,
            "matches_reference_replay", finalRescued == reference.Total, "scout", finalScout,
            "scouting_cost_paid", scoutCharged ? CedarV16.ScoutCost : 0, "executed", CedarV16.Short(schedule));
        if (finalRescued != reference.Total)
            Debug.LogError("v16 replay mismatch: scene " + finalRescued + " vs reference " + reference.Total);
        if (writeLog && logPath == null) logPath = WriteLog() ?? "";
        Go(Step.Final);
        return true;
    }

    // =================================================================== helpers

    private double SessionClock => Time.realtimeSinceStartupAsDouble - startedAt;

    private void LogEvent(string type, params object[] fields)
    {
        if (log == null) return;
        try { log.Add(SessionClock, type, fields); }
        catch (ArgumentException exception) { Debug.LogWarning("v16 event log: " + exception.Message); }
    }

    private string WriteLog()
    {
        if (log == null || !writeLog || !ReviewStudyFlowLogAvailable) return null;
        try
        {
            string folder = Path.Combine(Application.persistentDataPath, "clsr-event-logs");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, log.SessionId + ".jsonl");
            File.WriteAllText(path, log.ToJsonLines());
            return path;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Debug.LogWarning("Could not write the event log: " + exception.Message);
            return null;
        }
    }

    private void Go(Step next)
    {
        if (log != null && next != step)
            LogEvent("phase", "from", step.ToString(), "to", next.ToString(), "round", round, "player_slot", player + 1);
        step = next;
        scroll = Vector2.zero;
        error = null;
        if (Event.current != null) GUI.FocusControl(null);
    }

    private void Timed(Step next, int seconds)
    {
        phaseEnds = Time.unscaledTime + (skipTimers ? 0 : seconds);
        Go(next);
    }

    private int SecondsLeft => Mathf.Max(0, Mathf.CeilToInt(phaseEnds - Time.unscaledTime));

    private GraphCameraFraming GetMapCamera()
    {
        if (mapCamera == null && Camera.main is Camera camera)
            mapCamera = camera.GetComponent<GraphCameraFraming>();
        return mapCamera;
    }
}
