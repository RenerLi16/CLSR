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
    /// rules, print counts and opaque keys only, and never print responses.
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
                        string path = Path.Combine(root, "Tools", "ResearchData", "DATA_DICTIONARY.md");
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllText(path, ResearchSchema.Dictionary(), new UTF8Encoding(false));
                        Console.WriteLine("Wrote " + path);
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

        private static List<ResearchRow> Read(string path)
        {
            try { return ResearchCsv.Read(File.ReadAllText(path, new UTF8Encoding(false, true))); }
            catch (ResearchDataException problem) { throw new ResearchDataException(Path.GetFileName(path) + ": " + problem.Message); }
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
            string text = ResearchCsv.Write(rows), fresh = output + ".new";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(fresh, text, new UTF8Encoding(false));
            ResearchDataset.Validate(ResearchCsv.Read(File.ReadAllText(fresh)));
            if (File.Exists(output)) File.Replace(fresh, output, output + ".bak"); else File.Move(fresh, output);
            Console.WriteLine($"{output}: {rows.Select(r => r.SessionId).Distinct().Count()} sessions, {rows.Count} rows ({added} added, {present} already present).");
            return 0;
        }

        private static int Check(string path)
        {
            List<ResearchRow> rows = Read(path);
            ResearchDataset.Validate(rows);
            Console.WriteLine($"{path}: valid {ResearchSchema.Version}, {rows.Count} rows.");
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
            var csv = new StringBuilder(ResearchCsv.HeaderLine).Append('\n');
            foreach (ResearchRow row in rows)
                csv.Append(string.Join(",", ResearchSchema.Header.Select(c => "\"" + row[c].Replace("\"", "\"\"") + "\""))).Append('\n');
            File.WriteAllText(output, csv.ToString(), new UTF8Encoding(false));
            Console.WriteLine("Wrote " + output + ". Do not open this copy in a spreadsheet: formulas in answers are live.");
            return 0;
        }
    }
}
