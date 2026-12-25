using static CedarFour.Terrain;
namespace CedarFour;

static partial class Information
{
    // Blind strategies draw up a wishlist using the entire budget, then follow it in order.
    // Ignore timing for this upper stress test. Resolve all ties with equal probabilities.
    static IEnumerable<(string rule, double mean, int low, int high)> Trails(Match match)
    {
        var t = match.Rules.T;
        foreach (var rule in new[] { "price", "length", "length then cheap", "price then length", "length then price", "cheap then length" })
        {
            var memo = new Dictionary<int, (double, int, int)>();
            (double mu, int lo, int hi) Visit(int m)
            {
                if (memo.TryGetValue(m, out var cached)) return cached;
                int best = int.MinValue, count = 0, lo = int.MaxValue, hi = 0;
                double sum = 0;
                foreach (int path in t.Path)
                {
                    int after = m | path;
                    if (after == m || t.Cost[after] > 14) continue;
                    int d = Count(path & ~m), c = t.Cost[after] - t.Cost[m];
                    int rank = rule switch
                    {
                        "price" => c,
                        "length" => d,
                        "length then cheap" => 100 * d - c,
                        "price then length" => 100 * c + d,
                        "length then price" => 100 * d + c,
                        _ => d - 100 * c
                    };
                    if (rank < best) continue;
                    if (rank > best) { sum = 0; count = 0; lo = int.MaxValue; hi = 0; best = rank; }
                    var s = Visit(after);
                    count++; sum += s.mu; lo = Math.Min(lo, s.lo); hi = Math.Max(hi, s.hi);
                }
                int saved = match.Y.Saved[m];
                return memo[m] = count == 0 ? (saved, saved, saved) : (sum / count, lo, hi);
            }
            var z = Visit(0);
            yield return (rule, z.mu, z.lo, z.hi);
        }
    }
}
