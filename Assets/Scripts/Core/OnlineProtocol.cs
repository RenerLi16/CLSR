using System;

namespace CLSR.Online
{
    // The messages between a game and the room service (backend/rooms). Both sides compile this file. Plain public
    // fields, because Unity's JsonUtility writes and reads nothing else: a number that is not public is -1, a missing
    // object has "has" = false. The service refuses unknown fields and values; see backend/rooms/docs/PROTOCOL.md.

    public static class RoomProtocol
    {
        /// <summary>Changes whenever an older game and a newer service would misunderstand each other.</summary>
        public const string Version = "clsr-rooms-3";
        public const string Base = "/rooms/v1";
        public const string Info = Base + "/info", Create = Base + "/create", Join = Base + "/join", Resume = Base + "/resume",
            Sync = Base + "/sync", Command = Base + "/command", Events = Base + "/events", Locale = Base + "/locale";
        public const int Seats = 3, CodeDigits = 6;
        /// <summary>The service answers an empty poll after this time; the game waits comfortably longer.</summary>
        public const int PollHoldSeconds = 8, PollTimeoutSeconds = 20, CommandTimeoutSeconds = 12;
        public const int MaxRequestBytes = 65536, MaxReplyBytes = 131072, MaxEventsPerBatch = 40;
    }

    /// <summary>The phase everyone shares.</summary>
    public static class RoomPhase
    {
        public const string Lobby = "lobby", Practice = "practice", Opening = "opening", Observe = "observe", Propose = "propose", Discuss = "discuss",
            SupportWait = "support_wait", Message = "message", Reconsider = "reconsider", Final = "final", PreOutcome = "pre_outcome",
            Result = "result", Complete = "complete", Closed = "closed";
    }

    /// <summary>skip_look existed up to clsr-rooms-2. It is named here only so that the service refuses it by name: a look cannot be skipped.</summary>
    public static class RoomCommand
    {
        public const string PracticeDone = "practice_done", SceneReady = "scene_ready", BeginRound = "begin_round", BeginLook = "begin_look",
            ViewSettled = "view_settled", FinishLook = "finish_look", SkipLook = "skip_look", SubmitReport = "submit_report", SubmitProposal = "submit_proposal",
            SetTeamDraft = "set_team_draft", LockProvisional = "lock_provisional", MessageDisplayed = "message_displayed",
            MessageContinue = "message_continue", FinishReconsider = "finish_reconsider", LockFinal = "lock_final",
            SubmitPreOutcome = "submit_pre_outcome", ResultContinue = "result_continue", SubmitPostOutcome = "submit_post_outcome",
            Leave = "leave", Withdraw = "withdraw";
    }

    public static class SeatState { public const string Open = "open", Joining = "joining", Connected = "connected", Reconnecting = "reconnecting"; }
    /// <summary>no_target: no site was in range when the round opened. The service settles that itself; nobody can choose it.</summary>
    public static class LookState { public const string Open = "open", Started = "started", Viewing = "viewing", Reporting = "reporting", Completed = "completed", NoTarget = "no_target", Interrupted = "interrupted"; }
    /// <summary>What a submit_report says. Any other word, and an empty one, is refused.</summary>
    public static class LookAnswer { public const string Count = "count", Unsure = "unsure"; }
    public static class MessageStatus { public const string Shown = "shown", Neutral = "neutral", Unavailable = "unavailable"; }
    /// <summary>What happens to the record, as every player may know it.</summary>
    public static class SaveState { public const string None = "none", Recording = "recording", Saving = "saving", Saved = "saved", Delayed = "delayed", Failed = "failed", StatusOnly = "status_only"; }
    public static class CloseReason { public const string Owner = "owner_closed", Expired = "expired", Interrupted = "interrupted", Withdrawn = "withdrawn", Stopped = "stopped"; }

    /// <summary>Every refusal the service sends. A game treats any other word as a failure of the connection.</summary>
    public static class RoomError
    {
        public const string BadRequest = "bad_request", Origin = "origin_denied", NotFound = "not_found", TooLarge = "too_large", Credential = "credential_invalid",
            Lease = "lease_replaced", RateLimited = "rate_limited", Version = "version_mismatch", Notice = "notice_changed", Denied = "join_denied",
            Enrollment = "enrollment_closed", Recording = "recording_unavailable", Unavailable = "service_unavailable", Closed = "room_closed",
            Paused = "paused", StalePhase = "stale_phase", StaleDraft = "stale_draft", NotOwner = "not_owner", NotAllowed = "not_allowed", AlreadyDone = "already_done",
            CommandReused = "command_reused", Plan = "invalid_plan", OverBudget = "over_budget", EmptyPlan = "confirm_empty", Answers = "invalid_answers",
            LookRefused = "look_refused", LookEarly = "look_early", NotDisplayed = "not_displayed", Events = "invalid_events";
    }

    /// <summary>A room code is six characters 0-9. It is never a number: leading zeros count.</summary>
    public static class RoomCode
    {
        /// <summary>The code without outer white space, or null unless it is exactly six ASCII digits.</summary>
        public static string Clean(string text)
        {
            string code = (text ?? "").Trim();
            return code.Length == RoomProtocol.CodeDigits && OnlyDigits(code) ? code : null;
        }

        public static bool OnlyDigits(string text)
        {
            foreach (char c in text) if (c < '0' || c > '9') return false;
            return true;
        }
    }

    // ------------------------------------------------------------------ requests
    [Serializable]
    public sealed class AdmissionRequest
    {
        public string protocol = "", build = "", locale = "";
        /// <summary>Random and private to this attempt. A repeated request with it finds the same seat again.</summary>
        public string admissionId = "";
        /// <summary>Which recording notice the player saw before pressing the button.</summary>
        public string notice = "";
        /// <summary>Join only.</summary>
        public string code = "";
        /// <summary>The board this build plays. A room of another board refuses the player before the game starts.</summary>
        public string board = "";
    }

    [Serializable]
    public sealed class ResumeRequest
    {
        public string protocol = "", build = "", locale = "", resumeId = "";
        /// <summary>The page was loaded again: unsent answers and a running view are gone.</summary>
        public bool fresh;
    }

    [Serializable]
    public sealed class SyncRequest
    {
        public string lease = "";
        public long cursor;
        public bool full;
        /// <summary>Only says that this device is still there (a tab in the background). Never carries a snapshot.</summary>
        public bool presence;
    }

    /// <summary>
    /// The language this player now reads. It changes no step, readiness or connection. A service that knows this request
    /// names the seat's language in every reply (<see cref="RoomReply.locale"/>); one that does not is never sent it.
    /// </summary>
    [Serializable]
    public sealed class LocaleRequest
    {
        public string lease = "", locale = "";
        /// <summary>Rises with every choice on one connection. A number that is not newer changes nothing.</summary>
        public long seq;
    }

    [Serializable]
    public sealed class WireAnswer
    {
        public string id = "", code = "", text = "";
        public int changes;
        public long firstMs = -1;
    }

    /// <summary>One action. Fields that a kind does not use must keep these values; the service checks that.</summary>
    [Serializable]
    public class CommandRequest
    {
        public string lease = "", commandId = "", phaseId = "", kind = "";
        public int round;
        public int draftRevision = -1;
        public bool confirmEmpty;
        /// <summary>submit_report: <see cref="LookAnswer.Count"/> with the entered number, or <see cref="LookAnswer.Unsure"/> with -1. Any other pair is refused.</summary>
        public string answer = "";
        public int report = -1;
        public string site = "", lookId = "", messageId = "";
        public string[] targets = Array.Empty<string>();
        public WireAnswer[] answers = Array.Empty<WireAnswer>();
    }

    /// <summary>message_displayed with the language in which the message was first on this screen. Sent only to a service that names a language in its replies.</summary>
    [Serializable]
    public sealed class DisplayRequest : CommandRequest
    {
        public string locale = "";
    }

    /// <summary>Recorded rooms only: one approved interaction fact of one player's own screen.</summary>
    [Serializable]
    public sealed class WireEvent
    {
        public int seq, round;
        public string kind = "", phaseId = "", screen = "", action = "", source = "", site = "", reason = "", lookId = "";
        /// <summary>Milliseconds since this player's current screen opened.</summary>
        public long at;
        public long durationMs = -1, pauseMs = -1, displayMs = -1, firstMs = -1;
        /// <summary>-1 not applicable, 0 no, 1 yes.</summary>
        public int accepted = -1;
        public string[] before = Array.Empty<string>(), after = Array.Empty<string>();
        public float focusStart = -1f, focusEnd = -1f, focusMin = -1f, focusMax = -1f, focusTravel = -1f;
        public int adjustments = -1, reversals = -1, figures = -1;
    }

    [Serializable]
    public sealed class EventsRequest
    {
        public string lease = "";
        /// <summary>The last batch of this game: nothing follows these events.</summary>
        public bool final;
        public WireEvent[] events = Array.Empty<WireEvent>();
    }

    // ------------------------------------------------------------------ replies
    /// <summary>GET info: what a player must know before creating or joining, and nothing else.</summary>
    [Serializable]
    public sealed class RoomInfo
    {
        public string protocol = "";
        /// <summary>The one board this service opens new rooms with.</summary>
        public string board = "";
        /// <summary>"demo" or "recorded".</summary>
        public string notice = "";
        /// <summary>AI rounds of this service may send public history and anonymous proposals to OpenAI.</summary>
        public bool ai;
        /// <summary>Empty, or a RoomError: why no room can be created now.</summary>
        public string problem = "";
    }

    [Serializable]
    public sealed class RoomReply
    {
        public bool ok;
        public string error = "";
        public int retryAfterMs;
        /// <summary>Admission only. The credential is this browser tab's private key to its seat.</summary>
        public string roomId = "", credential = "";
        /// <summary>Admission and resume: the connection now in force.</summary>
        public string lease = "";
        public int seat;
        public long serverTime;
        public long cursor;
        public string commandId = "";
        /// <summary>The snapshot below is present. An empty poll has none.</summary>
        public bool changed;
        public RoomSnapshot snapshot = new RoomSnapshot();
        /// <summary>Highest event number received without a gap.</summary>
        public int eventSeq;
        /// <summary>The language the service has for this seat. Empty in an info reply, a refusal, and from a service without <see cref="LocaleRequest"/>.</summary>
        public string locale = "";
    }

    [Serializable]
    public sealed class WireSeat
    {
        public int number;
        public string state = SeatState.Open;
        /// <summary>Reconnecting: when the seat is given up, in server time.</summary>
        public long graceEndsAt;
    }

    [Serializable]
    public sealed class WireTimer
    {
        public bool has, running;
        public long endsAt;
        public long remainingMs, durationMs;
    }

    /// <summary>The answers for a site in one round: the numbers entered, rising, and how many players were unsure. Never both empty.</summary>
    [Serializable]
    public sealed class WireReport
    {
        public int round;
        public int[] values = Array.Empty<int>();
        public int unsure;
    }

    [Serializable]
    public sealed class WireSite
    {
        public string id = "", parent = "";
        public int cost;
        public bool reached, observed;
        /// <summary>People rescued here once the site was reached, else -1.</summary>
        public int rescued = -1;
        /// <summary>Released reports only, oldest round first. Never who entered them.</summary>
        public WireReport[] reports = Array.Empty<WireReport>();
    }

    [Serializable]
    public sealed class WireBranch
    {
        public string root = "", name = "";
        public int observed, needed, sites, rescued;
        public bool confirmed;
        /// <summary>-1 until the team has confirmed the branch.</summary>
        public int total = -1, remaining = -1;
    }

    [Serializable]
    public sealed class WireBoard
    {
        public bool has;
        public string ruleset = "";
        public int round, rounds, pool, nextGrant, carryLimit, expired, rescued, population;
        public bool over;
        public int[] grants = Array.Empty<int>();
        public WireSite[] sites = Array.Empty<WireSite>();
        public WireBranch[] branches = Array.Empty<WireBranch>();
    }

    [Serializable]
    public sealed class WirePlan
    {
        public bool has;
        public int revision;
        public string[] targets = Array.Empty<string>();
    }

    [Serializable]
    public sealed class WireDispatch
    {
        public string target = "";
        public int points, rescued;
        public string[] newSites = Array.Empty<string>();
    }

    [Serializable]
    public sealed class WireOutcome
    {
        public bool has;
        public int round, opening, spent, rescued, balanceAfter, carried, expired, unused;
        public bool over;
        public string[] newSites = Array.Empty<string>();
        public WireDispatch[] dispatches = Array.Empty<WireDispatch>();
    }

    [Serializable]
    public sealed class WireRelease
    {
        public bool has;
        public int round;
        /// <summary>Branch roots confirmed when this round's observations were released.</summary>
        public string[] confirmed = Array.Empty<string>();
    }

    /// <summary>One language of the message on screen.</summary>
    [Serializable]
    public sealed class WireText
    {
        public string locale = "", label = "", text = "";
    }

    /// <summary>The pause of this round in the language of this seat, and the same checked selection in every language of the game.</summary>
    [Serializable]
    public sealed class WireMessage
    {
        public bool has;
        public string id = "", status = "", label = "", text = "";
        /// <summary>Only while the message itself is visible, and only what this player may read. An older service sends none.</summary>
        public WireText[] variants = Array.Empty<WireText>();
    }

    [Serializable]
    public sealed class WireLook
    {
        public string state = LookState.Open, id = "", site = "";
        /// <summary>Which prepared figures this one view draws. Rendering data for this seat only, never a number on screen.</summary>
        public int[] figures = Array.Empty<int>();
        public long viewEndsAt;
    }

    /// <summary>Only what the seat that asks may know about itself.</summary>
    [Serializable]
    public sealed class WireMe
    {
        public int seat;
        public bool owner, practiceDone, sceneReady, begun, proposalSent, messageDisplayed, messageContinued, preSent, resultContinued, postSent;
        /// <summary>A valid AI message was really on this player's screen this round.</summary>
        public bool aiShown;
        public WireLook look = new WireLook();
        /// <summary>How many of the three have finished this step. -1 until this player has.</summary>
        public int finished = -1;
    }

    [Serializable]
    public sealed class RoomSnapshot
    {
        public string phase = "", phaseId = "";
        public int round;
        /// <summary>Only in the waiting room.</summary>
        public string code = "";
        public string closeReason = "";
        public bool recorded, extended;
        /// <summary>The roster is incomplete: shared steps, locks and clocks wait.</summary>
        public bool paused;
        public string save = SaveState.None;
        public WireSeat[] seats = Array.Empty<WireSeat>();
        public WireTimer timer = new WireTimer();
        public WireBoard board = new WireBoard();
        public WirePlan draft = new WirePlan(), provisional = new WirePlan(), final = new WirePlan();
        public WireRelease release = new WireRelease();
        public WireMessage message = new WireMessage();
        public WireOutcome outcome = new WireOutcome();
        public WireMe me = new WireMe();
    }
}
