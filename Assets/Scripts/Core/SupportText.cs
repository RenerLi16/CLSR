using System;
using System.Collections.Generic;
using System.Linq;

namespace CLSR.Simulation
{
    /// <summary>
    /// Works out every value of a support message again from the board on this screen. The service sends typed values; a
    /// message with a price, a balance, a count or a lost route that this board does not show is not displayed.
    /// </summary>
    public static class SupportFacts
    {
        /// <summary>Slots that name destinations, and slots that name a branch by its first site. All others are numbers.</summary>
        private static readonly string[] SiteSlots = { "skip", "added", "goal", "site", "sites" };

        /// <summary>Null when every value is right, else a short code.</summary>
        public static string Problem(Stage5Reply reply, GameHistory history, string condition, PublicView view, SiteNames names)
        {
            bool question = condition == StudyProtocol.ConstructiveDissent;
            var given = new Dictionary<string, SupportValue>();
            foreach (SupportValue value in reply.values ?? Array.Empty<SupportValue>())
            {
                if (value == null || string.IsNullOrEmpty(value.name) || given.ContainsKey(value.name)) return "invalid_values";
                given.Add(value.name, value);
            }
            var draft = view.Quote(history.Current.Provisional.Targets);
            // A question speaks about the team's own plan, a recommendation about the plan it recommends.
            string[] targets = question ? history.Current.Provisional.Targets.ToArray() : SupportReplyCheck.Targets(reply, names);
            RouteQuote plan = view.Quote(targets);
            if (!plan.IsValid || !draft.IsValid) return "invalid_values";
            int carried = view.CarriedAfter(plan.Total), pool = view.NextGrant + carried;

            var sites = new Dictionary<string, string[]>();
            foreach (string slot in SiteSlots.Concat(new[] { "branch" }))
            {
                if (!given.TryGetValue(slot, out SupportValue value)) continue;
                string[] ids = (value.sites ?? Array.Empty<string>()).Select(label => names.Id(label) ?? "").ToArray();
                if (value.number != -1 || ids.Length == 0 || ids.Distinct().Count() != ids.Length || ids.Any(id => view.Get(id) == null)) return "invalid_values";
                if (slot != "branch" && ids.Any(id => view.Get(id).IsReached)) return "invalid_values";
                sites.Add(slot, ids);
            }
            PublicNode One(string slot) => sites.TryGetValue(slot, out string[] ids) && ids.Length == 1 ? view.Get(ids[0]) : null;
            PublicNode goal = One("goal"), site = One("site"), branch = One("branch");
            if (sites.ContainsKey("goal") && goal == null || sites.ContainsKey("site") && site == null || sites.ContainsKey("branch") && branch?.BranchName == null) return "invalid_values";
            if (sites.TryGetValue("skip", out string[] skipped) && !skipped.All(id => draft.NewSites.Contains(id) && (question || !plan.NewSites.Contains(id)))) return "invalid_values";
            if (sites.TryGetValue("added", out string[] added) && !added.All(id => !draft.NewSites.Contains(id) && (question || plan.NewSites.Contains(id)))) return "invalid_values";
            if (goal != null && plan.NewSites.Contains(goal.Id)) return "invalid_values";

            int Extra(RouteQuote from, IEnumerable<string> more) => view.Quote(from.NewSites.Concat(more)).Total - from.Total;
            foreach (KeyValuePair<string, SupportValue> entry in given)
            {
                if (sites.ContainsKey(entry.Key)) continue;
                List<int> counts = site?.OpenCounts() ?? new List<int>();
                int? right = entry.Key switch
                {
                    "cost" => plan.Total,
                    "balance" => view.Pool,
                    "left" => view.Pool - plan.Total,
                    "carried" => carried,
                    "expired" => view.ExpiringAfter(plan.Total),
                    "pool" => view.NextGrant > 0 ? pool : (int?)null, // there is no pool after the last round
                    "saved" => draft.Total - plan.Total,
                    "saving" => targets.Sum(id => view.StandalonePrice(id)) - plan.Total,
                    "goal_cost" => goal == null ? (int?)null : Extra(plan, new[] { goal.Id }),
                    "extra" when added != null => Extra(draft, added),
                    "extra" when branch != null => view.Quote(view.Nodes.Where(n => !n.IsReached && view.PathFromCamp(n.Id)[0].Id == branch.Id).Select(n => n.Id)).Total,
                    "people" => branch != null && branch.BranchVerified ? branch.BranchRemaining : null,
                    "count" => counts.Count == 1 ? counts[0] : (int?)null,
                    "low" => counts.Count > 1 ? counts[0] : (int?)null,
                    "high" => counts.Count > 1 ? counts[counts.Count - 1] : (int?)null,
                    _ => null,
                };
                if (!right.HasValue || entry.Value.number != right.Value || (entry.Value.sites?.Length ?? 0) != 0) return "invalid_values";
            }
            sites.TryGetValue("sites", out string[] listed);
            return Claim(reply.insight_id, view, draft, plan, pool, goal, site, branch, skipped, listed, question) ? null : "invalid_values";
        }

        private static bool Included(PublicNode site, RouteQuote plan) => site != null && plan.NewSites.Contains(site.Id);
        private static bool Same(RouteQuote one, RouteQuote other) => new HashSet<string>(one.NewSites).SetEquals(other.NewSites);

        /// <summary>Whether a site is affordable next round after a plan that pays for exactly these sites now.</summary>
        private static bool Reaches(PublicView view, IEnumerable<string> paid, string goal)
        {
            int now = view.Quote(paid).Total;
            return view.Quote(paid.Append(goal)).Total - now <= view.NextGrant + view.CarriedAfter(now);
        }

        /// <summary>The claims that a sentence makes beyond its values.</summary>
        private static bool Claim(string insight, PublicView view, RouteQuote draft, RouteQuote plan, int pool, PublicNode goal, PublicNode site, PublicNode branch, string[] skipped, string[] sites, bool question)
        {
            List<int> counts = site?.OpenCounts() ?? new List<int>();
            int unsure = site?.OpenUnsure() ?? 0;
            switch (insight)
            {
                case "exhausted_branch":
                    return branch != null && branch.BranchVerified && branch.BranchRemaining == 0 && plan.NewSites.Any(id => view.PathFromCamp(id)[0].Id == branch.Id) == question;
                case "route_vs_empty" when skipped == null || skipped.Length != 1 || !view.Get(skipped[0]).OpenCounts().SequenceEqual(new[] { 0 }) || view.Get(skipped[0]).OpenUnsure() > 0:
                    return false;
                case "relies_on_report": // one number, more than nobody, and nobody was unsure
                    return Included(site, plan) && counts.Count == 1 && counts[0] > 0 && unsure == 0;
                case "mixed_report":
                    return Included(site, plan) && counts.Count == 1 && unsure > 0;
                case "unsure_site":
                    return Included(site, plan) && counts.Count == 0 && unsure > 0;
                case "unsure_avoided": // in the draft, and not in the recommended plan
                    return Included(site, draft) && (question || !Included(site, plan)) && counts.Count == 0 && unsure > 0;
                case "reports_conflict":
                    return Included(site, plan) && counts.Count > 1;
                case "conflict_avoided":
                    return Included(site, draft) && (question || !Included(site, plan)) && counts.Count > 1;
                case "proposal_divergence": // the plan costs a route that would be open if nobody were sent
                    return goal != null && view.NextGrant > 0 && plan.Total > 0 && Same(plan, draft) && (sites == null || sites.All(plan.NewSites.Contains)) &&
                        !Reaches(view, plan.NewSites, goal.Id) && Reaches(view, Array.Empty<string>(), goal.Id);
                case "proposal_divergence_access": // the plan keeps the route, and one more affordable site would cost it
                    return goal != null && view.NextGrant > 0 && Same(plan, draft) && Reaches(view, plan.NewSites, goal.Id) &&
                        view.Nodes.Any(n => !n.IsReached && !plan.NewSites.Contains(n.Id) && !(view.PathFromCamp(n.Id)[0] is PublicNode root && root.BranchVerified && root.BranchRemaining == 0) &&
                            view.Quote(plan.NewSites.Append(n.Id)).Total <= view.Pool && !Reaches(view, view.Quote(plan.NewSites.Append(n.Id)).NewSites, goal.Id));
                case "route_elsewhere" when !question && (plan.Total >= draft.Total || plan.NewSites.All(id => draft.NewSites.Contains(id))):
                    return false; // cheaper than the draft, and with other ground in it
                case "route_elsewhere":
                case "route_vs_empty":
                case "route_vs_search":
                case "advance_route": // within reach after the recommended plan, out of reach after the draft
                    return goal != null && view.NextGrant > 0 && view.Quote(plan.NewSites.Append(goal.Id)).Total - plan.Total <= pool != question;
                case "last_round_people": // the recommended plan enters the branch, the draft does not
                    return branch != null && branch.BranchVerified && branch.BranchRemaining > 0 && view.NextGrant == 0 &&
                        !draft.NewSites.Any(id => view.PathFromCamp(id)[0].Id == branch.Id) && (question || plan.NewSites.Any(id => view.PathFromCamp(id)[0].Id == branch.Id));
                case "last_round_ground":
                    return view.NextGrant == 0;
                default:
                    return true;
            }
        }
    }

    /// <summary>
    /// The approved sentences of the support messages (backend/stage5/resources/catalog_v5.json) and how a
    /// message is put together from them. English is held here; Tools/Localization/check_catalog.py proves that it is the
    /// service's own text, and the other languages come from their catalogs under the same keys.
    /// </summary>
    public static class SupportText
    {
        private static readonly Dictionary<string, string> English = new (string key, string text)[]
        {
            ("direct.none", "I recommend sending no one this round."),
            ("v5.open", "I recommend {targets} for {cost} LP."),
            ("v5.reasons.exhausted_branch", "The confirmed total of {branch} leaves no one there to rescue, and this plan uses no LP on it."),
            ("v5.reasons.last_round_extension", "Compared with your draft, it adds {added} for {extra} LP that would have no later use."),
            ("v5.reasons.finishes_confirmed", "It reaches every remaining site of {branch}, where the confirmed number still waiting is {people}."),
            ("v5.reasons.route_vs_empty", "{skip} was reported empty. Saving {saved} LP keeps {goal} within reach next round."),
            ("v5.reasons.route_vs_search", "Leaving out {skip} saves {saved} LP, which keeps {goal} within reach next round."),
            ("v5.reasons.advance_route", "It covers part of the way now, so {goal} would require only {goal_cost} LP next round, when your team has {pool} LP."),
            ("v5.reasons.route_elsewhere", "It uses {saved} LP less than your draft. That leaves {pool} LP next round, enough for {goal} at {goal_cost} LP."),
            ("v5.reasons.last_round_people", "It goes to {branch}, where the confirmed number still waiting is {people}, and this is the last round."),
            ("v5.reasons.uses_expiring", "Compared with your draft, it adds {added} for {extra} LP and lets fewer LP expire."),
            ("v5.reasons.nothing_left", "The confirmed totals leave no one to rescue on any site that is still unreached."),
            ("v5.reasons.nothing_affordable", "The {balance} LP available cannot reach any new site."),
            ("v5.reasons.reports_conflict", "The reports for {site} differ, from {low} to {high}, and this plan holds up either way."),
            ("v5.reasons.conflict_avoided", "The reports for {site} differ, from {low} to {high}, and this plan does not depend on that site."),
            ("v5.reasons.relies_on_report", "It includes {site}, where {count} was the number reported."),
            ("v5.reasons.mixed_report", "It includes {site}, where {count} was reported and another look was unsure."),
            ("v5.reasons.unsure_site", "No clear count was reported at {site}, and going there would settle it."),
            ("v5.reasons.unsure_avoided", "No clear count was reported at {site}, and this plan does not depend on that site."),
            ("v5.reasons.proposal_divergence", "It puts searching {sites} now ahead of keeping {goal} within reach next round."),
            ("v5.reasons.proposal_divergence_access", "It keeps {goal} within reach next round, when it would require {goal_cost} LP and your team would have {pool} LP."),
            ("v5.reasons.confirmed_plan", "It reaches every remaining site of {branch}, where the confirmed number still waiting is {people}."),
            ("v5.reasons.confirmed_people", "It searches part of {branch}, where the confirmed number still waiting is {people}."),
            ("v5.reasons.opens_view", "It brings {sites} into telescope range next round."),
            ("v5.reasons.shared_path", "The routes share trail, which saves {saving} LP compared with separate trips."),
            ("v5.reasons.keeps_points", "It carries {carried} LP over, so next round starts with {pool} LP."),
            ("v5.reasons.empty_plan", "It searches {sites} this round, while sending no one would rescue no one now."),
            ("v5.reasons.unknown_ground", "It searches {sites}, where nothing has been reported yet."),
            ("v5.reasons.covers_ground", "It reaches {sites} now, and crossing that trail needs no more LP in later decisions."),
            ("v5.reasons.last_round_ground", "It reaches {sites} in the last round, after which LP have no further use."),
            ("v5.questions.exhausted_branch.a", "The confirmed total of {branch} leaves no one to rescue there. What would your team gain by using LP on {sites}?"),
            ("v5.questions.last_round_extension.a", "This plan leaves {left} LP unused in the last round, and also reaching {added} would take {extra} LP. What makes leaving those LP unspent the better choice?"),
            ("v5.questions.finishes_confirmed.a", "The confirmed number still waiting on {branch} is {people}, and reaching all of it takes {extra} LP. What matters more to your team this round?"),
            ("v5.questions.route_vs_empty.a", "{skip} was reported empty. Searching it leaves {pool} LP next round, and {goal} would require {goal_cost} LP. What makes that search worth giving up access to {goal} next round?"),
            ("v5.questions.route_vs_empty.b", "The report for {skip} says no one is there. With it in the plan, your team has {pool} LP next round, and {goal} would require {goal_cost} LP. What makes {skip} worth more than access to {goal}?"),
            ("v5.questions.route_vs_search.a", "With {skip} in the plan, next round starts with {pool} LP, and {goal} would require {goal_cost} LP. What makes {skip} worth more to your team than access to {goal} next round?"),
            ("v5.questions.route_vs_search.b", "This plan leaves {pool} LP next round, and {goal} would require {goal_cost} LP. What does searching {skip} now offer that access to {goal} would not?"),
            ("v5.questions.advance_route.a", "After this plan, {goal} would require {goal_cost} LP next round, and your team would have {pool} LP. How does the plan make up for losing access to {goal} next round?"),
            ("v5.questions.advance_route.b", "Your team would have {pool} LP next round, and {goal} would require {goal_cost} LP. What does this plan offer in place of access to {goal}?"),
            ("v5.questions.route_elsewhere.a", "This plan leaves {pool} LP next round, and {goal} would require {goal_cost} LP. What does your team gain now that makes up for losing access to {goal} next round?"),
            ("v5.questions.route_elsewhere.b", "Reaching {goal} next round would require {goal_cost} LP, and this plan leaves {pool} LP. What makes the ground it reaches now worth more than that access?"),
            ("v5.questions.last_round_people.a", "This is the last round, and the confirmed number still waiting on {branch} is {people}. What makes {sites} a better use of the LP than going there?"),
            ("v5.questions.uses_expiring.a", "This plan lets {expired} LP expire, and also reaching {added} would take {extra} LP. What is the case for letting those LP expire?"),
            ("v5.questions.nothing_left.a", "The confirmed totals leave no one on any unreached site. What could your team still gain this round?"),
            ("v5.questions.nothing_affordable.a", "The {balance} LP available cannot reach any new site. Which unreached site matters most to your team, and why?"),
            ("v5.questions.reports_conflict.a", "The reports for {site} differ, from {low} to {high}. How would your plan change if the lower number is right?"),
            ("v5.questions.reports_conflict.b", "Reports for {site} range from {low} to {high}. What would your team do differently if only the lower count holds?"),
            ("v5.questions.conflict_avoided.a", "The reports for {site} differ, from {low} to {high}. What would your team lose if the lower number is right?"),
            ("v5.questions.conflict_avoided.b", "Reports for {site} range from {low} to {high}. What would this plan give up if only the lower count holds?"),
            ("v5.questions.relies_on_report.a", "How would your plan change if the count at {site} is too high?"),
            ("v5.questions.relies_on_report.b", "What would your team do differently if fewer people are at {site} than reported?"),
            ("v5.questions.mixed_report.a", "At {site}, {count} was reported and another look was unsure. How much does your plan depend on that number being right?"),
            ("v5.questions.mixed_report.b", "One report for {site} says {count}, and another look was unsure. What would your team change if that number is wrong?"),
            ("v5.questions.unsure_site.a", "Without a clear count at {site}, what evidence supports including it in your plan?"),
            ("v5.questions.unsure_site.b", "There is no clear count at {site}. What makes it a good place to send an expedition now?"),
            ("v5.questions.unsure_avoided.a", "Without a clear count at {site}, what evidence supports including it in your plan?"),
            ("v5.questions.unsure_avoided.b", "There is no clear count at {site}. What would your team lose if no one is there?"),
            ("v5.questions.proposal_divergence.a", "What makes searching more ground now worth giving up access to {goal} next round?"),
            ("v5.questions.proposal_divergence.b", "This plan searches more ground now and puts {goal} out of reach next round. What does your team expect to gain from that?"),
            ("v5.questions.proposal_divergence_access.a", "What makes keeping {goal} within reach next round worth searching less ground now?"),
            ("v5.questions.proposal_divergence_access.b", "This plan keeps {goal} within reach next round and searches less ground now. What does your team expect to gain from that?"),
            ("v5.questions.confirmed_plan.a", "This plan covers all that is left of {branch}, with {people} confirmed as still waiting. What would have to be true for another use of those LP to be better?"),
            ("v5.questions.confirmed_people.a", "The confirmed number still waiting on {branch} is {people}, but not where they are. What points to {sites} rather than the rest of the branch?"),
            ("v5.questions.opens_view.a", "This plan brings {sites} into telescope range next round. How much is that view worth to your team compared with the LP it takes?"),
            ("v5.questions.shared_path.a", "These routes share trail and save {saving} LP. Would each destination still earn a place in the plan on its own?"),
            ("v5.questions.keeps_points.a", "This plan carries {carried} LP over, so next round starts with {pool} LP. What do you expect those LP to make possible?"),
            ("v5.questions.keeps_points.b", "This plan saves {carried} LP and opens next round with {pool} LP. What does your team want to use them for?"),
            ("v5.questions.empty_plan.a", "This plan sends no one, and next round starts with {pool} LP. What will your team know then that would make waiting worthwhile?"),
            ("v5.questions.unknown_ground.a", "Nothing has been reported for {sites} yet. What makes that ground the right place for these LP now?"),
            ("v5.questions.covers_ground.a", "What evidence would most change your mind about using {cost} LP on {sites} now?"),
            ("v5.questions.last_round_ground.a", "This plan uses {cost} LP on {sites} in the last round. What evidence would most change your mind about it?"),
            ("v5.limits.goal_unknown", "How many people are at {goal} is unknown."),
            ("v5.limits.goal_reported", "The number reported at {goal} could be wrong."),
            ("v5.limits.report_may_be_wrong", "A report can be wrong."),
            ("v5.limits.total_unknown", "The total number of people on {branch} is still unknown."),
            ("v5.limits.place_unknown", "The confirmed total does not say where on {branch} they are."),
            ("v5.limits.points_expire", "It lets {expired} LP expire."),
            ("v5.limits.nothing_carried", "It carries no LP into next round."),
            ("v5.limits.no_rescue_now", "It rescues no one this round."),
            ("v5.limits.leaves_ground", "It leaves other sites unsearched."),
            ("v5.limits.nothing_more", "It cannot add any rescue."),
        }.ToDictionary(entry => entry.key, entry => entry.text);

        public static bool Knows(string insight) => English.ContainsKey("v5.reasons." + insight);

        /// <summary>
        /// The wording that a question about this comparison must have now: the next one each time the game has already shown
        /// it. The service works it out from the same list, so a retry, every seat and every language agree.
        /// </summary>
        public static string Phrasing(GameHistory history, string insight)
        {
            int wordings = 0;
            while (English.ContainsKey("v5.questions." + insight + "." + (char)('a' + wordings))) wordings++;
            return wordings == 0 ? null : ((char)('a' + history.ShownInsights.Count(shown => shown == insight) % wordings)).ToString();
        }

        /// <summary>The one text that a checked selection may have in this language, or null when a sentence or a value is missing.</summary>
        public static string Build(Language language, Stage5Reply reply, string condition, PublicView view, SiteNames names) =>
            Build(reply, condition, view, names, language.IsSource, language.IsSource ? null : (Func<string, string>)Loc.Template);

        /// <summary>The same against an explicit language. It reads and changes no process-wide setting.</summary>
        public static string Build(Wording words, Stage5Reply reply, string condition, PublicView view, SiteNames names) =>
            Build(reply, condition, view, names, words.Language.IsSource, words.Template);

        /// <summary>
        /// What a player reads of a selection that has passed <see cref="SupportReplyCheck"/>, in any language at any time. Since
        /// rescue-support-v5 the service itself says it in the words of the screens, so this is the checked sentence.
        /// </summary>
        public static string Shown(Wording words, Stage5Reply reply, string condition, PublicView view, SiteNames names) =>
            Build(words, reply, condition, view, names);

        private static string Build(Stage5Reply reply, string condition, PublicView view, SiteNames names, bool english, Func<string, string> template)
        {
            string Sentence(string key) => english ? English.TryGetValue(key, out string text) ? text : null : template(key);
            string List(IReadOnlyList<string> labels)
            {
                if (labels.Count == 1) return labels[0];
                string last = labels[labels.Count - 1];
                if (english) return string.Join(", ", labels.Take(labels.Count - 1)) + " and " + last;
                if (labels.Count == 2) return Named(template("arg.pair"), ("a", labels[0]), ("b", last));
                return Named(template("arg.list"), ("first", labels[0]), ("middle", string.Join(template("list.comma"), labels.Skip(1).Take(labels.Count - 2))), ("last", last));
            }
            string Fill(string sentence)
            {
                foreach (SupportValue value in reply.values ?? Array.Empty<SupportValue>())
                {
                    if (sentence == null) return null;
                    string slot = "{" + value.name + "}";
                    if (!sentence.Contains(slot)) continue;
                    string said = value.number >= 0 ? value.number.ToString(System.Globalization.CultureInfo.InvariantCulture) : List(value.sites);
                    if (value.name == "branch")
                    {
                        string name = view.Get(names.Id(value.sites[0]) ?? "")?.BranchName;
                        said = name == null ? null : english ? name : BranchName(name, template);
                    }
                    sentence = said == null ? null : sentence.Replace(slot, said);
                }
                return sentence == null || sentence.IndexOf('{') >= 0 ? null : sentence;
            }

            if (condition == StudyProtocol.ConstructiveDissent) return Fill(Sentence("v5.questions." + reply.insight_id + "." + reply.phrasing_id));
            string[] targets = reply.targets ?? Array.Empty<string>();
            string opening = targets.Length == 0 ? Sentence("direct.none") :
                Named(Sentence("v5.open"), ("targets", List(targets)),
                    ("cost", reply.cost.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            string reason = Fill(Sentence("v5.reasons." + reply.insight_id)), limit = Fill(Sentence("v5.limits." + reply.limit_id));
            return opening == null || reason == null || limit == null ? null : string.Join(english ? " " : "", opening, reason, limit);
        }

        private static string Named(string text, params (string name, string value)[] values)
        {
            foreach ((string name, string value) in values) text = text?.Replace("{" + name + "}", value);
            return text;
        }

        /// <summary>The branch as the other language calls it, from the same entries as every sign on the map.</summary>
        private static string BranchName(string english, Func<string, string> template) =>
            AuthoredText.Keys.TryGetValue(english, out string key) ? template(key) : null;
    }
}
