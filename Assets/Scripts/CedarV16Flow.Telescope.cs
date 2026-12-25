using CLSR.Presentation;
using CLSR.Simulation;
using UnityEngine;

// Private observations for the alternative mode. Each player gets one short look through the
// existing camp telescope (same sighting camera, focus wheel and 10-second window as the
// standard Cedar game), aimed at the site their evidence comes from, followed by a short written
// read of what they could and could not make out. The sight and the note match the selected
// trial's evidence (v16e intel blocks) and stay on this player's screens only: nothing is written
// to the simulation, the map or any support message.
public sealed partial class CedarV16Flow
{
    private sealed class Observation
    {
        public string Site;
        public int Figures;
        public string Heading;
        public string Note;
    }

    private TelescopeLookout lookout;
    private bool lookoutSearched;
    private TelescopeSighting sighting;
    private bool dialHeld;
    private float dialLastY;

    private TelescopeLookout Lookout
    {
        get
        {
            if (!lookoutSearched) { lookout = TelescopeLookout.Find(); lookoutSearched = true; }
            return lookout;
        }
    }

    private Observation ObservationFor(int slot)
    {
        switch (slot)
        {
            case 0:
                return new Observation
                {
                    Site = "N3", Figures = 2, Heading = Loc.T("sight.631", "North Ridge"),
                    Note = Loc.T("v16.sight.north",
                           "You could only see the exposed stretch of North Ridge around the N3 supply camp: roughly 4 people along it. Below the tree line the canopy hid everything, so you cannot tell whether anyone else is there.")
                };
            case 1:
                return new Observation
                {
                    Site = "W2", Figures = 2, Heading = Loc.T("sight.634", "West Woods"),
                    Note = Loc.T("v16.sight.west",
                           "West Woods: about 5 people in view. A ridge cut off your line of sight to the deeper camp, so that part of the branch is unseen.")
                };
            default:
                return trial == CedarV16Trial.NeedProbe
                    ? new Observation
                    {
                        Site = "C1", Figures = 1, Heading = Loc.T("sight.637", "Cliff Pass"),
                        Note = Loc.T("v16.sight.cliff",
                           "You had only 10 seconds. You caught 1 figure at the lower mouth of Cliff Pass. As you turned toward the C3 upper tents, fog closed over the whole upper line: you saw nothing there and cannot say how many people, if any, are up there.")
                    }
                    : new Observation
                    {
                        Site = "C3", Figures = 3, Heading = Loc.T("sight.637", "Cliff Pass"),
                        Note = Loc.T("v16.sight.glare",
                           "Into harsh backlight you made out 3–4 figures at the Cliff Pass upper tents, plus perhaps 1–2 lower down. Your own read: about 85% sure the people at the upper tents are real, about 15% that it was glare off the rock.")
                    };
        }
    }

    private void BeginSighting()
    {
        Observation observation = ObservationFor(player);
        TelescopeSite site = Lookout != null ? Lookout.Site(observation.Site) : null;
        Camera camera = Camera.main;
        LogEvent("telescope_observation", "round", round, "player_slot", player + 1, "site", observation.Site);
        if (site == null || camera == null)
        {
            // No lookout in this scene: the written read still gives the same private evidence.
            Go(Step.Observation);
            return;
        }
        sighting = TelescopeSighting.On(camera);
        sighting.Restored -= OnSightingRestored;
        sighting.Restored += OnSightingRestored;
        sighting.Begin(Lookout, site, observation.Figures, 0);
        dialHeld = false;
        Go(Step.Sighting);
    }

    private void OnSightingRestored()
    {
        if (step != Step.Sighting) return;
        dialHeld = false;
        GetMapCamera()?.ResetView();
        Go(Step.Observation);
    }

    private void AbortSighting()
    {
        if (sighting != null && sighting.IsActive) sighting.Abort();
        dialHeld = false;
    }

    /// <summary>Verification: end the current look early (as if the window had run out).</summary>
    public bool SkipSighting()
    {
        if (step != Step.Sighting) return false;
        AbortSighting();
        GetMapCamera()?.ResetView();
        Go(Step.Observation);
        return true;
    }

    private void DrawSightingView()
    {
        if (sighting == null || !sighting.IsActive)
        {
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
            return;
        }
        bool viewing = sighting.IsViewing;
        Rect dial = DialRect;
        HandleDialInput(dial);
        Observation observation = ObservationFor(player);
        FrostUi.TelescopePlate(Loc.T("v16.plate", "Player {0} · {1}", player + 1, observation.Heading),
            viewing ? Loc.T("notes.256", "Only you can see this.") : Loc.T("look.363", "Aiming the telescope…"));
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
    public bool DevSightingViewing => sighting != null && sighting.IsViewing;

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
                float dy = dialLastY - input.mousePosition.y;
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
                float notches = Mathf.Clamp(-input.delta.y, -3f, 3f);
                sighting.TurnFocus(TelescopeOptics.FocusForScroll(notches, sighting.FocusNear, sighting.FocusFar));
                input.Use();
                break;
            case EventType.MouseDown:
                input.Use(); // nothing else takes clicks during a sighting
                break;
        }
    }
}
