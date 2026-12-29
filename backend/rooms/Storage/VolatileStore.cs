using System;
using System.Collections.Generic;
using System.Linq;

namespace CLSR.Rooms
{
    /// <summary>A disposable preview: rooms end with the process. It never holds a research record.</summary>
    public sealed class VolatileStore : IRoomStore
    {
        private readonly object gate = new();
        private readonly Dictionary<string, string> rooms = new();
        private readonly Dictionary<string, long> codes = new(); // digest → free again at (long.MaxValue while in use)
        private readonly HashSet<string> once = new();

        public bool Durable => false;
        public string Problem => null;
        public long LastSeen => 0;
        public bool Draining { get; set; }
        public EnrollmentWindow Enrollment { get; set; }

        public IReadOnlyList<StoredRoom> LoadAll() => Array.Empty<StoredRoom>();

        public StoredRoom Load(string id)
        {
            lock (gate) return rooms.TryGetValue(id, out string state) ? new StoredRoom { Id = id, State = state } : null;
        }

        public void Commit(RoomCommit c)
        {
            if (c.Rows.Count > 0 || c.Upload != null) throw new StoreException("A disposable service cannot keep research data.");
            lock (gate)
            {
                foreach (string code in codes.Where(e => e.Value <= c.Now).Select(e => e.Key).ToList()) codes.Remove(code);
                if (c.ReserveCode != null && codes.ContainsKey(c.ReserveCode)) throw new CodeTakenException();
                foreach (string action in c.Once) if (once.Contains(c.RoomId + "|" + action)) throw new StoreException("A single-use action arrived twice.");
                if (c.UseEnrollment)
                {
                    if (Enrollment == null || Enrollment.Remaining < 1 || Enrollment.Until <= c.Now) throw new EnrollmentClosedException();
                    Enrollment.Remaining--;
                }
                if (c.ReturnEnrollment && Enrollment != null) Enrollment.Remaining++;
                if (c.ReserveCode != null) codes[c.ReserveCode] = long.MaxValue;
                if (c.ReleaseCode != null) codes[c.ReleaseCode] = c.QuarantineUntil;
                foreach (string action in c.Once) once.Add(c.RoomId + "|" + action);
                if (!c.Delete) { rooms[c.RoomId] = c.State; return; }
                rooms.Remove(c.RoomId);
                once.RemoveWhere(a => a.StartsWith(c.RoomId + "|", StringComparison.Ordinal));
            }
        }

        public void Heartbeat(long now) { }
        public Upload Claim(long now) => null;
        public void Settle(string sessionId, string status, string error, long nextAt, long now) { }
        public Upload Find(string sessionId) => null;
        public IReadOnlyList<Upload> Uploads() => Array.Empty<Upload>();
        public bool Retry(string sessionId, long now) => false;
        public int PurgeReceipts(long before) => 0;
        public void Dispose() { }
    }
}
