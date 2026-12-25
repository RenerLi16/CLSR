namespace CedarFour;

using static Terrain;

// Stateless random streams keep observation preferences, counting errors and tie breaks
// aligned across policies, even when the teams visit different parts of the tree.
static class Noise
{
    public static double Draw(int seed, int day, int stream, int key)
    {
        unchecked
        {
            uint v = (uint)seed * 0x9e3779b9u + (uint)day * 0x85ebca6bu + (uint)stream * 0xc2b2ae35u + (uint)key;
            v = (v ^ (v >> 16)) * 0x7feb352du;
            v = (v ^ (v >> 15)) * 0x846ca68bu;
            return (v ^ (v >> 16)) * (1.0 / 4294967296.0);
        }
    }
}

enum Choice { Headlines, Immediate, Efficiency, Plan, RandomSpend, Coverage, Premium }
record Policy(string Name, Choice Style, bool Coordinate = true, bool Deduce = true,
              bool Pool = true, bool Verify = true, double Error = 0, double Focus = 1, bool Observe = true)
{
    public static readonly Policy Headlines = new("Reports", Choice.Headlines, false, false);
    public static readonly Policy Independent = new("Greedy", Choice.Immediate, false, false);
    public static readonly Policy Survey = new("Survey", Choice.Immediate, true, false);
    public static readonly Policy Deduction = new("Deduce", Choice.Immediate);
    public static readonly Policy Planner = new("Plan", Choice.Plan);
    public static readonly Policy Efficiency = new("Route ratio", Choice.Efficiency);
    public static readonly Policy Private = new("Solo vote", Choice.Plan, Pool: false);
    public static readonly Policy Unverified = new("No check", Choice.Plan, Verify: false);
    public static readonly Policy Loose = new("Loose plan", Choice.Plan, false);
    public static readonly Policy Blind = new("No telescope", Choice.Plan, Observe: false);
    public static readonly Policy Random = new("Random spend", Choice.RandomSpend, Observe: false);
    public static readonly Policy Coverage = new("Max sites", Choice.Coverage, Observe: false);
    public static readonly Policy Premium = new("Max expensive", Choice.Premium, Observe: false);
    public static readonly Policy[] Main = { Headlines, Independent, Survey, Deduction, Planner };
}

// These methods receive prices, public estimates/progress and the team's own readings.
// Only the evaluator has access to the hidden counts.
static class Team
{
    public static int Look(Terrain t, int reached, int seen, int assigned, int mine,
                           int day, int seat, int seed, bool coordinate, double focus, bool verify)
    {
        // Within a round all three choose from the same start-of-round position.
        int legal = t.Visible[reached] & ~(coordinate ? seen | assigned : mine);
        double best = double.NegativeInfinity; int chosen = -1;
        for (int b = 0; b < 4; b++)
        {
            int branch = t.Branch[b], used = branch & (seen | assigned);
            int need = t.Need[b] - Count(used);
            int opts = legal & branch;
            double bonus = 0;
            if (coordinate)
            {
                if (need > 0 && Count(opts) >= need) bonus = focus * (need == 1 ? 0.85 : 0.36);
                // Don't spend a new reading on the sole site deducible from a verified total.
                if (verify && need <= 0 && Count(branch & ~(reached | used)) == 1) continue;
            }
            for (int k = opts; k != 0; k &= k - 1)
            {
                int i = Low(k);
                double rank = Noise.Draw(seed, day, seat + 1, i) + bonus;
                if (rank > best) { best = rank; chosen = i; }
            }
        }
        return chosen; // -1 means no useful legal target
    }

    public static void Values(Terrain t, Position p, int[] estimates, int verified,
                              int[] readings, bool deduce, Span<double> values)
    {
        for (int b = 0; b < 4; b++)
        {
            int unknown = 0, known = 0, rescued = 0;
            for (int k = t.Branch[b]; k != 0; k &= k - 1)
            {
                int i = Low(k);
                if (readings[i] < 0) unknown |= 1 << i;
                else
                {
                    known += readings[i];
                    if ((p.Mask & (1 << i)) != 0) rescued += readings[i];
                    values[i] = readings[i];
                }
            }
            if (unknown == 0) continue;
            // A team can only subtract sightings from a confirmed total with certainty.
            int n = Count(t.Branch[b] & ~p.Mask);
            double prior = Math.Max(0, estimates[b] - rescued) / (double)n;
            double residual = Math.Max(0, estimates[b] - known) / (double)Count(unknown);
            double value = deduce && (verified & (1 << b)) != 0 ? residual : prior;
            for (int k = unknown; k != 0; k &= k - 1) values[Low(k)] = Math.Min(4, value);
        }
    }

    static double Sum(int mask, ReadOnlySpan<double> vals)
    {
        double sum = 0;
        for (int k = mask; k != 0; k &= k - 1) sum += vals[Low(k)];
        return sum;
    }

    // A tabletop alternative. Rank individual destinations by estimated people per
    // additional LP, then reprice after each pick. Buy the route from camp outward.
    // This never enumerates bundles or consults the list of future endings.
    static int RouteRatio(Rules rules, int r, int index, int seed, ReadOnlySpan<double> values)
    {
        var t = rules.T; var p = rules.Layers[r][index];
        int active = p.Mask, funds = p.Bank + rules.Grants[r], remaining = funds;
        for (int i = r + 1; i < 4; i++) remaining += rules.Grants[i];
        while (funds > 0)
        {
            int chosen = 0;
            double best = 0;
            for (int i = 0; i < t.Ids.Length; i++)
            {
                int extra = t.Path[i] & ~active;
                int cost = t.Cost[active | extra] - t.Cost[active];
                if (cost <= 0 || cost > remaining) continue;
                double ratio = Sum(extra, values) / cost + 0.0001 * Noise.Draw(seed, r, 36, i);
                if (ratio > best) { best = ratio; chosen = extra; }
            }
            if (chosen == 0) break;
            int before = active;
            for (int k = chosen; k != 0; k &= k - 1)
            {
                int after = active | (1 << Low(k));
                int price = t.Cost[after] - t.Cost[active];
                if (price > funds) break;
                active = after;
                remaining -= price;
                funds -= price;
            }
            if (before == active) break;
        }
        return Array.FindIndex(rules.Edges[r][index], e => rules.Layers[r + 1][e.To].Mask == active);
    }

    // Store one scratch vector per worker. Only entries in t.Sets are ever read.
    [ThreadStatic] static double[] totals;
    public static int Choose(Rules rules, Policy policy, int r, int index, int seed, int seat,
                             int[] estimates, int verified, int[] readings)
    {
        var p = rules.Layers[r][index]; var t = rules.T;
        Span<double> v = stackalloc double[16];
        Values(t, p, estimates, verified, readings, policy.Deduce, v);
        if (policy.Style == Choice.Efficiency) return RouteRatio(rules, r, index, seed, v);
        if (policy.Style == Choice.Headlines)
        {
            // Pursue the largest reported remaining group, using sightings to break ties.
            int target = -1; double largest = -1;
            for (int b = 0; b < 4; b++)
            {
                if ((t.Branch[b] & ~p.Mask) == 0) continue;
                double left = estimates[b] - Sum(t.Branch[b] & p.Mask, v) + Noise.Draw(seed, r, 30, b) * 0.001;
                if (left > largest) { largest = left; target = b; }
            }
            if (target >= 0)
            {
                for (int k = t.Branch[target] & ~p.Mask; k != 0; k &= k - 1)
                    v[Low(k)] += 1 + Math.Max(0, largest) / Count(t.Branch[target] & ~p.Mask);
            }
        }
        bool plan = policy.Style == Choice.Plan && r < 3;
        if (plan)
        {
            totals ??= new double[65536];
            foreach (var end in rules.Layers[4]) totals[end.Mask] = Sum(end.Mask, v);
        }
        double best = double.NegativeInfinity; int winner = -1;
        var edges = rules.Edges[r][index];
        for (int j = 0; j < edges.Length; j++)
        {
            var e = edges[j]; var y = rules.Layers[r + 1][e.To];
            double now = Sum(y.Mask & ~p.Mask, v), pred = now;
            if (plan)
            {
                double max = 0;
                foreach (int m in rules.Completion[r][e.To]) max = Math.Max(max, totals[m]);
                int options = Count(t.Visible[y.Mask] & ~t.Visible[p.Mask]);
                // Value a reachable final bundle first. Among close choices favor
                // new sightlines, useful slack and known rescues. No sampling hidden sites.
                pred = max + 0.025 * options + 0.018 * now + 0.035 * y.Bank;
            }
            double rank = pred + 0.0001 * Noise.Draw(seed, r, 10 + seat, y.Mask);
            if (rank > best) { best = rank; winner = j; }
        }
        return winner;
    }
}

record Day(int State, int Next, int Lost, int Expired, int Seen, int Verified, int Correction,
           int[] Looks, int[] Counts);
record Trial(int Score, Day[] Days);

class Experiment
{
    public readonly Rules Rules;
    public readonly Truth Truth;
    public Experiment(Rules rules, Layout a) { Rules = rules; Truth = new Truth(rules, a); }

    public Trial Play(int seed, Policy main, int forcedOpening = -1, int greedyRounds = 0, bool duplicateFirst = false)
    {
        var map = Truth.Layout; var t = Rules.T;
        // Pick one feasible final set uniformly. Never read rewards or observations.
        int target = -1;
        if (main.Style == Choice.Coverage || main.Style == Choice.Premium)
        {
            var pool = main.Style == Choice.Coverage ? Rules.Widest : Rules.Premium;
            target = pool[(int)(Noise.Draw(seed, 0, 72, 0) * pool.Length)];
        }
        var days = new Day[4]; int state = 0, seen = 0, verified = 0, corrected = 0;
        int[] estimates = (int[])map.Estimates.Clone();
        var readings = new int[4][]; // 0..2 private, 3 pooled
        int[] personal = new int[3];
        for (int i = 0; i < 4; i++) readings[i] = Enumerable.Repeat(-1, 16).ToArray();
        for (int r = 0; r < 4; r++)
        {
            var policy = r < greedyRounds ? Policy.Independent : main;
            int reached = Rules.Layers[r][state].Mask;
            int[] looks = new int[3], counts = new int[3]; int assigned = 0;
            for (int seat = 0; seat < 3; seat++)
            {
                int i = !policy.Observe ? -1 : Team.Look(t, reached, seen, assigned, personal[seat], r, seat, seed, policy.Coordinate, policy.Focus, policy.Verify);
                if (duplicateFirst && r == 0 && seat > 0) i = looks[0];
                looks[seat] = i;
                if (i < 0) { counts[seat] = -1; continue; }
                int v = map.Survivors[i];
                if (Noise.Draw(seed, r, 50 + seat, i) < policy.Error)
                    v = v == 0 ? 1 : v == 4 ? 3 : v + (Noise.Draw(seed, r, 60 + seat, i) < 0.5 ? -1 : 1);
                counts[seat] = readings[3][i] = readings[seat][i] = v;
                assigned |= 1 << i; personal[seat] |= 1 << i;
            }
            seen |= assigned;
            if (policy.Verify) for (int b = 0; b < 4; b++)
            {
                if (Count(seen & t.Branch[b]) < t.Need[b]) continue;
                verified |= 1 << b;
                estimates[b] = Truth.Totals[b];
                if (estimates[b] != map.Estimates[b]) corrected |= 1 << b;
            }
            int choice;
            if (r == 0 && forcedOpening >= 0) choice = forcedOpening;
            else if (target >= 0)
            {
                // Follow a feasible schedule of purchases toward the chosen endpoint.
                var moves = Rules.Edges[r][state];
                choice = -1;
                for (int j = 0; j < moves.Length; j++)
                {
                    var m = moves[j];
                    if ((Rules.Layers[r + 1][m.To].Mask & ~target) != 0 ||
                        (choice >= 0 && m.Spent <= moves[choice].Spent)) continue;
                    if (Array.IndexOf(Rules.Completion[r][m.To], target) >= 0) choice = j;
                }
            }
            else if (policy.Style == Choice.RandomSpend)
            {
                var options = Rules.Edges[r][state];
                int amount = options.Max(m => m.Spent);
                int pick = (int)(Noise.Draw(seed, r, 73, 0) * options.Count(m => m.Spent == amount));
                choice = Array.FindIndex(options, m => m.Spent == amount && pick-- == 0);
            }
            else if (policy.Pool)
                choice = Team.Choose(Rules, policy, r, state, seed, 0, estimates, verified, readings[3]);
            else
            {
                var votes = new int[3];
                for (int i = 0; i < 3; i++) votes[i] = Team.Choose(Rules, policy, r, state, seed, i, estimates, verified, readings[i]);
                choice = votes[0] == votes[1] || votes[0] == votes[2] ? votes[0] : votes[1] == votes[2] ? votes[1] : votes[(seed + r) % 3];
            }
            var e = Rules.Edges[r][state][choice];
            int next = Rules.Layers[r + 1][e.To].Mask;
            for (int k = next & ~reached; k != 0; k &= k - 1)
                for (int i = 0; i < 4; i++) readings[i][Low(k)] = map.Survivors[Low(k)];
            days[r] = new(state, e.To, Truth.Ceiling[r][state] - Truth.Ceiling[r + 1][e.To],
                e.Expired, seen, verified, corrected, looks, counts);
            state = e.To;
        }
        return new Trial(Truth.Ceiling[4][state], days);
    }
}
