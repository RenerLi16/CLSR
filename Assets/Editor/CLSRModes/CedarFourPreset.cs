using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CLSR.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Imports the archived V2 balance preset (Tools/MapBalance/CedarFour/balanced.json) into the Cedar
/// Valley asset's four-round run, and the scored V3 preset (V3/preset.json) into its observation run, and checks the actual runtime specification against it. The
/// JSON stays the editable source; the asset holds the Unity-serialized copy the player build uses,
/// so a build never reads the repository, the analysis tools or an external path.
/// </summary>
public static class CedarFourPreset
{
    public const string AssetPath = "Assets/Scenario Data/S3_CedarValley.asset";
    public const string ScenePath = "Assets/Scenes/CedarValley.unity";
    public const string PresetPath = "Tools/MapBalance/CedarFour/balanced.json";

    [Serializable]
    private sealed class Preset
    {
        public string name;
        public int[] grants;
        public int carry = -1;
        public int[] estimates;
        public string[] ids;
        public int[] costs;
        public int[] survivors;
    }

    [MenuItem("Tools/CLSR Modes/Import Cedar Four Preset")]
    public static void ImportMenu()
    {
        List<string> errors = Import(PresetPath);
        if (errors.Count == 0) Debug.Log("[Cedar four preset] imported " + PresetPath + " into " + AssetPath + "; parity check passed.");
        else Debug.LogError("[Cedar four preset] import refused:\n" + string.Join("\n", errors));
    }

    [MenuItem("Tools/CLSR Modes/Verify Cedar Four Preset")]
    public static void VerifyMenu()
    {
        List<string> errors = Verify(PresetPath);
        string report = errors.Count == 0 ? "PASS four-round run matches " + PresetPath : string.Join("\n", errors.Select(e => "FAIL " + e));
        string path = Path.GetFullPath("Logs/clsr-cedar-four-preset.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, report + "\n");
        if (errors.Count == 0) Debug.Log("[Cedar four preset] " + report);
        else Debug.LogError("[Cedar four preset]\n" + report);
    }

    // ------------------------------------------------------------------ the scored V3 run
    public const string ObservationPresetPath = "Tools/MapBalance/CedarFour/V3/preset.json";

    [MenuItem("Tools/CLSR Modes/Import Cedar V3 Preset")]
    public static void ImportObservationMenu()
    {
        var errors = new List<string>();
        var asset = AssetDatabase.LoadAssetAtPath<RescueScenarioData>(AssetPath);
        CedarBalance preset = ReadObservation(errors);
        if (asset == null) errors.Add("Missing scenario asset " + AssetPath + ".");
        ScenarioSpec spec = asset != null && preset != null ? preset.Build(ScenarioController.ToSpec(asset), errors) : null;
        if (spec != null) CheckMarkers(spec, errors);
        if (errors.Count == 0)
        {
            Undo.RecordObject(asset, "Import Cedar V3 preset");
            asset.observationRun = preset;
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            errors = VerifyObservation();
        }
        if (errors.Count == 0) Debug.Log("[Cedar V3 preset] imported " + ObservationPresetPath + "; parity check passed.");
        else Debug.LogError("[Cedar V3 preset] import refused:\n" + string.Join("\n", errors));
    }

    [MenuItem("Tools/CLSR Modes/Verify Cedar V3 Preset")]
    public static void VerifyObservationMenu()
    {
        List<string> errors = VerifyObservation();
        if (errors.Count == 0) Debug.Log("[Cedar V3 preset] PASS the scored run in " + AssetPath + " equals " + ObservationPresetPath);
        else Debug.LogError("[Cedar V3 preset]\n" + string.Join("\n", errors.Select(e => "FAIL " + e)));
    }

    /// <summary>The serialized run equals the designer preset, builds, and every site has a telescope marker.</summary>
    public static List<string> VerifyObservation()
    {
        var errors = new List<string>();
        var asset = AssetDatabase.LoadAssetAtPath<RescueScenarioData>(AssetPath);
        CedarBalance preset = ReadObservation(errors);
        if (asset == null || preset == null) { errors.Add("Missing scenario asset or preset."); return errors; }
        if (JsonUtility.ToJson(asset.observationRun) != JsonUtility.ToJson(preset)) errors.Add("The asset's observation run differs from the preset.");
        ScenarioSpec spec = asset.observationRun.Build(ScenarioController.ToSpec(asset), errors);
        if (spec != null) CheckMarkers(spec, errors);
        return errors;
    }

    // ------------------------------------------------------------------ the price candidate
    public const string CandidatePresetPath = "Tools/MapBalance/CedarFour/V4Dev/preset.json";

    /// <summary>
    /// The candidate is never imported: the game derives it from the asset's V3 run and the candidate's public prices.
    /// This checks that the designer's file says the same, so that both price tables stay one.
    /// </summary>
    [MenuItem("Tools/CLSR Modes/Price Candidate/Verify preset")]
    public static void VerifyCandidateMenu()
    {
        var errors = new List<string>();
        var asset = AssetDatabase.LoadAssetAtPath<RescueScenarioData>(AssetPath);
        CedarBalance preset = ReadObservation(errors, CandidatePresetPath);
        if (asset == null || preset == null) errors.Add("Missing scenario asset or candidate preset.");
        else
        {
            if (JsonUtility.ToJson(asset.observationRun.As(CedarBalance.Candidate)) != JsonUtility.ToJson(preset)) errors.Add("The candidate preset differs from V3 in more than its two prices.");
            preset.Build(ScenarioController.ToSpec(asset), errors);
        }
        if (errors.Count == 0) Debug.Log("[price candidate] PASS " + CandidatePresetPath + " equals the V3 run with the candidate prices.");
        else Debug.LogError("[price candidate]\n" + string.Join("\n", errors.Select(e => "FAIL " + e)));
    }

    // ------------------------------------------------------------------ the V5 boards: the release and the final-round candidate
    public const string FinalRoundPresetPath = "Tools/MapBalance/CedarFour/V5Dev/preset.json";

    /// <summary>
    /// Never imported either. Both tables of the designer's file, prices and placements, must equal the board in the game's
    /// rules; it must build on this map; and every site needs a telescope marker with enough figures for its people.
    /// </summary>
    [MenuItem("Tools/CLSR Modes/Final Round Candidate/Verify preset")]
    public static void VerifyFinalRoundMenu() => VerifyV5(CedarBalance.FinalRound, "[final round candidate]");

    /// <summary>The same file against the release board, which has the same two tables under its own name.</summary>
    [MenuItem("Tools/CLSR Modes/Verify Cedar V5 Release Preset")]
    public static void VerifyReleaseMenu() => VerifyV5(CedarBalance.Release, "[Cedar V5 release]");

    private static void VerifyV5(string board, string tag)
    {
        var errors = new List<string>();
        var asset = AssetDatabase.LoadAssetAtPath<RescueScenarioData>(AssetPath);
        CedarBalance preset = ReadObservation(errors, FinalRoundPresetPath);
        if (asset == null || preset == null) errors.Add("Missing scenario asset or final-round preset.");
        else
        {
            if (preset.rulesetId != CedarBalance.FinalRound) errors.Add("The preset file no longer carries the candidate's name.");
            preset.rulesetId = board; // the file keeps the candidate's name; its two tables stand for both boards
            CedarBalance own = asset.observationRun.As(board);
            if (!own.costs.SequenceEqual(preset.costs)) errors.Add("The preset's prices differ from the board in the game's rules.");
            if (!own.survivors.SequenceEqual(preset.survivors)) errors.Add("The preset's placements differ from the board in the game's rules.");
            if (JsonUtility.ToJson(own) != JsonUtility.ToJson(preset)) errors.Add("The preset differs from the board in the game's rules.");
            ScenarioSpec spec = preset.Build(ScenarioController.ToSpec(asset), errors);
            if (spec != null) CheckMarkers(spec, errors);
        }
        if (errors.Count == 0) Debug.Log(tag + " PASS " + FinalRoundPresetPath + " equals " + board + ", the board in the game's rules, and every site has its telescope figures.");
        else Debug.LogError(tag + "\n" + string.Join("\n", errors.Select(e => "FAIL " + e)));
    }

    private static CedarBalance ReadObservation(List<string> errors, string file = ObservationPresetPath)
    {
        string path = Path.GetFullPath(file);
        if (!File.Exists(path)) { errors.Add("Missing preset " + file + "."); return null; }
        try { return JsonUtility.FromJson<CedarBalance>(File.ReadAllText(path)); }
        catch (ArgumentException exception) { errors.Add("Preset is not valid JSON: " + exception.Message); return null; }
    }

    /// <summary>Reads and validates the preset; writes it into the asset only if everything checks out.</summary>
    public static List<string> Import(string presetPath)
    {
        var errors = new List<string>();
        Preset preset = Read(presetPath, errors);
        var asset = AssetDatabase.LoadAssetAtPath<RescueScenarioData>(AssetPath);
        if (asset == null) errors.Add("Missing scenario asset " + AssetPath + ".");
        if (preset == null || asset == null) return errors;

        var authoredSites = asset.nodes.Where(n => n.nodeId != ScenarioSpec.CampId).Select(n => n.nodeId).ToList();
        CheckShape(preset, authoredSites, asset.branches.Count, errors);
        if (errors.Count > 0) return errors;

        var copy = UnityEngine.Object.Instantiate(asset);
        Apply(preset, asset, copy.fourRoundRun);
        // Validate the result through the same code the runtime uses before touching the asset.
        ScenarioSpec spec = ScenarioController.ToFourRoundSpec(copy, errors);
        UnityEngine.Object.DestroyImmediate(copy);
        if (spec == null || errors.Count > 0)
        {
            if (spec == null && errors.Count == 0) errors.Add("The four-round run is disabled.");
            return errors;
        }
        CheckMarkers(spec, errors);
        if (errors.Count > 0) return errors;

        Undo.RecordObject(asset, "Import Cedar four preset");
        Apply(preset, asset, asset.fourRoundRun);
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();
        errors.AddRange(Verify(presetPath));
        return errors;
    }

    /// <summary>Parity: the runtime standard-run specification equals the preset, site by site.</summary>
    public static List<string> Verify(string presetPath)
    {
        var errors = new List<string>();
        Preset preset = Read(presetPath, errors);
        var asset = AssetDatabase.LoadAssetAtPath<RescueScenarioData>(AssetPath);
        if (asset == null) errors.Add("Missing scenario asset " + AssetPath + ".");
        if (preset == null || asset == null) return errors;
        ScenarioSpec spec = ScenarioController.ToFourRoundSpec(asset, errors);
        if (spec == null)
        {
            if (errors.Count == 0) errors.Add("The four-round run is disabled.");
            return errors;
        }
        if (!spec.RoundGrants.SequenceEqual(preset.grants)) errors.Add("Grants differ: " + string.Join(",", spec.RoundGrants));
        if (spec.CarryLimit != preset.carry) errors.Add("Carry limit differs: " + spec.CarryLimit);
        if (spec.TotalDays != StudyProtocol.ScoredRounds) errors.Add("Scored rounds differ: " + spec.TotalDays);
        if (!spec.TelescopeVerification) errors.Add("Telescope verification is off.");
        for (int i = 0; i < preset.ids.Length; i++)
        {
            NodeSpec node = spec.Get(preset.ids[i]);
            if (node == null) { errors.Add("Missing site " + preset.ids[i]); continue; }
            if (node.Difficulty != preset.costs[i]) errors.Add(node.Id + " cost " + node.Difficulty + " ≠ " + preset.costs[i]);
            if (node.Survivors != preset.survivors[i]) errors.Add(node.Id + " people " + node.Survivors + " ≠ " + preset.survivors[i]);
            if (node.CacheReward != 0) errors.Add(node.Id + " has a reward");
        }
        if (spec.Nodes.Count != preset.ids.Length + 1) errors.Add("Site count differs: " + (spec.Nodes.Count - 1));
        for (int b = 0; b < spec.Branches.Count && b < preset.estimates.Length; b++)
            if (spec.Branches[b].ReportedSurvivors != preset.estimates[b])
                errors.Add(spec.Branches[b].Name + " estimate " + spec.Branches[b].ReportedSurvivors + " ≠ " + preset.estimates[b]);
        if (spec.Get(ScenarioSpec.CampId).Difficulty != 0 || spec.Get(ScenarioSpec.CampId).Survivors != 0) errors.Add("Camp is not free and empty");
        // The other modes keep the authored base map.
        ScenarioSpec authored = ScenarioController.ToSpec(asset);
        if (authored.Get("N3").CacheReward != 5) errors.Add("The authored base map lost its N3 cache (used by other modes).");
        CheckMarkers(spec, errors);
        return errors;
    }

    private static Preset Read(string presetPath, List<string> errors)
    {
        string path = Path.GetFullPath(presetPath);
        if (!File.Exists(path)) { errors.Add("Missing preset " + presetPath + "."); return null; }
        try { return JsonUtility.FromJson<Preset>(File.ReadAllText(path)); }
        catch (ArgumentException exception) { errors.Add("Preset is not valid JSON: " + exception.Message); return null; }
    }

    private static void CheckShape(Preset preset, List<string> authoredSites, int branchCount, List<string> errors)
    {
        int n = preset.ids?.Length ?? 0;
        if (n == 0) { errors.Add("Preset lists no site IDs."); return; }
        if (preset.costs == null || preset.costs.Length != n) errors.Add("Preset costs length differs from its IDs.");
        if (preset.survivors == null || preset.survivors.Length != n) errors.Add("Preset survivors length differs from its IDs.");
        if (preset.grants == null || preset.grants.Length != StudyProtocol.ScoredRounds)
            errors.Add("Preset needs " + StudyProtocol.ScoredRounds + " grants.");
        if (preset.estimates == null || preset.estimates.Length != branchCount)
            errors.Add("Preset needs one estimate per branch (" + branchCount + "), in the asset's branch order.");
        if (preset.carry < 0) errors.Add("Preset carry limit is missing or negative.");
        foreach (string id in preset.ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add("Duplicate site ID " + id + " in the preset.");
        foreach (string id in preset.ids.Where(id => !authoredSites.Contains(id)))
            errors.Add("Unknown site ID " + id + " in the preset.");
        foreach (string id in authoredSites.Where(id => !preset.ids.Contains(id)))
            errors.Add("Preset is missing site " + id + ".");
    }

    private static void Apply(Preset preset, RescueScenarioData asset, FourRoundRun run)
    {
        run.enabled = true;
        if (string.IsNullOrWhiteSpace(run.rulesetId)) run.rulesetId = StudyProtocol.EstimateRuleset;
        run.presetName = preset.name;
        run.roundGrants = preset.grants.ToList();
        run.carryLimit = preset.carry;
        run.telescopeVerification = true;
        run.branchEstimates = asset.branches.Select((branch, i) => new BranchEstimateRevision
            { rootNodeId = branch.rootNodeId, reportedSurvivors = preset.estimates[i] }).ToList();
        // Asset order, so the serialized file is the same whatever order the preset lists.
        run.sites = asset.nodes.Where(node => node.nodeId != ScenarioSpec.CampId).Select(node =>
        {
            int i = Array.IndexOf(preset.ids, node.nodeId);
            return new SiteBalance { nodeId = node.nodeId, cost = preset.costs[i], survivors = preset.survivors[i] };
        }).ToList();
    }

    /// <summary>Every site of the run has a telescope framing in the Cedar Valley scene, with a figure for each person.</summary>
    private static void CheckMarkers(ScenarioSpec spec, List<string> errors)
    {
        var markers = SceneTelescopeSites();
        if (markers == null) { errors.Add("Could not open " + ScenePath + " to check telescope markers."); return; }
        foreach (NodeSpec node in spec.Nodes)
        {
            if (node.Id == ScenarioSpec.CampId) continue;
            if (!markers.TryGetValue(node.Id, out int figures)) errors.Add("Missing telescope marker for site " + node.Id + ".");
            else if (figures < node.Survivors) errors.Add("The telescope marker of " + node.Id + " has " + figures + " figures for " + node.Survivors + " people.");
        }
    }

    private static Dictionary<string, int> SceneTelescopeSites()
    {
        var open = EditorSceneManager.GetSceneByPath(ScenePath);
        bool opened = false;
        try
        {
            if (!open.IsValid() || !open.isLoaded)
            {
                if (EditorApplication.isPlaying) return null;
                open = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                opened = true;
            }
            var sites = new Dictionary<string, int>();
            foreach (GameObject root in open.GetRootGameObjects())
                foreach (TelescopeSite site in root.GetComponentsInChildren<TelescopeSite>(true))
                    if (!string.IsNullOrEmpty(site.nodeId)) sites[site.nodeId] = site.Capacity;
            return sites;
        }
        finally
        {
            if (opened) EditorSceneManager.CloseScene(open, true);
        }
    }
}
