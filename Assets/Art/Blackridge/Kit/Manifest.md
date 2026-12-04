# Blackridge mountain kit

Drag a model or landmark prefab from `Models` into the map. The editable `Sample/BR_RidgeToHollow.prefab` joins the cap and terminal, with a bare windward end and a planted lee. Leave roots at unit scale. All meshes are decorative, Y-up and measured in meters. Model coordinates are baked. Unity material remaps live in the adjacent .meta files.

**Scale and assembly.** The Cedar 04 shell has a modeled door panel spanning 0.894 × 1.705 m inside a 1.050 × 1.815 m surround. The decorative door is closed. The measurement is from the mesh at 1:1. The cap and terminal share a cross section; snap their centers 8.50 m apart along the long axis. Both use a 0.13 cross-slope rise per meter. Seat the other cliff and ledge pieces into the slope and overlap their irregular ends. Bed the fan apex against the face, then lower its fine toe to terrain height.

**Materials and detail.** Slate, dark slate, snow, ice, bark, pine needles, timber and hardware use WinterOutpost materials. Five shared tint variants reuse Cedar textures and its opaque Standard shader. Imported model children use Unity's `_LOD0`, `_LOD1`, and `_LOD2` convention. The kit importer sets screen-relative transitions at 16%, 4.5% and 0.05% (cull). The three counts below are authored close, middle and overview triangles. A single count denotes a fixed mesh; assembly totals include constituent geometry. Keep model colliders disabled for map picking.

**Cedar references.** The landmark prefabs directly instance WinterOutpost 21 Fire Lookout, 04 Cabin Shell, 05 Gable Roof, 06 Lean-To Roof, 07 Porch, 08 Stovepipe, 22 Weather Mast and 23 Instrument Hut. Seat existing 24 Causeway Section on the abutment. The sample's 12 Trail Signpost is unchanged and stands 2.07 m high. ForestLOD's Wind Bent Sapling and Ridge Spruce are silhouette references.

**Visual check.** The two PNGs are offline renders of the same placements with Cedar-like warm directional light and cool ambient fill. The 160 × 80 overview is a native-pixel crop at 720 px / 252 m vertical span. View it at 100%. The close image frames the sheltered end. All 23 model sources loaded through the FBX SDK shipped with Unity 6000.5.4f1 and Assimp. All material-slot names matched the remaps. Triangle normals, texture paths and prefab GUID dependencies were checked. Unity batch-mode licensing was unavailable on the authoring host. Final Unity import, LOD switching and WebGL rendering require an editor check.

| Asset | X × Y × Z (m) | Pivot | Triangles | Placement |
|---|---|---|---:|---|
| BR_RidgeCap_A | 10.00 × 4.97 × 4.49 | Base center | 1152 / 720 / 432 | Crest spine; nominal 10 m socket spacing. |
| BR_CliffFace_A | 8.00 × 6.43 × 4.64 | Base center | 864 / 540 / 324 | Windward wall; sink toe into talus. |
| BR_SteppedLedge_A | 7.00 × 3.21 × 5.88 | Base center | 864 / 540 / 324 | Toe bench or intermediate shelf. |
| BR_RidgeEnd_A | 7.00 × 4.36 × 3.71 | Base center | 864 / 540 / 324 | Wide end meets cap; place narrow end downhill. |
| BR_TalusFan_A | 6.15 × 0.74 × 5.00 | Upslope apex | 3330 / 1560 / 570 | Apex at pivot; narrow end against cliff. |
| BR_TalusFan_B | 7.13 × 0.90 × 5.85 | Upslope apex | 3330 / 1560 / 570 | Apex at pivot; narrow end against cliff. |
| BR_FallenBlock_A | 2.55 × 2.06 × 1.72 | Base center | 60 / 42 / 30 | Place below a fracture. |
| BR_BuriedSlab_A | 3.16 × 0.99 × 1.77 | Base center | 60 / 42 / 30 | Sink broad base into a shallow slope. |
| BR_Rubble_A | 2.38 × 0.60 × 2.15 | Base center | 570 / 300 / 150 | Scatter around talus toe. |
| BR_Lichen_A | 1.22 × 0.04 × 0.85 | Contact plane | 1188 / 576 / 252 | Align local Y with host surface; offset 3 mm. |
| BR_CausewayAbutment_A | 2.84 × 1.10 × 1.32 | Base center | 288 | Stone bearing under end of Cedar 24. |
| BR_Pine_Windswept_A | 3.29 × 3.89 × 3.47 | Trunk root | 3748 / 1060 / 356 | Root in a sheltered fissure; orient crown downwind. |
| BR_Pine_Windswept_B | 2.96 × 3.08 × 2.60 | Trunk root | 3748 / 1060 / 356 | Root in a sheltered fissure; orient crown downwind. |
| BR_Pine_Windswept_C | 4.06 × 4.50 × 4.02 | Trunk root | 3748 / 1060 / 356 | Root in a sheltered fissure; orient crown downwind. |
| BR_Juniper_A | 3.23 × 0.38 × 2.15 | Base center | 2394 / 806 / 272 | Set spreading mat into lee soil. |
| BR_Juniper_B | 3.61 × 0.38 × 2.46 | Base center | 2394 / 806 / 272 | Set spreading mat into lee soil. |
| BR_GrassHeath_A | 1.31 × 0.56 × 0.88 | Base center | 840 / 384 / 144 | Scatter in soil pockets below crest. |
| BR_LeeDrift_A | 6.40 × 0.79 × 2.86 | Base center | 192 / 112 / 72 | Seat on lee floor. |
| BR_SnowShelf_A | 4.75 × 0.29 × 1.71 | Base center | 192 / 112 / 72 | Seat thin rim along a bench. |
| BR_BrokenShore_A | 5.81 × 0.88 × 3.04 | Waterline | 648 / 432 / 252 | Place origin at waterline; stones sit among ice pans. |
| BR_BrokenShore_B | 5.47 × 0.83 × 2.97 | Waterline | 648 / 432 / 252 | Place origin at waterline; stones sit among ice pans. |
| BR_FireLookout_A | 3.15 × 6.41 × 2.90 | Base center | 2008 / 1990 / 1978 | Raised Cedar lookout and buried rock base. |
| BR_CreekShelter_A | 3.13 × 3.10 × 3.14 | Base center | 1966 | Cedar shell, low single-pitch roof and entry porch. |
| BR_CabinFooting_A | 3.36 × 0.64 × 2.49 | Base center | 864 | Support Cedar shell at +0.36 m. |
| BR_SummitCabin_A | 3.36 × 4.64 × 2.53 | Base center | 2768 | Stone footing, Cedar shell, gable and stovepipe. |
| BR_WeatherStation_A | 4.06 × 3.58 × 2.50 | Base center | 2846 | Cedar instrument hut and freestanding sensor mast. |
| BR_HollowGround_A | 20.10 × 0.50 × 13.45 | Base center | 2556 | Sample-only old snow ground. |
| BR_RidgeToHollow | 20.10 × 4.97 × 13.45 | Patch datum | 19596 / 9722 / 5672 | Sample; Cedar trail sign is the scale witness. |
