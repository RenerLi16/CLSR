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
    /// Support requests written by the game's own serializer from played games, for the Python tests, and the public
    /// boards that the services accept. Public facts only: no survivor count of an unreached site and no player reaches
    /// these files. The counts are invented, some of them wrong. "dotnet run -c Release -- fixtures" rewrites them.
    /// The files of the earlier contracts (cedar_v3_requests.json, cedar_v4_*.json, hosted_board_v3.json) are records and are never rewritten.
    /// </summary>
    public static class SupportFixtures
    {
        public const string ExampleFile = "backend/stage5/examples/request_cedar_answers_round3.json";

        public static string BoardFile(string board) => "backend/stage5/resources/board_" + board + ".json";
        public static string RequestsFile(string board) => "backend/tests/fixtures/" + (board == CedarBalance.Ruleset ? "cedar_v5_requests.json" :
            board == CedarBalance.Release ? "cedar_v5_release_requests.json" : board == CedarBalance.FinalRound ? "cedar_v5_final_round_requests.json" : "cedar_v5_candidate_requests.json");

        /// <summary>One played game: what each player looks at and reports, and what the team locks, by the labels players see.</summary>
        public sealed class Play
        {
            public string Name;
            /// <summary>A null look was begun and lost: it is used and adds nothing.</summary>
            public string[][] Looks, Plans;
            /// <summary>The count after each look; null is the answer Unsure, and a missing row is three times Unsure.</summary>
            public int?[][] Counts;
            /// <summary>What the team finally sends when that differs from its provisional plan.</summary>
            public string[][] Finals;
            public string[] Final(int r) => Finals?[r] ?? Plans[r];
        }

        public static readonly Play[] Plays =
        {
            new Play { Name = "reference", Looks = new[] { S("D1", "D2", "C1"), S("B1", "B2", "A1"), S("C2", "C3", "A2"), S("B3", null, null) }, Plans = new[] { S("D2"), S("C1"), S("B4"), S("A4") },
                Counts = new[] { N(1, 4, null), N(1, 0, 0), N(0, 0, 2), N(0, null, null) } },
            new Play { Name = "nobody", Looks = new[] { S(null, null, null), S(null, null, null), S(null, null, null), S(null, null, null) }, Plans = new[] { S(), S(), S(), S() } },
            // The state of the brief's acceptance example: a draft for all points in round 3, then something else.
            new Play { Name = "third_round", Looks = new[] { S("D1", "D2", "B1"), S("A1", "A2", "B2"), S("B3", "B4", "C1"), S("C2", null, "D3") }, Plans = new[] { S("D2"), S("B1"), S("B3", "B4", "C1"), S("A3") },
                Counts = new[] { null, null, N(0, 4, 2), N(0, null, 1) }, Finals = new[] { null, null, S("B4", "C1"), null } },
            // Three different counts for one site, an over-reported total, and an exhausted branch in the draft.
            new Play { Name = "disputed", Looks = new[] { S("B2", "B2", "B2"), S("D1", "D2", "A1"), S("D3", "D3", "C1"), S("A1", "C2", "B3") }, Plans = new[] { S("B1"), S("D2"), S("D3"), S("B3", "C1") },
                Counts = new[] { N(0, 2, 4), N(4, 4, null), N(0, 1, 2), N(0, 4, null) } },
        };

        /// <summary>
        /// The games of the V5 boards, the release and the final-round candidate. Their prices and people differ, so they need their own. The counts of "worked"
        /// and "paid_prefix" are right; those of "disputed" are not.
        /// </summary>
        public static readonly Play[] FinalRoundPlays =
        {
            // The worked example of Cedar 17. In round 3 the team first drafts both leaves and then keeps one point more.
            new Play { Name = "worked", Looks = new[] { S("A1", "A2", "C1"), S("C2", "C3", "C4"), S("A3", "A4", "D1"), S("B1", "B2", "D2") }, Plans = new[] { S("C1"), S("A1"), S("A3", "A4"), S("C5") },
                Counts = new[] { N(2, 3, 1), N(4, 0, 2), N(2, 2, 0), N(0, 0, 1) }, Finals = new[] { null, null, S("A3"), null } },
            new Play { Name = "nobody", Looks = Plays[1].Looks, Plans = Plays[1].Plans },
            // A draft of D1 that becomes C1, a wait that lets a point expire, and C2 paid for in round 3: C5 is then near.
            new Play { Name = "paid_prefix", Looks = new[] { S("C1", "C2", "D1"), S("C3", "C4", "A1"), S("A2", "B1", "D2"), S("C5", null, null) }, Plans = new[] { S("D1"), S("D1"), S("C2"), S("A2", "C5") },
                Counts = new[] { N(1, 4, 0), N(0, 2, 2), N(3, 0, 1), N(4, null, null) }, Finals = new[] { S("C1"), S(), null, null } },
            // Three different counts for one site, an over-reported branch, and a last round that needs all 8 points.
            new Play { Name = "disputed", Looks = new[] { S("A1", "A1", "A1"), S("D1", "D2", "C1"), S("A2", "B1", "C2"), S("A4", null, "C3") }, Plans = new[] { S(), S("A1"), S("D2"), S("C5") },
                Counts = new[] { N(0, 2, 4), N(4, 4, null), N(3, 0, null), N(2, null, 0) }, Finals = new[] { null, null, S("A3", "C1"), null } },
        };

        public static Play[] PlaysOn(string board) => CedarBalance.IsV5(board) ? FinalRoundPlays : Plays;

        /// <summary>The one play whose third lock is the shared example of the documentation.</summary>
        public static Play Example => FinalRoundPlays[0];
        private static int?[] N(params int?[] counts) => counts;

        private static string[] S(params string[] sites) => sites;

        /// <summary>Plays to each provisional lock and hands the history over, then finishes the round with the same plan.</summary>
        public static void Run(ScenarioSpec spec, Play play, Action<GameHistory, RescueSimulation> atLock, bool swapPlayers = false)
        {
            SiteNames names = SiteNames.For(spec.RulesetId);
            var sim = new RescueSimulation(spec);
            var history = new GameHistory(sim.Scenario.RulesetId, sim.View());
            for (int r = 0; r < play.Plans.Length; r++)
            {
                for (int p = 0; p < 3; p++)
                {
                    string look = play.Looks[r][p];
                    if (look == null) Lose(sim, p);
                    else if (sim.BeginObservation(p, names.Id(look)) != ObservationError.None || !sim.CompleteObservation(p) || !sim.SubmitReport(p, Said(play.Counts?[r]?[p])))
                        throw new InvalidOperationException(play.Name + ": look at " + look + " in round " + (r + 1));
                }
                sim.ReleaseObservations();
                Need(history.Release(sim.View()), history);
                string[] plan = play.Plans[r].Select(names.Id).ToArray();
                var proposals = new List<SupportProposal> { new SupportProposal(plan, "access", null), new SupportProposal(new string[0], null, null), new SupportProposal(new[] { "R1" }, "other", "C1") };
                if (swapPlayers) proposals.Reverse();
                Need(history.LockProvisional(sim.View(), plan, proposals), history);
                atLock(history, sim);
                string[] final = play.Final(r).Select(names.Id).ToArray();
                Need(history.LockFinal(sim.View(), final), history);
                Need(history.Resolve(sim.Submit(final.Select(id => new Leg(id, 0)).ToList(), r + 1), sim.View()), history);
            }
        }

        /// <summary>Shorthand of the invented games: a missing number stands for the answer Unsure. The game itself never reads one that way.</summary>
        public static SightAnswer Said(int? count) => count is int number ? SightAnswer.Count(number) : SightAnswer.Unsure;

        /// <summary>One player's look that begins and is cut short, or the settled slot of a round with nothing in range.</summary>
        public static void Lose(RescueSimulation sim, int player)
        {
            List<string> sites = sim.ObservableSites();
            bool done = sites.Count == 0 ? sim.SettleWithoutTarget(player) : sim.BeginObservation(player, sites[0]) == ObservationError.None && sim.InterruptObservation(player);
            if (!done) throw new InvalidOperationException("player " + (player + 1) + " cannot lose a look now");
        }

        private static void Need(bool ok, GameHistory history)
        {
            if (!ok) throw new InvalidOperationException("history: " + history.Problem);
        }

        /// <summary>Every request of every play, for both roles, with fixed routing tokens so the file is reproducible.</summary>
        public static string Requests(ScenarioSpec spec)
        {
            var lines = new List<string>();
            foreach (Play play in PlaysOn(spec.RulesetId))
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

        /// <summary>The third lock of the example play as a question, for the documentation and the preview command.</summary>
        public static string ExampleRequest(ScenarioSpec spec)
        {
            string found = null;
            Run(spec, Example, (history, sim) =>
            {
                if (history.Current.Round != 3) return;
                string json = SupportEnvelope.Build(history, StudyProtocol.ConstructiveDissent, "simulation", Token("example", "request"));
                found = json.Replace(history.Token, Token("example", "game")).Replace(history.Current.LockId, Token("example", "lock"));
            });
            return found + "\n";
        }

        /// <summary>The board exactly as the serializer writes it, one site or branch per line.</summary>
        public static string Board(ScenarioSpec spec)
        {
            using JsonDocument first = JsonDocument.Parse(Requests(spec));
            string json = first.RootElement[0].GetProperty("input").GetProperty("board").GetRawText();
            return Regex.Replace(json, @"(\[|,)(\{)", "$1\n  $2").Replace(",\"sites\"", ",\n \"sites\"").Replace(",\"branches\"", ",\n \"branches\"") + "\n";
        }

        public static int Write(string root, Func<string, ScenarioSpec> load)
        {
            var files = new List<(string, string)>();
            foreach (string board in CedarBalance.Boards)
            {
                ScenarioSpec spec = load(board);
                files.Add((BoardFile(board), Board(spec)));
                files.Add((RequestsFile(board), Requests(spec)));
                if (board == CedarBalance.Release) files.Add((ExampleFile, ExampleRequest(spec)));
            }
            foreach ((string file, string text) in files)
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
