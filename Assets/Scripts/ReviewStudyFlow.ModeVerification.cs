#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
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
    public string DevRoundHeading => session == null || scenario == null || !scenario.IsReady ? "" : RoundHeading;
    public string DevScenarioResultAction => session == null ? "" : ScenarioResultAction;
    public bool DevUsesTelescope => UsesTelescope;
    public int DevFreeAllocationMax => game == null ? -1 : LiteDraftMax(null);

    /// <summary>Setup's "Start practice" with a fixed condition, timers skipped.</summary>
    public void DevStartPractice(int condition, bool reviewer = true, bool record = false, bool extended = false)
    {
        chosenCondition = condition;
        skipTimers = reviewer;
        recordResearch = record;
        extendedSurvey = extended;
        StartPracticeSession(false, SupportRoute.Off); // never the live or hosted route, whatever the Editor or build is set to
    }

    /// <summary>Reviewer fast path: the practice plan is dispatched at once, without the guided steps.</summary>
    public bool DevRunPractice()
    {
        if (!InPractice || phase != Phase.Observe) return false;
        draft.Clear();
        foreach (string id in PracticeRun.Destinations) ToggleDestination(id);
        if (!Deploy()) return false;
        Go(Phase.PracticeResult);
        return true;
    }

    /// <summary>Practice complete -> the first scored round ("Start game").</summary>
    public void DevStartScenario()
    {
        if (phase == Phase.PracticeResult) NextScenario();
    }

    // ----- guided practice: what the spotlight shows now, for tests that use the real controls
    public string DevGuideStep => CurrentGuide?.Id ?? "";
    public string[] DevGuideButtonIds => guideButtons.Select(button => button.Id).ToArray();
    public int DevNeeded(string root) => scenario.Spec.VerificationThreshold(root);
    public string DevRangeHint => FrostUi.GuidePlain(RangeHint);
    public string DevLesson => ShownLesson.ToString();
    public string DevOutlined => OutlinedBranch ?? "";
    public string DevGuideHintText => DevGuideHint ? FrostUi.GuidePlain(CurrentGuide?.HintText) : "";
    public string DevGuideProgress => InPractice && ShownGuide != null ? PracticeProgress(ShownGuide) : "";
    public string[] DevGuideFacts => ShownGuide?.Facts?.Select(fact => (fact.Lead + " " + fact.Text).Trim()).ToArray() ?? new string[0];
    public string DevGuideFigure => ShownGuide?.Figure?.Invoke() ?? "";
    public string DevGuideTitle => ShownGuide?.TitleText ?? "";
    /// <summary>The step whose words are on screen, also while an earlier one is read again; and those words.</summary>
    public string DevShownGuide => ShownGuide?.Id ?? "";
    public string DevShownText => FrostUi.GuidePlain(ShownGuide?.BodyText);
    /// <summary>A form is open and could take an answer. Never true in practice, which only draws previews.</summary>
    public bool DevSurveyOpen => survey.IsOpen;
    /// <summary>The words and counts a practice drawing adds to the map, where they are.</summary>
    public Rect[] DevLessonTags => lessonTags.ToArray();
    public string[] DevInRange => scenario.Simulation.ObservableSites().ToArray();
    public string[] DevIllustratedRange(string imagined) => RangeExample.InRange(scenario.View(), imagined).ToArray();
    public bool DevGuideReviewing => GuideReviewing;
    public bool DevGuideGuards => GuideGuards;
    public bool DevGuideConfirming => guideConfirming;
    public bool DevGuideHint => Time.unscaledTime < guideHintUntil;
    public bool DevGuideDegraded => guideMissingSince >= 0f && Time.unscaledTime - guideMissingSince > 2.5f;
    public Rect DevGuideBox => guideBox;
    /// <summary>Neighbouring labels at the edge of the light, shaded as a whole.</summary>
    public string[] DevGuideDimmed => guideDimmed.ToArray();
    public Rect[] DevGuideCutouts => guideCutouts.ToArray();
    public string DevGuideText => FrostUi.GuidePlain(CurrentGuide?.BodyText);
    public bool DevGuideButton(string id, out Rect rect)
    {
        GuideButton button = guideButtons.Find(b => b.Id == id);
        rect = button?.Rect ?? default;
        return button != null;
    }
    public bool DevInPractice => InPractice;
    public bool DevTourOpen => TourOpen;
    public Rect DevHandoffReady => FrostUi.HandoffReady;
    public Rect DevPanelRect => panelRect;
    /// <summary>The panel shows a scroll bar, and nothing in it is hidden otherwise.</summary>
    public bool DevPanelScrolls => panelContentHeight > formViewport.height + 1f;
    public float DevScroll => scroll.y;
    /// <summary>Content of the open panel below its visible part, in pixels.</summary>
    public float DevPanelHidden => panelContentHeight - scroll.y - formViewport.height;
    public Rect DevPanelBody => formViewport;
    public Rect DevColumn => hudColumn;
    /// <summary>The cue for more content below is on screen (drawn last frame, seen from an update).</summary>
    public bool DevMoreCue => moreCueFrame >= Time.frameCount - 1;
    public (int left, int draft, int missing, int spent, int expired) DevPoints => RoundPoints(scenario.View());
    public bool DevOverHud(Vector2 at) => IsPointerOverHud(at);
    public string[] DevFinalTargets => finalPlan == null ? new string[0] : Targets(finalPlan).ToArray();
    public string[] DevFinalShown => finalShown ?? new string[0];
    public int DevFinalCost => finalPlan == null ? 0 : PlanCost(finalPlan);
    public Rect DevDial => DialRect;
    public bool DevSightingSharp => sighting != null && sighting.IsViewing;
    public int DevInitialResponses => initialResponses.Count;
    public int DevAnswerCount => survey.AnsweredCount;
    // ----- private forms: what is on screen now, for tests that click the real targets
    public string[] DevQuestions => survey.OnScreen().Select(i => i.Id).ToArray();
    public int DevFormPage => formPage;
    public bool DevFormAnchor(string key, out Rect rect) => formAnchors.TryGetValue(key, out rect);
    public string[] DevFormAnchorKeys => formAnchors.Keys.ToArray();
    /// <summary>The part of the window where the open form can be seen (the rest of it is scrolled away).</summary>
    public Rect DevFormViewport => UsesHud ? new Rect(hudColumn.x + 4f, hudColumn.y + 4f, hudColumn.width - 8f, hudColumn.height - 30f * FrostUi.S) : new Rect(formViewport.x, formViewport.y, formViewport.width, formViewport.height - 26f * FrostUi.S);
    public string DevSelectedAnswer(string item) => survey.IsSkipped(item) ? "skip" : survey.Selected(item) ?? "";
    public string DevTextAnswer(string item) => survey.TextOf(item);
    public void DevChoose(string item, string code) { if (code == "skip") survey.Skip(item, SinceFormPage); else survey.Choose(item, code, SinceFormPage); }
    public void DevWrite(string item, string text) => survey.Write(item, text, SinceFormPage);
    public bool DevAiShown => showedSupportMessage;
    // ----- the count prompt and the released counts
    public static bool DevPreview => BalancePreview;
    public bool DevReportOpen => ReportOpen;
    public string DevReportSite => phase == Phase.TelescopeReport ? ReportSite ?? "" : "";
    /// <summary>The line of released counts under a site as players read it, or "".</summary>
    public string DevSeen(string id) => SeenText(scenario.View().Get(id)) ?? "";
    public void DevReport(SightAnswer answer) => AnswerReport(answer, "scripted");
    public bool DevPointsShown => !HidesPoints;
    public bool DevObservedMark(string id) => scenario.View().Get(id)?.ObservedByTeam ?? false;
    public string DevSign(string root) { var (total, progress) = SignText(scenario.View().Get(root)); return string.Join(" / ", new[] { total, progress }.Where(line => line != null)); }
    public static bool DevHasHistory => session?.History != null && !session.History.Closed;
    // ----- the open branch
    public string[] DevGroupMembers => groupRoot == null ? new string[0] : BranchMembers(HudView, groupRoot).ToArray();
    public bool DevGroupContains(Vector2 p) => groupOutline.Contains(p);
    public Rect DevGroupBounds => groupBounds;
    public int DevGroupLoops => groupRoot == null ? 0 : groupOutline.Loops.Count;
    public Color DevSiteColor(string id) => scenario.TryGetSceneNode(id, out RescueNode site) ? site.ShownColor : Color.clear;
    public bool DevPinned => branchPinned;
    // ----- research record
    public static bool DevRecording => Recording;
    public static string DevResearchCsv => session?.Research?.ToCsv() ?? "";
    public static string DevSessionId => session?.Research?.SessionId ?? "";
    public static int DevUnsaved => unsavedResearch.Count;
    public static string DevResearchProblem => researchProblem ?? "";
    public static void DevRetrySave() => SaveResearch();
    public void DevMockBackend(bool on) { if (session != null) session.UseMockBackend = on; }
    public void DevAppFocus(bool focused) => RecordAppFocus(focused);
    public bool DevStopOpen => stopOpen;
    /// <summary>The stop page over a waiting step, as its button opens it, and "Keep playing".</summary>
    public void DevStopPage(bool open) { if (open) OpenStop(); else stopOpen = false; }
    public void DevStop(string status) => StopSession(status, "scripted");
    public string DevCaption => session == null ? "" : RecordingNotice;
    public string DevMessage => message ?? "";
    public string DevInterventionLabel => interventionLabel ?? "";
    public static int DevPracticeRestarts => session?.PracticeRestarts ?? -1;
    public static int DevCondition => session?.Condition ?? 0;
    public Rect DevPanelAction => FrostUi.LastPrimary;

    /// <summary>Players open the free dispatch board in Discuss; returns the editable LP for one destination.</summary>
    public int DevOpenDiscussBoard()
    {
        if (phase != Phase.Observe) return -1;
        StartPrivateJudgments();
        Timed(Phase.Discuss, 0);
        return LiteDraftMax(null);
    }

    /// <summary>Plays the remaining days with fixed legal plans and records the score, as CompleteScenario does.</summary>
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
        // Stands in for the 10-second look running to its end (it counts as completed, and its count is asked).
        AbortSighting();
        if (FourRounds) { if (scenario.Simulation.CompleteObservation(player)) OpenReport(); return; }
        GetMapCamera()?.ResetView();
        Go(Phase.Initial);
    }
    public void DevOpenForm() { if (phase == Phase.Handoff && !IsTelescopeHandoff) Go(form); else if (IsTelescopeHandoff) Go(Phase.TelescopeSelect); }
    public void DevFillInitial(string target)
    {
        if (phase != Phase.Initial) return;
        DevChoose("proposal_confidence", "moderate_confidence");
        draft.Clear();
        draft.Add(new ExpeditionAssignment { targetNodeId = target, assignedGroups = 2 });
    }
    /// <summary>Skips the remaining private turns into team discussion. An open question is answered Unsure, unused looks stay unused. Tests only: no player can do this.</summary>
    public void DevGoDiscuss()
    {
        if (phase == Phase.Initial || phase == Phase.Handoff || phase == Phase.Observe)
        {
            draft.Clear();
            initialResponses.Clear();
            initialResponses.Add(new InitialResponse(BranchChoices()[0], Reasons[0], new List<ExpeditionAssignment>()));
            if (FourRounds) for (int slot = 0; slot < 3; slot++) scenario.Simulation.SubmitReport(slot, SightAnswer.Unsure);
            ReleaseSightings();
            Timed(Phase.Discuss, 0);
        }
    }
    public void DevSelectDestination(string id)
    {
        if (!SharedRounds && IsLitePlanning && scenario.TryGetSceneNode(id, out var node)) OpenLiteDraft(node);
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

    // ----- Four-round telescope turns (the same actions the telescope screen's buttons call)
    public bool DevFourRounds => FourRounds;
    public string DevRulesetId => scenario != null && scenario.IsReady ? scenario.Spec.RulesetId : "";
    public int DevPlayer => player;
    public string[] DevLegalTargets => FourRounds ? scenario.Simulation.ObservableSites().ToArray() : new string[0];
    public string DevTelescopeBlockReason(string id) => TelescopeBlockReason(id);
    /// <summary>Stands in for a look that was cut short: the turn is used, nothing counts and nothing is asked. No button does this.</summary>
    public void DevInterruptLook()
    {
        if (phase != Phase.TelescopeView || OnlineScored) return;
        AbortSighting();
        if (!FourRounds || !scenario.Simulation.InterruptObservation(player)) return;
        RecordLookInterrupted();
        FinishObservation();
    }
    /// <summary>One whole observation turn from its hand-off that adds nothing to the map, for tests of what comes after it.</summary>
    public void DevLoseLook()
    {
        DevTelescopeReady();
        if (DevBeginSighting(DevLegalTargets.FirstOrDefault())) DevInterruptLook();
    }
    /// <summary>One whole observation turn from its hand-off: a completed look with its answer, Unsure when none is named.</summary>
    public void DevObserve(string site, SightAnswer? answer = null)
    {
        DevTelescopeReady();
        DevSelectNode(site);
        if (!DevBeginSighting(site)) return;
        DevEndSighting();
        DevReport(answer ?? SightAnswer.Unsure);
    }
    /// <summary>One private proposal from its hand-off, sent as it stands.</summary>
    public void DevPropose()
    {
        if (phase == Phase.Handoff && form == Phase.Initial) Go(form);
        DevFinishInitial();
    }
    public void DevFinishInitial() { if (phase == Phase.Initial) FinishInitialJudgment(); }
    public string DevReleaseSummary => ReleaseSummary();
    public string DevBranchLine(string rootId)
    {
        BranchReport report = scenario.CurrentScenario.branches.Find(b => b.rootNodeId == rootId);
        return report == null ? "" : BranchLine(scenario.View(), report);
    }
    public bool DevVerified(string rootId) => scenario.View().Get(rootId)?.BranchVerified ?? false;
    public int? DevBranchRemaining(string rootId) => scenario.View().Get(rootId)?.BranchRemaining;
    public int DevObserved(string rootId) => scenario.View().Get(rootId)?.BranchSitesObserved ?? -1;
    public int DevCarryPreview => scenario.View().CarriedAfter(PlanCost(draft));
    public int DevExpirePreview => scenario.View().ExpiringAfter(PlanCost(draft));
    public int DevSiteSurvivorsShown(string id) => scenario.CountRemainingHere(id);
    public int DevSceneSurvivorCount(string id) => scenario.TryGetSceneNode(id, out var node) ? node.survivorCount : -1;
    public int DevSceneDifficulty(string id) => scenario.TryGetSceneNode(id, out var node) ? node.difficulty : -1;
    /// <summary>Everything a participant can read about the round: the public view's support projection and branch lines.</summary>
    public string DevPublicFingerprint => CLSR.Simulation.SupportSnapshot.Build("no_ai", scenario.View(),
        new List<CLSR.Simulation.Leg>(), new CLSR.Simulation.SupportJudgment[0]) + "|" +
        string.Join("|", scenario.CurrentScenario.branches.Select(b => BranchLine(scenario.View(), b))) + "|" + PublicBranches();
    public bool DevFingerprintEquals(string fingerprint) => DevPublicFingerprint == fingerprint;
    public static string[] DevScores => session == null ? new string[0] : session.Scores.ToArray();
    /// <summary>Back from the first telescope screen to the shared map (a refused target used nothing).</summary>
    public void DevReturnToObserve()
    {
        if (phase != Phase.TelescopeSelect && phase != Phase.Handoff) return;
        NodeSelectionManager.Instance?.ClearSelection();
        player = 0;
        Go(Phase.Observe);
    }
    public DayOutcomeInfo DevLastOutcome => game.LastOutcome == null ? null : new DayOutcomeInfo(game.LastOutcome);

    public sealed class DayOutcomeInfo
    {
        public readonly int Round, Opening, Spent, Rescued, Carried, Expired, Granted, Unused;
        public DayOutcomeInfo(CLSR.Simulation.DayOutcome o)
        {
            Round = o.Day; Opening = o.OpeningBalance; Spent = o.PointsSpent; Rescued = o.Rescued;
            Carried = o.PointsCarried; Expired = o.PointsExpired; Granted = o.PointsGranted; Unused = o.UnusedAtEnd;
        }
    }

    // ----- Shared-round acceptance (Cedar Valley): the board's own actions, with timers skipped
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
    // ----- Live HUD: the rectangles and values on screen, for tests that send real input
    public bool DevAnchor(string key, out Rect rect) => TryGetAnchor(key, out rect);
    public string[] DevAnchorKeys => hudAnchors.Keys.ToArray();
    public string DevPreviewSite => previewSite;
    public Dictionary<string, Rect> DevBadges => siteBadges;
    public Dictionary<string, Rect> DevSigns => branchLabels;
    public bool DevReached(string id) => scenario.Simulation.IsReached(id);
    public Vector2 DevPointer => frostPopupPointer ?? new Vector2(-1, -1);
    /// <summary>Straight to the first scored round, as the reviewer's skip does.</summary>
    public void DevSkipPractice() { if (session != null && session.ScenarioIndex < 0) NextScenario(); }
    /// <summary>The live price shown for toggling a site: "+2 LP" to add, "−2 LP" saved by removing.</summary>
    public string DevTogglePrice(string id) => Signed(ToggleDelta(scenario.View(), id));
    public int DevShortfallPoints => Shortfall;
    public string DevActionLabel => HudActionLabel;
    public string DevActionBlock => HudActionBlock;
    public void DevPressAction() => PressHudAction();
    public string DevExpandedBranch => expandedBranch;
    public bool DevHelpOpen { get => helpOpen; set { helpOpen = value; helpTopic = ActiveHelpTopic; } }
    public int DevHelpTopic => helpTopic;
    public int DevSecondsLeft => LiteSecondsRemaining;
    public void DevRestartClock()
    {
        advisorySeconds = StudyProtocol.InitialDiscussionSeconds;
        advisoryStartedAt = SessionClock;
        phaseEnds = Time.unscaledTime + advisorySeconds;
    }
    public void DevExpireClock() => phaseEnds = Time.unscaledTime;
    public int DevStrokeRebuilds => strokes.Rebuilds;
    public string DevSelectedSite => SelectedSite;
    public string[] DevReachedSites => scenario.CurrentScenario.nodes.Where(n => scenario.Simulation.IsReached(n.nodeId)).Select(n => n.nodeId).ToArray();
    public static bool DevSkipTimers { get => session != null && session.SkipTimers; set { if (session != null) session.SkipTimers = value; } }
    public static string DevLog => session?.Log?.ToJsonLines() ?? "";
    /// <summary>A support request still in flight (no backend involved).</summary>
    public void DevHoldForSupport() { if (phase == Phase.Discuss) { provisional = CopyPlan(); Go(Phase.WaitForSupport); } }
    public void DevDeliverSupport(string text) { if (phase == Phase.WaitForSupport) ShowIntervention(() => "Mock AI message (local backend)", _ => text, true); }
    public string DevOutlook(string rootId) => scenario.View().Outlook(rootId).Text;
    public int? DevEstimate(string rootId) => scenario.View().Get(rootId)?.BranchEstimate;
    public string DevSummary => Summary();
    public string DevSupportPayload(string condition) =>
        ReviewSupportSnapshot.Build(condition, scenario, game, CopyPlan(), new[] {
            new ReviewSupportSnapshot.Judgment { Plan = CopyPlan() }, new ReviewSupportSnapshot.Judgment { Plan = new List<ExpeditionAssignment>() },
            new ReviewSupportSnapshot.Judgment { Plan = new List<ExpeditionAssignment>() } }, new HashSet<string>());
    public string[] DevRouteChips => LiteShownRoutes().Select(r => r.target + "#" + (r.slot + 1)).ToArray();

    /// <summary>Toggles a site in the draft, as a click on the map does (free revisits included).</summary>
    public void DevToggleDestination(string id)
    {
        if (!IsLitePlanning && !IsHudPlanning) return;
        ChangeDraft(id, false, "system");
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

    /// <summary>Result → next round's Observe (or the scenario result), acknowledging a waiting report.</summary>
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

    /// <summary>Scenario result → completion.</summary>
    public string DevFinishRun()
    {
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
        DevChoose("preference_change", "changed_a_little");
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
