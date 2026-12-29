using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    /// <summary>
    /// The team's one record while a recorded game runs. Every row comes from an accepted server action or from an
    /// approved device report; nothing here can hold an unsent answer or a hidden population.
    /// </summary>
    public sealed class OnlineRecorder
    {
        private readonly RoomState room;
        private readonly List<ResearchRow> rows = new();
        private int stored;

        public OnlineRecorder(RoomState room) => this.room = room;

        public IReadOnlyList<ResearchRow> Rows => rows;
        private ResearchState Own => room.Research;

        /// <summary>Rows added since the last successful write, as CSV lines.</summary>
        public List<string> Unstored() => rows.Skip(stored).Select(row => ResearchCsv.Write(new[] { row }, OnlineResearch.Table, false)).ToList();
        public void MarkStored() => stored = rows.Count;

        public static OnlineRecorder Restore(RoomState room, IEnumerable<string> lines)
        {
            var recorder = new OnlineRecorder(room);
            var text = new StringBuilder(ResearchCsv.HeaderOf(OnlineResearch.Table)).Append('\n');
            foreach (string line in lines) text.Append(line);
            recorder.rows.AddRange(ResearchCsv.Read(text.ToString(), OnlineResearch.Table));
            recorder.stored = recorder.rows.Count;
            return recorder;
        }

        /// <summary>
        /// For a game that another version of this service recorded and this one ends: only its first row, written again in this
        /// format, so that closing it leaves the same two status rows as any other interrupted session.
        /// </summary>
        public static OnlineRecorder StatusOnly(RoomState room)
        {
            var recorder = new OnlineRecorder(room);
            ResearchState own = room.Research;
            room.Research = new ResearchState { SessionId = own.SessionId, StartedAt = own.StartedAt, CompletedRounds = own.CompletedRounds };
            recorder.Add("session_start", own.StartedAt);
            return recorder;
        }

        /// <summary>One event of the team or the system at a server time.</summary>
        public ResearchRow Add(string type, long now)
        {
            if (!OnlineResearch.Table.Events.ContainsKey(type)) throw new ArgumentException("Unknown research event " + type + ".");
            Own.LastMs = Math.Max(Own.LastMs, now - Own.StartedAt);
            var row = new ResearchRow(OnlineResearch.Table);
            row.Set("schema_version", OnlineResearch.Version).Set("survey_version", CedarSurvey.Version(room.Extended)).Set("build_version", room.Build)
                .Set("ruleset", room.Board).Set("observation_protocol", StudyProtocol.ObservationProtocol).Set("session_id", Own.SessionId).Set("run_kind", room.RunKind).Set("session_mode", room.SessionMode)
                .Set("condition", room.Condition).Set("condition_source", room.ConditionSource).Set("pacing_mode", StudyProtocol.PacingMode)
                .Set("skip_timers", room.SkipTimers).Set("platform_class", OnlineResearch.Mode).Set("connection_mode", OnlineResearch.Mode).Set("owner_slot", 1)
                .Set("seq", ++Own.Rows).Set("event_type", type).Set("elapsed_ms", Own.LastMs).Set("actor", "system").Set("event_source", "system").Set("time_basis", "server");
            if (Own.ScenarioOpen) row.Set("scenario_id", "cedar_valley").Set("scenario_index", 1).Set("public_state_id", Own.PublicStateId);
            if (room.Round > 0) row.Set("round", room.Round);
            row.Set("phase", PhaseCode(room.Phase)).Set("phase_id", room.PhaseId);
            rows.Add(row);
            return row;
        }

        public ResearchRow Team(string type, long now) => Add(type, now).Set("actor", "team");

        public ResearchRow Player(string type, long now, Seat seat) => Add(type, now).Set("actor", "player").Set("player_slot", seat.Number)
            .Set("actor_role", seat.Number == 1 ? "owner" : "guest").Set("locale", seat.Locale);

        private static string PhaseCode(string phase) => phase switch
        {
            CLSR.Online.RoomPhase.Opening => "round_map",
            CLSR.Online.RoomPhase.Observe => "observation",
            CLSR.Online.RoomPhase.Propose => "proposal_turns",
            CLSR.Online.RoomPhase.Discuss => "discussion",
            CLSR.Online.RoomPhase.SupportWait => "message_wait",
            CLSR.Online.RoomPhase.Reconsider => "reconsideration",
            CLSR.Online.RoomPhase.Final => "final_plan",
            CLSR.Online.RoomPhase.PreOutcome => "pre_outcome_form",
            _ => phase,
        };

        /// <summary>
        /// Closes the record. Anything but "completed" keeps only the first row and this one, with no trace of what
        /// happened in between. Returns the final bytes.
        /// </summary>
        public byte[] Finish(string status, string reason, long now)
        {
            bool complete = status == "completed";
            if (!complete)
            {
                rows.RemoveRange(1, rows.Count - 1);
                Own.Rows = 1;
                Own.PublicStateId = null;
                Own.ScenarioOpen = false;
                Own.Flags.Clear();
            }
            int tutorials = room.Seats.Count(s => s.PracticeDone);
            ResearchRow last = Add("session_complete", now).Set("status", status).Set("reason_code", reason).Set("completed_rounds", Own.CompletedRounds).Set("tutorials_completed", tutorials);
            if (complete) last.Set("review_flag", Own.Flags.Count > 0).Set("review_reasons", (IEnumerable<string>)Own.Flags.OrderBy(f => f, StringComparer.Ordinal).ToList());
            bool eligible = complete && room.RunKind == ResearchSessionInfo.Study && !room.SkipTimers && tutorials == StudyProtocol.Players && Own.CompletedRounds == StudyProtocol.ScoredRounds;
            foreach (ResearchRow row in rows) row.Set("session_status", status).Set("main_analysis_eligible", eligible);
            string text = ResearchCsv.Write(rows, OnlineResearch.Table);
            OnlineResearch.Validate(ResearchCsv.Read(text, OnlineResearch.Table)); // read back before anything is called final
            return new UTF8Encoding(false, true).GetBytes(text);
        }

        public void Flag(string reason)
        {
            if (!Own.Flags.Contains(reason)) Own.Flags.Add(reason);
        }
    }
}
