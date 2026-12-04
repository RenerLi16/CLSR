# Build the Blackridge mountain model kit

Create game-ready 3D environment models for **Blackridge Storm Rescue**, the second formal map in the Unity game *Cascade Lab: Search and Rescue*. Another artist will assemble the map from your kit. Deliver individual importable models, their materials, and one assembled sample patch that demonstrates how they fit together.

## Match the first map

Use **Cedar Valley** as the visual reference. In the CLSR project, inspect `Assets/Scenes/CedarValley.unity`, the materials and models in `Assets/Art/WinterOutpost/`, and the conifer examples in `Assets/Art/CedarValley/ForestLOD/`. Compare a gameplay overview and a close view of a cabin, trees, and rock. If you are working in a separate modeling tool without the project, use those two screenshots and a Cedar cabin or tree export as references.

These maps depict the same rescue operation. A timber shelter, steel roof, snow lip, or spruce branch should look like it came from the same artist on either map. Match Cedar’s proportions, bevel widths, surface detail at close zoom, muted winter colors, and response to its low directional light. Measure a Cedar door opening and use it as the scale reference for the entire kit.

Blackridge is higher and more exposed. Picture a long, dark slate rib breaking through old snow. The windward face is mostly bare stone. Just below the crest, a bent pine and two low junipers occupy a sheltered crack. Farther down, tawny grass, dull olive groundcover, and stunted conifers collect in pockets of deeper soil. At map distance the silhouette belongs to the mountain. At close range the player can see where plants have managed to take hold.

## Make these pieces

| Family | Required pieces | What should read on screen |
| --- | --- | --- |
| Ridge and cliff | A long layered ridge cap, a steep fractured face, a lower stepped ledge, and an end piece that tapers into the slope | Give all four a compatible bedding angle and varied outer edges. Two joined pieces should read as one geological formation. Break the silhouette with a few large fractures. |
| Scree and boulders | Two fan-shaped talus patches, a block fallen from the cliff, a half-buried slab, and a loose rubble cluster | Carry the parent cliff’s stone color into its debris. Coarse blocks collect at the foot of the face and give way to finer gravel downslope. Feather the patch edges so they disappear into the ground. |
| Alpine plants | Three silhouettes of wind-bent mountain pine, two low juniper mats, a grass-and-heath tussock, and a lichen treatment for stone | Give the pines a short trunk, visible gaps between branches, and a crown swept to one side. Give juniper a low spreading outline. The tussock should catch light at its tips. Keep the plants recognizable by shape at middle zoom. |
| Snow and shoreline | A tapered lee-side drift, a thin shelf of old snow, and two shoreline arrangements with broken ice and exposed stones | Let snow settle on horizontal ledges and behind obstacles. Leave wind-scoured rock faces exposed. Give the ice an irregular thickness visible from the game’s oblique camera. |
| Landmarks | Assemble recognizable variants for Fire Lookout, Creek Shelter, Summit Cabin, and Weather Station. Supply a rock abutment for the existing causeway. | Reuse Cedar’s lookout, cabin shell, timber, roof, mast, and causeway pieces wherever they fit. Distinguish the lookout by its raised deck, the shelter by its low roof, the summit cabin by its stone footing, and the weather station by its instrument mast. Match doors, railings, and timber sizes across all four. |

## Build and hand off

- Work in meters. Verify a Y-up Unity import, unit scale, applied transforms, correct normals, and a pivot at each asset’s intended ground contact. Give rocks enough buried geometry to seat naturally on uneven slopes. Name modules and variants consistently, such as `BR_RidgeCap_A` and `BR_Pine_Windswept_B`.
- Use Cedar’s shared winter materials where they fit. For new surfaces, group related assets on a small set of shared materials or atlases. Keep slate matte with a lighter fractured edge, juniper a muted blue-green, and grass straw-colored. Let lighting produce the dark side of each form. Reserve fine cracks and needle detail for close views.
- Give frequently repeated rock and plant groups simpler mid-distance and overview silhouettes. Keep the footprint, orientation, and broad color consistent as detail changes. Use collider-free decorative meshes so the map’s destination markers receive player clicks. Check the imported assets with Unity’s existing WebGL-compatible shaders.
- Put the Unity-ready kit in `Assets/Art/Blackridge/Kit/`, or mirror that folder structure in the handoff. Include the material bindings and a short manifest listing each asset’s dimensions, pivot, triangle counts by detail level, and intended placement. Identify any existing Cedar pieces the map artist should reference directly.
- Assemble **one ridge-to-hollow sample**. Show the same outcrop exposed at one end and sheltering snow, juniper, and a bent pine at the other. Render it once at gameplay overview scale and once at close zoom under Cedar-like lighting. Include a Cedar prop in the comparison for scale. The kit passes when the ridge holds its shape in the small image and the plants, rock layers, and snow contact hold up in the close image.
