#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;

// Development hooks for the mode verification driver (Tools > CLSR Modes). They call the same
// private actions the standard screens' buttons call; nothing here changes the shipped flow.
public sealed partial class ReviewStudyFlow
{
    public static ReviewStudyFlow ActiveFlow => active;
    public static string[] DevOrder => session?.Order == null ? null : (string[])session.Order.Clone();
    public static int DevScenarioIndex => session?.ScenarioIndex ?? -99;
    public static string DevSessionMode => session == null ? "" : GameModes.Code(session.Mode);
    public string DevPhase => phase.ToString();
    public string DevProgressText => session == null || scenario == null || !scenario.IsReady ? "" : ScenarioProgressText;
    public string DevScenarioResultAction => session == null ? "" : ScenarioResultAction;
    public bool DevUsesTelescope => UsesTelescope;
    public int DevFreeAllocationMax => game == null ? -1 : LiteDraftMax(null);

    /// <summary>Setup's "Start practice" with a fixed condition, timers skipped.</summary>
    public void DevStartPractice(int condition)
    {
        chosenCondition = condition;
        skipTimers = true;
        StartPracticeSession(false);
    }

    /// <summary>Practice: dispatch one legal expedition the way the Lite board does, then show its result.</summary>
    public bool DevRunPractice()
    {
        if (phase != Phase.Practice) return false;
        draft.Clear();
        foreach (var node in scenario.CurrentScenario.nodes)
            if (node.parentNodeId == "Camp")
            {
                draft.Add(new ExpeditionAssignment { targetNodeId = node.nodeId, assignedGroups = 1 });
                break;
            }
        AdvanceLiteBoard();
        return phase == Phase.PracticeResult;
    }

    /// <summary>PracticeResult -> first scored scenario (the "Start scenario" arrow).</summary>
    public void DevStartScenario()
    {
        if (phase == Phase.PracticeResult) AdvanceLiteBoard();
    }

    /// <summary>Players open the free dispatch board in Discuss; returns the editable LP for one destination.</summary>
    public int DevOpenDiscussBoard()
    {
        if (phase != Phase.Observe) return -1;
        StartPrivateJudgments();
        Timed(Phase.Discuss, 0);
        return LiteDraftMax(null);
    }

    /// <summary>Plays the remaining days with fixed legal plans and records the score, as FinishReasoning does.</summary>
    public bool DevFinishScenario(List<List<ExpeditionAssignment>> days)
    {
        foreach (List<ExpeditionAssignment> plan in days)
        {
            if (game.GameOver) break;
            if (scenario.HasPendingBranchReports) scenario.AcknowledgeBranchReports();
            if (!game.TrySetPlan(plan)) return false;
            game.ConfirmPlan();
        }
        if (!game.GameOver) return false;
        session.Scores.Add($"{scenario.CurrentScenario.scenarioName}: {game.TotalRescued}/{game.TotalSurvivors}");
        Go(Phase.ScenarioResult);
        return true;
    }

    public void DevContinueAfterScenario() => FinishScenarioResult();

    // ----- UI capture tour (one representative state per screen)
    public void DevStartJudgments() { if (phase == Phase.Observe) StartPrivateJudgments(); }
    public void DevTelescopeReady() { if (IsTelescopeHandoff) Go(Phase.TelescopeSelect); }
    public void DevSelectNode(string id)
    {
        if (scenario.TryGetSceneNode(id, out var node)) NodeSelectionManager.Instance?.SelectNode(node);
    }
    public bool DevBeginSighting(string id)
    {
        var site = Lookout != null ? Lookout.Site(id) : null;
        if (site == null || phase != Phase.TelescopeSelect) return false;
        BeginSighting(site);
        return true;
    }
    public bool DevSightingViewing => sighting != null && sighting.IsViewing;
    public void DevEndSighting()
    {
        if (phase != Phase.TelescopeView) return;
        AbortSighting();
        GetMapCamera()?.ResetView();
        Go(Phase.Initial);
    }
    public void DevOpenForm() { if (phase == Phase.Handoff && !IsTelescopeHandoff) Go(form); else if (IsTelescopeHandoff) Go(Phase.TelescopeSelect); }
    public void DevFillInitial(string target)
    {
        if (phase != Phase.Initial) return;
        answers["branch"] = BranchChoices()[0];
        answers["confidence"] = "Moderate";
        draft.Clear();
        draft.Add(new ExpeditionAssignment { targetNodeId = target, assignedGroups = 2 });
    }
    /// <summary>Skips the remaining private turns into team discussion.</summary>
    public void DevGoDiscuss()
    {
        if (phase == Phase.Initial || phase == Phase.Handoff || phase == Phase.Observe)
        {
            draft.Clear();
            initialResponses.Clear();
            initialResponses.Add(new InitialResponse(BranchChoices()[0], Reasons[0], new List<ExpeditionAssignment>()));
            Timed(Phase.Discuss, 0);
        }
    }
    public void DevSelectDestination(string id)
    {
        if (IsLitePlanning && scenario.TryGetSceneNode(id, out var node)) OpenLiteDraft(node);
    }
    public void DevSetDraftPoints(int points) => liteDraftPoints = points;
    public void DevSaveDestination()
    {
        if (liteDestination == null) return;
        string id = liteDestination.nodeId;
        var current = draft.Find(leg => leg.targetNodeId == id);
        SaveLiteDraft(id, current, LiteDraftMax(current));
    }
    public void DevAdvanceBoard() => AdvanceLiteBoard();
    public void DevContinueIntervention() { if (phase == Phase.Intervention) ContinueAfterIntervention(); }
    public void DevToFinalPlan() { if (phase == Phase.Reconsider) Go(Phase.FinalPlan); }
    public void DevFinishPreOutcomes()
    {
        for (int guard = 0; guard < 8 && (phase == Phase.PreOutcome || phase == Phase.Handoff); guard++)
        {
            if (phase == Phase.Handoff) Go(form);
            else FinishPreOutcome();
        }
    }
    public void DevFillPostOutcome()
    {
        answers["change"] = "A little";
        answers["influence"] = "Team discussion";
    }
    public void DevFinishPostOutcomes()
    {
        for (int guard = 0; guard < 8 && (phase == Phase.PostOutcome || phase == Phase.Handoff); guard++)
        {
            if (phase == Phase.Handoff) Go(form);
            else FinishPostOutcome();
        }
    }
}
#endif
