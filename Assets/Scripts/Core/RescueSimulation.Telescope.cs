using System;
using System.Collections.Generic;

namespace CLSR.Simulation
{
    /// <summary>The state of one player's free telescope opportunity in the current round.</summary>
    public enum ObservationSlot
    {
        Open,
        /// <summary>The sighting started (the opportunity is used); it counts only once completed.</summary>
        Started,
        Completed,
        /// <summary>No site could be observed this round. Only the simulation finds that out; a player cannot choose it.</summary>
        NoTarget,
        /// <summary>The sighting started and was cut short. The opportunity is used; it adds no sighting and no report.</summary>
        Interrupted,
    }

    /// <summary>What a player said about their own completed look. The look counts either way.</summary>
    public enum SightReport
    {
        /// <summary>No look was completed, so nothing is asked.</summary>
        None,
        /// <summary>The look is complete and its count prompt is still open.</summary>
        Pending,
        /// <summary>The player entered a number, which may be wrong. Zero is a number.</summary>
        Submitted,
        /// <summary>The player looked and could not give a reliable number. An answer like any other, and never a number.</summary>
        Unsure,
        /// <summary>
        /// Only in records of games from before every look needed an answer (shared_reports_v1): the number was skipped,
        /// for whatever reason. The simulation never enters this state, and it is not an Unsure.
        /// </summary>
        Skipped,
    }

    /// <summary>
    /// The one answer to the count prompt: a number or an explicit Unsure. The default value is neither and is refused, so
    /// a missing or empty field can never turn into a zero or an Unsure.
    /// </summary>
    public readonly struct SightAnswer : IEquatable<SightAnswer>
    {
        private readonly bool given;
        private readonly int count;

        private SightAnswer(int count)
        {
            given = true;
            this.count = count;
        }

        public static readonly SightAnswer Unsure = new SightAnswer(-1);
        public static SightAnswer Count(int number) => new SightAnswer(number < 0 ? -2 : number);
        public static implicit operator SightAnswer(int number) => Count(number);

        public bool IsUnsure => given && count == -1;
        /// <summary>A number the prompt offers, or Unsure.</summary>
        public bool IsValid => IsUnsure || given && count >= 0 && count <= StandardRun.MaxSurvivorsPerSite;
        /// <summary>The number, or null for Unsure.</summary>
        public int? Number => given && count >= 0 ? count : (int?)null;
        public SightReport Report => IsUnsure ? SightReport.Unsure : SightReport.Submitted;

        public bool Equals(SightAnswer other) => given == other.given && count == other.count;
        public override bool Equals(object other) => other is SightAnswer answer && Equals(answer);
        public override int GetHashCode() => given ? count + 3 : 0;
        public override string ToString() => IsUnsure ? "unsure" : given ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    }

    /// <summary>
    /// The answers for one site in one round, once released: every number, repeats included, in rising order, and how many
    /// answered Unsure. Nothing says who answered what or when. Neither a number nor an Unsure exists only in old records,
    /// where a player could skip the number.
    /// </summary>
    public sealed class RoundReport
    {
        public RoundReport(int round, IEnumerable<int> values, int unsure = 0)
        {
            if (unsure < 0) throw new ArgumentOutOfRangeException(nameof(unsure));
            Round = round;
            Unsure = unsure;
            var sorted = new List<int>(values);
            sorted.Sort();
            Values = sorted;
        }

        public int Round { get; }
        public IReadOnlyList<int> Values { get; }
        /// <summary>Answers of "Unsure". Not a number, not a zero and not part of any average.</summary>
        public int Unsure { get; }
    }

    public enum ObservationError
    {
        None,
        /// <summary>This ruleset has no telescope verification, or the run is over.</summary>
        Unavailable,
        InvalidPlayer,
        /// <summary>The player's one opportunity this round is already used or settled.</summary>
        AlreadyUsed,
        /// <summary>The round's sightings were already released to the team.</summary>
        Released,
        UnknownSite,
        AlreadyReached,
        /// <summary>More than two unreached sites lie on the path from Camp.</summary>
        OutOfRange,
        /// <summary>The telescope has no view of this site.</summary>
        NoView,
    }

    /// <summary>What one round's sightings added when they were released to the team.</summary>
    public sealed class ObservationRelease
    {
        public int Round;
        public int Completed;
        /// <summary>Players who had no site in range.</summary>
        public int NoTarget;
        /// <summary>Opportunities that started but never finished (no progress).</summary>
        public int Unfinished;
        /// <summary>Distinct sites added to the team's cumulative set by this release.</summary>
        public int NewDistinctSites;
        /// <summary>Every site observed this round, in map order, with the answers for it.</summary>
        public readonly List<KeyValuePair<string, RoundReport>> Sites = new List<KeyValuePair<string, RoundReport>>();
        /// <summary>Branch roots confirmed by this release, in map order.</summary>
        public readonly List<string> NewlyVerified = new List<string>();
    }

    // Telescope coordination: one free sighting per player per round against the committed
    // start-of-round map, a shared cumulative set of distinct completed sightings, and permanent
    // branch verification once a strict majority of a branch's sites has been seen. Sightings never
    // spend points, rescue anyone or open trail, and stay private until the round's release. After a completed
    // look the player must answer how many people they saw: a number or Unsure. The answer is kept exactly as given and
    // never compared with the map. It too stays private until the release, which publishes sightings and answers in one
    // step. While a site is in range nobody can pass: there is no way to settle an open slot except by looking.
    public sealed partial class RescueSimulation
    {
        public const int ObservationPlayers = 3;

        private readonly ObservationSlot[] slots = new ObservationSlot[ObservationPlayers];
        private readonly string[] slotSites = new string[ObservationPlayers];
        private readonly HashSet<string> scoped = new HashSet<string>();
        private readonly Dictionary<string, int> verifiedRound = new Dictionary<string, int>();
        private readonly SightReport[] reportStates = new SightReport[ObservationPlayers];
        private readonly int?[] reportCounts = new int?[ObservationPlayers];
        private readonly Dictionary<string, List<RoundReport>> reports = new Dictionary<string, List<RoundReport>>();
        private bool observationsReleased;

        /// <summary>
        /// Sites the telescope can frame (scene data). Null means every site. Not cleared by
        /// <see cref="Reset"/>: it describes the scene, not the run.
        /// </summary>
        public ICollection<string> TelescopeSites { get; set; }

        public bool ObservationsReleased => observationsReleased;
        public ObservationSlot SlotState(int player) => player >= 0 && player < ObservationPlayers ? slots[player] : ObservationSlot.NoTarget;
        /// <summary>Private: the site a player started or completed. Never route to public screens or support.</summary>
        public string SlotSite(int player) => player >= 0 && player < ObservationPlayers ? slotSites[player] : null;

        /// <summary>Private: whether the player still owes an answer to the count prompt, and what they answered.</summary>
        public SightReport ReportState(int player) => player >= 0 && player < ObservationPlayers ? reportStates[player] : SightReport.None;
        /// <summary>Private: the number the player entered, or null when there is none. See <see cref="ReportState"/> for why.</summary>
        public int? ReportedCount(int player) => player >= 0 && player < ObservationPlayers ? reportCounts[player] : null;

        /// <summary>This player's part of the observation is over: nothing in range, a cut look, or a finished look with its answer.</summary>
        public bool ObservationSettled(int player) => SlotState(player) switch
        {
            ObservationSlot.NoTarget => true,
            ObservationSlot.Interrupted => true,
            ObservationSlot.Completed => reportStates[player] != SightReport.Pending,
            _ => false,
        };

        /// <summary>All three are done. Only then may the round's release happen.</summary>
        public bool AllObservationsSettled
        {
            get
            {
                for (int i = 0; i < ObservationPlayers; i++) if (!ObservationSettled(i)) return false;
                return true;
            }
        }

        /// <summary>The released answers for a site by round, oldest first. They stay on record after the site is reached.</summary>
        public IReadOnlyList<RoundReport> ReportsOf(string id) =>
            reports.TryGetValue(id ?? "", out List<RoundReport> found) ? found : (IReadOnlyList<RoundReport>)System.Array.Empty<RoundReport>();

        public bool IsBranchVerified(string rootId) => verifiedRound.ContainsKey(rootId ?? "");
        /// <summary>Round whose discussion first showed the confirmation, or 0.</summary>
        public int VerifiedInRound(string rootId) => verifiedRound.TryGetValue(rootId ?? "", out int round) ? round : 0;
        /// <summary>Distinct released sightings in a branch (who looked, and what they saw, stays private).</summary>
        public int ObservedSitesInBranch(string rootId)
        {
            int count = 0;
            foreach (string id in scoped)
                if (Scenario.BranchRootOf(id) == rootId) count++;
            return count;
        }
        public int DistinctSightings => scoped.Count;
        /// <summary>Whether a site is in the released cumulative set. It changes only when a round's sightings are released.</summary>
        public bool WasScoped(string id) => scoped.Contains(id ?? "");

        private void ResetTelescope()
        {
            scoped.Clear();
            verifiedRound.Clear();
            reports.Clear();
            BeginObservationRound();
        }

        private void BeginObservationRound()
        {
            for (int i = 0; i < ObservationPlayers; i++)
            {
                slots[i] = ObservationSlot.Open;
                slotSites[i] = null;
                reportStates[i] = SightReport.None;
                reportCounts[i] = null;
            }
            observationsReleased = false;
        }

        /// <summary>Unreached sites on the path from Camp, or -1 for Camp and unknown ids.</summary>
        public int UnreachedOnPath(string id)
        {
            if (id == null || id == ScenarioSpec.CampId || !Scenario.Contains(id)) return -1;
            int count = 0;
            foreach (NodeSpec node in Scenario.PathFromCamp(id))
                if (!IsReached(node.Id)) count++;
            return count;
        }

        /// <summary>
        /// The telescope rule for the committed map: an unreached site with a telescope view that
        /// lies one or two tree edges beyond Camp or a reached site. Costs, drafts, camera position
        /// and earlier sightings do not matter.
        /// </summary>
        public ObservationError CheckObservable(string id)
        {
            if (!Scenario.TelescopeVerification || GameOver) return ObservationError.Unavailable;
            int unreached = UnreachedOnPath(id);
            if (unreached < 0) return ObservationError.UnknownSite;
            if (unreached == 0) return ObservationError.AlreadyReached;
            if (unreached > 2) return ObservationError.OutOfRange;
            if (TelescopeSites != null && !TelescopeSites.Contains(id)) return ObservationError.NoView;
            return ObservationError.None;
        }

        public bool IsObservable(string id) => CheckObservable(id) == ObservationError.None;

        /// <summary>Every legal target this round, in map order.</summary>
        public List<string> ObservableSites()
        {
            var sites = new List<string>();
            foreach (NodeSpec node in Scenario.Nodes)
                if (IsObservable(node.Id)) sites.Add(node.Id);
            return sites;
        }

        /// <summary>Locks the player's opportunity on a legal site. Changes nothing else.</summary>
        public ObservationError BeginObservation(int player, string id)
        {
            if (!Scenario.TelescopeVerification || GameOver) return ObservationError.Unavailable;
            if (player < 0 || player >= ObservationPlayers) return ObservationError.InvalidPlayer;
            if (observationsReleased) return ObservationError.Released;
            if (slots[player] != ObservationSlot.Open) return ObservationError.AlreadyUsed;
            ObservationError error = CheckObservable(id);
            if (error != ObservationError.None) return error;
            slots[player] = ObservationSlot.Started;
            slotSites[player] = id;
            return ObservationError.None;
        }

        /// <summary>The started sighting finished and its count prompt opens. True once; repeated callbacks change nothing.</summary>
        public bool CompleteObservation(int player)
        {
            if (player < 0 || player >= ObservationPlayers || observationsReleased || slots[player] != ObservationSlot.Started)
                return false;
            slots[player] = ObservationSlot.Completed;
            reportStates[player] = SightReport.Pending;
            return true;
        }

        /// <summary>
        /// The player's one answer to the count prompt: a number from 0 to <see cref="StandardRun.MaxSurvivorsPerSite"/>, or
        /// Unsure. True once. Anything else, a second answer or an answer without a completed look changes nothing.
        /// </summary>
        public bool SubmitReport(int player, SightAnswer answer)
        {
            if (player < 0 || player >= ObservationPlayers || observationsReleased || reportStates[player] != SightReport.Pending || !answer.IsValid) return false;
            reportStates[player] = answer.Report;
            reportCounts[player] = answer.Number;
            return true;
        }

        /// <summary>The started sighting was cut short. True once; the opportunity stays used.</summary>
        public bool InterruptObservation(int player)
        {
            if (player < 0 || player >= ObservationPlayers || observationsReleased || slots[player] != ObservationSlot.Started) return false;
            slots[player] = ObservationSlot.Interrupted;
            return true;
        }

        /// <summary>
        /// Settles an open opportunity when no site at all is in range. True once. While there is a legal site it changes
        /// nothing: a look cannot be skipped.
        /// </summary>
        public bool SettleWithoutTarget(int player)
        {
            if (!Scenario.TelescopeVerification || GameOver || player < 0 || player >= ObservationPlayers ||
                observationsReleased || slots[player] != ObservationSlot.Open || ObservableSites().Count > 0)
                return false;
            slots[player] = ObservationSlot.NoTarget;
            return true;
        }

        /// <summary>
        /// Publishes the round's completed sightings together: adds each new site once to the
        /// cumulative set and confirms every branch that now has a strict majority of its sites
        /// seen, all at once, together with every answer. Idempotent within a round (a second call returns
        /// an empty release). A completed look without its answer stops it: nothing stands in for an answer.
        /// </summary>
        public ObservationRelease ReleaseObservations()
        {
            var release = new ObservationRelease { Round = Day };
            if (!Scenario.TelescopeVerification || observationsReleased) return release;
            for (int i = 0; i < ObservationPlayers; i++)
                if (reportStates[i] == SightReport.Pending) throw new System.InvalidOperationException("A completed look has no answer to its count prompt.");
            observationsReleased = true;
            var seen = new Dictionary<string, List<int>>();
            var unsure = new Dictionary<string, int>();
            for (int i = 0; i < ObservationPlayers; i++)
            {
                if (slots[i] == ObservationSlot.Completed)
                {
                    release.Completed++;
                    if (scoped.Add(slotSites[i])) release.NewDistinctSites++;
                    if (!seen.TryGetValue(slotSites[i], out List<int> values)) seen[slotSites[i]] = values = new List<int>();
                    if (reportCounts[i].HasValue) values.Add(reportCounts[i].Value);
                    else unsure[slotSites[i]] = (unsure.TryGetValue(slotSites[i], out int others) ? others : 0) + 1;
                }
                else if (slots[i] == ObservationSlot.NoTarget) release.NoTarget++;
                else if (slots[i] == ObservationSlot.Started || slots[i] == ObservationSlot.Interrupted) release.Unfinished++;
            }
            foreach (NodeSpec node in Scenario.Nodes)
            {
                if (!seen.TryGetValue(node.Id, out List<int> values)) continue;
                var report = new RoundReport(Day, values, unsure.TryGetValue(node.Id, out int doubtful) ? doubtful : 0);
                if (!reports.TryGetValue(node.Id, out List<RoundReport> list)) reports[node.Id] = list = new List<RoundReport>();
                list.Add(report);
                release.Sites.Add(new KeyValuePair<string, RoundReport>(node.Id, report));
            }
            foreach (BranchReportSpec branch in Scenario.Branches)
            {
                if (verifiedRound.ContainsKey(branch.RootId)) continue;
                if (ObservedSitesInBranch(branch.RootId) < Scenario.VerificationThreshold(branch.RootId)) continue;
                verifiedRound[branch.RootId] = Day;
                revisedEstimates[branch.RootId] = Scenario.OriginalBranchTotal(branch.RootId);
                release.NewlyVerified.Add(branch.RootId);
            }
            return release;
        }
    }
}
