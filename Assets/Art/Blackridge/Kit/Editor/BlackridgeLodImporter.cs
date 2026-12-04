using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Cedar's orthographic overview spans 252 m vertically. Small plants need
// a much lower cull threshold than Unity's default model LOD settings.
internal sealed class BlackridgeLodImporter : AssetPostprocessor
{
    public override uint GetVersion() => 1;

    private void OnPostprocessModel(GameObject root)
    {
        if (!assetPath.StartsWith("Assets/Art/Blackridge/Kit/", StringComparison.Ordinal)
            || !assetPath.EndsWith(".dae", StringComparison.OrdinalIgnoreCase))
            return;

        var tiers = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            for (Transform node = renderer.transform; node != null; node = node.parent)
            {
                int level = DetailLevel(node.name);
                if (level < 0)
                    continue;

                tiers[level].Add(renderer);
                break;
            }
        }

        if (tiers[0].Count == 0 || tiers[1].Count == 0 || tiers[2].Count == 0)
            return;

        var groups = root.GetComponentsInChildren<LODGroup>(true);
        // The DAE hierarchy contains a single model with three sibling tiers.
        // Some importer versions wrap the authored parent in a model root.
        var group = groups.Length == 0 ? root.AddComponent<LODGroup>() : groups[0];
        group.SetLODs(new[]
        {
            new LOD(0.16f, tiers[0].ToArray()),
            new LOD(0.045f, tiers[1].ToArray()),
            new LOD(0.0005f, tiers[2].ToArray())
        });
        group.RecalculateBounds();
    }

    private static int DetailLevel(string nodeName)
    {
        if (nodeName.EndsWith("_LOD0", StringComparison.Ordinal)) return 0;
        if (nodeName.EndsWith("_LOD1", StringComparison.Ordinal)) return 1;
        if (nodeName.EndsWith("_LOD2", StringComparison.Ordinal)) return 2;
        return -1;
    }
}
