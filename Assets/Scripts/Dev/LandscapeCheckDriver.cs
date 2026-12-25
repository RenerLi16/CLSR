#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Start screen and landscape acceptance: lettering and button bounds, hover, pressed and keyboard
/// focus states, rapid activation, setup and return, a second session, and the practice-to-Cedar
/// hand-over (light, camera, round, score). Input is scripted through the screens' own OnGUI.
/// Started by Tools > CLSR Modes > Run Menu And Landscape Check. Output: Logs/CedarRefinement/08/TAG/landscape.
/// </summary>
public sealed class LandscapeCheckDriver : MonoBehaviour
{
    private static readonly Vector2Int[] Sizes = { new(1920, 1080), new(1280, 720), new(960, 600), new(2560, 1080) };
    private readonly StringBuilder report = new StringBuilder();
    private readonly List<string> loads = new List<string>();
    private int failures;
    private string root, folder;

    private static ReviewStudyFlow Flow => ReviewStudyFlow.ActiveFlow;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (!UnityEditor.SessionState.GetBool("CLSR.Landscape", false)) return;
        UnityEditor.SessionState.SetBool("CLSR.Landscape", false);
        var go = new GameObject("Landscape Check Driver");
        DontDestroyOnLoad(go);
        go.AddComponent<LandscapeCheckDriver>();
    }

    private void Start()
    {
        Application.runInBackground = true;
        root = CheckOutput.Folder("landscape");
        SceneManager.sceneLoaded += Loaded;
        StartCoroutine(Run());
    }

    private void OnDestroy() => SceneManager.sceneLoaded -= Loaded;
    private void Loaded(Scene scene, LoadSceneMode mode) => loads.Add(scene.name);

    private void Check(bool ok, string what)
    {
        if (!ok) failures++;
        report.AppendLine((ok ? "PASS " : "FAIL ") + what);
    }

    private static IEnumerator Until(Func<bool> condition, float seconds = 40f)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (!condition() && Time.realtimeSinceStartup < end) yield return null;
    }

    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    private IEnumerator Shot(string name)
    {
        yield return Frames(3);
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
        yield return Frames(2);
    }

    private static StartMenuController Menu => FindAnyObjectByType<StartMenuController>();
    private static IEnumerator MenuReady() =>
        Until(() => SceneManager.GetActiveScene().name == GameModes.MenuScene && Menu != null && Menu.ButtonRect.width > 0);
    private static IEnumerator SetupReady() =>
        Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow != null && Flow.DevPhase == "Setup");

    private IEnumerator Run()
    {
        yield return MenuReady();
        foreach (Vector2Int size in Sizes)
        {
            UnityEditor.PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, "CLSR " + size.x + "x" + size.y);
            yield return Frames(6);
            folder = Path.Combine(root, size.x + "x" + size.y);
            Directory.CreateDirectory(folder);
            report.AppendLine("== " + size.x + "x" + size.y + " (Screen " + Screen.width + "x" + Screen.height + ")");
            yield return MenuChecks();
            yield return Landscape();
            GameModes.ReturnToMenu();
            yield return MenuReady();
        }
        report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(root, "landscape.txt"), report.ToString());
        Debug.Log("[landscape] " + (failures == 0 ? "ALL CHECKS PASSED" : failures + " FAILED") + "\n" + report);
        UnityEditor.EditorApplication.ExitPlaymode();
    }

    private IEnumerator MenuChecks()
    {
        Rect title = Menu.TitleRect, sub = Menu.SubtitleRect, button = Menu.ButtonRect;
        var screen = new Rect(0, 0, Screen.width, Screen.height);
        bool Inside(Rect r) => r.xMin >= 0 && r.yMin >= 0 && r.xMax <= screen.xMax && r.yMax <= screen.yMax;
        Check(Inside(title) && Inside(sub) && Inside(button), $"title {title}, subtitle {sub}, button {button} inside the window");
        Check(title.yMax <= sub.yMin + 1f && sub.yMax < button.yMin, "title, subtitle and button keep their order without overlap");
        Check(Mathf.Abs(title.center.x - sub.center.x) < 1.5f && Mathf.Abs(button.center.x - Screen.width * .5f) < 1.5f && Mathf.Abs(title.center.x - Screen.width * .5f) < 1.5f, "one shared centre line");
        yield return GameViewInput.MoveTo(new Vector2(4, 4));
        yield return Shot("menu");
        yield return GameViewInput.MoveTo(button.center);
        yield return Shot("menu-hover");
        yield return GameViewInput.Press(button.center);
        yield return Shot("menu-pressed");
        yield return GameViewInput.Release(new Vector2(4, 4)); // released off the button: nothing starts
        Check(SceneManager.GetActiveScene().name == GameModes.MenuScene && loads.Count(l => l == GameModes.CedarScene) == cedarLoads, "releasing outside the button starts nothing");
        yield return GameViewInput.Key(KeyCode.Tab);
        yield return Shot("menu-focus");

        int runs = GameModes.RunNumber;
        yield return GameViewInput.RapidClicks(button.center, 6);
        yield return SetupReady();
        yield return Frames(20);
        cedarLoads++;
        Check(loads.Count(l => l == GameModes.CedarScene) == cedarLoads && GameModes.RunNumber == runs + 1, "six rapid clicks load Cedar Valley once (" + string.Join(",", loads.Skip(Mathf.Max(0, loads.Count - 3))) + ")");
        yield return Shot("setup");
        GameModes.ReturnToMenu();
        GameModes.ReturnToMenu();
        yield return MenuReady();
        yield return Frames(3);
        Check(FindObjectsByType<StartMenuController>(FindObjectsSortMode.None).Length == 1 && Flow == null, "return to menu leaves one menu and no study flow");
        Check(Shader.GetGlobalVector("_WinterLight") == Vector4.zero && Shader.GetGlobalVector("_WinterHaze") == Vector4.zero, "winter light and haze globals are cleared outside the winter scenes");
        yield return GameViewInput.Key(KeyCode.Return);
        yield return SetupReady();
        cedarLoads++;
        Check(Flow != null && Flow.DevPhase == "Setup" && loads.Count(l => l == GameModes.CedarScene) == cedarLoads, "Enter starts the second session once");
    }

    private int cedarLoads;

    private struct Look { public Color Sky, Ground, Sun, Haze; public float Intensity; public Quaternion SunRotation, View; public float Fov; public Vector3 Eye; }
    private static Look Now()
    {
        Light sun = GameObject.Find("Directional Light").GetComponent<Light>();
        Camera cam = Camera.main;
        return new Look { Sky = RenderSettings.ambientSkyColor, Ground = RenderSettings.ambientGroundColor, Sun = sun.color, Intensity = sun.intensity,
            SunRotation = sun.transform.rotation, Haze = Shader.GetGlobalColor("_WinterHazeColor"), View = cam.transform.rotation, Fov = cam.fieldOfView, Eye = cam.transform.position };
    }
    private static bool SameLight(Look a, Look b) => a.Sky == b.Sky && a.Ground == b.Ground && a.Sun == b.Sun && a.Haze == b.Haze &&
        Mathf.Approximately(a.Intensity, b.Intensity) && Quaternion.Angle(a.SunRotation, b.SunRotation) < .1f;

    private IEnumerator Landscape()
    {
        Look setup = Now();
        Flow.DevStartPractice(1 + failures % 3);
        yield return Until(() => SceneManager.GetActiveScene().name == "PrototypeMap" && Flow != null);
        yield return Frames(12);
        Look practice = Now();
        Check(SameLight(setup, practice) && Quaternion.Angle(setup.View, practice.View) < .1f && Mathf.Approximately(setup.Fov, practice.Fov), "practice uses the same sun, sky, haze and camera angle");
        var nodes = FindObjectsByType<RescueNode>(FindObjectsSortMode.None);
        Check(nodes.Length == 7 && nodes.Select(n => n.nodeId).OrderBy(i => i).SequenceEqual(new[] { "A", "B", "C", "D", "E", "F", "G" }), "practice keeps the A-G graph");
        Camera cam = Camera.main;
        bool framed = nodes.All(n => { Vector3 v = cam.WorldToViewportPoint(n.transform.position); return v.z > 0 && v.x > 0 && v.x < 1 && v.y > 0 && v.y < 1; });
        bool hits = nodes.All(n => { Vector3 at = cam.WorldToScreenPoint(n.transform.position); return Physics.Raycast(cam.ScreenPointToRay(at), out RaycastHit hit, cam.farClipPlane) && hit.collider.GetComponentInParent<RescueNode>() == n; });
        Check(framed, "the whole training graph is framed");
        Check(hits, "every training marker answers at its projected point");
        foreach (string id in new[] { "A", "C", "B" })
            Check(TelescopeLookout.Find()?.Site(id) != null && TelescopeLookout.Find().Site(id).survivors.All(f => !f.gameObject.activeSelf), "practice site " + id + " has a telescope view and hidden figures");
        yield return Shot("practice");
        Flow.DevSkipPractice();
        yield return Until(() => SceneManager.GetActiveScene().name == GameModes.CedarScene && Flow?.DevPhase == "Observe");
        cedarLoads++;
        yield return Frames(12);
        Look cedar = Now();
        Check(SameLight(setup, cedar) && Quaternion.Angle(setup.View, cedar.View) < .1f, "Cedar Valley light and camera angle are restored after practice");
        Check(Flow.DevRound == 1 && Flow.DevBalance == 2 && Flow.DevTotalRescued == 0 && Flow.DevReachedSites.Length == 0, "Cedar opens at round 1 with 2 LP, no visits and no rescues");
        yield return Shot("cedar");
    }
}
#endif
