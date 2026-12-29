using static CedarFour.Terrain;
using static CedarFour.Noise;
namespace CedarFour;

// Planning and observation selection only see the public board, released facts and
// voluntarily communicated counts. The environment samples the private readings.
enum Strategy { Ratio, Immediate, Future, Spend, Bank, Prefix, Random, Largest, KnownOnly, SpendNow, Incidental, Fixed }
record Profile(string Name, Strategy Style, bool Arrange = true, double Share = 1, double Error = 0,
    bool Focus = true, bool Infer = true, bool Look = true, bool Global = true, double Follow = 1, bool Recall = true, int Coarse = 0, double Access = .07, double Saving = .09, double Early = .015,
    string Carry = null, // Third (V5Dev/FinalRound.cs): the balance that round 3 alone must leave, -1 for a free choice
    int Third = -1); // Carry: the balance a Fixed policy wants to keep after rounds 1, 2 and 3, one digit each

record struct RoundTrace(int From, int To, int Seen, int Confirmed, int[] Looks, int[] Reported,
    int Expired, int Cost, int People, int BestLeft);
record struct Record(int Score, int Early, int Checks, int Duplicates, int Looks, int Banked,
    int Expired, int SavedRounds, int Inferred, int Shared);
static class Players
{
    // Agree on a three-slot schedule in advance, before any private selection or reading.
    // Independent players see only the released set from earlier rounds.
    public static int Target(Terrain t, int reached, int seen, int scheduled, int seed, int r, int seat, Profile p)
    {
        int legal = t.Visible[reached] & ~(seen | scheduled);
        int pick = -1;
        double best = -1;
        for (int b = 0; b < 4; b++)
        {
            int branch = t.Branch[b], options = branch & legal;
            int need = t.Need[b] - Count((seen | scheduled) & branch);
            if (p.Infer && need <= 0 && Count(branch & ~(reached | seen | scheduled)) == 1) continue;
            double bonus = p.Focus && need > 0 && need <= Count(options)
                ? (need == 1 ? 1.05 : 0.44) : 0;
            for (int m = options; m != 0; m &= m - 1)
            {
                int i = Low(m);
                double rank = Draw(seed, r, 1 + seat, i) + bonus;
                if (rank > best) { best = rank; pick = i; }
            }
        }
        return pick;
    }

    static double Sum(int mask, ReadOnlySpan<double> values)
    {
        double s = 0;
        for (; mask != 0; mask &= mask - 1) s += values[Low(mask)];
        return s;
    }

    // Exchangeable prior. Only use a branch's total after it is released.
    // A known rescue replaces a previous sighting, never subtract both.
    public static int Values(Terrain t, ReadOnlySpan<int> facts, ReadOnlySpan<int> reports,
        Profile p, Span<double> v, out int exact)
    {
        int unknown = 0, remaining = 21;
        exact = 0;
        for (int b = 0; b < 4; b++)
        {
            int known = 0, missing = 0;
            for (int m = t.Branch[b]; m != 0; m &= m - 1)
            {
                int i = Low(m);
                if (facts[i] < 0) missing |= 1 << i;
                else { known += facts[i]; v[i] = facts[i]; }
            }
            if (reports[b] >= 0 && p.Infer)
            {
                remaining -= reports[b];
                if (missing == 0) continue;
                int left = Math.Max(0, reports[b] - known);
                if (Count(missing) == 1 || left == 0) exact |= missing;
                double mean = (double)left / Count(missing);
                for (int m = missing; m != 0; m &= m - 1) v[Low(m)] = mean;
            }
            else { remaining -= known; unknown |= missing; }
        }
        if (unknown != 0)
        {
            double prior = p.Global ? Math.Max(0, remaining) / (double)Count(unknown) : 21.0 / 16;
            if (p.Style == Strategy.KnownOnly) prior = 0;
            for (int m = unknown; m != 0; m &= m - 1) v[Low(m)] = prior;
        }
        return unknown;
    }

    [ThreadStatic] static double[] scores;
    public static Move Dispatch(Rules rules, int state, int r, int seed, Profile p,
        ReadOnlySpan<int> facts, ReadOnlySpan<int> reports, int seen, out int inferred)
    {
        var t = rules.T; var pos = rules.Layers[r][state]; var edges = rules.Edges[r][state];
        if (p.Third >= 0 && r == 2)
        {
            // Never a nearest balance: where the wanted one cannot be left, the choice stays free and the caller sees it.
            var wanted = Array.FindAll(edges, e => rules.Layers[r + 1][e.To].Bank == p.Third);
            if (wanted.Length > 0) edges = wanted;
        }
        int start = pos.Mask, funds = pos.Bank + rules.Grants[r];
        Span<double> v = stackalloc double[16];
        Values(t, facts, reports, p, v, out int exact);
        inferred = Count(exact);
        if (p.Style is Strategy.Ratio or Strategy.Prefix or Strategy.Largest or Strategy.KnownOnly)
        {
            int m = start, future = 0;
            if (p.Style == Strategy.Prefix) for (int i = r + 1; i < 4; i++) future += rules.Grants[i];
            while (funds > 0)
            {
                double best = double.NegativeInfinity;
                int add = 0;
                for (int i = 0; i < 16; i++)
                {
                    int extra = t.Path[i] & ~m, cost = t.Cost[m | extra] - t.Cost[m];
                    if (cost <= 0 || cost > funds + future) continue;
                    double value = Sum(extra, v) / cost;
                    if (p.Style == Strategy.Largest)
                        value = Count(t.Branch[Array.FindIndex(t.Branch, b => (b & (1 << i)) != 0)] & ~m) - .01 * cost;
                    double rank = value + 1e-7 * Draw(seed, r, 36, i);
                    if (rank > best) { best = rank; add = extra; }
                }
                if (add == 0) break;
                int before = m;
                for (; add != 0; add &= add - 1)
                {
                    int next = m | (add & -add), cost = t.Cost[next] - t.Cost[m];
                    if (cost > funds) break;
                    m = next; funds -= cost;
                }
                if (m == before) break;
            }
            foreach (var e in edges) if (rules.Layers[r + 1][e.To].Mask == m) return e;
            throw new InvalidOperationException("Unreachable greedy move");
        }

        if (p.Style is Strategy.SpendNow or Strategy.Incidental or Strategy.Fixed && r < 3) return Myopic(rules, edges, start, funds, r, seed, p, v);

        bool plan = r < 3 && p.Style is Strategy.Future or Strategy.Spend or Strategy.Bank;
        if (plan)
        {
            scores ??= new double[65536];
            foreach (var end in rules.Layers[4]) scores[end.Mask] = Sum(end.Mask & ~start, v);
        }
        double high = double.NegativeInfinity;
        Move selected = default;
        foreach (var e in edges)
        {
            var next = rules.Layers[r + 1][e.To];
            double value = Sum(next.Mask & ~start, v);
            if (p.Style == Strategy.Random) value = e.Spent;
            if (plan)
            {
                double finish = 0;
                foreach (int end in rules.Completion[r][e.To]) finish = Math.Max(finish, scores[end]);
                int options = Count(t.Visible[next.Mask] & ~t.Visible[start] & ~(seen | exact));
                // Keep options open between similarly valued final bundles.
                value = finish + p.Access * options + p.Early * value + p.Saving * next.Bank - .3 * e.Expired;
                if (p.Style == Strategy.Spend) value += 100 * e.Spent;
                if (p.Style == Strategy.Bank) value -= 100 * (e.Spent + 10 * e.Expired);
            }
            value += 1e-7 * Draw(seed, r, 31, next.Mask);
            if (value > high) { high = value; selected = e; }
        }
        return selected;
    }

    // The baselines of the price comparison (V4Dev/README.md). They look at this round's estimate only: no route, no
    // later round and no preference for a balance beyond the rule itself. Round 4 is the ordinary immediate choice.
    static Move Myopic(Rules rules, Move[] edges, int start, int funds, int r, int seed, Profile p, ReadOnlySpan<double> v)
    {
        int most = 0, wanted = p.Style == Strategy.Fixed ? p.Carry[r] - '0' : 0, near = int.MaxValue;
        foreach (var e in edges)
        {
            most = Math.Max(most, e.Spent);
            near = Math.Min(near, Math.Abs(funds - e.Spent - wanted));
        }
        // The best immediate plan at one exact price; ties are settled by the seed.
        double Best(int spent, ReadOnlySpan<double> values, out Move move)
        {
            double high = double.NegativeInfinity, plain = double.NegativeInfinity;
            move = default;
            foreach (var e in edges)
            {
                if (e.Spent != spent) continue;
                int mask = rules.Layers[r + 1][e.To].Mask;
                double value = Sum(mask & ~start, values), rank = value + 1e-7 * Draw(seed, r, 31, mask);
                if (rank > high) { high = rank; plain = value; move = e; }
            }
            return plain;
        }
        if (p.Style == Strategy.Fixed)
        {
            // Not every balance can be kept. The nearest one is used, the lower of two; Compare counts it as infeasible.
            int left = wanted - near >= 0 && edges.Any(e => funds - e.Spent == wanted - near) ? wanted - near : wanted + near;
            Best(funds - left, v, out Move kept);
            return kept;
        }
        double full = Best(most, v, out Move all);
        if (p.Style == Strategy.Incidental && most > 0 && Best(most - 1, v, out Move cheaper) >= full - 1e-9) return cheaper;
        return all;
    }
}

class Match(Rules rules, Layout layout)
{
    public readonly Rules Rules = rules;
    public readonly Truth Y = new(rules, layout);
    public Record Play(Profile p, int seed, RoundTrace[] log = null, int force = -1, bool triplicate = false)
    {
        var t = Rules.T;
        int state = 0, seen = 0, released = 0, early = 0, repeats = 0, looks = 0, bank = 0,
            expired = 0, save = 0, deduced = 0, shared = 0;
        Span<int> facts = stackalloc int[16], reports = stackalloc int[4], scheduled = stackalloc int[3],
            actual = stackalloc int[3], readings = stackalloc int[3];
        facts.Fill(-1); reports.Fill(-1);
        for (int r = 0; r < 4; r++)
        {
            int reached = Rules.Layers[r][state].Mask, assigned = 0;
            if (!p.Recall) for (int m = seen & ~reached; m != 0; m &= m - 1) facts[Terrain.Low(m)] = -1;
            for (int s = 0; s < 3; s++)
            {
                int k = !p.Look ? -1 : Players.Target(t, reached, seen, p.Arrange ? assigned : 0, seed, r, s, p);
                scheduled[s] = k;
                if (k >= 0) assigned |= 1 << k;
            }
            int used = 0;
            for (int s = 0; s < 3; s++)
            {
                int i = scheduled[s];
                if (p.Arrange && p.Look && Draw(seed, r, 80 + s, 0) >= p.Follow)
                    i = Players.Target(t, reached, seen, 0, seed, r, s, p);
                if (r == 0 && triplicate) i = scheduled[0];
                actual[s] = i; readings[s] = -1;
                if (i < 0) continue;
                looks++;
                if ((used & (1 << i)) != 0) repeats++;
                used |= 1 << i;
                int n = Y.Layout.Survivors[i];
                if (Draw(seed, r, 50 + s, i) < p.Error)
                    n = Math.Clamp(n + (Draw(seed, r, 60 + s, i) < .5 ? -1 : 1), 0, 4);
                // Sensitivity only. Group looks as empty/small/large using low or high endpoints.
                if (p.Coarse > 0 && n > 0) n = n <= 2 ? p.Coarse : p.Coarse + 2;
                if (Draw(seed, r, 70 + s, i) < p.Share) { facts[i] = readings[s] = n; shared++; }
            }
            seen |= used;
            for (int b = 0; b < 4; b++) if (Count(t.Branch[b] & seen) >= t.Need[b])
            {
                released |= 1 << b; reports[b] = Y.Totals[b];
            }
            if (r == 1) early = Count(released);
            var e = Players.Dispatch(Rules, state, r, seed, p, facts, reports, seen, out int inferred);
            if (r == 0 && force >= 0) e = Rules.Edges[0][0][force];
            var next = Rules.Layers[r + 1][e.To];
            for (int m = next.Mask & ~reached; m != 0; m &= m - 1)
                facts[Low(m)] = Y.Layout.Survivors[Low(m)];
            bank += next.Bank; expired += e.Expired; deduced += inferred;
            if (next.Bank > 0 && Rules.Edges[r][state].Any(a => a.Spent > e.Spent)) save++;
            if (log != null) log[r] = new(state, e.To, seen, released, actual.ToArray(), readings.ToArray(),
                e.Expired, e.Spent, Y.Saved[next.Mask] - Y.Saved[reached], Y.Ceiling[r + 1][e.To]);
            state = e.To;
        }
        return new(Y.Ceiling[4][state], early, Count(released), repeats, looks, bank, expired, save, deduced, shared);
    }
}
