# RAGE mounts: GTA IV and Red Dead Redemption

Mounts weapons, vehicles, characters, sounds and cutscenes from your own installed copies of Grand Theft Auto IV
(`gtaiv`) and Red Dead Redemption for PC (`rdr1`). Files are read in place. Nothing from either game is included here,
copied or changed, and archive keys are found in your own game executable, never stored.

There is no open-world streaming and no mission logic. Map data is only read to find what surrounds a chosen cutscene.

## Status

This is version 12. The RAGE page says so, and the console says `v12 mounted in` for each game, when it's the one running. Cutscenes had been read
in the wrong axes, and that's fixed: GTA IV's cameras and interiors were turned, and both games had their actors rotated by
a heading that shouldn't be used that way. "Checked" below means real scenes from your own files were put together by this
code and drawn outside s&box, and looked right. Version 11 played GTA IV's whole opening in s&box, but most of it lost its textures and turned into red checks. That's fixed in this one, and hasn't been seen there yet.

| | GTA IV | RDR1 |
| --- | --- | --- |
| Cutscene cameras | Checked, cuts included | Checked against the scene's own list of cuts |
| Cutscene set | Checked. Interiors and streets, up to 600 models | Buildings and furniture checked on one scene, up to 700 models. The ground's shape and place are checked, its textures aren't |
| Textures | Checked, including shared and parent dictionaries | Checked, including shared textures |
| Characters | Checked: outfits, faces, and all three leads put together from their pieces | Matched to files by naming rules. Some multiplayer and zombie ones aren't. Faces that move by reshaping stay still |
| Scene lights | Checked | Checked |
| Cutscene sound | Read on real files. About 25 of 638 recordings aren't found, and may not exist | Six real recordings checked |
| Other sounds | PCM and IMA ADPCM, no Vorbis | Not supported yet |
| Animations, weapons, vehicles | Read on real files, sorted by source archive | Read on real files, sorted by guessing from names |
| Weapon stats, vehicle mass | From the game's data | Defaults |

Also not done: subtitles, hats and glasses, scene effects, sky, first-person arms, and network sync of the RAGE
controller's look. Cutscenes play only for the person who starts them.

## Loading

Only what's used is loaded. A cutscene reads its models on background threads and builds a few each frame, and prepares
the next part while the current one plays. RDR1's file names are searched for the first time it's mounted, then saved in
s&box's cache. That's the only thing saved, it holds names and no game content, and it's made again if the archives change.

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

Close s&box, then double-click `Install RAGE.cmd`. That runs `Install.ps1 -Play intro`, described below, which ends by opening s&box at GTA IV's
opening scene. To choose the options
yourself, run it from this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\Install.ps1
```

It looks for `sbox-public` two folders up from here, then in `Documents\Codex`, or takes `-Sbox "full path"`. It copies one file into the Sandbox addon
(the RAGE page), builds the mount into `game/mounts/RAGE`, rebuilds the menus and starts s&box. It only says
`Version 12 is installed.` after finding this version in what was built. What it showed is kept in
`game/logs/rage-install.log`.

Add `-Samples` to also copy a few files of each game, up to 150 MB each, into `rage-samples-gtaiv.zip` and
`rage-samples-rdr1.zip` in `game/logs` inside `sbox-public`: GTA IV's opening scene with its actors, and RDR1's sounds,
ground and characters. The archives they come from are too large to share whole, and with them the untested parts above can
be checked. It takes `-GtaIv` and `-Rdr1` with a full path if a game isn't in Steam's usual folder. Delete the zips
whenever you like, nothing uses them.

## 3. Use it

Press Q in a Sandbox game.

| To get | Go to |
| --- | --- |
| Cutscenes, and the controller's on/off switch | Tool side, the tab with a sliders icon ("Settings"), then "RAGE" |
| Working guns | "Weapons" tab |
| Characters that stand and move | "NPCs" tab |
| Drivable vehicles | "Entities" tab |
| Plain models to pose or build with | "Mounts" tab. Nothing from there fires, drives or walks. |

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
| `rage.character` | A character's model name, or empty |
| `rage.pictures` | Saves a picture of the cutscene every this many seconds, into `game/data/facepunch/sandbox/rage-pictures`. 0 doesn't |
| `rage.cutscene` | A cutscene's name, or `gtaiv/name`. Empty stops it, and Jump skips |

## Not there yet

Subtitles, locomotion/player controller, campaign, hats and glasses, trees and grass in RDR1, each game's own sky and weather, and sounds for the weapons.

## Layout

- `Code/Core`: format readers with no s&box types, so they can be tested on their own.
- `Code/GtaIV`, `Code/Rdr1`: archives and what each game calls things.
- `Code/Mounting`: turns the shared data into s&box models, textures and sounds.
- `Code/Gameplay`: weapon, vehicle, controller and cutscene components.
- `tests`: synthetic checks, the install probe and the sample exporter.
and [Magic-RDR](https://github.com/Foxxyyy/Magic-RDR). The readers here are new code. RDR1's key fingerprint and offsets
come from CodeX.Games.RDR1. The synthetic files in `tests/fixtures` were generated with FourFury's test suite.
