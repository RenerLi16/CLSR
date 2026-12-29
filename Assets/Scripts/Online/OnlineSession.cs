using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace CLSR.Online
{
    /// <summary>
    /// This device's one connection to the room service, alive across scenes. It sends the player's actions in order, keeps
    /// one long poll open, and holds the last snapshot the service sent to this seat. It decides nothing about the game:
    /// screens read <see cref="View"/> and ask for actions with <see cref="Do"/>. Requests start in Update and coroutines,
    /// never while a screen is being drawn. It writes no code, key or answer to a log.
    /// </summary>
    public sealed class OnlineSession : MonoBehaviour
    {
        public enum Link { Outside, Admitting, Joined, OtherTab, Over }

        /// <summary>What this tab keeps to find its seat again after a reload.</summary>
        [Serializable]
        private sealed class Kept
        {
            public string origin = "", room = "", credential = "";
            public int seat;
        }

        private sealed class Answer
        {
            public long Status;
            public RoomReply Reply;
            public string Text;
            public double Sent, Received;
            /// <summary>The service itself answered, in its own words.</summary>
            public bool Understood => Reply != null && (Reply.ok || Reply.error.Length > 0);
        }

        private sealed class Pending
        {
            public CommandRequest Request;
            public Action<RoomReply> Done;
            public string[] Draft;
        }

        public const string Network = "network";
        public static OnlineSession Current { get; private set; }

        // ----- before a room
        public RoomInfo Info { get; private set; }
        public bool Asking { get; private set; }
        /// <summary>Why the last attempt ended: a <see cref="RoomError"/>, "network", or "".</summary>
        public string Problem { get; private set; } = "";
        private double retryAt;
        public int RetrySeconds => Mathf.Max(0, Mathf.CeilToInt((float)(retryAt - Now)));

        // ----- in a room
        public Link State { get; private set; } = Link.Outside;
        public RoomSnapshot View { get; private set; }
        /// <summary>Changes with every new snapshot.</summary>
        public int Revision { get; private set; }
        public int Seat { get; private set; }
        public bool Owner => Seat == 1;
        /// <summary>False when this browser cannot keep the seat through a reload.</summary>
        public bool SurvivesReload { get; private set; } = true;
        /// <summary>The page was loaded again during the game. Read once by the screen that says so.</summary>
        public bool Reloaded { get; private set; }
        /// <summary>The service has not been heard for a moment.</summary>
        public bool Reconnecting => State == Link.Joined && failures > 1 && Now - lastContact > 5;
        /// <summary>An action is on its way: the screen waits for its answer.</summary>
        public bool Busy => queue.Any(p => p.Draft == null);
        public bool DraftPending => wantedDraft != null;

        private static double Now => Time.realtimeSinceStartupAsDouble;

        private string origin, credential = "", lease = "", roomId = "", nonce = "", nonceFor = "";
        private long cursor;
        private bool full, ranInBackground;
        private int failures, connection;
        /// <summary>Changes when the seat has a new connection: whatever was still unsent on the old one is gone.</summary>
        public int Connection => connection;
        private double lastContact, clockAhead, clockRtt = double.MaxValue, clockAt;
        private readonly List<Pending> queue = new List<Pending>();
        private string[] wantedDraft;

        // ----- the language of this seat, for the message it reads
        /// <summary>What the service last confirmed for this connection. Empty: it is a service without that request.</summary>
        private string knownLocale = "";
        private long localeSeq;
        /// <summary>The service takes the language in which a message was first shown.</summary>
        public bool NamesLocale => knownLocale.Length > 0;

        // ----- research reports of this player's own screen (recorded rooms only)
        private readonly List<WireEvent> reports = new List<WireEvent>();
        private int reported;
        private bool reportsEnd, reportsDone;

        public static OnlineSession Open()
        {
            if (Current != null) return Current;
            var holder = new GameObject("CLSR Online Session");
            DontDestroyOnLoad(holder);
            return Current = holder.AddComponent<OnlineSession>();
        }

        private void Awake()
        {
            origin = RoomSettings.Origin;
            ranInBackground = Application.runInBackground;
            Application.runInBackground = true; // two Editor or native windows on one screen, and no pause at a lost focus
        }

        private void OnDestroy()
        {
            RoomBrowser.NoPresence();
            Application.runInBackground = ranInBackground;
            if (Current == this) Current = null;
        }

        /// <summary>This tab has a seat from before a reload.</summary>
        public static bool HasSeat => ReadKept() != null;

        private static Kept ReadKept()
        {
            string text = RoomBrowser.Stored();
            if (text.Length == 0) return null;
            Kept kept = null;
            try { kept = JsonUtility.FromJson<Kept>(text); }
            catch (ArgumentException) { }
            return kept != null && kept.credential.Length > 0 && kept.origin == RoomSettings.Origin && kept.seat >= 1 && kept.seat <= RoomProtocol.Seats ? kept : null;
        }

        /// <summary>Forgets the room on this device. The service learns of it only through <see cref="Do"/> or silence.</summary>
        public void Quit()
        {
            StopAllCoroutines();
            RoomBrowser.CloseField();
            if (State != Link.Outside && State != Link.Admitting) RoomBrowser.Store("");
            credential = lease = "";
            State = Link.Over;
            if (Current == this) Current = null;
            Destroy(gameObject);
        }

        // ------------------------------------------------------------------ transport
        private IEnumerator Send(string path, object body, int timeout, Answer answer)
        {
            answer.Sent = Now;
            if (origin == null) { yield return null; answer.Received = Now; yield break; }
            var request = new UnityWebRequest(origin + path, body == null ? "GET" : "POST") { downloadHandler = new DownloadHandlerBuffer(), timeout = timeout, redirectLimit = 0 };
            if (body != null)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)));
                request.SetRequestHeader("Content-Type", "application/json");
            }
            if (credential.Length > 0 && body != null && !(body is AdmissionRequest)) request.SetRequestHeader("Authorization", "Bearer " + credential);
            UnityWebRequestAsyncOperation going = null;
            try { going = request.SendWebRequest(); }
            catch (InvalidOperationException) { /* no network in this build */ }
            double deadline = Now + timeout + 1; // a browser can leave a request open
            while (going != null && !going.isDone && Now < deadline && request.downloadedBytes <= (ulong)RoomProtocol.MaxReplyBytes) yield return null;
            answer.Received = Now;
            if (going != null && going.isDone && request.result != UnityWebRequest.Result.ConnectionError)
            {
                answer.Status = request.responseCode;
                string text = request.downloadHandler.text;
                if (!string.IsNullOrEmpty(text) && text.Length <= RoomProtocol.MaxReplyBytes) answer.Text = text;
            }
            else if (going != null && !going.isDone) request.Abort();
            request.Dispose();
        }

        private static void Read(Answer answer)
        {
            if (answer.Text == null) return;
            try { answer.Reply = JsonUtility.FromJson<RoomReply>(answer.Text); }
            catch (ArgumentException) { } // a proxy's page is a failed connection
        }

        /// <summary>1 s, 2 s, 4 s … at most 15 s, each with a random part so that devices do not come back together.</summary>
        private static float Pause(int tries) => Mathf.Min(15f, Mathf.Pow(2f, Mathf.Clamp(tries - 1, 0, 5))) * UnityEngine.Random.Range(.6f, 1.2f);

        // ------------------------------------------------------------------ before a room
        /// <summary>Asks the service whether rooms are open and what is recorded. Also wakes a sleeping host.</summary>
        public void Ask()
        {
            if (Asking || State != Link.Outside) return;
            StartCoroutine(Asked());
        }

        private IEnumerator Asked()
        {
            Asking = true;
            Info = null;
            Problem = "";
            for (int tries = 1; ; tries++)
            {
                var answer = new Answer();
                yield return Send(RoomProtocol.Info, null, 45, answer);
                RoomInfo info = null;
                try { if (answer.Status == 200 && answer.Text != null) info = JsonUtility.FromJson<RoomInfo>(answer.Text); }
                catch (ArgumentException) { }
                if (info != null && !string.IsNullOrEmpty(info.protocol))
                {
                    if (info.protocol != RoomProtocol.Version || info.board != DevelopmentBoard.Ruleset) Problem = RoomError.Version;
                    else Info = info;
                    break;
                }
                if (origin == null || tries >= 3) { Problem = Network; break; }
                yield return new WaitForSecondsRealtime(Pause(tries));
            }
            Asking = false;
        }

        public void Create() => Admit(RoomProtocol.Create, "");
        public void Join(string code) => Admit(RoomProtocol.Join, code);

        private void Admit(string path, string code)
        {
            if (State != Link.Outside || Info == null || RetrySeconds > 0) return;
            StartCoroutine(Admitted(path, code));
        }

        /// <summary>The same private nonce until there is a clear answer, so that a lost reply never becomes a second seat.</summary>
        private string NonceFor(string what)
        {
            if (nonceFor != what || nonce.Length == 0) nonce = RoomBrowser.Random(24);
            nonceFor = what;
            return nonce;
        }

        private IEnumerator Admitted(string path, string code)
        {
            State = Link.Admitting;
            Problem = "";
            var request = new AdmissionRequest
            {
                protocol = RoomProtocol.Version, build = RoomSettings.Build, locale = CLSR.Simulation.Loc.Code, admissionId = NonceFor(path + code), notice = Info.notice, code = code, board = DevelopmentBoard.Ruleset,
            };
            for (int tries = 1; ; tries++)
            {
                var answer = new Answer();
                yield return Send(path, request, 20, answer);
                Read(answer);
                if (answer.Understood && answer.Reply.ok && answer.Reply.credential.Length > 0)
                {
                    credential = answer.Reply.credential;
                    roomId = answer.Reply.roomId;
                    Seat = answer.Reply.seat;
                    SurvivesReload = RoomBrowser.Store(JsonUtility.ToJson(new Kept { origin = origin, room = roomId, credential = credential, seat = Seat }));
                    Connected(answer);
                    yield break;
                }
                bool clear = answer.Understood && answer.Reply.error != RoomError.Unavailable;
                if (!clear && tries < 4) { yield return new WaitForSecondsRealtime(Pause(tries)); continue; }
                Refused(answer);
                if (clear) nonce = "";
                if (Problem == RoomError.Notice) Info = null; // it has to be read again
                State = Link.Outside;
                yield break;
            }
        }

        private void Refused(Answer answer)
        {
            Problem = answer.Understood ? answer.Reply.error : Network;
            if (Problem == RoomError.RateLimited) retryAt = Now + Math.Max(1, answer.Reply.retryAfterMs / 1000.0);
        }

        /// <summary>
        /// The player asks for this tab's own seat: after a reload, or to take it back from another tab. Only ever a press,
        /// never automatic, so two tabs cannot take it from each other in turns.
        /// </summary>
        public void Resume()
        {
            if (State == Link.Admitting || State == Link.Joined) return;
            Kept kept = ReadKept();
            bool fresh = View == null;
            if (kept != null) { credential = kept.credential; roomId = kept.room; Seat = kept.seat; }
            if (credential.Length == 0) return;
            StartCoroutine(Resumed(fresh));
        }

        private IEnumerator Resumed(bool fresh)
        {
            Link before = State;
            State = Link.Admitting;
            Problem = "";
            var request = new ResumeRequest { protocol = RoomProtocol.Version, build = RoomSettings.Build, locale = CLSR.Simulation.Loc.Code, resumeId = RoomBrowser.Random(24), fresh = fresh };
            for (int tries = 1; ; tries++)
            {
                var answer = new Answer();
                yield return Send(RoomProtocol.Resume, request, 20, answer);
                Read(answer);
                if (answer.Understood && answer.Reply.ok)
                {
                    Reloaded = fresh;
                    Connected(answer);
                    yield break;
                }
                bool clear = answer.Understood && answer.Reply.error != RoomError.Unavailable;
                if (!clear && tries < 5) { yield return new WaitForSecondsRealtime(Pause(tries)); continue; }
                Refused(answer);
                if (Problem == RoomError.Credential || Problem == RoomError.Closed) { RoomBrowser.Store(""); credential = ""; before = fresh ? Link.Outside : Link.Over; }
                State = before;
                yield break;
            }
        }

        public bool TakeReloaded()
        {
            bool was = Reloaded;
            Reloaded = false;
            return was;
        }

        // ------------------------------------------------------------------ in a room
        private void Connected(Answer answer)
        {
            nonce = "";
            lease = answer.Reply.lease;
            State = Link.Joined;
            failures = 0;
            cursor = 0;
            queue.Clear();
            wantedDraft = null;
            reports.Clear();
            reported = answer.Reply.eventSeq;
            knownLocale = answer.Reply.locale ?? "";
            localeSeq = 0;
            Heard(answer);
            RoomBrowser.Presence(origin + RoomProtocol.Sync, credential, lease);
            connection++;
            StartCoroutine(Poll(connection));
            StartCoroutine(Pump(connection));
            StartCoroutine(Reports(connection));
            StartCoroutine(Speak(connection));
        }

        private bool Live(int mine) => State == Link.Joined && connection == mine;

        /// <summary>Contact, clock and, when it is newer than what is on screen, the snapshot.</summary>
        private void Heard(Answer answer)
        {
            lastContact = answer.Received;
            failures = 0;
            RoomReply reply = answer.Reply;
            double rtt = answer.Received - answer.Sent;
            if (reply.serverTime > 0 && (rtt < clockRtt * 1.2 || Now - clockAt > 60) && rtt < 3)
            {
                clockRtt = rtt;
                clockAt = Now;
                clockAhead = reply.serverTime + rtt * 500 - answer.Received * 1000;
            }
            full = false;
            if (!reply.changed || reply.cursor <= cursor) return; // a delayed answer never brings an older board back
            cursor = reply.cursor;
            View = reply.snapshot;
            Revision++;
            if (View.phase == RoomPhase.Closed) RoomBrowser.Store("");
        }

        /// <summary>The service's clock in milliseconds, as well as this device can know it.</summary>
        public long ServerNow => (long)(Now * 1000 + clockAhead);
        public static int SecondsUntil(long serverTime) => Current == null ? 0 : Mathf.Max(0, Mathf.CeilToInt((serverTime - Current.ServerNow) / 1000f));
        /// <summary>The suggested time left in the shared step, frozen at zero and while a player is missing.</summary>
        public int SecondsLeft => View == null || !View.timer.has ? 0 : View.timer.running ? SecondsUntil(View.timer.endsAt) : Mathf.Max(0, Mathf.CeilToInt(View.timer.remainingMs / 1000f));

        /// <summary>The seat everyone is waiting for, or null.</summary>
        public WireSeat Missing => View == null || !View.paused ? null : View.seats.FirstOrDefault(s => s.state == SeatState.Reconnecting && s.number != Seat);

        /// <summary>True when the answer ends this connection for good.</summary>
        private bool Lost(Answer answer)
        {
            if (!answer.Understood || answer.Reply.ok) return false;
            string error = answer.Reply.error;
            if (error == RoomError.Lease) State = Link.OtherTab;
            else if (error == RoomError.Credential) { State = Link.Over; RoomBrowser.Store(""); }
            else return false;
            RoomBrowser.NoPresence();
            queue.Clear();
            wantedDraft = null;
            return true;
        }

        /// <summary>Nothing about this room can change any more, except perhaps the delivery of its record.</summary>
        private bool Settled => View != null && (View.phase == RoomPhase.Closed ||
            View.phase == RoomPhase.Complete && (View.save == SaveState.None || View.save == SaveState.Saved));

        private IEnumerator Poll(int mine)
        {
            while (Live(mine) && !Settled)
            {
                var answer = new Answer();
                yield return Send(RoomProtocol.Sync, new SyncRequest { lease = lease, cursor = cursor, full = full }, RoomProtocol.PollTimeoutSeconds, answer);
                if (!Live(mine)) yield break;
                Read(answer);
                if (Lost(answer)) yield break;
                if (answer.Understood && answer.Reply.ok)
                {
                    Heard(answer);
                    if (answer.Received - answer.Sent < .2) yield return new WaitForSecondsRealtime(.2f); // never a request for every frame
                    continue;
                }
                failures++;
                full = true; // whatever was missed comes back whole
                yield return new WaitForSecondsRealtime(answer.Understood && answer.Reply.retryAfterMs > 0 ? Mathf.Min(15f, answer.Reply.retryAfterMs / 1000f) : Pause(failures));
            }
        }

        /// <summary>
        /// Tells the service the language this player reads. The screens have changed already; this only follows. One request
        /// at a time and always the newest choice, so an older one cannot win, whatever is lost or late. It is no action of the
        /// game: it touches no queue, no step and no other seat. A reply to anything else never counts as a confirmation,
        /// because it may be older than the last choice.
        /// </summary>
        private IEnumerator Speak(int mine)
        {
            int tries = 0;
            while (Live(mine) && NamesLocale && !Settled)
            {
                if (CLSR.Simulation.Loc.Code == knownLocale) { yield return null; continue; }
                yield return new WaitForSecondsRealtime(.3f); // quick switching sends its last choice only
                string wanted = CLSR.Simulation.Loc.Code;
                if (!Live(mine)) yield break;
                if (wanted == knownLocale) continue;
                var answer = new Answer();
                yield return Send(RoomProtocol.Locale, new LocaleRequest { lease = lease, locale = wanted, seq = ++localeSeq }, RoomProtocol.CommandTimeoutSeconds, answer);
                if (!Live(mine)) yield break;
                Read(answer);
                if (Lost(answer)) yield break;
                if (answer.Understood && answer.Reply.ok)
                {
                    tries = 0;
                    knownLocale = answer.Reply.locale ?? "";
                    continue;
                }
                if (answer.Understood && (answer.Reply.error == RoomError.NotFound || answer.Reply.error == RoomError.BadRequest || answer.Reply.error == RoomError.Closed)) { knownLocale = ""; yield break; }
                yield return new WaitForSecondsRealtime(answer.Understood && answer.Reply.retryAfterMs > 0 ? Mathf.Min(15f, answer.Reply.retryAfterMs / 1000f) : Pause(++tries));
            }
        }

        // ------------------------------------------------------------------ actions
        /// <summary>
        /// Queues one action for the current shared step. It keeps its ID through every retry, so it takes effect at most
        /// once. <paramref name="done"/> hears the service's answer, also a refusal; it is not called when the room is lost.
        /// </summary>
        public void Do(string kind, Action<CommandRequest> fill = null, Action<RoomReply> done = null)
        {
            if (State != Link.Joined || View == null) return;
            // the language of a first display travels only to a service that knows the field
            CommandRequest request = kind == RoomCommand.MessageDisplayed && NamesLocale ? new DisplayRequest() : new CommandRequest();
            request.commandId = Id();
            request.phaseId = View.phaseId;
            request.round = View.round;
            request.kind = kind;
            fill?.Invoke(request);
            queue.Add(new Pending { Request = request, Done = done });
        }

        private static string Id()
        {
            string hex = RoomBrowser.Random(16);
            return hex.Substring(0, 8) + "-" + hex.Substring(8, 4) + "-" + hex.Substring(12, 4) + "-" + hex.Substring(16, 4) + "-" + hex.Substring(20);
        }

        /// <summary>Leaving or withdrawing goes before everything that has not been sent yet.</summary>
        public void End(bool withdraw, Action<RoomReply> done = null)
        {
            wantedDraft = null;
            if (queue.Count > 1) queue.RemoveRange(1, queue.Count - 1);
            Do(withdraw ? RoomCommand.Withdraw : RoomCommand.Leave, null, done);
        }

        /// <summary>The owner's whole plan. Quick changes are gathered; only the newest one is sent on.</summary>
        public void SetDraft(string[] targets)
        {
            if (State == Link.Joined && Owner) wantedDraft = targets;
        }

        private bool draftRefused;
        /// <summary>The service refused a change to the plan. Read once.</summary>
        public bool TakeDraftRefused()
        {
            bool was = draftRefused;
            draftRefused = false;
            return was;
        }

        private IEnumerator Pump(int mine)
        {
            int tries = 0;
            while (Live(mine))
            {
                if (queue.Count == 0 && wantedDraft != null)
                {
                    string[] targets = wantedDraft;
                    Do(RoomCommand.SetTeamDraft, q => { q.targets = targets; q.draftRevision = View.draft.revision; });
                    if (queue.Count > 0) queue[0].Draft = targets;
                }
                if (queue.Count == 0) { yield return null; continue; }
                Pending next = queue[0];
                next.Request.lease = lease;
                var answer = new Answer();
                yield return Send(RoomProtocol.Command, next.Request, RoomProtocol.CommandTimeoutSeconds, answer);
                if (!Live(mine)) yield break;
                Read(answer);
                if (Lost(answer)) yield break;
                string error = answer.Understood ? answer.Reply.error : Network;
                if (error == Network || error == RoomError.Unavailable || error == RoomError.RateLimited || error == RoomError.LookEarly)
                {
                    tries++;
                    if (error == Network) failures++;
                    yield return new WaitForSecondsRealtime(answer.Understood && answer.Reply.retryAfterMs > 0 ? Mathf.Min(15f, answer.Reply.retryAfterMs / 1000f) : Pause(tries));
                    continue; // the same action with the same ID
                }
                tries = 0;
                queue.Remove(next);
                if (answer.Reply.ok || answer.Reply.changed) Heard(answer);
                if (next.Draft != null)
                {
                    if (!answer.Reply.ok) { wantedDraft = null; draftRefused = true; full = true; Revision++; }
                    else if (wantedDraft == next.Draft) { wantedDraft = null; Revision++; }
                    if (!answer.Reply.ok) yield return new WaitForSecondsRealtime(.3f);
                }
                next.Done?.Invoke(answer.Reply);
            }
        }

        // ------------------------------------------------------------------ reports
        /// <summary>One fact of this player's own screen. The caller may still fill it in during the same frame.</summary>
        public void Report(WireEvent fact)
        {
            if (State != Link.Joined || View == null || !View.recorded || reportsEnd || reports.Count >= 2000) return;
            fact.seq = (reports.Count > 0 ? reports[reports.Count - 1].seq : reported) + 1;
            reports.Add(fact);
        }

        /// <summary>The game is over: what is left goes out now, and nothing follows.</summary>
        public void EndReports() => reportsEnd = true;

        private IEnumerator Reports(int mine)
        {
            double due = Now + 3;
            int tries = 0;
            while (Live(mine) && !reportsDone)
            {
                yield return null;
                bool last = reportsEnd && View.recorded;
                if (!View.recorded || reports.Count == 0 && !last || reports.Count < RoomProtocol.MaxEventsPerBatch / 2 && !last && Now < due) continue;
                due = Now + 3;
                WireEvent[] batch = reports.Take(RoomProtocol.MaxEventsPerBatch).ToArray();
                bool final = last && batch.Length == reports.Count;
                var answer = new Answer();
                yield return Send(RoomProtocol.Events, new EventsRequest { lease = lease, final = final, events = batch }, RoomProtocol.CommandTimeoutSeconds, answer);
                if (!Live(mine)) yield break;
                Read(answer);
                if (Lost(answer)) yield break;
                if (answer.Understood && answer.Reply.ok)
                {
                    tries = 0;
                    reported = Math.Max(reported, answer.Reply.eventSeq);
                    reports.RemoveAll(e => e.seq <= reported);
                    reportsDone = final && reports.Count == 0;
                    continue;
                }
                // closed for reports: the record is already complete, or this room has none
                if (answer.Understood && (answer.Reply.error == RoomError.Closed || answer.Reply.error == RoomError.NotAllowed)) { reports.Clear(); reportsDone = true; yield break; }
                yield return new WaitForSecondsRealtime(answer.Understood && answer.Reply.retryAfterMs > 0 ? answer.Reply.retryAfterMs / 1000f : Pause(++tries));
            }
        }
    }
}
