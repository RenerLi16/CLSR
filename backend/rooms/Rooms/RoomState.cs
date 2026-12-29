using System.Collections.Generic;
using CLSR.Online;

namespace CLSR.Rooms
{
    /// <summary>
    /// Everything a room must remember across a restart, as plain data. It is written whole after every accepted
    /// action, encrypted when it goes to a disk. Hover, camera and unsent words never reach it.
    /// </summary>
    public sealed class RoomState
    {
        public string Id { get; set; }
        /// <summary>The invitation. Only while the room waits for players.</summary>
        public string Code { get; set; }
        public string Build { get; set; }
        /// <summary>The wire protocol and the board this game started with. A process with other ones ends the room, it never continues it.</summary>
        public string Protocol { get; set; }
        public string Board { get; set; }
        public string Phase { get; set; } = RoomPhase.Lobby;
        public string PhaseId { get; set; } = "lobby-1";
        public int Round { get; set; }
        /// <summary>Counts every shared phase, so that each has its own name.</summary>
        public int PhaseCount { get; set; } = 1;
        public long CreatedAt { get; set; }
        public long PhaseSince { get; set; }
        public long LobbyEndsAt { get; set; }
        public long StartedAt { get; set; }
        public long EndedAt { get; set; }
        public string CloseReason { get; set; } = "";

        // decided by the service at the start, never shown or accepted from a player
        public string Condition { get; set; }
        public string ConditionSource { get; set; }
        public bool Recorded { get; set; }
        public bool Extended { get; set; }
        public bool SkipTimers { get; set; }
        public string RunKind { get; set; }
        public string SessionMode { get; set; }

        public List<Seat> Seats { get; set; } = new() { new Seat { Number = 1 }, new Seat { Number = 2 }, new Seat { Number = 3 } };
        public long PausedAt { get; set; }
        /// <summary>How long the current shared phase has stood still so far.</summary>
        public long PhasePausedMs { get; set; }
        public bool Enrolled { get; set; }

        public string GameToken { get; set; }
        /// <summary>A support request may have left this service, so the support service may hold a routing record.</summary>
        public bool SupportOpened { get; set; }
        public bool SupportEndDue { get; set; }
        public List<CoreStep> Steps { get; set; } = new();
        public TeamDraft Draft { get; set; } = new();
        public List<string> Provisional { get; set; }
        public List<string> Final { get; set; }
        public List<string> Confirmed { get; set; } = new();
        public PhaseClock Clock { get; set; }
        public SupportJob Job { get; set; }
        public Pause Pause { get; set; }

        public ResearchState Research { get; set; }
        public string Save { get; set; } = SaveState.None;
        /// <summary>The common score, kept for the closing screen after everything else is gone.</summary>
        public WireBoard FinalBoard { get; set; }
        public WireOutcome FinalOutcome { get; set; }
    }

    public sealed class Seat
    {
        public int Number { get; set; }
        public string State { get; set; } = SeatState.Open;
        /// <summary>Digests only. The service cannot give a credential, a nonce or a lease back.</summary>
        public string Credential { get; set; }
        public string Admission { get; set; }
        public string Lease { get; set; }
        public string ResumeId { get; set; }
        /// <summary>The language this player reads now. It follows the picker and decides nothing about the game.</summary>
        public string Locale { get; set; } = "en";
        /// <summary>The newest choice of the present connection. An older one that arrives late is ignored.</summary>
        public long LocaleSeq { get; set; }
        public long AdmittedAt { get; set; }
        public long LostAt { get; set; }
        public long GraceEndsAt { get; set; }

        public bool PracticeDone { get; set; }
        public long PracticeSince { get; set; }
        public SeatRound Now { get; set; } = new();

        /// <summary>Highest research event received without a gap, and what this seat's record lacks.</summary>
        public int EventSeq { get; set; }
        public bool EventsFinal { get; set; }
        public int EventsDropped { get; set; }
        /// <summary>The last accepted commands, "id fingerprint", for exact repeats. The store keeps them all.</summary>
        public List<string> Receipts { get; set; } = new();
        public int Reloads { get; set; }
        public int Interruptions { get; set; }
    }

    /// <summary>One player's own progress in the current round. Replaced when the next round opens.</summary>
    public sealed class SeatRound
    {
        public bool SceneReady { get; set; }
        public bool Begun { get; set; }
        public Look Look { get; set; } = new();
        public long FormSince { get; set; }
        public bool ProposalSent { get; set; }
        public List<string> Proposal { get; set; }
        /// <summary>The support reason code. The answer itself is recorded or discarded at once.</summary>
        public string Reason { get; set; }
        public bool Displayed { get; set; }
        public long DisplayedAt { get; set; }
        public bool AiShown { get; set; }
        public bool Continued { get; set; }
        public bool PreSent { get; set; }
        public bool ResultContinued { get; set; }
        public bool PostSent { get; set; }
        /// <summary>When this player finished the current shared step and began to wait.</summary>
        public long WaitingSince { get; set; }
    }

    public sealed class Look
    {
        public string State { get; set; } = LookState.Open;
        public string Id { get; set; } = "";
        public string Site { get; set; } = "";
        public int Figures { get; set; }
        public long StartedAt { get; set; }
        public long ViewEndsAt { get; set; }
        public string Reason { get; set; }
        /// <summary>Reporting began: the view is over and its count prompt is open. The entered count itself is a step of the game.</summary>
        public long ReportSince { get; set; }

        /// <summary>This player's observation is over. A finished view with an open prompt is not.</summary>
        public bool Settled => State is LookState.Completed or LookState.NoTarget or LookState.Interrupted;
    }

    public sealed class TeamDraft
    {
        public int Revision { get; set; }
        public List<string> Targets { get; set; } = new();
        public int Edits { get; set; }
    }

    /// <summary>An advisory clock. While the roster is incomplete it holds the time that is left.</summary>
    public sealed class PhaseClock
    {
        public bool Running { get; set; }
        public long EndsAt { get; set; }
        public long Remaining { get; set; }
        public long Duration { get; set; }
    }

    /// <summary>The one support request of a round. pending → claimed (written before anything is sent) → done.</summary>
    public sealed class SupportJob
    {
        public const string Pending = "pending", Claimed = "claimed", Done = "done";
        public string Status { get; set; } = Pending;
        public string RequestId { get; set; }
        public string LockId { get; set; }
        public int Round { get; set; }
        /// <summary>Exactly what is sent. Removed as soon as the job is done.</summary>
        public string Payload { get; set; }
        public string PayloadDigest { get; set; }
        public long CreatedAt { get; set; }
        public long ClaimedAt { get; set; }
    }

    /// <summary>What everyone is shown in this round's pause, in every language it was checked in.</summary>
    public sealed class Pause
    {
        public string Id { get; set; }
        public string Status { get; set; }
        public string Provider { get; set; }
        public string Model { get; set; }
        public string PromptVersion { get; set; }
        public string Insight { get; set; }
        public string Failure { get; set; }
        public long LatencyMs { get; set; } = -1;
        /// <summary>The support service's own checked sentences, for the record.</summary>
        public Dictionary<string, string> Texts { get; set; } = new();
        /// <summary>The same selection in the words of the screens. Empty in a pause that an earlier version opened: then the sentences above are shown.</summary>
        public Dictionary<string, string> Shown { get; set; } = new();
    }

    public sealed class ResearchState
    {
        public string SessionId { get; set; }
        public long StartedAt { get; set; }
        public int Rows { get; set; }
        public long LastMs { get; set; }
        public int PublicStates { get; set; }
        public string PublicStateId { get; set; }
        public bool ScenarioOpen { get; set; }
        public Dictionary<string, BranchSeen> Branches { get; set; } = new();
        public List<string> Flags { get; set; } = new();
        public long PausedMs { get; set; }
        public long DrainEndsAt { get; set; }
        public int CompletedRounds { get; set; }
    }

    public sealed class BranchSeen
    {
        public int Total { get; set; } = -1;
        public int Observed { get; set; }
    }
}
