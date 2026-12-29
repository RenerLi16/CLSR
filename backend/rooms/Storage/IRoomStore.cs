using System;
using System.Collections.Generic;

namespace CLSR.Rooms
{
    /// <summary>The action was not written. Whatever it changed in memory is thrown away.</summary>
    public sealed class StoreException : Exception
    {
        public StoreException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>Another room has this code, or had it a moment ago.</summary>
    public sealed class CodeTakenException : Exception { }

    /// <summary>No enrollment window is open, or it is full.</summary>
    public sealed class EnrollmentClosedException : Exception { }

    /// <summary>One finished record waiting for the private bucket. Created in the transaction that ends its game.</summary>
    public sealed class Upload
    {
        public const string Pending = "pending", Uploading = "uploading", Saved = "saved", Quarantined = "quarantined", Failed = "failed";
        public string SessionId, Key, Sha256, Status = Pending, LastError;
        public byte[] Bytes;
        public long Length, CreatedAt, NextAt, SavedAt;
        public int Attempts;
        /// <summary>False for a session of which only the status is kept.</summary>
        public bool Complete;
    }

    /// <summary>Everything one accepted action changes, written in one transaction or not at all.</summary>
    public sealed class RoomCommit
    {
        public string RoomId, State;
        /// <summary>New research rows, or (with <see cref="ReplaceRows"/>) all that may remain.</summary>
        public List<string> Rows = new();
        public bool ReplaceRows, Delete, UseEnrollment, ReturnEnrollment;
        public string ReserveCode, ReleaseCode;
        public long QuarantineUntil, Now;
        /// <summary>"round|seat|action" of single-use submissions. The store refuses a second one whatever its command ID.</summary>
        public List<string> Once = new();
        /// <summary>(seat, command ID, payload fingerprint).</summary>
        public (int seat, string command, string fingerprint)? Receipt;
        public Upload Upload;
    }

    public sealed class StoredRoom
    {
        public string Id, State;
        public List<string> Rows = new();
    }

    public sealed class EnrollmentWindow
    {
        public long Until;
        public int Remaining;
    }

    /// <summary>
    /// Where rooms live. One service process owns it. A second instance needs a shared transactional store and
    /// notifications between instances instead; see docs/OPERATIONS.md.
    /// </summary>
    public interface IRoomStore : IDisposable
    {
        bool Durable { get; }
        /// <summary>Null when new rooms may start, else a short reason for the operator.</summary>
        string Problem { get; }
        /// <summary>The last moment an earlier process was known to run, or 0.</summary>
        long LastSeen { get; }
        IReadOnlyList<StoredRoom> LoadAll();
        StoredRoom Load(string id);
        void Commit(RoomCommit commit);
        void Heartbeat(long now);
        bool Draining { get; set; }
        EnrollmentWindow Enrollment { get; set; }

        Upload Claim(long now);
        void Settle(string sessionId, string status, string error, long nextAt, long now);
        Upload Find(string sessionId);
        IReadOnlyList<Upload> Uploads();
        bool Retry(string sessionId, long now);
        /// <summary>Removes receipts older than the limit. Payloads are removed at once after a verified save.</summary>
        int PurgeReceipts(long before);
    }
}
