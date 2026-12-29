using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>
    /// Writes the rescue-support-v5 request (backend/stage5/contract.py). It serializes the immutable
    /// <see cref="GameHistory"/> field by field; no scene, form, log or simulation object can reach it.
    /// The service recomputes every number and rejects a request that disagrees with itself.
    /// Site IDs are written as the labels players see (<see cref="SiteNames"/>), translated once here; the caller
    /// translates the labels of a reply back. The board's ruleset says which rules apply. The envelope version
    /// describes the format only. A branch total that is not confirmed is null. Released answers are listed by site and round
    /// without a player: the numbers entered, [0] when somebody saw nobody, and unsure_count, how many could not tell. Every
    /// completed look has one of the two. The locale chooses the language of the
    /// message that comes back and nothing else: the service keeps it out of the model's input.
    /// </summary>
    public static class SupportEnvelope
    {
        public const string Version = "rescue-support-v5";

        public static string Build(GameHistory game, string condition, string provider, string requestId, string locale = null)
        {
            if (game.Problem != null) throw new InvalidOperationException("The game history is not complete: " + game.Problem);
            CurrentRound now = game.Current;
            SiteNames names = SiteNames.For(game.Ruleset);
            string Site(string id) => Text(names.Site(id));
            string json = Object(
                ("version", Text(Version)), ("game", Text(game.Token)), ("request_id", Text(requestId)), ("lock_id", Text(now.LockId)),
                ("round", Number(now.Round)), ("condition", Text(condition)), ("provider", Text(provider)),
                ("pins", Object(("prompt_version", Text(game.PromptVersion)), ("model", Text(game.Model)))),
                ("shown", Array(game.ShownInsights, Text)),
                ("input", Object(("board", Board(game, Site)), ("history", Array(game.Completed, r => Completed(r, Site))), ("current", Current(now, Site)))));
            // Last, and only when given: a request without it is the earlier format, answered in English.
            return locale == null ? json : json.Substring(0, json.Length - 1) + ",\"locale\":" + Text(locale) + "}";
        }

        private static string Board(GameHistory game, Func<string, string> site) => Object(
            ("ruleset", Text(game.Ruleset)), ("rounds", Number(game.Grants.Count)), ("grants", Array(game.Grants, g => Number(g))),
            ("carry_limit", Number(game.CarryLimit)), ("population", Number(game.Population)),
            ("sites", Array(game.Sites, s => Object(("id", site(s.Id)), ("parent", site(s.Parent)), ("cost", Number(s.Cost))))),
            ("branches", Array(game.Branches, b => Object(("root", site(b.Root)), ("name", Text(b.Name))))));

        private static string Completed(CompletedRound round, Func<string, string> site) => Object(
            ("round", Number(round.Round)), ("opening_lp", Number(round.OpeningLp)), ("grant", Number(round.Grant)),
            ("carry_in", Number(round.CarryIn)), ("released", Released(round.Release, site)),
            ("provisional", Plan(round.Provisional, site)), ("final", Plan(round.Final, site)), ("result", Result(round.Result, site)));

        private static string Result(RoundFacts result, Func<string, string> site) => Object(
            ("dispatches", Array(result.Dispatches, d => Object(
                ("target", site(d.Target)), ("new_sites", Array(d.NewSites, site)), ("rescued", Number(d.Rescued))))),
            ("sites", Array(result.Sites, s => Object(("id", site(s.Key)), ("rescued", Number(s.Value))))),
            ("rescued", Number(result.Rescued)), ("score", Number(result.Score)), ("spent", Number(result.Spent)),
            ("balance_after", Number(result.BalanceAfter)), ("carried", Number(result.Carried)), ("expired", Number(result.Expired)));

        private static string Current(CurrentRound round, Func<string, string> site) => Object(
            ("round", Number(round.Round)), ("opening_lp", Number(round.OpeningLp)), ("grant", Number(round.Grant)),
            ("carry_in", Number(round.CarryIn)), ("released", Released(round.Release, site)), ("provisional", Plan(round.Provisional, site)),
            ("proposals", Proposals(round.Proposals, site)), ("state", State(round.State, site)));

        /// <summary>Sorted by their own text, so the order says nothing about who proposed what. Duplicates stay.</summary>
        private static string Proposals(IEnumerable<SupportProposal> proposals, Func<string, string> site)
        {
            List<string> anonymous = proposals.Select(p => Object(
                ("targets", Array(p.Targets, site)), ("reason", Text(p.Reason)))).ToList();
            anonymous.Sort(StringComparer.Ordinal);
            return "[" + string.Join(",", anonymous) + "]";
        }

        private static string State(DecisionState state, Func<string, string> site) => Object(
            ("score", Number(state.Score)), ("upcoming_grants", Array(state.UpcomingGrants, g => Number(g))), ("reached", Array(state.Reached, site)),
            ("branches", Array(state.Branches, b => Object(
                ("root", site(b.Root)), ("total", Number(b.Total)), ("confirmed", b.Confirmed ? "true" : "false"),
                ("observed", Number(b.Observed)), ("rescued", Number(b.Rescued)), ("remaining", Number(b.Remaining))))),
            ("quotes", Array(state.Quotes, q => Object(("id", site(q.Key)), ("alone", Number(q.Value))))),
            ("reports", Array(state.Reports, r => Object(("id", site(r.Site)), ("round", Number(r.Round)), ("values", Array(r.Values, v => Number(v))), ("unsure_count", Number(r.Unsure))))));

        private static string Released(PublicRelease release, Func<string, string> site) => Object(
            ("sites", Array(release.Sites, s => Object(("id", site(s.Site)), ("values", Array(s.Values, v => Number(v))), ("unsure_count", Number(s.Unsure))))),
            ("progress", Array(release.Progress, b => Object(("root", site(b.Root)), ("observed", Number(b.Observed))))),
            ("confirmed", Array(release.Confirmed, c => Object(
                ("root", site(c.Root)), ("total", Number(c.Total))))));

        private static string Plan(LockedPlan plan, Func<string, string> site) => Object(("targets", Array(plan.Targets, site)), ("cost", Number(plan.Cost)));

        // ----- JSON
        private static string Text(string value) => SupportSnapshot.Quote(value); // null stays null
        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Number(int? value) => value.HasValue ? Number(value.Value) : "null";
        private static string Array<T>(IEnumerable<T> items, Func<T, string> write) => "[" + string.Join(",", items.Select(write)) + "]";

        private static string Object(params (string name, string json)[] fields)
        {
            var json = new StringBuilder("{");
            foreach ((string name, string value) in fields)
                json.Append(json.Length > 1 ? "," : "").Append(Text(name)).Append(':').Append(value);
            return json.Append('}').ToString();
        }
    }
}
