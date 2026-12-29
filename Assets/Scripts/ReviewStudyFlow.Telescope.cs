using System;
using System.Linq;
using CLSR.Presentation;
using CLSR.Simulation;
using UnityEngine;

// Cedar Valley telescope observation: one private sighting per player, every round. Scenes without a
// TelescopeLookout (Blackridge) keep the existing flow. What a player sees stays on this screen only. Under
// the four-round rules the simulation records each player's opportunity (one per round, locked when the
// sighting starts) against the round's committed map, and the count or Unsure they answer afterwards. While
// a site is in range neither step can be passed. When all three are done, everything is released together, before the first private
// proposal: site markers with their numbers, branch progress and any newly confirmed totals.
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

    /// <summary>Private judgments start with a telescope sighting (Cedar Valley rounds and the practice round).</summary>
    private bool UsesTelescope => session != null && Lookout != null;
    private bool IsTelescopeHandoff => phase == Phase.Handoff && UsesTelescope && form == (FourRounds ? Phase.TelescopeSelect : Phase.Initial);
    private bool IsTelescopeScreen => IsTelescopeHandoff || phase == Phase.TelescopeView;

    /// <summary>This round's one release, before its private proposals (four-round rules); null or an earlier round's until then.</summary>
    private ObservationRelease roundRelease;

    /// <summary>Why a site cannot be observed this round, or null if it can.</summary>
    private string TelescopeBlockReason(string id)
    {
        if (!FourRounds) return Lookout.Site(id) == null ? Loc.T("look.343", "The telescope cannot see this site from camp.") : null;
        return scenario.CheckObservable(id) switch
        {
            ObservationError.None => null,
            ObservationError.AlreadyReached => Loc.T("hud.176", "Your team has already reached {0}.", Shown(id)),
            ObservationError.OutOfRange => Loc.T("lesson.165", "Out of range"),
            ObservationError.NoView => Loc.T("look.343", "The telescope cannot see this site from camp."),
            _ => Loc.T("look.344", "This site cannot be observed now."),
        };
    }

    private bool HasLegalTelescopeTarget => !FourRounds || scenario.AnyObservable;

    /// <summary>
    /// Four-round rules: no site is in range, and the rules settle this look without one. While there is a legal site the
    /// simulation refuses, so nothing on this screen can pass a look. Online the service does this by itself.
    /// </summary>
    private void PassWithoutTarget()
    {
        if (phase != Phase.TelescopeSelect || OnlineScored || !FourRounds || !scenario.Simulation.SettleWithoutTarget(player)) return;
        RecordNoTarget();
        NodeSelectionManager.Instance?.ClearSelection();
        LogEvent("telescope_no_target", "day", game.CurrentDay, "round", game.CurrentDay, "player_slot", player + 1);
        FinishObservation(); // no completed look: nothing is asked
    }

    /// <summary>
    /// Four-round rules: publishes the round's completed sightings and the entered counts together, once, when the
    /// third observation is over and before the first private proposal. Records progress and confirmation timing.
    /// </summary>
    private void ReleaseSightings()
    {
        if (OnlineScored || !FourRounds || scenario.Simulation.ObservationsReleased) return;
        RescueSimulation sim = scenario.Simulation;
        roundRelease = sim.ReleaseObservations();
        CaptureRelease(); // before any log or recording
        string Progress(BranchReportSpec b) =>
            $"{b.RootId}:{sim.ObservedSitesInBranch(b.RootId)}/{scenario.Spec.VerificationThreshold(b.RootId)}";
        LogEvent("telescope_release", "day", game.CurrentDay, "round", game.CurrentDay,
            "completed", roundRelease.Completed, "no_target", roundRelease.NoTarget, "unfinished", roundRelease.Unfinished,
            "new_distinct_sites", roundRelease.NewDistinctSites, "distinct_sightings_total", sim.DistinctSightings,
            "progress", string.Join(",", scenario.Spec.Branches.Select(Progress)),
            "sites_with_counts", roundRelease.Sites.Count(site => site.Value.Values.Count > 0),
            "unsure", roundRelease.Sites.Sum(site => site.Value.Unsure),
            "newly_verified", string.Join(",", roundRelease.NewlyVerified),
            "verified", string.Join(",", scenario.Spec.Branches.Where(b => sim.IsBranchVerified(b.RootId)).Select(b => b.RootId)));
        foreach (string root in roundRelease.NewlyVerified)
            LogEvent("branch_verified", "day", game.CurrentDay, "round", game.CurrentDay, "branch", root,
                "initial_estimate", scenario.Spec.InitialEstimates ? scenario.Spec.FindBranch(root)?.ReportedSurvivors : null,
                "confirmed_total", sim.BranchEstimate(scenario.Spec.FindBranch(root)));
        RecordRelease(roundRelease);
    }

    /// <summary>A newly confirmed branch is outlined on its sign for a moment, for every player who opens a proposal.</summary>
    private void CueRelease() =>
        releaseCueUntil = roundRelease != null && roundRelease.Round == game.CurrentDay && roundRelease.NewlyVerified.Count > 0 ? Time.unscaledTime + 9f : 0f;

    /// <summary>"Telescope update: Cliff Pass confirmed · 5 (estimate was 2)." for this round's discussion.</summary>
    private string ReleaseSummary()
    {
        if (!FourRounds || roundRelease == null || roundRelease.Round != game.CurrentDay) return null;
        if (roundRelease.NewlyVerified.Count == 0)
            return roundRelease.Completed == 0 ? Loc.T("look.346", "No telescope sightings were completed this round.") :
                Loc.T("look.347", "Telescope sightings added to branch progress. No branch was confirmed this round.");
        PublicView view = scenario.View();
        return Loc.T("look.update", "Telescope update: {0}.", string.Join(Loc.T("list.semicolon", "; "), roundRelease.NewlyVerified.Select(root =>
        {
            PublicNode node = view.Get(root);
            if (!node.InitialBranchReport.HasValue) return Loc.T("look.349", "{0} confirmed at {1}", Loc.Branch(node.BranchName), node.BranchEstimate);
            return node.InitialBranchReport == node.BranchEstimate
                ? Loc.T("look.350", "{0} confirmed: the estimate of {1} was correct", Loc.Branch(node.BranchName), node.BranchEstimate)
                : Loc.T("look.351", "{0} confirmed at {1} (estimate was {2})", Loc.Branch(node.BranchName), node.BranchEstimate, node.InitialBranchReport);
        })));
    }

    // ------------------------------------------------------------------ site selection
    private void DrawTelescopeSelect()
    {
        Label(Loc.T("look.352", "Choose one site to watch from the camp lookout. You get one 10-second look and the only control is focus. Your choice and what you see stay private."));
        var selection = NodeSelectionManager.Instance;
        RescueNode node = selection?.SelectedNode;
        string id = node != null && node.nodeId != ScenarioSpec_CampId ? node.nodeId : null;
        FrostUi.Status(Loc.T("look.site", "Site: {0}", id != null ? Shown(id) : Loc.T("look.354", "click a site on the map, or choose from the list")), id != null ? FrostUi.Tone.Action : FrostUi.Tone.Info);
        if (FrostUi.Button(showDestinations ? Loc.T("look.355", "Hide site list") : Loc.T("setup.309", "Choose from list"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
            showDestinations = !showDestinations;
        if (showDestinations)
        {
            foreach (var definition in scenario.CurrentScenario.nodes)
            {
                if (definition.nodeId == ScenarioSpec_CampId || Lookout.Site(definition.nodeId) == null) continue;
                if (!FrostUi.Option(Shown(definition.nodeId), definition.nodeId == id)) continue;
                if (scenario.TryGetSceneNode(definition.nodeId, out var target) && selection != null &&
                    selection.SelectedNode != target) selection.SelectNode(target);
                showDestinations = false;
                return;
            }
        }
        if (id == null) return;
        FrostUi.SecondaryText(PublicNodeText(id)); // already-public information only
        if (Lookout.Site(id) == null) FrostUi.Status(Loc.T("look.343", "The telescope cannot see this site from camp."), FrostUi.Tone.Warning);
    }

    private void DrawTelescopeSelectAction()
    {
        RescueNode node = NodeSelectionManager.Instance?.SelectedNode;
        string id = node != null && node.nodeId != ScenarioSpec_CampId ? node.nodeId : null;
        TelescopeSite site = id != null ? Lookout.Site(id) : null;
        if (FrostUi.Button(site != null ? Loc.T("look.356", "Observe this site ({0})", Shown(id)) : Loc.T("look.357", "Observe this site"), FrostUi.Kind.Primary, site != null,
                id == null ? Loc.T("look.358", "Choose a site on the map or from the list first.") : Loc.T("look.359", "Choose a site the telescope can see.")))
            BeginSighting(site);
    }

    private const string ScenarioSpec_CampId = CLSR.Simulation.ScenarioSpec.CampId;

    private void BeginSighting(TelescopeSite site)
    {
        Camera camera = Camera.main;
        if (camera == null || site == null || phase != Phase.TelescopeSelect || OnlineScored) return; // online the service grants the look first
        if (FourRounds)
        {
            // The same rule for map clicks, list choices and this action; the opportunity locks here.
            ObservationError refused = scenario.Simulation.BeginObservation(player, site.nodeId);
            if (refused != ObservationError.None)
            {
                Tell(refused == ObservationError.AlreadyUsed || refused == ObservationError.Released
                    ? () => Loc.T("look.360", "This look is no longer available.") : (Func<string>)null); // the screen already shows why the site is out of range
                return;
            }
        }
        // The observation is locked in now. It reads the current simulation state but changes nothing.
        int here = scenario.CountRemainingHere(site.nodeId);
        int cost = scenario.Simulation.CurrentDifficulty(site.nodeId);
        NodeSelectionManager.Instance?.ClearSelection();
        LogEvent("telescope_observation", "day", game.CurrentDay, "round", game.CurrentDay, "player_slot", player + 1, "site", site.nodeId);
        sighting = TelescopeSighting.On(camera);
        sighting.Restored -= OnSightingRestored;
        sighting.Restored += OnSightingRestored;
        sighting.RealTime = false;
        sighting.Begin(Lookout, site, here, cost);
        RecordLookStart(site.nodeId, Pressed);
        dialHeld = false;
        Go(Phase.TelescopeView);
    }

    private void OnSightingRestored()
    {
        if (phase != Phase.TelescopeView) return;
        if (OnlineScored) { FinishGrantedLook(); return; }
        // The 10-second look finished: it counts once, whatever the player made of it.
        if (FourRounds && scenario.Simulation.CompleteObservation(player))
            LogEvent("telescope_complete", "day", game.CurrentDay, "round", game.CurrentDay, "player_slot", player + 1);
        if (FourRounds) { OpenReport(); return; } // the scene and its figures are gone; now the one question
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
        EndIdleWheelGesture();
        DrawBinocularMask(sighting.MaskAlpha); // over the blurred picture, under every control
        bool showCost = viewing || sighting.Current == TelescopeSighting.Stage.Settling || sighting.Current == TelescopeSighting.Stage.FadingOut;
        // private field information for the observer only
        FrostUi.TelescopePlate(InPractice ? Loc.T("look.361", "Site {0}", Shown(sighting.NodeId)) : Loc.T("look.362", "Player {0} · Site {1}", player + 1, Shown(sighting.NodeId)),
            showCost ? null : Loc.T("look.363", "Aiming the telescope…"),
            showCost ? Loc.T("shared.364", "Site LP") : null, sighting.CrossingCost.ToString());
        if (viewing)
        {
            FrostUi.TelescopeClock(sighting.SecondsLeft, TelescopeOptics.ViewSeconds);
            if (InPractice) FrostUi.TelescopeInstruction(dial); // learned here, and in Help afterwards
        }
        FrostUi.FocusDial(dial, viewing, sighting.WheelAngle, sighting.FocusNear, sighting.FocusFar, sighting.FocusCurrent);
        if (sighting.FadeAlpha > 0f)
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, sighting.FadeAlpha));
    }

    private Rect DialRect => FrostUi.DialRect;

    private readonly RouteStroke sightMask = new RouteStroke();
    private Vector2Int sightMaskScreen;
    private float sightMaskAlpha = -1f;

    /// <summary>
    /// Everything outside the two overlapping circles, plus a fine range scale, in window pixels. The mesh
    /// is rebuilt only when the window or the fade changes.
    /// </summary>
    private void DrawBinocularMask(float alpha)
    {
        if (Event.current.type != EventType.Repaint || alpha <= 0f) return;
        var window = new Vector2Int(Screen.width, Screen.height);
        if (window != sightMaskScreen || !Mathf.Approximately(alpha, sightMaskAlpha))
        {
            sightMaskScreen = window;
            sightMaskAlpha = alpha;
            var sight = new BinocularSight(window.x, window.y);
            sightMask.Clear();
            sightMask.AddMask(sight, new Color(.012f, .016f, .02f, alpha));
            var ink = new Color(.07f, .10f, .12f, .50f * alpha);
            float width = Mathf.Max(1.1f, 1.1f * FrostUi.S);
            foreach (BinocularSight.Mark mark in sight.Marks())
                sightMask.AddLine(new Vector2(mark.X0, mark.Y0), new Vector2(mark.X1, mark.Y1), ink, width);
            sightMask.Upload();
        }
        sightMask.Draw();
    }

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
                NoteFocus("drag");
                input.Use();
                break;
            case EventType.MouseUp when GUIUtility.hotControl == control:
                GUIUtility.hotControl = 0;
                dialHeld = false;
                EndFocusGesture();
                input.Use();
                break;
            case EventType.ScrollWheel:
                // scroll up (negative IMGUI delta) turns toward far; deltas are clamped so
                // browsers that report large steps behave like one notch
                float notches = Mathf.Clamp(-input.delta.y, -3f, 3f);
                sighting.TurnFocus(TelescopeOptics.FocusForScroll(notches, sighting.FocusNear, sighting.FocusFar));
                NoteFocus("wheel");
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
        if (telescopeHeading != null && Mathf.Approximately(telescopeStyleScale, LiteScale) && telescopeStyleLanguage == Loc.Revision) return;
        telescopeStyleScale = LiteScale;
        telescopeStyleLanguage = Loc.Revision;
        telescopeHeading = new GUIStyle(liteText) { fontSize = Mathf.RoundToInt(30f * LiteScale), alignment = TextAnchor.MiddleCenter };
        telescopeCost = new GUIStyle(liteNumber) { fontSize = Mathf.RoundToInt(56f * LiteScale), alignment = TextAnchor.MiddleRight };
        telescopeClock = new GUIStyle(liteTimer) { alignment = TextAnchor.MiddleCenter };
    }

    private float telescopeStyleScale;
    private int telescopeStyleLanguage = -1;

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
