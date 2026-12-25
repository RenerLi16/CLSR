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
        Skipped,
    }

    public enum ObservationError
    {
        None,
        /// <summary>This ruleset has no telescope verification, or the run is over.</summary>
        Unavailable,
        InvalidPlayer,
        /// <summary>The player already started a sighting or skipped this round.</summary>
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
        public int Skipped;
        /// <summary>Opportunities that started but never finished (no progress).</summary>
        public int Unfinished;
        /// <summary>Distinct sites added to the team's cumulative set by this release.</summary>
        public int NewDistinctSites;
        /// <summary>Branch roots confirmed by this release, in map order.</summary>
        public readonly List<string> NewlyVerified = new List<string>();
    }

    // Telescope coordination: one free sighting per player per round against the committed
    // start-of-round map, a shared cumulative set of distinct completed sightings, and permanent
    // branch verification once a strict majority of a branch's sites has been seen. Sightings never
    // spend points, rescue anyone or open trail, and stay private until the round's release.
    public sealed partial class RescueSimulation
    {
        public const int ObservationPlayers = 3;

        private readonly ObservationSlot[] slots = new ObservationSlot[ObservationPlayers];
        private readonly string[] slotSites = new string[ObservationPlayers];
        private readonly HashSet<string> scoped = new HashSet<string>();
        private readonly Dictionary<string, int> verifiedRound = new Dictionary<string, int>();
        private bool observationsReleased;

        /// <summary>
        /// Sites the telescope can frame (scene data). Null means every site. Not cleared by
        /// <see cref="Reset"/>: it describes the scene, not the run.
        /// </summary>
        public ICollection<string> TelescopeSites { get; set; }

        public bool ObservationsReleased => observationsReleased;
        public ObservationSlot SlotState(int player) => player >= 0 && player < ObservationPlayers ? slots[player] : ObservationSlot.Skipped;
        /// <summary>Private: the site a player started or completed. Never route to public screens or support.</summary>
        public string SlotSite(int player) => player >= 0 && player < ObservationPlayers ? slotSites[player] : null;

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
            BeginObservationRound();
        }

        private void BeginObservationRound()
        {
            for (int i = 0; i < ObservationPlayers; i++)
            {
                slots[i] = ObservationSlot.Open;
                slotSites[i] = null;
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

        /// <summary>The started sighting finished. True once; repeated callbacks change nothing.</summary>
        public bool CompleteObservation(int player)
        {
            if (player < 0 || player >= ObservationPlayers || observationsReleased || slots[player] != ObservationSlot.Started)
                return false;
            slots[player] = ObservationSlot.Completed;
            return true;
        }

        /// <summary>The player confirms a skip. True once; locks the opportunity without progress.</summary>
        public bool SkipObservation(int player)
        {
            if (!Scenario.TelescopeVerification || GameOver || player < 0 || player >= ObservationPlayers ||
                observationsReleased || slots[player] != ObservationSlot.Open)
                return false;
            slots[player] = ObservationSlot.Skipped;
            return true;
        }

        /// <summary>
        /// Publishes the round's completed sightings together: adds each new site once to the
        /// cumulative set and confirms every branch that now has a strict majority of its sites
        /// seen, all at once. Idempotent within a round (a second call returns an empty release).
        /// </summary>
        public ObservationRelease ReleaseObservations()
        {
            var release = new ObservationRelease { Round = Day };
            if (!Scenario.TelescopeVerification || observationsReleased) return release;
            observationsReleased = true;
            for (int i = 0; i < ObservationPlayers; i++)
            {
                if (slots[i] == ObservationSlot.Completed)
                {
                    release.Completed++;
                    if (scoped.Add(slotSites[i])) release.NewDistinctSites++;
                }
                else if (slots[i] == ObservationSlot.Skipped) release.Skipped++;
                else if (slots[i] == ObservationSlot.Started) release.Unfinished++;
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
