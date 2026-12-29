using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>A problem with a research file. Messages name lines, columns and opaque keys, never cell contents.</summary>
    public sealed class ResearchDataException : Exception
    {
        private readonly Func<string> words;
        public ResearchDataException(string message) : base(message) { }
        /// <summary>A message in the language in which it is read.</summary>
        public ResearchDataException(Func<string> words) => this.words = words;
        public override string Message => words != null ? words() : base.Message;
    }

    /// <summary>
    /// One event. Cells hold their decoded values by column; the typed setters are the only way in, so a
    /// misspelled column, a number in a code column or a comma decimal cannot reach the file.
    /// </summary>
    public sealed class ResearchRow
    {
        private readonly string[] cells;

        public ResearchRow() : this(ResearchSchema.Table) { }

        public ResearchRow(ResearchTable table)
        {
            Table = table;
            cells = new string[table.Columns.Count];
        }

        /// <summary>The format this row belongs to. Rows of two formats never share a file.</summary>
        public ResearchTable Table { get; }
        public string this[string column] => cells[At(column)] ?? "";
        public bool Has(string column) => !string.IsNullOrEmpty(cells[At(column)]);

        private int At(string column)
        {
            int i = Table.IndexOf(column);
            if (i < 0) throw new ArgumentException(Loc.T("file.column", "Unknown research column {0}.", column));
            return i;
        }

        private ResearchRow Put(string column, string value, params ResearchType[] types)
        {
            int i = At(column);
            if (Array.IndexOf(types, Table.Columns[i].Type) < 0)
                throw new ArgumentException(Loc.T("file.type", "Wrong value type for research column {0}.", column));
            if (!string.IsNullOrEmpty(value)) cells[i] = value;
            return this;
        }

        /// <summary>Codes, IDs, text or JSON. Null and empty mean missing.</summary>
        public ResearchRow Set(string column, string value)
        {
            int i = At(column);
            if (!string.IsNullOrEmpty(value) && Table.Columns[i].Type == ResearchType.Code && !IsCode(value))
                throw new ArgumentException(Loc.T("file.code", "Not a code for research column {0}.", column));
            return Put(column, value, ResearchType.Code, ResearchType.Id, ResearchType.Text, ResearchType.Json);
        }

        public ResearchRow Set(string column, int? value) => Set(column, (long?)value);
        public ResearchRow Set(string column, long? value) =>
            Put(column, value?.ToString(CultureInfo.InvariantCulture), ResearchType.Integer);
        public ResearchRow Set(string column, double? value) =>
            Put(column, value.HasValue ? Math.Round(value.Value, 3).ToString("0.###", CultureInfo.InvariantCulture) : null, ResearchType.Number);
        public ResearchRow Set(string column, bool? value) =>
            Put(column, value.HasValue ? value.Value ? "true" : "false" : null, ResearchType.Flag);

        /// <summary>A compact JSON array of IDs; an empty list is written as [] (a real value).</summary>
        public ResearchRow Set(string column, IEnumerable<string> ids) =>
            Put(column, ids == null ? null : JsonArray(ids), ResearchType.Json);

        public static string JsonArray(IEnumerable<string> ids)
        {
            var json = new StringBuilder("[");
            foreach (string id in ids)
            {
                if (json.Length > 1) json.Append(',');
                json.Append(SupportSnapshot.Quote(id));
            }
            return json.Append(']').ToString();
        }

        public static bool IsCode(string value)
        {
            foreach (char c in value)
                if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_')) return false;
            return value.Length > 0;
        }

        internal string Cell(int i) => cells[i] ?? "";

        /// <summary>Checks a decoded cell read from a file against its column type.</summary>
        internal void Load(int i, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            bool ok = Table.Columns[i].Type switch
            {
                ResearchType.Code => IsCode(value),
                ResearchType.Integer => long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
                ResearchType.Number => double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _),
                ResearchType.Flag => value == "true" || value == "false",
                ResearchType.Json => value[0] == '[' || value[0] == '{',
                _ => true,
            };
            if (!ok) throw new ResearchDataException(() => Loc.T("file.value", "invalid value in column {0}", Table.Columns[i].Name));
            cells[i] = value;
        }

        public string SessionId => this["session_id"];
        public string EventType => this["event_type"];
        public int Seq => int.TryParse(this["seq"], NumberStyles.None, CultureInfo.InvariantCulture, out int seq) ? seq : 0;
        public long ElapsedMs => long.TryParse(this["elapsed_ms"], NumberStyles.None, CultureInfo.InvariantCulture, out long ms) ? ms : -1;

        public bool SameAs(ResearchRow other)
        {
            if (Table != other.Table) return false;
            for (int i = 0; i < cells.Length; i++)
                if (Cell(i) != other.Cell(i)) return false;
            return true;
        }
    }

    /// <summary>UTF-8 text, one fixed header, RFC 4180 quoting, reversible spreadsheet-formula escaping.</summary>
    public static class ResearchCsv
    {
        private const string Escaped = "escaped_fields";
        public static string HeaderLine => HeaderOf(ResearchSchema.Table);
        public static string HeaderOf(ResearchTable table) => string.Join(",", table.Header);

        public static string Write(IEnumerable<ResearchRow> rows, bool header = true) => Write(rows, ResearchSchema.Table, header);

        public static string Write(IEnumerable<ResearchRow> rows, ResearchTable table, bool header = true)
        {
            var csv = new StringBuilder();
            if (header) csv.Append(HeaderOf(table)).Append('\n');
            foreach (ResearchRow row in rows)
            {
                if (row.Table != table) throw new ResearchDataException("A row belongs to another schema version.");
                WriteRow(csv, row);
            }
            return csv.ToString();
        }

        private static void WriteRow(StringBuilder csv, ResearchRow row)
        {
            List<string> escaped = null;
            int escapedAt = row.Table.IndexOf(Escaped);
            for (int i = 0; i < row.Table.Columns.Count; i++)
            {
                if (i > 0) csv.Append(',');
                string value = i == escapedAt ? escaped == null ? "" : ResearchRow.JsonArray(escaped) : row.Cell(i);
                if (row.Table.Columns[i].Type == ResearchType.Text && LooksLikeFormula(value))
                {
                    (escaped ??= new List<string>()).Add(row.Table.Columns[i].Name);
                    value = "'" + value;
                }
                Field(csv, value);
            }
            csv.Append('\n');
        }

        /// <summary>
        /// Spreadsheets may run text that starts with = + - @ (or their full-width forms), also after
        /// white space, or that starts with a tab or line break. Quoting alone does not stop that.
        /// </summary>
        public static bool LooksLikeFormula(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            if (value[0] == '\t' || value[0] == '\r' || value[0] == '\n') return true;
            foreach (char c in value)
            {
                if (char.IsWhiteSpace(c) || c == '\u200B' || c == '\uFEFF') continue;
                return "=+-@\uFF1D\uFF0B\uFF0D\uFF20".IndexOf(c) >= 0;
            }
            return false;
        }

        private static void Field(StringBuilder csv, string value)
        {
            bool quote = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ||
                value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[value.Length - 1]));
            if (!quote) { csv.Append(value); return; }
            csv.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
        }

        /// <summary>Splits CSV text into records. Line breaks inside quotes are kept exactly.</summary>
        public static List<string[]> Split(string text)
        {
            var records = new List<string[]>();
            var fields = new List<string>();
            var field = new StringBuilder();
            int line = 1, i = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
            bool started = false;
            void EndField() { fields.Add(field.ToString()); field.Clear(); }
            while (i < text.Length)
            {
                char c = text[i];
                started = true;
                if (c == '"')
                {
                    if (field.Length > 0) throw new ResearchDataException(() => Loc.T("file.quote", "Line {0}: a quote inside an unquoted field.", line));
                    int opened = line;
                    i++;
                    while (true)
                    {
                        if (i >= text.Length) throw new ResearchDataException(() => Loc.T("file.unclosed", "Line {0}: an opening quote is never closed.", opened));
                        if (text[i] == '"')
                        {
                            if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i += 2; continue; }
                            i++;
                            break;
                        }
                        if (text[i] == '\n') line++;
                        field.Append(text[i++]);
                    }
                    if (i < text.Length && text[i] != ',' && text[i] != '\n' && text[i] != '\r')
                        throw new ResearchDataException(() => Loc.T("file.after", "Line {0}: text after a closing quote.", line));
                    if (i >= text.Length || text[i] != ',') continue;
                    EndField();
                    i++;
                    continue;
                }
                if (c == ',') { EndField(); i++; continue; }
                if (c == '\n' || c == '\r')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    i++;
                    line++;
                    EndField();
                    records.Add(fields.ToArray());
                    fields.Clear();
                    started = false;
                    continue;
                }
                field.Append(c);
                i++;
            }
            if (started || fields.Count > 0) { EndField(); records.Add(fields.ToArray()); }
            return records;
        }

        /// <summary>Reads and decodes a research file. Any other header is refused.</summary>
        public static List<ResearchRow> Read(string text) => Read(text, ResearchSchema.Table);

        public static List<ResearchRow> Read(string text, ResearchTable table)
        {
            List<string[]> records = Split(text);
            if (records.Count == 0) throw new ResearchDataException(() => Loc.T("file.1020", "The file is empty."));
            string[] header = records[0];
            bool same = header.Length == table.Header.Count;
            for (int i = 0; same && i < header.Length; i++) same = header[i] == table.Header[i];
            if (!same) throw new ResearchDataException(() => Loc.T("file.header", "The header does not match {0}.", table.Version));
            var rows = new List<ResearchRow>();
            for (int r = 1; r < records.Count; r++) rows.Add(Decode(records[r], r + 1, table));
            return rows;
        }

        internal static ResearchRow Decode(string[] fields, int record, ResearchTable table)
        {
            if (fields.Length != table.Columns.Count)
                throw new ResearchDataException(() => Loc.T("file.fields", "Record {0}: {1} fields instead of {2}.", record, fields.Length, table.Columns.Count));
            var row = new ResearchRow(table);
            int escapedAt = table.IndexOf(Escaped);
            var escaped = new HashSet<string>();
            string list = fields[escapedAt];
            if (list.Length > 0)
                foreach (string name in list.Trim('[', ']').Split(','))
                {
                    string column = name.Trim('"');
                    int at = table.IndexOf(column);
                    if (at < 0 || table.Columns[at].Type != ResearchType.Text || !escaped.Add(column))
                        throw new ResearchDataException(() => Loc.T("file.escaped", "Record {0}: escaped_fields is not valid.", record));
                }
            for (int i = 0; i < fields.Length; i++)
            {
                if (i == escapedAt) continue;
                string value = fields[i];
                if (escaped.Contains(table.Columns[i].Name))
                {
                    if (value.Length == 0 || value[0] != '\'') throw new ResearchDataException(() => Loc.T("file.marker", "Record {0}: an escaped field lost its marker.", record));
                    value = value.Substring(1);
                }
                try { row.Load(i, value); }
                catch (ResearchDataException problem) { throw new ResearchDataException(() => Loc.T("file.record", "Record {0}: {1}.", record, problem.Message)); }
            }
            return row;
        }
    }

    /// <summary>Checks and merges finished sessions into one dataset.</summary>
    public static class ResearchDataset
    {
        public static readonly string[] Statuses = { "completed", "stopped", "withdrawn", "interrupted" };

        /// <summary>Throws when the rows are not a set of complete, internally consistent sessions.</summary>
        public static void Validate(IReadOnlyList<ResearchRow> rows)
        {
            var sessions = new Dictionary<string, List<ResearchRow>>();
            foreach (ResearchRow row in rows)
            {
                if (row.Table != rows[0].Table || row["schema_version"] != row.Table.Version) throw new ResearchDataException(() => Loc.T("file.1026", "A row uses another schema version."));
                if (!row.Has("session_id") || row.Seq < 1) throw new ResearchDataException(() => Loc.T("file.1027", "A row has no session key."));
                if (!sessions.TryGetValue(row.SessionId, out List<ResearchRow> list)) sessions[row.SessionId] = list = new List<ResearchRow>();
                list.Add(row);
            }
            foreach (KeyValuePair<string, List<ResearchRow>> session in sessions) ValidateSession(session.Key, session.Value);
        }

        private static void ValidateSession(string id, List<ResearchRow> rows)
        {
            ResearchDataException Bad(string what) => new ResearchDataException(() => Loc.T("file.session", "Session {0}: {1}", id, what));
            string status = rows[rows.Count - 1]["session_status"], eligible = rows[0]["main_analysis_eligible"];
            if (Array.IndexOf(Statuses, status) < 0) throw Bad(Loc.T("file.1029", "no final status."));
            var questions = new HashSet<string>();
            long last = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                ResearchRow row = rows[i];
                string at = Loc.T("file.at", " at seq {0}.", row.Seq);
                if (row.Seq != i + 1) throw Bad(Loc.T("file.1031", "sequence numbers are not 1, 2, 3… in order") + at);
                if (row.ElapsedMs < last) throw Bad(Loc.T("file.1032", "time runs backwards") + at);
                last = row.ElapsedMs;
                if (!row.Table.Events.ContainsKey(row.EventType)) throw Bad(Loc.T("file.1033", "unknown event type") + at);
                if ((row.EventType == "session_start") != (i == 0)) throw Bad(Loc.T("file.1034", "session_start must be the first row, once") + at);
                if ((row.EventType == "session_complete") != (i == rows.Count - 1)) throw Bad(Loc.T("file.1035", "session_complete must be the last row, once") + at);
                if (row["session_status"] != status || row["main_analysis_eligible"] != eligible) throw Bad(Loc.T("file.1036", "status or eligibility differs between rows") + at);
                if (row.EventType == "survey_item" && !questions.Add(row["round"] + "|" + row["player_slot"] + "|" + row["form_id"] + "|" + row["question_id"]))
                    throw Bad(Loc.T("file.1037", "a question is recorded twice") + at);
            }
            if (eligible == "true" && (status != "completed" || rows[0]["run_kind"] != "study")) throw Bad(Loc.T("file.1038", "marked eligible but not a completed study run."));
        }

        public sealed class MergeResult
        {
            public readonly List<ResearchRow> Rows = new List<ResearchRow>();
            public int Added, AlreadyPresent, Sessions;
        }

        /// <summary>
        /// Existing rows plus any new ones, sessions in order of arrival. An identical row is harmless; the
        /// same key with other contents stops the merge. Neither input is changed.
        /// </summary>
        public static MergeResult Merge(IReadOnlyList<ResearchRow> existing, IReadOnlyList<ResearchRow> incoming)
        {
            Validate(existing);
            Validate(incoming);
            if (existing.Count > 0 && incoming.Count > 0 && existing[0].Table != incoming[0].Table)
                throw new ResearchDataException("Single-device and online files are kept apart.");
            var result = new MergeResult();
            var order = new List<string>();
            var sessions = new Dictionary<string, SortedDictionary<int, ResearchRow>>();
            void Take(ResearchRow row, bool isNew)
            {
                if (!sessions.TryGetValue(row.SessionId, out SortedDictionary<int, ResearchRow> list))
                {
                    sessions[row.SessionId] = list = new SortedDictionary<int, ResearchRow>();
                    order.Add(row.SessionId);
                }
                if (list.TryGetValue(row.Seq, out ResearchRow present))
                {
                    if (!present.SameAs(row)) throw new ResearchDataException(() => Loc.T("file.conflict", "Session {0}: conflicting copies of seq {1}.", row.SessionId, row.Seq));
                    if (isNew) result.AlreadyPresent++;
                    return;
                }
                list.Add(row.Seq, row);
                if (isNew) result.Added++;
            }
            foreach (ResearchRow row in existing) Take(row, false);
            foreach (ResearchRow row in incoming) Take(row, true);
            foreach (string id in order) result.Rows.AddRange(sessions[id].Values);
            result.Sessions = order.Count;
            Validate(result.Rows);
            return result;
        }
    }
}
