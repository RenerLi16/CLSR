using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using CLSR.Online;
using CLSR.Simulation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CLSR.Rooms
{
    /// <summary>
    /// Every room of this process: admission by code, seats by credential, the one-second clock and the support worker.
    /// There is no list of rooms for anyone but the operator, and that one has counts only.
    /// </summary>
    public sealed class RoomRegistry : BackgroundService
    {
        private static readonly Regex Nonce = new(@"\A[0-9a-f]{32,64}\z"), Build = new(@"\A[A-Za-z0-9._-]{1,80}\z");
        private const int SupportWorkers = 4;

        private readonly RoomServices services;
        private readonly SupportClient support;
        private readonly ILogger<RoomRegistry> log;
        private readonly ConcurrentDictionary<string, Room> rooms = new();
        private readonly ConcurrentDictionary<string, (Room room, int seat)> seats = new(), admissions = new();
        private readonly Channel<Room> jobs = Channel.CreateUnbounded<Room>();
        private readonly object admission = new();
        private readonly Dictionary<string, int> endTries = new();

        public RoomRegistry(RoomServices services, SupportClient support, ILogger<RoomRegistry> log)
        {
            this.services = services;
            this.support = support;
            this.log = log;
            services.SupportReady = room => jobs.Writer.TryWrite(room);
        }

        private RoomOptions Options => services.Options;
        public int Count => rooms.Count;
        public int Active => rooms.Values.Count(r => r.Active);

        /// <summary>Set by the delivery side: null when a recorded game may start.</summary>
        public Func<string> RecordingProblem = () => null;

        // ------------------------------------------------------------------ admission
        /// <summary>Why no new room can be created, or "".</summary>
        public string Problem()
        {
            if (Options.Draining || services.Store.Draining) return RoomError.Unavailable;
            if (Options.Recording && (services.Store.Problem != null || RecordingProblem() != null)) return RoomError.Recording;
            if (services.Store.Problem != null || rooms.Count >= Options.MaxRooms) return RoomError.Unavailable;
            if (Options.NeedsEnrollment && !(services.Store.Enrollment is EnrollmentWindow open && open.Remaining > 0 && open.Until > services.Clock.Now)) return RoomError.Enrollment;
            return "";
        }

        public RoomInfo Info() => new() { protocol = RoomProtocol.Version, board = services.Board.Version, notice = Options.Notice, ai = Options.AiEnabled && Options.AiProvider == SupportRoute.OpenAi, problem = Problem() };

        private void Check(AdmissionRequest q)
        {
            CheckClient(q.protocol, q.build, q.locale);
            if (q.board != services.Board.Version) throw new RoomRefusal(RoomError.Version); // other prices are another game
            if (!Nonce.IsMatch(q.admissionId ?? "")) throw new RoomRefusal(RoomError.BadRequest);
            if (q.notice != Options.Notice) throw new RoomRefusal(RoomError.Notice); // the player agreed to something else
        }

        private void CheckClient(string protocol, string build, string locale)
        {
            if (protocol != RoomProtocol.Version || !Build.IsMatch(build ?? "") || Options.ClientBuilds.Count > 0 && !Options.ClientBuilds.Contains(build)) throw new RoomRefusal(RoomError.Version);
            if (!services.Board.Words.ContainsKey(locale ?? "")) throw new RoomRefusal(RoomError.BadRequest);
        }

        private bool Repeated(string admissionId, out RoomReply reply)
        {
            reply = null;
            if (!admissions.TryGetValue(services.Secrets.Digest("admission", admissionId), out var known) || known.room.Gone) return false;
            reply = known.room.Admitted(known.seat, admissionId);
            return true;
        }

        public RoomReply Create(AdmissionRequest q)
        {
            Check(q);
            if (!string.IsNullOrEmpty(q.code)) throw new RoomRefusal(RoomError.BadRequest);
            lock (admission) // admissions are rare; one at a time keeps a repeated request from making a second room
            {
                if (Repeated(q.admissionId, out RoomReply again)) return again;
                string problem = Problem();
                if (problem.Length > 0) throw new RoomRefusal(problem);
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    try
                    {
                        Room room = Room.Create(services, Secrets.Code(), q);
                        rooms[room.Id] = room;
                        IndexSeats(room);
                        return room.Admitted(1, q.admissionId);
                    }
                    catch (CodeTakenException) { }
                    catch (EnrollmentClosedException) { throw new RoomRefusal(RoomError.Enrollment); }
                }
                throw new RoomRefusal(RoomError.Unavailable);
            }
        }

        public RoomReply Join(AdmissionRequest q)
        {
            Check(q);
            string code = RoomCode.Clean(q.code);
            if (code == null || code != q.code) throw new RoomRefusal(RoomError.BadRequest);
            lock (admission)
            {
                if (Repeated(q.admissionId, out RoomReply again)) return again;
                Room room = rooms.Values.FirstOrDefault(r => r.OpenCode == code) ?? throw new RoomRefusal(RoomError.Denied);
                int seat = room.Join(q);
                IndexSeats(room);
                return room.Admitted(seat, q.admissionId);
            }
        }

        private void IndexSeats(Room room)
        {
            foreach (var (seat, credential, admissionDigest) in room.Index())
            {
                seats[credential] = (room, seat);
                admissions[admissionDigest] = (room, seat);
            }
        }

        /// <summary>The seat behind a bearer credential. An unknown, freed or ended one is refused the same way.</summary>
        public (Room room, int seat) Authenticate(string credential)
        {
            if (credential == null || !seats.TryGetValue(services.Secrets.Digest("credential", credential), out var found) || found.room.Gone) throw new RoomRefusal(RoomError.Credential);
            return found;
        }

        public RoomReply Resume(Room room, int seat, ResumeRequest q)
        {
            CheckClient(q.protocol, q.build, q.locale);
            if (!Nonce.IsMatch(q.resumeId ?? "")) throw new RoomRefusal(RoomError.BadRequest);
            return room.Resume(seat, q);
        }

        // ------------------------------------------------------------------ background work
        /// <summary>Rooms of an earlier process. Called once, before the first request.</summary>
        public void Recover()
        {
            foreach (StoredRoom stored in services.Store.LoadAll())
            {
                try
                {
                    Room room = Room.Restore(services, stored, services.Store.LastSeen == 0 ? services.Clock.Now : services.Store.LastSeen);
                    rooms[room.Id] = room;
                    IndexSeats(room);
                }
                catch (Exception problem) when (problem is not OutOfMemoryException)
                {
                    log.LogError("A stored room could not be restored ({Kind}). It stays in the store for the operator.", problem.GetType().Name);
                }
            }
            if (rooms.Count > 0) log.LogInformation("Restored {Count} rooms.", rooms.Count);
        }

        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            var workers = new List<Task> { TickRooms(stop) };
            if (Options.AiEnabled)
            {
                for (int i = 0; i < SupportWorkers; i++) workers.Add(SendSupport(stop));
                workers.Add(EndGames(stop));
            }
            await Task.WhenAll(workers);
        }

        private async Task TickRooms(CancellationToken stop)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            int beat = 0;
            while (await Next(timer, stop))
            {
                foreach (Room room in rooms.Values)
                {
                    try { room.Tick(); }
                    catch (Exception problem) when (problem is not OutOfMemoryException) { log.LogError("A room's clock failed ({Kind}).", problem.GetType().Name); }
                    if (room.Gone) rooms.TryRemove(room.Id, out _);
                    if (beat % 60 == 0 && room.StuckRecord is string session)
                        log.LogError("ACTION NEEDED: research record {Session} could not be closed. Its rows are kept in the store. See docs/OPERATIONS.md.", session);
                }
                foreach (var entry in seats) if (entry.Value.room.Gone || !Holds(entry.Value, entry.Key, false)) seats.TryRemove(entry.Key, out _);
                foreach (var entry in admissions) if (entry.Value.room.Gone || !Holds(entry.Value, entry.Key, true)) admissions.TryRemove(entry.Key, out _);
                if (beat++ % 5 != 0) continue;
                try { services.Store.Heartbeat(services.Clock.Now); }
                catch (Exception problem) when (problem is StoreException or Microsoft.Data.Sqlite.SqliteException) { log.LogError("The room store refused a heartbeat."); }
            }
        }

        private static bool Holds((Room room, int seat) at, string digest, bool admissionDigest) =>
            at.room.Index().Any(s => s.seat == at.seat && (admissionDigest ? s.admission : s.credential) == digest);

        private static async Task<bool> Next(PeriodicTimer timer, CancellationToken stop)
        {
            try { return await timer.WaitForNextTickAsync(stop); }
            catch (OperationCanceledException) { return false; }
        }

        /// <summary>Claims a stored job, then sends it outside every lock and transaction.</summary>
        private async Task SendSupport(CancellationToken stop)
        {
            try
            {
                await foreach (Room room in jobs.Reader.ReadAllAsync(stop))
                {
                    if (room.ClaimSupport() is not SupportCall call) continue;
                    SupportAnswer answer;
                    try { answer = await support.Ask(call.Payload, stop); }
                    catch (Exception problem) when (problem is not OutOfMemoryException) { answer = SupportAnswer.Failed("internal_error"); }
                    call.Room.SettleSupport(call.RequestId, answer);
                }
            }
            catch (OperationCanceledException) { }
        }

        private async Task EndGames(CancellationToken stop)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await Next(timer, stop))
                foreach (Room room in rooms.Values)
                {
                    if (room.EndedGame is not string game) continue;
                    endTries.TryGetValue(room.Id, out int tries);
                    // its routing record expires by itself after an hour, so this is a courtesy with a limit
                    if (!await support.End(game, stop) && tries < 3) { endTries[room.Id] = tries + 1; continue; }
                    endTries.Remove(room.Id);
                    room.SupportEnded();
                }
        }

        public void Delivered(string sessionId, string status)
        {
            foreach (Room room in rooms.Values) if (room.ResearchSession == sessionId) room.Delivered(sessionId, status);
        }
    }
}
