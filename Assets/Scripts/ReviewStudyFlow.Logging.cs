using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// Research event log. Records phases, timing, plans, outcomes and the exact
// intervention text shown, with its provider metadata and failure status.
// It never records names, private free-text answers or survey choices.
// Writing to disk is off by default and only offered in the Editor or a
// native development build; the WebGL preview keeps the log in memory only.
// Private answers belong to the separate research record (ReviewStudyFlow.Research).
public sealed partial class ReviewStudyFlow
{
    private double formOpenedAt, interventionShownAt;

    private static bool LocalLogAvailable =>
        Application.isEditor || (Debug.isDebugBuild && Application.platform != RuntimePlatform.WebGLPlayer);

    private static double SessionClock => session == null ? 0 : Time.realtimeSinceStartupAsDouble - session.StartedAt;

    private static readonly string[] PracticeEvents = { "session_start", "practice_start", "practice_complete" };

    private void LogPracticeComplete() => LogEvent("practice_complete", "mode", StudyProtocol.PracticeMode,
        "skipped", phase != Phase.PracticeResult, "restarts", session.PracticeRestarts,
        "seconds", Math.Round(SessionClock - Math.Max(0, session.PracticeStartedAt), 1));

    private static void LogEvent(string type, params object[] fields)
    {
        if (session?.Log == null) return;
        // Practice is never part of the scored record: only that it happened, and for how long.
        if (session.ScenarioIndex < 0 && Array.IndexOf(PracticeEvents, type) < 0) return;
        try { session.Log.Add(SessionClock, type, fields); }
        catch (ArgumentException exception) { Debug.LogWarning("Event log: " + exception.Message); }
    }

    private static string ScenarioLabel(ScenarioController controller) =>
        controller != null && controller.CurrentScenario != null ? controller.CurrentScenario.scenarioName : "";

    private static List<Leg> Legs(IEnumerable<ExpeditionAssignment> plan) => RescueGameController.ToLegs(plan);

    /// <summary>
    /// A locked team plan. Shared-path rules: the proposed targets, each destination with the share it
    /// would be charged in map order, the joint price and the balance it is checked against.
    /// </summary>
    private void LogPlanLocked(string type, List<ExpeditionAssignment> plan)
    {
        if (!scenario.Spec.SharedPathPricing)
        {
            LogEvent(type, "day", game.CurrentDay, "plan", (IReadOnlyList<Leg>)Legs(plan));
            return;
        }
        PublicView view = scenario.View();
        var targets = new List<string>();
        foreach (ExpeditionAssignment leg in plan) targets.Add(leg.targetNodeId);
        int cost = view.Quote(targets).Total;
        LogEvent(type, "day", game.CurrentDay, "round", game.CurrentDay, "targets", string.Join(",", targets),
            "plan", (IReadOnlyList<Leg>)view.PricedPlan(targets), "plan_cost", cost,
            "balance", game.LogisticsRemaining, "dispatches", targets.Count,
            "would_carry", view.CarriedAfter(cost), "would_expire", view.ExpiringAfter(cost));
    }

    private void LogSceneStart()
    {
        if (session == null) return;
        if (InPractice)
        {
            if (session.PracticeStartedAt < 0) session.PracticeStartedAt = SessionClock;
            LogEvent("practice_start", "mode", StudyProtocol.PracticeMode, "restarts", session.PracticeRestarts);
            return;
        }
        bool shared = scenario != null && scenario.IsReady && scenario.Spec.SharedPathPricing;
        LogEvent("scenario_start", "scenario", ScenarioLabel(scenario),
            "scenario_index", session.ScenarioIndex, "practice", session.ScenarioIndex < 0,
            "total_days", game != null ? game.TotalDays : 0, "rules", RulesLabel(scenario),
            "carry_limit", shared && scenario.Spec.LimitedCarry ? scenario.Spec.CarryLimit : -1,
            "telescope_verification", shared && scenario.Spec.TelescopeVerification,
            "round_grants", shared ? string.Join(",", scenario.Spec.RoundGrants) : "",
            "opening_balance", scenario != null && scenario.IsReady ? scenario.Simulation.Pool : 0);
    }

    /// <summary>Distinguishes the standard four-round ruleset from archived runs in every log.</summary>
    private static string RulesLabel(ScenarioController controller)
    {
        if (controller == null || !controller.IsReady || !controller.Spec.SharedPathPricing) return "legacy";
        return controller.Spec.RulesetId.Length > 0 ? controller.Spec.RulesetId : "six_round_shared_path";
    }

    private void LogPhaseChange(Phase from, Phase to)
    {
        if (session == null || from == to) return;
        LogEvent("phase", "from", from.ToString(), "to", to.ToString(),
            "day", game != null && scenario != null && scenario.IsReady ? game.CurrentDay : 0,
            "scenario", ScenarioLabel(scenario));
        if (to == Phase.Initial || to == Phase.PreOutcome || to == Phase.PostOutcome)
        {
            formOpenedAt = SessionClock;
            LogEvent("form_open", "form", to.ToString(), "player_slot", player + 1);
        }
    }

    /// <summary>How long the team really used an advisory step, and whether it moved on before zero.</summary>
    private void LogAdvisoryTimer(Phase from, Phase to)
    {
        if (session == null || from == to || advisorySeconds <= 0 ||
            from != Phase.Discuss && from != Phase.Intervention && from != Phase.Reconsider) return;
        double used = SessionClock - advisoryStartedAt;
        LogEvent("advisory_timer", "phase", from.ToString(), "round", game != null ? game.CurrentDay : 0,
            "suggested_seconds", advisorySeconds, "used_seconds", Math.Round(used, 3),
            "continued_early", !session.SkipTimers && used < advisorySeconds, "timers_skipped", session.SkipTimers);
        advisorySeconds = 0;
    }

    private void LogFormComplete()
    {
        LogEvent("form_complete", "form", form.ToString(), "player_slot", player + 1,
            "seconds", Math.Round(SessionClock - formOpenedAt, 3));
    }

    private void LogDayResolved(DayOutcome outcome)
    {
        if (session == null || outcome == null) return;
        var plan = new List<Leg>();
        var blocked = new List<string>();
        foreach (ExpeditionOutcome expedition in outcome.Expeditions)
        {
            plan.Add(new Leg(expedition.Target, expedition.Points));
            if (expedition.StoppedAt != null) blocked.Add(expedition.Target + "@" + expedition.StoppedAt);
        }
        if (scenario.Spec.SharedPathPricing)
        {
            // One joint result: what was sent, what it actually cost, and the balance on each side.
            var targets = new List<string>();
            foreach (ExpeditionOutcome expedition in outcome.Expeditions) targets.Add(expedition.Target);
            RescueSimulation sim = scenario.Simulation;
            LogEvent("day_resolved", "scenario", ScenarioLabel(scenario), "rules", RulesLabel(scenario),
                "day", outcome.Day, "round", outcome.Day,
                "targets", string.Join(",", targets), "plan", (IReadOnlyList<Leg>)plan, "dispatches", targets.Count,
                "opening_balance", outcome.OpeningBalance, "grant", scenario.Spec.RoundGrants[outcome.Day - 1],
                "points_spent", outcome.PointsSpent, "balance_before", outcome.BalanceAfterDispatch + outcome.PointsSpent,
                "balance_after_dispatch", outcome.BalanceAfterDispatch, "points_carried", outcome.PointsCarried,
                "points_expired", outcome.PointsExpired, "points_granted_next", outcome.PointsGranted,
                "balance_next_round", game.GameOver ? outcome.BalanceAfterDispatch : game.LogisticsRemaining,
                "unused_at_end", outcome.GameOver ? outcome.UnusedAtEnd : 0,
                "new_sites", string.Join(",", outcome.NewSites), "rescued", outcome.Rescued,
                "total_rescued", game.TotalRescued, "report_pending", outcome.BranchReportsPending,
                "distinct_sightings", sim.DistinctSightings,
                "verified", string.Join(",", scenario.Spec.Branches.Where(b => sim.IsBranchVerified(b.RootId))
                    .Select(b => b.RootId + "@" + sim.VerifiedInRound(b.RootId))),
                "game_over", outcome.GameOver);
            return;
        }
        LogEvent("day_resolved", "scenario", ScenarioLabel(scenario), "day", outcome.Day,
            "plan", (IReadOnlyList<Leg>)plan, "points_spent", outcome.PointsSpent,
            "rescued", outcome.Rescued, "total_rescued", game.TotalRescued,
            "blocked", string.Join(";", blocked), "points_arriving", outcome.PointsArrived,
            "game_over", outcome.GameOver);
    }

    private void LogIntervention(string status, string provider, string model, string promptVersion,
        double latencySeconds, string failure)
    {
        interventionShownAt = SessionClock;
        session.History?.NoteIntervention(game.CurrentDay, provider, status, failure);
        LogEvent("intervention_shown", "condition", StudyProtocol.ConditionCode(session.Condition),
            "scenario", ScenarioLabel(scenario), "day", game.CurrentDay, "status", status,
            "label", interventionLabel, "message", message, "counts_as_ai_message", showedSupportMessage,
            "provider", provider, "model", model, "prompt_version", promptVersion,
            "latency_seconds", Math.Round(latencySeconds, 3), "failure", failure,
            "reading_seconds", session.SkipTimers ? 0 : StudyProtocol.InterventionReadingSeconds,
            "timers_skipped", session.SkipTimers);
    }

    private void LogInterventionClosed()
    {
        LogEvent("intervention_closed", "day", game.CurrentDay,
            "seconds_displayed", Math.Round(SessionClock - interventionShownAt, 3));
    }

    /// <summary>Writes the JSON Lines log if the reviewer enabled it. Returns the path or null.</summary>
    private static string WriteEventLog()
    {
        if (session?.Log == null || !session.WriteLog || !LocalLogAvailable) return null;
        try
        {
            string folder = Path.Combine(Application.persistentDataPath, "clsr-event-logs");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, session.Log.SessionId + ".jsonl");
            File.WriteAllText(path, session.Log.ToJsonLines());
            return path;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Debug.LogWarning("Could not write the event log: " + exception.Message);
            return null;
        }
    }
}
