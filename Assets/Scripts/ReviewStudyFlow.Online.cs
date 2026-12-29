using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Online;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

// The same game on three devices. The room service owns the shared phase, the map, the plan, the message and the result;
// this file turns the latest snapshot of this seat into the ordinary screens and turns their buttons into typed actions.
// It never advances a shared step, resolves a round or passes a device. Practice is this player's own and stays local
// until it is finished. Everything here runs in Update; drawing only reads.
public sealed partial class ReviewStudyFlow
{
    private static OnlineSession Room => session?.Online;
    private static bool OnlinePlay => session != null && session.Online != null;
    /// <summary>The scored game in a room, as opposed to this player's own practice before it.</summary>
    private bool OnlineScored => OnlinePlay && !InPractice;
    private static RoomSnapshot RoomView => Room.View;

    private bool leavingScene, wrongMap, boardSeen;
    private int followedRevision = -1;
    private string followedPhase = "", seenMessage;
    /// <summary>The language in which that message was first on this screen. A later choice does not change it.</summary>
    private string seenLocale;
    private string startedLook, finishedLook;
    private readonly HashSet<string> sentOnce = new HashSet<string>();

    /// <summary>Opens this device's part of a game that has started. Returns the scene to load first.</summary>
    internal static string OpenOnline(OnlineSession room)
    {
        bool practice = room.View.phase == RoomPhase.Practice;
        session = new Session
        {
            Online = room, Condition = 0, Order = GameModes.StandardScenarios(), Mode = GameMode.FullGame, StartedAt = Time.realtimeSinceStartupAsDouble,
            ScenarioIndex = practice ? -1 : 0, ExtendedSurvey = room.View.extended,
        };
        return practice ? PracticeScene : session.Order[0];
    }

    // ------------------------------------------------------------------ once per frame
    private void TickOnline()
    {
        if (!OnlinePlay || leavingScene || scenario == null || !scenario.IsReady || RoomView == null) return;
        RoomSnapshot view = RoomView;
        if (view.phase == RoomPhase.Closed) { EndLocalTurn(); return; }
        if (InPractice)
        {
            if (view.phase != RoomPhase.Practice) LoadScoredScene();
            else if (view.me.practiceDone && phase != Phase.Waiting) Go(Phase.Waiting);
            return;
        }
        if (view.phase == RoomPhase.Practice) return; // cannot happen: the service never goes back
        if (Room.Revision != followedRevision)
        {
            followedRevision = Room.Revision;
            ReadSnapshot(view);
        }
        if (wrongMap || !boardSeen) return;
        Follow(view);
        if (view.phase == RoomPhase.Opening && phase == Phase.Waiting && Time.frameCount > sceneFrame + 2) Once(RoomCommand.SceneReady);
        if (phase == Phase.Intervention && seenMessage == view.message.id && !view.me.messageDisplayed)
        {
            string locale = seenLocale;
            Once(RoomCommand.MessageDisplayed, q =>
            {
                q.messageId = view.message.id;
                if (q is DisplayRequest display) display.locale = locale;
            });
        }
    }

    private int sceneFrame;

    /// <summary>An automatic receipt, once for each shared step.</summary>
    private void Once(string kind, Action<CommandRequest> fill = null)
    {
        if (sentConnection != Room.Connection) sentOnce.Clear();
        sentConnection = Room.Connection;
        string key = RoomView.phaseId + "|" + kind;
        if (!Room.Busy && sentOnce.Add(key)) Room.Do(kind, fill);
    }

    private int sentConnection = -1;

    private void LoadScoredScene()
    {
        leavingScene = true;
        AbortSighting();
        session.ScenarioIndex = 0;
        SceneManager.LoadScene(session.Order[0]);
    }

    /// <summary>The room is over: no view, draft or answer of this turn stays on the device.</summary>
    private void EndLocalTurn()
    {
        if (phase == Phase.Complete) return;
        AbortSighting();
        ResetForm();
        draft.Clear();
        stopOpen = false;
        Go(Phase.Complete);
    }

    // ------------------------------------------------------------------ the snapshot
    private void ReadSnapshot(RoomSnapshot view)
    {
        if (view.board.has)
        {
            if (!boardSeen)
            {
                boardSeen = true;
                player = Room.Seat - 1; // bound here, once: practice always plays as its own first player
                wrongMap = !OnlineBoard.SameMap(view.board, scenario.Spec);
                if (wrongMap) return;
            }
            scenario.ShowOnline(OnlineBoard.ToView(view.board, scenario.CurrentScenario.scenarioName));
            game.ShowOnline(view.board, view.outcome.has ? OnlineBoard.ToOutcome(view.outcome) : null);
            hudView = null;
        }
        if (view.phaseId != followedPhase) draftUndo.Clear();
        showedSupportMessage = view.me.aiShown;
        provisional = view.provisional.has ? ToPlan(view.provisional.targets) : null;
        finalPlan = view.final.has ? ToPlan(view.final.targets) : null;
        finalShown = view.final.has ? view.final.targets : null;
        if (view.message.has)
        {
            WireMessage sent = view.message;
            interventionTitle = words => InLanguage(sent, words).label;
            interventionWords = words => InLanguage(sent, words).text;
        }
        if (Room.TakeDraftRefused())
        {
            draftUndo.Clear();
            Tell(() => Loc.T("online.stale", "The plan changed. Review it before locking."));
        }
        bool shared = view.phase == RoomPhase.Discuss || view.phase == RoomPhase.SupportWait || view.phase == RoomPhase.Message || view.phase == RoomPhase.Reconsider || view.phase == RoomPhase.Final;
        if (view.phaseId != followedPhase && view.phase == RoomPhase.Discuss) ClearDraft(); // the private proposal ends here
        followedPhase = view.phaseId;
        if (shared && !Room.DraftPending) ShowDraft(view.draft.targets);
    }

    /// <summary>
    /// The message in one language. The service sends every language of it; one of before Cedar 19 sends the language it has for
    /// this seat, and there the texts that this game holds itself can still follow a switch. An AI message then stays as it came.
    /// </summary>
    private static (string label, string text) InLanguage(WireMessage sent, Wording words)
    {
        WireText own = Array.Find(sent.variants ?? Array.Empty<WireText>(), each => each.locale == words.Language.Code);
        if (own != null) return (own.label, own.text);
        return sent.status switch
        {
            MessageStatus.Neutral => (words.T("ai.400", "Neutral message"), words.T("neutral.538", StudyProtocol.NeutralMessage)),
            MessageStatus.Unavailable => (words.T("ai.405", "Support unavailable"), words.T("ai.406", "No support message was shown. Continue with the team plan.")),
            _ => (sent.label, sent.text),
        };
    }

    private static List<ExpeditionAssignment> ToPlan(IEnumerable<string> targets) => targets.Select(id => new ExpeditionAssignment { targetNodeId = id, assignedGroups = 0 }).ToList();

    private void ClearDraft()
    {
        draft.Clear();
        liteRouteSlots.Clear();
    }

    /// <summary>The accepted team plan in the service's order. A route that stays keeps its number and colour.</summary>
    private void ShowDraft(string[] targets)
    {
        if (targets.SequenceEqual(DraftTargets)) return;
        foreach (string gone in liteRouteSlots.Keys.Where(id => !targets.Contains(id)).ToList()) liteRouteSlots.Remove(gone);
        draft.Clear();
        foreach (ExpeditionAssignment leg in ToPlan(targets))
        {
            if (!liteRouteSlots.ContainsKey(leg.targetNodeId)) liteRouteSlots[leg.targetNodeId] = NextRouteSlot();
            draft.Add(leg);
        }
        if (draft.Count > 0) confirmEmptyPlan = false;
    }

    // ------------------------------------------------------------------ the screen that fits the snapshot
    private Phase ScreenFor(RoomSnapshot view)
    {
        WireMe me = view.me;
        switch (view.phase)
        {
            case RoomPhase.Observe: return !me.begun ? Phase.Observe : LookScreen(me.look);
            case RoomPhase.Propose: return me.proposalSent ? Phase.Waiting : Phase.Initial;
            case RoomPhase.Discuss: return Phase.Discuss;
            case RoomPhase.SupportWait: return Phase.WaitForSupport;
            case RoomPhase.Message: return me.messageContinued ? Phase.Waiting : Phase.Intervention;
            case RoomPhase.Reconsider: return Phase.Reconsider;
            case RoomPhase.Final: return Phase.FinalPlan;
            case RoomPhase.PreOutcome: return me.preSent ? Phase.Waiting : Phase.PreOutcome;
            case RoomPhase.Result: return !me.resultContinued ? Phase.Result : me.postSent ? Phase.Waiting : Phase.PostOutcome;
            case RoomPhase.Complete: return Phase.Complete;
            default: return Phase.Waiting;
        }
    }

    private Phase LookScreen(WireLook look)
    {
        switch (look.state)
        {
            case LookState.Open: return Phase.TelescopeSelect;
            case LookState.Started:
            case LookState.Viewing:
                if (finishedLook == look.id) return Phase.TelescopeReport; // the service is still hearing about the end of the view
                // a running view cannot be opened a second time: without it, the service ends the look by its own clock
                return startedLook == look.id || look.state == LookState.Started ? Phase.TelescopeView : Phase.Waiting;
            case LookState.Reporting: return Phase.TelescopeReport;
            default: return Phase.Waiting; // answered, interrupted or nothing in range: the release waits for the others
        }
    }

    private void Follow(RoomSnapshot view)
    {
        Phase next = ScreenFor(view);
        if (next == phase)
        {
            if (next == Phase.TelescopeView && startedLook != view.me.look.id) StartGrantedLook(view.me.look);
            return;
        }
        switch (next)
        {
            case Phase.Observe:
                ClearDraft();
                roundRelease = null;
                finishedLook = startedLook = seenMessage = null;
                GetMapCamera()?.ResetView();
                Go(next);
                break;
            case Phase.TelescopeSelect:
                form = Phase.TelescopeSelect;
                ResetForm();
                GetMapCamera()?.ResetView();
                Go(next);
                break;
            case Phase.TelescopeView:
                StartGrantedLook(view.me.look);
                break;
            case Phase.TelescopeReport:
                AbortSighting(); // after a reload there is no view any more, only the open question about it
                OpenReport();
                break;
            case Phase.Waiting when view.phase == RoomPhase.Observe:
                AbortSighting();
                RecordLookInterrupted();
                ResetForm();
                GetMapCamera()?.ResetView();
                Go(next);
                if (view.me.look.state == LookState.Interrupted) Tell(() => Loc.T("online.lookLost", "Your look was interrupted and can’t be repeated. No number is asked."));
                break;
            case Phase.Initial:
                ReadRelease(view);
                form = Phase.Initial;
                ClearDraft();
                ResetForm();
                GetMapCamera()?.ResetView();
                Go(next);
                break;
            case Phase.Discuss:
                ReadRelease(view); // the release the proposals were made on, for a page that has just been loaded
                ResetForm();
                GetMapCamera()?.ResetView();
                Go(next);
                break;
            case Phase.PreOutcome:
            case Phase.PostOutcome:
                form = next;
                ResetForm();
                Go(next);
                break;
            case Phase.Result:
                ClearDraft();
                Go(next);
                break;
            case Phase.Complete:
                ResetForm();
                Go(next);
                Room.EndReports(); // the last screen has just been reported
                break;
            default:
                Go(next);
                break;
        }
        if (Room.TakeReloaded() && string.IsNullOrEmpty(error)) Tell(() => Loc.T("room.reloaded", "Your unsent answers may have been cleared."));
    }

    private void ReadRelease(RoomSnapshot view)
    {
        roundRelease = new ObservationRelease { Round = view.release.round };
        roundRelease.NewlyVerified.AddRange(view.release.confirmed);
    }

    // ------------------------------------------------------------------ this player's one look
    /// <summary>The service accepted the choice: now, and only once, the ordinary telescope view runs.</summary>
    private void StartGrantedLook(WireLook look)
    {
        Camera camera = Camera.main;
        TelescopeSite site = Lookout != null ? Lookout.Site(look.site) : null;
        startedLook = look.id;
        if (camera == null || site == null) { finishedLook = look.id; return; }
        NodeSelectionManager.Instance?.ClearSelection();
        sighting = TelescopeSighting.On(camera);
        sighting.Restored -= OnSightingRestored;
        sighting.Restored += OnSightingRestored;
        sighting.RealTime = true;
        sighting.Begin(Lookout, site, look.figures.Length, scenario.View().Get(look.site)?.SiteCost ?? 0);
        RecordLookStart(look.site, "system");
        sighting.StageChanged -= OnOnlineStage;
        sighting.StageChanged += OnOnlineStage;
        dialHeld = false;
        Go(Phase.TelescopeView);
    }

    private void OnOnlineStage(TelescopeSighting.Stage stage)
    {
        if (!OnlineScored || startedLook == null || RoomView == null || RoomView.phase != RoomPhase.Observe) return;
        string look = startedLook;
        if (stage == TelescopeSighting.Stage.Viewing) Room.Do(RoomCommand.ViewSettled, q => q.lookId = look);
        else if (stage == TelescopeSighting.Stage.FadingOut) Room.Do(RoomCommand.FinishLook, q => q.lookId = look);
    }

    /// <summary>The ten seconds are over on this screen, whatever the service still has to hear about them.</summary>
    private void FinishGrantedLook()
    {
        finishedLook = startedLook;
        OpenReport();
    }

    // ------------------------------------------------------------------ actions
    private bool TeamPlanStep => phase == Phase.Discuss || phase == Phase.Reconsider || phase == Phase.FinalPlan;
    /// <summary>The team plan has one editor, player 1. A private proposal and practice always belong to their player.</summary>
    private bool CanEditDraft => !OnlineScored || !TeamPlanStep || Room.Owner;
    private bool WatchesTeamPlan => OnlineScored && TeamPlanStep && !Room.Owner;

    /// <summary>What an online step still waits for before its button works. "" gives no reason beside the button.</summary>
    private string OnlineBlock
    {
        get
        {
            if (!OnlineScored) return null;
            if (Room.Busy) return "";
            if (!TeamPlanStep) return null;
            if (RoomView.paused) return ""; // the banner says whom everyone waits for
            return Room.DraftPending ? Loc.T("online.sync", "Updating plan…") : null;
        }
    }

    private void PressOnlineAction()
    {
        int revision = RoomView.draft.revision;
        switch (phase)
        {
            case Phase.Observe: Ask(RoomCommand.BeginRound); break;
            case Phase.TelescopeSelect:
                string site = SelectedSite;
                if (site != null && TelescopeBlockReason(site) == null) Ask(RoomCommand.BeginLook, q => q.site = site);
                break;
            case Phase.Initial: FinishInitialJudgment(); break;
            case Phase.Intervention:
                string shown = RoomView.message.id;
                Ask(RoomCommand.MessageContinue, q => q.messageId = shown);
                break;
            case Phase.Discuss when draft.Count == 0 && !confirmEmptyPlan:
            case Phase.FinalPlan when draft.Count == 0 && !confirmEmptyPlan:
                confirmEmptyPlan = true; // an empty plan is allowed, but never by accident
                Tell(null);
                RecordEmptyPrompt("shown", Pressed);
                break;
            case Phase.Discuss:
            case Phase.FinalPlan:
                bool empty = draft.Count == 0;
                if (empty) RecordEmptyPrompt("confirmed", Pressed);
                Ask(phase == Phase.Discuss ? RoomCommand.LockProvisional : RoomCommand.LockFinal, q => { q.draftRevision = revision; q.confirmEmpty = empty; });
                break;
            case Phase.Reconsider: Ask(RoomCommand.FinishReconsider, q => q.draftRevision = revision); break;
            case Phase.Result: Ask(RoomCommand.ResultContinue); break;
        }
    }

    private void Ask(string kind, Action<CommandRequest> fill = null)
    {
        if (Room.Busy) return;
        Tell(null);
        Room.Do(kind, fill, Answered);
    }

    /// <summary>A refusal changes nothing on the server. It explains itself here; the next snapshot corrects the screen.</summary>
    private void Answered(RoomReply reply)
    {
        if (reply.ok || this == null) return;
        switch (reply.error)
        {
            case RoomError.StalePhase:
            case RoomError.AlreadyDone:
            case RoomError.Closed:
            case RoomError.Paused:
                break; // the shared step has moved on, or stands still, and the screen shows it
            case RoomError.StaleDraft: Tell(() => Loc.T("online.stale", "The plan changed. Review it before locking.")); break;
            case RoomError.EmptyPlan: confirmEmptyPlan = true; break;
            case RoomError.OverBudget: Tell(PlanShortfall() ?? (() => Loc.T("flow.426", "This plan cannot be dispatched. Recheck the destinations."))); break;
            case RoomError.LookRefused: Tell(() => Loc.T("look.344", "This site cannot be observed now.")); break;
            case RoomError.Answers: Tell(() => MissingAnswerCue); break;
            default: Tell(() => Loc.T("online.refused", "That didn’t go through. Please try again.")); break;
        }
    }

    /// <summary>The finished form as the service checks it: the offered questions only, by ID and code.</summary>
    private WireAnswer[] FormAnswers() => survey.Submit("").Where(item => item.Shown).Select(item => new WireAnswer
    {
        id = item.Item.Id, code = item.Item.Kind == SurveyKind.Text ? "" : item.Code ?? "", text = item.Item.Kind == SurveyKind.Text ? item.Text ?? "" : "",
        changes = item.ChangeCount, firstMs = item.FirstResponseMs ?? -1,
    }).ToArray();

    /// <summary>The proposal, or a form: one action. The answers stay on screen until the service has accepted them.</summary>
    private void SubmitOnlineForm()
    {
        if (Room.Busy || !FormAnswered()) return;
        WireAnswer[] answers = FormAnswers();
        string[] targets = DraftTargets.ToArray();
        switch (phase)
        {
            case Phase.Initial: Ask(RoomCommand.SubmitProposal, q => { q.targets = targets; q.answers = answers; }); break;
            case Phase.PreOutcome: Ask(RoomCommand.SubmitPreOutcome, q => q.answers = answers); break;
            case Phase.PostOutcome: Ask(RoomCommand.SubmitPostOutcome, q => q.answers = answers); break;
        }
    }

    private void FinishOnlinePractice()
    {
        if (Room.Busy || RoomView.phase != RoomPhase.Practice || RoomView.me.practiceDone) return;
        draft.Clear();
        liteRouteSlots.Clear();
        Room.Do(RoomCommand.PracticeDone, null, Answered);
        Go(Phase.Waiting);
    }

    // ------------------------------------------------------------------ reports of this screen (recorded rooms only)
    private double screenSince, screenLost;
    private int screenRound;
    private string screenPhase = "";
    private bool OnlineRecorded => OnlineScored && RoomView != null && RoomView.recorded;

    /// <summary>One approved fact of this player's own screen, or null. The service checks and writes it; nothing is saved here.</summary>
    private WireEvent Report(string kind, string source = "system")
    {
        if (!OnlineRecorded || screenRound < 1) return null;
        var fact = new WireEvent { kind = kind, round = screenRound, phaseId = screenPhase, screen = PhaseCode(phase), source = source ?? "system", at = Ms(SessionClock - screenSince) };
        Room.Report(fact);
        return fact;
    }

    private void Report(string kind, string source, string action, string site = null)
    {
        WireEvent fact = Report(kind, source);
        if (fact == null) return;
        fact.action = action;
        if (site != null) fact.site = site;
    }

    private void ReportScreenLeft()
    {
        if (!OnlineScored) return;
        WireEvent fact = Report("seat_screen");
        if (fact != null)
        {
            fact.durationMs = fact.at;
            fact.pauseMs = Math.Min(fact.at, Ms(screenLost + (focusLostAt >= 0 ? SessionClock - Math.Max(focusLostAt, screenSince) : 0)));
        }
        screenRound = 0;
    }

    private void ReportScreenEntered()
    {
        if (!OnlineScored || RoomView == null) return;
        screenSince = SessionClock;
        screenLost = 0;
        screenRound = RoomView.round;
        screenPhase = RoomView.phaseId;
        if (phase == Phase.Complete) screenRound = 0;
    }

    private void ReportFocus(WireEvent fact, bool gesture)
    {
        if (fact == null || look == null) return;
        fact.site = look.Site;
        fact.lookId = startedLook ?? "";
        fact.focusStart = gesture ? look.GestureFrom : look.Start;
        fact.focusEnd = look.Last;
        fact.focusMin = gesture ? look.GestureMin : look.Min;
        fact.focusMax = gesture ? look.GestureMax : look.Max;
        fact.focusTravel = gesture ? look.GestureTravel : look.Travel;
        fact.adjustments = look.Adjustments;
        fact.reversals = gesture ? look.GestureReversals : look.Reversals;
    }
}
