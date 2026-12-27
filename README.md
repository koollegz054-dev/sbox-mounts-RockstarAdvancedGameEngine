# RAGE mounts: GTA IV and Red Dead Redemption

Mounts weapons, vehicles, characters, sounds, cutscenes and the whole open-world map from your own installed copies of Grand
Theft Auto IV (`gtaiv`) and Red Dead Redemption for PC (`rdr1`). Files are read in place. Nothing from either game is included here,
copied or changed, and archive keys are found in your own game executable, never stored.

The maps come in around you as you move, and go again behind you. Cars, wagons, stagecoaches and horses can be driven and ridden,
and traffic and people can be switched on. There's no mission logic.

## Disclaimer

This is an unofficial, fan-made project. It is not affiliated with, endorsed by,
sponsored by or approved by Rockstar Games, Take-Two Interactive, or any of their
subsidiaries. It is also not an official project of Facepunch Studios.

Grand Theft Auto, Grand Theft Auto IV, Red Dead Redemption, Rockstar Games and all
related names, logos, characters and content are trademarks or copyrights of
Take-Two Interactive Software, Inc. and its subsidiaries. They are used here only to
say which games this project support.

## Supported games

RAGE is the Rockstar Advanced Game Engine, which Rockstar's games have run on since 2006. Two of them work so far:

| Game | Mount | Support |
| --- | --- | --- |
| Grand Theft Auto IV (PC) | `gtaiv` | Supported |
| Red Dead Redemption (PC) | `rdr1` | Supported |
| Grand Theft Auto V | | Planned |
| Red Dead Redemption 2 | | Planned |

Nothing for the planned ones is in here yet, so having them installed doesn't add anything.

## Status

This is version 25. The RAGE page says so, and the console says `v25 mounted in` for each game, when it's the one running.
"Checked" below means your own files were put together by this code and drawn outside s&box, and looked right. "Simulated"
means it ran in a small stand-in for s&box with the real map's ground and walls. Cutscenes and the player controller have worked in s&box
since version 18, and the maps since 19. Vehicles, horses, traffic and people came in version 20. Working weapons came in version 21, and
each game's sky, light, haze, minimap, voices and engine sounds in version 22. Version 23 brought the detailed map in on time and put GTA IV's traffic on the streets.
Version 24 made the picture as bright as the games do, gave Cochinay its snow, and has people fall over by physics.
New in version 25, and not seen in s&box yet: with a game's map open its cutscenes play right where they happen, see "Cutscenes on the map",
and nobody's forearms come off any more in the cutscenes of GTA IV's episodes.
"Drawn" means s&box's own renderer drew it here, without the rest of s&box.

| | GTA IV | RDR1 |
| --- | --- | --- |
| Map | Checked in Star Junction and five other places, for the areas whose files could be copied here: buildings, streets, shops, the skyline, and the sea. The rest of the city is read by the same code | Checked in Armadillo, Blackwater and MacFarlane's Ranch: buildings and what's in them. The ground, trees, grass and most props are in archives too big to copy here, so how they look on the map isn't checked |
| What's solid on the map | Checked against what's drawn, in two places | The same in Armadillo and Blackwater, with the ground, rocks and tree trunks |
| Cutscene cameras | Checked, cuts included | Checked against the scene's own list of cuts, and props against where the map has them, in both places of a scene that moves |
| Cutscene set | Checked. Interiors and streets, up to 600 models | Buildings and furniture checked on one scene, up to 700 models. The ground's shape and place are checked, its textures aren't |
| Cutscenes on the map | Checked with The Lost and Damned's scenes: of the 33 parts that happen on ground whose files were here, 25 have people's feet within an inch of the street. Loading, hiding and putting everything back is simulated with eight scenes, played to the end, skipped and stopped short, some with traffic and people on the spot | Checked on two scenes, and the props a third hides are where the map has them. Simulated in Armadillo, with traffic |
| Textures | Checked, including shared and parent dictionaries | Checked, including shared textures |
| Characters | Checked: outfits, faces, hats and glasses, and all three leads in the clothes they start in | Checked for John and one other: one outfit at a time, with his hat. Matched to files by naming rules. Some multiplayer and zombie ones aren't. Hair, cloth and glass are drawn by the rules in the game's own shaders. Faces are worked out from each one's own controls, checked on one, with the controls of another |
| Scene lights | Checked | Checked |
| Cutscene sound | Read on real files, each channel as loud as the file says. About 25 of 638 recordings aren't found, and may not exist | The same, and starts where the scene says. Later parts of a scene don't say, so their voices are matched to the faces. That came within a tenth of a second on the one scene that does say, and picked a clear match on two that don't |
| Blood and effects | Not done | Times, places and pictures are the game's, and wounds and puddles checked on one scene. How the particles move isn't read from the game |
| Gunshots | In the recordings | When and by which gun is the game's, and a gun's muzzle was within two inches of the flash in the one scene checked. The sound is the one the game's list has for that gun |
| Playing as someone | Checked for Niko, a woman and a biker: walking, jogging, sprinting, starting, stopping, turning round, jumping, falling, crouching, stairs and slopes. With made up ground in place of a map's | Checked for John, the same things |
| Subtitles, fades | Not done | Checked on one scene. English only |
| Other sounds | PCM and IMA ADPCM, no Vorbis | Not supported yet |
| Animations, weapons, vehicles | Read on real files, sorted by source archive | Read on real files, sorted by guessing from names |
| Holding, aiming, firing and loading weapons | Simulated with 13 weapons and bare hands, standing and crouched. The barrel stays within a twentieth of a degree of what's aimed at, and shots come as fast as the game's table says. The episodes' weapons weren't among the files copied here, and are held like the nearest one that is if theirs can't be found | Simulated with every gun, dynamite, fire bottles, tomahawks, throwing knives, a knife, a torch and bare hands, and from the saddle |
| Weapon damage and the like | The game's own table for each: damage, rate of fire, rounds, range, spread and blast | The game's files describe kinds of guns, such as "revolver", with their damage. How each gun differs from the others of its kind is in the game's program, so that's taken from what its menus say, see "Weapons" |
| Weapon sounds | Checked: shots, echoes, loading, shells, clicks, blows, bullets hitting people, explosions. Put together from the game's own recordings as its own list says | Checked, the same |
| Driving | Simulated with five vehicles, from a motorbike to a truck. Speed, grip, weight, brakes and gears are the game's own numbers for each | Simulated: a stagecoach, a wagon, a cart and a car, with real horses in harness. The game keeps no such numbers in a form that could be read here, so these are made up |
| Riding | | Simulated: every gait, jumping, rearing, getting on and off |
| Traffic and people | Simulated at Star Junction and three other places with streets above each other, up to 90 seconds: every lane is on its street, and cars knocked aside were back in theirs within fifteen seconds or left behind. Roads, lanes, traffic lights and pavements are the game's own, and so is who and what turns up where. Only the episodes' people could be checked | Simulated in Armadillo and Blackwater, the same way, on the game's own tracks and walkable ground |
| Horses' saddles and harness | | Shaped right, one set at a time. Their pictures weren't among the files that could be copied here. If they aren't found they're plain brown leather |
| Cars and their paint | Drawn with one car, painted, burnt and posed by its bones, and all 167 vehicles measured. They didn't show up in version 21, and why wasn't certain, so if one still doesn't, `rage.vehicles` in the console says how each is doing | |
| Sky, sun, haze | Drawn at morning, dusk and night. The colours for every hour and weather are the game's own, from its `timecyc.dat`, and so are the tint, contrast, saturation and gamma of the finished picture. How much light it takes in is matched by eye. The clouds' shapes aren't the game's | The same, from its `kfskyhat` files, with the formula its own shader turns light into a picture by. Cochinay, Thieves' Landing and the woods around Tall Trees have the weather the game gives them |
| Snow | | Drawn on Cochinay, where the game's own picture of the map says there is some. The ground's own textures there are only in an archive too big to check here |
| Falling over | Simulated, with a small physics of its own: shot, run over and blown up on their own and in Star Junction's traffic. Joints bend no further than in the game's own animations | Simulated, the same, in Armadillo |
| Minimap | Checked: the game's drawing of the city lines up with its own roads | Checked, the same |
| Engines, horns, doors | Checked: the game's own recordings, put together as its own list says. 145 of 167 vehicles have an engine, and the rest are boats, aircraft and trains | Hooves, breathing and wagons are the game's own. The motor car's engine wasn't found, so that's made up |
| What people say | Checked with the lines of the 43 voices that could be copied here, out of about a thousand | Checked with about 120 of the 673 voices |
| Trees and grass | Part of the map | Places checked against the ground. The plants' models are only in an archive too big to check here |

Also not done: first-person arms, and showing other people who you're playing as. Cutscenes play only for the person who
starts them.

## The maps

They're in the list of maps for a new game, under Mounts: **GTA IV** has Liberty City, and **RDR1** has New Austin, West
Elizabeth and Nuevo Paraíso. Each is the whole map at its real size and in one piece. Only what's near is in memory:

- **Levels of detail** are the games' own. Up close a building is everything it's made of, further away one simple model, and
  a whole block of those is a simpler one still. Each takes over at the distance the game's files give, and only once everything
  that replaces it is loaded, so there are no holes. RDR1's ground does the same in four sizes of square.
- **Loading** is on background threads, nearest and biggest first, with a few milliseconds of each frame to hand things to the
  graphics card. What hasn't been needed for twelve seconds is let go of. Textures and materials are shared, and go with the
  last thing that uses them.
- **Culling**: GTA IV's files have some 3,700 boxes that say what a building hides, and lists of what can't be seen from where.
  Both are used, and in the six views tried they hid up to half of what would be drawn, without changing a pixel. s&box's renderer leaves out
  what's off screen or behind something else. Interiors aren't even loaded until you're about 20 metres away.
- **What's solid** comes in 64 metre squares around everyone playing. Loose things further away stay put until someone comes back.
- **Trees and grass** in RDR1 are drawn by the graphics card from lists of places, with fewer and bigger leaves further away.

- **Haze** hides what's furthest away, as it does in both games, and nothing past it is loaded or drawn: from about 1,000 metres in Liberty
  City and 1,500 in RDR1, times "View distance" on the RAGE page. Only what stands tall shows a little further, as a shape against the sky.
- **Nothing should pop in.** Whatever keeps a street near you from being shown in detail is loaded first, and then what you're heading
  for, up to 180 metres ahead when you're driving. Parts of the map appear a few dots at a time, and what they replace goes only after
  that. Plants grow out of the ground as you come closer. `rage.fades 0` turns the dots off.
- **If loading can't keep up** all the same, the console says so once a minute, on a line starting "part of what's close by was still
  simple", with how long the reading and the rest of it took.
- **If frames take too long**, below about 40 a second, the map gets simpler a little sooner until that's better, and goes back when
  there's time again. The RAGE page says how far it's seeing.

If a map would use more of the graphics card's memory than `rage.memory` allows, it shows a little less far until it fits.
Around Star Junction, with the files that could be copied here, it used about 330 MB.

Two things take a moment the first time and are saved in s&box's cache: where GTA IV's collision is, and RDR1's water. They
hold positions and shapes only, never leave your PC, and are made again if the game changes.

### Time, weather and the minimap

The Q menu's RAGE page has "Time and weather" while a map is open: any hour of the day, whether time passes, and every weather the game's files
describe. The sky, sun, moon, haze and colours all go along, and so does what the game does to the finished picture. The maps start mid-morning in fair weather.

As long as you haven't picked a weather, some of RDR1's places have their own, as in the game: it always snows in Cochinay, it's dull around Thieves' Landing,
and the woods around Tall Trees have nights of their own. Cutscenes that happen there have it too.

While you play as somebody from either game, the game's own small map is in the bottom left corner. It turns with the camera, shows more the faster you
go, and north is marked on its edge. The page can switch it off.

### Cutscenes on the map

Start a cutscene while the map of the same game is open, and it plays in the building, street or ranch it happens in, with the real map around it.
Anywhere else, and for a scene of the other game, it still gets a stage of its own high above everything. The RAGE page has a switch for it,
"Play on the map". It works much like the games do it:

- **Where it goes.** Each part of a scene has a place on the map and everything in it is relative to that. RDR1's also has a heading that turns the people and the
  camera, but not the map. GTA IV's has one too that isn't used: its animations are turned to match the map already.
- **Loading.** The first picture waits until everything that's to be seen from there is loaded in full, whatever `rage.detail` says, and solid. From then on the map
  is kept ready around wherever the camera is in the next seven seconds, cuts included, and for the next part well before it starts.
- **What the scene takes away.** Both games list the props a scene does without, mostly because it brings its own to use or break. Those aren't drawn
  while it plays. GTA IV also lists boxes nobody else can be in, and its missions clear the area before they start a scene. So you, and any
  people, vehicles and loose things on the spot or between the camera and the actors, aren't drawn either. The rest of the street stays, and so does its traffic if you
  were near, but it's silent, as a scene has all of its own sound.
- **What the scene brings.** Some places are only there during missions, such as the ship GTA IV starts on. The episodes changed parts of the city, so their
  scenes bring those along, like the clubhouse of The Lost, and the old ones go meanwhile.
- **Afterwards** everything's back, also when you skip it, stop it or something goes wrong. Nothing was ever removed, only not drawn. You're where you were, with
  the screen dark until your surroundings are loaded again.

To start s&box right in one, on its map: `& ".\Play Cutscene.cmd" intro -Map gtaiv`.

## Weapons

In the Q menu's RAGE page, under "Weapons", choose one from the list or everything a game has. Play as someone first and they use it the way their game
does. As s&box's own player it goes in your inventory instead, with the same damage and sounds but no animations of its own. Either way
you can also pick up what you spawn from the "Weapons" tab.

| Do | GTA IV | RDR1 |
| --- | --- | --- |
| Aim | Hold right mouse | Hold right mouse |
| Fire, swing or throw | Left mouse. Without aiming they raise it, fire and lower it again | Left mouse. Without aiming they fire from the hip |
| Reload | R | R. Guns that take one round at a time can be fired before they're full |
| Choose | Mouse wheel, or 1 blunt and sharp things, 2 pistols, 3 shotguns, 4 submachine guns, 5 rifles, 6 sniper rifles, 7 launchers, 8 things to throw | The same |
| Put away, take out | 0 or H | 0 or H |
| Scope | Aim with a sniper rifle. The wheel zooms | The same |
| Dead Eye | | Caps Lock or the middle mouse button while aiming slows everything else down for up to eight seconds. It fills up again by itself. Only while nobody else is in your game |
| Sticky bombs | Throw them, then R sets them off | |
| On a horse or wagon | | Aim and fire to any side, with the game's own animations for each |

They can be used while walking, jogging and crouched, and either game's people can use the other's guns. Shots knock things about, hurt anything in s&box that can
be hurt, and frighten people and animals. A shot in the head does five times as much. Cars burn and blow up when they've had enough, and people can be shot
through their doors.

Damage is out of the hundred health s&box's player has. GTA IV's is what its `WeaponInfo.xml` says. RDR1's people have 30 health, so its figures are
scaled up to match. Its files only have figures for each kind of gun. How many rounds each holds, and how strong, fast and far-reaching the game rates it, comes from the
[Red Dead Wiki](https://reddead.fandom.com/wiki/Weapons_in_Redemption/Stats) and the [Internet Movie Firearms Database](https://www.imfdb.org/wiki/Red_Dead_Redemption),
where players have written down what the game's menus say. The table is in `Code/Core/Weapons/WeaponSpec.cs`, if you want to change any.

`rage.weapons` lists them all with their damage.

## Vehicles, horses and people

Drive, ride or meet anybody from the "Entities" and "NPCs" tabs, or anything that's already on the road. Press Use next to a seat to get in, and
again to get out. It works as s&box's own player and as whoever you're playing as.

| Do | Car | Wagon, stagecoach | Horse |
| --- | --- | --- | --- |
| Go, steer, stop | WASD. Back brakes, then reverses | WASD. They walk back slowly | WASD, where you look |
| Faster | | Hold Run to gallop | Run for a canter, tap it twice and hold for a gallop |
| Slower | | | Walk or Duck |
| Jump | Handbrake | | Jumps while moving, rears up standing |
| Reload | Horn | | |

People say something when you press Use on them, bump into them, aim at them, pull them out of their car or get in their way. In both games the lines are their own voice's.

People stroll about and stop now and then. They run when they or somebody near them gets hurt or shoved. Whoever is shot, blown up or run over goes limp and falls
wherever that sends them, as neither game has an animation of it either, and gets up again from there if they can. The dead stay for half a minute, twelve at most.
On a horse or a motorbike they fall off, and in a car they stay in their seat.

**Traffic is off until you switch it on**, in the Q menu's RAGE page under "Traffic and people", and only while one of the maps is open. **Switching it on
causes a lag spike** while it reads the roads and the first models. That isn't a crash. It goes when you switch it off, and is off again
the next time you start. "Amount" goes from a quarter to twice the usual. Everything follows the paths the games themselves have for it:

- GTA IV's drivers keep to their lane, stop at red lights and for whoever's ahead, and give way when they turn. People walk on the pavements.
- Which cars there are depends on the neighbourhood, as in the game. Up to twelve kinds are about at once, and none of them is more than a few.
- A driver who's knocked off the road goes back to it if there's a way, and gets out and walks if there isn't.
- RDR1's riders, wagons and stagecoaches follow its tracks between places. Townsfolk walk where the game says there's room to, and
  animals wander outside towns.

## If RAGE is missing

Now and then s&box drops one of its mounts while starting, when two of them are added at the same moment. If neither game is in the lists and the
console says `Couldn't add the types of mount assembly package.local.rage`, restart s&box. Nothing needs installing again.

## When memory runs out

The maps, and traffic even more, need memory your PC may be using for something else. If it runs out, the console says so once, the map lets
go of what isn't on screen, stops loading for a few seconds and then shows a little less for a minute and a half, with half the traffic.
What couldn't be loaded is tried again. If that happens often, close other programs, above all browsers, or lower `rage.detail` and `rage.memory`.

## Loading

Only what's used is loaded. A cutscene reads its models on background threads and builds a few each frame, and prepares
the next part while the current one plays. RDR1's file names are searched for the first time it's mounted, then saved in
s&box's cache, and made again if the archives change.

The console says how long each step took, on lines starting "mounted in", "indexed" and "Loaded in".

## 1. Check your installs

Needs the .NET 10 SDK or newer.

```powershell
$env:GTAIV_TEST_ROOT = "C:\Program Files (x86)\Steam\steamapps\common\Grand Theft Auto IV"
$env:RDR1_TEST_ROOT = "C:\Program Files (x86)\Steam\steamapps\common\Red Dead Redemption"
dotnet run -c Release --project tests/RageChecks.csproj -- quick > probe.txt
```

`quick` checks whether cutscenes can find the animations, actors, recordings and set they refer to, and opens a sample of
RDR1's files. Leave it out to open every GTA IV model, texture and animation as well, which takes many minutes. The output
holds only counts, names, sizes and error messages. A progress line shows which archive it's on, and results print once a
whole game has been read.

## 2. Install it

The folder has to be called `RAGE`, as s&box names the mount after it. To get it from GitHub that way, run this in any folder that's right beside `sbox-public`:

```powershell
git clone https://github.com/koollegz054-dev/sbox-mounts-RockstarAdvancedGameEngine RAGE
```

If you downloaded it as a zip instead, rename the folder that's in it to `RAGE`.

Close s&box, then double-click `Install RAGE.cmd`. That runs `Install.ps1 -Map gtaiv -As gtaiv`, which ends by opening Liberty
City with you as Niko. To choose the options yourself, run it from this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\Install.ps1
```

It looks for `sbox-public` two folders up from here, then in `Documents\Codex`, or takes `-Sbox "full path"`. It copies one file into the Sandbox addon
(the RAGE page), builds the mount into `game/mounts/RAGE`, rebuilds the menus and starts s&box. It only says
`Version 25 is installed.` after finding this version in what was built. What it showed is kept in
`game/logs/rage-install.log`.

`-Map rdr1 -As rdr1` starts in Armadillo as John instead, and `-Play` with a cutscene's name starts in that. Add `-Samples` to also copy a few files of each game, up to 150 MB each, into `rage-samples-gtaiv.zip` and
`rage-samples-rdr1.zip` in `game/logs` inside `sbox-public`: GTA IV's opening scene with its actors, and RDR1's sounds,
ground and characters. The archives they come from are too large to share whole, and with them the untested parts above can
be checked. It takes `-GtaIv` and `-Rdr1` with a full path if a game isn't in Steam's usual folder. Delete the zips
whenever you like, nothing uses them.

## 3. Use it

To walk around a map, start a new Sandbox game and pick it from the maps, under Mounts. Or double-click `Play Map.cmd`.

For the rest, press Q in a Sandbox game.

| To get | Go to |
| --- | --- |
| To a place on the map, how far you see, the time and the weather | Tool side, the tab with a sliders icon ("Settings"), then "RAGE" |
| Playing as someone, and cutscenes | Tool side, the tab with a sliders icon ("Settings"), then "RAGE" |
| Weapons | Tool side, "Settings", then "RAGE", or the "Weapons" tab to put one on the ground |
| People and animals, horses to ride among them | "NPCs" tab |
| Cars, wagons and stagecoaches | "Entities" tab |
| Traffic and people everywhere | Tool side, "Settings", then "RAGE", with a map open |
| Anything else | "Mounts" tab. Vehicles, people and animals from there come alive as well. Weapons only lie there. |

### Playing as someone

Under "Play as" choose a game, then who to be from the list under it. It starts with the ones you'd know, and typing in the
box at its top finds anyone else. They're a person of their own: s&box's player is put away while you play, along with the
physgun and hotbar, and comes back where you are when you choose Off. Health, spawning things, vehicles and noclip still work.

| Do | With |
| --- | --- |
| Walk | WASD, or a little on a gamepad's stick |
| Jog | Hold Run (Shift), or all the way on the stick |
| Sprint | Tap Run twice and hold it, or keep tapping |
| Jump | Jump. A standing jump goes up, a moving one goes far |
| Crouch | Duck (Ctrl), and again to stand up |
| Use weapons | See "Weapons" |

The animations carry them, as they do in the games, so it takes a step to get going and another to stop. A long fall ends in
a roll, or takes health. How each person walks is what their own game gives them. GTA IV's list says for everybody, and RDR1's
is by whether they're a lead, a man or a woman.

### Straight into a cutscene

Double-click `Play Cutscene.cmd` and type a name, or run it with one: `& ".\Play Cutscene.cmd" intro`. It starts s&box with
these launch options, which work on their own from `sbox-public\game`:

```powershell
.\sbox.exe +game facepunch.sandbox +rage.cutscene intro
```

It opens Sandbox on its usual map and plays the scene once you've spawned. Names are looked for in GTA IV and then RDR1, or
put `gtaiv/` or `rdr1/` in front. Like any Sandbox game started without the menu, it's one others can join.

The console works too. `rage.cutscenes` lists every name, and `rage.cutscenes intro` only those containing "intro":

| Variable | Values |
| --- | --- |
| `rage.controller` | `off`, `gtaiv`, `rdr1` |
| `rage.character` | A character's model name, or empty for the lead. The list in the Q menu sets this |
| `rage.subtitles` | `1` or `0`. RDR1 only |
| `rage.give` | A weapon to give you, such as `gtaiv/w_ak47`. `gtaiv/all` is everything that game has, and `none` takes them away. `rage.weapons` lists them |
| `rage.goto` | A place on the map that's open, such as `Blackwater`. `rage.places` lists them |
| `rage.detail` | How far away things turn into simpler ones, `0.5` to `2` times what the game does |
| `rage.sight` | How far off the haze hides everything, `0.4` to `2` times the usual |
| `rage.time`, `rage.time.passes` | The hour, `0` to `24`, or `-1` for the usual, and `1` to let time pass |
| `rage.weather` | Such as `rain`. The RAGE page lists what each game has |
| `rage.minimap`, `rage.fades` | `1` or `0` |
| `rage.vehicles` | Not a variable: says how every vehicle that's out is doing |
| `rage.memory` | Megabytes of the graphics card's memory a map may use. 1100 unless you change it |
| `rage.traffic` | `1` fills the map with traffic and people, `0` clears it. Off when you start |
| `rage.traffic.amount` | How much there is, `0.25` to `2` times the usual |
| `rage.cutscene` | A cutscene's name, or `gtaiv/name`. Empty stops it, and Jump skips |
| `rage.cutscene.onmap` | `1` plays it where it happens if that map is open, `0` always on a stage of its own |

## Not there yet

Weapons: shooting out of a car's window, taking cover, the lasso, planted machine guns and cannons, aiming that finds people by itself as on a gamepad, painting
targets in Dead Eye, and people who shoot back. There's no weapon wheel, only the wheel and the number keys.

Vehicles: boats don't float, helicopters and planes don't fly and trains don't run. Nothing dents and windows don't break, and the lights on
traffic lights don't change even though drivers obey them. Wagons can't get out of a tight corner by themselves, so back up.

On the maps: rain and snow themselves, street lamps and lit windows at night, the grass GTA IV grows by itself, doors that open, and the
changes its two episodes make to the city, other than around their cutscenes. Cutscenes don't change the time or the weather, and streets far from
you are empty in them.

Climbing and vaulting, swimming, GTA IV's subtitles and effects, and wind in the trees.

## Layout

- `Code/Core`: format readers with no s&box types, so they can be tested on their own.
- `Code/GtaIV`, `Code/Rdr1`: archives and what each game calls things.
- `Code/Mounting`: turns the shared data into s&box models, textures and sounds.
- `Code/Gameplay`: weapon, vehicle, character, cutscene and map components. `RageWorld.cs` brings the maps in, `WorldGround.cs`
  what's solid on them and `WorldPlants.cs` what grows there. `WorldAir.cs` is their sky, sun, haze and the way the picture's made, `Snow.cs` where there's snow, and `RageMinimap.cs` the small map. `RageCutscenePlayer.cs` plays cutscenes and `Clearing.cs` keeps everyone else out of them. What to show is worked out in `Code/Core/World/WorldMap.cs`. How people move is in `Code/Core/Animation/Locomotion.cs`.
  What somebody's arms do with a weapon is in `Gunplay.cs` beside it, and `RageArms.cs` turns that into shots.
  `Limbs.cs` is what a body is made of, and `Ragdoll.cs` has physics throw it about.
  `RageVehicle.cs`, `RageAnimal.cs` and `RagePerson.cs` are what you drive, ride and meet, and `RageTraffic.cs` puts them on the roads that
  `Code/Core/World/RoadMap.cs` and `WalkMap.cs` read.
- `tests`: synthetic checks, the install probe and the sample exporter.

## Credits

File layouts were learned from [FourFury](https://pypi.org/project/fourfury/) (MIT),
[SparkIV](https://github.com/ahmed605/SparkIV) (GPLv3), [CodeX.Games.RDR1](https://github.com/Foxxyyy/CodeX.Games.RDR1)
and [Magic-RDR](https://github.com/Foxxyyy/Magic-RDR). The readers here are new code. RDR1's key fingerprint and offsets
come from CodeX.Games.RDR1. The synthetic files in `tests/fixtures` were generated with FourFury's test suite.

## License and contributing

This project is open source under the [MIT License](LICENSE). You're free to use,
modify and share it, as long as you keep the copyright notice crediting
evbarile. Contributions are welcome: open an issue or a pull request.

The license covers only this project's own code. It gives no rights to anything
owned by Rockstar Games or Take-Two Interactive. The software is provided "as is",
without warranty of any kind.
