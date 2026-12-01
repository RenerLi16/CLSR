using System;
using CLSR.Presentation;
using UnityEngine;

// Cedar Valley telescope observation: one private sighting per player before their initial
// judgment, every day. Scenes without a TelescopeLookout (practice, Blackridge) keep the
// existing flow. Sightings and newly seen crossing costs stay on this screen only: nothing is
// written to the scenario, PublicView or the AI request.
public sealed partial class ReviewStudyFlow
{
    private TelescopeLookout lookout;
    private bool lookoutSearched;
    private TelescopeSighting sighting;
    private bool dialHeld;
    private float dialLastY;
    private Texture2D dialRimShade;

    private TelescopeLookout Lookout
    {
        get
        {
            if (!lookoutSearched) { lookout = TelescopeLookout.Find(); lookoutSearched = true; }
            return lookout;
        }
    }

    /// <summary>Private judgments start with a telescope sighting (Cedar Valley scenario days).</summary>
    private bool UsesTelescope => session != null && session.ScenarioIndex >= 0 && Lookout != null;
    private bool IsTelescopeHandoff => phase == Phase.Handoff && form == Phase.Initial && UsesTelescope;
    private bool IsTelescopeScreen => IsTelescopeHandoff || phase == Phase.TelescopeView;

    // ------------------------------------------------------------------ site selection
    private void DrawTelescopeSelect()
    {
        TaskHeading("Telescope");
        Label("Choose one site to watch from the camp lookout. You get one 10-second look and the only control is focus. Your choice and what you see stay private.");
        var selection = NodeSelectionManager.Instance;
        RescueNode node = selection?.SelectedNode;
        string id = node != null && node.nodeId != ScenarioSpec_CampId ? node.nodeId : null;
        FrostUi.Status("Site: " + (id ?? "click a site on the map, or choose from the list"), id != null ? FrostUi.Tone.Action : FrostUi.Tone.Info);
        if (FrostUi.Button(showDestinations ? "Hide site list" : "Choose from list", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
            showDestinations = !showDestinations;
        if (showDestinations)
        {
            foreach (var definition in scenario.CurrentScenario.nodes)
            {
                if (definition.nodeId == ScenarioSpec_CampId || Lookout.Site(definition.nodeId) == null) continue;
                if (!FrostUi.Option(definition.nodeId, definition.nodeId == id)) continue;
                if (scenario.TryGetSceneNode(definition.nodeId, out var target) && selection != null &&
                    selection.SelectedNode != target) selection.SelectNode(target);
                showDestinations = false;
                return;
            }
        }
        if (id == null) return;
        FrostUi.SecondaryText(PublicNodeText(id)); // already-public information only
        if (Lookout.Site(id) == null) FrostUi.Status("The telescope cannot see this site from camp.", FrostUi.Tone.Warning);
    }

    private void DrawTelescopeSelectAction()
    {
        RescueNode node = NodeSelectionManager.Instance?.SelectedNode;
        string id = node != null && node.nodeId != ScenarioSpec_CampId ? node.nodeId : null;
        TelescopeSite site = id != null ? Lookout.Site(id) : null;
        if (FrostUi.Button(site != null ? $"Observe this site ({id})" : "Observe this site", FrostUi.Kind.Primary, site != null,
                id == null ? "Choose a site on the map or from the list first." : "Choose a site the telescope can see."))
            BeginSighting(site);
    }

    private const string ScenarioSpec_CampId = CLSR.Simulation.ScenarioSpec.CampId;

    private void BeginSighting(TelescopeSite site)
    {
        Camera camera = Camera.main;
        if (camera == null) return;
        // The observation is locked in now. It reads the current simulation state but changes nothing.
        int here = scenario.CountRemainingHere(site.nodeId);
        int cost = scenario.Simulation.CurrentDifficulty(site.nodeId);
        NodeSelectionManager.Instance?.ClearSelection();
        LogEvent("telescope_observation", "day", game.CurrentDay, "player_slot", player + 1, "site", site.nodeId);
        sighting = TelescopeSighting.On(camera);
        sighting.Restored -= OnSightingRestored;
        sighting.Restored += OnSightingRestored;
        sighting.Begin(Lookout, site, here, cost);
        dialHeld = false;
        Go(Phase.TelescopeView);
    }

    private void OnSightingRestored()
    {
        if (phase != Phase.TelescopeView) return;
        dialHeld = false;
        GetMapCamera()?.ResetView();
        Go(Phase.Initial); // straight into this player's private initial judgment
    }

    // ------------------------------------------------------------------ sighting view
    private void DrawTelescopeView()
    {
        if (sighting == null || !sighting.IsActive)
        {
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
            return;
        }
        bool viewing = sighting.IsViewing;
        Rect dial = DialRect;
        HandleDialInput(dial);
        bool showCost = viewing || sighting.Current == TelescopeSighting.Stage.Settling || sighting.Current == TelescopeSighting.Stage.FadingOut;
        // private field information for the observer only
        FrostUi.TelescopePlate($"Player {player + 1} · Site {sighting.NodeId}",
            showCost ? "Only you can see this." : "Aiming the telescope…",
            showCost ? "Local crossing cost" : null, sighting.CrossingCost.ToString());
        if (viewing)
        {
            FrostUi.TelescopeClock(sighting.SecondsLeft, TelescopeOptics.ViewSeconds);
            FrostUi.TelescopeInstruction(dial);
        }
        FrostUi.FocusDial(dial, viewing, sighting.WheelAngle, sighting.FocusNear, sighting.FocusFar, sighting.FocusCurrent);
        if (sighting.FadeAlpha > 0f)
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, sighting.FadeAlpha));
    }

    private Rect DialRect => FrostUi.DialRect;

    private void HandleDialInput(Rect dial)
    {
        Event input = Event.current;
        int control = GUIUtility.GetControlID(FocusType.Passive);
        float radius = dial.height * .5f;
        switch (input.GetTypeForControl(control))
        {
            case EventType.MouseDown when input.button == 0 && dial.Contains(input.mousePosition):
                GUIUtility.hotControl = control;
                dialHeld = true;
                dialLastY = input.mousePosition.y;
                input.Use();
                break;
            case EventType.MouseDrag when GUIUtility.hotControl == control:
                float dy = dialLastY - input.mousePosition.y; // IMGUI y grows downward: up is positive
                dialLastY = input.mousePosition.y;
                sighting.TurnFocus(TelescopeOptics.FocusForDrag(dy, radius, sighting.FocusNear, sighting.FocusFar));
                input.Use();
                break;
            case EventType.MouseUp when GUIUtility.hotControl == control:
                GUIUtility.hotControl = 0;
                dialHeld = false;
                input.Use();
                break;
            case EventType.ScrollWheel:
                // scroll up (negative IMGUI delta) turns toward far; deltas are clamped so
                // browsers that report large steps behave like one notch
                float notches = Mathf.Clamp(-input.delta.y, -3f, 3f);
                sighting.TurnFocus(TelescopeOptics.FocusForScroll(notches, sighting.FocusNear, sighting.FocusFar));
                input.Use();
                break;
            case EventType.MouseDown:
                input.Use(); // nothing else on screen takes clicks during a sighting
                break;
        }
    }

    private GUIStyle telescopeHeading, telescopeCost, telescopeClock;

    private void EnsureTelescopeStyles()
    {
        if (telescopeHeading != null && Mathf.Approximately(telescopeStyleScale, LiteScale)) return;
        telescopeStyleScale = LiteScale;
        telescopeHeading = new GUIStyle(liteText) { fontSize = Mathf.RoundToInt(30f * LiteScale), alignment = TextAnchor.MiddleCenter };
        telescopeCost = new GUIStyle(liteNumber) { fontSize = Mathf.RoundToInt(56f * LiteScale), alignment = TextAnchor.MiddleRight };
        telescopeClock = new GUIStyle(liteTimer) { alignment = TextAnchor.MiddleCenter };
    }

    private float telescopeStyleScale;

    /// <summary>The short fade back from the telescope, over whatever screen follows it.</summary>
    private void DrawSightingFade()
    {
        if (sighting == null || sighting.FadeAlpha <= 0f || Event.current.type != EventType.Repaint) return;
        FillLite(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, sighting.FadeAlpha));
    }

    private void AbortSighting()
    {
        if (sighting != null && sighting.IsActive) sighting.Abort();
        dialHeld = false;
    }
}
