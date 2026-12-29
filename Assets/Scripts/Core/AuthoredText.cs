using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CLSR.Simulation
{
    /// <summary>
    /// The text that maps store (names, notes, briefings, reports), each with its catalog key. The stored English stays in the
    /// assets, records and requests; only what players read is looked up here, always as a whole and never by parts.
    /// </summary>
    public static class AuthoredText
    {
        public static readonly IReadOnlyDictionary<string, string> Keys = new Dictionary<string, string>
        {
            ["Cedar Valley"] = "map.cedar",
            ["Mountain Search"] = "map.mountain",
            ["Blackridge Storm Rescue"] = "map.blackridge",
            ["West Fork"] = "site.west",
            ["Fallen Timber Trail"] = "site.timber",
            ["Fire Lookout"] = "site.fire",
            ["Creek Shelter"] = "site.creek",
            ["North Pass"] = "site.pass",
            ["Rockslide Gate"] = "site.rock",
            ["Upper Ridge"] = "site.ridge",
            ["Summit Cabin"] = "site.summit",
            ["Miner's Hut"] = "site.hut",
            ["Lake Fork"] = "site.lake",
            ["Flooded Causeway"] = "site.water",
            ["Lakeside Camp"] = "site.shore",
            ["Weather Station"] = "site.weather",
            ["South Spur"] = "site.south",
            ["Timber Cut"] = "site.cut",
            ["Gravel Pit"] = "site.gravel",
            ["Slide Zone"] = "site.slide",
            ["Ridge Cache"] = "site.cache",
            ["Every point a team carries is spent crossing the trail. A team keeps walking while it can still pay the next stretch, and stops where it runs out. The cache at Creek Shelter supplies points the day after a team passes it."] = "blackridge.brief",
            ["Supply cache at Creek Shelter grants +5 next day. The lookout is farther along the other trail."] = "blackridge.west",
            ["No cache. The summit is the longest approach in the pass."] = "blackridge.north",
            ["No cache. The two outer sites are equally deep, but the approaches may differ in cost."] = "blackridge.lake",
            ["No cache. The ridge route extends beyond Slide Zone."] = "blackridge.south",
            ["Second-pass aerial sweep: the North Pass count included a packing crew that had already evacuated. The South Spur count missed a group holding near Ridge Cache."] = "blackridge.report",
            ["Every point a team carries is spent crossing the trail. A team keeps walking while it can still pay the next stretch, and stops where it runs out. The storage camp at N3 supplies points the day after a team passes it."] = "cedar.brief",
            ["Supply cache at N3 grants +5 next day. Both far sites are roughly three points from camp."] = "cedar.north",
            ["No cache. Trail crews expect the two outer approaches to differ in cost."] = "cedar.west",
            ["No cache. The river forks lead to a shorter spur and a longer approach."] = "cedar.river",
            ["No storage · about 3 points to the upper pass"] = "cedar.cliff",
            ["Second-pass aerial sweep: the River Road count included a supply column already recounted at camp. The Cliff Pass sweep missed a large group holding in the upper pass."] = "cedar.report",
            ["Six rounds, one shared balance. The team receives 4 points in round 1 and 2 more at the start of each later round; unspent points carry over. A plan may send teams to any number of destinations. Each site on a route costs its listed points the first time any team reaches it; trail the team has already reached is free."] = "cedar.six",
            ["Four rounds, one shared balance. Each round the team sends teams to any set of destinations; shared trail is paid once and trail already reached is free. Unspent points carry into the next round only up to the limit; the rest expire. Each player gets one free telescope look per round."] = "cedar.four",
            ["Two far sites lie past the N2 fork."] = "cedar.fork.n",
            ["Two outer sites lie past the W2 fork."] = "cedar.fork.w",
            ["Trail crews expect the two outer approaches to differ in cost."] = "cedar.trails",
            ["The river forks lead to a shorter spur and a longer approach."] = "cedar.forks",
            ["A single trail climbs to the upper pass."] = "cedar.ascent",
            ["Second-pass aerial sweep: the River Road count included a supply crew already counted at camp."] = "cedar.river.report",
            ["Upper-pass sweep: the earlier Cliff Pass sweep missed a group holding in the upper pass."] = "cedar.pass.report",
            ["Alpine Ridge"] = "branch.a",
            ["Birch Woods"] = "branch.b",
            ["Creek Road"] = "branch.c",
            ["Drift Pass"] = "branch.d",
            ["Branch A"] = "branch.practice.a",
            ["Branch B"] = "branch.practice.b",
            ["North Ridge"] = "sight.631",
            ["West Woods"] = "sight.634",
            ["Cliff Pass"] = "sight.637",
            ["River Road"] = "setupOld.847",
            ["Observe distinct sites to confirm a branch total. Unused EP carry over up to 2."] = "board.916",
            ["Practice round."] = "board.1006",
        };

        /// <summary>
        /// The English on screen for the few stored texts that name the resource or the first round in older words. The stored
        /// text stays the lookup key and stays in the assets, checks and records. No entry: the stored text is shown.
        /// </summary>
        private static readonly Dictionary<string, string> English = new (string key, string text)[]
        {
            ("blackridge.brief", "All the LP a team carries are for crossing the trail. A team keeps walking while its LP cover the next stretch, and stops where they run out. The cache at Creek Shelter supplies LP the day after a team passes it."),
            ("blackridge.west", "Supply cache at Creek Shelter grants +5 LP next day. The lookout is farther along the other trail."),
            ("blackridge.lake", "No cache. The two outer sites are equally deep, but the approaches may need different amounts of LP."),
            ("cedar.brief", "All the LP a team carries are for crossing the trail. A team keeps walking while its LP cover the next stretch, and stops where they run out. The storage camp at N3 supplies LP the day after a team passes it."),
            ("cedar.north", "Supply cache at N3 grants +5 LP next day. Both far sites are roughly 3 LP from camp."),
            ("cedar.west", "No cache. Trail crews expect the two outer approaches to need different amounts of LP."),
            ("cedar.cliff", "No storage · about 3 LP to the upper pass"),
            ("cedar.six", "Six rounds, one shared balance. The team receives 4 LP in round 1 and 2 LP more at the start of each later round; unspent LP carry over. A plan may send teams to any number of destinations. Each site on a route needs its listed LP the first time any team reaches it; trail the team has already reached needs none."),
            ("cedar.four", "Four rounds, one shared balance. Each round the team sends teams to any set of destinations; shared trail counts once and trail already reached needs no LP. Unspent LP carry into the next round only up to the limit; the rest expire. Each player gets one free telescope look per round."),
            ("cedar.trails", "Trail crews expect the two outer approaches to need different amounts of LP."),
            ("board.916", "Observe distinct sites to confirm a branch total. Up to 2 unused LP carry over."),
            ("board.1006", "Tutorial round."),
        }.ToDictionary(entry => entry.key, entry => entry.text);

        /// <summary>The English a player reads for a stored text.</summary>
        internal static string Shown(string stored) => Keys.TryGetValue(Plain(stored), out string key) && English.TryGetValue(key, out string text) ? text : stored;

        /// <summary>Line breaks in an asset file are not part of the text.</summary>
        internal static string Plain(string stored)
        {
            if (stored.IndexOf('\n') < 0 && stored.IndexOf("  ") < 0) return stored.Trim();
            var text = new StringBuilder(stored.Length);
            foreach (string word in stored.Split(new[] { ' ', '\n', '\r', '\t' }, System.StringSplitOptions.RemoveEmptyEntries)) text.Append(text.Length > 0 ? " " : "").Append(word);
            return text.ToString();
        }
    }
}
