using System;
using System.Collections.Generic;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>How a column's cells are written. A blank cell always means "missing or not applicable".</summary>
    public enum ResearchType
    {
        /// <summary>A stable lower-case code from the data dictionary.</summary>
        Code,
        /// <summary>An opaque or public identifier (session, site, plan, phase…).</summary>
        Id,
        /// <summary>Words shown to or written by players, or build metadata. Spreadsheet-escaped when needed.</summary>
        Text,
        Integer,
        /// <summary>Decimal with a point, never a comma.</summary>
        Number,
        /// <summary>true or false.</summary>
        Flag,
        /// <summary>Compact JSON.</summary>
        Json,
    }

    public sealed class ResearchColumn
    {
        public ResearchColumn(string group, string name, ResearchType type, string about)
        {
            Group = group;
            Name = name;
            Type = type;
            About = about;
        }

        public string Group { get; }
        public string Name { get; }
        public ResearchType Type { get; }
        public string About { get; }
    }

    /// <summary>One versioned research file format: its columns in order and the events it accepts.</summary>
    public sealed class ResearchTable
    {
        private readonly Dictionary<string, int> index = new Dictionary<string, int>();

        public ResearchTable(string version, IReadOnlyList<ResearchColumn> columns, IReadOnlyDictionary<string, string> events)
        {
            Version = version;
            Columns = columns;
            Events = events;
            var names = new List<string>();
            foreach (ResearchColumn column in columns)
            {
                index.Add(column.Name, names.Count);
                names.Add(column.Name);
            }
            Header = names;
        }

        public string Version { get; }
        public IReadOnlyList<ResearchColumn> Columns { get; }
        public IReadOnlyDictionary<string, string> Events { get; }
        public IReadOnlyList<string> Header { get; }
        public int IndexOf(string column) => index.TryGetValue(column ?? "", out int i) ? i : -1;

        public string Dictionary(string title, string source)
        {
            var md = new StringBuilder("# ").Append(title).Append("\n\n");
            md.Append("Generated from `").Append(source).Append("`. Schema `").Append(Version).Append("`, ")
                .Append(Columns.Count).Append(" columns. A blank cell means missing or not applicable. Zero, `false` and `[]` are real values.\n\n");
            string group = null;
            foreach (ResearchColumn column in Columns)
            {
                if (column.Group != group)
                {
                    group = column.Group;
                    md.Append("\n## ").Append(group).Append("\n\n| Column | Type | Meaning |\n| --- | --- | --- |\n");
                }
                md.Append("| `").Append(column.Name).Append("` | ").Append(column.Type.ToString().ToLowerInvariant()).Append(" | ").Append(column.About).Append(" |\n");
            }
            md.Append("\n## Events\n\n| `event_type` | What the row records |\n| --- | --- |\n");
            foreach (KeyValuePair<string, string> entry in Events)
                md.Append("| `").Append(entry.Key).Append("` | ").Append(entry.Value).Append(" |\n");
            return md.ToString();
        }
    }

    /// <summary>
    /// The fixed header and event list of cedar_research_v2 (CEDAR_RESEARCH_CSV.md). A change needs a new version. The
    /// earlier v1 files stay readable through <see cref="TableV1"/>. They were recorded with private notes and with
    /// proposals before the release: a report column that v1 does not have was never asked, not skipped.
    /// </summary>
    public static class ResearchSchema
    {
        public const string Version = "cedar_research_v2", EarlierVersion = "cedar_research_v1";

        public static readonly IReadOnlyList<ResearchColumn> Columns = Build(true);
        public static readonly IReadOnlyList<string> Header = Names();
        private static readonly Dictionary<string, int> index = Index();

        public static int IndexOf(string column) => index.TryGetValue(column ?? "", out int i) ? i : -1;

        /// <summary>Event types and what each row records. The recorder refuses any other name.</summary>
        public static readonly IReadOnlyDictionary<string, string> Events = new Dictionary<string, string>
        {
            ["session_start"] = "Recording begins: configuration of the run. Always the first row (seq 1).",
            ["practice_start"] = "Guided practice opened. No detail from inside practice is ever recorded.",
            ["practice_complete"] = "Practice ended (status completed or skipped), with duration and restart count.",
            ["scenario_start"] = "The scored scenario opened: opening balance, carry limit and rounds.",
            ["phase_enter"] = "A scored screen or step began.",
            ["phase_exit"] = "The step ended: real duration, foreground time, suggested time and whether it ended early.",
            ["app_pause"] = "The window lost focus.",
            ["app_resume"] = "The window got focus back; pause_ms is the length of the interval.",
            ["public_state"] = "Snapshot of everything public. status: round_open, after_release or after_result.",
            ["observations_released"] = "The round's sightings and answers were released together, once, after the third observation and before the first private proposal. The after_release public_state before it holds the reports by site.",
            ["branch_update"] = "A branch's public total or observation progress changed.",
            ["branch_verified"] = "A branch total was confirmed for the first time.",
            ["branch_card"] = "A branch sign was opened, switched or closed. action: pin, switch, close.",
            ["site_preview"] = "A site's price was previewed for at least 0.3 s without changing the plan (display_ms).",
            ["site_list"] = "The destination list was opened or closed.",
            ["help"] = "Help was opened or closed (duration_ms on close).",
            ["map_view"] = "A finished map gesture. action: zoom_in, zoom_out, fit, pan.",
            ["action_blocked"] = "The step's main button was pressed while unavailable; nothing changed.",
            ["empty_plan_prompt"] = "The confirmation for sending no one. action: shown, confirmed, withdrawn.",
            ["look_select"] = "A telescope target was chosen or changed (accepted=false when out of range).",
            ["look_start"] = "The player's single look this round was committed.",
            ["look_settled"] = "The view reached full magnification and the ten seconds began.",
            ["look_focus"] = "One finished focus gesture (a drag, or a burst of wheel notches).",
            ["look_finish"] = "The look ended after its time: focus summary and people rendered in this view.",
            ["look_report"] = "The count prompt after a completed look was answered: report_status and, when submitted, reported_count exactly as entered.",
            ["look_skip"] = "There was no look. status: no_target when nothing was in range, settled by the rules. Up to shared_reports_v1 also skipped: the player gave the look up.",
            ["look_interrupted"] = "The look ended before its time.",
            ["plan_edit"] = "One real change to a draft. action: add, remove, undo_add, undo_remove.",
            ["plan_reject"] = "A change or lock that was refused; the plan before and after is identical.",
            ["proposal_submit"] = "A player's private proposal, exactly as submitted (an empty plan is a real choice).",
            ["provisional_lock"] = "The team's plan before the message.",
            ["reconsider_done"] = "The team's draft when it left the reconsideration step.",
            ["final_lock"] = "The team's final plan, before the ratings and the result.",
            ["message_requested"] = "A support message was requested. message_source says from where.",
            ["message_shown"] = "What the pause displayed: exact label and text, source, exposure and latency.",
            ["message_closed"] = "The team continued from the pause (display_ms).",
            ["form_open"] = "A private form was displayed.",
            ["form_submit"] = "The form was submitted once (duration_ms).",
            ["survey_item"] = "One scheduled question at submission, shown or suppressed.",
            ["site_result"] = "A newly reached site and who was rescued there.",
            ["round_result"] = "The joint plan resolved: spending, carry, expiry, sites and rescues.",
            ["scenario_complete"] = "The scored scenario finished, after the last private form.",
            ["session_complete"] = "The terminal row. session_status: completed, stopped, withdrawn or interrupted.",
        };

        /// <summary>The single-device format as a table. Online rooms have their own (cedar_research_online_v2).</summary>
        public static readonly ResearchTable Table = new ResearchTable(Version, Columns, Events);
        /// <summary>The earlier format, for reading old files. Nothing writes it any more, and the two are never mixed in one file.</summary>
        public static readonly ResearchTable TableV1 = new ResearchTable(EarlierVersion, Build(false), WithoutReports());

        /// <summary>The table a file belongs to by its header, or null.</summary>
        public static ResearchTable TableOf(IReadOnlyList<string> header)
        {
            foreach (ResearchTable table in new[] { Table, TableV1 })
            {
                bool same = header.Count == table.Header.Count;
                for (int i = 0; same && i < header.Count; i++) same = header[i] == table.Header[i];
                if (same) return table;
            }
            return null;
        }

        private static Dictionary<string, string> WithoutReports()
        {
            var events = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> entry in Events) if (entry.Key != "look_report") events.Add(entry.Key, entry.Value);
            events["observations_released"] = "The round's private sightings were released together as branch progress, after the third private proposal.";
            return events;
        }

        private static List<ResearchColumn> Build(bool reports)
        {
            var list = new List<ResearchColumn>();
            string group = "";
            void Group(string name) => group = name;
            void Col(string name, ResearchType type, string about) => list.Add(new ResearchColumn(group, name, type, about));
            const ResearchType code = ResearchType.Code, id = ResearchType.Id, text = ResearchType.Text, num = ResearchType.Integer,
                dec = ResearchType.Number, flag = ResearchType.Flag, json = ResearchType.Json;

            Group("Session");
            Col("schema_version", code, "Always " + (reports ? Version : EarlierVersion) + ".");
            Col("survey_version", code, "cedar_short_v4 or cedar_short_v4_extended: every offered question requires an answer. Earlier sessions have cedar_short_v3 or cedar_short_v2 (also _extended), where questions were optional. v2 has no proposal_reason answer telescope_observation.");
            Col("build_version", text, "Application version of the build.");
            Col("ruleset", code, "Rules and map of the scored run. cedar_four_round_v3 has no public branch number before confirmation. Earlier sessions have cedar_four_round_v2, with public estimates." + (reports ? " cedar_four_round_v5 is the default of new sessions: the same map with its own prices and placements, and the information rules of v3. cedar_four_round_v4_dev, with two other prices, and cedar_four_round_v5_dev, with the prices and placements of v5, are for development runs only." : ""));
            if (reports) Col("observation_protocol", code, "shared_reports_v2: every player with a site in range looks, and answers a completed look with a count or Unsure. Everything is released before the first private proposal. shared_reports_v1: the same order, but a look and a count could both be skipped. Compare sessions of the two with care.");
            Col("session_id", id, "Random opaque ID, new for every session. Not derived from a person, device or address.");
            Col("run_kind", code, "demonstration, automated, pilot or study, as set before the run.");
            Col("session_mode", code, "in_person, remote or unknown, as set before the run. Never inferred.");
            Col("condition", code, "Assigned condition: no_ai, direct_recommendation or constructive_dissent. Kept when support fails.");
            Col("condition_source", code, "random or researcher_selected.");
            Col("scenario_id", code, "Scored scenario, cedar_valley. Blank before it opens.");
            Col("scenario_index", num, "Position of the scenario in the session, from 1.");
            Col("pacing_mode", code, "advisory_timers_v1: clocks are suggestions.");
            Col("skip_timers", flag, "The reviewer shortcut that sets clocks to zero was on.");
            Col("platform_class", code, "editor, native or webgl.");

            Group("Event");
            Col("seq", num, "Order within the session, from 1 without gaps. session_id + seq is the row key.");
            Col("event_type", code, "See the event list.");
            Col("elapsed_ms", num, "Milliseconds since session_start on a monotonic clock.");
            Col("round", num, "Scored round 1–4. After a result it is still the round just resolved.");
            Col("phase", code, "The step on screen.");
            Col("phase_id", id, "One visit to one step.");
            Col("actor", code, "player, team or system.");
            Col("player_slot", num, "1–3, only for private turns. Slots identify people only within a session.");
            Col("event_source", code, "map, list, chip, button, keyboard, focus_wheel or system.");
            Col("status", code, "Event-specific outcome, see the event list.");
            Col("reason_code", code, "Why something was refused, skipped, suppressed or ended.");
            Col("from_phase", code, "phase_enter: the step before.");
            Col("to_phase", code, "phase_exit: the step after.");

            Group("Timing");
            Col("duration_ms", num, "Real elapsed time of the step, form, look, gesture or practice.");
            Col("active_ms", num, "duration_ms minus intervals without window focus. Does not prove attention.");
            Col("suggested_ms", num, "The advisory time shown for the step.");
            Col("first_action_ms", num, "From the start of the step to the first plan edit.");
            Col("last_edit_ms", num, "From the start of the step to the last plan edit.");
            Col("first_response_ms", num, "From the first display of a question to its first answer.");
            Col("display_ms", num, "How long a message or preview was on screen.");
            Col("latency_ms", num, "Wait for a requested support message.");
            Col("continued_early", flag, "The team moved on before the suggested time.");
            Col("pause_ms", num, "Time without window focus.");

            Group("Survey");
            Col("form_id", id, "One player's form in one round.");
            Col("question_id", code, "Stable item ID from the questionnaire.");
            Col("question_text", text, "Exact wording.");
            Col("question_order", num, "Position in the form, counting suppressed items.");
            Col("item_scope", code, "round or scenario.");
            Col("shown", flag, "The question was offered on screen.");
            Col("response_status", code, "answered, no_concerns, unable_to_judge or not_shown. Sessions up to cedar_short_v3 also have skipped, unanswered and declined.");
            Col("response_code", code, "Stable code of the chosen option.");
            Col("response_value", num, "1–5 for a rating. Blank for every other response.");
            Col("response_label", text, "Exact label chosen.");
            Col("response_text", text, "Final written answer.");
            Col("text_length", num, "Characters in the final written answer (UTF-16 units).");
            Col("change_count", num, "Selections changed after the first choice.");
            Col("skip_reason", code, "Why a question was not shown: neutral_condition or message_unavailable. Sessions up to cedar_short_v3 also have participant_skip.");

            Group("Knowledge");
            Col("site_id", id, "Stable site ID. On every Cedar four-round board since v3 players saw N1–N4 as A1–A4, W1–W4 as B1–B4, R1–R5 as C1–C5 and C1–C3 as D1–D3.");
            Col("branch_id", id, "Stable ID of the branch's first site. Shown names since cedar_four_round_v3: N1 Alpine Ridge, W1 Birch Woods, R1 Creek Road, C1 Drift Pass.");
            Col("local_cost", num, "The site's own public cost.");
            Col("route_cost", num, "Price of reaching the site alone from the committed map.");
            Col("branch_estimate", num, "Public branch total now. In cedar_four_round_v3 the confirmed total, blank while unknown. In cedar_four_round_v2 also the estimate.");
            Col("previous_estimate", num, "Public branch total before this event, blank when it was unknown.");
            Col("observed_count", num, "Distinct sites of the branch observed, as publicly shown.");
            Col("branch_size", num, "Sites in the branch.");
            Col("verified", flag, "The branch total is confirmed.");
            Col("first_verified_round", num, "Round in which it was confirmed.");
            Col("distinct_sightings", num, "Distinct sites observed by the team so far.");
            Col("duplicate_look", flag, "Another completed look had already covered this site.");
            Col("public_state_id", id, "The public snapshot in force.");
            Col("public_state_json", json, "The snapshot itself, on public_state rows only." + (reports ? " Under shared_reports_v2 each entry of a site's reports has values and unsure_count, the players who answered Unsure in that round. Entries without unsure_count are from shared_reports_v1, where empty values mean that nobody entered a number." : ""));

            Group("Telescope");
            Col("look_id", id, "One player's look in one round.");
            Col("look_limit_ms", num, "The fixed viewing time.");
            Col("focus_start", dec, "Focus distance in metres at the start of the look or gesture.");
            Col("focus_end", dec, "Focus distance at the end.");
            Col("focus_min", dec, "Nearest focus reached.");
            Col("focus_max", dec, "Farthest focus reached.");
            Col("focus_adjustments", num, "Finished focus gestures so far.");
            Col("focus_travel", dec, "Total focus movement in metres.");
            Col("focus_reversals", num, "Changes of direction.");
            Col("active_look_ms", num, "Viewing time with window focus.");
            Col("focus_input", code, "drag or wheel.");
            Col("figures_rendered", num, "People drawn in this private view. Not a player's reported count, and blank when nothing was seen.");
            if (reports)
            {
                Col("report_status", code, "submitted, unsure or no_opportunity, and under shared_reports_v1 report_skipped in place of unsure. Set on look_report, look_skip and look_interrupted rows. unsure: the player looked and could not give a reliable number. report_skipped: the player gave no number, for a reason that was not asked; it is not an unsure. no_opportunity: no look was completed, so no count was asked; status says no_target or interrupted. A blank elsewhere means that the row is not about a report.");
                Col("reported_count", num, "0–4, exactly as the player entered it, right or wrong. 0 is a real answer: the player saw nobody. Blank unless report_status is submitted.");
            }

            Group("Plan");
            Col("plan_id", id, "One draft: a player's proposal, or the team's plan for the round.");
            Col("plan_stage", code, "private, provisional, reconsidered or final.");
            Col("revision", num, "Real edits to this plan so far.");
            Col("action", code, "What was attempted.");
            Col("accepted", flag, "The change or lock took effect.");
            Col("targets_before", json, "Destinations before, in map order.");
            Col("targets_after", json, "Destinations after, in map order. [] is a deliberate empty plan.");
            Col("added_targets", json, "Destinations this event added.");
            Col("removed_targets", json, "Destinations this event removed.");
            Col("empty_plan", flag, "targets_after is empty.");
            Col("dispatch_count", num, "Number of destinations.");
            Col("cost_before", num, "Joint price before, shared trail once.");
            Col("plan_cost", num, "Joint price after.");
            Col("cost_delta", num, "plan_cost minus cost_before.");
            Col("points_available", num, "Team balance.");
            Col("shortfall", num, "Points missing for this plan.");
            Col("would_carry", num, "Points that would carry over if this plan were final.");
            Col("would_expire", num, "Points that would expire if this plan were final.");
            Col("paths_json", json, "Each destination's path from Camp, and every newly paid site once with its cost.");
            Col("edit_count", num, "Accepted edits in this stage.");
            Col("undo_count", num, "Of those, how many were undo.");

            Group("Message");
            Col("message_id", id, "One pause.");
            Col("message_source", code, "neutral, offline_sample, local_mock, local_simulation or openai.");
            Col("message_status", code, "shown, neutral or unavailable.");
            Col("ai_shown", flag, "A message labelled as AI was really displayed.");
            Col("message_label", text, "Exact heading displayed.");
            Col("message_text", text, "Exact text displayed. It names sites by the labels players saw.");
            Col("provider", text, "Provider name returned with the message.");
            Col("model", text, "Model name, when supplied.");
            Col("prompt_version", text, "Prompt version, when supplied." + (reports ? " It names the board, the rules text, the roles, the schema, the catalog and the planner." : ""));
            if (reports) Col("insight_id", code, "Which verified comparison the message was about, when supplied.");
            Col("failure_code", code, "Short sanitized reason when no message could be shown.");

            Group("Results");
            Col("grant", num, "Points granted for the round.");
            Col("carry_in", num, "Points carried in from the round before.");
            Col("points_spent", num, "Points charged.");
            Col("balance_after", num, "Balance after paying, before carry and the next grant.");
            Col("points_carried", num, "Points carried into the next round.");
            Col("points_expired", num, "Points lost to the carry limit.");
            Col("next_grant", num, "Grant that opens the next round. Blank after the last.");
            Col("unused_at_end", num, "Points left when the scenario ended.");
            Col("new_sites", json, "Sites reached for the first time.");
            Col("rescued_at_site", num, "People rescued at this site.");
            Col("rescued_round", num, "People rescued in this round.");
            Col("rescued_total", num, "People rescued so far.");
            Col("population", num, "Published total for the scenario (21).");
            Col("provisional_changed", flag, "The final destinations differ from the provisional ones.");
            Col("session_status", code, "completed, stopped, withdrawn or interrupted. On every row of the session.");
            Col("completed_rounds", num, "Scored rounds with a result.");
            Col("practice_restarts", num, "Times practice was restarted.");
            Col("main_analysis_eligible", flag, "Study run, completed, four rounds, practice completed, clocks not skipped. Same on every row.");

            Group("Serialization");
            Col("escaped_fields", json, "Text columns that got a leading apostrophe against spreadsheet formulas; remove one apostrophe to decode.");
            return list;
        }

        private static List<string> Names()
        {
            var names = new List<string>();
            foreach (ResearchColumn column in Columns) names.Add(column.Name);
            return names;
        }

        private static Dictionary<string, int> Index()
        {
            var map = new Dictionary<string, int>();
            for (int i = 0; i < Columns.Count; i++) map.Add(Columns[i].Name, i);
            return map;
        }

        /// <summary>The data dictionary shipped with the tools, generated so it cannot drift from the code.</summary>
        public static string Dictionary() => Table.Dictionary("Research CSV data dictionary", "Assets/Scripts/Core/ResearchSchema.cs");
    }
}
