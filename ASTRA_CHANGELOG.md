# RAGE v42 · Player feedback

This release follows v41 (`aa9fac9`). The owner reported that the other v41 changes worked. This batch focuses on the outstanding reports and removes two experimental features. The earlier review is retained below as history.

**Source review only.** FIXED denotes the two requested removals that can be confirmed in source. PARTIAL identifies changes whose outcome still depends on the installed files or needs visual, audio or performance confirmation. All v42 runtime checks belong to the owner.

## Changes and player checks

### [BUG-021] FIXED · One right-hand sidearm

The split top sector activated a second gun without a matching pose. One wide sector now selects one weapon and uses the right-hand grip. Partner ammo, alternating fire, left-side placement and the second model are gone. The existing right holster remains.

**Files** `Code/Core/Hud/RedDial.cs`, `Code/Gameplay/RageArms.Dial.cs`, `Code/Gameplay/RageArms.Rose.cs`, `Code/Gameplay/RageArms.cs`, `Code/Mounting/RageRig.cs`, `tests/TrackerChecks.cs`

**Player check** Choose each owned pistol, switch away and return. Check drawing, reload, stowing and the single muzzle.

### [SUG-003] FIXED · Remove the experimental camera

The V toggle overrode the regular camera, hid the body and moved the weapon into the view. Removed that implementation and its menu hint at the owner’s request. This closes the removal request. The original feature proposal is retired.

**Files** `Code/Gameplay/RageController.cs`, `Code/Gameplay/RageArms.cs`, `Code/Mounting/RageRig.cs`, `Gamemode/addons/sandbox/Code/UI/SpawnMenu/RagePage.cs`

**Player check** Press V on foot and seated, aim normally, then use a scoped rifle. Check the character stays visible after exiting the scope.

### [BUG-009] PARTIAL · RDR2 LOD, texture selection and frame time

v41 extended the range of every placement. It could still measure a near child from the centre of a large parent. Restored supplied ranges, protected nearby children and mesh switches, and limited dictionary work per free reader. Named +hi textures get first chance. The loader caches file references and resolves numeric texture names on demand. Normal pixel eviction still applies. Cache version 3 rebuilds on first load.

**Files** `Code/Core/World/StateMap.cs`, `Code/Core/World/WorldMap.cs`, `Code/Rdr2/Rdr2World.cs`, `Code/Gameplay/RageWorld.cs`, `Code/Mounting/WorldStore.cs`, `Code/Mounting/RageGameMount.cs`, `Code/Rdr2/Rdr2Mount.cs`, `tests/TrackerChecks.cs`

**Player check** Repeat a town route with detail, weather and view distance unchanged on a warm load. Check signs, windows and wall textures at 5, 15 and 30 metres. Compare frame time and memory while travelling, including the return trip.

### [BUG-004] PARTIAL · Bloom on mounted maps

v41 used a threshold of 1.15 and strength of 0.18. The map now starts at 0.68 and 1.05, softens the transition, and adjusts the effect at night and indoors. A standalone RDR2 cutscene can create a temporary bloom volume if none exists. Engine graphics preferences still apply.

**Files** `Code/Mounting/WorldScene.cs`, `Code/Gameplay/WorldAir.cs`, `Code/Gameplay/RageCutscenePlayer.cs`

**Player check** Check lamps at dusk, bright reflections at noon and HUD sharpness across the four titles. Compare mounted and standalone cutscenes.

### [BUG-025] PARTIAL · Indoor lighting

The room lookup required a bounds entry and a single direction roof hit. The probe now checks both roof directions and requires three nearby walls in unlisted spaces. Sun, ambient light, exposure and bloom fade down inside.

**Files** `Code/Gameplay/WorldAir.cs`

**Player check** Walk into and out of a bright room, stand in a doorway, then pass under a bridge. Watch for sunlight leaking through walls and unintended exterior darkening.

### [BUG-012] PARTIAL · GTA IV pedestrian deformation

A clothing dictionary may carry different bone indices and bind transforms from its pedestrian fragment. The reader checks blend channels, remaps parts onto the fragment, and adjusts skinned positions, normals and tangents where poses differ. Pedestrians can fall back to generic pedestrian clips. Foot probes start with zero height offsets.

**Files** `Code/Core/Graphics/DrawableReader.cs`, `Code/Core/Graphics/PedParts.cs`, `Code/Mounting/ModelFactory.cs`, `Code/Core/Animation/Movement.cs`, `Code/Gameplay/RageActor.cs`, `tests/TrackerChecks.cs`

**Player check** Compare male and female pedestrians with different clothes standing, walking, turning and falling. Check the player and RDR1 as controls. Bone axis conventions are unchanged.

### [BUG-013] PARTIAL · Beard attachment and secondary motion

An outfit containing just one beard component prevented the other two from loading. Known slots now fill separately. Root or skull-only hair can inherit nearby facial skin weights before expressions are applied. Weighted secondary bones receive higher retention priority and react to hip movement and turns on foot and in scenes. This uses existing joints. It does not simulate fabric collisions or wind.

**Files** `Code/Rdr2/Faces8.cs`, `Code/Rdr2/Rdr2People.cs`, `Code/Core/Graphics/PedParts8.cs`, `Code/Mounting/Slack.cs`, `Code/Gameplay/RageActor.cs`, `Code/Gameplay/RageCutscenePlayer.cs`, `tests/TrackerChecks.cs`

**Player check** Watch the chin, lip and cheeks while speaking. Sprint, stop and turn in a coat and satchel. Check several outfits, including one without matching cloth bones.

### [BUG-014] PARTIAL · Finale visuals and timeline

The scene reader kept just one animation dictionary per section and could lose nested cue offsets. It now gathers every referenced dictionary, retains continuing clip times, isolates performer poses and clears the old section cache on reload. The selected insert has its own fade state and can use the configured animal for a single unidentified animated ped. The map’s existing weather and clock rules remain in use.

**Files** `Code/Core/Cutscenes/YasReader.cs`, `Code/Rdr2/Rdr2Scenes.cs`, `Code/Mounting/RageGameMount.cs`, `Code/Core/Cutscenes/CutsceneDescription.cs`, `Code/Core/Cutscenes/CutsceneTimeline.cs`, `Code/Gameplay/RageCutscenePlayer.cs`, `tests/TrackerChecks.cs`

**Player check** Play fin1_ext at positive and negative honor in one session. Check the animal, fades, faces, camera transitions, sky, time and return to gameplay.

### [BUG-016] PARTIAL · Finale audio regression

The mastered filename suppressed separate score playback even for the finale. fin1_ext and fin1_ext2 now request the existing mounted score. Recording seeks account for the time occupied by the selected insert. Other scenes retain the separate-score preference.

**Files** `Code/Rdr2/Rdr2Scenes.cs`

**Player check** Listen for the score, duplicated audio and dialogue sync on both sides of the insert. Check a different mastered scene for echoes.

### [BUG-017] PARTIAL · Exodus in America at Fort Mercer

The old route passed the mission even when scene lookup failed. The loader now checks cached name lists, reads cast metadata without loading audio, and ranks intro scenes by Bill’s identifiers, gate location and known names. Mission completion requires the scene player to report that it showed a scene. A missing or unloadable confrontation raises a mission failure with a diagnostic.

**Files** `Code/Gameplay/Missions/ExodusInAmerica.cs`, `Code/Rdr1/Rdr1Mount.cs`, `Code/Core/Cutscenes/RdrCutReader.cs`, `tests/TrackerChecks.cs`

**Player check** Finish the ride and approach the gate. Check the selected scene name in the console and confirm Bill appears before completion. Check Jake’s farewell still plays once.

### [SUG-001] PARTIAL · Honor feedback

The old notification drew a sign and had no sound trigger. A score change now requests a local sound once. The HUD searches mounted UI dictionaries for matching icons. Unrecognized assets fall back to a sign and an available menu sound. The console reports fallback use. Native names still need confirmation.

**Files** `Code/Gameplay/RageSystem.cs`, `Code/Gameplay/HudSkin.cs`, `Code/Gameplay/RageArms.Screen.cs`, `Code/Core/Hud/RedDial.cs`, `Code/Rdr2/Rdr2Mount.cs`, `tests/TrackerChecks.cs`

**Player check** Greet and lose honor separately. Verify the icon and sound, no repeats on redraw and no new feedback at a clamped score. Check the console for missing assets.

## Release and checklist

- The installer, menu and four mount messages use version 42. Release files are `Install.ps1`, `Gamemode/addons/sandbox/Code/UI/SpawnMenu/RagePage.cs`, `Code/GtaIV/Gta4Mount.cs`, `Code/GtaV/Gta5Mount.cs`, `Code/Rdr1/Rdr1Mount.cs`, `Code/Rdr2/Rdr2Mount.cs`, `README.md`, `ASTRA_CHANGELOG.md`.
- `tests/TrackerChecks.cs` includes six new synthetic cases for close LOD transitions, clothing bind poses, cloth bone selection, insert timing, scene selection and honor icons. Beard and sidearm cases were updated. Rendering, audio output, map performance and full mission playback still require manual checks.
- **Build and test results** are unavailable. No build, automated test command, installation, game session, screenshot or performance capture was run for this batch.
- **Further review** should cover actual NPC bind poses, beard and garment weights, missing native honor names, the Fort Mercer scene on each release, finale timing and score, bloom intensity and room detection. No archive reader, decoder, shader, bone axis, Expressions8 or Cloth7 changes are included. [SUG-002] remains deferred.

---

# Historical v41 review · Based on v40 Missionsplinter

The entries below describe the previous release. The v42 entries above supersede its camera, weapon wheel and other revised behavior.

**Source review only.** No compilation, automated tests, game launch, screenshots or live performance measurements were performed. Testing is reserved for the owner. All player checks below are pending.

The starting point is the supplied v40 Missionsplinter source, recorded separately as `f01061c` on top of v39 (`6164d2c`). The baseline includes the author's existing changes to `Code/Rdr2/Rpf8Store.cs` and `Assets/shaders/rage_layers.shader`. The tracker changes leave archive readers, decoders, bone coordinate conversions, Expressions8 and Cloth7 untouched. The distributable retains the repository versions of the two local setup stubs.

## Review status

- **FIXED** means a specific source defect was addressed. Runtime confirmation is still pending.
- **PARTIAL** means the change covers part of the issue or relies on a heuristic or unverified file convention.
- **DEFERRED** means no implementation is included for that item.

The revision covers 28 bug reports and three suggestions. Start with impacts, texture promotion, invisible collision and the mission sequence. Keep detail, weather, camera route and graphics settings constant when comparing performance.

## Regression coverage

`tests/CoreChecks.cs` registers the seven cases in `tests/TrackerChecks.cs`. They cover the impact correction limits, valid texture areas, beard fallback and duplicate prevention, epilogue group selection, GTA IV section clocks, RDR1 time and weather, and RDR2 holster directions. The remaining checks are manual. The checklist's requested automated case for every ticket is incomplete.

**Test result**  
Unrun by request. There is no pass or fail output. The project is an executable check harness. The command that runs its assertions is `dotnet run --project tests/RageChecks.csproj`. A successful build or `dotnet test` alone does not establish that the console checks executed. No installed game is required for the synthetic cases.

`README.md` contains the controls, audio fallback and remaining gameplay limitations. The per-ticket lists below cover the code and shaders in the revision relative to the v40 baseline.

## Bug reports

### [BUG-003] FIXED · GTA IV impact recovery

A wheel cast starting under a thin road can miss it. GTA IV enables continuous collision detection and briefly probes above compressed tires after a hard hit. Correction needs two or more contacts covering at least half the wheels, caps at eight inches per physics step and removes downward speed.

**Files**  
`Code/Gameplay/RageVehicle.cs`, `Code/Core/Driving/CarHandling.cs`

**Player check**  
Hit a wall at speed, land on sloped pavement, then climb a curb normally. Check for tunneling, popping and changes in the other titles.

### [BUG-009] PARTIAL · RDR2 texture promotion and LOD

The world reader skipped split and shared texture sources. It now checks +hi, texture-name and parent dictionaries, compares areas and falls back if a pixel stream fails. Size indexes retain dimensions. Existing file and GPU caches still own the pixels. RDR2 alone gets larger near-detail thresholds. Its old map cache is invalidated.

**Files**  
`Code/Rdr2/Rdr2World.cs`, `Code/Rdr2/Rdr2People.cs`, `Code/Core/World/StateMap.cs`, `Code/Core/Graphics/RageModel.cs`, `Code/Mounting/RageGameMount.cs`, `Code/Mounting/WorldStore.cs`

**Player check**  
Approach a sign, turn away, return, then traverse a town quickly. Inspect sharpness at walking distance, memory after returning and any missing textures or stalls. The finer detail can cost VRAM.

### [BUG-002] PARTIAL · GTA IV sidewalk props

An unrelated dictionary could win over a standalone drawable. Prefer WDR and WFT files, provide distance for missing bounds metadata and skip prop collision when no drawable source exists. A corrupt or incomplete dictionary can still fail to render.

**Files**  
`Code/GtaIV/Gta4World.cs`, `Code/Core/World/CityMap.cs`

**Player check**  
Walk into hydrants, bins, benches and poles. Compare their outlines and collision from both sides, then return after streaming the street out.

### [BUG-004] PARTIAL · Post-processing

The world scene lacked bloom, ambient occlusion and vignette components. Added modest defaults. Original per-mission timecycle post-processing stacks remain incomplete.

**Files**  
`Code/Mounting/WorldScene.cs`

**Player check**  
Compare daylight, neon signs, interiors and night skies on all four maps. Watch for clipped highlights or dark edges.

### [BUG-008] PARTIAL · Los Santos streaming

Collision requests scanned the whole city for every square. Index prop centers once, reuse the previous visibility list and group shared drawable reads on demand. Standalone models avoid the batch lookup. The index trades some RAM for fewer repeated scans. No GTA V distance or density setting was reduced.

**Files**  
`Code/GtaV/Gta5World.cs`, `Code/Rdr2/Rdr2World.cs`, `Code/Mounting/RageGameMount.cs`, `Code/Core/World/WorldMap.cs`, `Code/Gameplay/RageWorld.cs`

**Player check**  
Repeat the same downtown and Vinewood route at the same detail settings. Compare frame times, memory, collisions at tile edges and missing roads. Performance has not been measured.

### [BUG-012] PARTIAL · GTA IV pedestrians

Dictionary clothing could lose skinning when its skeleton was in the fragment. Supply the external skeleton during GTA IV mesh decoding and give each actor its own mutable pose. Bone axes are unchanged.

**Files**  
`Code/Core/Graphics/DrawableReader.cs`, `Code/Mounting/ModelFactory.cs`, `Code/Mounting/RageRig.cs`, `Code/Gameplay/RageActor.cs`, `Code/Gameplay/RageBody.cs`

**Player check**  
Place two pedestrians sharing a model. Have them walk, idle and turn separately. Inspect shoulders and hips, and check a mounted rider and a vehicle.

### [BUG-013] PARTIAL · Arthur’s beard and secondary movement

An outfit with alternate tint could receive duplicate facial pieces. Recognize known beard drawables, preserve valid weights and use the head for unmatched beard tags. Secondary roots get a small damped response to movement. Full cloth and facial constraints remain open.

**Files**  
`Code/Rdr2/Faces8.cs`, `Code/Rdr2/Rdr2People.cs`, `Code/Core/Graphics/PedParts8.cs`, `Code/Core/Graphics/RageModel.cs`, `Code/Mounting/Slack.cs`

**Player check**  
Compare Arthur at rest, running, stopping and speaking. Check jaw alignment, hair, coat and satchel including after outfit changes.

### [BUG-014] PARTIAL · RDR2 finale

The existing inserts lacked honor selection. Choose one by local honor, resolve its animal hash, clear the old recording cache and retain the mission hour if special weather is missing. Both original ending sections can still play.

**Files**  
`Code/Rdr2/Rdr2Scenes.cs`, `Code/Rdr2/Rdr2World.cs`, `Code/Gameplay/RageSystem.cs`, `Code/Gameplay/WorldAir.cs`, `Code/Mounting/WorldScene.cs`

**Player check**  
Start fin1_ext once at +4 and once at -4. Check for exactly one corresponding insert, dawn, weather and a clean return to the map.

### [BUG-017] PARTIAL · Exodus in America

The gate always requested the warning scene. Play it at the stop and look up the confrontation by cast, preferring intro01_cs03. If no matching cast is found the numbered fallback needs confirmation. A missing scene logs a warning and leaves mission completion possible.

**Files**  
`Code/Gameplay/Missions/ExodusInAmerica.cs`

**Player check**  
Stop near Jake, then approach the gate. Check that the warning never repeats, Bill appears and control returns after playback and after a skip.

### [BUG-018] PARTIAL · Story-state selection

Earlier and later map pieces coexisted. Match paired GTA IV placement names and RDR1 sectors, switch selected GTA V visual and collision groups, and prefer available RDR2 epilogue stages across placements, vegetation and ground. These are named rules. Full scripted final states and honor-specific world changes remain unverified.

**Files**  
`Code/GtaIV/Gta4World.cs`, `Code/GtaV/Gta5World.cs`, `Code/Rdr1/Rdr1World.cs`, `Code/Rdr2/Rdr2World.cs`, `Code/Rdr2/Start8.cs`

**Player check**  
Revisit each city, bridges, the farm, FIB building, Beecher’s Hope, the mansion and Horseshoe Overlook. Check for duplicate geometry, invisible collision, missing foliage and changes in North Yankton or Guarma.

### [BUG-019] PARTIAL · Civilian reactions

Civilian gun choice and retaliation depended on the original temperament alone. Each eligible civilian rolls once. Fighters can change target on damage. Tagged mission characters retain their scripted choices.

**Files**  
`Code/Gameplay/RagePerson.Fight.cs`, `Code/Gameplay/RagePerson.cs`, `Code/Gameplay/Missions/RageMission.cs`, `Code/Gameplay/RageSystem.cs`, `Gamemode/addons/sandbox/Code/UI/SpawnMenu/RagePage.cs`

**Player check**  
Set rage.civilian.odds to 0, 1 and 6 with fresh groups. Check retreat, retaliation, police and mission companions.

### [BUG-021] PARTIAL · RDR2 sidearms

The wheel collapsed both holsters into one choice. Added three selectors, a second weapon model and independent ammo and reload state. Two distinct owned pistols are required. The pose still uses a shared upper-body animation.

**Files**  
`Code/Core/Hud/RedDial.cs`, `Code/Gameplay/RageArms.cs`, `Code/Gameplay/RageArms.Dial.cs`, `Code/Gameplay/RageArms.Rose.cs`

**Player check**  
Try one gun, then two. Select left, right and pair, alternate shots, empty one, reload and switch to a rifle. Check wheel labels, ammunition and the other games’ wheels.

### [BUG-025] PARTIAL · Indoor lighting

Global outdoor lighting persisted indoors. Room bounds and a roof trace drive sun, exposure and ambient fades. Nearby lamps can stay lit in daytime and up to four selected lights can cast indoor shadows. RDR1 room identification relies on sector names.

**Files**  
`Code/Core/World/FrontierMap.cs`, `Code/Gameplay/WorldAir.cs`, `Code/Gameplay/WorldLamps.cs`

**Player check**  
Walk through several doorways at noon and night. Look for leaks, flashing or outdoor dimming under overhangs. Check that outside exposure returns.

### [BUG-026] PARTIAL · RDR1 saddle alignment

Rider animation roots were used without an explicit pelvis target. Anchor player and NPC hips to the animated horse spine, with a height and pose fallback. The saddle adjustment is specific to RDR1.

**Files**  
`Code/Gameplay/RageAnimal.cs`, `Code/Mounting/RageRig.cs`, `Code/Gameplay/RageActor.cs`, `Code/Gameplay/RageBody.cs`

**Player check**  
Mount as John beside an NPC rider. Walk, trot, gallop, jump and dismount. Inspect both riders and repeat on a second horse.

### [BUG-001] PARTIAL · Star Junction billboards

Close sign materials could carry their image on an emissive or animated sampler. Prefer that image, enable glow and fall back to diffuse. Animation timing remains unresolved.

**Files**  
`Code/Core/Graphics/DrawableReader.cs`, `Code/Core/Graphics/RageModel.cs`, `Code/Mounting/ModelFactory.cs`

**Player check**  
Approach signs at night and in daylight, then back away through the LOD boundary. Check for a black close-up or overbright ordinary signs.

### [BUG-005] PARTIAL · Blackwater color

Ordinary opaque building materials could discard painted vertex color. Sample RDR1 scenery for strongly colored vertices, keeping paint without treating lighting alpha as opacity. Some material types still require identification.

**Files**  
`Code/Mounting/ModelFactory.cs`

**Player check**  
Inspect facades, white trim, foliage and glass in Blackwater and another town under matching light.

### [BUG-006] FIXED · Character menu outside mounted maps

Visibility depended on a hidden child ticking. Read the controller directly, clear stale choices on game changes and use the known list until indexing supplies prefabs.

**Files**  
`Gamemode/addons/sandbox/Code/UI/SpawnMenu/RagePage.cs`

**Player check**  
On Flatgrass select each game before and after indexing. Choose Franklin, Michael or Jack, switch titles and reopen the menu.

### [BUG-007] FIXED · Distance fog

Fog used the haze color alone. Blend in the current horizon and zenith and refresh the dome sooner on large color changes.

**Files**  
`Code/Gameplay/WorldAir.cs`

**Player check**  
Advance time through dusk and dawn while watching distant buildings and the horizon. Repeat during a weather transition.

### [BUG-011] PARTIAL · Arthur’s hair brightness

Hair was treated as metallic and darkened by repeated occlusion. Select a separate RDR2-only shading branch with a floor on occlusion.

**Files**  
`Assets/shaders/rage.shader`, `Code/Mounting/ModelFactory.cs`

**Player check**  
Compare eyebrows, beard and scalp in sun, shadow and interiors. Check GTA V hair still uses its previous response.

### [BUG-015] PARTIAL · RDR2 hair response

The fixed roughness ignored surface variation. Use the surface channel and allow limited movement on secondary roots. This remains an approximation of native strands.

**Files**  
`Assets/shaders/rage.shader`, `Code/Mounting/ModelFactory.cs`, `Code/Mounting/Slack.cs`

**Player check**  
Turn several characters into and away from the light, then run and stop. Check for flicker or exaggerated motion.

### [BUG-016] PARTIAL · Doubled scene audio

A second layer could be mixed over a mastered recording. Skip that layer by default for mastered files. The suffix alone cannot identify dialogue-only masters. Set rage.cutscene.separatescore to 1 and replay if the score is absent.

**Files**  
`Code/Rdr2/Rdr2Scenes.cs`, `Code/Gameplay/RageSystem.cs`

**Player check**  
Play, skip and replay a mastered scene. Listen for a single synchronized track and intact dialogue. Check a dialogue-only master as well.

### [BUG-020] PARTIAL · Cutscene clock and weather

Some readers ignored optional clock and weather fields. Recognize known text tags and candidate binary header names, apply available overrides independently and restore the running clock on exit. Script-only timings remain unsupported.

**Files**  
`Code/Core/Cutscenes/Cut7Reader.cs`, `Code/Core/Cutscenes/CutsceneDescription.cs`, `Code/Core/Cutscenes/GtaCutReader.cs`, `Code/Core/Cutscenes/RdrCutReader.cs`, `Code/Mounting/RageGameMount.cs`, `Code/Rdr2/Rdr2World.cs`, `Code/Gameplay/WorldAir.cs`

**Player check**  
Choose a conflicting manual time and weather. Start a clock-only, weather-only and combined scene. Finish and skip each, then check restoration and time passage.

### [BUG-022] PARTIAL · Holstered revolvers

Capturing the hand mid-draw left the grip floating. Preserve named holster sockets and use a pelvis-relative fallback with the barrel down. Fit still depends on the outfit.

**Files**  
`Code/Gameplay/RageArms.cs`, `Code/Mounting/RageRig.cs`, `Code/Core/Graphics/PedParts8.cs`

**Player check**  
Holster and draw on Arthur and John, walk, crouch and turn. Inspect grip height and clipping.

### [BUG-023] PARTIAL · RDR1 draw and stow

Exact clip suffixes missed generic holsters. Fall back to base files and allow crouching variants to use standing strokes. Missing source clips cannot play.

**Files**  
`Code/Core/Animation/ArmSet.cs`

**Player check**  
Draw and stow revolvers and long guns standing and crouched. Check visibility at hand contact and weapon swaps.

### [BUG-024] PARTIAL · John’s head motion

Firing clips could contribute excessive head and neck movement. Dampen their contribution during RDR1 player firing only. Separate impact reactions remain enabled.

**Files**  
`Code/Gameplay/RageArms.cs`, `Code/Mounting/RageRig.cs`

**Player check**  
Fire as John with no opponents present, then take incoming fire. Compare idle, recoil and genuine hit reactions.

### [BUG-028] FIXED · Horse spawner

RDR1 horse models were indexed without a dedicated action. The menu requests an available horse on level ground ahead of the local player.

**Files**  
`Gamemode/addons/sandbox/Code/UI/SpawnMenu/RagePage.cs`, `Code/Gameplay/RageSystem.cs`

**Player check**  
Try the button as an RDR1 character and on an RDR1 map. Check clear ground, blocked ground, mounting and dismounting.

### [BUG-010] PARTIAL · Combat speech variety

A small pool and a fixed search order favored early lines. Rotate situation selection, request up to nine clips, deduplicate the pool and avoid immediate repeats where possible. Voices with limited recordings remain limited.

**Files**  
`Code/Gameplay/LeadVoice.cs`

**Player check**  
Trigger repeated comparable combat events on each lead. Listen for variety, pauses and missing clips.

### [BUG-027] PARTIAL · Cutscene hats

An actor without an explicit outfit could miss close-up processing. Recognize the scene actor, use top geometry and exempt close character or hat textures from the small-device cap.

**Files**  
`Code/Mounting/ModelFactory.cs`, `Code/Mounting/RageGameMount.cs`, `Code/Rdr2/Rdr2People.cs`

**Player check**  
Compare hat close-ups in all four titles with matching normal gameplay and monitor memory on smaller GPUs.

## Suggestions

### [SUG-001] PARTIAL · Local RDR2 honor

Saved honor starts at +4 and ranges from -8 to +8. The Q page and right-side notifications use the local value. Greetings or follow requests have a 60-second per-person cooldown. Killing a character who fired at the local player is exempt. Multiplayer synchronization is outside this pass.

**Files**  
`Code/Gameplay/RageSystem.cs`, `Code/Gameplay/RagePerson.cs`, `Code/Gameplay/RagePerson.Fight.cs`, `Code/Gameplay/PersonArms.cs`, `Code/Gameplay/RageArms.Screen.cs`, `Gamemode/addons/sandbox/Code/UI/SpawnMenu/RagePage.cs`, `Code/Rdr2/Rdr2Scenes.cs`

**Player check**  
Try greeting, requesting and dismissing a follower, killing a passive NPC and defending against an active shooter. Check the meter and both finale branches.

### [SUG-002] DEFERRED · Designated NPCs

The population tables list roles without reliable per-character spawn points. A native scenario reader and stable placement identities are still needed. No invented shopkeeper or guard coordinates were added.

**Files**  
No source changes.

**Player check**  
When native placements are available, visit a shop and a guard post, leave and reload. Check for a single non-story character at each point.

### [SUG-003] PARTIAL · First-person camera

V toggles a head or neck camera with smoothing, aim transition and weapon repositioning in GTA V and RDR2. Seat views depend on the vehicles and horses already supported. There are no dedicated arms, calibrated per-weapon sights or new native vehicles.

**Files**  
`Code/Gameplay/RageController.cs`, `Code/Gameplay/RageArms.cs`, `Code/Mounting/RageRig.cs`, `Gamemode/addons/sandbox/Code/UI/SpawnMenu/RagePage.cs`

**Player check**  
Toggle V on foot, sprint, aim, reload, scope and switch back. Enter and leave a supported seat. Check body visibility and camera restoration.

## Claude handoff

Review the RDR2-only hair shader branch under different skies, Blackwater paint and material alpha, Star Junction animated surfaces, bloom and the indoor light transitions. Inspect GTA IV skin weights and bind poses before changing any bone axes. Compare RDR2 beard tags, holster sockets, left-hand pose and secondary motion with the original game data. Confirm RDR1 saddle height and draw clips by rig. Review the named late-story groups against actual mission state data before treating any map as a complete epilogue. Full scenario placement support remains open.
