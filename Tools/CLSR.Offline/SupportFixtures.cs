using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CLSR.Simulation;

namespace CLSR.Offline
{
    /// <summary>
    /// Support requests written by the game's own serializer from played V3 games, for the Python tests, and the
    /// public board that the hosted service accepts. Public facts only: no survivor count of an unreached site,
    /// no telescope target and no player reaches these files. "dotnet run -c Release -- fixtures" rewrites them.
    /// </summary>
    public static class SupportFixtures
    {
        public const string BoardFile = "backend/stage5/resources/hosted_board_v3.json";
        public const string RequestsFile = "backend/tests/fixtures/cedar_v3_requests.json";

        /// <summary>One played game: what each player looks at, and what the team locks, by the labels players see.</summary>
        public sealed class Play
        {
            public string Name;
            public string[][] Looks, Plans;
        }

        public static readonly Play[] Plays =
        {
            new Play { Name = "reference", Looks = new[] { S("D1", "D2", "C1"), S("B1", "B2", "A1"), S("C2", "C3", "A2"), S("B3", null, null) }, Plans = new[] { S("D2"), S("C1"), S("B4"), S("A4") } },
            new Play { Name = "nobody", Looks = new[] { S(null, null, null), S(null, null, null), S(null, null, null), S(null, null, null) }, Plans = new[] { S(), S(), S(), S() } },
        };

        private static string[] S(params string[] sites) => sites;

        /// <summary>Plays to each provisional lock and hands the history over, then finishes the round with the same plan.</summary>
        public static void Run(ScenarioSpec spec, Play play, Action<GameHistory, RescueSimulation> atLock, bool swapPlayers = false)
        {
            SiteNames names = SiteNames.Cedar;
            var sim = new RescueSimulation(spec);
            var history = new GameHistory(sim.Scenario.RulesetId, sim.View());
            for (int r = 0; r < play.Plans.Length; r++)
            {
                for (int p = 0; p < 3; p++)
                {
                    string look = play.Looks[r][p];
                    if (look == null) sim.SkipObservation(p);
                    else if (sim.BeginObservation(p, names.Id(look)) != ObservationError.None || !sim.CompleteObservation(p)) throw new InvalidOperationException("look at " + look);
                }
                sim.ReleaseObservations();
                Need(history.Release(sim.View()), history);
                string[] plan = play.Plans[r].Select(names.Id).ToArray();
                var proposals = new List<SupportProposal> { new SupportProposal(plan, "access", null), new SupportProposal(new string[0], null, null), new SupportProposal(new[] { "R1" }, "other", "C1") };
                if (swapPlayers) proposals.Reverse();
                Need(history.LockProvisional(sim.View(), plan, proposals), history);
                atLock(history, sim);
                Need(history.LockFinal(sim.View(), plan), history);
                Need(history.Resolve(sim.Submit(plan.Select(id => new Leg(id, 0)).ToList(), r + 1), sim.View()), history);
            }
        }

        private static void Need(bool ok, GameHistory history)
        {
            if (!ok) throw new InvalidOperationException("history: " + history.Problem);
        }

        /// <summary>Every request of every play, for both roles, with fixed routing tokens so the file is reproducible.</summary>
        public static string Requests(ScenarioSpec spec)
        {
            var lines = new List<string>();
            foreach (Play play in Plays)
                foreach (string condition in new[] { StudyProtocol.DirectRecommendation, StudyProtocol.ConstructiveDissent })
                    Run(spec, play, (history, sim) =>
                    {
                        int round = history.Current.Round;
                        string json = SupportEnvelope.Build(history, condition, SupportRoute.OpenAi, Token(play.Name, condition, "request", round));
                        lines.Add(json.Replace(history.Token, Token(play.Name, condition, "game", 0)).Replace(history.Current.LockId, Token(play.Name, condition, "lock", round)));
                    });
            return "[\n" + string.Join(",\n", lines) + "\n]\n";
        }

        private static string Token(params object[] parts)
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            return string.Concat(hash.ComputeHash(Encoding.UTF8.GetBytes(string.Join("|", parts))).Take(16).Select(b => b.ToString("x2")));
        }

        /// <summary>The board exactly as the serializer writes it, one site or branch per line.</summary>
        public static string Board(ScenarioSpec spec)
        {
            using JsonDocument first = JsonDocument.Parse(Requests(spec));
            string json = first.RootElement[0].GetProperty("input").GetProperty("board").GetRawText();
            return Regex.Replace(json, @"(\[|,)(\{)", "$1\n    $2").Replace("}]", "}\n  ]").Replace(",\"sites\"", ",\n  \"sites\"").Replace(",\"branches\"", ",\n  \"branches\"") + "\n";
        }

        public static int Write(string root, ScenarioSpec spec)
        {
            foreach ((string file, string text) in new[] { (BoardFile, Board(spec)), (RequestsFile, Requests(spec)) })
            {
                string path = Path.Combine(root, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, text);
                Console.WriteLine("wrote " + file);
            }
            return 0;
        }
    }
}
