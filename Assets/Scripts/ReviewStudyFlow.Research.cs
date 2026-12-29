using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CLSR.Presentation;
using CLSR.Simulation;
using UnityEngine;

// The private research record (cedar_research_v2). Every call sits at the source of one logical action,
// never in a redraw. It is off unless the researcher turns it on in Setup, it is separate from the event
// log, and nothing here talks to a network, a shared screen or the support service. Practice leaves only
// its start, end, duration and restart count.
public sealed partial class ReviewStudyFlow
{
    // ------------------------------------------------------------------ researcher settings (Setup, before the run)
    private static readonly string[] RunKinds = { ResearchSessionInfo.Demonstration, ResearchSessionInfo.Pilot, ResearchSessionInfo.Study };
    private static string[] RunKindLabels => new[] { Loc.T("record.315", "Demo"), Loc.T("record.316", "Pilot"), Loc.T("record.317", "Study") };
    private static readonly string[] SessionModes = { "unknown", "in_person", "remote" };
    private static string[] SessionModeLabels => new[] { Loc.T("record.318", "Not set"), Loc.T("record.319", "In person"), Loc.T("record.320", "Remote") };
    private bool recordResearch, extendedSurvey;
    private int runKind, sessionMode;

    private static ResearchStore researchStore;
    private static Func<string> researchWords;
    /// <summary>Why recording or saving does not work, for the researcher, in the language on screen.</summary>
    private static string researchProblem => researchWords?.Invoke();
    /// <summary>Finished sessions that are not in the dataset yet. They wait for another try.</summary>
    private static readonly List<ResearchRecorder> unsavedResearch = new List<ResearchRecorder>();
    private static int completedRounds;
    /// <summary>Scripted checks record as "automated", into their own folder.</summary>
    internal static string AutomatedResearchFolder;

    /// <summary>
    /// Editor and desktop builds. A browser build offers it only on the researcher's own computer: a page
    /// served from localhost and opened with ?research=1. A public address never shows the option.
    /// </summary>
    private static bool ResearchAvailable
    {
        get
        {
            if (Application.platform != RuntimePlatform.WebGLPlayer) return Application.isEditor || !Application.isMobilePlatform;
            return Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out Uri page) && page.IsLoopback &&
                page.Query.TrimStart('?').Split('&').Contains("research=1");
        }
    }

    private static bool ExportsByDownload => Application.platform == RuntimePlatform.WebGLPlayer;

    /// <summary>CLSR_RESEARCH_DIR, or -researchDir, or the application's own data folder. Never the project or the build.</summary>
    public static string ResearchFolder
    {
        get
        {
            if (AutomatedResearchFolder != null) return AutomatedResearchFolder;
            string chosen = Environment.GetEnvironmentVariable("CLSR_RESEARCH_DIR");
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-researchDir");
            if (at >= 0 && at + 1 < args.Length) chosen = args[at + 1];
            return string.IsNullOrWhiteSpace(chosen) ? Path.Combine(Application.persistentDataPath, "clsr-research") : chosen;
        }
    }

    private static bool Recording => session?.Research != null && !session.Research.Finished;

    private static bool OpenStore()
    {
        if (ExportsByDownload) return true;
        try
        {
            if (researchStore == null || researchStore.Folder != Path.GetFullPath(ResearchFolder))
                researchStore = new ResearchStore(ResearchFolder, Directory.GetParent(Application.dataPath).FullName);
            return true;
        }
        catch (ArgumentException problem) { researchWords = () => problem.Message; return false; }
    }

    /// <summary>
    /// Opens the record of a new session. False when recording was asked for and cannot work: a folder that is
    /// refused or not writable, or a dataset this version cannot read. The game must not start then.
    /// </summary>
    private bool StartResearch(string conditionSource)
    {
        completedRounds = 0;
        researchWords = null;
        if (!recordResearch || !ResearchAvailable) return true;
        if (session.Board != CedarBalance.Release && AutomatedResearchFolder == null && RunKinds[runKind] != ResearchSessionInfo.Demonstration)
        {
            bool candidate = session.Board == CedarBalance.Candidate;
            researchWords = () => candidate
                ? Loc.T("setup.candidateRecord", "The price candidate is for development. Record it only as a demo.")
                : Loc.T("setup.developmentRecord", "The development map is not the study map. Record it only as a demo.");
            return false;
        }
        if (!OpenStore()) return false;
        if (!ExportsByDownload)
        {
            if (File.Exists(researchStore.DatasetPath) && !Guard(() => researchStore.MergeIn(Array.Empty<ResearchRow>()))) return false;
            Guard(() => researchStore.RecoverStaged());
        }
        session.Research = new ResearchRecorder(new ResearchSessionInfo
        {
            RunKind = AutomatedResearchFolder != null ? ResearchSessionInfo.Automated : RunKinds[runKind],
            SessionMode = SessionModes[sessionMode],
            Condition = StudyProtocol.ConditionCode(session.Condition),
            ConditionSource = conditionSource,
            Ruleset = session.Board,
            SurveyVersion = CedarSurvey.Version(session.ExtendedSurvey),
            BuildVersion = Application.version,
            SkipTimers = session.SkipTimers,
            PlatformClass = Application.isEditor ? "editor" : Application.platform == RuntimePlatform.WebGLPlayer ? "webgl" : "native",
        });
        session.Research.Add("session_start", 0).Set("actor", "system").Set("event_source", "system");
        StageResearch(); // proves that the folder can be written
        return ExportsByDownload || researchProblem == null;
    }

    /// <summary>File trouble never stops the game; it is remembered and shown to the researcher.</summary>
    private static bool Guard(Action write)
    {
        try { write(); return true; }
        catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException || problem is ResearchDataException)
        {
            bool told = problem is ResearchDataException || problem is DatasetBusyException;
            researchWords = () => told ? problem.Message : Loc.T("hud.researchFallback", "The research folder could not be written.");
            Debug.LogWarning("Research CSV: " + problem.GetType().Name + " while saving. The session is kept for another try.");
            return false;
        }
    }

    private static void StageResearch()
    {
        if (session?.Research == null || ExportsByDownload) return;
        if (Guard(() => researchStore.Stage(session.Research))) researchWords = null;
    }

    // ------------------------------------------------------------------ rows
    private sealed class PhaseSpan
    {
        public string Id;
        public Phase Phase;
        public double Started, Lost;
        public int Round;
        public int? Slot, Suggested;
    }

    private PhaseSpan span;
    private int spanCount;
    private double focusLostAt = -1;

    private static string PhaseCode(Phase phase) => phase switch
    {
        Phase.Observe => "round_map",
        Phase.Handoff => "handoff",
        Phase.TelescopeSelect => "telescope_select",
        Phase.TelescopeView => "telescope_view",
        Phase.TelescopeReport => "telescope_report",
        Phase.Initial => "private_proposal",
        Phase.Discuss => "discussion",
        Phase.WaitForSupport => "message_wait",
        Phase.Intervention => "message",
        Phase.Reconsider => "reconsideration",
        Phase.FinalPlan => "final_plan",
        Phase.PreOutcome => "pre_outcome_form",
        Phase.Result => "result",
        Phase.PostOutcome => "post_outcome_form",
        Phase.ScenarioResult => "scenario_result",
        _ => phase.ToString().ToLowerInvariant(),
    };

    private static bool IsPrivate(Phase phase) => phase == Phase.TelescopeSelect || phase == Phase.TelescopeView || phase == Phase.TelescopeReport || phase == Phase.Initial ||
        phase == Phase.PreOutcome || phase == Phase.PostOutcome;

    private static long Ms(double seconds) => (long)Math.Round(Math.Max(0, seconds) * 1000);
    private double SpanSeconds => span == null ? 0 : SessionClock - span.Started;
    /// <summary>Time without window focus inside the current step, including an interval still running.</summary>
    private double SpanLost => span == null ? 0 : span.Lost + (focusLostAt >= 0 ? SessionClock - Math.Max(focusLostAt, span.Started) : 0);
    private static string Pressed => FrostUi.ByKeyboard ? "keyboard" : "button";

    /// <summary>One scored event with its context, or null when nothing is being recorded (or this is practice).</summary>
    /// <param name="moment">A shared moment between two screens ("release", "resolution"): belongs to no player.</param>
    private ResearchRow Record(string type, string source = "system", string moment = null)
    {
        if (!Recording || session.ScenarioIndex < 0) return null;
        bool own = moment == null && IsPrivate(phase);
        return session.Research.Add(type, SessionClock).Set("round", span?.Round ?? DisplayRound).Set("phase", moment ?? PhaseCode(phase)).Set("phase_id", span?.Id)
            .Set("actor", source == "system" ? "system" : own ? "player" : "team").Set("player_slot", own ? player + 1 : (int?)null).Set("event_source", source);
    }

    private void RecordSceneStart()
    {
        if (!Recording) return;
        if (InPractice)
        {
            if (session.PracticeRestarts == 0)
                session.Research.Add("practice_start", SessionClock).Set("actor", "system").Set("event_source", "system").Set("phase", "practice");
            return;
        }
        session.Research.ScenarioId = "cedar_valley";
        session.Research.ScenarioIndex = session.ScenarioIndex + 1;
        Record("scenario_start")?.Set("points_available", game.LogisticsRemaining).Set("grant", scenario.Spec.RoundGrants[0]).Set("population", ScoreOutOf);
        RecordPublicState("round_open");
        RecordPhaseEnter(phase);
    }

    private void RecordPracticeComplete()
    {
        if (!Recording) return;
        bool skipped = phase != Phase.PracticeResult;
        if (!skipped) session.Research.PracticeCompleted();
        session.Research.Add("practice_complete", SessionClock).Set("actor", "system").Set("event_source", "system").Set("phase", "practice")
            .Set("status", skipped ? "skipped" : "completed").Set("duration_ms", Ms(SessionClock - Math.Max(0, session.PracticeStartedAt)))
            .Set("practice_restarts", session.PracticeRestarts);
        StageResearch();
    }

    private void RecordPhaseExit(Phase next)
    {
        EndPreview();
        EndHelp(null);
        ReportScreenLeft();
        if (span != null)
        {
            long used = Ms(SpanSeconds), lost = Math.Min(used, Ms(SpanLost)); // whole milliseconds, so the three columns always add up
            Record("phase_exit")?.Set("round", span.Round).Set("player_slot", span.Slot).Set("to_phase", PhaseCode(next))
                .Set("duration_ms", used).Set("active_ms", used - lost).Set("pause_ms", lost).Set("suggested_ms", span.Suggested)
                .Set("continued_early", span.Suggested.HasValue && !session.SkipTimers ? used < span.Suggested : (bool?)null);
        }
        span = null;
    }

    private void RecordPhaseEnter(Phase previous)
    {
        zoomSource = null;
        draftTrack = null;
        ReportScreenEntered();
        if (!Recording || session.ScenarioIndex < 0) return;
        if (phase == Phase.Observe && game.CurrentDay != openRound) RecordPublicState("round_open");
        span = new PhaseSpan
        {
            Id = "ph" + ++spanCount, Phase = phase, Started = SessionClock, Round = DisplayRound,
            Slot = IsPrivate(phase) || phase == Phase.Handoff ? player + 1 : (int?)null,
            Suggested = phase == Phase.Discuss ? StudyProtocol.InitialDiscussionSeconds * 1000 : phase == Phase.Intervention ? StudyProtocol.InterventionReadingSeconds * 1000 :
                phase == Phase.Reconsider ? StudyProtocol.FurtherDiscussionSeconds * 1000 : (int?)null,
        };
        Record("phase_enter")?.Set("player_slot", span.Slot).Set("from_phase", previous == phase ? null : PhaseCode(previous)).Set("suggested_ms", span.Suggested);
        if (FormOf(phase) is SurveyForm which) Record("form_open")?.Set("form_id", FormId(which));
        StageResearch();
    }

    private void RecordAppFocus(bool focused)
    {
        if (session == null) return;
        if (!focused)
        {
            if (focusLostAt >= 0) return;
            focusLostAt = SessionClock;
            if (look != null && look.ViewStarted >= 0) look.LostAt = SessionClock;
            Record("app_pause");
            Report("app_pause");
            return;
        }
        if (focusLostAt < 0) return;
        double away = SessionClock - focusLostAt;
        if (span != null) span.Lost += SessionClock - Math.Max(focusLostAt, span.Started);
        if (look != null && look.LostAt >= 0) { look.Lost += SessionClock - look.LostAt; look.LostAt = -1; }
        screenLost += SessionClock - Math.Max(focusLostAt, screenSince);
        focusLostAt = -1;
        Record("app_resume")?.Set("pause_ms", Ms(away));
        if (Report("app_resume") is CLSR.Online.WireEvent back) back.pauseMs = Ms(away);
    }

    // ------------------------------------------------------------------ public information
    private int publicStates, openRound;
    private readonly Dictionary<string, (int? total, int observed)> lastBranches = new Dictionary<string, (int?, int)>();

    private void RecordPublicState(string status, string moment = null)
    {
        if (!Recording || session.ScenarioIndex < 0) return;
        PublicView view = scenario.View();
        if (status == "round_open") openRound = view.Day;
        session.Research.PublicStateId = "ps" + ++publicStates;
        Record("public_state", moment: moment)?.Set("status", status).Set("round", status == "round_open" ? view.Day : DisplayRound).Set("points_available", view.Pool)
            .Set("rescued_total", view.TotalRescued).Set("distinct_sightings", view.Nodes.Sum(n => n.BranchSitesObserved)).Set("public_state_json", ResearchFacts.PublicState(view));
        foreach (PublicNode root in view.Nodes.Where(n => n.BranchName != null))
        {
            (int? total, int observed) now = (root.BranchEstimate, root.BranchSitesObserved); // blank while unknown, never 0
            bool known = lastBranches.TryGetValue(root.Id, out (int? total, int observed) before);
            lastBranches[root.Id] = now;
            if (!known || before == now) continue;
            BranchColumns(Record("branch_update", moment: moment), root, before.total);
        }
    }

    private static ResearchRow BranchColumns(ResearchRow row, PublicNode root, int? previous) =>
        row?.Set("branch_id", root.Id).Set("branch_estimate", root.BranchEstimate).Set("previous_estimate", previous).Set("observed_count", root.BranchSitesObserved)
            .Set("branch_size", root.BranchSiteCount).Set("verified", root.BranchVerified);

    private void RecordRelease(ObservationRelease release)
    {
        if (!Recording) return;
        var before = new Dictionary<string, (int? total, int observed)>(lastBranches);
        RecordPublicState("after_release", "release");
        PublicView view = scenario.View();
        Record("observations_released", moment: "release")?.Set("distinct_sightings", scenario.Simulation.DistinctSightings).Set("observed_count", release.Completed);
        foreach (string id in release.NewlyVerified)
            BranchColumns(Record("branch_verified", moment: "release"), view.Get(id), before.TryGetValue(id, out var old) ? old.total : null)?.Set("first_verified_round", release.Round);
        StageResearch();
    }

    // ------------------------------------------------------------------ map and help
    private string previewLogged, previewSource;
    private double previewSince;
    private double helpSince = -1;
    private string zoomSource;
    private float zoomSeen, zoomMovedAt = -1f, zoomLogged;

    /// <summary>Called when the previewed site changes: closes the last preview, and keeps only deliberate ones.</summary>
    private void NotePreview(string site, string source)
    {
        if (site == previewLogged) return;
        EndPreview();
        previewLogged = site;
        previewSource = source;
        previewSince = SessionClock;
    }

    private void EndPreview()
    {
        string site = previewLogged;
        previewLogged = null;
        double shown = SessionClock - previewSince;
        if (site == null || shown < .3) return;
        if (Report("site_preview", previewSource) is CLSR.Online.WireEvent seen) { seen.site = site; seen.displayMs = Ms(shown); }
        if (!Recording) return;
        PublicView view = scenario.View();
        SiteColumns(Record("site_preview", previewSource), view, site)?.Set("display_ms", Ms(shown)).Set("cost_delta", ToggleDelta(view, site));
    }

    private ResearchRow SiteColumns(ResearchRow row, PublicView view, string site) =>
        row?.Set("site_id", site).Set("branch_id", scenario.Spec.BranchRootOf(site)).Set("local_cost", view.Get(site)?.SiteCost).Set("route_cost", view.StandalonePrice(site));

    private void RecordBranchCard(string action, string root, string source)
    {
        BranchColumns(Record("branch_card", source), HudView.Get(root), HudView.Get(root)?.BranchEstimate)?.Set("action", action);
        Report("branch_card", source, action, root);
    }

    private void RecordToggle(string type, bool open, string source)
    {
        Record(type, source)?.Set("action", open ? "open" : "close");
        Report(type, source, open ? "open" : "close");
    }

    private void EndHelp(string source)
    {
        if (helpSince < 0) return;
        Record("help", source ?? "system")?.Set("action", "close").Set("duration_ms", Ms(SessionClock - helpSince));
        if (Report("help", source ?? "system") is CLSR.Online.WireEvent closed) { closed.action = "close"; closed.durationMs = Ms(SessionClock - helpSince); }
        helpSince = -1;
    }

    private void RecordMapView(string action, string source)
    {
        Record("map_view", source)?.Set("action", action);
        Report("map_view", source, action);
    }

    /// <summary>One row per finished zoom gesture: recorded when the view has been still for a moment.</summary>
    private void TrackZoom()
    {
        GraphCameraFraming framing = GetMapCamera();
        if (framing == null) return;
        if (Mathf.Abs(framing.ZoomLevel - zoomSeen) > .001f) { zoomSeen = framing.ZoomLevel; zoomMovedAt = Time.unscaledTime; return; }
        if (zoomMovedAt < 0f || Time.unscaledTime - zoomMovedAt < .4f) return;
        zoomMovedAt = -1f;
        float from = zoomLogged;
        zoomLogged = zoomSeen;
        if (zoomSource == null || Mathf.Abs(zoomSeen - from) < .02f) return; // the screen's own reset is not a gesture
        RecordMapView(framing.IsDefaultView ? "fit" : zoomSeen > from ? "zoom_in" : "zoom_out", zoomSource);
        zoomSource = null;
    }

    private void RecordBlocked(string source)
    {
        if (OnlineRecorded) { ReportBlocked(source); return; }
        if (!Recording) return;
        if (phase == Phase.Discuss || phase == Phase.FinalPlan) { RecordPlanRefused("lock", "over_budget", source); return; }
        string site = SelectedSite;
        string reason = phase == Phase.WaitForSupport ? "message_pending" : phase != Phase.TelescopeSelect ? "unavailable" : site == null ? "no_site" : TelescopeReason(site);
        ResearchRow row = Record("action_blocked", source)?.Set("reason_code", reason).Set("accepted", false);
        if (phase == Phase.TelescopeSelect && site != null) SiteColumns(row, scenario.View(), site);
    }

    /// <summary>Online: the same reasons. A refused team lock is the service's to record.</summary>
    private void ReportBlocked(string source)
    {
        if (OnlineBlock != null) return; // only waiting for the server or for a teammate
        string site = phase == Phase.TelescopeSelect ? SelectedSite : null;
        if (!(Report("action_blocked", source) is CLSR.Online.WireEvent fact)) return;
        fact.site = site ?? "";
        fact.reason = TeamPlanStep ? "over_budget" : phase == Phase.WaitForSupport ? "message_pending" : phase != Phase.TelescopeSelect ? "unavailable" : site == null ? "no_site" : TelescopeReason(site) ?? "unavailable";
    }

    // ------------------------------------------------------------------ plans
    private sealed class DraftTrack
    {
        public string PlanId, Stage;
        public int Edits, Undos;
        public double First = -1, Last = -1;
    }

    private DraftTrack draftTrack;
    private readonly Dictionary<string, int> revisions = new Dictionary<string, int>();

    private DraftTrack Draft
    {
        get
        {
            if (draftTrack != null) return draftTrack;
            string stage = phase switch { Phase.Initial => "private", Phase.Discuss => "provisional", Phase.Reconsider => "reconsidered", _ => "final" };
            return draftTrack = new DraftTrack { Stage = stage, PlanId = "r" + (span?.Round ?? game.CurrentDay) + (stage == "private" ? "_p" + (player + 1) : "_team") };
        }
    }

    private ResearchRow PlanColumns(ResearchRow row, IEnumerable<string> before, IEnumerable<string> after)
    {
        if (row == null) return null;
        DraftTrack track = Draft;
        revisions.TryGetValue(track.PlanId, out int revision);
        return ResearchFacts.Plan(row, scenario.View(), before, after).Set("plan_id", track.PlanId).Set("plan_stage", track.Stage)
            .Set("revision", revision).Set("edit_count", track.Edits).Set("undo_count", track.Undos);
    }

    private void RecordPlanEdit(string action, string site, List<string> before, string source)
    {
        ReportPlan("plan_edit", action, "", source, site, before);
        if (!Recording || session.ScenarioIndex < 0) return;
        DraftTrack track = Draft;
        revisions.TryGetValue(track.PlanId, out int revision);
        revisions[track.PlanId] = revision + 1;
        track.Edits++;
        if (action.StartsWith("undo")) track.Undos++;
        track.Last = SpanSeconds;
        if (track.First < 0) track.First = track.Last;
        SiteColumns(PlanColumns(Record("plan_edit", source), before, DraftTargets), scenario.View(), site)?.Set("action", action).Set("accepted", true);
    }

    /// <summary>Online: this player's own proposal only. The team's plan is recorded from what the service accepted.</summary>
    private void ReportPlan(string kind, string action, string reason, string source, string site, IEnumerable<string> before)
    {
        if (phase != Phase.Initial || site == null || !(Report(kind, source) is CLSR.Online.WireEvent fact)) return;
        fact.action = action;
        fact.reason = reason;
        fact.site = site;
        fact.before = before.ToArray();
        fact.after = DraftTargets.ToArray();
    }

    private void RecordPlanRefused(string action, string reason, string source, string site = null)
    {
        ReportPlan("plan_reject", action, reason, source, site, DraftTargets);
        if (!Recording || session.ScenarioIndex < 0) return;
        ResearchRow row = PlanColumns(Record("plan_reject", source), DraftTargets, DraftTargets)?.Set("action", action).Set("accepted", false).Set("reason_code", reason);
        if (site != null) SiteColumns(row, scenario.View(), site);
    }

    private void RecordEmptyPrompt(string action, string source)
    {
        PlanColumns(Record("empty_plan_prompt", source), DraftTargets, DraftTargets)?.Set("action", action);
        Report("empty_plan_prompt", source, action);
    }

    /// <summary>An immutable copy of the plan at a submission or lock, with the step's own timing.</summary>
    private ResearchRow RecordLock(string type, string source)
    {
        if (!Recording || session.ScenarioIndex < 0) return null;
        DraftTrack track = Draft;
        double used = SpanSeconds;
        return PlanColumns(Record(type, source), DraftTargets, DraftTargets)?.Set("action", type == "proposal_submit" ? "submit" : type == "reconsider_done" ? "continue" : "lock")
            .Set("accepted", true).Set("duration_ms", Ms(used)).Set("active_ms", Ms(used - SpanLost)).Set("suggested_ms", span?.Suggested)
            .Set("first_action_ms", track.First < 0 ? (long?)null : Ms(track.First)).Set("last_edit_ms", track.Last < 0 ? (long?)null : Ms(track.Last));
    }

    private void RecordProposal() => RecordLock("proposal_submit", Pressed);

    // ------------------------------------------------------------------ telescope
    private sealed class LookTrack
    {
        public string Id, Site;
        public double Started, ViewStarted = -1, Lost, LostAt = -1, FirstFocus = -1;
        public float Start, Last, Min, Max, Travel;
        public int Adjustments, Reversals, Direction;
        // the gesture in progress
        public string Input;
        public double GestureStarted, GestureMoved;
        public float GestureFrom, GestureMin, GestureMax, GestureTravel;
        public int GestureReversals;
    }

    private LookTrack look;
    private string LookId => "r" + game.CurrentDay + "_p" + (player + 1) + "_look";

    private string TelescopeReason(string site) => !FourRounds ? null : scenario.CheckObservable(site) switch
    {
        ObservationError.None => null,
        ObservationError.AlreadyReached => "already_reached",
        ObservationError.OutOfRange => "out_of_range",
        ObservationError.NoView => "no_view",
        _ => "unavailable",
    };

    private void RecordLookSelect(string site, string source, bool changed)
    {
        string reason = Recording || OnlineRecorded ? TelescopeReason(site) : null;
        if (Report("look_select", source) is CLSR.Online.WireEvent fact)
        {
            fact.site = site;
            fact.action = changed ? "change" : "select";
            fact.accepted = reason == null ? 1 : 0;
            fact.reason = reason ?? "";
        }
        SiteColumns(Record("look_select", source), HudView, site)?.Set("look_id", LookId).Set("action", changed ? "change" : "select").Set("accepted", reason == null).Set("reason_code", reason);
    }

    private void RecordLookStart(string site, string source)
    {
        look = new LookTrack { Id = LookId, Site = site, Started = SessionClock };
        sighting.StageChanged -= OnSightingStage;
        sighting.StageChanged += OnSightingStage;
        look.Start = look.Last = look.Min = look.Max = sighting.FocusTarget;
        if (!Recording) return;
        RescueSimulation sim = scenario.Simulation;
        bool again = sim.WasScoped(site) || Enumerable.Range(0, player).Any(p => sim.SlotState(p) == ObservationSlot.Completed && sim.SlotSite(p) == site);
        LookColumns(Record("look_start", source))?.Set("duplicate_look", again).Set("focus_start", look.Start);
    }

    private ResearchRow LookColumns(ResearchRow row) =>
        SiteColumns(row, HudView, look.Site)?.Set("look_id", look.Id).Set("look_limit_ms", Ms(TelescopeOptics.ViewSeconds));

    private void OnSightingStage(TelescopeSighting.Stage stage)
    {
        if (look == null) return;
        if (stage == TelescopeSighting.Stage.Viewing)
        {
            look.ViewStarted = SessionClock;
            if (focusLostAt >= 0) look.LostAt = SessionClock;
            LookColumns(Record("look_settled"))?.Set("focus_start", look.Start).Set("duration_ms", Ms(SessionClock - look.Started));
        }
        else if (stage == TelescopeSighting.Stage.FadingOut) FinishLook();
    }

    private void FinishLook()
    {
        EndFocusGesture();
        if (look.LostAt >= 0) look.Lost += SessionClock - look.LostAt;
        double viewed = SessionClock - look.ViewStarted;
        if (Report("look_view") is CLSR.Online.WireEvent fact)
        {
            ReportFocus(fact, false);
            fact.durationMs = Ms(viewed);
            fact.pauseMs = Math.Min(fact.durationMs, Ms(look.Lost));
            fact.firstMs = look.FirstFocus < 0 ? -1 : Ms(look.FirstFocus);
            fact.figures = sighting.FiguresShown;
        }
        FocusSummary(LookColumns(Record("look_finish")))?.Set("status", "completed").Set("duration_ms", Ms(viewed)).Set("active_look_ms", Ms(viewed - look.Lost))
            .Set("figures_rendered", sighting.FiguresShown);
        look = null;
    }

    private ResearchRow FocusSummary(ResearchRow row) =>
        row?.Set("focus_start", look.Start).Set("focus_end", look.Last).Set("focus_min", look.Min).Set("focus_max", look.Max).Set("focus_adjustments", look.Adjustments)
            .Set("focus_travel", look.Travel).Set("focus_reversals", look.Reversals).Set("first_action_ms", look.FirstFocus < 0 ? (long?)null : Ms(look.FirstFocus));

    /// <summary>Nothing was in range. No player chose that.</summary>
    private void RecordNoTarget()
    {
        Record("look_skip", Pressed)?.Set("look_id", LookId).Set("status", "no_target").Set("reason_code", "no_target")
            .Set("report_status", ResearchFacts.ReportStatus(SightReport.None));
    }

    /// <summary>The answer to the count prompt, once, exactly as given. What the view really showed is on the look_finish row.</summary>
    private void RecordReport(string source)
    {
        if (!Recording) return;
        RescueSimulation sim = scenario.Simulation;
        SiteColumns(Record("look_report", source), HudView, sim.SlotSite(player))?.Set("look_id", LookId).Set("report_status", ResearchFacts.ReportStatus(sim.ReportState(player)))
            .Set("reported_count", sim.ReportedCount(player)).Set("duration_ms", Ms(SpanSeconds)).Set("active_ms", Ms(SpanSeconds - SpanLost));
        StageResearch();
    }

    private void RecordLookInterrupted()
    {
        if (look == null) return;
        EndFocusGesture();
        FocusSummary(LookColumns(Record("look_interrupted")))?.Set("status", "interrupted").Set("report_status", ResearchFacts.ReportStatus(SightReport.None))
            .Set("duration_ms", look.ViewStarted < 0 ? (long?)null : Ms(SessionClock - look.ViewStarted));
        look = null;
    }

    /// <summary>After each wheel movement. Notches close together count as one gesture; a drag lasts until release.</summary>
    private void NoteFocus(string input)
    {
        if (look == null || sighting == null) return;
        float now = sighting.FocusTarget, step = now - look.Last;
        if (Mathf.Abs(step) < 1e-4f) return;
        if (look.Input != null && look.Input != input) EndFocusGesture();
        if (look.Input == null)
        {
            look.Input = input;
            look.GestureStarted = SessionClock;
            look.GestureFrom = look.GestureMin = look.GestureMax = look.Last;
            look.GestureTravel = 0f;
            look.GestureReversals = 0;
            if (look.FirstFocus < 0) look.FirstFocus = SessionClock - look.ViewStarted;
        }
        int direction = step > 0f ? 1 : -1;
        if (look.Direction != 0 && direction != look.Direction) { look.Reversals++; look.GestureReversals++; }
        look.Direction = direction;
        look.Travel += Mathf.Abs(step);
        look.GestureTravel += Mathf.Abs(step);
        look.Last = now;
        look.Min = Mathf.Min(look.Min, now);
        look.Max = Mathf.Max(look.Max, now);
        look.GestureMin = Mathf.Min(look.GestureMin, now);
        look.GestureMax = Mathf.Max(look.GestureMax, now);
        look.GestureMoved = SessionClock;
    }

    private void EndIdleWheelGesture()
    {
        if (look != null && look.Input == "wheel" && SessionClock - look.GestureMoved > .35) EndFocusGesture();
    }

    private void EndFocusGesture()
    {
        if (look?.Input == null) return;
        look.Adjustments++;
        if (Report("look_focus", "focus_wheel") is CLSR.Online.WireEvent fact)
        {
            ReportFocus(fact, true);
            fact.firstMs = Ms(look.GestureStarted - look.ViewStarted);
            fact.durationMs = Ms(look.GestureMoved - look.GestureStarted);
        }
        LookColumns(Record("look_focus", "focus_wheel"))?.Set("focus_input", look.Input).Set("focus_start", look.GestureFrom).Set("focus_end", look.Last)
            .Set("focus_min", look.GestureMin).Set("focus_max", look.GestureMax).Set("focus_travel", look.GestureTravel).Set("focus_reversals", look.GestureReversals)
            .Set("focus_adjustments", look.Adjustments).Set("first_action_ms", Ms(look.GestureStarted - look.ViewStarted)).Set("duration_ms", Ms(look.GestureMoved - look.GestureStarted));
        look.Input = null;
    }

    // ------------------------------------------------------------------ message
    private string MessageId => "r" + game.CurrentDay + "_message";
    private double messageShownAt;

    private void RecordMessageRequested(string source = "local_mock") => Record("message_requested")?.Set("message_id", MessageId).Set("message_source", source);

    private void RecordMessage(string status, string source, string provider, string model, string promptVersion, double latency, string failure, string insight = null)
    {
        messageShownAt = SessionClock;
        Record("message_shown")?.Set("message_id", MessageId).Set("message_source", source).Set("message_status", status).Set("ai_shown", showedSupportMessage)
            .Set("message_label", interventionLabel).Set("message_text", message).Set("provider", provider).Set("model", model).Set("prompt_version", promptVersion)
            .Set("latency_ms", source != "neutral" && source != "offline_sample" ? Ms(latency) : (long?)null).Set("failure_code", ResearchFacts.Code(failure)).Set("insight_id", string.IsNullOrEmpty(insight) ? null : insight);
    }

    private void RecordMessageClosed() =>
        Record("message_closed", Pressed)?.Set("message_id", MessageId).Set("ai_shown", showedSupportMessage).Set("display_ms", Ms(SessionClock - messageShownAt))
            .Set("suggested_ms", span?.Suggested);

    // ------------------------------------------------------------------ private forms
    private string FormId(SurveyForm which) => "r" + DisplayRound + "_p" + (player + 1) + "_" + CedarSurvey.FormCode(which);

    /// <summary>One row per scheduled question, once, at submission and before the form is cleared. Practice records nothing.</summary>
    private void SubmitSurvey()
    {
        if (!(FormOf(phase) is SurveyForm which) || !Recording || session.ScenarioIndex < 0) return;
        string id = FormId(which);
        foreach (SurveyRecord item in survey.Submit(session.Condition == 1 ? "neutral_condition" : "message_unavailable"))
            Record("survey_item", Pressed)?.Set("form_id", id).Set("question_id", item.Item.Id).Set("question_text", item.Item.Text).Set("question_order", item.Order)
                .Set("item_scope", item.Item.Scope).Set("shown", item.Shown).Set("response_status", item.Status).Set("response_code", item.Code)
                .Set("response_value", item.Value).Set("response_label", item.Label).Set("response_text", item.Text).Set("text_length", item.TextLength)
                .Set("change_count", item.Shown ? item.ChangeCount : (int?)null).Set("first_response_ms", item.FirstResponseMs).Set("skip_reason", item.SkipReason);
        Record("form_submit", Pressed)?.Set("form_id", id).Set("duration_ms", Ms(SpanSeconds)).Set("active_ms", Ms(SpanSeconds - SpanLost));
        StageResearch();
    }

    // ------------------------------------------------------------------ outcome and end
    private void RecordRoundResult(DayOutcome outcome)
    {
        if (outcome == null || session == null || session.ScenarioIndex < 0) return;
        completedRounds = outcome.Day;
        if (!Recording) return;
        PublicView view = scenario.View();
        int grant = scenario.Spec.RoundGrants[outcome.Day - 1], before = game.TotalRescued - outcome.Rescued;
        ResearchRow Row(string type) => Record(type, moment: "resolution")?.Set("round", outcome.Day);
        foreach (string site in ResearchFacts.Order(view, outcome.NewSites))
        {
            int here = view.Get(site).RescuedHere ?? 0;
            before += here;
            Row("site_result")?.Set("site_id", site).Set("branch_id", scenario.Spec.BranchRootOf(site)).Set("local_cost", view.Get(site).SiteCost)
                .Set("rescued_at_site", here).Set("rescued_total", before);
        }
        List<string> sent = ResearchFacts.Order(view, outcome.Expeditions.Select(e => e.Target));
        Row("round_result")?.Set("plan_id", "r" + outcome.Day + "_team").Set("targets_after", sent).Set("empty_plan", sent.Count == 0).Set("dispatch_count", sent.Count)
            .Set("grant", grant).Set("carry_in", outcome.OpeningBalance - grant).Set("points_available", outcome.OpeningBalance).Set("points_spent", outcome.PointsSpent)
            .Set("balance_after", outcome.BalanceAfterDispatch).Set("points_carried", outcome.PointsCarried).Set("points_expired", outcome.PointsExpired)
            .Set("next_grant", outcome.GameOver ? (int?)null : outcome.PointsGranted).Set("unused_at_end", outcome.GameOver ? outcome.UnusedAtEnd : (int?)null)
            .Set("new_sites", ResearchFacts.Order(view, outcome.NewSites)).Set("rescued_round", outcome.Rescued).Set("rescued_total", game.TotalRescued)
            .Set("population", ScoreOutOf).Set("completed_rounds", outcome.Day);
        session.Research.PublicStateId = "ps" + ++publicStates;
        Row("public_state")?.Set("status", "after_result").Set("points_available", view.Pool).Set("rescued_total", view.TotalRescued)
            .Set("distinct_sightings", scenario.Simulation.DistinctSightings).Set("public_state_json", ResearchFacts.PublicState(view));
        StageResearch();
    }

    private void RecordScenarioComplete() =>
        Record("scenario_complete")?.Set("status", "completed").Set("rescued_total", game.TotalRescued).Set("population", ScoreOutOf).Set("completed_rounds", completedRounds)
            .Set("unused_at_end", game.LastOutcome?.UnusedAtEnd);

    /// <summary>Closes the record once and saves it. Anything but "completed" keeps only the session's status.</summary>
    private static void FinishResearch(string status, string reason)
    {
        if (!Recording) return;
        session.Research.Finish(status, reason, SessionClock, completedRounds, session.PracticeRestarts);
        unsavedResearch.Add(session.Research);
        if (!ExportsByDownload) SaveResearch();
    }

    /// <summary>Tries every waiting session. A session leaves the list only after a verified write.</summary>
    private static void SaveResearch()
    {
        if (!OpenStore()) return;
        researchWords = null;
        foreach (ResearchRecorder waiting in unsavedResearch.ToArray())
            if (Guard(() => researchStore.Commit(waiting))) unsavedResearch.Remove(waiting);
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern void ClsrDownloadText(string fileName, string text);
#else
    private static void ClsrDownloadText(string fileName, string text) { }
#endif

    /// <summary>Researcher's own browser only: hands every finished session of this tab to the browser as one file.</summary>
    private static void DownloadResearch()
    {
        var rows = new List<ResearchRow>();
        foreach (ResearchRecorder finished in unsavedResearch) rows = ResearchDataset.Merge(rows, finished.Rows).Rows;
        ClsrDownloadText(ResearchStore.DatasetName, ResearchCsv.Write(rows));
    }

    private void OnApplicationQuit() => FinishResearch("interrupted", "application_closed");

    // ------------------------------------------------------------------ what the screens say about saving
    private static bool SessionRecorded => session?.Research != null;

    private static string RecordingNotice => !SessionRecorded ? Loc.T("record.329", "Answers are not saved. Use made-up answers.") :
        session.Research.Info.RunKind == ResearchSessionInfo.Pilot || session.Research.Info.RunKind == ResearchSessionInfo.Study
            ? Loc.T("record.330", "Your answers are recorded for the research team.") : Loc.T("record.331", "Answers are recorded as a demonstration. Use made-up answers.");

    private bool savedAgain;
    /// <summary>A save that failed, or was just tried again: the only save news worth a line before the closing screen.</summary>
    private bool SaveNeedsAttention => SessionRecorded && !ExportsByDownload && (savedAgain || unsavedResearch.Contains(session.Research));

    /// <summary>On the closing screens: never "saved" before a verified write, and always a way to try again.</summary>
    private void DrawSaveState()
    {
        if (!SessionRecorded) { FrostUi.SecondaryText(Loc.T("record.332", "Answers were not saved.")); return; }
        bool waiting = unsavedResearch.Contains(session.Research);
        if (ExportsByDownload)
        {
            FrostUi.Status(Loc.T("record.333", "Research CSV is ready. Download it before you close or reload this tab."), FrostUi.Tone.Action);
            if (FrostUi.Button(Loc.T("record.334", "Download research CSV"))) DownloadResearch();
        }
        else if (waiting)
        {
            FrostUi.Status(Loc.T("hud.saveFault", "Research CSV not saved yet. {problem}", researchProblem), FrostUi.Tone.Warning);
            if (FrostUi.Button(Loc.T("setup.302", "Try saving again"))) { savedAgain = true; SaveResearch(); }
            FormAnchor("retry", FrostUi.LastButton);
        }
        else FrostUi.Status(session.Research.Status == "completed" ? Loc.T("record.336", "Research CSV saved on this computer.") : Loc.T("record.337", "This session's answers and plans were not kept."), FrostUi.Tone.Success);
    }

    // ------------------------------------------------------------------ stopping a recorded session
    private bool stopOpen;
    private double stopOpenedAt;

    private bool CanStop => OnlinePlay ? CanStopOnline : Recording && phase != Phase.TelescopeView && phase != Phase.Setup;

    /// <summary>An opaque page, so it can open from a private screen. The step underneath stays exactly as it was.</summary>
    private void DrawStopScreen()
    {
        FrostUi.EnsureHud();
        FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
        float s = FrostUi.S, w = Mathf.Min(520f * s, Screen.width - 32f), x = (Screen.width - w) * .5f;
        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect(x, Screen.height * .5f - 170f * s, w, 360f * s));
        FrostUi.Label(Loc.T("record.338", "End this session?"), FrostUi.QuietTitle);
        GUILayout.Space(FrostUi.Gap);
        FrostUi.BodyText(Loc.T("record.339", "Ending early removes this session's answers, plans and timings for all three players. Only the fact that it ended is kept."));
        GUILayout.Space(FrostUi.Gap);
        bool ready = SessionClock - stopOpenedAt > .4; // the press that opened the page never lands on a button here
        if (FrostUi.Button(Loc.T("record.340", "Keep playing"), FrostUi.Kind.Primary) && ready) stopOpen = false;
        if (FrostUi.Button(Loc.T("record.341", "A player withdraws")) && ready) StopSession("withdrawn", "participant_withdrew");
        if (FrostUi.Button(Loc.T("record.342", "Stop for another reason")) && ready) StopSession("stopped", "stopped_by_team");
        GUILayout.EndArea();
    }

    private void OpenStop()
    {
        stopOpen = true;
        stopOpenedAt = SessionClock;
        helpOpen = false;
        FrostUi.ResetFocus();
    }

    private void StopSession(string status, string reason)
    {
        stopOpen = false;
        FinishResearch(status, reason);
        CloseHistory();
        CancelStage5Request();
        ResetForm();
        draft.Clear();
        initialResponses.Clear();
        Go(Phase.Complete);
    }

    /// <summary>Small and out of the way on the hand-off page; the help panel has the same entry.</summary>
    private void DrawHandoffStop()
    {
        if (!CanStop) return;
        float s = FrostUi.S, h = Mathf.Max(32f, 32f * s), w = 130f * s, x = 18f * s;
        if (InPractice) x += (guideConfirming || session.SkipTimers ? 2 : 1) * 158f * s; // beside the practice controls, not under them
        // bottom left: the step's main button is at the bottom right, and a hurried second press there must not land here
        if (FrostUi.FlatButton(new Rect(x, Screen.height - 18f * s - h, w, h), Loc.T("help.129", "Stop session"), true, out _) && FormSettled) OpenStop();
    }
}
