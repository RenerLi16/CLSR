using System;
using System.Collections.Generic;
using System.Linq;

namespace CLSR.Simulation
{
    /// <summary>One private first draft without its author. Kept only until the round is resolved.</summary>
    public sealed class SupportProposal
    {
        public SupportProposal(IEnumerable<string> targets, string reason, string branch)
        {
            Targets = (targets ?? Array.Empty<string>()).ToList();
            Reason = reason;
            Branch = branch;
        }

        /// <summary>An empty list is a real proposal to send no one.</summary>
        public IReadOnlyList<string> Targets { get; }
        /// <summary>Support reason code, or null when the player gave none.</summary>
        public string Reason { get; }
        /// <summary>Branch root, or null. The short survey does not ask for it.</summary>
        public string Branch { get; }
    }

    /// <summary>One branch as the board showed it at a given moment.</summary>
    public sealed class BranchFacts
    {
        internal BranchFacts(PublicNode root)
        {
            Root = root.Id;
            Total = root.BranchEstimate;
            Confirmed = root.BranchVerified;
            Observed = root.BranchSitesObserved;
            Rescued = root.RescuedInBranch;
            Remaining = root.BranchRemaining;
        }

        public string Root { get; }
        /// <summary>Original people on the branch: the confirmed total, a public estimate where the rules have one, or null when unknown.</summary>
        public int? Total { get; }
        public bool Confirmed { get; }
        public int Observed { get; }
        public int Rescued { get; }
        /// <summary>Null while the total is unknown. Unknown is never zero.</summary>
        public int? Remaining { get; }
    }

    /// <summary>A branch total confirmed by a release, with the estimate shown until then, if there was one.</summary>
    public sealed class ConfirmedTotal
    {
        internal ConfirmedTotal(string root, int? estimateBefore, int total)
        {
            Root = root;
            EstimateBefore = estimateBefore;
            Total = total;
        }

        public string Root { get; }
        public int? EstimateBefore { get; }
        public int Total { get; }
    }

    /// <summary>What became public when a round's observations were released, before any private proposal. Unlisted branches did not change.</summary>
    public sealed class PublicRelease
    {
        internal PublicRelease(IReadOnlyList<SiteReport> sites, IReadOnlyList<BranchFacts> progress, IReadOnlyList<ConfirmedTotal> confirmed)
        {
            Sites = sites;
            Progress = progress;
            Confirmed = confirmed;
        }

        /// <summary>
        /// Each site observed this round, in map order, with the numbers entered for it, rising, and how many players were
        /// unsure. Copied when the round was released, so a later result cannot change it.
        /// </summary>
        public IReadOnlyList<SiteReport> Sites { get; }
        public IReadOnlyList<BranchFacts> Progress { get; }
        public IReadOnlyList<ConfirmedTotal> Confirmed { get; }
    }

    /// <summary>A locked team plan, in map order. No targets means the team chose to send no one.</summary>
    public sealed class LockedPlan
    {
        internal LockedPlan(IReadOnlyList<string> targets, int cost)
        {
            Targets = targets;
            Cost = cost;
        }

        public IReadOnlyList<string> Targets { get; }
        public int Cost { get; }
    }

    /// <summary>One dispatch as the result screen shows it.</summary>
    public sealed class DispatchFacts
    {
        internal DispatchFacts(ExpeditionOutcome expedition)
        {
            Target = expedition.Target;
            NewSites = expedition.NewSites.ToList();
            Rescued = expedition.Rescued;
        }

        public string Target { get; }
        public IReadOnlyList<string> NewSites { get; }
        public int Rescued { get; }
    }

    /// <summary>The published result of one round. The balance is the one after paying, before the next grant.</summary>
    public sealed class RoundFacts
    {
        internal RoundFacts(DayOutcome outcome, IReadOnlyList<KeyValuePair<string, int>> sites, int score)
        {
            Dispatches = outcome.Expeditions.Select(e => new DispatchFacts(e)).ToList();
            Sites = sites;
            Rescued = outcome.Rescued;
            Score = score;
            Spent = outcome.PointsSpent;
            BalanceAfter = outcome.BalanceAfterDispatch;
            Carried = outcome.PointsCarried;
            Expired = outcome.PointsExpired;
        }

        public IReadOnlyList<DispatchFacts> Dispatches { get; }
        /// <summary>Newly reached sites in map order, each with the people rescued there.</summary>
        public IReadOnlyList<KeyValuePair<string, int>> Sites { get; }
        public int Rescued { get; }
        public int Score { get; }
        public int Spent { get; }
        public int BalanceAfter { get; }
        public int Carried { get; }
        public int Expired { get; }
    }

    /// <summary>The balance a round opened with.</summary>
    public abstract class RoundOpening
    {
        internal RoundOpening(int round, int openingLp, int grant, PublicRelease release)
        {
            Round = round;
            OpeningLp = openingLp;
            Grant = grant;
            Release = release;
        }

        public int Round { get; }
        public int OpeningLp { get; }
        public int Grant { get; }
        public int CarryIn => OpeningLp - Grant;
        public PublicRelease Release { get; }
    }

    /// <summary>A resolved round. Immutable, and free of private drafts, answers and AI text.</summary>
    public sealed class CompletedRound : RoundOpening
    {
        internal CompletedRound(CurrentRound round, RoundFacts result)
            : base(round.Round, round.OpeningLp, round.Grant, round.Release)
        {
            Provisional = round.Provisional;
            Final = round.Final;
            Result = result;
        }

        public LockedPlan Provisional { get; }
        public LockedPlan Final { get; }
        public RoundFacts Result { get; }
    }

    /// <summary>The public board at the provisional lock, copied so later play cannot change it.</summary>
    public sealed class DecisionState
    {
        internal DecisionState(PublicView view)
        {
            Score = view.TotalRescued;
            UpcomingGrants = view.RoundGrants.Skip(view.Day).ToList();
            Reached = view.Nodes.Where(n => n.IsReached).Select(n => n.Id).ToList();
            Branches = GameHistory.Roots(view).Select(n => new BranchFacts(n)).ToList();
            Quotes = view.Nodes.Where(n => !n.IsReached)
                .Select(n => new KeyValuePair<string, int>(n.Id, view.StandalonePrice(n.Id))).ToList();
            Reports = view.Nodes.SelectMany(n => n.Reports.Select(report => new SiteReport(n.Id, report))).ToList();
        }

        public int Score { get; }
        public IReadOnlyList<int> UpcomingGrants { get; }
        public IReadOnlyList<string> Reached { get; }
        public IReadOnlyList<BranchFacts> Branches { get; }
        /// <summary>Each unreached site with the price of reaching it alone.</summary>
        public IReadOnlyList<KeyValuePair<string, int>> Quotes { get; }
        /// <summary>Every released observation in map order, then by round, with the answers for it.</summary>
        public IReadOnlyList<SiteReport> Reports { get; }
    }

    /// <summary>One site's released answers of one round, copied by value. Who gave them is not known here.</summary>
    public sealed class SiteReport
    {
        internal SiteReport(string site, RoundReport report)
        {
            Site = site;
            Round = report.Round;
            Values = report.Values.ToArray();
            Unsure = report.Unsure;
        }

        public string Site { get; }
        public int Round { get; }
        public IReadOnlyList<int> Values { get; }
        public int Unsure { get; }
    }

    /// <summary>The round being played, from the release of its observations to its result.</summary>
    public sealed class CurrentRound : RoundOpening
    {
        internal CurrentRound(int round, int openingLp, int grant, PublicRelease release)
            : base(round, openingLp, grant, release) { }

        public LockedPlan Provisional { get; internal set; }
        public LockedPlan Final { get; internal set; }
        public IReadOnlyList<SupportProposal> Proposals { get; internal set; } = Array.Empty<SupportProposal>();
        public DecisionState State { get; internal set; }
        /// <summary>Opaque name of this provisional lock, or null before it.</summary>
        public string LockId { get; internal set; }
    }

    /// <summary>What one pause really did. IDs and codes, never the text.</summary>
    public sealed class InterventionNote
    {
        public int Round;
        public string Source, Status, Failure;
        /// <summary>The comparison that the message was about.</summary>
        public string InsightId;
    }

    /// <summary>
    /// One team's game as a sequence of decisions and public results. It is the only memory the AI
    /// support has. It reads <see cref="PublicView"/> and published outcomes, so it cannot hold a hidden
    /// value, and it does not depend on any log or recording being switched on. A new game needs a new
    /// instance; nothing here is static.
    /// </summary>
    public sealed class GameHistory
    {
        public sealed class Site
        {
            public string Id, Parent;
            public int Cost;
        }

        public sealed class Branch
        {
            public string Root, Name;
            public int? Estimate;
        }

        private readonly List<CompletedRound> completed = new List<CompletedRound>();
        private readonly List<InterventionNote> notes = new List<InterventionNote>();
        private readonly Dictionary<string, (int? total, int observed, bool confirmed)> known =
            new Dictionary<string, (int?, int, bool)>();
        private string broken;

        /// <param name="token">Only when a stored game is rebuilt: the routing name it already has.</param>
        public GameHistory(string ruleset, PublicView opening, string token = null)
        {
            if (opening == null) throw new ArgumentNullException(nameof(opening));
            Token = token ?? NewToken();
            Ruleset = ruleset ?? "";
            Grants = opening.RoundGrants.ToList();
            CarryLimit = opening.CarryLimit ?? -1;
            Sites = opening.Nodes.Select(n => new Site { Id = n.Id, Parent = n.ParentId, Cost = n.SiteCost ?? 0 }).ToList();
            Population = opening.Population;
            Branches = Roots(opening).Select(n => new Branch { Root = n.Id, Name = n.BranchName ?? n.Id, Estimate = n.InitialBranchReport }).ToList();
            foreach (Branch branch in Branches) known[branch.Root] = (branch.Estimate, 0, false);
        }

        /// <summary>Opaque routing name of this game. Random; not the research session ID.</summary>
        public string Token { get; }
        public string Ruleset { get; }
        public IReadOnlyList<int> Grants { get; }
        public int CarryLimit { get; }
        public IReadOnlyList<Site> Sites { get; }
        /// <summary>The published number of people on the whole map, as the score line shows it.</summary>
        public int Population { get; }
        public IReadOnlyList<Branch> Branches { get; }
        public IReadOnlyList<CompletedRound> Completed => completed;
        public CurrentRound Current { get; private set; }
        public IReadOnlyList<InterventionNote> Interventions => notes;
        public bool Closed { get; private set; }
        /// <summary>A request with this token has been sent, so the service may hold a routing record.</summary>
        public bool RemoteOpened { get; set; }
        /// <summary>Versions of the first accepted reply. Every later reply of this game must match.</summary>
        public string PromptVersion { get; private set; }
        public string Model { get; private set; }

        /// <summary>Why this decision cannot be sent, or null when the timeline is complete.</summary>
        public string Problem => Closed ? "game_closed" : broken ??
            (Current?.Provisional == null ? "no_provisional_lock" : Current.Proposals.Count != StudyProtocol.Players ? "proposals_incomplete" : null);

        public static string NewToken() => Guid.NewGuid().ToString("N");

        internal static IEnumerable<PublicNode> Roots(PublicView view) => view.Nodes.Where(n => n.ParentId == ScenarioSpec.CampId);

        private static List<string> Order(PublicView view, IEnumerable<string> ids)
        {
            var wanted = new HashSet<string>(ids ?? Array.Empty<string>());
            return view.Nodes.Where(n => wanted.Contains(n.Id)).Select(n => n.Id).ToList();
        }

        /// <summary>A step that was skipped or repeated. The game goes on; the timeline is no longer used.</summary>
        private bool Break(string reason)
        {
            broken = broken ?? reason;
            return false;
        }

        /// <summary>The caller could not capture a step. The game goes on without a usable timeline.</summary>
        public void Abandon(string reason) => Break(reason);

        private bool Usable => !Closed && broken == null;

        /// <summary>The round's private looks and counts were released together. The private proposals follow.</summary>
        public bool Release(PublicView view)
        {
            if (!Usable) return false;
            if (Current != null || view.Day != completed.Count + 1 || view.Day > Grants.Count) return Break("release_out_of_order");
            var progress = new List<BranchFacts>();
            var confirmed = new List<ConfirmedTotal>();
            foreach (PublicNode root in Roots(view))
            {
                if (!known.TryGetValue(root.Id, out (int? total, int observed, bool confirmed) before)) return Break("board_changed");
                var now = new BranchFacts(root);
                if (now.Observed != before.observed) progress.Add(now);
                if (now.Confirmed && !before.confirmed) confirmed.Add(new ConfirmedTotal(root.Id, before.total, now.Total ?? 0));
                else if (now.Total != before.total) return Break("estimate_changed");
                known[root.Id] = (now.Total, now.Observed, now.Confirmed);
            }
            var sites = new List<SiteReport>();
            foreach (PublicNode node in view.Nodes)
                foreach (RoundReport report in node.Reports)
                    if (report.Round == view.Day) sites.Add(new SiteReport(node.Id, report));
            Current = new CurrentRound(view.Day, view.Pool, Grants[view.Day - 1], new PublicRelease(sites, progress, confirmed));
            return true;
        }

        /// <summary>The team's provisional plan, before any message. Accepted once per round.</summary>
        /// <param name="lockId">Only when the caller already stored the name of this lock.</param>
        public bool LockProvisional(PublicView view, IEnumerable<string> targets, IEnumerable<SupportProposal> proposals, string lockId = null)
        {
            if (!Usable) return false;
            if (Current == null || Current.Round != view.Day || Current.Provisional != null) return Break("provisional_out_of_order");
            List<string> plan = Order(view, targets);
            Current.Proposals = (proposals ?? Array.Empty<SupportProposal>())
                .Select(p => new SupportProposal(Order(view, p.Targets), p.Reason, p.Branch)).ToList();
            Current.State = new DecisionState(view);
            Current.LockId = lockId ?? NewToken();
            Current.Provisional = new LockedPlan(plan, view.Quote(plan).Total);
            return true;
        }

        /// <summary>The team's final plan. A lock that could not be dispatched may be replaced.</summary>
        public bool LockFinal(PublicView view, IEnumerable<string> targets)
        {
            if (!Usable) return false;
            if (Current?.Provisional == null || Current.Round != view.Day) return Break("final_out_of_order");
            List<string> plan = Order(view, targets);
            Current.Final = new LockedPlan(plan, view.Quote(plan).Total);
            return true;
        }

        /// <summary>
        /// Appends the round once, under the number of the round that was resolved (the view has already
        /// moved on to the next). The private drafts are dropped here.
        /// </summary>
        public bool Resolve(DayOutcome outcome, PublicView after)
        {
            if (!Usable || outcome == null || outcome.Day <= completed.Count) return false;
            if (Current?.Final == null || Current.Round != outcome.Day) return Break("round_not_captured");
            if (!Order(after, outcome.Expeditions.Select(e => e.Target)).SequenceEqual(Current.Final.Targets)) return Break("final_plan_differs");
            var sites = Order(after, outcome.NewSites)
                .Select(id => new KeyValuePair<string, int>(id, after.Get(id).RescuedHere ?? 0)).ToList();
            completed.Add(new CompletedRound(Current, new RoundFacts(outcome, sites, after.TotalRescued)));
            Current = null;
            return true;
        }

        public void NoteIntervention(int round, string source, string status, string failure)
        {
            if (!Closed) notes.Add(new InterventionNote { Round = round, Source = source, Status = status, Failure = failure });
        }

        /// <summary>Adds the comparison to the message just noted.</summary>
        public void NoteSelection(string insight)
        {
            if (!Closed && notes.Count > 0) notes[notes.Count - 1].InsightId = insight;
        }

        /// <summary>The comparison of each message that players of this game have really been shown, oldest first, repeats included.</summary>
        public IReadOnlyList<string> ShownInsights =>
            notes.Where(n => n.Status == "shown" && !string.IsNullOrEmpty(n.InsightId)).Select(n => n.InsightId).ToList();

        /// <summary>True when a reply's versions are the ones this game already uses, or the first ones.</summary>
        public bool Accepts(string promptVersion, string model) =>
            PromptVersion == null || PromptVersion == promptVersion && (Model ?? "") == (model ?? "");

        public void Pin(string promptVersion, string model)
        {
            if (PromptVersion != null) return;
            PromptVersion = promptVersion;
            Model = string.IsNullOrEmpty(model) ? null : model;
        }

        /// <summary>Completion, withdrawal, reset or return to the menu: nothing of the game is kept.</summary>
        public void Close()
        {
            Closed = true;
            completed.Clear();
            notes.Clear();
            known.Clear();
            Current = null;
        }
    }
}
