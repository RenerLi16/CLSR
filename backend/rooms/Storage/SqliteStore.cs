using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace CLSR.Rooms
{
    /// <summary>
    /// One SQLite file in WAL mode on a private persistent disk. Room states, research rows and waiting records are
    /// encrypted; codes, command IDs and single-use keys are keyed digests or opaque. The server process holds an
    /// exclusive lock file; the operator's commands open the same database beside it for short transactions.
    /// </summary>
    public sealed class SqliteStore : IRoomStore
    {
        private const string Schema = @"
CREATE TABLE IF NOT EXISTS service (name TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS rooms (id TEXT PRIMARY KEY, updated INTEGER NOT NULL, state BLOB NOT NULL) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS codes (code TEXT PRIMARY KEY, free_at INTEGER NOT NULL) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS once (room TEXT NOT NULL, action TEXT NOT NULL, PRIMARY KEY (room, action)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS receipts (room TEXT NOT NULL, seat INTEGER NOT NULL, command TEXT NOT NULL, fingerprint TEXT NOT NULL, PRIMARY KEY (room, seat, command)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS research_rows (room TEXT NOT NULL, n INTEGER NOT NULL, line BLOB NOT NULL, PRIMARY KEY (room, n)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS outbox (session TEXT PRIMARY KEY, object_key TEXT NOT NULL UNIQUE, payload BLOB, sha256 TEXT NOT NULL, length INTEGER NOT NULL,
    complete INTEGER NOT NULL, status TEXT NOT NULL, attempts INTEGER NOT NULL DEFAULT 0, created INTEGER NOT NULL, next_at INTEGER NOT NULL, saved INTEGER NOT NULL DEFAULT 0, error TEXT) WITHOUT ROWID;";

        private readonly object gate = new();
        private readonly SqliteConnection db;
        private readonly FileStream claim;
        private readonly Secrets secrets;
        private readonly string path;
        private readonly long maxBytes;

        /// <param name="serve">True for the one server process, false for an operator command beside it.</param>
        public SqliteStore(string path, Secrets secrets, int maxMegabytes, bool serve)
        {
            this.path = path;
            this.secrets = secrets;
            maxBytes = maxMegabytes * 1024L * 1024L;
            if (serve)
            {
                try { claim = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { throw new BadSettingException("Another room service already uses CLSR_ROOM_STORE. Run exactly one instance."); }
            }
            else if (!File.Exists(path)) throw new BadSettingException("CLSR_ROOM_STORE does not exist yet. The first start of the service creates it.");
            db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = serve ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 5 }.ToString());
            db.Open();
            if (serve && !OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Run("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA secure_delete=ON; PRAGMA busy_timeout=5000;");
            if (!serve) return;
            Run(Schema);
            CheckKey();
            LastSeen = long.TryParse(Setting("heartbeat"), out long seen) ? seen : 0;
            // An interrupted transfer is safe to repeat: the same bytes go to the same key, and only if it is empty.
            Run("UPDATE outbox SET status = 'pending' WHERE status = 'uploading';");
        }

        public bool Durable => true;
        public long LastSeen { get; }

        public string Problem
        {
            get
            {
                try
                {
                    long used = Size(path) + Size(path + "-wal");
                    if (used > maxBytes) return "storage_full";
                    lock (gate) Scalar("SELECT 1");
                    return null;
                }
                catch (Exception problem) when (problem is SqliteException or IOException) { return "storage_unavailable"; }
            }
        }

        private static long Size(string file) => File.Exists(file) ? new FileInfo(file).Length : 0;

        /// <summary>A wrong key must stop the start, not surface later as unreadable rooms.</summary>
        private void CheckKey()
        {
            string expected = secrets.Digest("key", "check"), stored = Setting("key_check");
            if (stored == null) SetSetting("key_check", expected);
            else if (stored != expected) throw new BadSettingException("CLSR_ROOM_DATA_KEY is not the key this store was written with.");
        }

        // ------------------------------------------------------------------ rooms
        public IReadOnlyList<StoredRoom> LoadAll()
        {
            lock (gate)
            {
                var ids = new List<string>();
                using (SqliteCommand command = Command("SELECT id FROM rooms"))
                using (SqliteDataReader reader = command.ExecuteReader()) while (reader.Read()) ids.Add(reader.GetString(0));
                var rooms = new List<StoredRoom>();
                foreach (string id in ids) if (Load(id) is StoredRoom room) rooms.Add(room);
                return rooms;
            }
        }

        public StoredRoom Load(string id)
        {
            lock (gate)
            {
                if (Scalar("SELECT state FROM rooms WHERE id = $a", id) is not byte[] state) return null;
                var room = new StoredRoom { Id = id, State = Encoding.UTF8.GetString(secrets.Open(state, "room|" + id)) };
                using SqliteCommand command = Command("SELECT n, line FROM research_rows WHERE room = $a ORDER BY n", id);
                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read()) room.Rows.Add(Encoding.UTF8.GetString(secrets.Open((byte[])reader[1], "row|" + id + "|" + reader.GetInt64(0))));
                return room;
            }
        }

        public void Commit(RoomCommit c)
        {
            lock (gate)
            {
                try
                {
                    using SqliteTransaction transaction = db.BeginTransaction(deferred: false);
                    Write(c);
                    transaction.Commit();
                }
                catch (SqliteException problem) { throw new StoreException("The room store refused a write (" + problem.SqliteErrorCode + ").", problem); }
            }
        }

        private void Write(RoomCommit c)
        {
            Run("DELETE FROM codes WHERE free_at <= $a", c.Now);
            if (c.ReserveCode != null && Run("INSERT OR IGNORE INTO codes (code, free_at) VALUES ($a, $b)", c.ReserveCode, long.MaxValue) == 0) throw new CodeTakenException();
            if (c.ReleaseCode != null) Run("UPDATE codes SET free_at = $b WHERE code = $a", c.ReleaseCode, c.QuarantineUntil);
            if (c.UseEnrollment)
            {
                EnrollmentWindow open = Enrollment;
                if (open == null || open.Remaining < 1 || open.Until <= c.Now) throw new EnrollmentClosedException();
                open.Remaining--;
                Enrollment = open;
            }
            if (c.ReturnEnrollment && Enrollment is EnrollmentWindow window) { window.Remaining++; Enrollment = window; }
            foreach (string action in c.Once) Run("INSERT INTO once (room, action) VALUES ($a, $b)", c.RoomId, action); // a second one breaks the key
            if (c.Receipt is (int seat, string command, string fingerprint))
                Run("INSERT INTO receipts (room, seat, command, fingerprint) VALUES ($a, $b, $c, $d)", c.RoomId, seat, command, fingerprint);
            if (c.ReplaceRows || c.Delete) Run("DELETE FROM research_rows WHERE room = $a", c.RoomId);
            if (c.Upload is Upload u)
                Run("INSERT INTO outbox (session, object_key, payload, sha256, length, complete, status, created, next_at) VALUES ($a, $b, $c, $d, $e, $f, 'pending', $g, $g)",
                    u.SessionId, u.Key, secrets.Seal(u.Bytes, "upload|" + u.SessionId), u.Sha256, u.Length, u.Complete ? 1 : 0, u.CreatedAt);
            if (c.Delete)
            {
                foreach (string table in new[] { "once", "receipts" }) Run("DELETE FROM " + table + " WHERE room = $a", c.RoomId);
                Run("DELETE FROM rooms WHERE id = $a", c.RoomId);
                return;
            }
            Run("INSERT INTO rooms (id, updated, state) VALUES ($a, $b, $c) ON CONFLICT (id) DO UPDATE SET updated = $b, state = $c",
                c.RoomId, c.Now, secrets.Seal(Encoding.UTF8.GetBytes(c.State), "room|" + c.RoomId));
            if (c.Rows.Count == 0) return;
            long n = Scalar("SELECT COALESCE(MAX(n), 0) FROM research_rows WHERE room = $a", c.RoomId) is long last ? last : 0;
            foreach (string line in c.Rows)
            {
                n++;
                Run("INSERT INTO research_rows (room, n, line) VALUES ($a, $b, $c)", c.RoomId, n, secrets.Seal(Encoding.UTF8.GetBytes(line), "row|" + c.RoomId + "|" + n));
            }
        }

        // ------------------------------------------------------------------ delivery
        public Upload Claim(long now)
        {
            lock (gate)
            {
                Upload next = null;
                // There is one worker, so "uploading" here means that its last answer could not be written down.
                foreach (Upload upload in Uploads()) if (upload.Status is Upload.Pending or "uploading" && upload.NextAt <= now && (next == null || upload.NextAt < next.NextAt)) next = upload;
                if (next == null || Run("UPDATE outbox SET status = 'uploading', attempts = attempts + 1 WHERE session = $a AND status IN ('pending', 'uploading')", next.SessionId) != 1) return null;
                next.Attempts++;
                next.Bytes = secrets.Open((byte[])Scalar("SELECT payload FROM outbox WHERE session = $a", next.SessionId), "upload|" + next.SessionId);
                return next;
            }
        }

        public void Settle(string sessionId, string status, string error, long nextAt, long now)
        {
            lock (gate)
            {
                bool saved = status == Upload.Saved;
                Run("UPDATE outbox SET status = $b, error = $c, next_at = $d, saved = $e, payload = CASE WHEN $f = 1 THEN NULL ELSE payload END WHERE session = $a",
                    sessionId, status, error, nextAt, saved ? now : 0L, saved ? 1 : 0);
                if (saved) Run("PRAGMA wal_checkpoint(TRUNCATE);"); // the purged payload leaves the log as well
            }
        }

        /// <summary>The staged bytes of an unsaved record, for the operator's own export.</summary>
        public byte[] Staged(string sessionId)
        {
            lock (gate) return Scalar("SELECT payload FROM outbox WHERE session = $a", sessionId) is byte[] sealedBytes ? secrets.Open(sealedBytes, "upload|" + sessionId) : null;
        }

        public Upload Find(string sessionId)
        {
            foreach (Upload upload in Uploads()) if (upload.SessionId == sessionId) return upload;
            return null;
        }

        public IReadOnlyList<Upload> Uploads()
        {
            lock (gate)
            {
                var list = new List<Upload>();
                using SqliteCommand command = Command("SELECT session, object_key, sha256, length, complete, status, attempts, created, next_at, saved, error FROM outbox ORDER BY created");
                using SqliteDataReader r = command.ExecuteReader();
                while (r.Read())
                    list.Add(new Upload
                    {
                        SessionId = r.GetString(0), Key = r.GetString(1), Sha256 = r.GetString(2), Length = r.GetInt64(3), Complete = r.GetInt64(4) == 1, Status = r.GetString(5),
                        Attempts = r.GetInt32(6), CreatedAt = r.GetInt64(7), NextAt = r.GetInt64(8), SavedAt = r.GetInt64(9), LastError = r.IsDBNull(10) ? null : r.GetString(10),
                    });
                return list;
            }
        }

        public bool Retry(string sessionId, long now)
        {
            lock (gate) return Run("UPDATE outbox SET status = 'pending', attempts = 0, next_at = $b WHERE session = $a AND status IN ('failed', 'quarantined', 'pending')", sessionId, now) == 1;
        }

        public int PurgeReceipts(long before)
        {
            lock (gate) return Run("DELETE FROM outbox WHERE status = 'saved' AND saved < $a", before);
        }

        // ------------------------------------------------------------------ service settings
        public void Heartbeat(long now) { lock (gate) SetSetting("heartbeat", now.ToString(System.Globalization.CultureInfo.InvariantCulture)); }

        public bool Draining
        {
            get { lock (gate) return Setting("draining") == "1"; }
            set { lock (gate) SetSetting("draining", value ? "1" : "0"); }
        }

        public EnrollmentWindow Enrollment
        {
            get
            {
                lock (gate)
                {
                    string[] parts = (Setting("enrollment") ?? "").Split('|');
                    return parts.Length == 2 && long.TryParse(parts[0], out long until) && int.TryParse(parts[1], out int left) ? new EnrollmentWindow { Until = until, Remaining = left } : null;
                }
            }
            set { lock (gate) SetSetting("enrollment", value == null ? "" : value.Until + "|" + value.Remaining); }
        }

        private string Setting(string name) => Scalar("SELECT value FROM service WHERE name = $a", name) as string;
        private void SetSetting(string name, string value) => Run("INSERT INTO service (name, value) VALUES ($a, $b) ON CONFLICT (name) DO UPDATE SET value = $b", name, value);

        // ------------------------------------------------------------------ SQL
        private SqliteCommand Command(string sql, params object[] values)
        {
            SqliteCommand command = db.CreateCommand();
            command.CommandText = sql;
            for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + (char)('a' + i), values[i] ?? DBNull.Value);
            return command;
        }

        private int Run(string sql, params object[] values)
        {
            using SqliteCommand command = Command(sql, values);
            return command.ExecuteNonQuery();
        }

        private object Scalar(string sql, params object[] values)
        {
            using SqliteCommand command = Command(sql, values);
            return command.ExecuteScalar();
        }

        public void Dispose()
        {
            db.Dispose();
            claim?.Dispose();
        }
    }
}
