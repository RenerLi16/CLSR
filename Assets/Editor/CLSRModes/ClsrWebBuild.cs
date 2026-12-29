using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using CLSR.Online;
using CLSR.Simulation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Web builds of the real game (every enabled scene, from the start menu). There are two kinds, each with its own check
/// and its own single address:
/// - One device: the public address of the hosted support service, from the environment variable CLSR_WEB_SUPPORT_ORIGIN
///   or the Git-ignored file UserSettings/CLSR.Web.SupportOrigin. The ordinary Build window makes this kind too, so a
///   release without a usable address never gets out by accident. See backend/stage5/deploy/README.md.
/// - Online rooms, only from the menu or command line below: the public address of the room service, from CLSR_ROOM_ORIGIN
///   or UserSettings/CLSR.Rooms.Origin. It holds no support address, because the room service talks to that service itself.
///   See backend/rooms/docs/OPERATIONS.md.
/// Both kinds play the release board, cedar_four_round_v5. The build's summary names the board.
/// An address exists in the project only while a build runs. No key or credential is ever read into a build.
/// </summary>
public sealed class ClsrWebBuild : BuildPlayerProcessor, IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    private const string Menu = "Tools/CLSR Modes/Web Build/";
    private const string Variable = "CLSR_WEB_SUPPORT_ORIGIN", LocalSetting = "UserSettings/CLSR.Web.SupportOrigin";
    private const string RoomVariable = "CLSR_ROOM_ORIGIN", RoomLocalSetting = "UserSettings/CLSR.Rooms.Origin";
    private const string Folder = "Assets/Resources/CLSRWeb";
    private const string FixtureDefine = "CLSR_WEB_FIXTURE";
    private static readonly string[] BoardDefines = { DevelopmentBoard.PriceDefine, DevelopmentBoard.FinalRoundDefine };
    private const string FirstScene = "Assets/Scenes/StartMenu.unity";
    private const string OutputRoot = "Builds/Cedar13WebGL", RoomOutputRoot = "Builds/Cedar15WebGL";
    private const string DefaultFixture = "http://127.0.0.1:8790", DefaultRoomFixture = "http://127.0.0.1:8791";

    /// <summary>One temporary file, and what to put back afterwards: outside Assets, so it survives a crash and is never built.</summary>
    private sealed class Slot
    {
        public readonly string Name, Generated, Kept, KeptNothing;

        public Slot(string name, string kept)
        {
            Name = name;
            Generated = Folder + "/" + name + ".json";
            Kept = "Library/" + kept + ".before";
            KeptNothing = "Library/" + kept + ".none";
        }
    }

    private static readonly Slot SupportFile = new Slot("support-origin", "CLSR.WebOrigin"), RoomFile = new Slot("room-origin", "CLSR.WebRooms");
    private static readonly Slot[] Slots = { SupportFile, RoomFile };

    private static string fixtureOrigin;     // set only while a local build runs
    private static bool online;              // set only while a build for online rooms runs
    private static BuildPlayerOptions options; // the build that is about to start
    private static string summary;

    [Serializable]
    private sealed class Settings
    {
        public string origin, build;
        public bool fixture;
    }

    /// <summary>What RoomSettings reads. These four public values are all that an online build is told.</summary>
    [Serializable]
    private sealed class RoomSettingsFile
    {
        public string origin, build, protocol;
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
        CheckNoSecrets();
        if (online) PrepareOnline(report, build, development);
        else PrepareOneDevice(report, build, development);
    }

    /// <summary>One device: a release needs the public address of the support service.</summary>
    private static void PrepareOneDevice(BuildReport report, string build, bool development)
    {
        CheckNoStray(RoomFile, "a one-device build");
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
            CheckNoFixtureDefine();
            string value = Configured(Variable, LocalSetting, out source);
            origin = value.Length == 0 ? null : HostedOrigin.Release(value, out problem);
            if (value.Length == 0 && wholeGame && !development) problem = "no address is set";
        }
        if (problem != null)
            throw new BuildFailedException("Web build stopped: the support address from " + source + " cannot be used: " + problem +
                ". Set " + Variable + " or " + LocalSetting + " to the public https:// address of the game server.");
        Write(SupportFile, JsonUtility.ToJson(new Settings { origin = origin ?? "", build = build, fixture = fixtureOrigin != null }));
        summary = "Target: WebGL" + (development ? " (development)" : "") + "\nBuild: " + build + "\nKind: " +
            (fixtureOrigin != null ? "NONPRODUCTION fixture, never OpenAI" : origin == null ? "no support address, AI rounds show Support unavailable" : "release") +
            "\nSupport origin: " + (origin ?? "none") + " (" + source + ")\nOutput: " + report.summary.outputPath;
    }

    /// <summary>
    /// Online rooms: always a usable address of the room service, also in a development build, and never the address of the
    /// support service. Only a local build, which says TEST BUILD on screen, may name this computer.
    /// </summary>
    private static void PrepareOnline(BuildReport report, string build, bool development)
    {
        CheckNoStray(SupportFile, "a build for online rooms");
        string origin, source, problem;
        if (fixtureOrigin != null)
        {
            source = "fixture";
            origin = HostedOrigin.Loopback(fixtureOrigin, out problem);
        }
        else
        {
            CheckNoFixtureDefine();
            origin = RoomOrigin(out source, out problem);
        }
        if (origin == null)
            throw new BuildFailedException("Online web build stopped: the room server address from " + source + " cannot be used: " + problem + "." +
                (fixtureOrigin != null ? "" : " Set " + RoomVariable + " or " + RoomLocalSetting + " to the public https:// address of the room server."));
        Write(RoomFile, JsonUtility.ToJson(new RoomSettingsFile { origin = origin, build = build, protocol = RoomProtocol.Version, fixture = fixtureOrigin != null }));
        summary = "Target: WebGL, online rooms" + (development ? " (development)" : "") + "\nBuild: " + build + "\nKind: " +
            (fixtureOrigin != null ? "NONPRODUCTION, a room server on this computer" : "release") + "\nRoom server: " + origin + " (" + source + ")\nProtocol: " + RoomProtocol.Version +
            "\nSupport origin: none, the room server talks to it\nOutput: " + report.summary.outputPath;
    }

    /// <summary>The release address of the room service, or null and the reason it is refused.</summary>
    private static string RoomOrigin(out string source, out string problem)
    {
        string origin = HostedOrigin.Release(Configured(RoomVariable, RoomLocalSetting, out source), out problem);
        if (origin == null || origin != HostedOrigin.Release(Configured(Variable, LocalSetting, out _), out _)) return origin;
        problem = "it is the address of the AI support service, and the room server has its own";
        return null;
    }

    private static void CheckNoFixtureDefine()
    {
        foreach (string define in BoardDefines.Prepend(FixtureDefine))
            if (options.extraScriptingDefines != null && options.extraScriptingDefines.Contains(define) || DefinedInProject(define))
                throw new BuildFailedException(define + " belongs only to the fixture build. Remove it from the scripting defines.");
    }

    /// <summary>The other kind's address must not come along, wherever a file with it was left.</summary>
    private static void CheckNoStray(Slot other, string kind)
    {
        string stray = Directory.EnumerateFiles("Assets", other.Name + ".*", SearchOption.AllDirectories).Select(path => path.Replace('\\', '/'))
            .FirstOrDefault(path => !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) && path.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0);
        if (stray != null) throw new BuildFailedException("Web build stopped: " + stray + " does not belong in " + kind + ". Remove it and build again.");
    }

    // ------------------------------------------------------------------ no secrets
    private static readonly string[] SecretVariables =
    {
        "OPENAI_API_KEY", "AWS_ACCESS_KEY_ID", "AWS_SECRET_ACCESS_KEY", "AWS_SESSION_TOKEN", "CLSR_ROOM_AI_CREDENTIAL", "CLSR_ROOM_DATA_KEY", "CLSR_ROOM_OPERATOR_TOKEN",
    };
    private static readonly string[] TextFiles = { ".cs", ".json", ".txt", ".jslib", ".jspre", ".js", ".html", ".css", ".xml", ".csv", ".yml", ".yaml", ".asset", ".md", ".env", ".pem", ".key" };
    private static readonly Regex SecretText = new Regex(@"(?<![A-Za-z0-9])sk-[A-Za-z0-9_\-]{20,}|(?<![A-Za-z0-9])(AKIA|ASIA)[0-9A-Z]{16}(?![A-Za-z0-9])|-----BEGIN [A-Z ]*PRIVATE KEY");

    /// <summary>
    /// Stops when a text file of the project looks like it holds a key, or holds a secret that is set on this computer. It
    /// is a last net for accidents, not a proof. The message names the file and never what was found.
    /// </summary>
    private static void CheckNoSecrets()
    {
        string[] values = SecretVariables.SelectMany(name => (Environment.GetEnvironmentVariable(name) ?? "").Split(',')).Select(value => value.Trim()).Where(value => value.Length >= 12).ToArray();
        foreach (string file in Directory.EnumerateFiles("Assets", "*", SearchOption.AllDirectories))
        {
            if (!TextFiles.Contains(Path.GetExtension(file).ToLowerInvariant()) || new FileInfo(file).Length > 2 * 1024 * 1024) continue;
            string text = File.ReadAllText(file);
            if (SecretText.IsMatch(text) || values.Any(value => text.IndexOf(value, StringComparison.Ordinal) >= 0))
                throw new BuildFailedException("Web build stopped: " + file.Replace('\\', '/') + " seems to hold a key or credential. Remove it. If it was real, replace the key as well.");
        }
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.WebGL) return;
        Restore();
        if (summary != null) Debug.Log("[web build]\n" + summary);
    }

    private static string Configured(string variable, string localSetting, out string source)
    {
        string value = Environment.GetEnvironmentVariable(variable);
        source = variable;
        if (!string.IsNullOrEmpty(value)) return value;
        source = localSetting;
        return File.Exists(localSetting) ? File.ReadAllText(localSetting).Trim() : "";
    }

    private static bool DefinedInProject(string define) =>
        PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.WebGL).Split(';').Contains(define);

    // ------------------------------------------------------------------ the temporary file
    private static void Write(Slot slot, string json)
    {
        if (File.Exists(slot.Generated)) File.Copy(slot.Generated, slot.Kept, true);
        else File.WriteAllText(slot.KeptNothing, "");
        Directory.CreateDirectory(Folder);
        File.WriteAllText(slot.Generated, json);
        AssetDatabase.ImportAsset(slot.Generated, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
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
        if (Slots.Any(slot => File.Exists(slot.Kept) || File.Exists(slot.KeptNothing))) EditorApplication.update += AfterBuild;
    }

    /// <summary>Puts back exactly what was there before the build. Harmless when nothing is pending.</summary>
    private static void Restore()
    {
        foreach (Slot slot in Slots) Restore(slot);
    }

    private static void Restore(Slot slot)
    {
        if (File.Exists(slot.Kept))
        {
            Directory.CreateDirectory(Folder);
            File.Copy(slot.Kept, slot.Generated, true);
            File.Delete(slot.Kept);
            AssetDatabase.ImportAsset(slot.Generated, ImportAssetOptions.ForceUpdate);
        }
        else if (File.Exists(slot.KeptNothing))
        {
            AssetDatabase.DeleteAsset(slot.Generated);
            if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any()) AssetDatabase.DeleteAsset(Folder);
            File.Delete(slot.KeptNothing);
        }
    }

    // ------------------------------------------------------------------ builds
    [MenuItem(Menu + "Build for itch.io (hosted AI)")]
    private static void ReleaseMenu() => Try(() => Build(null));

    [MenuItem(Menu + "Build local fixture (nonproduction)")]
    private static void FixtureMenu() => Try(() => Build(DefaultFixture));

    [MenuItem(Menu + "Price candidate: build local fixture (nonproduction)")]
    private static void CandidateFixtureMenu() => Try(() => Build(DefaultFixture, false, CedarBalance.Candidate));

    [MenuItem(Menu + "Check the support address")]
    private static void CheckMenu()
    {
        string origin = HostedOrigin.Release(Configured(Variable, LocalSetting, out string source), out string problem);
        Tell(origin, source, problem);
    }

    [MenuItem(Menu + "Online rooms: build for itch.io")]
    private static void OnlineReleaseMenu() => Try(() => Build(null, true));

    [MenuItem(Menu + "Online rooms: build for this computer (nonproduction)")]
    private static void OnlineFixtureMenu() => Try(() => Build(DefaultRoomFixture, true));

    [MenuItem(Menu + "Price candidate: build online rooms for this computer (nonproduction)")]
    private static void CandidateOnlineMenu() => Try(() => Build(DefaultRoomFixture, true, CedarBalance.Candidate));

    [MenuItem(Menu + "Final round candidate: build local fixture (nonproduction)")]
    private static void FinalRoundFixtureMenu() => Try(() => Build(DefaultFixture, false, CedarBalance.FinalRound));

    [MenuItem(Menu + "Final round candidate: build online rooms for this computer (nonproduction)")]
    private static void FinalRoundOnlineMenu() => Try(() => Build(DefaultRoomFixture, true, CedarBalance.FinalRound));

    [MenuItem(Menu + "Online rooms: check the room server address")]
    private static void OnlineCheckMenu()
    {
        string origin = RoomOrigin(out string source, out string problem);
        Tell(origin, source, problem);
    }

    private static void Tell(string origin, string source, string problem)
    {
        if (origin != null) Debug.Log("[web build] " + source + " is usable: " + origin);
        else Debug.LogWarning("[web build] " + source + " cannot be used for a release: " + problem + ".");
    }

    /// <summary>
    /// Unity -batchmode -quit -projectPath . -buildTarget WebGL -executeMethod ClsrWebBuild.BuildFromCommandLine
    /// Add -clsrFixture http://127.0.0.1:PORT for a nonproduction build, and to that
    /// -clsrCandidate for the price candidate or -clsrFinalRound for the final-round candidate, never both.
    /// </summary>
    public static void BuildFromCommandLine() => FromCommandLine(false);

    /// <summary>
    /// The same for online rooms: -executeMethod ClsrWebBuild.BuildOnlineFromCommandLine, with CLSR_ROOM_ORIGIN set.
    /// Add -clsrFixture http://127.0.0.1:8791 for a nonproduction build with a room server on this computer.
    /// </summary>
    public static void BuildOnlineFromCommandLine() => FromCommandLine(true);

    private static void FromCommandLine(bool rooms)
    {
        string[] args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "-clsrFixture");
        bool price = args.Contains("-clsrCandidate"), finalRound = args.Contains("-clsrFinalRound");
        try
        {
            if (price && finalRound) throw new BuildFailedException("A build plays one board. Name -clsrCandidate or -clsrFinalRound, not both.");
            Build(at < 0 ? null : at + 1 < args.Length ? args[at + 1] : "", rooms, price ? CedarBalance.Candidate : finalRound ? CedarBalance.FinalRound : CedarBalance.Release);
        }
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
    /// <param name="board">The release board, or a development board, which only a local fixture may play.</param>
    public static string Build(string fixture, bool rooms = false, string board = CedarBalance.Release)
    {
        string boardDefine = DevelopmentBoard.DefineFor(board);
        if (boardDefine == null && board != CedarBalance.Release) throw new BuildFailedException("Unknown board " + board + ".");
        if (boardDefine != null && fixture == null) throw new BuildFailedException("A development board is only built as a local fixture.");
        foreach (string define in BoardDefines)
            if (DefinedInProject(define)) throw new BuildFailedException(define + " is set for the whole project. Remove it: the build names its own board.");
        string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
        if (scenes.Length == 0 || scenes[0] != FirstScene) throw new BuildFailedException("The first enabled scene must be " + FirstScene + ".");
        string id = (rooms ? "clsr-online-" : "clsr-") + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + (fixture != null ? "-FIXTURE" : "") + (board == CedarBalance.Candidate ? "-CANDIDATE" : board == CedarBalance.FinalRound ? "-FINALROUND" : "");
        string root = rooms ? RoomOutputRoot : OutputRoot, output = root + "/" + id;
        if (Directory.Exists(output) || File.Exists(output + ".zip")) throw new BuildFailedException(output + " already exists.");
        Directory.CreateDirectory(root);
        fixtureOrigin = fixture;
        online = rooms;
        try
        {
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = output, target = BuildTarget.WebGL, targetGroup = BuildTargetGroup.WebGL, options = BuildOptions.None,
                extraScriptingDefines = fixture == null ? null : boardDefine != null ? new[] { FixtureDefine, boardDefine } : new[] { FixtureDefine },
            });
            if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("The web build did not succeed: " + report.summary.result + ".");
        }
        finally
        {
            fixtureOrigin = null;
            online = false;
            Restore();
        }
        string zip = output + ".zip";
        int files = Package(output, zip);
        string text = summary + "\nBoard: " + board + "\nZIP: " + zip + " (" + files + " files)\n";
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
