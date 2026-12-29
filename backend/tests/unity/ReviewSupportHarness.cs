using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Networking;

// Installed only in the harness's isolated project copy.
public static class ReviewSupportHarness
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Direct = "direct_recommendation";
    private const string Dissent = "constructive_dissent";
    private static ReviewStudyFlow flow;
    private static IEnumerator request;
    private static UnityWebRequestAsyncOperation pending;
    private static string dissentPayload;
    private static int step;

    public static void Run()
    {
        try
        {
            Check(PlayerSettings.insecureHttpOption == InsecureHttpOption.DevelopmentOnly, "development-only HTTP");
            EditorSceneManager.OpenScene("Assets/Scenes/BlackridgeStorm.unity");
            var blackridge = UnityEngine.Object.FindAnyObjectByType<ScenarioController>();
            Invoke(blackridge, "LoadScenario");
            Check(blackridge.IsReady && blackridge.Spec.CumulativeCosts, "Blackridge scenario initialized");
            var trial = blackridge.Simulation.Submit(new[] { new CLSR.Simulation.Leg("Summit Cabin", 4) });
            Check(trial.Expeditions[0].StoppedAt == "Summit Cabin" &&
                  trial.Expeditions[0].RequiredPoints == 1, "Blackridge summit costs five from camp");
            EditorSceneManager.OpenScene("Assets/Scenes/CedarValley.unity");
            var game = UnityEngine.Object.FindAnyObjectByType<RescueGameController>();
            var scenario = game.GetComponent<ScenarioController>();
            Invoke(scenario, "LoadScenario");
            Check(scenario.IsReady && scenario.UseStandardRunRules() && scenario.UsesFourRoundRules, "four-round Cedar rules initialized");
            Invoke(game, "Start");
            Check(scenario.Spec.SharedPathPricing && game.LogisticsRemaining == 2 && game.TotalDays == 4 &&
                  scenario.Spec.CarryLimit == 2 && scenario.Spec.TelescopeVerification, "round 1 of 4 with 2 points, carry 2");
            var sim = scenario.Simulation;
            void Look(params string[] sites)
            {
                for (int p = 0; p < sites.Length; p++)
                {
                    Check(sim.BeginObservation(p, sites[p]) == CLSR.Simulation.ObservationError.None && sim.CompleteObservation(p) && sim.SubmitReport(p, CLSR.Simulation.SightAnswer.Unsure),
                        "player " + (p + 1) + " looks at " + sites[p]);
                }
                sim.ReleaseObservations();
            }

            var judgments = new[] {
                new ReviewSupportSnapshot.Judgment { Branch = "W1", Reason = "access", Plan = Plan("W3", "W4") },
                new ReviewSupportSnapshot.Judgment { Branch = "C1", Reason = "branch_count", Plan = Plan("C1") },
                new ReviewSupportSnapshot.Judgment { Plan = Array.Empty<ExpeditionAssignment>() }
            };
            var caches = UnityEngine.Object.FindObjectsByType<StorageCampMarker>(FindObjectsSortMode.None)
                .Where(marker => marker.isActiveAndEnabled).Select(marker => marker.NodeId).ToHashSet();
            Check(caches.Count == 0, "no supply badge in the four-round run");
            var empty = Array.Empty<ExpeditionAssignment>();
            Look("C1", "W2", "N2");
            string day1 = ReviewSupportSnapshot.Build(Direct, scenario, game, Plan("W1", "C1"), judgments, caches);
            Emit("day1", day1);
            Check(!game.TrySetPlan(Plan("W3", "W4")), "W3 + W4 (6 points) is rejected with 2 points");
            Check(game.TrySetPlan(Plan("W1", "C1")) && game.ConfirmPlan(1), "round 1: W1 + C1");
            Check(!game.ConfirmPlan(1), "round 1 cannot be confirmed twice");
            Emit("pending", ReviewSupportSnapshot.Build(Direct, scenario, game, empty, judgments, caches));
            Look("C2", "W3", "W4");
            var west = scenario.CurrentScenario.branches.Single(branch => branch.rootNodeId == "W1");
            var cliff = scenario.CurrentScenario.branches.Single(branch => branch.rootNodeId == "C1");
            Check(scenario.GetBranchEstimate(west) == 5 && scenario.GetBranchEstimate(cliff) == 5, "round 2 discussion: West 5, Cliff 5");
            Emit("day2", ReviewSupportSnapshot.Build(Direct, scenario, game, Plan("W2", "N1"), judgments, caches));
            Check(game.TrySetPlan(Plan("W2", "N1")) && game.ConfirmPlan(2), "round 2: W2 + N1");
            Check(game.TrySetPlan(empty) && game.ConfirmPlan(3), "round 3 saved");
            Check(game.LastOutcome.PointsExpired == 2 && game.LogisticsRemaining == 8, "2 expired; round 4 opens with 8");
            dissentPayload = ReviewSupportSnapshot.Build(Dissent, scenario, game, empty, judgments, caches);
            Emit("day4", dissentPayload);
            game.RestartGame();
            Check(scenario.GetBranchEstimate(west) == 8 && scenario.GetBranchEstimate(cliff) == 2 &&
                  game.LogisticsRemaining == 2 && game.CurrentDay == 1 && sim.DistinctSightings == 0,
                "restart restores round 1, 2 points, initial estimates and no sightings");
            Emit("reset", ReviewSupportSnapshot.Build(Direct, scenario, game, empty, judgments, caches));

            flow = game.gameObject.AddComponent<ReviewStudyFlow>();
            var sessionField = typeof(ReviewStudyFlow).GetField("session", BindingFlags.Static | BindingFlags.NonPublic);
            var session = Activator.CreateInstance(sessionField.FieldType, true);
            sessionField.FieldType.GetField("Condition").SetValue(session, 1);
            sessionField.FieldType.GetField("UseMockBackend").SetValue(session, true);
            sessionField.SetValue(null, session);
            Invoke(flow, "Awake");
            Invoke(flow, "StartIntervention"); // Even when enabled, no-AI does not start a request.
            CheckIntervention("Neutral message", false);
            BeginRequest(Direct, day1);
            EditorApplication.update += Poll;
        }
        catch (Exception exception) { Fail(exception); }
    }

    private static void Poll()
    {
        if (!pending.isDone) return;
        try
        {
            Check(!request.MoveNext(), "request completed in one wait");
            CheckIntervention(step < 2 ? "Mock AI message (local backend)" : "Support unavailable", step < 2);
            if (step < 2)
            {
                string message = (string)flow.GetType().GetField("message", Instance).GetValue(flow);
                Check(message.StartsWith(step == 0 ? "Test recommendation:" : "Test discussion prompt:"),
                    "correct role message reached the Unity flow");
            }
            step++;
            if (step == 1) BeginRequest(Dissent, dissentPayload);
            else if (step == 2) BeginRequest(Direct, "{}"); // Rejected request must not stall or show a sample.
            else
            {
                EditorApplication.update -= Poll;
                Debug.Log("CLSR_SUPPORT_HARNESS_OK");
                EditorApplication.Exit(0);
            }
        }
        catch (Exception exception) { Fail(exception); }
    }

    private static void BeginRequest(string condition, string payload)
    {
        request = (IEnumerator)Invoke(flow, "RequestSupport", condition, payload);
        Check(request.MoveNext(), "Unity accepted the loopback request");
        pending = (UnityWebRequestAsyncOperation)request.Current;
    }

    private static void CheckIntervention(string label, bool shown)
    {
        var type = flow.GetType();
        Check(type.GetField("phase", Instance).GetValue(flow).ToString() == "Intervention", "intervention phase");
        Check((string)type.GetField("interventionLabel", Instance).GetValue(flow) == label, label);
        Check((bool)type.GetField("showedSupportMessage", Instance).GetValue(flow) == shown, "rating eligibility");
        float remaining = (float)type.GetField("phaseEnds", Instance).GetValue(flow) - Time.unscaledTime;
        Check(remaining > 14 && remaining <= 15, "full reading time after result");
    }

    private static ExpeditionAssignment[] Plan(params string[] targets) =>
        targets.Select(target => new ExpeditionAssignment { targetNodeId = target }).ToArray();

    private static object Invoke(object obj, string method, params object[] args) =>
        obj.GetType().GetMethod(method, Instance).Invoke(obj, args);

    private static void Emit(string label, string json) =>
        Debug.Log("CLSR_SNAPSHOT " + label + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    private static void Fail(Exception exception)
    {
        EditorApplication.update -= Poll;
        Debug.LogException(exception);
        EditorApplication.Exit(1);
    }
}
