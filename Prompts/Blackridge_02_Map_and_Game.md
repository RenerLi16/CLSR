# Build Blackridge Storm and fix its in-game presentation

Work in the existing **CLSR Unity project**. Implement the finished Blackridge map in `Assets/Scenes/BlackridgeStorm.unity` using the model kit in `Assets/Art/Blackridge/Kit/`, together with the existing WinterOutpost assets. Deliver a scene players can reach through **Start Menu → Full Game**, play through all three days, and inspect at close zoom.

## Establish the reference in the actual game

Open `Assets/Scenes/CedarValley.unity` and capture the whole board with the planning HUD visible, a middle-zoom trail junction, and a close view of a landmark. Repeat on the current Blackridge scene. Match Cedar’s lighting direction, scale of structures, depth haze, trail rendering, label treatment, and apparent detail at equivalent zoom. Judge the result through the gameplay camera.

Blackridge already has a relief-and-lake mesh, packed trailbeds, outposts, rockfall, and lee-side spruce belts. Inspect which parts work before replacing them. Cedar’s editor builder contains Cedar-specific node names and positions. Reuse its rendering techniques and shared assets while authoring Blackridge from its own graph. Keep Blackridge-specific material adjustments on separate material instances or assets.

## Shape one recognizable mountain

Start with Camp on an open shoulder. Give the northern skyline a long broken spine with one dominant high point behind Summit Cabin. Let the ground drop toward the lake on the east and break into a lower gravel spur to the south. Make the big forms readable with the textures turned off. A player should be able to point out the pass, shoreline, and southern slide from the fitted overview.

Use exposed charcoal slate, pale weathered fracture faces, and gray-brown scree for most of the visible ground. As an art target, try **roughly one-fifth visible plant cover** in the playable overview. Concentrate it in the west drainage, lee pockets, and sheltered lower benches. Leave broad connected stretches of bare stone near the crest. Give exposed pines a common wind direction and vary the size and spacing of groups. Carry thin snow across shelves and gather deeper drifts behind ridges. Use Cedar’s winter light so players can see detail in the darkest stone and separate the lake ice from snow. The high ground should still read as exposed mountain at thumbnail size.

## Art-direct the four existing branches

Use the node IDs and parent relationships in `Assets/Scenario Data/S2_Blackridge.asset` as the source of truth. Keep the authored horizontal positions. Sculpt the forms around them. Where terrain height changes, reseat the node, its hit target, label, props, trailbed, and route overlay together.

| Branch | Build this view | Preserve this route reading |
| --- | --- | --- |
| West Fork | The most sheltered approach. A dark creek cut, small groups of bent pine, and fallen trunks break up a pale gravel trail. Set Creek Shelter into the bank. Put the Fire Lookout deck against open sky. | Creek Shelter branches directly from West Fork. Fallen Timber Trail leads to Fire Lookout. A player at the fork can tell which path goes to the shelter. |
| North Pass | The most exposed approach. Frame Rockslide Gate with two fractured faces and leave a walkable opening between them. Continue the skyline through Upper Ridge to Summit Cabin. Tuck Miner's Hut onto a separate, lower bench. | Rockslide Gate is the junction for Miner's Hut and Upper Ridge. Keep Summit Cabin visible beyond Upper Ridge without visually connecting the hut to the summit. |
| Lake Fork | Open the view across a cold, partly iced lake. Carry the Flooded Causeway across a narrow inlet with visible approaches at both ends. Give Lakeside Camp a low shoreline silhouette and Weather Station a thin mast on firmer ground. | Both destinations branch from Flooded Causeway. Give the crossing enough contrast to read over the water. A strip of ice must not accidentally look like a third trail. |
| South Spur | Show a few old stumps at Timber Cut, a broad fan of loose aggregate at Gravel Pit, and a narrow slide scar below Ridge Cache. A few plants survive against stable blocks at the margins. | Timber Cut forks toward Gravel Pit and Slide Zone. Slide Zone continues to Ridge Cache. **Creek Shelter holds Blackridge’s only logistics reward**. The name “Ridge Cache” must not acquire a reward icon or imply an extra payout. |

At overview scale, let the ridge, lake, four approach corridors, and landmark silhouettes carry the composition. At middle zoom, show where each trail crosses water, rounds rock, or splits. At close zoom, reveal slate seams, roots disappearing into gravel, timber joints, a windward bare face, and snow accumulated against the opposite wall. Put the richest small details where the player can actually zoom. Keep trails continuous, and avoid decorative tracks, smoke, footprints, or people that suggest secret destinations or survivor locations.

## Fix the playable map

1. **Bring the camera up to Cedar’s standard.** Cedar currently uses perspective with seven extra zoom steps. Blackridge is orthographic with three. Use the existing perspective path in `GraphCameraFraming` and tune pitch, framing, focus distance, and zoom range for this smaller, steeper board. Fit Camp and every destination inside the available map area with the HUD open. At close zoom a player should be able to inspect the lookout deck and the causeway stones. Check cursor-anchored zoom over both the lake and Summit Cabin, pan to each outer branch, and use Fit to return. Fix any clipping, cursor drift, or foreground rock that obscures a destination.
2. **Keep selection and route drawing aligned.** Use the existing marker, label, and route presentation where applicable. Scale physical detail with the world and keep labels and hit targets usable on screen. Fit against the playable graph so a distant scenic peak cannot shrink the board. Sample the terrain along the full trail, especially convex ridges and shoreline transitions. Check for buried middle sections, floating lines, flicker, and gaps at junctions. Decorative foliage and stone must allow node clicks through. Verify that a map click and a planner-list selection highlight the same destination and path.
3. **Preserve the research game.** Keep the existing simulation, route costs, survivor data, estimates, Day 1 correction, resource limits, intervention conditions, and information-release timing. Scenery communicates geography. Use only the existing public game state for overlays. Keep Blackridge’s current observation flow and both Cedar-only menu modes working. Trace and fix any reproducible map-related defect through the normal player entry point.
4. **Keep browser performance comparable.** Use stable seeded placement, shared materials, and spatially grouped scenery. Spend geometry on the skyline and landmarks first. Fade or simplify small plants and loose debris at distance. Compare frame time and draw calls with Cedar on the same browser, machine, resolution, and zoom framing. Investigate sustained slowdowns or visible detail popping.

## Verify the finished game

- Play **Full Game** from the menu and exercise Blackridge in both supported scenario orders. Run the existing mode verification. Confirm that the one-scene and alternative v16 entries still open their intended Cedar experiences.
- At **1280×720 and 960×540**, verify Camp and all **18 selectable destinations** in the fitted view. Click each destination, trace its highlighted route, and test pan, zoom, Fit, and the planner beside the HUD. Inspect Fire Lookout, Summit Cabin, and Flooded Causeway at maximum useful zoom.
- Run a Blackridge playthrough that reaches **Creek Shelter on Day 1**. Verify its **+5 logistics points on the following day**, the North Pass and South Spur estimate correction, and progression through Day 3 to the scenario result. Compare the outcomes with the existing scenario data and simulation.
- Build and open a **WebGL player containing the full game scene list**. The Cedar-only performance build cannot validate Blackridge. Check imported materials, node selection, scene transitions, and frame pacing in the browser.
- Deliver paired Cedar/Blackridge gameplay captures at overview, junction, and close range, plus a short record of the defects fixed and checks performed. Label any check that could not be run. The final comparison should show one consistent game art style, two distinct landscapes, and a Blackridge board that works at both planning and inspection distance.
