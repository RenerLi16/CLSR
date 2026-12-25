#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.IO;
using UnityEngine;

/// <summary>
/// Where the Play Mode checks write their reports and captures: Logs/CedarRefinement/08/TAG/NAME. The tag
/// is "checks" unless an Editor session sets another one, so a later run never replaces a before/after set.
/// </summary>
internal static class CheckOutput
{
    public const string TagKey = "CLSR.CheckTag";

    public static string Folder(string name)
    {
        string tag = "checks";
#if UNITY_EDITOR
        tag = UnityEditor.SessionState.GetString(TagKey, tag);
#endif
        string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "CedarRefinement", "08", tag, name));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
#endif
