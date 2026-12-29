using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Online;
using CLSR.Presentation;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    // The research record. Every method does nothing in an unrecorded room, where answers are checked and then forgotten.
    // Team events are written once by the server; device reports come through Events and are only what a screen really did.
    public sealed partial class Room
    {
        private const int MaxEventsPerSeat = 6000;
        private bool Recording => recorder != null;

        private void Flag(string reason) => recorder?.Flag(reason);

        // ------------------------------------------------------------------ start, shared steps
        private void RecordStart(long now)
        {
            if (!state.Recorded) return;
            state.Research = new ResearchState { SessionId = "s" + Secrets.Token(16), StartedAt = now };
            recorder = new OnlineRecorder(state);
            recorder.Add("session_start", now);
            recorder.Add("practice_start", now).Set("phase", "practice");
        }

        private void RecordScenarioStart(long now)
        {
            if (!Recording) return;
            state.Research.ScenarioOpen = true;
            recorder.Add("scenario_start", now).Set("points_available", core.Simulation.Pool).Set("grant", services.Board.Spec.RoundGrants[0]).Set("population", services.Board.Spec.TotalSurvivors);
        }

        private void RecordPhaseEnter(long now)
        {
            if (Recording && state.Round > 0 && state.Phase != RoomPhase.Complete) recorder.Team("phase_enter", now).Set("suggested_ms", state.Clock?.Duration);
        }

        private void RecordPhaseExit(long now)
        {
            if (!Recording || state.Round == 0 || state.Phase == RoomPhase.Practice || state.Phase == RoomPhase.Complete) return;
            long used = now - state.PhaseSince, played = Math.Max(0, used - state.PhasePausedMs);
            long? suggested = state.Clock?.Duration;
            recorder.Team("phase_exit", now).Set("duration_ms", used).Set("disconnect_ms", state.PhasePausedMs).Set("suggested_ms", suggested)
                .Set("overtime_ms", suggested.HasValue ? Math.Max(0, played - suggested.Value) : (long?)null)
                .Set("continued_early", suggested.HasValue && !state.SkipTimers ? played < suggested.Value : (bool?)null);
        }

        private void RecordWaits(long now)
        {
            foreach (Seat seat in state.Seats)
            {
                long since = seat.Now.WaitingSince;
                seat.Now.WaitingSince = 0;
                if (Recording && since > 0 && state.Round > 0) recorder.Player("seat_wait", now, seat).Set("wait_ms", now - since);
            }
        }

        private void RecordPractice(Seat seat, long now)
        {
            if (Recording) recorder.Player("practice_complete", now, seat).Set("phase", "practice").Set("status", "completed").Set("duration_ms", now - seat.PracticeSince);
        }

        private void RecordSeat(string type, Seat seat, long now)
        {
            if (Recording) recorder.Player(type, now, seat);
        }

        // ------------------------------------------------------------------ connection
        private void RecordLoss(Seat seat, long now)
        {
            if (!Recording) return;
            recorder.Player("seat_disconnected", now, seat).Set("interruption", "connection");
            if (!Paused) recorder.Team("team_paused", now);
        }

        private void RecordReturn(Seat seat, long now, string interruption)
        {
            if (!Recording) return;
            if (interruption == "page_reload") Flag("page_reload");
            recorder.Player("seat_reconnected", now, seat).Set("interruption", interruption).Set("disconnect_ms", seat.LostAt > 0 ? now - seat.LostAt : (long?)null);
        }

        private void RecordResume(long now, long stood)
        {
            if (!Recording) return;
            state.Research.PausedMs += stood;
            if (stood > 60_000) Flag("long_pause");
            recorder.Team("team_resumed", now).Set("disconnect_ms", stood);
        }

        private void RecordRestart(long now, long away)
        {
            if (!Recording) return;
            Flag("server_restart");
            state.Research.PausedMs += away;
            state.PhasePausedMs += away;
            recorder.Add("server_restart", now).Set("interruption", "server_restart").Set("disconnect_ms", away);
        }

        // ------------------------------------------------------------------ public information
        private void RecordPublicState(string status, long now)
        {
            if (!Recording) return;
            PublicView view = core.View();
            state.Research.PublicStateId = "ps" + ++state.Research.PublicStates;
            recorder.Add("public_state", now).Set("status", status).Set("points_available", view.Pool).Set("rescued_total", view.TotalRescued)
                .Set("distinct_sightings", core.Simulation.DistinctSightings).Set("public_state_json", ResearchFacts.PublicState(view));
            foreach (PublicNode root in view.Nodes.Where(n => n.BranchName != null))
            {
                bool known = state.Research.Branches.TryGetValue(root.Id, out BranchSeen before);
                var seen = new BranchSeen { Total = root.BranchEstimate ?? -1, Observed = root.BranchSitesObserved };
                state.Research.Branches[root.Id] = seen;
                if (!known || before.Total == seen.Total && before.Observed == seen.Observed) continue;
                Branch(recorder.Add("branch_update", now), root, before.Total);
            }
        }

        private static ResearchRow Branch(ResearchRow row, PublicNode root, int before) => row.Set("branch_id", root.Id).Set("branch_estimate", root.BranchEstimate)
            .Set("previous_estimate", before < 0 ? (int?)null : before).Set("observed_count", root.BranchSitesObserved).Set("branch_size", root.BranchSiteCount).Set("verified", root.BranchVerified);

        private void RecordRelease(ObservationRelease release, long now)
        {
            if (!Recording) return;
            recorder.Team("observations_released", now).Set("distinct_sightings", core.Simulation.DistinctSightings).Set("observed_count", release.Completed);
            Dictionary<string, BranchSeen> before = new(state.Research.Branches);
            RecordPublicState("after_release", now);
            PublicView view = core.View();
            foreach (string id in release.NewlyVerified)
                Branch(recorder.Add("branch_verified", now), view.Get(id), before.TryGetValue(id, out BranchSeen old) ? old.Total : -1).Set("first_verified_round", release.Round);
        }

        // ------------------------------------------------------------------ looks
        private ResearchRow Site(ResearchRow row, string site, int round)
        {
            row.Set("site_id", site).Set("branch_id", services.Board.Spec.BranchRootOf(site));
            if (core == null) return row; // a late report after the end: no board is left to price it
            PublicView view = core.ViewOf(round);
            return row.Set("local_cost", view.Get(site)?.SiteCost).Set("route_cost", view.StandalonePrice(site));
        }

        private string LookName(Seat seat) => "r" + state.Round + "_p" + seat.Number + "_look";

        private ResearchRow RecordLook(string type, Seat seat, long now)
        {
            if (!Recording) return null;
            string site = seat.Now.Look.Site;
            ResearchRow row = Site(recorder.Player(type, now, seat), site, state.Round).Set("phase", "telescope_view").Set("seat_step_id", LookName(seat)).Set("look_id", LookName(seat))
                .Set("look_limit_ms", (long)(TelescopeOptics.ViewSeconds * 1000));
            if (type == "look_start")
                row.Set("duplicate_look", core.Simulation.WasScoped(site) || state.Seats.Any(s => s != seat && s.Now.Look.State is LookState.Completed or LookState.Reporting && s.Now.Look.Site == site));
            return row;
        }

        /// <summary>Nothing was in range. No player chose that.</summary>
        private void RecordNoTarget(Seat seat, long now)
        {
            if (!Recording) return;
            recorder.Player("look_skip", now, seat).Set("phase", "telescope_select").Set("seat_step_id", LookName(seat)).Set("look_id", LookName(seat))
                .Set("status", "no_target").Set("reason_code", "no_target")
                .Set("report_status", ResearchFacts.ReportStatus(SightReport.None));
        }

        /// <summary>What the player entered, exactly. What the view drew is on that device's own look_view row.</summary>
        private void RecordLookReport(Seat seat, SightAnswer said, long now) =>
            RecordLook("look_report", seat, now)?.Set("phase", "telescope_report").Set("event_source", "button").Set("report_status", ResearchFacts.ReportStatus(said.Report))
                .Set("reported_count", said.Number).Set("duration_ms", now - seat.Now.Look.ReportSince);

        private void RecordLookInterrupted(Seat seat, string why, long now)
        {
            if (!Recording) return;
            RecordLook("look_interrupted", seat, now).Set("status", "interrupted").Set("interruption", why).Set("report_status", ResearchFacts.ReportStatus(SightReport.None));
        }

        // ------------------------------------------------------------------ plans
        private ResearchRow Plan(ResearchRow row, string plan, string stage, IEnumerable<string> before, IEnumerable<string> after) =>
            ResearchFacts.Plan(row, core.ViewOf(state.Round), before, after).Set("plan_id", "r" + state.Round + "_" + plan).Set("plan_stage", stage);

        private void RecordProposal(Seat seat, List<string> targets, long now)
        {
            if (Recording) Plan(recorder.Player("proposal_submit", now, seat), "p" + seat.Number, "private", targets, targets).Set("phase", "private_proposal").Set("event_source", "button")
                .Set("action", "submit").Set("accepted", true).Set("duration_ms", now - seat.Now.FormSince);
        }

        private string TeamStage => state.Phase switch { RoomPhase.Discuss => "provisional", RoomPhase.Reconsider => "reconsidered", _ => "final" };

        private void RecordDraft(List<string> before, List<string> after, long now)
        {
            if (Recording) Plan(recorder.Player("plan_edit", now, SeatOf(1)).Set("actor", "team"), "team", TeamStage, before, after).Set("action", "update").Set("accepted", true)
                .Set("revision", state.Draft.Revision).Set("edit_count", state.Draft.Edits);
        }

        private ResearchRow RecordTeamPlan(string type, string stage, List<string> targets, long now) =>
            !Recording ? null : Plan(recorder.Player(type, now, SeatOf(1)).Set("actor", "team"), "team", stage, targets, targets).Set("event_source", "button")
                .Set("action", type == "reconsider_done" ? "continue" : "lock").Set("accepted", true).Set("revision", state.Draft.Revision).Set("edit_count", state.Draft.Edits)
                .Set("duration_ms", now - state.PhaseSince).Set("disconnect_ms", state.PhasePausedMs).Set("suggested_ms", state.Clock?.Duration);

        private void RecordRefusedLock(string reason, long now)
        {
            if (!Recording) return;
            dirty = true;
            Plan(recorder.Player("plan_reject", now, SeatOf(1)).Set("actor", "team"), "team", TeamStage, state.Draft.Targets, state.Draft.Targets).Set("action", "lock").Set("accepted", false).Set("reason_code", reason);
        }

        // ------------------------------------------------------------------ message
        private static string Source(string provider) => provider == SupportRoute.OpenAi ? "openai" : "local_simulation";

        private void RecordRequested(long now)
        {
            if (Recording) recorder.Add("message_requested", now).Set("message_id", "r" + state.Round + "_message").Set("message_source", Source(Options.AiProvider));
        }

        /// <summary>What the provider step produced. Nobody has seen anything yet.</summary>
        private void RecordPause(long now)
        {
            if (!Recording) return;
            Pause pause = state.Pause;
            var (label, text) = PauseText.Of(services.Board.WordsFor(Languages.English.Code), pause.Status, pause.Provider, pause.Texts.TryGetValue(Languages.English.Code, out string english) ? english : null);
            recorder.Add("message_ready", now).Set("message_id", pause.Id).Set("message_source", pause.Status == MessageStatus.Neutral ? "neutral" : Source(pause.Provider ?? Options.AiProvider))
                .Set("message_status", pause.Status).Set("ai_shown", pause.Status == MessageStatus.Shown).Set("message_label", label).Set("message_text", text).Set("provider", pause.Provider)
                .Set("model", pause.Model).Set("prompt_version", pause.PromptVersion).Set("latency_ms", pause.LatencyMs < 0 ? (long?)null : pause.LatencyMs).Set("failure_code", ResearchFacts.Code(pause.Failure)).Set("insight_id", pause.Insight)
                .Set("provider_result", pause.Status switch { MessageStatus.Shown => "accepted", MessageStatus.Neutral => "not_requested", _ => pause.Failure == "support_disabled" ? "not_requested" : "failed" });
        }

        /// <param name="locale">The language in which the message was first on this screen. A later choice does not change it.</param>
        private void RecordDisplayed(Seat seat, string locale, long now)
        {
            if (!Recording) return;
            var (label, text) = Shown(locale);
            recorder.Player("message_displayed", now, seat).Set("locale", locale).Set("message_id", state.Pause.Id).Set("message_status", state.Pause.Status).Set("ai_shown", seat.Now.AiShown)
                .Set("message_label", label).Set("message_text", text).Set("suggested_ms", state.Clock?.Duration);
        }

        private void RecordContinued(Seat seat, long now)
        {
            if (Recording) recorder.Player("message_closed", now, seat).Set("message_id", state.Pause.Id).Set("event_source", "button").Set("ai_shown", seat.Now.AiShown).Set("display_ms", now - seat.Now.DisplayedAt);
        }

        // ------------------------------------------------------------------ forms
        private string FormName(Seat seat, SurveyForm form) => "r" + state.Round + "_p" + seat.Number + "_" + CedarSurvey.FormCode(form);
        private static string FormScreen(SurveyForm form) => form switch { SurveyForm.Proposal => "private_proposal", SurveyForm.PreOutcome => "pre_outcome_form", _ => "post_outcome_form" };

        private void RecordFormOpen(Seat seat, SurveyForm form, long now)
        {
            if (Recording) recorder.Player("form_open", now, seat).Set("phase", FormScreen(form)).Set("form_id", FormName(seat, form)).Set("seat_step_id", FormName(seat, form));
        }

        private void RecordAnswers(Seat seat, SurveyForm form, List<SurveyRecord> answers, long now)
        {
            if (!Recording) return;
            string id = FormName(seat, form);
            foreach (SurveyRecord item in answers)
                recorder.Player("survey_item", now, seat).Set("phase", FormScreen(form)).Set("form_id", id).Set("seat_step_id", id).Set("question_id", item.Item.Id).Set("question_text", item.Item.Text)
                    .Set("question_order", item.Order).Set("item_scope", item.Item.Scope).Set("shown", item.Shown).Set("response_status", item.Status).Set("response_code", item.Code)
                    .Set("response_value", item.Value).Set("response_label", item.Label).Set("response_text", item.Text).Set("text_length", item.TextLength)
                    .Set("change_count", item.Shown ? item.ChangeCount : (int?)null).Set("first_response_ms", item.FirstResponseMs).Set("skip_reason", item.SkipReason);
            recorder.Player("form_submit", now, seat).Set("phase", FormScreen(form)).Set("event_source", "button").Set("form_id", id).Set("seat_step_id", id).Set("duration_ms", now - seat.Now.FormSince);
        }

        // ------------------------------------------------------------------ outcome and end
        private void RecordOutcome(DayOutcome outcome, long now)
        {
            if (!Recording) return;
            state.Research.CompletedRounds = outcome.Day;
            PublicView view = core.View();
            int grant = services.Board.Spec.RoundGrants[outcome.Day - 1], before = core.Simulation.TotalRescued - outcome.Rescued;
            foreach (string site in ResearchFacts.Order(view, outcome.NewSites))
            {
                int here = view.Get(site).RescuedHere ?? 0;
                before += here;
                recorder.Add("site_result", now).Set("site_id", site).Set("branch_id", services.Board.Spec.BranchRootOf(site)).Set("local_cost", view.Get(site).SiteCost).Set("rescued_at_site", here).Set("rescued_total", before);
            }
            List<string> sent = ResearchFacts.Order(view, outcome.Expeditions.Select(e => e.Target));
            recorder.Team("round_result", now).Set("plan_id", "r" + outcome.Day + "_team").Set("targets_after", sent).Set("empty_plan", sent.Count == 0).Set("dispatch_count", sent.Count)
                .Set("grant", grant).Set("carry_in", outcome.OpeningBalance - grant).Set("points_available", outcome.OpeningBalance).Set("points_spent", outcome.PointsSpent)
                .Set("balance_after", outcome.BalanceAfterDispatch).Set("points_carried", outcome.PointsCarried).Set("points_expired", outcome.PointsExpired)
                .Set("next_grant", outcome.GameOver ? (int?)null : outcome.PointsGranted).Set("unused_at_end", outcome.GameOver ? outcome.UnusedAtEnd : (int?)null)
                .Set("new_sites", ResearchFacts.Order(view, outcome.NewSites)).Set("rescued_round", outcome.Rescued).Set("rescued_total", core.Simulation.TotalRescued)
                .Set("population", services.Board.Spec.TotalSurvivors).Set("completed_rounds", outcome.Day);
            RecordPublicState("after_result", now);
        }

        private void RecordScenarioComplete(long now)
        {
            if (!Recording) return;
            recorder.Team("scenario_complete", now).Set("status", "completed").Set("rescued_total", core.Simulation.TotalRescued).Set("population", services.Board.Spec.TotalSurvivors)
                .Set("completed_rounds", state.Research.CompletedRounds).Set("unused_at_end", core.LastOutcome.UnusedAtEnd);
            state.Research.DrainEndsAt = now + Options.DrainSeconds * 1000L;
        }

        /// <summary>
        /// Once, after the last reports or the end of the short wait for them: the complete record is checked, read back
        /// and staged for delivery in the same transaction that removes the working rows.
        /// </summary>
        private void TickRecord(long now)
        {
            if (state.Phase != RoomPhase.Complete || !Recording) return;
            if (now < state.Research.DrainEndsAt && !state.Seats.All(s => s.EventsFinal)) return;
            dirty = true; // a failure from here on takes the added rows back
            foreach (Seat seat in state.Seats)
            {
                bool whole = seat.EventsFinal && seat.EventsDropped == 0 && seat.Reloads == 0;
                if (!whole) Flag("telemetry_incomplete");
                recorder.Player("telemetry_summary", now, seat).Set("telemetry_events", seat.EventSeq).Set("telemetry_complete", whole);
            }
            Stage(recorder.Finish("completed", "scenario_finished", now), true, now);
            state.Save = SaveState.Saving;
        }

        /// <summary>Withdrawn, stopped or interrupted: only the first and the last row remain of the session.</summary>
        private void RecordAbandoned(string reason, long now)
        {
            state.Save = state.Recorded ? SaveState.StatusOnly : SaveState.None;
            if (!Recording) return;
            var (status, code) = reason switch
            {
                CloseReason.Withdrawn => ("withdrawn", "participant_withdrew"),
                CloseReason.Stopped => ("stopped", "stopped_by_team"),
                _ => ("interrupted", "connection_timeout"),
            };
            Stage(recorder.Finish(status, code, now), false, now);
        }

        private void Stage(byte[] bytes, bool complete, long now)
        {
            dirty = true;
            ResearchState research = state.Research;
            string day = DateTimeOffset.FromUnixTimeMilliseconds(research.StartedAt).ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture);
            string kind = state.RunKind == ResearchSessionInfo.Automated ? "synthetic" : state.RunKind;
            change.Upload = new Upload
            {
                SessionId = research.SessionId, Key = Options.Prefix + "/" + kind + "/" + day + "/" + research.SessionId + ".csv", Bytes = bytes, Sha256 = Secrets.Sha256(bytes),
                Length = bytes.Length, Complete = complete, CreatedAt = now,
            };
            change.ReplaceRows = true;
            recorder = null; // the outbox holds the one final copy from here on
            state.Research = new ResearchState { SessionId = research.SessionId, StartedAt = research.StartedAt };
        }

        /// <summary>News from the delivery worker, for the closing screen only.</summary>
        public void Delivered(string sessionId, string status)
        {
            try
            {
                Act(_ =>
                {
                    if (state.Research?.SessionId != sessionId || state.Phase != RoomPhase.Complete || Recording) return true;
                    string save = status switch { Upload.Saved => SaveState.Saved, Upload.Failed or Upload.Quarantined => SaveState.Failed, _ => SaveState.Delayed };
                    dirty = save != state.Save;
                    state.Save = save;
                    return true;
                });
            }
            catch (Exception problem) when (problem is RoomRefusal or StoreException) { }
        }

        public string ResearchSession { get { lock (gate) return state.Research?.SessionId; } }

        // ------------------------------------------------------------------ device reports
        private static readonly HashSet<string> Screens = new()
        {
            "round_map", "telescope_select", "telescope_view", "telescope_report", "private_proposal", "discussion", "message_wait", "message", "reconsideration", "final_plan",
            "pre_outcome_form", "result", "post_outcome_form", "waiting",
        };
        private static readonly HashSet<string> Sources = new() { "", "map", "list", "chip", "button", "keyboard", "focus_wheel", "system" };
        private static readonly Dictionary<string, string[]> Actions = new()
        {
            ["branch_card"] = new[] { "pin", "switch", "close" }, ["site_list"] = new[] { "open", "close" }, ["help"] = new[] { "open", "close" },
            ["map_view"] = new[] { "zoom_in", "zoom_out", "fit", "pan" }, ["empty_plan_prompt"] = new[] { "shown", "confirmed", "withdrawn" },
            ["look_select"] = new[] { "select", "change" }, ["plan_edit"] = new[] { "add", "remove", "undo_add", "undo_remove" }, ["plan_reject"] = new[] { "add", "lock" },
        };
        private static readonly HashSet<string> Reasons = new() { "", "already_reached", "out_of_range", "no_view", "unavailable", "over_budget", "message_pending", "no_site" };

        /// <summary>
        /// Recorded rooms only. Reports are numbered by seat; the answer names the highest number received without a gap, and
        /// a repeated report is ignored. A report that is not on the list of approved facts is counted and dropped.
        /// </summary>
        public RoomReply Events(int number, EventsRequest q)
        {
            if ((q.events?.Length ?? 0) > RoomProtocol.MaxEventsPerBatch) throw new RoomRefusal(RoomError.Events);
            Act(now =>
            {
                Seat seat = Contact(number, q.lease, now);
                if (!Recording) throw new RoomRefusal(state.Recorded ? RoomError.Closed : RoomError.NotAllowed);
                foreach (WireEvent e in q.events ?? Array.Empty<WireEvent>())
                {
                    if (e == null) throw new RoomRefusal(RoomError.Events);
                    if (e.seq <= seat.EventSeq) continue;
                    if (e.seq != seat.EventSeq + 1) return true; // a gap: the device sends again from the number it is told
                    dirty = true;
                    seat.EventSeq++;
                    if (seat.EventSeq > MaxEventsPerSeat || !RecordReport(seat, e, now)) seat.EventsDropped++;
                }
                if (q.final && !seat.EventsFinal && state.Phase == RoomPhase.Complete) { dirty = true; seat.EventsFinal = true; }
                return true;
            });
            return Reply(number, false);
        }

        private bool RecordReport(Seat seat, WireEvent e, long now)
        {
            bool SiteOk(string site) => !string.IsNullOrEmpty(site) && site != ScenarioSpec.CampId && services.Board.Spec.Contains(site);
            bool Sites(string[] sites) => sites != null && sites.Length <= 16 && sites.All(SiteOk) && sites.Distinct().Count() == sites.Length;
            bool Time(long ms) => ms is >= -1 and <= MaxAnswerMs;
            bool Focus(float metres) => float.IsFinite(metres) && metres is >= -1f and <= 10_000f;
            if (e.round < 1 || e.round > Math.Max(1, state.Round) || !Screens.Contains(e.screen ?? "") || !Sources.Contains(e.source ?? "") || !Reasons.Contains(e.reason ?? "") || e.accepted is < -1 or > 1 ||
                !Time(e.at) || !Time(e.durationMs) || !Time(e.pauseMs) || !Time(e.displayMs) || !Time(e.firstMs) || e.adjustments is < -1 or > 100_000 || e.reversals is < -1 or > 100_000 ||
                e.figures is < -1 or > StandardRun.MaxSurvivorsPerSite || !new[] { e.focusStart, e.focusEnd, e.focusMin, e.focusMax, e.focusTravel }.All(Focus)) return false;
            if (Actions.TryGetValue(e.kind ?? "", out string[] allowed) != !string.IsNullOrEmpty(e.action) || allowed != null && !allowed.Contains(e.action)) return false;
            bool site = SiteOk(e.site);
            long? Ms(long value) => value < 0 ? null : value;
            double? Metres(float value) => value < 0f ? null : value;
            ResearchRow Row() => recorder.Player(e.kind, now, seat).Set("round", e.round).Set("phase", e.screen).Set("event_source", string.IsNullOrEmpty(e.source) ? "system" : e.source)
                .Set("time_basis", "device").Set("client_seq", e.seq).Set("client_ms", Ms(e.at)).Set("seat_step_id", "r" + e.round + "_p" + seat.Number + "_" + e.screen);
            string look = "r" + e.round + "_p" + seat.Number + "_look";
            switch (e.kind)
            {
                case "seat_screen":
                    if (e.durationMs < 0 || e.pauseMs > e.durationMs) return false;
                    long away = Math.Max(0, e.pauseMs);
                    Row().Set("duration_ms", e.durationMs).Set("pause_ms", away).Set("active_ms", e.durationMs - away);
                    return true;
                case "app_pause": Row(); return true;
                case "app_resume": Row().Set("pause_ms", Ms(e.pauseMs)); return true;
                case "site_preview":
                    if (!site || e.displayMs < 0) return false;
                    Site(Row(), e.site, e.round).Set("display_ms", e.displayMs);
                    return true;
                case "branch_card":
                    if (!site || services.Board.Spec.FindBranch(e.site) == null) return false;
                    Row().Set("action", e.action).Set("branch_id", e.site);
                    return true;
                case "site_list": Row().Set("action", e.action); return true;
                case "help": Row().Set("action", e.action).Set("duration_ms", Ms(e.durationMs)); return true;
                case "map_view": Row().Set("action", e.action); return true;
                case "action_blocked":
                    ResearchRow blocked = Row().Set("reason_code", e.reason).Set("accepted", false);
                    if (site) Site(blocked, e.site, e.round);
                    return true;
                case "empty_plan_prompt": Row().Set("action", e.action).Set("empty_plan", true); return true;
                case "look_select":
                    if (!site) return false;
                    Site(Row(), e.site, e.round).Set("look_id", look).Set("action", e.action).Set("accepted", e.accepted == 1).Set("reason_code", e.reason);
                    return true;
                case "look_focus":
                case "look_view":
                    if (!site || e.kind == "look_focus" && e.source != "focus_wheel") return false;
                    ResearchRow focus = Site(Row(), e.site, e.round).Set("look_id", look).Set("focus_start", Metres(e.focusStart)).Set("focus_end", Metres(e.focusEnd)).Set("focus_min", Metres(e.focusMin))
                        .Set("focus_max", Metres(e.focusMax)).Set("focus_travel", Metres(e.focusTravel)).Set("focus_reversals", e.reversals < 0 ? (int?)null : e.reversals)
                        .Set("focus_adjustments", e.adjustments < 0 ? (int?)null : e.adjustments).Set("first_action_ms", Ms(e.firstMs)).Set("duration_ms", Ms(e.durationMs));
                    if (e.kind == "look_view") focus.Set("figures_rendered", e.figures < 0 ? (int?)null : e.figures).Set("active_look_ms", e.durationMs < 0 ? (long?)null : e.durationMs - Math.Max(0, e.pauseMs));
                    return true;
                case "plan_edit":
                case "plan_reject":
                    // Only this player's own draft. The team's plan is written by the server from what it accepted.
                    if (core == null || e.screen != "private_proposal" || !site || !Sites(e.before) || !Sites(e.after)) return false;
                    ResearchRow plan = ResearchFacts.Plan(Row(), core.ViewOf(e.round), e.before, e.after).Set("plan_id", "r" + e.round + "_p" + seat.Number).Set("plan_stage", "private");
                    Site(plan, e.site, e.round).Set("action", e.action).Set("accepted", e.kind == "plan_edit").Set("reason_code", e.reason);
                    return true;
                default: return false;
            }
        }
    }
}
