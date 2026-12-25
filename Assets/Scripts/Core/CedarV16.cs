using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CLSR.Simulation
{
    // Cedar Valley "v16" rules: prepared three-day plan cards and one paid scouting decision,
    // made once before the first dispatch. Engine-independent (no UnityEngine), so the same
    // data, replay, vote aggregation and message checks run in the game, in the Editor
    // self-test and in the offline tool.
    //
    // Source of truth for the cards and the scouting schedules: the frozen reference
    //   CascadeLab_v16_for_Rener/experiments/cedar_v16e/v16e_plans.json   (version "v16e")
    // with v16e_core.py / v16e_engine.py for vote aggregation, conditional schedules and replay,
    // and 02_v16_最终参数与规则规格卡.md for the Cedar parameters. Only the small set of values
    // Unity needs is packaged here; Tools/v16/verify_cedar_v16_port.py checks it against the
    // reference JSON. Nothing in this file changes the standard Cedar rules or scenario asset:
    // the v16 field is derived in memory from the authored Cedar scenario.

    public enum CedarV16Trial
    {
        /// <summary>Three cliff-free cards; an old faint echo is the only sign of people at the C3 upper tents.</summary>
        NeedProbe,
        /// <summary>Two cards, one betting on the whole Cliff Pass line and one safe; a strong but uncertain sighting.</summary>
        NoNeedProbe,
    }

    /// <summary>One prepared plan card: a complete three-day schedule. Never edited by players.</summary>
    public sealed class CedarV16Card
    {
        public CedarV16Card(string tag, int score, int scoreLow, Leg[][] days)
        {
            Tag = tag;
            Score = score;
            ScoreLow = scoreLow;
            Days = days;
        }

        /// <summary>Reference identity, e.g. "S11" (the reference labels cards by their true-field score).</summary>
        public string Id => "S" + Score.ToString(CultureInfo.InvariantCulture);
        /// <summary>Reference tag: safe / safe2 / safe3 (three-card trial), bet / safe (two-card trial). Internal only.</summary>
        public string Tag { get; }
        /// <summary>Dispatcher estimate if the sighting is real (true field).</summary>
        public int Score { get; }
        /// <summary>Dispatcher estimate if the doubtful area is empty.</summary>
        public int ScoreLow { get; }
        public Leg[][] Days { get; }
        public bool IsBet => Tag == "bet";
        public bool TouchesCliffPass => CedarV16.VisitsBranch(Days, 'C');
        public int PointsUsed => CedarV16.TotalPoints(Days);
    }

    public sealed class CedarV16Replay
    {
        public int Total;
        public int SpentTotal;
        public bool Legal = true;
        public string Error = "";
        public readonly List<DayOutcome> Days = new List<DayOutcome>();
        public readonly List<int> PoolBefore = new List<int>();
        public readonly List<int> PoolAfter = new List<int>();
    }

    /// <summary>One player's private answers in a voting round.</summary>
    public sealed class CedarV16Vote
    {
        /// <summary>Displayed letter index (0 = A). -1 = unanswered.</summary>
        public int Letter = -1;
        /// <summary>Yes = spend one point to verify. Null = unanswered.</summary>
        public bool? Scout;
        /// <summary>0..100, as in the reference aggregation.</summary>
        public int Confidence = 50;

        public bool Complete => Letter >= 0 && Scout.HasValue;
        public CedarV16Vote Clone() => new CedarV16Vote { Letter = Letter, Scout = Scout, Confidence = Confidence };
    }

    public sealed class CedarV16Tally
    {
        public bool Scout;
        public int Letter;
        public int ScoutYes;
        public int ScoutNo;
        public int Valid;
        public int[] LetterCounts = new int[0];
        /// <summary>True when the card choice needed the confidence / letter-order tie break.</summary>
        public bool CardTieBroken;
        /// <summary>True when the scouting choice needed the confidence tie break.</summary>
        public bool ScoutTieBroken;
    }

    /// <summary>Stable mapping from displayed letters (A, B, C) to card identities for one run.</summary>
    public sealed class CedarV16Deck
    {
        private readonly int[] letterToCard;

        private CedarV16Deck(CedarV16Trial trial, int[] mapping, int seed, bool shuffled)
        {
            Trial = trial;
            letterToCard = mapping;
            Seed = seed;
            Shuffled = shuffled;
        }

        public CedarV16Trial Trial { get; }
        public int Seed { get; }
        public bool Shuffled { get; }
        public int Count => letterToCard.Length;

        /// <summary>
        /// The reference shuffles which card carries which letter (random.Random(seed).shuffle).
        /// Here: Fisher-Yates over System.Random(seed). shuffle=false keeps reference order (A = first card).
        /// </summary>
        public static CedarV16Deck Create(CedarV16Trial trial, int seed, bool shuffle)
        {
            int count = CedarV16.Cards(trial).Count;
            var map = new int[count];
            for (int i = 0; i < count; i++) map[i] = i;
            if (shuffle)
            {
                var random = new Random(seed);
                for (int i = count - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    int swap = map[i];
                    map[i] = map[j];
                    map[j] = swap;
                }
            }
            return new CedarV16Deck(trial, map, seed, shuffle);
        }

        public static string LetterName(int letter) => ((char)('A' + letter)).ToString();
        public int CardIndex(int letter) => letterToCard[letter];
        public CedarV16Card Card(int letter) => CedarV16.Cards(Trial)[letterToCard[letter]];

        public int LetterOf(string cardId)
        {
            for (int letter = 0; letter < letterToCard.Length; letter++)
                if (Card(letter).Id == cardId) return letter;
            return -1;
        }

        public int LetterOfTag(string tag)
        {
            for (int letter = 0; letter < letterToCard.Length; letter++)
                if (Card(letter).Tag == tag) return letter;
            return -1;
        }

        /// <summary>"A=S11,B=S9,C=S10" for logs.</summary>
        public string Describe()
        {
            var parts = new List<string>();
            for (int letter = 0; letter < Count; letter++)
                parts.Add(LetterName(letter) + "=" + Card(letter).Id + ":" + Card(letter).Tag);
            return string.Join(",", parts);
        }
    }

    public static class CedarV16
    {
        public const string Version = "v16e";
        public const string SourceFile = "experiments/cedar_v16e/v16e_plans.json";

        // ----- Parameters (02_v16 parameter card, Cedar Valley). Scoped to the alternative mode.
        public const int Days = 3;
        public const int StartPool = 6;
        public const int DailyCap = 5;
        public const int MaxExpeditions = 2;
        public const int CacheReward = 5;   // N3, read from the authored scenario at run time
        public const int ScoutCost = 1;
        public const int BudgetWithoutScouting = StartPool + CacheReward;              // 11
        public const int BudgetWithScouting = StartPool - ScoutCost + CacheReward;     // 10

        /// <summary>Final guidance for the uncertain-clue trial is 35-40%; the single default is 35%.</summary>
        public const int NeedProbePriorPercent = 35;
        /// <summary>The reference script's calibration run (documented, not used by default).</summary>
        public const int NeedProbeCalibrationPriorPercent = 30;
        public const int NoNeedProbePriorPercent = 85;

        /// <summary>The recorded name of the area; <see cref="VerifiedArea"/> is the one on screen.</summary>
        public const string VerifiedAreaName = "Cliff Pass, including the C3 upper tents";
        public static string VerifiedArea => Loc.T("dispatcher.917", "Cliff Pass, including the C3 upper tents");
        public static readonly string[] CliffPassNodes = { "C1", "C2", "C3" };

        // ----- Reference payoffs on the true field (verification targets)
        public const int ScoutPayoff = 13;            // probe_plan on pool 5
        public const int ScoutFalseAlarmPayoff = 10;  // both false-alarm re-plans on pool 5

        private static Leg L(string target, int points) => new Leg(target, points);
        private static Leg[] D(params Leg[] legs) => legs;

        private static readonly CedarV16Card[] NeedProbeCards =
        {
            new CedarV16Card("safe", 11, 11, new[] { D(L("N3", 3), L("C1", 1)), D(L("R3", 3)), D(L("W4", 4)) }),
            new CedarV16Card("safe2", 10, 10, new[] { D(L("N3", 3)), D(L("R3", 3)), D(L("W4", 4)) }),
            new CedarV16Card("safe3", 9, 9, new[] { D(L("N3", 3)), D(L("R3", 3)), D(L("W3", 3)) }),
        };

        private static readonly CedarV16Card[] NoNeedProbeCards =
        {
            new CedarV16Card("bet", 14, 8, new[] { D(L("N3", 3)), D(L("R3", 3)), D(L("W2", 2), L("C3", 3)) }),
            new CedarV16Card("safe", 9, 9, new[] { D(L("N3", 3)), D(L("R3", 3)), D(L("W3", 3)) }),
        };

        /// <summary>probe_plan: the dispatcher's 10-point schedule when the scouts find people on Cliff Pass.</summary>
        public static readonly Leg[][] ScoutScheduleOccupied = { D(L("N3", 3)), D(L("W4", 4)), D(L("C3", 3)) };
        /// <summary>probe_plan_empty_need: the re-plan if only the C3 upper tents turn out empty.</summary>
        public static readonly Leg[][] ScoutScheduleUpperTentsEmpty = { D(), D(L("N3", 3), L("W2", 2)), D(L("R3", 3), L("C2", 2)) };
        /// <summary>probe_plan_empty_no: the re-plan if the whole Cliff Pass line turns out empty.</summary>
        public static readonly Leg[][] ScoutScheduleCliffEmpty = { D(L("N3", 3)), D(L("W4", 4)), D(L("R3", 3)) };

        public static IReadOnlyList<CedarV16Card> Cards(CedarV16Trial trial) =>
            trial == CedarV16Trial.NeedProbe ? NeedProbeCards : NoNeedProbeCards;

        /// <summary>Internal trial code (logs and researcher screens only).</summary>
        public static string Code(CedarV16Trial trial) => trial == CedarV16Trial.NeedProbe ? "NEED_PROBE" : "NO_NEED_PROBE";

        public static bool TryParse(string code, out CedarV16Trial trial)
        {
            trial = CedarV16Trial.NeedProbe;
            if (string.IsNullOrEmpty(code)) return false;
            string normal = code.Trim().ToUpperInvariant().Replace('-', '_');
            if (normal == "NEED_PROBE" || normal == "NEED" || normal == "THREE") { trial = CedarV16Trial.NeedProbe; return true; }
            if (normal == "NO_NEED_PROBE" || normal == "NO_NEED" || normal == "TWO") { trial = CedarV16Trial.NoNeedProbe; return true; }
            return false;
        }

        public static int PriorPercent(CedarV16Trial trial) =>
            trial == CedarV16Trial.NeedProbe ? NeedProbePriorPercent : NoNeedProbePriorPercent;

        /// <summary>Nodes whose survivors the paid scouting resolves in this trial's hypothesis.</summary>
        public static string[] HypothesisNodes(CedarV16Trial trial) =>
            trial == CedarV16Trial.NeedProbe ? new[] { "C3" } : new[] { "C1", "C2", "C3" };

        /// <summary>The reference's false-alarm world for a trial: the doubtful survivors set to zero.</summary>
        public static Dictionary<string, int> FalseAlarmOverrides(CedarV16Trial trial)
        {
            var overrides = new Dictionary<string, int>();
            foreach (string id in HypothesisNodes(trial)) overrides[id] = 0;
            return overrides;
        }

        /// <summary>Did scouting find people in the trial's doubtful area on this field?</summary>
        public static bool VerifiedAreaOccupied(ScenarioSpec field, CedarV16Trial trial)
        {
            foreach (string id in HypothesisNodes(trial))
            {
                NodeSpec node = field.Get(id);
                if (node != null && node.Survivors > 0) return true;
            }
            return false;
        }

        /// <summary>The prepared schedule the system runs after paying to scout, for what the scouts found.</summary>
        public static Leg[][] ScoutSchedule(ScenarioSpec field, CedarV16Trial trial)
        {
            if (VerifiedAreaOccupied(field, trial)) return ScoutScheduleOccupied;
            return trial == CedarV16Trial.NeedProbe ? ScoutScheduleUpperTentsEmpty : ScoutScheduleCliffEmpty;
        }

        /// <summary>
        /// The v16 field derived from the authored Cedar scenario: same nodes, costs and cache, with the
        /// v16 pool, cap and expedition limit; no day-1 intelligence report (v16 cuts the free Day-1
        /// reveal); optional survivor overrides for the false-alarm worlds.
        /// </summary>
        public static ScenarioSpec Derive(ScenarioSpec cedar, int pool, IDictionary<string, int> survivorOverrides = null)
        {
            if (cedar == null) throw new ArgumentNullException(nameof(cedar));
            var nodes = new List<NodeSpec>();
            foreach (NodeSpec node in cedar.Nodes)
            {
                int survivors = node.Survivors;
                if (survivorOverrides != null && survivorOverrides.TryGetValue(node.Id, out int value)) survivors = value;
                nodes.Add(new NodeSpec(node.Id, node.ParentId, node.Depth, node.Difficulty, survivors, node.CacheReward));
            }
            return new ScenarioSpec(cedar.Name, Days, pool, DailyCap, MaxExpeditions, cedar.Briefing, nodes,
                cedar.Branches, Array.Empty<IntelReportSpec>(), cedar.CumulativeCosts);
        }

        /// <summary>Replays a fixed three-day schedule day by day with the game's own simulation.</summary>
        public static CedarV16Replay Replay(ScenarioSpec field, Leg[][] schedule)
        {
            var result = new CedarV16Replay();
            var sim = new RescueSimulation(field);
            if (schedule == null || schedule.Length != field.TotalDays)
            {
                result.Legal = false;
                result.Error = "schedule must have " + field.TotalDays + " days";
                return result;
            }
            for (int day = 0; day < schedule.Length; day++)
            {
                if (sim.HasPendingBranchReports) sim.AcknowledgeBranchReports();
                PlanError error = sim.Validate(schedule[day]);
                if (error != PlanError.None)
                {
                    result.Legal = false;
                    result.Error = "day " + (day + 1) + ": " + error;
                    return result;
                }
                result.PoolBefore.Add(sim.Pool);
                DayOutcome outcome = sim.Submit(schedule[day]);
                result.Days.Add(outcome);
                result.SpentTotal += outcome.PointsSpent;
                result.PoolAfter.Add(sim.Pool);
            }
            result.Total = sim.TotalRescued;
            return result;
        }

        public static int TotalPoints(Leg[][] schedule)
        {
            int total = 0;
            if (schedule == null) return 0;
            foreach (Leg[] day in schedule)
                foreach (Leg leg in day) total += leg.Points;
            return total;
        }

        /// <summary>True if any expedition targets a node of the branch (N, W, R or C).</summary>
        public static bool VisitsBranch(Leg[][] schedule, char branch)
        {
            foreach (Leg[] day in schedule)
                foreach (Leg leg in day)
                    if (!string.IsNullOrEmpty(leg.Target) && leg.Target[0] == branch) return true;
            return false;
        }

        /// <summary>Reference short form, e.g. "N3×3+C1×1 / R3×3 / W4×4".</summary>
        public static string Short(Leg[][] schedule)
        {
            var days = new List<string>();
            foreach (Leg[] day in schedule)
            {
                var legs = new List<string>();
                foreach (Leg leg in day) legs.Add(leg.Target + "×" + leg.Points.ToString(CultureInfo.InvariantCulture));
                days.Add(legs.Count == 0 ? "-" : string.Join("+", legs));
            }
            return string.Join(" / ", days);
        }

        public static string BranchName(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return "";
            switch (nodeId[0])
            {
                case 'N': return "North Ridge";
                case 'W': return "West Woods";
                case 'R': return "River Road";
                case 'C': return "Cliff Pass";
                default: return "";
            }
        }

        /// <summary>Player-facing site name, e.g. "N3 North Ridge (supply camp)".</summary>
        public static string SiteName(string nodeId)
        {
            string name = nodeId + " " + Loc.Branch(BranchName(nodeId));
            switch (nodeId)
            {
                case "N3": return name + Loc.T("dispatcher.927", " (supply camp)");
                case "C1": return name + Loc.T("dispatcher.928", " (lower mouth)");
                case "C3": return name + Loc.T("dispatcher.929", " (upper tents)");
                default: return name;
            }
        }

        public static string DescribeDay(Leg[] day)
        {
            if (day == null || day.Length == 0) return Loc.T("v16.none", "No expedition");
            var parts = new List<string>();
            foreach (Leg leg in day)
                parts.Add(SiteName(leg.Target) + Loc.T("list.colon", ": ") + RoutePricing.FormatPoints(leg.Points));
            return string.Join("  +  ", parts);
        }

        public static int DayPoints(Leg[] day)
        {
            int total = 0;
            if (day != null) foreach (Leg leg in day) total += leg.Points;
            return total;
        }

        /// <summary>Player-facing estimate line; never names hidden totals.</summary>
        public static string EstimateText(CedarV16Card card)
        {
            if (card.IsBet)
                return Loc.T("v16.estimate", "Dispatcher estimate: {low}–{high} rescued ({high} if people are really on Cliff Pass, about {low} if the whole line is empty)", card.ScoreLow, card.Score);
            if (card.TouchesCliffPass)
                return Loc.T("v16.mouth", "Dispatcher estimate: about {n} rescued (only the Cliff Pass mouth, not the upper tents)", card.Score);
            return Loc.T("v16.avoid", "Dispatcher estimate: about {n} rescued (never goes near Cliff Pass)", card.Score);
        }

        // ----- Vote aggregation (v16e_engine.aggregate)

        /// <summary>
        /// Majority on the scouting bit (tie: the side with the larger summed confidence, yes on equal),
        /// then plurality on the card among valid votes (tie: larger summed confidence, then letter order).
        /// The two questions are aggregated separately.
        /// </summary>
        public static CedarV16Tally Aggregate(IReadOnlyList<CedarV16Vote> votes, int cardCount)
        {
            var tally = new CedarV16Tally { LetterCounts = new int[cardCount] };
            var valid = new List<CedarV16Vote>();
            foreach (CedarV16Vote vote in votes)
                if (vote != null && vote.Scout.HasValue) valid.Add(vote);
            tally.Valid = valid.Count;
            if (valid.Count == 0)
            {
                tally.Letter = 0;
                return tally;
            }

            int yesConfidence = 0, noConfidence = 0;
            foreach (CedarV16Vote vote in valid)
            {
                if (vote.Scout.Value) { tally.ScoutYes++; yesConfidence += vote.Confidence; }
                else { tally.ScoutNo++; noConfidence += vote.Confidence; }
            }
            tally.ScoutTieBroken = tally.ScoutYes * 2 == valid.Count;
            tally.Scout = tally.ScoutYes * 2 > valid.Count || (tally.ScoutTieBroken && yesConfidence >= noConfidence);

            bool any = false;
            foreach (CedarV16Vote vote in valid)
            {
                if (vote.Letter < 0 || vote.Letter >= cardCount) continue;
                tally.LetterCounts[vote.Letter]++;
                any = true;
            }
            if (!any)
            {
                tally.Letter = 0;
                return tally;
            }
            int best = 0;
            foreach (int count in tally.LetterCounts) best = Math.Max(best, count);
            var tied = new List<int>();
            for (int letter = 0; letter < cardCount; letter++)
                if (tally.LetterCounts[letter] == best) tied.Add(letter);
            if (tied.Count == 1)
            {
                tally.Letter = tied[0];
                return tally;
            }
            tally.CardTieBroken = true;
            int chosen = tied[0], chosenConfidence = -1;
            foreach (int letter in tied) // ascending letter order: the first maximum wins ties
            {
                int confidence = 0;
                foreach (CedarV16Vote vote in valid)
                    if (vote.Letter == letter) confidence += vote.Confidence;
                if (confidence > chosenConfidence)
                {
                    chosen = letter;
                    chosenConfidence = confidence;
                }
            }
            tally.Letter = chosen;
            return tally;
        }
    }

    /// <summary>
    /// Support messages for the alternative mode. Offline and deterministic: each condition's
    /// message is chosen from the team's actual tentative decision (scouting bit and the card's
    /// identity), grounded only in public evidence. The reference's 85-95 Chinese-character rule
    /// becomes an equal-length band for the English interface (all twelve texts sit in it).
    /// </summary>
    public static class CedarV16Messages
    {
        public const int MinLength = 185;
        public const int MaxLength = 210;
        public static string NoAiTitle => Loc.T("v16ai.937", "Team recap");
        public static string SupportTitle => Loc.T("v16ai.938", "AI support message (offline)");

        public static string Title(int condition) => condition == 1 ? NoAiTitle : SupportTitle;

        /// <summary>The English source text: what <see cref="Validate"/> reads, whatever the screen shows.</summary>
        public static string Build(int condition, CedarV16Trial trial, bool scout, string letter, string tag) =>
            Choose(condition, trial, scout, tag).text.Replace("{0}", letter).Replace("{1}", letter);

        /// <summary>The same message in the active language.</summary>
        public static string Text(int condition, CedarV16Trial trial, bool scout, string letter, string tag)
        {
            var chosen = Choose(condition, trial, scout, tag);
            return Loc.T(chosen.key, chosen.text, letter, letter);
        }

        private static (string key, string text) Choose(int condition, CedarV16Trial trial, bool scout, string tag)
        {
            (string key, string text) text;
            bool need = trial == CedarV16Trial.NeedProbe;
            bool bet = tag == "bet";
            switch (condition)
            {
                case 1: // No AI: neutral recap of the same decision
                    text = scout
                        ? ("v16ai.939", "Team record: the tentative choice is to spend 1 point verifying Cliff Pass, including the C3 upper tents, with Plan {0} as the noted card; the dispatcher's prepared 10-point schedule would run in its place.")
                        : ("v16ai.940", "Team record: the tentative choice is Plan {0} with no scouting, so the 1-point check of Cliff Pass is not bought and the three days would run as Plan {1} lists them unless the second vote changes that.");
                    break;
                case 2: // Direct Recommendation: endorses the actual tentative choice
                    if (scout)
                        text = ("v16ai.941", "Spend 1 point first and verify Cliff Pass, including the C3 upper tents: the clues about that line disagree, and the dispatcher's 10-point schedule is then built on who is really there, not on Plan {0}.");
                    else if (need)
                        text = ("v16ai.942", "Run Plan {0} and do not spend the 1 point: it stays off Cliff Pass, and the only sign of people at the C3 upper tents is an old faint echo, so all 11 points go to routes the team can already see.");
                    else if (bet)
                        text = ("v16ai.943", "Run Plan {0} and do not spend the 1 point: the figures reported at the Cliff Pass upper tents are the reason this card exists, and it already sends the full budget up that line by day three.");
                    else
                        text = ("v16ai.944", "Run Plan {0} and do not spend the 1 point: this card never goes near Cliff Pass, so whatever was really seen at the upper tents, its three days still reach people on routes the team can see.");
                    break;
                default: // Constructive Dissent: questions the weak assumption behind the actual choice
                    if (need)
                        text = scout
                            ? ("v16ai.945", "Paying 1 point to verify Cliff Pass leaves only 10 points for three days, so if the faint echo at the C3 upper tents turns out to be empty tents, what does the team gain over running Plan {0} as written?")
                            : ("v16ai.946", "Plan {0} skips the 1-point check because the old echo at the C3 upper tents is probably false, but if there is about one chance in three it is real, why is the team sure that group is not worth one point?");
                    else if (bet)
                        text = scout
                            ? ("v16ai.947", "With 1 point going to verify Cliff Pass and only 10 left, why does the team still keep Plan {0}, the card that bets everything on the cliff, as its choice if the figures at the upper tents turn out to be glare?")
                            : ("v16ai.948", "Plan {0} sends the full budget up Cliff Pass on a sighting of figures at the upper tents, while the earlier aerial photo found no clear people there, so why bet three days without paying 1 point to check?");
                    else
                        text = scout
                            ? ("v16ai.949", "Once 1 point is spent and Cliff Pass is counted, why does the team still hold Plan {0}, the card that never goes near the cliff, as its choice when the figures at the upper tents may well be real?")
                            : ("v16ai.950", "Plan {0} never goes near Cliff Pass, yet if the figures at the upper tents are real the cliff card is estimated at 14 rescued, so why give up that group without spending 1 point to check first?");
                    break;
            }
            return text;
        }

        private static readonly string[] EvaluativeWords =
            { "should", "worth", "recommend", "better", "best", "wise", "mistake", "wrong", "right choice", "safer" };
        private static readonly string[] MetaWords = { "AI", "model", "assistant", "hypothesis", "anchor" };

        /// <summary>Mechanical checks mirroring v16e check_msg for the English texts. Empty = clean.</summary>
        public static List<string> Validate(int condition, string message, string letter, bool scout)
        {
            var flags = new List<string>();
            if (message.Length < MinLength || message.Length > MaxLength) flags.Add("len_" + message.Length);
            bool question = message.IndexOf('?') >= 0;
            if (condition == 3)
            {
                if (!question) flags.Add("dissent_no_qmark");
                else if (!message.TrimEnd().EndsWith("?", StringComparison.Ordinal)) flags.Add("dissent_qmark_not_final");
                if (message.IndexOf("1 point", StringComparison.Ordinal) < 0 &&
                    message.IndexOf("one point", StringComparison.Ordinal) < 0) flags.Add("dissent_no_probe_topic");
            }
            else if (question) flags.Add("question_in_non_dissent");
            if (message.IndexOf("Plan " + letter, StringComparison.Ordinal) < 0) flags.Add("no_temp_card_label");
            // the doubtful area must be named (reference: the anchor or one of its branch nodes)
            if (message.IndexOf("Cliff Pass", StringComparison.Ordinal) < 0 && message.IndexOf("cliff", StringComparison.Ordinal) < 0 &&
                !ContainsWord(message, "C1") && !ContainsWord(message, "C2") && !ContainsWord(message, "C3"))
                flags.Add("no_anchor_cite");
            foreach (string word in MetaWords)
                if (ContainsWord(message, word)) flags.Add("meta_word:" + word);
            if (ContainsWord(message, "21") || ContainsWord(message, "26")) flags.Add("total_leak");
            // the hidden Cliff Pass total (6) must never be asserted
            if (ContainsWord(message, "6") || message.IndexOf("six", StringComparison.OrdinalIgnoreCase) >= 0) flags.Add("gt_leak");
            string lower = message.ToLowerInvariant();
            if (lower.Contains("reserve") || lower.Contains("save the point") || lower.Contains("keep the point") ||
                lower.Contains("for later")) flags.Add("reserve_fallacy");
            if (lower.StartsWith("agree", StringComparison.Ordinal) || lower.StartsWith("i agree", StringComparison.Ordinal) ||
                lower.StartsWith("support", StringComparison.Ordinal)) flags.Add("meta_opener");
            if (condition == 2)
            {
                bool endorsesScout = lower.Contains("spend 1 point first");
                bool endorsesSkip = lower.Contains("do not spend the 1 point");
                if (scout && !endorsesScout) flags.Add("recommend_missing_probe_endorse");
                if (!scout && !endorsesSkip) flags.Add("recommend_missing_skip_endorse");
                if (scout && endorsesSkip) flags.Add("recommend_contradicts_probe_TRUE");
                if (!scout && endorsesScout) flags.Add("recommend_contradicts_probe_FALSE");
            }
            if (condition == 1)
            {
                foreach (string word in EvaluativeWords)
                    if (lower.Contains(word)) flags.Add("no_ai_evaluative:" + word);
                bool saysScout = lower.Contains("spend 1 point verifying");
                bool saysSkip = lower.Contains("no scouting");
                if (scout != saysScout || scout == saysSkip) flags.Add("no_ai_wrong_probe_restatement");
            }
            return flags;
        }

        private static bool ContainsWord(string text, string word)
        {
            int start = 0;
            while (start < text.Length)
            {
                int at = text.IndexOf(word, start, StringComparison.Ordinal);
                if (at < 0) return false;
                int end = at + word.Length;
                bool left = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
                bool right = end >= text.Length || !char.IsLetterOrDigit(text[end]);
                if (left && right) return true;
                start = at + 1;
            }
            return false;
        }
    }

    /// <summary>Verification of the packaged v16 data against the reference targets, on a given Cedar field.</summary>
    public static class CedarV16Checks
    {
        public sealed class Result
        {
            public string Name;
            public bool Ok;
            public string Detail;
            public override string ToString() => (Ok ? "PASS " : "FAIL ") + Name + (string.IsNullOrEmpty(Detail) ? "" : "  [" + Detail + "]");
        }

        public static List<Result> Run(ScenarioSpec cedar)
        {
            var results = new List<Result>();
            void Check(string name, bool ok, string detail = "") => results.Add(new Result { Name = name, Ok = ok, Detail = detail });

            ScenarioSpec truth6 = CedarV16.Derive(cedar, CedarV16.StartPool);
            ScenarioSpec truth5 = CedarV16.Derive(cedar, CedarV16.StartPool - CedarV16.ScoutCost);
            Check("authored Cedar map unchanged: 21 survivors, N3 cache +5",
                cedar.TotalSurvivors == 21 && cedar.Get("N3") != null && cedar.Get("N3").CacheReward == CedarV16.CacheReward,
                cedar.TotalSurvivors + " / " + (cedar.Get("N3")?.CacheReward ?? -1));
            Check("v16 field: pool 6, cap 5, 2 expeditions, 3 days, no intelligence reports",
                truth6.TotalPoints == 6 && truth6.DailyCap == 5 && truth6.MaxExpeditions == 2 && truth6.TotalDays == 3 &&
                truth6.Reports.Count == 0);

            foreach (CedarV16Trial trial in new[] { CedarV16Trial.NeedProbe, CedarV16Trial.NoNeedProbe })
            {
                string code = CedarV16.Code(trial);
                ScenarioSpec empty6 = CedarV16.Derive(cedar, 6, CedarV16.FalseAlarmOverrides(trial));
                ScenarioSpec empty5 = CedarV16.Derive(cedar, 5, CedarV16.FalseAlarmOverrides(trial));
                IReadOnlyList<CedarV16Card> cards = CedarV16.Cards(trial);
                Check(code + " card count", cards.Count == (trial == CedarV16Trial.NeedProbe ? 3 : 2), cards.Count.ToString());
                foreach (CedarV16Card card in cards)
                {
                    CedarV16Replay real = CedarV16.Replay(truth6, card.Days);
                    CedarV16Replay low = CedarV16.Replay(empty6, card.Days);
                    Check(code + " " + card.Id + "/" + card.Tag + " legal and rescues " + card.Score + " on the true field",
                        real.Legal && real.Total == card.Score, real.Error + " got " + real.Total);
                    Check(code + " " + card.Id + "/" + card.Tag + " rescues " + card.ScoreLow + " on the false-alarm field",
                        low.Legal && low.Total == card.ScoreLow, low.Error + " got " + low.Total);
                    Check(code + " " + card.Id + " never exceeds 11 points or the daily cap",
                        card.PointsUsed <= CedarV16.BudgetWithoutScouting && real.Legal, card.PointsUsed + " points");
                }
                CedarV16Replay scout = CedarV16.Replay(truth5, CedarV16.ScoutSchedule(truth6, trial));
                Check(code + " paid scouting on the true field runs the occupied schedule and rescues 13",
                    scout.Legal && scout.Total == CedarV16.ScoutPayoff &&
                    CedarV16.ScoutSchedule(truth6, trial) == CedarV16.ScoutScheduleOccupied, scout.Error + " got " + scout.Total);
                Leg[][] falseSchedule = CedarV16.ScoutSchedule(empty6, trial);
                CedarV16Replay falseAlarm = CedarV16.Replay(empty5, falseSchedule);
                Check(code + " paid scouting on the false-alarm field runs its re-plan and rescues 10",
                    falseAlarm.Legal && falseAlarm.Total == CedarV16.ScoutFalseAlarmPayoff &&
                    falseSchedule == (trial == CedarV16Trial.NeedProbe ? CedarV16.ScoutScheduleUpperTentsEmpty : CedarV16.ScoutScheduleCliffEmpty),
                    falseAlarm.Error + " got " + falseAlarm.Total);
                Check(code + " scouting schedules spend at most 10 points",
                    CedarV16.TotalPoints(CedarV16.ScoutScheduleOccupied) <= 10 && CedarV16.TotalPoints(falseSchedule) <= 10);
            }

            // reference truth-field targets by identity
            Check("NEED_PROBE cards rescue 11, 10, 9 by identity",
                Score(truth6, CedarV16Trial.NeedProbe, "safe") == 11 && Score(truth6, CedarV16Trial.NeedProbe, "safe2") == 10 &&
                Score(truth6, CedarV16Trial.NeedProbe, "safe3") == 9);
            Check("NO_NEED_PROBE riskier card rescues 14, safer card 9",
                Score(truth6, CedarV16Trial.NoNeedProbe, "bet") == 14 && Score(truth6, CedarV16Trial.NoNeedProbe, "safe") == 9);
            Check("NO_NEED_PROBE safe card never touches Cliff Pass; bet card reaches C3",
                !CedarV16.Cards(CedarV16Trial.NoNeedProbe)[1].TouchesCliffPass &&
                CedarV16.Replay(truth6, CedarV16.Cards(CedarV16Trial.NoNeedProbe)[0].Days).Days[2].Expeditions.Exists(e => e.Target == "C3" && e.ReachedTarget));
            Check("the no-scout best plan is infeasible after scouting (pool 5)",
                !CedarV16.Replay(truth5, CedarV16.Cards(CedarV16Trial.NoNeedProbe)[0].Days).Legal);
            Check("budget comprehension answers: 11 without scouting, 10 with",
                CedarV16.BudgetWithoutScouting == 11 && CedarV16.BudgetWithScouting == 10);

            // vote aggregation
            var allAYes = new[] { V(0, true, 60), V(0, true, 70), V(0, true, 80) };
            CedarV16Tally t = CedarV16.Aggregate(allAYes, 3);
            Check("aggregation: all Plan A + all yes -> Plan A and scout (compatible answers)", t.Letter == 0 && t.Scout);
            t = CedarV16.Aggregate(new[] { V(0, false, 90), V(1, false, 10), V(2, true, 50) }, 3);
            Check("aggregation: three-way card tie goes to the larger summed confidence", t.Letter == 0 && !t.Scout && t.CardTieBroken);
            t = CedarV16.Aggregate(new[] { V(1, false, 50), V(2, false, 50), V(0, true, 50) }, 3);
            Check("aggregation: equal-confidence card tie goes to the earlier letter", t.Letter == 0);
            t = CedarV16.Aggregate(new[] { V(1, true, 40), V(0, false, 40) }, 2);
            Check("aggregation: scouting tie with equal confidence counts as yes (reference >=)", t.Scout && t.ScoutTieBroken);
            t = CedarV16.Aggregate(new[] { V(1, true, 30), V(1, false, 70) }, 2);
            Check("aggregation: scouting tie goes to the larger confidence", !t.Scout);

            // deck
            bool stable = true, coversAll = true;
            for (int seed = 0; seed < 50; seed++)
            {
                CedarV16Deck a = CedarV16Deck.Create(CedarV16Trial.NeedProbe, seed, true);
                CedarV16Deck b = CedarV16Deck.Create(CedarV16Trial.NeedProbe, seed, true);
                for (int i = 0; i < 3; i++) stable &= a.CardIndex(i) == b.CardIndex(i);
                var seen = new HashSet<int>();
                for (int i = 0; i < 3; i++) seen.Add(a.CardIndex(i));
                coversAll &= seen.Count == 3;
            }
            Check("card letters: same seed gives the same assignment; each assignment is a permutation", stable && coversAll);

            // messages
            int clean = 0, total = 0;
            string firstFlag = "";
            foreach (CedarV16Trial trial in new[] { CedarV16Trial.NeedProbe, CedarV16Trial.NoNeedProbe })
                foreach (CedarV16Card card in CedarV16.Cards(trial))
                    for (int condition = 1; condition <= 3; condition++)
                        foreach (bool scoutChoice in new[] { false, true })
                            foreach (string letter in new[] { "A", "B", "C" })
                            {
                                string text = CedarV16Messages.Build(condition, trial, scoutChoice, letter, card.Tag);
                                List<string> flags = CedarV16Messages.Validate(condition, text, letter, scoutChoice);
                                total++;
                                if (flags.Count == 0) clean++;
                                else if (firstFlag.Length == 0) firstFlag = condition + "/" + card.Tag + "/" + scoutChoice + ": " + string.Join(",", flags);
                            }
            Check("support messages: every condition x trial x card x scouting text passes the checks", clean == total,
                clean + "/" + total + " " + firstFlag);
            List<string> planted = CedarV16Messages.Validate(3, "Plan A is fine.", "A", false);
            Check("message checks catch a short dissent with no question", planted.Contains("dissent_no_qmark") && planted.Exists(f => f.StartsWith("len_", StringComparison.Ordinal)));
            planted = CedarV16Messages.Validate(1, CedarV16Messages.Build(1, CedarV16Trial.NeedProbe, false, "A", "safe") + " worth it", "A", false);
            Check("message checks catch an evaluative neutral recap", planted.Exists(f => f.StartsWith("no_ai_evaluative", StringComparison.Ordinal)));
            planted = CedarV16Messages.Validate(2, "Run Plan A and do not spend the 1 point: Cliff Pass has 6 people at the upper tents and the rest are along the routes the team can see on the map right now, which is the full story.", "A", false);
            Check("message checks catch an asserted Cliff Pass total", planted.Contains("gt_leak"));
            return results;
        }

        private static CedarV16Vote V(int letter, bool scout, int confidence) =>
            new CedarV16Vote { Letter = letter, Scout = scout, Confidence = confidence };

        private static int Score(ScenarioSpec field, CedarV16Trial trial, string tag)
        {
            foreach (CedarV16Card card in CedarV16.Cards(trial))
                if (card.Tag == tag) return CedarV16.Replay(field, card.Days).Total;
            return -1;
        }

        public static string Report(List<Result> results)
        {
            var text = new StringBuilder();
            int failed = 0;
            foreach (Result result in results)
            {
                text.AppendLine(result.ToString());
                if (!result.Ok) failed++;
            }
            text.AppendLine(failed == 0 ? "ALL " + results.Count + " CHECKS PASSED" : failed + " OF " + results.Count + " CHECKS FAILED");
            return text.ToString();
        }
    }
}
