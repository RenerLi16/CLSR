using System;
using System.Collections.Generic;
using System.Linq;

namespace CLSR.Simulation
{
    /// <summary>
    /// cedar_research_online_v2: one team's online game as a single server timeline. Columns that exist in
    /// cedar_research_v2 keep their meaning; the group "Online" is new. The room service writes it and the offline
    /// tools read it. Three players act at the same time here, so a player's row belongs to that player's own step and
    /// the durations of three players must never be added up as team time.
    /// </summary>
    public static class OnlineResearch
    {
        public const string Version = "cedar_research_online_v2", EarlierVersion = "cedar_research_online_v1";
        public const string Mode = "online_room";
        public static readonly ResearchTable Table = new ResearchTable(Version, BuildColumns(true), BuildEvents(true));
        /// <summary>Files from before the shared reports: private notes, and a release after the third proposal. Read only.</summary>
        public static readonly ResearchTable TableV1 = new ResearchTable(EarlierVersion, BuildColumns(false), BuildEvents(false));

        private static List<ResearchColumn> BuildColumns(bool reports)
        {
            var changed = new Dictionary<string, string>
            {
                ["schema_version"] = "Always " + (reports ? Version : EarlierVersion) + ".",
                ["session_id"] = "Random opaque ID of one team's game. Not related to the room code, a seat credential or the support service's game name.",
                ["condition"] = "Condition assigned by the server at the start: no_ai, direct_recommendation or constructive_dissent. Kept when support fails.",
                ["condition_source"] = "random or researcher_selected (server configuration). Never a player's choice.",
                ["session_mode"] = "Physical setting as configured by the researcher: in_person, remote or unknown. Playing online does not mean remote.",
                ["platform_class"] = "online_room: three devices and one room service.",
                ["build_version"] = "Build of the game that all three players used.",
                ["seq"] = "Order on the server's timeline, from 1 without gaps. session_id + seq is the row key.",
                ["elapsed_ms"] = "Milliseconds since session_start on the server's clock, also across a restart. For a row reported by a player's device it is the moment of receipt; see client_ms.",
                ["phase"] = "The shared step, or on a player's own row that player's screen.",
                ["phase_id"] = "One visit to one shared step.",
                ["player_slot"] = "Anonymous seat 1-3 of the player this row is about. Seats identify people only within a session. Blank for the team and the system.",
                ["event_source"] = "system for what the server decided. For a player's row, the control used: map, list, chip, button, keyboard or focus_wheel.",
                ["duration_ms"] = "phase_exit: the shared step on the server's clock, including interruptions. seat_screen, form_submit, look_finish: that player's own step. Three players overlap: do not add them up.",
                ["active_ms"] = "seat_screen: duration_ms minus time without window focus, as that device reported it. Does not prove attention.",
                ["pause_ms"] = "seat_screen and app_resume: time without window focus on that device.",
                ["suggested_ms"] = "The advisory time of the shared step. The same clock for all three.",
                ["continued_early"] = "phase_exit: the step ended before the suggested time.",
                ["first_action_ms"] = "First focus gesture after the view settled.",
                ["display_ms"] = "How long a message or preview was on this player's screen.",
                ["figures_rendered"] = "People drawn in this private view, as that device reported it. Not a reported count.",
                ["revision"] = "Team plan: the server's number of this accepted draft. Private draft: edits so far on that device.",
                ["action"] = "What was attempted. Team plan edits arrive as whole sets: update.",
                ["edit_count"] = "Accepted changes to the team's draft in this round so far.",
                ["ai_shown"] = "message_displayed and message_closed: a valid AI message was really on this player's screen. message_ready: such a message exists; that alone is not exposure.",
                ["message_label"] = "Exact heading in the language of this row's player. message_ready has the English one.",
                ["message_text"] = "Exact text in the language of this row's player. message_ready has the canonical English. It names sites by the labels players saw.",
                ["question_text"] = "The questionnaire's English wording. See locale for the language on screen.",
                ["response_label"] = "The questionnaire's English label of the chosen option.",
                ["main_analysis_eligible"] = "Study run, completed, three tutorials, four rounds, every required form, real clocks. A technical filter. Read review_reasons too.",
                ["practice_restarts"] = "Not collected online.",
            };
            var list = new List<ResearchColumn>();
            foreach (ResearchColumn column in (reports ? ResearchSchema.Table : ResearchSchema.TableV1).Columns)
            {
                if (column.Name == "escaped_fields") continue;
                list.Add(new ResearchColumn(column.Group, column.Name, column.Type, changed.TryGetValue(column.Name, out string about) ? about : column.About));
            }
            void Col(string name, ResearchType type, string about) => list.Add(new ResearchColumn("Online", name, type, about));
            Col("connection_mode", ResearchType.Code, "Always online_room. Keeps these files apart from single-device sessions.");
            Col("owner_slot", ResearchType.Integer, "Seat that edits and locks the team plan: always 1, the player who created the room. A click by the owner does not show whose idea it was.");
            Col("actor_role", ResearchType.Code, "owner or guest on a player's row.");
            Col("locale", ResearchType.Id, "Language of this player's screen: en or zh-Hans.");
            Col("seat_step_id", ResearchType.Id, "One player's own step, such as r2_p3_look.");
            Col("time_basis", ResearchType.Code, "server, or device for facts and durations reported by a player's own device.");
            Col("client_seq", ResearchType.Integer, "Number of a device report within its seat, from 1.");
            Col("client_ms", ResearchType.Integer, "Device report: milliseconds since that player's current screen opened, by that device's clock.");
            Col("wait_ms", ResearchType.Integer, "How long this player waited for teammates after finishing the step.");
            Col("overtime_ms", ResearchType.Integer, "phase_exit: time used after the advisory clock reached zero.");
            Col("disconnect_ms", ResearchType.Integer, "Time in which the shared game stood still because a player was not connected.");
            Col("interruption", ResearchType.Code, "connection, page_reload, look or server_restart.");
            Col("provider_result", ResearchType.Code, "message_ready: accepted, failed or not_requested. Separate from the assigned condition and from exposure.");
            Col("tutorials_completed", ResearchType.Integer, "session_complete: players who finished practice.");
            Col("telemetry_events", ResearchType.Integer, "telemetry_summary: device reports received from this seat.");
            Col("telemetry_complete", ResearchType.Flag, "telemetry_summary: no report is missing and the device sent its last one.");
            Col("review_flag", ResearchType.Flag, "session_complete: something happened that a researcher should look at before using the session.");
            Col("review_reasons", ResearchType.Json, "session_complete: codes of what happened, such as look_interrupted, page_reload, telemetry_incomplete, ai_unavailable, server_restart, long_pause.");
            list.Add(new ResearchColumn("Serialization", "escaped_fields", ResearchType.Json, "Text columns that got a leading apostrophe against spreadsheet formulas; remove one apostrophe to decode."));
            return list;
        }

        private static Dictionary<string, string> BuildEvents(bool reports)
        {
            Dictionary<string, string> events = BuildEvents();
            if (reports) return events;
            events.Remove("look_report");
            events["observations_released"] = "The round's private sightings were released together, after the third proposal.";
            return events;
        }

        private static Dictionary<string, string> BuildEvents() => new Dictionary<string, string>
        {
            ["session_start"] = "Three players are connected and practice begins. Always the first row (seq 1).",
            ["practice_start"] = "Practice opened for everyone. Nothing from inside practice is ever recorded.",
            ["practice_complete"] = "One player finished practice (duration_ms).",
            ["scenario_start"] = "The scored map opened for the team.",
            ["phase_enter"] = "A shared step began.",
            ["phase_exit"] = "A shared step ended: real duration, overtime, time stood still, and whether it ended early.",
            ["seat_ready"] = "One player's device showed the round's opening board.",
            ["seat_begin"] = "One player pressed Begin.",
            ["seat_wait"] = "One player waited for teammates after finishing the shared step (wait_ms).",
            ["seat_screen"] = "One player's device left a screen: duration, foreground time.",
            ["seat_disconnected"] = "One player's device was not heard from.",
            ["seat_reconnected"] = "That device came back, or its page was loaded again (interruption).",
            ["team_paused"] = "Shared steps, locks and clocks stood still.",
            ["team_resumed"] = "All three are back (disconnect_ms).",
            ["server_restart"] = "The room service restarted and continued this game.",
            ["app_pause"] = "A player's window lost focus.",
            ["app_resume"] = "It got focus back (pause_ms).",
            ["public_state"] = "Snapshot of everything public. status: round_open, after_release or after_result.",
            ["observations_released"] = "The round's sightings and answers were released together, once, after the third observation and before any proposal.",
            ["branch_update"] = "A branch's public total or observation progress changed.",
            ["branch_verified"] = "A branch total was confirmed for the first time.",
            ["branch_card"] = "A player opened, switched or closed a branch sign.",
            ["site_preview"] = "A player previewed a site's price for at least 0.3 s.",
            ["site_list"] = "A player opened or closed the site list.",
            ["help"] = "A player opened or closed Help.",
            ["map_view"] = "A player finished a map gesture.",
            ["action_blocked"] = "A player pressed the step's button while it was unavailable.",
            ["empty_plan_prompt"] = "The confirmation for sending no one. action: shown, confirmed, withdrawn.",
            ["look_select"] = "A player chose or changed a telescope target.",
            ["look_start"] = "The server accepted a player's single look this round.",
            ["look_settled"] = "The view was in place and the ten seconds began.",
            ["look_focus"] = "One finished focus gesture.",
            ["look_view"] = "What the device drew in the view, and the focus summary.",
            ["look_finish"] = "The look ended after its time and counts as completed.",
            ["look_report"] = "The player answered the count prompt after a completed look: report_status and, when submitted, reported_count exactly as entered. A look_finish without it, in a session that ended early, was still waiting for its answer.",
            ["look_skip"] = "There was no look. status: no_target when no site was in range, settled by the server. Up to shared_reports_v1 also skipped: the player gave the look up.",
            ["look_interrupted"] = "The look was used but its view was cut short or never confirmed. It counts as unfinished.",
            ["plan_edit"] = "Private stage: one change to a player's own draft. Team stage: one accepted draft of the owner.",
            ["plan_reject"] = "A change or lock that was refused.",
            ["proposal_submit"] = "A player's private proposal, exactly as submitted.",
            ["provisional_lock"] = "The team's plan before the message.",
            ["reconsider_done"] = "The team's draft when it left reconsideration.",
            ["final_lock"] = "The team's final plan.",
            ["message_requested"] = "The server asked the support service once.",
            ["message_ready"] = "What the pause would show: provider result, source and latency. Not exposure.",
            ["message_displayed"] = "The message was visibly drawn on this player's screen: exact label and text in that language.",
            ["message_closed"] = "This player continued from the message (display_ms).",
            ["form_open"] = "A private form was open to this player.",
            ["form_submit"] = "This player's form was accepted once (duration_ms).",
            ["survey_item"] = "One scheduled question at submission, shown or suppressed.",
            ["site_result"] = "A newly reached site and who was rescued there.",
            ["round_result"] = "The joint plan resolved, once for the team.",
            ["scenario_complete"] = "All four rounds and all forms are done.",
            ["telemetry_summary"] = "How complete one device's reports are.",
            ["session_complete"] = "The terminal row. session_status: completed, stopped, withdrawn or interrupted.",
        };

        /// <summary>
        /// The structure every online file must have, beyond <see cref="ResearchDataset.Validate"/>: a completed session
        /// has every required submission exactly once and in order, any other session only its first and last row.
        /// </summary>
        public static void Validate(IReadOnlyList<ResearchRow> rows)
        {
            ResearchDataset.Validate(rows);
            foreach (IGrouping<string, ResearchRow> session in rows.GroupBy(r => r.SessionId)) ValidateSession(session.Key, session.ToList());
        }

        private static void ValidateSession(string id, List<ResearchRow> rows)
        {
            ResearchDataException Bad(string what) => new ResearchDataException("Session " + id + ": " + what);
            string status = rows[0]["session_status"];
            foreach (ResearchRow row in rows)
                if (row["connection_mode"] != Mode || row["owner_slot"] != "1") throw Bad("a row does not say that it was played online.");
            if (status != "completed")
            {
                if (rows.Count != 2) throw Bad("a session that did not complete keeps more than its status.");
                return;
            }
            int Count(string type, int round = 0, int seat = 0) => rows.Count(r => r.EventType == type && (round == 0 || r["round"] == Text(round)) && (seat == 0 || r["player_slot"] == Text(seat)));
            int Forms(string form, int round, int seat) => rows.Count(r => r.EventType == "form_submit" && r["form_id"] == "r" + round + "_p" + seat + "_" + form);
            for (int seat = 1; seat <= StudyProtocol.Players; seat++)
                if (Count("practice_complete", 0, seat) != 1 || Count("telemetry_summary", 0, seat) != 1) throw Bad("seat " + seat + " lacks a tutorial or a telemetry summary.");
            for (int round = 1; round <= StudyProtocol.ScoredRounds; round++)
            {
                string at = " in round " + round + ".";
                foreach (string once in new[] { "observations_released", "provisional_lock", "message_ready", "reconsider_done", "final_lock", "round_result" })
                    if (Count(once, round) != 1) throw Bad(once + " is not there exactly once" + at);
                for (int seat = 1; seat <= StudyProtocol.Players; seat++)
                {
                    int looks = Count("look_finish", round, seat) + Count("look_skip", round, seat) + Count("look_interrupted", round, seat);
                    if (looks != 1) throw Bad("seat " + seat + " has " + looks + " finished looks" + at);
                    if (rows[0].Table != TableV1 && Count("look_report", round, seat) != Count("look_finish", round, seat)) throw Bad("seat " + seat + " has a completed look without one answer to its count prompt" + at);
                    if (Count("proposal_submit", round, seat) != 1 || Count("message_displayed", round, seat) != 1 || Count("message_closed", round, seat) != 1)
                        throw Bad("seat " + seat + " lacks a proposal or a message receipt" + at);
                    foreach (string form in new[] { "proposal", "pre_outcome", "post_outcome" })
                        if (Forms(form, round, seat) != 1) throw Bad("seat " + seat + " did not submit " + form + " exactly once" + at);
                }
                int At(string type) => rows.FindIndex(r => r.EventType == type && r["round"] == Text(round));
                int[] order = { At("observations_released"), At("provisional_lock"), At("message_ready"), At("reconsider_done"), At("final_lock"), At("round_result") };
                for (int i = 1; i < order.Length; i++) if (order[i] <= order[i - 1]) throw Bad("the team's steps are out of order" + at);
                if (rows[0].Table == TableV1)
                {
                    if (rows.FindLastIndex(r => r.EventType == "proposal_submit" && r["round"] == Text(round)) > order[0]) throw Bad("sightings were released before every proposal" + at);
                }
                else
                {
                    if (At("proposal_submit") < order[0]) throw Bad("a proposal came before the release" + at);
                    if (rows.FindLastIndex(r => r.EventType == "proposal_submit" && r["round"] == Text(round)) > order[1]) throw Bad("a proposal came after the provisional lock" + at);
                    if (rows.FindLastIndex(r => (r.EventType == "look_report" || r.EventType == "look_skip" || r.EventType == "look_interrupted") && r["round"] == Text(round)) > order[0])
                        throw Bad("an observation ended after the release" + at);
                }
                if (rows.FindLastIndex(r => r.EventType == "form_submit" && r["round"] == Text(round) && r["form_id"].EndsWith("_pre_outcome", StringComparison.Ordinal)) > order[5])
                    throw Bad("a result came before every rating" + at);
            }
        }

        private static string Text(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
