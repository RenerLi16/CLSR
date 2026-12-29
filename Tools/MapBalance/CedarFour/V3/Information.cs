namespace CedarFour;

static partial class Information
{
    static Profile Blind = new("random spend", Strategy.Random, Look: false);
    static Profile Ordinary = new("ordinary ratio", Strategy.Ratio, Arrange: false, Share: .85, Error: .05, Focus: false);
    static Profile Strong = new("coordinated ratio", Strategy.Ratio);
    internal static Profile Plan = new("coordinated plan", Strategy.Future);
    static Profile Now = new("coordinated immediate", Strategy.Immediate);
    internal static Profile Loose = Ordinary with { Name = "ordinary plan", Style = Strategy.Future };
    static Profile NoFocus = Plan with { Name = "plan no reveal priority", Focus = false };
    static Profile NoInference = Plan with { Name = "plan ignore totals", Infer = false };
    static Profile Spend = Plan with { Name = "plan spend max", Style = Strategy.Spend };
    static Profile Bank = Plan with { Name = "plan bank max", Style = Strategy.Bank };
    static Profile Prefix = Strong with { Name = "coordinated prefix", Style = Strategy.Prefix };
    static Profile[] Profiles = {
        Blind, Blind with {Name="largest branch",Style=Strategy.Largest},
        Plan with {Name="plan no looks", Look=false}, Ordinary, Strong, Now, Prefix,
        Loose, Plan, NoFocus, NoInference, Spend, Bank,
        Ordinary with {Name="ordinary immediate",Style=Strategy.Immediate},
        Ordinary with {Name="ordinary perfect reporting",Share=1,Error=0},
        Ordinary with {Name="ordinary ratio focus",Focus=true},
        Strong with {Name="coordinated ratio no focus",Focus=false},
        Strong with {Name="coordinated known first",Style=Strategy.KnownOnly},
        Plan with {Name="plan independent targets",Arrange=false},
        Plan with {Name="plan 85% shared",Share=.85},
        Plan with {Name="plan 10% miscounts",Error=.1},
        Plan with {Name="plan 50% follow-through",Follow=.5},
        Plan with {Name="plan no memory",Recall=false},
        Plan with {Name="plan flat prior",Global=false},
        Plan with {Name="plan no focus or inference",Focus=false,Infer=false},
        Plan with {Name="plan low bins",Coarse=1}, Plan with {Name="plan high bins",Coarse=2},
        Strong with {Name="ratio low bins",Coarse=1}, Strong with {Name="ratio high bins",Coarse=2},
        Now with {Name="immediate low bins",Coarse=1}, Now with {Name="immediate high bins",Coarse=2},
        Plan with {Name="plan earlier rescues",Early=.06},
        Plan with {Name="plan no preference",Early=0,Access=0,Saving=0},
        Plan with {Name="plan lower saving",Saving=.03},
        Plan with {Name="plan more access",Access=.15},
        Plan with {Name="plan 75% follow-through",Follow=.75},
        Plan with {Name="plan 70% shared",Share=.70},
        Plan with {Name="plan 5% miscounts",Error=.05},
        Strong with {Name="ratio 50% follow-through",Follow=.5},
        Strong with {Name="ratio 75% follow-through",Follow=.75},
        Strong with {Name="ratio independent targets",Arrange=false},
        Strong with {Name="ratio 85% shared",Share=.85},
        Strong with {Name="ratio 70% shared",Share=.70},
        Strong with {Name="ratio 5% miscounts",Error=.05},
        Strong with {Name="ratio 10% miscounts",Error=.10},
        Strong with {Name="ratio ignore totals",Infer=false},
        Now with {Name="immediate no reveal priority",Focus=false},
        Now with {Name="immediate ignore totals",Infer=false}
    };
    static string Home => Path.Combine(Program.Dir, "V3");
    static Layout Source => Layout.Read(Path.Combine(Program.Dir, "balanced.json")) with { Estimates = new int[4] };
    static int[] Parse(string s) => s.Select(c => c - '0').ToArray();
    internal static Match Make(Layout a) => new(Program.RulesFor(a), a);
    static void Preview(Match x, int n)
    {
        Console.WriteLine($"Maximum {x.Y.Best}, opening floor {x.Y.Ceiling[1].Min()}, widest {x.Rules.Widest.Average(m => x.Y.Saved[m]):F2}, ties {x.Y.Ceiling[4].Count(v => v == x.Y.Best)}");
        foreach (var p in Profiles)
        {
            var a = Enumerable.Range(210000, n).Select(i => x.Play(p, i)).ToArray();
            Console.WriteLine($"{p.Name,-30} {a.Average(t => t.Score):F2} {a.Average(t => t.Score) / (double)x.Y.Best:P1} R2 {a.Average(t => t.Early):F2} bank {a.Average(t => t.Banked):F2} duplicate {a.Average(t => t.Duplicates):F2}");
        }
    }
    static Layout Preset => Layout.Read(Path.Combine(Home, "preset.json")) with { Estimates = new int[4] };
    public static void Run(string[] args)
    {
        var a = Source;
        if (args.Length == 0 || args.SequenceEqual(new[] { "preview" })) { Preview(Make(Preset), 1000); return; }
        if (args[0] == "compare") { Compare(args.Skip(1).ToArray()); return; }
        if (args[0] == "neighbours") { NeighbourCheck(); return; }
        if (args[0] == "tune") { Forks(a, tune: true); Robust(true); return; }
        if (args[0] == "robust") { Robust(); return; }
        if (args[0] == "report") { Report(Preset); return; }
        if (args[0] == "verify") { Verify(); return; }
        if (args.Length > 0 && args[0] == "diverse") { Forks(a, true); return; }
        if (args.Length > 0 && args[0] == "forks") { Forks(a); return; }
        if (args.Length > 0 && args[0] == "refine") { Refine(a); return; }
        if (args.Length == 3 && args[0] == "search") { SearchMaps(a, int.Parse(args[1]), int.Parse(args[2])); return; }
        if (args[0] != "preview" || args.Length != 3 && args.Length != 4)
            throw new ArgumentException("Use v3 preview [costs people [carry]], report, verify, search <patterns> <draws>, refine, forks, diverse, robust, tune, neighbours or compare.");
        a = a with { Costs = Parse(args[1]), Survivors = Parse(args[2]) };
        if (args.Length >= 4) a = a with { Carry = int.Parse(args[3]) };
        Preview(Make(a), 1000);
    }
}
