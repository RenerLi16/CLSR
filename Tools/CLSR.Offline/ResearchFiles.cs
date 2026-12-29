using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CLSR.Simulation;

namespace CLSR.Offline
{
    /// <summary>
    /// Research CSV utilities for a researcher's computer. They use the game's own reader, writer and merge
    /// rules, print counts and opaque keys only, and never print responses. Single-device files and online-room files
    /// are two formats: each command recognises the format by the header, and nothing ever mixes them.
    /// </summary>
    internal static class ResearchFiles
    {
        public static int Run(string root, string[] args)
        {
            try
            {
                switch (args.FirstOrDefault())
                {
                    case "merge" when args.Length >= 3: return Merge(args[1], args.Skip(2).ToArray());
                    case "check" when args.Length == 2: return Check(args[1]);
                    case "decode" when args.Length == 3: return Decode(args[1], args[2]);
                    case "dictionary":
                        foreach ((string file, string dictionary) in Dictionaries())
                        {
                            string path = Path.Combine(root, "Tools", "ResearchData", file);
                            Directory.CreateDirectory(Path.GetDirectoryName(path));
                            File.WriteAllText(path, dictionary, new UTF8Encoding(false));
                            Console.WriteLine("Wrote " + path);
                        }
                        return 0;
                }
            }
            catch (Exception problem) when (problem is ResearchDataException || problem is IOException || problem is UnauthorizedAccessException || problem is DecoderFallbackException)
            {
                Console.Error.WriteLine("Stopped, nothing was changed: " + (problem is DecoderFallbackException ? "a file is not UTF-8." : problem.Message));
                return 1;
            }
            Console.WriteLine("Usage: dotnet run -c Release -- research merge OUT.csv IN.csv [IN.csv ...]\n" +
                "                                        research check FILE.csv\n" +
                "                                        research decode IN.csv OUT.csv   (plain text, without spreadsheet protection)\n" +
                "                                        research dictionary");
            return 2;
        }

        /// <summary>The dictionaries of the current formats, and of the earlier ones, whose files stay readable.</summary>
        public static IEnumerable<(string file, string text)> Dictionaries()
        {
            const string single = "Research CSV data dictionary", rooms = "Online research CSV data dictionary", earlier = " (earlier format, reading only)";
            yield return ("DATA_DICTIONARY.md", ResearchSchema.Dictionary());
            yield return ("ONLINE_DATA_DICTIONARY.md", OnlineResearch.Table.Dictionary(rooms, "backend/rooms/Research/OnlineResearchSchema.cs"));
            yield return ("DATA_DICTIONARY_V1.md", ResearchSchema.TableV1.Dictionary(single + earlier, "Assets/Scripts/Core/ResearchSchema.cs"));
            yield return ("ONLINE_DATA_DICTIONARY_V1.md", OnlineResearch.TableV1.Dictionary(rooms + earlier, "backend/rooms/Research/OnlineResearchSchema.cs"));
        }

        private static List<ResearchRow> Read(string path)
        {
            try
            {
                string text = File.ReadAllText(path, new UTF8Encoding(false, true));
                return ResearchCsv.Read(text, FormatOf(text));
            }
            catch (ResearchDataException problem) { throw new ResearchDataException(Path.GetFileName(path) + ": " + problem.Message); }
        }

        /// <summary>By the header line alone. Anything unknown is read as the single-device format, whose reader then says what is wrong.</summary>
        internal static ResearchTable FormatOf(string text)
        {
            int end = text.IndexOf('\n');
            string header = (end < 0 ? text : text.Substring(0, end)).TrimEnd('\r').Replace("\"", "");
            foreach (ResearchTable table in new[] { ResearchSchema.TableV1, OnlineResearch.Table, OnlineResearch.TableV1 })
                if (header == ResearchCsv.HeaderOf(table)) return table;
            return ResearchSchema.Table;
        }

        private static void Validate(List<ResearchRow> rows)
        {
            if (rows.Count > 0 && (rows[0].Table == OnlineResearch.Table || rows[0].Table == OnlineResearch.TableV1)) OnlineResearch.Validate(rows);
            else ResearchDataset.Validate(rows);
        }

        /// <summary>Adds the sessions of every input to OUT (created if missing). Safe to repeat.</summary>
        private static int Merge(string output, string[] inputs)
        {
            output = Path.GetFullPath(output);
            var rows = File.Exists(output) ? Read(output) : new List<ResearchRow>();
            int added = 0, present = 0;
            foreach (string input in inputs)
            {
                ResearchDataset.MergeResult result;
                try { result = ResearchDataset.Merge(rows, Read(input)); }
                catch (ResearchDataException problem) { throw new ResearchDataException(Path.GetFileName(input) + ": " + problem.Message); }
                rows = result.Rows;
                added += result.Added;
                present += result.AlreadyPresent;
            }
            ResearchTable format = rows.Count > 0 ? rows[0].Table : ResearchSchema.Table;
            string text = ResearchCsv.Write(rows, format), fresh = output + ".new";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(fresh, text, new UTF8Encoding(false));
            Validate(ResearchCsv.Read(File.ReadAllText(fresh), format));
            if (File.Exists(output)) File.Replace(fresh, output, output + ".bak"); else File.Move(fresh, output);
            Console.WriteLine($"{output}: {rows.Select(r => r.SessionId).Distinct().Count()} sessions, {rows.Count} rows ({added} added, {present} already present).");
            return 0;
        }

        private static int Check(string path)
        {
            List<ResearchRow> rows = Read(path);
            Validate(rows);
            Console.WriteLine($"{path}: valid {(rows.Count > 0 ? rows[0].Table.Version : ResearchSchema.Version)}, {rows.Count} rows.");
            foreach (var session in rows.GroupBy(r => r.SessionId))
            {
                ResearchRow first = session.First();
                Console.WriteLine($"  {session.Key}  {first["run_kind"]}, {first["condition"]}, {first["survey_version"]}, {first["session_status"]}, " +
                    $"eligible={first["main_analysis_eligible"]}, {session.Count()} rows, {session.Count(r => r.EventType == "survey_item")} survey items, " +
                    $"{session.Count(r => r.EventType == "round_result")} rounds");
            }
            return 0;
        }

        private static int Decode(string input, string output)
        {
            List<ResearchRow> rows = Read(input);
            ResearchTable format = rows.Count > 0 ? rows[0].Table : ResearchSchema.Table;
            var csv = new StringBuilder(ResearchCsv.HeaderOf(format)).Append('\n');
            foreach (ResearchRow row in rows)
                csv.Append(string.Join(",", format.Header.Select(c => "\"" + row[c].Replace("\"", "\"\"") + "\""))).Append('\n');
            File.WriteAllText(output, csv.ToString(), new UTF8Encoding(false));
            Console.WriteLine("Wrote " + output + ". Do not open this copy in a spreadsheet: formulas in answers are live.");
            return 0;
        }
    }
}
