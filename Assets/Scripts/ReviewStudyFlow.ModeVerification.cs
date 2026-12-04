#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.Linq;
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

    // ----- Six-round acceptance (Cedar Valley): the board's own actions, with timers skipped
    public bool DevSharedRounds => SharedRounds;
    public int DevRound => game == null ? 0 : game.CurrentDay;
    public int DevBalance => game == null ? -1 : game.LogisticsRemaining;
    public bool DevGameOver => game != null && game.GameOver;
    public int DevTotalRescued => game == null ? 0 : game.TotalRescued;
    public string DevError => error;
    public string[] DevDraft => draft.Select(leg => leg.targetNodeId).ToArray();
    public int DevDraftCost => PlanCost(draft);
    public string DevShortfall => PlanShortfallText();
    public int DevStandalone(string id) => scenario.View().StandalonePrice(id);
    public int DevMarginal(string id) => scenario.View().MarginalPrice(DraftTargets, id);
    public string DevAddButtonLabel(string id) => AddLabel(DevMarginal(id));
    public string DevOutlook(string rootId) => scenario.View().Outlook(rootId).Text;
    public int? DevEstimate(string rootId) => scenario.View().Get(rootId)?.BranchEstimate;
    public string DevSummary => Summary();
    public string DevSupportPayload(string condition) =>
        ReviewSupportSnapshot.Build(condition, scenario, game, CopyPlan(), new[] {
            new ReviewSupportSnapshot.Judgment { Plan = CopyPlan() }, new ReviewSupportSnapshot.Judgment { Plan = new List<ExpeditionAssignment>() },
            new ReviewSupportSnapshot.Judgment { Plan = new List<ExpeditionAssignment>() } }, new HashSet<string>());
    public string[] DevRouteChips => LiteShownRoutes().Select(r => r.target + "#" + (r.slot + 1)).ToArray();

    /// <summary>Clicks a site on the board and presses its Add / Remove button (the inspector's action).</summary>
    public void DevToggleDestination(string id)
    {
        if (!IsLitePlanning || !scenario.TryGetSceneNode(id, out var node)) return;
        OpenLiteDraft(node);
        ToggleDestination(id);
        CloseLiteDraft();
    }

    /// <summary>Observe → team board for this round (private turns skipped).</summary>
    public bool DevOpenRoundBoard()
    {
        if (phase != Phase.Observe) return false;
        DevGoDiscuss();
        return phase == Phase.Discuss;
    }

    /// <summary>
    /// The rest of a round through the normal screens: lock the provisional plan, read the support
    /// message, reconsider, lock the final plan, private ratings, the joint result, private
    /// evaluations and, when one is waiting, the report acknowledgment. Returns the next phase.
    /// </summary>
    public string DevCompleteRound()
    {
        if (phase != Phase.Discuss) return "not-in-discussion";
        AdvanceLiteBoard();                                    // lock provisional → support message
        if (phase != Phase.Intervention) return "provisional-rejected:" + error;
        ContinueAfterIntervention();
        Go(Phase.FinalPlan);
        AdvanceLiteBoard();                                    // lock final → private ratings
        if (phase != Phase.Handoff && phase != Phase.PreOutcome) return "final-rejected:" + error;
        DevFinishPreOutcomes();                                // last rating confirms the plan once
        if (phase != Phase.Result) return "dispatch-rejected:" + error;
        return phase.ToString();
    }

    /// <summary>Result → next round's Observe (or Reasoning), acknowledging a waiting report.</summary>
    public string DevAfterResult(bool acknowledgeReport = true)
    {
        if (phase != Phase.Result) return phase.ToString();
        AdvanceLiteBoard();
        DevFinishPostOutcomes();
        if (phase == Phase.BranchReport && acknowledgeReport) AcknowledgeBranchReport();
        return phase.ToString();
    }

    public string[] DevPendingReports => scenario.PendingBranchReportMessages().ToArray();
    public void DevAcknowledgeReport() { if (phase == Phase.BranchReport) AcknowledgeBranchReport(); }
    public IReadOnlyList<string> DevReleasedReports => scenario.ReleasedRouteReports;

    /// <summary>A second confirmation of the round just dispatched (a double click): must change nothing.</summary>
    public bool DevConfirmRoundAgain(int round) => game.TrySetPlan(new List<ExpeditionAssignment>()) && game.ConfirmPlan(round);

    /// <summary>Reasoning → scenario result → completion.</summary>
    public string DevFinishRun()
    {
        for (int guard = 0; guard < 8 && (phase == Phase.Reasoning || (phase == Phase.Handoff && form == Phase.Reasoning)); guard++)
        {
            if (phase == Phase.Handoff) Go(form);
            else FinishReasoning();
        }
        if (phase == Phase.ScenarioResult) FinishScenarioResult();
        return phase.ToString();
    }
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
