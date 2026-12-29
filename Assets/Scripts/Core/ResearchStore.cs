using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>Another program has the dataset open. Told apart by type, never by its words.</summary>
    public sealed class DatasetBusyException : IOException
    {
        private readonly Func<string> words;
        public DatasetBusyException(Func<string> words) => this.words = words;
        public override string Message => words();
    }

    /// <summary>
    /// Files for researcher-controlled runs, outside the project and the build. The running session is
    /// staged on its own; the dataset only ever receives finished sessions, by writing a complete new copy
    /// next to it, reading that copy back, and then swapping it in. A failure at any point leaves the
    /// previous dataset as it was and the staged session ready for another try.
    /// </summary>
    public sealed class ResearchStore
    {
        /// <summary>cedar_research.csv holds the earlier v1 sessions. It is left exactly as it is: another format gets another file.</summary>
        public const string DatasetName = "cedar_research_v2.csv";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        /// <param name="folder">Where the dataset lives.</param>
        /// <param name="forbidden">Folder that must never hold responses (the project or the build).</param>
        public ResearchStore(string folder, string forbidden = null)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder)) throw new ArgumentException(Loc.T("records.1238", "The research folder must be a full path."));
            Folder = Path.GetFullPath(folder);
            if (!string.IsNullOrEmpty(forbidden) && Inside(Folder, Path.GetFullPath(forbidden)))
                throw new ArgumentException(Loc.T("records.1239", "The research folder must be outside the project and the build."));
        }

        private static bool Inside(string path, string root)
        {
            string trimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(path.TrimEnd(Path.DirectorySeparatorChar), trimmed, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(trimmed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        public string Folder { get; }
        public string DatasetPath => Path.Combine(Folder, DatasetName);
        private string StagingFolder => Path.Combine(Folder, "staging_v2");
        private string StagePath(string sessionId) => Path.Combine(StagingFolder, sessionId + ".csv");

        private readonly Dictionary<string, int> staged = new Dictionary<string, int>();

        /// <summary>Appends the rows added since the last call to the session's own staging file.</summary>
        public void Stage(ResearchRecorder session)
        {
            Directory.CreateDirectory(StagingFolder);
            staged.TryGetValue(session.SessionId, out int written);
            // Closing a session changes its earlier rows (or drops them), so the file is written afresh.
            if (session.Finished) { Replace(StagePath(session.SessionId), session.ToCsv(), false); return; }
            var fresh = new List<ResearchRow>();
            for (int i = written; i < session.Rows.Count; i++) fresh.Add(session.Rows[i]);
            if (fresh.Count == 0) return;
            using (var stream = new FileStream(StagePath(session.SessionId), written == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                byte[] bytes = Utf8.GetBytes(ResearchCsv.Write(fresh, written == 0));
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            staged[session.SessionId] = session.Rows.Count;
        }

        /// <summary>Saves a finished session. Safe to repeat: the same session is never added twice.</summary>
        public ResearchDataset.MergeResult Commit(ResearchRecorder session)
        {
            if (!session.Finished) throw new InvalidOperationException(Loc.T("records.1240", "Only a closed session can be saved."));
            Stage(session);
            ResearchDataset.MergeResult result = MergeIn(session.Rows);
            Unstage(session.SessionId);
            return result;
        }

        /// <summary>Merges rows into the dataset and verifies the new file before it replaces the old one.</summary>
        public ResearchDataset.MergeResult MergeIn(IReadOnlyList<ResearchRow> incoming)
        {
            Directory.CreateDirectory(Folder);
            using (Lock())
            {
                var existing = File.Exists(DatasetPath) ? ResearchCsv.Read(File.ReadAllText(DatasetPath, Utf8)) : new List<ResearchRow>();
                ResearchDataset.MergeResult result = ResearchDataset.Merge(existing, incoming);
                if (result.Added > 0 || !File.Exists(DatasetPath)) Replace(DatasetPath, ResearchCsv.Write(result.Rows), true);
                return result;
            }
        }

        /// <summary>Writes a complete temporary file, reads it back, then swaps it in (keeping the last copy as .bak).</summary>
        private static void Replace(string path, string text, bool verify)
        {
            string fresh = path + ".new";
            byte[] bytes = Utf8.GetBytes(text);
            using (var stream = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (verify)
            {
                string back = File.ReadAllText(fresh, Utf8);
                if (back != text) throw new IOException(Loc.T("records.1241", "The research file could not be verified after writing."));
                ResearchDataset.Validate(ResearchCsv.Read(back));
            }
            if (File.Exists(path)) File.Replace(fresh, path, verify ? path + ".bak" : null);
            else File.Move(fresh, path);
        }

        private FileStream Lock()
        {
            try { return new FileStream(Path.Combine(Folder, ".cedar_research.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new DatasetBusyException(() => Loc.T("records.1242", "Another program is saving to the research file.")); }
        }

        private void Unstage(string sessionId)
        {
            staged.Remove(sessionId);
            if (File.Exists(StagePath(sessionId))) File.Delete(StagePath(sessionId));
        }

        public sealed class Recovery
        {
            /// <summary>Finished sessions whose earlier save had failed, now in the dataset.</summary>
            public int Saved;
            /// <summary>Sessions that never finished, kept as a status record only.</summary>
            public int Interrupted;
            /// <summary>Staged files that could not be read. They are left in place.</summary>
            public int Unreadable;
        }

        /// <summary>Picks up what earlier runs left behind. Call before a new session starts recording.</summary>
        public Recovery RecoverStaged()
        {
            var recovery = new Recovery();
            if (!Directory.Exists(StagingFolder)) return recovery;
            foreach (string path in Directory.GetFiles(StagingFolder, "*.csv"))
            {
                List<ResearchRow> rows;
                try { rows = ResearchRecorder.Recover(ReadStaged(File.ReadAllText(path, Encoding.UTF8))); }
                catch (ResearchDataException) { recovery.Unreadable++; continue; }
                MergeIn(rows);
                if (rows[rows.Count - 1]["session_status"] == "completed") recovery.Saved++; else recovery.Interrupted++;
                File.Delete(path);
            }
            return recovery;
        }

        /// <summary>Reads a staged file, ignoring a last record cut off by a crash.</summary>
        private static List<ResearchRow> ReadStaged(string text)
        {
            while (true)
            {
                try { return ResearchCsv.Read(text); }
                catch (ResearchDataException)
                {
                    int cut = text.TrimEnd('\n').LastIndexOf('\n');
                    if (cut <= ResearchCsv.HeaderLine.Length) throw;
                    text = text.Substring(0, cut + 1);
                }
            }
        }
    }
}
