using CLSR.Simulation;
using System.Numerics;
using System.Text.Json;
using static System.Numerics.BitOperations;

namespace CedarFour;

// Array order follows the authored asset. A route includes all its ancestors outside camp.
record Layout(string Name, int[] Grants, int Carry, int[] Estimates, string[] Ids,
              int[] Costs, int[] Survivors)
{
    public static Layout Read(string path) => JsonSerializer.Deserialize<Layout>(
        File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    public ScenarioSpec Spec(ScenarioSpec authored)
    {
        var nodes = authored.Nodes.Where(n => n.Id != ScenarioSpec.CampId).ToArray();
        if (!Ids.SequenceEqual(nodes.Select(n => n.Id)) || Ids.Length != 16 ||
            !authored.Branches.Select(b => b.RootId).SequenceEqual(new[] { "N1", "W1", "R1", "C1" }) ||
            Costs.Length != 16 || Survivors.Length != 16 || Estimates.Length != 4 || Grants.Length != 4 ||
            Survivors.Any(v => v < 0 || v > 4) || Costs.Any(c => c < 1) || Carry < 0 ||
            Estimates.Any(x => x < 0) || Grants.Any(g => g < 1))
            throw new InvalidDataException("Bad layout or changed Cedar Valley asset.");
        var revised = new List<NodeSpec> { authored.Get(ScenarioSpec.CampId) };
        for (int i = 0; i < nodes.Length; i++)
            revised.Add(new(Ids[i], nodes[i].ParentId, nodes[i].Depth, Costs[i], Survivors[i], 0));
        var branches = authored.Branches.Select((b, i) => new BranchReportSpec(
            b.Name, b.RootId, Estimates[i], "")).ToArray();
        var spec = new ScenarioSpec(Name, 4, Grants[0], Grants.Sum(), 16, "", revised,
            branches, Array.Empty<IntelReportSpec>(), true, Grants, Carry, true, "balance_test");
        var problems = spec.Validate();
        if (problems.Count != 0) throw new InvalidDataException(string.Join(" ", problems));
        return spec;
    }
}

record struct Position(int Mask, int Bank);
record struct Move(int To, int Spent, int Expired);

// Public terrain only. Neither private counts nor attainable rescue scores are stored here.
class Terrain
{
    public readonly int[] Branch = new int[4], Path = new int[16], Parent = new int[16], Need = new int[4];
    public readonly int[] Cost = new int[65536], Visible = new int[65536], Tips = new int[65536];
    public readonly int[] Sets;
    public readonly string[] Ids;
    public const int All = 65535;
    public Terrain(ScenarioSpec spec)
    {
        var sites = spec.Nodes.Skip(1).ToArray();
        Ids = sites.Select(q => q.Id).ToArray();
        var sets = new List<int> { 0 };
        for (int i = 0; i < 16; i++)
        {
            int p = Array.IndexOf(Ids, sites[i].ParentId);
            if (p < 0 && sites[i].ParentId != "Camp") throw new InvalidDataException("Unknown parent");
            if (p >= i) throw new InvalidDataException("Expected topological order");
            Parent[i] = p < 0 ? 0 : 1 << p;
            Path[i] = (p < 0 ? 0 : Path[p]) | (1 << i);
            int b = spec.Branches.ToList().FindIndex(r => (Path[i] & (1 << Array.IndexOf(Ids, r.RootId))) != 0);
            Branch[b] |= 1 << i;
            int end = sets.Count;
            for (int j = 0; j < end; j++)
            {
                int s = sets[j];
                if ((s & Parent[i]) != Parent[i]) continue;
                int t = s | (1 << i);
                Cost[t] = Cost[s] + sites[i].Difficulty;
                Tips[t] = (Tips[s] & ~Parent[i]) | (1 << i);
                sets.Add(t);
            }
        }
        for (int b = 0; b < 4; b++) Need[b] = Count(Branch[b]) / 2 + 1;
        Sets = sets.ToArray();
        foreach (int m in Sets)
            for (int i = 0; i < 16; i++)
                if ((m & (1 << i)) == 0 && Count(Path[i] & ~m) <= 2) Visible[m] |= 1 << i;
    }
    public static int Count(int bits) => PopCount((uint)bits);
    public static int Low(int bits) => TrailingZeroCount((uint)bits);
    public int Mask(params string[] ids) => ids.Aggregate(0, (m, id) => m | Path[Array.IndexOf(Ids, id)]);
    public string List(int bits) => string.Join("+", Ids.Where((s, i) => (bits & (1 << i)) != 0));
    public string Targets(int from, int to) => List(Tips[to] & ~from);
}

// Exact reachable states, including idle turns, unspent LP and overflow.
// All equivalent orders / redundant targets lead to one action.
class Rules
{
    public readonly Terrain T;
    public readonly int[] Grants;
    public readonly int Cap;
    public readonly int[] Widest, Premium;
    public readonly Position[][] Layers = new Position[5][];
    public readonly Move[][][] Edges = new Move[4][][];
    public readonly int[][][] Completion = new int[4][][];
    public Rules(Terrain t, int[] grants, int carry)
    {
        T = t; Grants = grants; Cap = carry; Layers[0] = new[] { new Position(0, 0) };
        for (int r = 0; r < 4; r++)
        {
            var next = new Dictionary<Position, int>();
            Edges[r] = new Move[Layers[r].Length][];
            for (int s = 0; s < Layers[r].Length; s++)
            {
                Position p = Layers[r][s]; int funds = p.Bank + grants[r];
                var list = new List<Move>();
                foreach (int m in T.Sets)
                {
                    int price = T.Cost[m] - T.Cost[p.Mask];
                    if ((m & p.Mask) != p.Mask || price > funds) continue;
                    int bank = r == 3 ? 0 : Math.Min(Cap, funds - price);
                    var target = new Position(m, bank);
                    if (!next.TryGetValue(target, out int id)) next[target] = id = next.Count;
                    list.Add(new(id, price, r == 3 ? 0 : funds - price - bank));
                }
                Edges[r][s] = list.ToArray();
            }
            Layers[r + 1] = next.OrderBy(k => k.Value).Select(k => k.Key).ToArray();
        }
        var endings = Layers[4].Select(p => p.Mask).ToArray();
        Widest = endings.GroupBy(Terrain.Count).OrderByDescending(g => g.Key).First().ToArray();
        // With the two public prices, total LP minus sites counts the two-point sites.
        Premium = endings.GroupBy(m => (t.Cost[m] - Terrain.Count(m), t.Cost[m]))
            .OrderByDescending(g => g.Key).First().ToArray();
        // Endings reachable from each post-dispatch state. Computed without survivor counts.
        for (int r = 3; r >= 0; r--)
        {
            Completion[r] = new int[Layers[r + 1].Length][];
            for (int i = 0; i < Completion[r].Length; i++)
            {
                Completion[r][i] = r == 3 ? new[] { Layers[r + 1][i].Mask } :
                    Edges[r + 1][i].SelectMany(m => Completion[r + 1][m.To]).Distinct().ToArray();
            }
        }
    }
}

class Truth
{
    public readonly int[] Saved = new int[65536], Totals = new int[4];
    public readonly int[][] Ceiling = new int[5][];
    public readonly int Best;
    public readonly Layout Layout;
    public Truth(Rules rules, Layout a)
    {
        Layout = a;
        var t = rules.T;
        for (int b = 0; b < 4; b++) for (int i = 0; i < 16; i++) if ((t.Branch[b] & (1 << i)) != 0) Totals[b] += a.Survivors[i];
        foreach (int s in t.Sets)
            for (int k = s; k != 0; k &= k - 1) Saved[s] += a.Survivors[Terrain.Low(k)];
        Ceiling[4] = rules.Layers[4].Select(p => Saved[p.Mask]).ToArray();
        for (int r = 3; r >= 0; r--)
        {
            Ceiling[r] = new int[rules.Layers[r].Length];
            for (int s = 0; s < Ceiling[r].Length; s++)
            {
                int best = 0;
                foreach (var e in rules.Edges[r][s]) best = Math.Max(best, Ceiling[r + 1][e.To]);
                Ceiling[r][s] = best;
            }
        }
        Best = Ceiling[0][0];
    }
}
