using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using CLSR.Online;
using CLSR.Simulation;

namespace CLSR.Rooms
{
    /// <summary>A refusal that changes nothing. Its code is one of <see cref="RoomError"/>.</summary>
    public sealed class RoomRefusal : Exception
    {
        public RoomRefusal(string error, int retryAfterMs = 0) : base(error)
        {
            Error = error;
            RetryAfterMs = retryAfterMs;
        }

        public string Error { get; }
        public int RetryAfterMs { get; }
    }

    /// <summary>What every room shares.</summary>
    public sealed class RoomServices
    {
        public RoomOptions Options;
        public GameBoard Board;
        public IRoomStore Store;
        public Secrets Secrets;
        public Clock Clock;
        /// <summary>A stored support job is ready to be claimed. Called after the commit, never inside a lock's network wait.</summary>
        public Action<Room> SupportReady = _ => { };
        public Action UploadReady = () => { };
    }

    /// <summary>
    /// One room: a lock, its state, the shared game and the views of three seats. Every change runs through
    /// <see cref="Act{T}"/>: check, change, write in one transaction, then tell the seats whose own view changed. If the
    /// write fails, the change in memory is thrown away and the last written state is loaded again.
    /// Room.Play has the commands, Room.Phases the shared steps, Room.View the projections, Room.Record the research rows.
    /// </summary>
    public sealed partial class Room
    {
        internal static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
        private const int KeptReceipts = 24;

        /// <summary>What a restart may forget: contact times, open polls and the last view sent.</summary>
        private sealed class Line
        {
            public long LastContact, Cursor, LookedAt;
            public string View = "";
            public RoomSnapshot Snapshot = new();
            public TaskCompletionSource Waiter;
            public readonly Bucket Commands = new(40, 20), Words = new(12, 2);
        }

        private readonly object gate = new();
        private readonly RoomServices services;
        private readonly Line[] lines = { new(), new(), new() };
        private RoomState state;
        private GameCore core;
        private OnlineRecorder recorder;
        private RoomCommit change;
        private bool dirty, signalSupport;
        private int failedTicks;

        private RoomOptions Options => services.Options;
        public string Id { get; }
        /// <summary>Removed from the service. Nobody can reach it any more.</summary>
        public bool Gone { get; private set; }

        private Room(RoomServices services, RoomState state)
        {
            this.services = services;
            this.state = state;
            Id = state.Id;
        }

        // ------------------------------------------------------------------ creation and recovery
        /// <summary>Reserves a code and seat 1. Throws <see cref="CodeTakenException"/> when another room has the code.</summary>
        public static Room Create(RoomServices services, string code, AdmissionRequest request)
        {
            long now = services.Clock.Now;
            var state = new RoomState
            {
                Id = Secrets.Token(16), Code = code, Build = request.build, Protocol = RoomProtocol.Version, Board = services.Board.Version, CreatedAt = now, PhaseSince = now, LobbyEndsAt = now + services.Options.LobbySeconds * 1000L,
                Recorded = services.Options.Recording, Extended = services.Options.Extended, SkipTimers = services.Options.SkipTimers, RunKind = services.Options.RunKind,
                SessionMode = services.Options.SessionMode, Enrolled = services.Options.NeedsEnrollment,
            };
            var room = new Room(services, state);
            room.Act(at =>
            {
                room.change.ReserveCode = room.CodeDigest(code);
                room.change.UseEnrollment = state.Enrolled;
                room.Reserve(state.Seats[0], request, at);
                return true;
            });
            return room;
        }

        /// <summary>A stored room after a restart. The time without a service is an interruption of the shared clocks.</summary>
        public static Room Restore(RoomServices services, StoredRoom stored, long lastSeen)
        {
            var room = new Room(services, JsonSerializer.Deserialize<RoomState>(stored.State, Json));
            if (room.state.Protocol != RoomProtocol.Version || room.state.Board != services.Board.Version) return room.Retire(stored);
            room.Rebuild(stored);
            room.Act(now =>
            {
                foreach (Line line in room.lines) line.LastContact = now;
                foreach (Seat seat in room.state.Seats) if (seat.GraceEndsAt > 0) seat.GraceEndsAt += Math.Max(0, now - lastSeen);
                if (!room.InGame) return true;
                room.dirty = true;
                long away = Math.Max(0, now - lastSeen);
                if (room.state.Clock is { Running: true } clock) clock.EndsAt += away;
                room.RecordRestart(now, away);
                // It may or may not have been sent before the stop. It is never sent twice.
                if (room.state.Job is { Status: SupportJob.Claimed } job) room.SettleSupport(job.RequestId, SupportAnswer.Failed("uncertain_dispatch"), now);
                room.signalSupport |= room.state.Job is { Status: SupportJob.Pending };
                return true;
            });
            return room;
        }

        /// <summary>
        /// A room of an earlier protocol or of another board. Its steps have another meaning here, so the game is not continued:
        /// it ends as interrupted, with the status record that every ended session gets. A finished game whose record was not
        /// staged yet is refused instead. It stays in the store, for the version that wrote it.
        /// </summary>
        private Room Retire(StoredRoom stored)
        {
            bool rows = state.Research != null && stored.Rows.Count > 0;
            if (state.Phase == RoomPhase.Complete && rows) throw new InvalidOperationException("A finished record of another version is waiting.");
            if (state.Phase == RoomPhase.Complete || state.Phase == RoomPhase.Closed) return this;
            state.Board = services.Board.Version;
            state.Protocol = RoomProtocol.Version;
            Act(now =>
            {
                if (rows) recorder = OnlineRecorder.StatusOnly(state);
                Close(CloseReason.Interrupted, now);
                return true;
            });
            return this;
        }

        private void Rebuild(StoredRoom stored)
        {
            core = state.GameToken != null && state.Steps.Count >= 0 && InGame ? GameCore.Rebuild(services.Board.Spec, state.GameToken, state.Steps) : null;
            recorder = state.Research != null && stored.Rows.Count > 0 ? OnlineRecorder.Restore(state, stored.Rows) : null;
        }

        // ------------------------------------------------------------------ the transaction
        private T Act<T>(Func<long, T> body)
        {
            lock (gate)
            {
                if (Gone) throw new RoomRefusal(RoomError.Closed);
                long now = services.Clock.Now;
                change = new RoomCommit { RoomId = Id, Now = now };
                dirty = signalSupport = false;
                T result;
                try
                {
                    result = body(now);
                    if (dirty) Commit(now);
                }
                catch (Exception problem)
                {
                    if (dirty || problem is not RoomRefusal) Reload(); // a refusal comes before any change; anything else may not
                    throw;
                }
                finally { change = null; }
                Publish(now);
                if (signalSupport) services.SupportReady(this);
                return result;
            }
        }

        private void Commit(long now)
        {
            change.State = JsonSerializer.Serialize(state, Json);
            if (recorder != null) change.Rows = recorder.Unstored();
            bool upload = change.Upload != null;
            services.Store.Commit(change);
            recorder?.MarkStored();
            if (change.Delete) Gone = true;
            if (upload) services.UploadReady();
        }

        private void Reload()
        {
            StoredRoom stored = services.Store.Load(Id);
            if (stored == null) { Gone = true; return; } // it was never written
            state = JsonSerializer.Deserialize<RoomState>(stored.State, Json);
            Rebuild(stored);
        }

        // ------------------------------------------------------------------ seats
        private string CodeDigest(string code) => services.Secrets.Digest("code", code);
        private bool InGame => state.Phase != RoomPhase.Lobby && state.Phase != RoomPhase.Complete && state.Phase != RoomPhase.Closed;
        private bool Paused => state.PausedAt > 0;
        private bool AllConnected => state.Seats.All(s => s.State == SeatState.Connected);
        private Seat SeatOf(int number) => state.Seats[number - 1];

        /// <summary>Digests of the seats' credentials and admissions, for the registry's index.</summary>
        public IReadOnlyList<(int seat, string credential, string admission)> Index()
        {
            lock (gate) return state.Seats.Where(s => s.Credential != null).Select(s => (s.Number, s.Credential, s.Admission)).ToList();
        }

        public string OpenCode { get { lock (gate) return Gone || state.Phase != RoomPhase.Lobby ? null : state.Code; } }
        public bool Active { get { lock (gate) return !Gone && state.Phase != RoomPhase.Closed && state.Phase != RoomPhase.Complete; } }

        private void Reserve(Seat seat, AdmissionRequest request, long now)
        {
            dirty = true;
            seat.State = SeatState.Joining;
            seat.AdmittedAt = now;
            seat.Locale = request.locale;
            seat.LocaleSeq = 0;
            seat.Credential = services.Secrets.Digest("credential", services.Secrets.Credential(Id, seat.Number, request.admissionId));
            seat.Lease = services.Secrets.Digest("lease", services.Secrets.Lease(Id, seat.Number, request.admissionId));
            seat.Admission = services.Secrets.Digest("admission", request.admissionId);
            seat.ResumeId = null;
            lines[seat.Number - 1].LastContact = now;
        }

        /// <summary>The next open seat in the order of arrival, or the neutral refusal.</summary>
        public int Join(AdmissionRequest request) => Act(now =>
        {
            Seat seat = state.Phase == RoomPhase.Lobby ? state.Seats.Skip(1).FirstOrDefault(s => s.State == SeatState.Open) : null;
            if (seat == null) throw new RoomRefusal(RoomError.Denied);
            if (request.build != state.Build) throw new RoomRefusal(RoomError.Version);
            Reserve(seat, request, now);
            return seat.Number;
        });

        /// <summary>The answer to an admission, the same each time it is asked for with the same private nonce.</summary>
        public RoomReply Admitted(int number, string admissionId)
        {
            lock (gate)
            {
                RoomReply reply = Reply(number, true);
                reply.roomId = Id;
                reply.seat = number;
                reply.credential = services.Secrets.Credential(Id, number, admissionId);
                reply.lease = services.Secrets.Lease(Id, number, admissionId);
                return reply;
            }
        }

        private void Free(Seat seat)
        {
            dirty = true;
            int number = seat.Number;
            Release(lines[number - 1]);
            state.Seats[number - 1] = new Seat { Number = number };
        }

        /// <summary>Checks the connection and notes the contact. The first one after admission makes the seat count as connected.</summary>
        private Seat Contact(int number, string lease, long now)
        {
            Seat seat = SeatOf(number);
            if (seat.State == SeatState.Open) throw new RoomRefusal(RoomError.Credential);
            if (!Secrets.Same(seat.Lease, services.Secrets.Digest("lease", lease ?? ""))) throw new RoomRefusal(RoomError.Lease);
            lines[number - 1].LastContact = now;
            if (seat.State != SeatState.Connected) Arrive(seat, now, null);
            return seat;
        }

        private void Arrive(Seat seat, long now, string interruption)
        {
            bool back = seat.State == SeatState.Reconnecting;
            dirty = true;
            seat.State = SeatState.Connected;
            if (back && InGame) RecordReturn(seat, now, interruption ?? "connection");
            seat.LostAt = seat.GraceEndsAt = 0;
            if (state.Phase == RoomPhase.Lobby) { if (AllConnected) Start(now); }
            else if (Paused && AllConnected) ResumeTeam(now);
        }

        private void Lose(Seat seat, long now)
        {
            dirty = true;
            seat.State = SeatState.Reconnecting;
            seat.LostAt = now;
            seat.GraceEndsAt = now + Options.GraceSeconds * 1000L;
            Release(lines[seat.Number - 1]);
            if (!InGame) return;
            seat.Interruptions++;
            RecordLoss(seat, now);
            if (Paused) return;
            state.PausedAt = now;
            if (state.Clock is { Running: true } clock)
            {
                clock.Remaining = Math.Max(0, clock.EndsAt - now);
                clock.Running = false;
            }
        }

        private void ResumeTeam(long now)
        {
            long stood = now - state.PausedAt;
            state.PausedAt = 0;
            state.PhasePausedMs += stood;
            if (state.Clock is { Running: false } clock)
            {
                clock.EndsAt = now + clock.Remaining;
                clock.Running = true;
            }
            RecordResume(now, stood);
            Advance(now);
        }

        /// <summary>
        /// The same browser tab after a reload, or an explicit "Rejoin": the seat's connection is replaced and the old one
        /// fenced off. Repeating the same request changes nothing. The room code alone can never do this.
        /// </summary>
        public RoomReply Resume(int number, ResumeRequest request)
        {
            string lease = Act(now => Reconnect(number, request, now));
            RoomReply reply = Reply(number, true);
            reply.roomId = Id;
            reply.seat = number;
            reply.lease = lease;
            return reply;
        }

        private string Reconnect(int number, ResumeRequest request, long now)
        {
            Seat seat = SeatOf(number);
            if (seat.State == SeatState.Open) throw new RoomRefusal(RoomError.Credential);
            if (InGame && request.build != state.Build) throw new RoomRefusal(RoomError.Version);
            string lease = services.Secrets.Lease(Id, number, request.resumeId), id = services.Secrets.Digest("resume", request.resumeId);
            if (seat.ResumeId != id)
            {
                dirty = true;
                seat.ResumeId = id;
                seat.Lease = services.Secrets.Digest("lease", lease);
                seat.Locale = request.locale;
                seat.LocaleSeq = 0;
                Release(lines[number - 1]);
                if (request.fresh && InGame)
                {
                    seat.Reloads++;
                    if (seat.Now.Look.State is LookState.Started or LookState.Viewing) { Interrupt(seat, "page_reload", now); Advance(now); }
                    if (seat.State == SeatState.Connected) RecordReturn(seat, now, "page_reload");
                }
            }
            lines[number - 1].LastContact = now;
            if (seat.State != SeatState.Connected) Arrive(seat, now, request.fresh ? "page_reload" : null);
            return lease;
        }

        // ------------------------------------------------------------------ polls
        private static void Release(Line line)
        {
            TaskCompletionSource waiter = line.Waiter;
            line.Waiter = null;
            waiter?.TrySetResult();
        }

        /// <summary>
        /// The contact that opens a poll. Returns an answer at once when this seat's view is newer than the cursor;
        /// otherwise a task that ends when it becomes so (null for a mere sign of life). No lock or database connection is
        /// held while waiting.
        /// </summary>
        public RoomReply Sync(int number, SyncRequest request, out Task changed)
        {
            Task wait = null;
            RoomReply reply = Act(now =>
            {
                Contact(number, request.lease, now);
                if (!request.presence) lines[number - 1].LookedAt = now;
                return (RoomReply)null;
            });
            lock (gate)
            {
                Line line = lines[number - 1];
                if (request.presence) wait = null; // nothing to wait for but the time
                else if (request.full || line.Cursor > request.cursor) reply = Reply(number, true);
                else
                {
                    Release(line); // one open poll for each seat: an older one answers empty
                    line.Waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    wait = line.Waiter.Task;
                }
            }
            changed = wait;
            return reply;
        }

        /// <summary>The answer after a wait: a new view, or an empty heartbeat.</summary>
        public RoomReply AfterWait(int number, SyncRequest request)
        {
            long cursor = Act(now =>
            {
                Contact(number, request.lease, now); // the connection may have been replaced meanwhile
                return request.presence ? long.MaxValue : request.cursor;
            });
            lock (gate) return Reply(number, lines[number - 1].Cursor > cursor);
        }

        /// <summary>
        /// The language of one seat, for the message it reads from now on. No contact, readiness, clock or other seat
        /// changes with it, it is no action of the game, and it is not a row of the record. Repeating it changes nothing.
        /// </summary>
        public RoomReply SetLocale(int number, LocaleRequest request)
        {
            if (request.seq < 1 || !services.Board.Words.ContainsKey(request.locale ?? "")) throw new RoomRefusal(RoomError.BadRequest);
            Act(now =>
            {
                Seat seat = SeatOf(number);
                if (seat.State == SeatState.Open) throw new RoomRefusal(RoomError.Credential);
                if (!Secrets.Same(seat.Lease, services.Secrets.Digest("lease", request.lease ?? ""))) throw new RoomRefusal(RoomError.Lease);
                int wait = lines[number - 1].Words.Take(now);
                if (wait > 0) throw new RoomRefusal(RoomError.RateLimited, wait);
                if (request.seq <= seat.LocaleSeq) return true;
                dirty = true;
                seat.LocaleSeq = request.seq;
                seat.Locale = request.locale;
                return true;
            });
            return Reply(number, false);
        }

        private RoomReply Reply(int number, bool snapshot)
        {
            lock (gate)
            {
                Line line = lines[number - 1];
                return new RoomReply
                {
                    ok = true, serverTime = services.Clock.Now, cursor = line.Cursor, changed = snapshot, snapshot = snapshot ? line.Snapshot : new RoomSnapshot(), eventSeq = SeatOf(number).EventSeq,
                    locale = SeatOf(number).Locale,
                };
            }
        }

        /// <summary>Each seat has its own cursor, which moves only when that seat's own view changed.</summary>
        private void Publish(long now)
        {
            foreach (Seat seat in state.Seats)
            {
                if (seat.State == SeatState.Open) continue;
                Line line = lines[seat.Number - 1];
                RoomSnapshot snapshot = ViewOf(seat);
                string text = JsonSerializer.Serialize(snapshot, Json);
                if (text == line.View) continue;
                line.View = text;
                line.Snapshot = snapshot;
                line.Cursor = Math.Max(line.Cursor + 1, now); // also ahead of every cursor from before a restart
                Release(line);
            }
        }

        // ------------------------------------------------------------------ time
        /// <summary>Once a second: every deadline of this room, by the server's clock.</summary>
        public void Tick()
        {
            failedTicks++; // taken back below unless the step fails
            try
            {
                Act(now =>
                {
                    TickSeats(now);
                    if (state.Phase == RoomPhase.Lobby && now > state.LobbyEndsAt) Close(CloseReason.Expired, now);
                    if (InGame) TickGame(now);
                    TickRecord(now);
                    TickRetention(now);
                    return true;
                });
                failedTicks = 0;
            }
            catch (StoreException) { } // the last written state is in force again; the next tick tries once more
            catch (RoomRefusal) { failedTicks = 0; }
        }

        /// <summary>A finished record cannot be closed and staged. Its rows are still in the store. Null when all is well.</summary>
        public string StuckRecord { get { lock (gate) return !Gone && FinalFails ? state.Research.SessionId : null; } }
        private bool FinalFails => state.Phase == RoomPhase.Complete && recorder != null && failedTicks > 3;

        private void TickSeats(long now)
        {
            if (state.Phase is RoomPhase.Complete or RoomPhase.Closed) return;
            foreach (Seat seat in state.Seats.ToList())
            {
                if (seat.State == SeatState.Joining && now - seat.AdmittedAt > Options.AdmissionSeconds * 1000L)
                {
                    if (seat.Number == 1) { Close(CloseReason.Expired, now); return; }
                    Free(seat);
                }
                else if (seat.State == SeatState.Connected && now - lines[seat.Number - 1].LastContact > Options.DisconnectSeconds * 1000L) Lose(seat, now);
                else if (seat.State == SeatState.Reconnecting && now > seat.GraceEndsAt)
                {
                    if (InGame) { Close(CloseReason.Interrupted, now); return; }
                    if (seat.Number == 1) { Close(CloseReason.Expired, now); return; }
                    Free(seat);
                }
            }
        }

        private void TickRetention(long now)
        {
            bool waiting = state.Phase == RoomPhase.Complete && state.Research != null && recorder != null;
            long keep = (state.Phase == RoomPhase.Complete ? Options.CompleteMinutes : Options.ClosedMinutes) * 60_000L;
            if (state.EndedAt == 0 || waiting || state.SupportEndDue && Options.AiEnabled || now - state.EndedAt < keep) return;
            dirty = change.Delete = true;
            foreach (Line line in lines) Release(line);
        }
    }

    /// <summary>A token bucket. Keeps no address and no name.</summary>
    public sealed class Bucket
    {
        private readonly double size, perSecond;
        private double left;
        private long at;

        public Bucket(double size, double perSecond)
        {
            this.size = left = size;
            this.perSecond = perSecond;
        }

        /// <summary>0 when one token was taken, else the milliseconds until there is one.</summary>
        public int Take(long now)
        {
            lock (this)
            {
                left = Math.Min(size, left + (at == 0 ? 0 : (now - at) / 1000.0 * perSecond));
                at = now;
                if (left < 1) return (int)Math.Ceiling((1 - left) / perSecond * 1000);
                left--;
                return 0;
            }
        }

        public bool Idle(long now) => left + (now - at) / 1000.0 * perSecond >= size;
    }
}
