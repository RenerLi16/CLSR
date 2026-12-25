using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using CLSR.Simulation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Web builds of the real game (every enabled scene, from the start menu) with the public address of the hosted
/// support service. The address comes from the environment variable CLSR_WEB_SUPPORT_ORIGIN, or from the
/// Git-ignored file UserSettings/CLSR.Web.SupportOrigin when the variable is not set. The hooks below also run for
/// the ordinary Build window, so a release without a usable address never gets out by accident.
/// The address exists in the project only while a build runs. See backend/stage5/deploy/README.md.
/// </summary>
public sealed class ClsrWebBuild : BuildPlayerProcessor, IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    private const string Menu = "Tools/CLSR Modes/Web Build/";
    private const string Variable = "CLSR_WEB_SUPPORT_ORIGIN", LocalSetting = "UserSettings/CLSR.Web.SupportOrigin";
    private const string Folder = "Assets/Resources/CLSRWeb", Generated = Folder + "/support-origin.json";
    /// <summary>What to put back afterwards: outside Assets, so it survives a crash and is never built.</summary>
    private const string Kept = "Library/CLSR.WebOrigin.before", KeptNothing = "Library/CLSR.WebOrigin.none";
    private const string FixtureDefine = "CLSR_WEB_FIXTURE";
    private const string FirstScene = "Assets/Scenes/StartMenu.unity";
    private const string OutputRoot = "Builds/Cedar13WebGL";
    private const string DefaultFixture = "http://127.0.0.1:8790";

    private static string fixtureOrigin;     // set only while BuildFixture runs
    private static BuildPlayerOptions options; // the build that is about to start
    private static string summary;

    [Serializable]
    private sealed class Settings
    {
        public string origin, build;
        public bool fixture;
    }

    // ------------------------------------------------------------------ hooks for every build
    public override int callbackOrder => 0;

    public override void PrepareForBuild(BuildPlayerContext context) => options = context.BuildPlayerOptions;

    public void OnPreprocessBuild(BuildReport report)
    {
        Restore(); // left over from a build that never came back
        summary = null;
        if (report.summary.platform != BuildTarget.WebGL) return;
        string build = Path.GetFileName(report.summary.outputPath.TrimEnd('/', '\\'));
        bool development = (report.summary.options & BuildOptions.Development) != 0;
        // The Cedar-only performance builder has no start menu and is never released.
        bool wholeGame = options.scenes == null || options.scenes.Contains(FirstScene);
        string origin, source, problem = null;
        if (fixtureOrigin != null)
        {
            source = "fixture";
            origin = HostedOrigin.Loopback(fixtureOrigin, out problem);
        }
        else
        {
            if (options.extraScriptingDefines != null && options.extraScriptingDefines.Contains(FixtureDefine) || DefinedInProject(FixtureDefine))
                throw new BuildFailedException(FixtureDefine + " belongs only to the fixture build. Remove it from the scripting defines.");
            string value = Configured(out source);
            origin = value.Length == 0 ? null : HostedOrigin.Release(value, out problem);
            if (value.Length == 0 && wholeGame && !development) problem = "no address is set";
        }
        if (problem != null)
            throw new BuildFailedException("Web build stopped: the support address from " + source + " cannot be used: " + problem +
                ". Set " + Variable + " or " + LocalSetting + " to the public https:// address of the game server.");
        Write(new Settings { origin = origin ?? "", build = build, fixture = fixtureOrigin != null });
        summary = "Target: WebGL" + (development ? " (development)" : "") + "\nBuild: " + build + "\nKind: " +
            (fixtureOrigin != null ? "NONPRODUCTION fixture, never OpenAI" : origin == null ? "no support address, AI rounds show Support unavailable" : "release") +
            "\nSupport origin: " + (origin ?? "none") + " (" + source + ")\nOutput: " + report.summary.outputPath;
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.WebGL) return;
        Restore();
        if (summary != null) Debug.Log("[web build]\n" + summary);
    }

    private static string Configured(out string source)
    {
        string value = Environment.GetEnvironmentVariable(Variable);
        source = Variable;
        if (!string.IsNullOrEmpty(value)) return value;
        source = LocalSetting;
        return File.Exists(LocalSetting) ? File.ReadAllText(LocalSetting).Trim() : "";
    }

    private static bool DefinedInProject(string define) =>
        PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.WebGL).Split(';').Contains(define);

    // ------------------------------------------------------------------ the temporary file
    private static void Write(Settings settings)
    {
        if (File.Exists(Generated)) File.Copy(Generated, Kept, true);
        else File.WriteAllText(KeptNothing, "");
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Generated, JsonUtility.ToJson(settings));
        AssetDatabase.ImportAsset(Generated, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        EditorApplication.update -= AfterBuild;
        EditorApplication.update += AfterBuild; // a failed build has no postprocess step
    }

    private static void AfterBuild()
    {
        if (BuildPipeline.isBuildingPlayer) return;
        EditorApplication.update -= AfterBuild;
        Restore();
    }

    [InitializeOnLoadMethod]
    private static void AfterReload()
    {
        if (File.Exists(Kept) || File.Exists(KeptNothing)) EditorApplication.update += AfterBuild;
    }

    /// <summary>Puts back exactly what was there before the build. Harmless when nothing is pending.</summary>
    private static void Restore()
    {
        if (File.Exists(Kept))
        {
            Directory.CreateDirectory(Folder);
            File.Copy(Kept, Generated, true);
            File.Delete(Kept);
            AssetDatabase.ImportAsset(Generated, ImportAssetOptions.ForceUpdate);
        }
        else if (File.Exists(KeptNothing))
        {
            AssetDatabase.DeleteAsset(Generated);
            if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any()) AssetDatabase.DeleteAsset(Folder);
            File.Delete(KeptNothing);
        }
    }

    // ------------------------------------------------------------------ builds
    [MenuItem(Menu + "Build for itch.io (hosted AI)")]
    private static void ReleaseMenu() => Try(() => Build(null));

    [MenuItem(Menu + "Build local fixture (nonproduction)")]
    private static void FixtureMenu() => Try(() => Build(DefaultFixture));

    [MenuItem(Menu + "Check the support address")]
    private static void CheckMenu()
    {
        string origin = HostedOrigin.Release(Configured(out string source), out string problem);
        if (origin != null) Debug.Log("[web build] " + source + " is usable: " + origin);
        else Debug.LogWarning("[web build] " + source + " cannot be used for a release: " + problem + ".");
    }

    /// <summary>
    /// Unity -batchmode -quit -projectPath . -buildTarget WebGL -executeMethod ClsrWebBuild.BuildFromCommandLine
    /// Add -clsrFixture http://127.0.0.1:PORT for a nonproduction build.
    /// </summary>
    public static void BuildFromCommandLine()
    {
        string[] args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "-clsrFixture");
        try { Build(at < 0 ? null : at + 1 < args.Length ? args[at + 1] : ""); }
        catch (Exception problem)
        {
            Debug.LogError("[web build] " + problem.Message);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void Try(Action build)
    {
        try { build(); }
        catch (Exception problem) when (problem is BuildFailedException || problem is IOException) { Debug.LogError("[web build] " + problem.Message); }
    }

    /// <summary>A new folder every time, then a ZIP of its contents beside it. Returns the ZIP's path.</summary>
    public static string Build(string fixture)
    {
        string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
        if (scenes.Length == 0 || scenes[0] != FirstScene) throw new BuildFailedException("The first enabled scene must be " + FirstScene + ".");
        string id = "clsr-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + (fixture != null ? "-FIXTURE" : "");
        string output = OutputRoot + "/" + id;
        if (Directory.Exists(output) || File.Exists(output + ".zip")) throw new BuildFailedException(output + " already exists.");
        Directory.CreateDirectory(OutputRoot);
        fixtureOrigin = fixture;
        try
        {
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = output, target = BuildTarget.WebGL, targetGroup = BuildTargetGroup.WebGL, options = BuildOptions.None,
                extraScriptingDefines = fixture != null ? new[] { FixtureDefine } : null,
            });
            if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("The web build did not succeed: " + report.summary.result + ".");
        }
        finally
        {
            fixtureOrigin = null;
            Restore();
        }
        string zip = output + ".zip";
        int files = Package(output, zip);
        string text = summary + "\nZIP: " + zip + " (" + files + " files)\n";
        File.WriteAllText(output + ".summary.txt", text);
        Debug.Log("[web build] finished\n" + text);
        return zip;
    }

    /// <summary>Only what the page loads: index.html, Build, TemplateData and StreamingAssets, with index.html at the root.</summary>
    private static int Package(string folder, string zip)
    {
        string root = Path.GetFullPath(folder);
        int count = 0;
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal))
            {
                string name = file.Substring(root.Length + 1).Replace('\\', '/');
                bool served = name == "index.html" || name.StartsWith("Build/") || name.StartsWith("TemplateData/") || name.StartsWith("StreamingAssets/");
                if (!served || name.Split('/').Any(part => part.StartsWith(".")) || name.EndsWith(".symbols.json") || name.EndsWith(".symbols.json.gz")) continue;
                archive.CreateEntryFromFile(file, name, System.IO.Compression.CompressionLevel.NoCompression);
                count++;
            }
        return count;
    }
}
