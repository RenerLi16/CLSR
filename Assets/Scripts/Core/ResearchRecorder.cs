using System;
using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>What a researcher chose before the run. Nothing here identifies a person or a device.</summary>
    public sealed class ResearchSessionInfo
    {
        public const string Demonstration = "demonstration", Automated = "automated", Pilot = "pilot", Study = "study";

        public string RunKind = Demonstration;
        public string SessionMode = "unknown";
        public string Condition = "";
        public string ConditionSource = "";
        public string SurveyVersion = CedarSurvey.StandardVersion;
        public string BuildVersion = "";
        public string Ruleset = StudyProtocol.StandardRuleset;
        public string PlatformClass = "";
        public bool SkipTimers;
        public int ScoredRounds = StudyProtocol.ScoredRounds;
    }

    /// <summary>
    /// The private research record of one session, kept apart from the public-safe event log. It accepts
    /// typed events only, never a scene, an answer dictionary or a request body. Time comes from the caller.
    /// </summary>
    public sealed class ResearchRecorder
    {
        private readonly ResearchSessionInfo info;
        private readonly List<ResearchRow> rows = new List<ResearchRow>();
        private long lastMs;
        private bool practiceCompleted;

        public ResearchRecorder(ResearchSessionInfo info, string sessionId = null)
        {
            this.info = info ?? throw new ArgumentNullException(nameof(info));
            SessionId = sessionId ?? "s" + Guid.NewGuid().ToString("N");
        }

        public string SessionId { get; }
        public ResearchSessionInfo Info => info;
        public IReadOnlyList<ResearchRow> Rows => rows;
        /// <summary>The snapshot later rows refer to. Set by the caller after each public_state row.</summary>
        public string PublicStateId { get; set; }
        public string ScenarioId { get; set; }
        public int? ScenarioIndex { get; set; }
        /// <summary>The terminal row is written; nothing can follow it.</summary>
        public bool Finished { get; private set; }
        public string Status { get; private set; } = "";

        /// <summary>Adds one event at a session time. Returns the row so the caller can fill its own columns.</summary>
        public ResearchRow Add(string type, double seconds)
        {
            if (Finished) throw new InvalidOperationException("The research session is already closed.");
            if (!ResearchSchema.Events.ContainsKey(type ?? "")) throw new ArgumentException("Unknown research event " + type + ".");
            if ((type == "session_start") != (rows.Count == 0)) throw new InvalidOperationException("session_start must come first, once.");
            lastMs = Math.Max(lastMs, (long)Math.Round(Math.Max(0, seconds) * 1000));
            var row = new ResearchRow();
            row.Set("schema_version", ResearchSchema.Version).Set("survey_version", info.SurveyVersion).Set("build_version", info.BuildVersion)
                .Set("ruleset", info.Ruleset).Set("observation_protocol", StudyProtocol.ObservationProtocol).Set("session_id", SessionId).Set("run_kind", info.RunKind).Set("session_mode", info.SessionMode)
                .Set("condition", info.Condition).Set("condition_source", info.ConditionSource)
                .Set("scenario_id", ScenarioId).Set("scenario_index", ScenarioIndex)
                .Set("pacing_mode", StudyProtocol.PacingMode).Set("skip_timers", info.SkipTimers).Set("platform_class", info.PlatformClass)
                .Set("seq", rows.Count + 1).Set("event_type", type).Set("elapsed_ms", lastMs).Set("public_state_id", PublicStateId);
            rows.Add(row);
            return row;
        }

        public void PracticeCompleted() => practiceCompleted = true;

        /// <summary>
        /// Ends the session once. Status and eligibility go on every row, earlier ones included. A session that
        /// did not complete keeps only its first and last row: configuration and status, no private content.
        /// </summary>
        public bool Finish(string status, string reason, double seconds, int completedRounds, int practiceRestarts)
        {
            if (Finished) return false;
            if (Array.IndexOf(ResearchDataset.Statuses, status) < 0) throw new ArgumentException("Unknown session status.");
            bool complete = status == "completed";
            if (!complete)
            {
                rows.RemoveRange(1, rows.Count - 1);
                PublicStateId = null;
            }
            Add("session_complete", seconds).Set("actor", "system").Set("event_source", "system").Set("status", status).Set("reason_code", reason)
                .Set("completed_rounds", completedRounds).Set("practice_restarts", practiceRestarts);
            // Ending is not enough: only a full study run with unskipped practice and real clocks qualifies.
            bool eligible = complete && info.RunKind == ResearchSessionInfo.Study && practiceCompleted && !info.SkipTimers &&
                completedRounds == info.ScoredRounds;
            foreach (ResearchRow row in rows) row.Set("session_status", status).Set("main_analysis_eligible", eligible);
            Finished = true;
            Status = status;
            return true;
        }

        public string ToCsv() => ResearchCsv.Write(rows);

        /// <summary>
        /// Rebuilds a session from its staged rows after a crash or a failed save. A staged file that already
        /// has its terminal row comes back whole; anything else comes back as an interrupted status record.
        /// </summary>
        public static List<ResearchRow> Recover(IReadOnlyList<ResearchRow> staged)
        {
            if (staged.Count == 0 || staged[0].EventType != "session_start") throw new ResearchDataException("A staged session has no first row.");
            if (staged[staged.Count - 1].EventType == "session_complete")
            {
                ResearchDataset.Validate(staged);
                return new List<ResearchRow>(staged);
            }
            ResearchRow first = staged[0], last = staged[staged.Count - 1];
            int rounds = 0;
            foreach (ResearchRow row in staged) if (row.EventType == "round_result") rounds++;
            var info = new ResearchSessionInfo
            {
                RunKind = first["run_kind"], SessionMode = first["session_mode"], Condition = first["condition"], ConditionSource = first["condition_source"],
                SurveyVersion = first["survey_version"], BuildVersion = first["build_version"], Ruleset = first["ruleset"],
                PlatformClass = first["platform_class"], SkipTimers = first["skip_timers"] == "true",
            };
            var closed = new ResearchRecorder(info, first.SessionId);
            closed.rows.Add(first);
            closed.lastMs = first.ElapsedMs;
            closed.Finish("interrupted", "not_closed", last.ElapsedMs / 1000.0, rounds, 0);
            return closed.rows;
        }
    }
}
