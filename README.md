# RAGE mounts: GTA IV, Red Dead Redemption, GTA V and Red Dead Redemption 2

Mounts weapons, vehicles, characters, sounds, cutscenes and the whole open-world map from your own installed copies of Grand
Theft Auto IV (`gtaiv`), Red Dead Redemption for PC (`rdr1`), GTA V Enhanced (`gtav`, without its vehicles so far) and Red Dead Redemption 2 (`rdr2`, with nobody living on its map so far). Files are read in place. Nothing from any of the games is included here,
copied or changed, and archive keys are found in your own game executable, never stored. GTA V and Red Dead Redemption 2 each need one more file for that, see their own parts.

The maps come in around you as you move, and go again behind you. Cars, wagons, stagecoaches and horses can be driven and ridden,
traffic and people can be switched on, and the law comes after you the way each game's does. Four missions can be played, see "Missions". Nothing starts one but you.

**Version 42, Missionsplinter.** The [review log](ASTRA_CHANGELOG.md) covers the changes, remaining gaps, and checks awaiting player testing.

- GTA V and RDR2 use the standard third-person camera. Sniper scopes still work through the normal aiming controls.
- RDR2 has one sidearm slot at the top of the wheel. It equips a single gun in the right hand.
- Under **Q → RAGE**, select RDR1 for **Spawn RDR1 horse**. Face a clear patch of ground. In RDR2 this page displays local honor. Use **Run + Use** to ask a civilian to follow you or dismiss them.
- The armed civilian setting is one in six by default. Set `rage.civilian.odds` to `0` to disable this for newly encountered civilians.

## Disclaimer

This is an unofficial, fan-made project. It is not affiliated with, endorsed by,
sponsored by or approved by Rockstar Games, Take-Two Interactive, or any of their
subsidiaries. It is also not an official project of Facepunch Studios.

Grand Theft Auto, Grand Theft Auto IV, Grand Theft Auto V, Red Dead Redemption, Red Dead Redemption 2, Rockstar Games and all
related names, logos, characters and content are trademarks or copyrights of
Take-Two Interactive Software, Inc. and its subsidiaries. They are used here only to
say which games this project supports.

## Supported games

RAGE is the Rockstar Advanced Game Engine, which Rockstar's games have run on since 2006. Four of them work so far, the third without its vehicles and the fourth without its map:

| Game | Mount | Support |
| --- | --- | --- |
| Grand Theft Auto IV (PC) | `gtaiv` | Supported |
| Red Dead Redemption (PC) | `rdr1` | Supported |
| Grand Theft Auto V Enhanced (PC) | `gtav` | Cutscenes, weapons, playing as someone and the whole map. No vehicles or missions yet |
| Red Dead Redemption 2 (PC) | `rdr2` | Its map with Guarma, cutscenes, weapons, playing as someone. No people about, vehicles or missions yet |

The older GTA V, now called Legacy, isn't read yet.

## Status

The RAGE page should show version 42 and each mounted game should print `v42 mounted in` in the console.
"Checked" below means your own files were put together by this code and drawn outside s&box, and looked right. "Simulated"
means it ran in a small stand-in for s&box with the real map's ground and walls. Cutscenes and the player controller have worked in s&box
since version 18, and the maps since 19. Vehicles, horses, traffic and people came in version 20. Working weapons came in version 21, and
each game's sky, light, haze, minimap, voices and engine sounds in version 22. Version 23 brought the detailed map in on time and put GTA IV's traffic on the streets.
Version 24 made the picture as bright as the games do, gave Cochinay its snow, and has people fall over by physics.
With version 25 and a game's map open its cutscenes play right where they happen, see "Cutscenes on the map".
Version 26 had GTA IV's first mission.
Version 27 had three more missions, the jingle for passing one, both games' wanted systems, people who fight back, and maps that leave more memory free.
Version 28 was the same, but s&box no longer dropped it while starting.
Version 29 brought taking cover, Red Dead's own Dead Eye with its marks and sounds, Liberty City's lamps and lit signs, doors that open in both games,
the music that was missing from Red Dead's first and last cutscenes, its credits, and its real beginning on the ship in front of Exodus in America. In s&box that beginning stopped as soon as its song should have started, and with it the whole mission.
Version 30 fixed that, and brought GTA IV's weapon icon with its ammunition in the corner, Red Dead's weapon wheel and ammunition counter, and John, Jack and Niko speaking up in a fight.
Version 31 had both maps take far less of the processor's time while you move, see "Speed" below.
New in version 32, and only simulated so far: GTA V, see its own part right below the table. Version 33 had its people take cover too.
Version 34 went after what made the game stand still for a moment, on both maps, as GTA V's people and in their cutscenes, see "When it stands still". It also brought GTA V's weapon wheel and what its three
leads say in a fight, the rest of the sound Trevor's ability has, and hair that isn't grey.
Version 35 had GTA V's people no longer wring their backs with a gun: not when they go from one to another, not when they shoot on the run or load on the run, and not when they come out of a scope.
Its guns now find their animations by the game's own list of where to look, those from its updates included, such as the Bullpup Rifle and the Musket. A minigun no longer has you looking at the sky within seconds.
Version 36 brought Los Santos and all of San Andreas around it: the city, the country, the sky, the haze, the grass and people in the streets, see "The map of GTA V". It hasn't been tried in s&box yet. All maps
now take a third less memory for their models, and give back what s&box used to hold on to, see "When memory runs out". GTA IV's and RDR1's maps go through the same new code, and haven't been tried again since.
Version 37 brought North Yankton, as it is in the prologue and as it is in Bury the Hatchet, see "North Yankton". Some 60 things in Los Santos that couldn't be seen but were in the way are gone.
Version 40 introduced the Five States and Guarma. Version 42 changes how the map streams nearby models and textures, and how the finale loads its clips and sound. The first load rebuilds the RDR2 map cache. Compare the same route on the next load with the same settings. Earlier testing notes below describe previous versions.
Version 39 was all in the same game: music in its cutscenes, Arthur's and John's beards, hair and hands, how alive they look, and clean marks in Dead Eye. New in version 38 was that game itself, without its map, see its own part. Whoever you play as has their own game's display of how they are instead of s&box's health bar, see "How you are".
The maps take less of the processor's time again, and what's loaded on the way is handed over in smaller pieces. After installing, Sandbox opens on Flatgrass, and `Open sbox.cmd` opens s&box at its menu with no map at all.
"Drawn" means s&box's own renderer drew it here, without the rest of s&box.

| | GTA IV | RDR1 |
| --- | --- | --- |
| Map | Checked in Star Junction and five other places, for the areas whose files could be copied here: buildings, streets, shops, the skyline, and the sea. The rest of the city is read by the same code | Checked in Armadillo, Blackwater and MacFarlane's Ranch: buildings and what's in them. The ground, trees, grass and most props are in archives too big to copy here, so how they look on the map isn't checked |
| What's solid on the map | Checked against what's drawn, in two places | The same in Armadillo and Blackwater, with the ground, rocks and tree trunks |
| Cutscene cameras | Checked, cuts included | Checked against the scene's own list of cuts, and props against where the map has them, in both places of a scene that moves |
| Cutscene set | Checked. Interiors and streets, up to 600 models | Buildings and furniture checked on one scene, up to 700 models. The ground's shape and place are checked, its textures aren't |
| Cutscenes on the map | Checked with The Lost and Damned's scenes: of the 33 parts that happen on ground whose files were here, 25 have people's feet within an inch of the street. Loading, hiding and putting everything back is simulated with eight scenes, played to the end, skipped and stopped short, some with traffic and people on the spot | Checked on two scenes, and the props a third hides are where the map has them. Simulated in Armadillo, with traffic |
| Missions | Three, each simulated from start to end by driving the real route with the car's own physics. The places, times, texts and order are from the game's own scripts and files. Their cutscenes, the people in them and the recordings of what's said are in archives too big to copy here, so others stood in for those | One, simulated the same way on horseback. Its recordings and its jingle are in an archive too big to copy here. If they aren't found, what's said is only written down |
| Wanted system | Simulated: one star with an arrest, three stars on foot, hiding, and getting away in a car. How wide each circle is comes from the game's program. How much each deed counts is judged by eye | Simulated: a witness who tells, is stopped or is paid off, lawmen, a posse and getting away. Prices are from the game's own scripts |
| People who fight | Simulated with fists and guns, in both | The same. Lawmen's own models are in an archive too big to copy here, so others stood in for them |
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
| Doors | Simulated by walking and running through six kinds, two of them garage doors. Which things are doors is in the game's own list | The code is the same, and picks them by name, about 480 of them. None of their models could be copied here, so how they're hung is worked out from their size and hasn't been seen. The console says once for each kind what it took it for |
| Lamps, signs, lit windows | Checked: where each light is, its colour, how far it reaches and by which hours it's on are the game's own. How strong it looks is judged by eye | Not done outside cutscenes |
| Taking cover | Simulated with a pistol, a rifle and bare hands along real walls, and the poses drawn | The same with a revolver |
| Dead Eye | Not in this game | Simulated: marks on three people and a fourth added while sweeping past, all shot. How long it lasts and what fills it are the game's own numbers, and its sounds, marks and colours are its own |
| Weapon icon, wheel and counter | Drawn with 16 weapons. The icons, the figures and where they go are the game's own. The episodes' weapons weren't among the files copied here, and show their name if they've no icon | Drawn: the wheel's parts, its weapons, the letters and where all of it goes are the game's own. How big the pictures of the weapons are is judged by eye, and thrown ones, knives and scoped rifles weren't among the files copied here |
| What the leads say in a fight | Simulated: what they'd say and when, by the game's own names for it. The recordings are in an archive too big to copy here, so they haven't been heard | The same, for John and Jack |
| Music in cutscenes | In the recordings | Which song goes with which cutscene and from when is from the game's scripts. The songs themselves are in an archive too big to copy here, so they haven't been heard. The credits were read from the game's own screen for them and drawn. When the titles at the start come up is a guess |
| Engines, horns, doors | Checked: the game's own recordings, put together as its own list says. 145 of 167 vehicles have an engine, and the rest are boats, aircraft and trains | Hooves, breathing and wagons are the game's own. The motor car's engine wasn't found, so that's made up |
| What people say | Checked with the lines of the 43 voices that could be copied here, out of about a thousand | Checked with about 120 of the 673 voices |
| Trees and grass | Part of the map | Places checked against the ground. The plants' models are only in an archive too big to check here |

Other players cannot see your mounted character selection. Cutscenes play only for the person who starts them.

## GTA V

Its map, its cutscenes, its weapons, and playing as Michael, Franklin, Trevor or anybody else in the game. It's for
**GTA V Enhanced**, the edition Steam has installed as "Grand Theft Auto V Enhanced". The game's program isn't started, and online play has nothing to do with this.

**One file is downloaded when you install.** GTA V's archives are locked with a key that's in your own `GTA5_Enhanced.exe`, and with tables that
haven't been in there for years. [CodeWalker](https://github.com/dexyfex/CodeWalker), which nearly everybody uses to open this game, has those in a file
called `magic.dat` that's no use without the key. The installer gets it (150 KB) from CodeWalker's own page on GitHub if you have the game, and
only uses it if it's exactly the file that's expected. It isn't in the zip. If the PC isn't online, put a copy of `magic.dat` beside `Install.ps1`.
Without it GTA V is left out, and the other two games work as before.

| | |
| --- | --- |
| Cutscenes | 458 of them. Five were played to different points and drawn: the right cameras and cuts, people, clothes, faces, sets and recordings. The lights are the game's own for every shot, and how strong they look is judged by eye. They play on a stage of their own, or where they happen if Los Santos is open. That last part hasn't been tried |
| Map | Drawn here in eight places, and at nine different hours and weathers. What's solid was checked in five places, and 22 people walked down Grove Street with their feet on the ground. See below |
| Weapons | 25, with the game's own damage, rate of fire, range, sounds and animations. Magazines and scopes are on them. Simulated with six kinds of gun: held, aimed, fired and loaded |
| Playing as someone | Simulated with Franklin and Trevor: walking, jogging, sprinting, jumping and crouching the way each of them does |
| Taking cover | X, as in the other two. Simulated behind a high and a low wall, with a pistol, a rifle and bare hands: waiting, looking round the end, firing blind and taking aim. The poses were drawn |
| What only they can do | Simulated for all three, see below |
| Weapon wheel and ammunition | Drawn. The pictures of all 25 weapons, which place each has, the letters, everybody's colour and the sound it opens with are the game's own. The click for the next place is a synthesizer's in the game, so that's another one of its clicks |
| What they say in a fight | Checked: every line for Michael, Franklin and Trevor was found and decoded, but how it sounds in the game hasn't been heard |

`rage.cutscene gtav/lester_1_int` plays one, or pick it on the RAGE page. Some to start with: `armenian_1_int` (the beginning, with Franklin and Lamar),
`mic_1_int`, `lester_1_int`, `franklin_1_int` and `trv_1_mcs_1_p1`.

### The weapon wheel

Hold **Tab**, point with the mouse at one of the eight parts, and let go to take that weapon out. Clockwise from the top they're pistols, submachine and machine guns, rifles, sniper rifles, fists and what's swung,
shotguns, heavy weapons, and things to throw. With arrows under the name there's more than one, and the mouse wheel goes through them. Time goes at a fifth of its speed meanwhile, if nobody else is in your game.
The part that's lit has the colour of whoever you are, and the line around the outside marks what's in your hands. On the right is how the game rates the weapon. Weapons of the other two games go with what's like them.

### Special abilities

**Caps Lock** or the middle mouse button starts it, and again stops it. The yellow bar at the bottom shows how much is left. A full one lasts 30 seconds.

| Who | What it does | What gives it back sooner |
| --- | --- | --- |
| Michael | Time goes at 0.3 of its speed, on foot | Killing somebody, twice as much with a hit in the head |
| Franklin | Time goes at 0.325 of its speed while he's driving, and the car answers quicker and holds the road better | Driving fast |
| Trevor | Nothing can hurt or kill him, and he hits twice as hard. Time goes a little slower too. On foot | Being hurt, or killing somebody |

How long it lasts, how slow things get, each one's colours and its sounds are the game's own. How fast it comes back isn't. One part of the sound as Trevor starts his comes from a synthesizer in the game
and there's no recording of it, so that rumble is made here. GTA V's own cars can't be driven here yet,
so use GTA IV's for Franklin: they're in the "Entities" tab, and in the streets of Liberty City. Whoever is from another game than the car is in it at once,
and sits the way their own game has them sit. Time only slows down while nobody else is in your game.

### The map of GTA V

It's called **los_santos** and is under GTA V in the list of maps. All of San Andreas is there, 748,000 things in one piece, with 459 interiors. The first time takes a second or two longer, while it works out what stands where
and saves that in s&box's cache.

- **Far away** is the game's own: five steps from a door handle to a crude model of a whole district, and trees that are two crossed pictures. You can see about eight kilometres.
- **Fog and haze** have the colours the game gives them for each hour and weather, those of the horizon, the sun's side of the sky and what's close by. What's far off fades into the sky that's behind it.
- **Time and weather** come from the game's timecycle, ten kinds of weather. So does the curve that turns light into colours on the screen.
- **Ground** is mixed from up to four pictures, as the game does it. Houses, benches and leaves that come in several colours have the right one.
- **Grass and wildflowers** grow where the game has them, 23 million tufts in all. Only those near you are worked out.
- **People** are the ones the game has for that part of town and that time of the day: suits downtown at noon, others at three in the morning. They keep to the game's own footpaths. Switch them on under "Traffic and people".
- **Lamps**, lit windows and signs go on at night, and there are doors.

### North Yankton

GTA V keeps it out at sea, and only two missions ever bring it in. Here it's two more maps under GTA V, as each of the two asks for other pieces of it. Which ones, what time it is and what the weather's like is from the missions' own scripts.

| Map | When | What's different |
| --- | --- | --- |
| **north_yankton_prologue** | Six in the morning, snowing | You start behind the Bobcat Security depot, which is open, with its vault. The tree by the railway still stands, and the cemetery is ready for the funeral |
| **north_yankton_bury_the_hatchet** | Ten at night, a little snow | You start at the cemetery of Ludendorff. The grave is dug open with a flashlight beside it, and the depot is boarded up |

You're Michael there unless you've picked somebody. "Go to" on the RAGE page has the town, the cemetery, the depot and the railway crossing of whichever is open. The game has no drawing of this place for the small map, so its roads are drawn
from where its traffic goes. Cutscenes of the prologue play where they happen on the first map, and those of Bury the Hatchet on the second.
Nobody lives there, as both missions send everybody home first.

### Not there yet for GTA V

Its vehicles, so its streets have no cars, police and a wanted system, missions, the lights of the city seen from far away, what people say to you other than the three leads, animals that walk, and footsteps.

## Red Dead Redemption 2

Its map, its cutscenes, its weapons, and playing as Arthur, John or anybody else in the game. The game's program isn't started, and online play has nothing to do with this.

**One file is downloaded when you install**, as for GTA V. One key is in your own `RDR2.exe`. The others are in a file called `rdr2_magic.dat` that's no use without that one, and
[ragetools](https://github.com/ragetools/openrage) has it. The installer gets it (650 KB) from ragetools' own page on GitHub if you have the game, and only uses it if it's exactly the file that's expected.
It isn't in the zip. If the PC isn't online, put a copy of `rdr2_magic.dat` beside `Install.ps1`. Without it this game is left out, and the others work as before.

| | |
| --- | --- |
| Cutscenes | 638 of them. 145 were played and drawn here, the ones whose files could be copied: people in the clothes the scene gives them, hats, faces, horses, cameras, cuts, lights, subtitles and recordings. With the map open they play where they happen, and without it there's no set around them. How strong the lights look is judged by eye |
| Cutscene music | The finale requests the separate score from the mounted game. Other mastered recordings play on their own by default. If another master contains dialogue and effects only, set `rage.cutscene.separatescore 1` and restart the scene. |
| Characters | 685 of the people in it were put together here. Everyone is a body with a dozen or two pieces on it, and wears what the game's own list has them wear. Beards, long hair and braids follow the head and the shoulders. Arthur has a short beard and John stubble and longer hair, as the game keeps those apart from their clothes. In the two scenes he dies in, `fin1_ext` and `fin1_ext2`, Arthur has the face the game has for when he's ill, and no hat. Supported coat, hair and satchel bones respond to movement and turns. Cloth collisions and wind simulation remain unsupported |
| Playing as someone | Simulated with Arthur, John, Sadie and nine others: walking, jogging, sprinting, jumping, crouching. Arthur, John and the gang each have their own walk. Sprinting takes breath, and once it's gone they jog until some is back. They look where you look, breathe, shift about while they stand, and give way when a gun kicks. The game's program works most of that out itself, so how much is judged by eye |
| Weapons | 26: seven sidearms, twelve long guns, a hunting knife, a hatchet, a machete, throwing knives, a tomahawk, dynamite and a fire bottle. Damage, rate of fire, rounds, range, sounds and animations are the game's own. What you've put away hangs at your hip or on your back, right where your hand left it. Working the lever or the bolt is borrowed from another rifle for some of them, as those animations only move what the game's own program works out the rest from |
| Weapon wheel | Drawn. Its paint, the drawings of the weapons, the letters and the sounds are the game's own |
| What they say in a fight | Checked for Arthur: every kind of line was found and decoded. John's are in an archive too big to copy here, and are found the same way. Their cries were checked for both |
| Taking cover | X, as in the others. Simulated with a pistol, a rifle and bare hands, and drawn. Nobody fires blind in this game, so they lean out to shoot |
| Dead Eye | Works as in Red Dead Redemption, see "Weapons", with this game's sounds and its own cross in red. One sound in the background of it isn't there |

`rage.cutscene rdr2/wnt1_int_wagon` plays one, or pick it on the RAGE page, where you can search. Names start with the mission's, and end in `int` for how it begins, `mcs` for what's in the middle and `ext` for how it ends.
Some to start with: `wnt1_int_wagon`, `mud1_int`, `mud4_mcs3`, `brt1_ext`, `gry1_int`, `fin1_int` and `mar8_ext`. Those with `fin` in front are the end of the story.

**The wheel.** Hold **Tab**, point with the mouse and let go. In RDR2 the entire top section selects one sidearm. Scroll over it to choose another. Drawing, firing and reloading use the selected weapon.
The mouse wheel goes through all of a kind. Time goes at a fifth of its speed meanwhile, if nobody else is in your game.

RDR2 still lacks ambient populations, native vehicles and riding, the bow, the lasso, gun cleaning and other people's voices.

### The map of Red Dead Redemption 2

Two maps under Mounts, **RDR2**: **The Five States** (`five_states`), which is all of it from Ambarino to New Austin, and **Guarma** (`guarma`). They're 6 and 7 in `Play Map.cmd`. "Go to" on the RAGE page has 28 places on the first and five on the other. It's the biggest map here by far, sixty
gigabytes of files, and it was made for much better PCs than most, so expect to turn "View distance" down. The first time takes longer, as where everything is gets worked out and saved.

| | |
| --- | --- |
| What's there | 198,000 things of 100,000 kinds, 264 interiors, and on Guarma 11,000 more. Drawn: Valentine, Saint Denis, Colter, the cliff Arthur dies on, and Guarma, from the files that could be copied. Textures that several towns share weren't all among those, so some walls were plain here |
| Ground | Up to four textures mix by what the game's files say at each corner, over a picture of what that half kilometre looks like from above. Mud, moss and snow that lie over a wall or a street as a second layer aren't there |
| Trees and grass | Seven million trees, bushes and stones and thirty million tufts, where the game has them. Only what's near is read |
| Water | Rivers and lakes are the game's own, in the colour it gives them. The sea is made here, as the game doesn't have it in a file. You can swim in the sea, the great river and Flat Iron Lake, and wade through the rest |
| Sky and fog | The game describes its air and lets its program work out the rest. That's done here too, by the hour and for 22 weathers: how blue it is, what the sun turns it into when it's low, how far you see. Near you the mist is a real volume that the sun shines through, in its own colour, if your s&box has that turned on. There's always snow falling in the west of the Grizzlies |
| World state | The loader prefers available late-story variants for selected buildings and removes the occupied Horseshoe Overlook camp. The game's full mission scripts are still missing, so some locations can show an earlier state. |
| What's solid | Checked in seven places. What it's made of, for how steps sound, is a guess by where it is, as the files only have numbers for that |
| Doors and lamps | Doors open as on the other maps. 804 kinds of things give light, by the game's hours |
| Cutscenes | Play right where they happen, by the hour and weather they ask for. For the ones that don't say, a few have it from their mission's name and the rest have what you've picked |

**The end of the story.** `fin1_ext` contains both endings. The mount chooses one spirit-animal insert from your local `rage.honor` when the scene loads. Zero and above selects the buck, below zero selects the coyote. The required scene files must be present. When honor changes, the HUD looks for a matching icon and sound in the mounted game. If those resources cannot be identified, it uses a sign and tries a menu sound. The console reports missing matches.

There's nobody about, no traffic, no animals and no minimap on it yet, and the police stay away.

## The maps

They're in the list of maps for a new game, under Mounts: **GTA IV** has Liberty City, **RDR1** has New Austin, West
Elizabeth and Nuevo Paraíso, and **GTA V** has Los Santos with the rest of San Andreas, and North Yankton twice. **RDR2** has the five states, and Guarma. Each is the whole map at its real size and in one piece. Only what's near is in memory:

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
- **Trees and grass** in RDR1, and grass in GTA V, and both in RDR2, are drawn by the graphics card from lists of places, with fewer and bigger leaves further away.

- **Haze** hides what's furthest away, as it does in both games, and nothing past it is loaded or drawn: from about 1,000 metres in Liberty
  City, 1,500 in RDR1, 8,500 in GTA V and 8,000 in RDR2, times "View distance" on the RAGE page. Only what stands tall shows a little further, as a shape against the sky.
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

### Lights and doors

**Lights.** Everything in Liberty City that shines in the game does here too: street lamps, bulbs and tubes in shops, stairwells and the subway, neon signs, and what a vending machine throws on the
pavement. Each comes on by the hours the game's files give it, and flickers if it's meant to. Windows that are lit and signs that are only up at night come and go by the same clock. Up to 56 of the nearest are lit at once, and
they don't cast shadows, as that many would take too long. `rage.lamps` changes how many, `0` turns them off, and `rage.lamps.strength` makes them brighter or dimmer.

**Doors** open away from whoever walks or runs into them, as far as there's room, and fall shut a moment after. Saloon doors swing both ways. Garage doors tip up for a car or for somebody right in front of them. None of them is
locked, as it's the missions' scripts that lock them in the games, and they don't make a sound yet.

### Time, weather and the minimap

The Q menu's RAGE page has "Time and weather" while a map is open: any hour of the day, whether time passes, and every weather the game's files
describe. The sky, sun, moon, haze and colours all go along, and so does what the game does to the finished picture. The maps start mid-morning in fair weather.

As long as you haven't picked a weather, some of RDR1's places have their own, as in the game: it always snows in Cochinay, it's dull around Thieves' Landing,
and the woods around Tall Trees have nights of their own. Cutscenes that happen there have it too.

While you play as somebody from one of the games, the game's own small map is in the bottom left corner. It turns with the camera, shows more the faster you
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

## Missions

Open **Liberty City** or **New Austin**, press Q, go to the RAGE page and pick **Missions** at its top. Click one of the missions of the map that's open:

| Mission | Map | What it is |
| --- | --- | --- |
| The Cousins Bellic | Liberty City | Take Roman home from the docks |
| Easy Fare | Liberty City | Pick Jermaine up in Roman's cab, take him to the lockup, and get him away from the police |
| Jamaican Heat | Liberty City | Drive Little Jacob to a meeting, keep watch over it, and get him out of there |
| Exodus in America | New Austin | Arrive by ship and train, meet Jake in Armadillo's saloon, and ride with him to Fort Mercer |

The campaign never starts by itself. Each goes the way the game's own script for it does: the same places, people, order, reasons to fail and things to say. The opening cutscene plays
first, and Jump skips it. The line on the small map is the shortest way that's allowed, worked out from the game's own roads. If it goes wrong, Reload starts over without the
cutscene. If you leave somebody more than 100 metres behind (or 50 for three minutes), it's over.
Exodus in America begins the way the game does, with its first three cutscenes and one song that goes on through all of them. In between, while the next one loads, you see the ship, the docks and the train from where
the game's script looks at them. Then you're at the station and walk to the saloon yourself. Jump skips the whole arrival at once. Passing one plays the game's own jingle. GTA IV has several, and
plays the one the mission's script asks for. The scripts of the first two here don't name one, so theirs is a guess.

Every text and every line that's spoken is read from your own copy while it plays, and so is who says it. Nothing of that is in here. "Stop mission" on the page
ends it at any time. The time of the day and the weather are what they were before, once it's over.

What they leave out: the reward at the end, the radio in the cab, the lines about the phone and the pause menu that mean nothing here, and people's lips
moving outside of cutscenes. `Code/Gameplay/Missions` has all of it. `RageMission` is what every mission needs, such as cutscenes, objectives, marks on the map, failing and trying
again, `CabMission` is what the ones with Roman's cab share, and each mission is a file of its own.

## The end of Red Dead Redemption

Play the cutscene `rcm32_cs04_end` and it ends as the game does. Its song starts with the scene, the last picture stops in red and black with the game's name on it, and the credits roll: all of them, from the list
in your own copy, and then a second song if the first runs out. Jump ends it. With New Austin open it plays where it happens and the picture itself changes colour. Without, the red is only laid over it.

## The law

Both maps have the wanted system of their own game, which starts working once you do something. Turn it off, get yourself wanted or clear your name in the Q menu's RAGE page, under "The law".

**Liberty City has GTA IV's stars.** Hurting, robbing and shooting add up to one star, and up to six. If no policeman sees it, a passer-by has to phone them first. The police look for you in a circle on the
small map, which flashes red and blue and is wider with every star, as wide as in the game. Get out of it and stay out of sight, and they give up. With one star they want to arrest
you: stand still and you wake up outside the nearest police station, six hours later and without your weapons. From two stars on they shoot. More stars bring more of them: patrol cars, then
NOOSE from four and the FIB from five.

**New Austin has Red Dead Redemption's bounty.** Every crime has a price, from the game's own list, and nobody knows of it until a witness tells. They run for the nearest lawman, and until they get there you can
stop them, or press Use on them to pay them off. After that lawmen come for you. Stay out of their sight outside the red area on the small map, and they lose track of you. The price stays on
your head, though, and over 150 dollars a posse comes for it now and then. Stand still with your weapon away to give yourself up.

**People fight back.** Most run. Some hit back with their fists, a few have a gun, and gangs and lawmen shoot at whoever starts it, stick together, look for you where they saw you last, and
call things out in their own voices. Whoever you play as is hit by it like anyone else.

## Weapons

In the Q menu's RAGE page, under "Weapons", choose one from the list or everything a game has. Play as someone first and they use it the way their game
does. As s&box's own player it goes in your inventory instead, with the same damage and sounds but no animations of its own. Either way
you can also pick up what you spawn from the "Weapons" tab.

| Do | GTA IV | RDR1 |
| --- | --- | --- |
| Aim | Hold right mouse | Hold right mouse |
| Fire, swing or throw | Left mouse. Without aiming they raise it, fire and lower it again | Left mouse. Without aiming they fire from the hip |
| Reload | R | R. Guns that take one round at a time can be fired before they're full |
| Choose | Mouse wheel, or 1 blunt and sharp things, 2 pistols, 3 shotguns, 4 submachine guns, 5 rifles, 6 sniper rifles, 7 launchers, 8 things to throw | The same, or hold Tab for the weapon wheel, see below. GTA V has one too |
| Put away, take out | 0 or H | 0 or H |
| Scope | Aim with a sniper rifle. The wheel zooms | The same |
| Dead Eye | | Caps Lock or the middle mouse button while aiming, see below |
| Take cover | X next to a wall, car, crate or anything else that's tall enough. X again, or walk away from it, to leave | The same |
| Sticky bombs | Throw them, then R sets them off | |
| On a horse or wagon | | Aim and fire to any side, with the game's own animations for each |

**What you have** shows the way the game of whoever you play as does it. For GTA IV's people the weapon's own icon is in the upper right corner while it's in their hands, with the ammunition under it in the game's figures: what's left in white, and what's
loaded in grey. The wanted stars go under that. For Red Dead's people it's a number over the small map, what's loaded and what's left. A weapon from the other game has its own picture there too. GTA V's people have the numbers in the upper right corner, and its picture under those for a moment when they take something else out.

**The weapon wheel** is for Red Dead's people, and GTA V's have their own, see "GTA V". Hold Tab, point with the mouse at one of the eight places, and let go to take that weapon out. Clockwise from the top they're pistols, blunt and sharp things, shotguns, scoped rifles, rifles and repeaters, bare hands,
the lasso's, and things to throw. With red arrows beside a weapon there's more than one, and the mouse wheel goes through them. There's no lasso yet, so its place is empty, unless you have one of GTA IV's launchers. Tab is also s&box's list of players, which stays
shut while you play as one of them. For everybody else it works as usual.

**In cover** they press against what's nearest. If it's taller than about a metre and a half they stand, and if it's lower they crouch. Near an end they look round it, and in the middle of something low over it. Aim to lean out or stand up and shoot
as usual, and let go to be back behind it. Fire without aiming to shoot blind, round or over it, which goes wide. Move along it with the usual keys. The animations are each game's own, for that height, side and gun.

**Dead Eye** only works while you play as somebody from Red Dead Redemption, in either of the maps or anywhere else, and never as somebody from GTA IV. It works on everybody and every animal there is. Everything slows to a tenth and the picture turns
the game's own colours. Use (E) puts a red X on whoever you point at, on the part you point at, and it stays on them. Sweep over people to mark one after another. Fire, and every mark gets a shot in the order you made them. The meter empties by
five a second and by five for each mark, out of a hundred, and fills up again by itself, faster when you kill somebody and faster still with a shot in the head. Only while nobody else is in your game.

**John, Jack and Niko have something to say** when they aim at somebody, shoot, miss, are hit, reload with nothing left, throw something, knock somebody down, come out of Dead Eye, are chased, or have won, with the lines their games have for just that. Red Dead's depend on
who it's with, such as lawmen, outlaws or soldiers. They don't talk over themselves, or over a mission. `rage.combat.lines` says how often, from `0` for never to `3`.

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

Versions of s&box from before 17 December 2026 now and then drop one of its mounts while starting, when two of them are added at the same moment. The map then
doesn't load, neither game is in the lists, and the console says `Couldn't add the types of mount assembly package.local.rage`. Since version 28 this mount is built so that
it's never the one that's dropped. If it does happen, restart s&box. Nothing needs installing again.

## Speed

What the maps do so that a frame takes less, most of it as the games do it themselves:

- **Simpler models further off.** Both games keep their world as a tree, where a block is one crude model until you're close enough for its buildings, and those until you're close enough for
  what they're made of. The same tree decides here, with the games' own distances.
- **Nothing that's only a few dots.** With `rage.detail` above 1 things are seen from further than in the games, but only if they're big enough to be made out from there.
- **Nothing that's behind a building.** Liberty City comes with plain boxes inside its buildings and with lists of what can't be seen from where, and both are used. Rooms are only
  loaded when you're next to them. The graphics card then leaves out whatever else is hidden.
- **Everything at once instead of one by one.** s&box has the graphics card go through everything that stays put by itself, but makes that list again whenever anything joins or
  leaves it. What comes into view therefore is drawn by itself while it fades in, and joins about twice a second together with everything else that's new, while what's gone leaves. The
  same goes for RDR1's plants. Street lamps that go out are kept for the next one.

- **Less to go through for each corner.** Models take 28 bytes for each corner instead of 52, new in version 36. The graphics card reads all of them for every frame, so that's less memory and less work.

Joining everything at once is new in version 31. With 3,000 things around, s&box's renderer took 0.4 ms of the processor's time for a frame where nothing changed, and 11 to 17 ms for one where a single thing did. That
used to be up to every fifth frame, or more often on a slower PC, and after a drive five in six of the things around were drawn one by one. Now it's one frame in a hundred, and one in eight at most.

If it's still slow, `rage.sight` makes more of a difference than `rage.detail`.

## When it stands still

Reading a game makes a lot of things that are only needed for a moment, and clearing those away stops everything: with 8 GB of memory for a second or more. New in version 34 is that most of it isn't made any more.
What's read goes into the same few blocks of memory again and again, sounds are read a piece at a time, and textures go to the graphics card from the threads that read them. In the same tests as before, driving
through Liberty City for a while made 251 MB instead of 578, becoming Michael 71 instead of 102, and walking around as him a fifth of what it was for every frame. GTA V's cutscenes change their whole set every few seconds.
Now only what's new is loaded for that, the biggest first and while the scene goes on, and people keep their clothes from one part to the next. `lester_1_int` makes 320 MB instead of 877.

These are numbers from tests without a graphics card. If it still happens, the console says so, on a line starting "RAGE: the game stood still". That has how long it was and how much of it was memory being cleared away, and those lines
are what to send.

The first time something is drawn, s&box still has to prepare its shaders, which can take a tenth of a second, and nothing here can change that.

## When memory runs out

The maps, and traffic even more, need memory your PC may be using for something else. With less than 16 GB a map uses less from the start. If it still runs out, the console
says so once, the map lets go of what isn't on screen, stops loading for a few seconds and then shows a little less for a minute and a half, with half the traffic. It also
uses a fifth less from then on, also the next time you play, and tries a little more again after a quarter of an hour without trouble. What couldn't be loaded is tried again.

s&box puts models into large blocks of memory one after another, and only gives a block back once everything in it is gone. One house that's still there could hold on to megabytes of a street you left long ago: after a drive through
Liberty City 356 MB were taken for 136 MB of models. New in version 36 is that whatever's left on a nearly empty block is moved off it, a little at a time. The same drive now takes 240 MB at most, and 176 MB after a rest.
On a PC with less than 11 GB, `Play Map.cmd` and the installer also start s&box with less room for its own textures.

Being taken to somewhere far away, as missions do, lets go of the old place before the new one comes in. If it happens often, close other programs, above all browsers,
and lower `rage.detail`. `rage.memory.share 1` forgets what it learned.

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

The folder must be called `RAGE`, as s&box names the mount after it. If you're using Git, clone the project beside `sbox-public` with this command.

```powershell
git clone https://github.com/koollegz054-dev/sbox-mounts-RockstarAdvancedGameEngine RAGE
```

If you downloaded that as a zip instead, rename the folder that's in it to `RAGE`.

Close s&box, then double-click `Install RAGE.cmd`. That runs `Install.ps1 -Flat`, which ends by opening Sandbox on Flatgrass. After that, `Open sbox.cmd` opens s&box
at its menu, with no map until you pick one there, and `Play Map.cmd` opens one of the games' maps. To choose the options yourself, run it from this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\Install.ps1
```

It looks for `sbox-public` two folders up from here, then in `Documents\Codex`, or takes `-Sbox "full path"`. It copies one file into the Sandbox addon
(the RAGE page), builds the mount into `game/mounts/RAGE`, rebuilds the menus and starts s&box. It only says
`Version 42 is installed.` after finding this version in what was built. What it showed is kept in
`game/logs/rage-install.log`.

`-Flat -As rdr2` starts on Flatgrass as Arthur, `-Map rdr1 -As rdr1` in Armadillo as John, `-Map prologue` or `-Map hatchet` in North Yankton, and `-Play` with a cutscene's name starts in that. Add `-Samples` to also copy a few files of each game, up to 150 MB each, into `rage-samples-gtaiv.zip` and
`rage-samples-rdr1.zip` in `game/logs` inside `sbox-public`: GTA IV's opening scene with its actors, and RDR1's sounds,
ground and characters. The archives they come from are too large to share whole, and with them the untested parts above can
be checked. It takes `-GtaIv`, `-Rdr1`, `-GtaV` and `-Rdr2` with a full path if a game isn't in Steam's usual folder. Delete the zips
whenever you like, nothing uses them.

## 3. Use it

To walk around a map, start a new Sandbox game and pick it from the maps, under Mounts. Or double-click `Play Map.cmd`.

For the rest, press Q in a Sandbox game.

| To get | Go to |
| --- | --- |
| To a place on the map, how far you see, the time and the weather | Tool side, the tab with a sliders icon ("Settings"), then "RAGE" |
| Missions | Tool side, "Settings", then "RAGE", then "Missions" at the top, with Liberty City or New Austin open |
| The police and lawmen, on or off | Tool side, "Settings", then "RAGE", under "The law", with a map open |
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
| Use Michael's, Franklin's or Trevor's ability | Caps Lock or the middle mouse button, see "GTA V" |
| Dead Eye, for both Red Deads' people | Caps Lock or the middle mouse button while aiming |

The animations carry them, as they do in the games, so it takes a step to get going and another to stop. A long fall ends in
a roll, or takes health. How each person walks is what their own game gives them. GTA IV's list says for everybody, and RDR1's
is by whether they're a lead, a man or a woman.

### How you are

Whoever you play as has their own game's display for it, and s&box's health bar is put away until you're yourself again:

| Game | Health | What else |
| --- | --- | --- |
| GTA IV | The green half of the ring around the small map | Armour is the blue half |
| RDR1 | There's none on the screen in the game either. Its edges turn red the worse it gets | Dead Eye is the red arc around the small map |
| GTA V | The green bar under the small map | Armour is blue, and what only the three leads can do is yellow |
| Red Dead Redemption 2 | The core with the heart, and the ring around it, which empties first | Breath for sprinting, and Dead Eye. Armour is a golden ring around the heart |

### Straight into a cutscene

Double-click `Play Cutscene.cmd` and type a name, or run it with one: `& ".\Play Cutscene.cmd" intro`. It starts s&box with
these launch options, which work on their own from `sbox-public\game`:

```powershell
.\sbox.exe +game facepunch.sandbox +rage.cutscene intro
```

It opens Sandbox on its usual map and plays the scene once you've spawned. Names are looked for in GTA IV, then RDR1, GTA V and Red Dead Redemption 2, or
put `gtaiv/`, `rdr1/`, `gtav/` or `rdr2/` in front. Like any Sandbox game started without the menu, it's one others can join.

The console works too. `rage.cutscenes` lists every name, and `rage.cutscenes intro` only those containing "intro":

| Variable | Values |
| --- | --- |
| `rage.controller` | `off`, `gtaiv`, `rdr1`, `gtav`, `rdr2` |
| `rage.character` | A character's model name, or empty for the lead. The list in the Q menu sets this |
| `rage.subtitles` | `1` or `0`. For RDR1's cutscenes, and what's said in missions |
| `rage.give` | A weapon to give you, such as `gtaiv/w_ak47`. `gtaiv/all` is everything that game has, and `none` takes them away. `rage.weapons` lists them |
| `rage.goto` | A place on the map that's open, such as `Blackwater`. `rage.places` lists them |
| `rage.detail` | How far away things turn into simpler ones, `0.5` to `2` times what the game does. `1` unless you change it |
| `rage.sight` | How far off the haze hides everything, `0.4` to `2` times the usual |
| `rage.time`, `rage.time.passes` | The hour, `0` to `24`, or `-1` for the usual, and `1` to let time pass |
| `rage.weather` | Such as `rain`. The RAGE page lists what each game has |
| `rage.minimap`, `rage.fades` | `1` or `0` |
| `rage.combat.lines` | How often one of the leads says something in a fight, `0` to `3`. `1` unless you change it |
| `rage.lamps`, `rage.lamps.strength` | How many of Liberty City's lights can be on at once, 56 unless you change it, and how bright they are, `1` being the usual |
| `rage.vehicles` | Not a variable: says how every vehicle that's out is doing |
| `rage.memory` | Megabytes of the graphics card's memory a map may use. 1100 unless you change it, and less on a PC with little memory |
| `rage.memory.share` | How much of that it uses, `0.4` to `1`. It goes down by itself each time the PC runs out |
| `rage.traffic` | `1` fills the map with traffic and people, `0` clears it. Off when you start |
| `rage.traffic.amount` | How much there is, `0.25` to `2` times the usual |
| `rage.law` | `1` has the police and lawmen come after you, `0` doesn't. On unless you change it |
| `rage.law.set` | `0` to `6` stars, or the dollars on your head in RDR1. `+` is one more star, or 100 dollars more |
| `rage.mission` | `gtaiv/roman1` plays that mission, with Liberty City open, and `rdr1/intro01` one of New Austin's. Empty stops it. `rage.missions` lists them |
| `rage.cutscene` | A cutscene's name, or `gtaiv/name`. Empty stops it, and Jump skips |
| `rage.cutscene.onmap` | `1` plays it where it happens if that map is open, `0` always on a stage of its own |

## Not there yet

Weapons: shooting out of a car's window, the lasso, planted machine guns and cannons, and aiming that finds people by itself as on a gamepad.
The people you meet don't take cover.

Vehicles: boats don't float, helicopters and planes don't fly and trains don't run. Nothing dents and windows don't break, and the lights on
traffic lights don't change even though drivers obey them. Wagons can't get out of a tight corner by themselves, so back up.

On the maps: GTA V's cars and police, rain and snow themselves, New Austin's lamps and fires, the grass GTA IV grows by itself, locked doors and the sound of any, and the
changes its two episodes make to the city, other than around their cutscenes. Cutscenes don't change the time or the weather outside missions, and streets far from
you are empty in them.

Climbing and vaulting, swimming, GTA IV's subtitles and effects, and wind in the trees.

## Layout

- `Code/Core`: format readers with no s&box types, so they can be tested on their own.
- `Code/GtaIV`, `Code/Rdr1`, `Code/GtaV`, `Code/Rdr2`: archives and what each game calls things.
- `Code/Mounting`: turns the shared data into s&box models, textures and sounds.
- `Code/Gameplay`: weapon, vehicle, character, cutscene and map components. `RageWorld.cs` brings the maps in, `WorldGround.cs`
  what's solid on them and `WorldPlants.cs` what grows there. `PageBook.cs` keeps an eye on the graphics card's memory. `WorldAir.cs` is their sky, sun, haze and the way the picture's made, `Snow.cs` where there's snow, and `RageMinimap.cs` the small map. `RageCutscenePlayer.cs` plays cutscenes, `Score.cs` and `Titles.cs` have the music and writing that Red Dead's scripts add to some, and `Clearing.cs` keeps everyone else out of them. `WorldLamps.cs` has the lights and `WorldDoors.cs` the doors. What to show is worked out in `Code/Core/World/WorldMap.cs`. How people move is in `Code/Core/Animation/Locomotion.cs`.
  What somebody's arms do with a weapon is in `Gunplay.cs` beside it, and `RageArms.cs` turns that into shots. `RageArms.Dial.cs` has the icon, the counter and Red Dead's wheel, and `RageArms.Ring.cs` GTA V's and `RageArms.Rose.cs` Red Dead Redemption 2's, with the pictures and letters `HudSkin.cs` gets from the games. `Cover.cs` is for taking cover, `DeadEye.cs` for Dead Eye, `Special.cs` for what Michael, Franklin and Trevor can do and `LeadVoice.cs` for what the leads say. `SceneSet.cs` brings in what stands around GTA V's cutscenes, `Pace.cs` is how fast time goes, and `Hitches.cs` looks out for the game standing still.
  `Limbs.cs` is what a body is made of, and `Ragdoll.cs` has physics throw it about.
  `RageVehicle.cs`, `RageAnimal.cs` and `RagePerson.cs` are what you drive, ride and meet, and `RageTraffic.cs` puts them on the roads that
  `Code/Core/World/RoadMap.cs` and `WalkMap.cs` read.
- `tests`: synthetic checks, the install probe and the sample exporter.

## Credits

File layouts were learned from [FourFury](https://pypi.org/project/fourfury/) (MIT),
[SparkIV](https://github.com/ahmed605/SparkIV) (GPLv3), [CodeX.Games.RDR1](https://github.com/Foxxyyy/CodeX.Games.RDR1)
and [Magic-RDR](https://github.com/Foxxyyy/Magic-RDR). The readers here are new code. RDR1's key fingerprint and offsets
come from CodeX.Games.RDR1. GTA V's layouts were learned from [CodeWalker](https://github.com/dexyfex/CodeWalker),
[ragekit](https://github.com/RatPrez/ragekit) (MIT) and [gtav-enhanced-rpf](https://github.com/wjy000/gtav-enhanced-rpf) (MIT), and its `magic.dat` is CodeWalker's. Red Dead Redemption 2's were learned from
[Swage](https://github.com/0x1F9F1/Swage) and [ragetools](https://github.com/ragetools/openrage) (MIT), whose `rdr2_magic.dat` it is, and names of sounds, scenes and people from [rdr3_discoveries](https://github.com/femga/rdr3_discoveries). The synthetic files in `tests/fixtures` were generated with FourFury's test suite.

## License and contributing

This project is open source under the [MIT License](LICENSE). You're free to use,
modify and share it, as long as you keep the copyright notice crediting
evbarile. Contributions are welcome: open an issue or a pull request.

The license covers only this project's own code. It gives no rights to anything
owned by Rockstar Games or Take-Two Interactive. The software is provided "as is",
without warranty of any kind.
