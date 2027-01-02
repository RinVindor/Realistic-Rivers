# Working on Realistic World

What someone new to the code needs to pick it up: where the mod stands, how to build and test it, and what is still open. `README.md` describes what the mod does, `CHANGELOG.md` what each version changed, `GLOSSARY.md` the words used in the code, `TUNING.md` every number that shapes the land, and `standards.md` the rules every change follows.

## Where the mod stands
Version 0.9.99, world settings version 84. The next change takes 0.9.100, and settings version 85 if it needs a setting of its own. Version 0.9.97 and settings version 82 were never used.

Since 0.9.58, in short (details in `CHANGELOG.md`):

| Versions | What came in |
|---|---|
| 0.9.59 to 0.9.61 | Less standing water on plains, streams led to swallow holes, beaches clear of trees; a map of every tree; a limit on kept land. |
| 0.9.62 to 0.9.66 | Rounder lakes, hill country inland, plunge pools, choices on the world creation screen, land that carries on across region joins; faster generation. |
| 0.9.67 to 0.9.69 | No walls of water at the coast, no square patches in lakes, large rivers that no longer run into each other. |
| 0.9.70 | Rock and ores follow the plates. |
| 0.9.71 | Black willows on game 1.23, riverside trees in order from the water. |
| 0.9.74, 0.9.75 | Steep mountain ranges with gullies and saddles, lower plains inland, ranges deep inside continents. There was no release numbered 0.9.72 or 0.9.73. |
| 0.9.76 | The mod is called Realistic World and every command starts with `/rw`. `/realisticrivers` is gone. |
| 0.9.77 | Closing the game while land is being made no longer saves unfinished chunks. |
| 0.9.78, 0.9.79 | No straight steps or straight-edged blocks of land on mountains. |
| 0.9.80 | Gravel fans, floodplains with rich soil and clay of any mod, permafrost in cold lowlands. |
| 0.9.88 | No sheer walls of rock and sand along dry rivers. |
| 0.9.89 | Plains have the climate the world asks for, rivers reach salt lakes. |
| 0.9.90 | Faster sunlight in new chunks. |
| 0.9.91 | Less memory used while chunks are made. |
| 0.9.92 | The two above in one build. |
| 0.9.93 | The mod draws the minimap and the world map. |
| 0.9.94 to 0.9.96 | Spray, foam, surf and mist at falls, rivers, lakes and the sea. |
| 0.9.98 | Mesas on bedded rock only, granite mountains without them. |
| 0.9.99 | Large rivers stay whole from tile to tile. |

**Names that must stay.** The mod id `realisticrivers`, `ModConfig/realisticrivers.json`, the `VintagestoryData/RealisticRivers` folder and the code's namespaces keep the old name. Worlds store their blocks and settings under that id, so changing it breaks them. The zip is `realisticworlds_<version>.zip` from 0.9.89 on; its name does not matter to the game.

## Finding your way in the code
| Folder | What is in it |
|---|---|
| `src/Landscape` | The simulated land: plates, mountains, valleys, lakes, ice, coasts, rock, rain. No game types, so the unit tests can run it. |
| `src/Terrain` | Puts that land into the game's chunks. `SimulatedLand.Build` makes the height of one column. |
| `src/Planner` | Plans rivers in 16 km tiles, and holds each world's locked settings (`WorldRiverSettings`). |
| `src/Gen` | Cuts rivers into chunks and places water, beds, trees and plants. |
| `src/Vanilla` | Predicts the game's own terrain, for worlds that keep it. |
| `src/WorldMap` | Draws the minimap and the world map on each player's computer. The pictures (`MapPage`) and the waiting list (`MapDrawQueue`) are in `src/Core`. |
| `src/Testing`, `src/Commands` | Test runs, map exports and the `/rw` commands. |

## Changing the land
A world must keep its land: new chunks have to meet the old ones exactly. So every change to land, rivers or plants gets a switch.

1. Add a property to `WorldRiverSettings`, true by default, and raise `CurrentVersion`.
2. Turn it off in `Migrate` for worlds of an earlier version.
3. Pass it through `LandOptions`. If it changes the simulated grids, and not only how columns are read from them, give it an unused letter in `Letters()`: kept land on disk is found by those letters, and a letter never changes its meaning.
4. Test both ways: a new world shows the change, and a world made with the version before it gives the same heights as that version.

## Building and testing
Build as in `README.md`, against both supported games, with no warnings: `dotnet build RealisticRivers.csproj -c Release -warnaserror -p:VintageStoryDir=<game folder> -p:ModsDir=<output folder>`. Give `ModsDir` an empty folder: without it the zip goes into your own Mods folder and older zips of this mod there are removed.

The game itself is not needed. The free server download has the files to build against and runs the mod; `.github/workflows/checks.yml` has the addresses for both versions. To try a build on a server:

1. Unpack a server and make an empty data folder with a `Mods` folder holding the zip.
2. Put `{ "OwnTerrain": true }` in `ModConfig/realisticrivers.json` there, and the seed and world settings in `serverconfig.json`. Most of the recent work is on the mod's own land, which is off by default.
3. Put `{ "Enabled": true, "Target": "terrain,worldmap" }` in `ModConfig/realisticrivers-autotest.json`, or type `/rw` commands in the console.
4. Run `dotnet VintagestoryServer.dll --dataPath <data folder>`. Maps and reports appear in its `RealisticRivers` folder.

Before a pull request, run the unit tests, the land quality tests, `python3 tools/check_standards.py`, `python3 tools/list_tuned_numbers.py --check` and `dotnet format RealisticRivers.csproj --verify-no-changes`.

**Looking for seams.** Faults in the land often follow a grid. Average the height step along every x line and every z line of a mapped area: a seam shows as the strongest lines all being multiples of one number (32 for chunks, 64 for the planning grid, 260 for the largest gullies). Then look at a shaded picture too, because blocks that follow a stream do not show in averages.

**What the map does not show.** `/rw worldmap ... generate` leaves out chunks that are still being made, so blank squares in it need not be in the land.

## Not yet seen in the game
Everything since 0.9.59 was checked on servers without a screen, and by tests. Players have used some of these versions, but nobody has gone through these on purpose:
- The mountains of 0.9.78 and 0.9.79, which were compared on one seed only.
- How worlds taller than 384 blocks load and draw for a player. On a server, measured with 0.9.74, they take about 27 ms a chunk column at 512 and 31 at 768, against 25 at 384.
- The Land shape, Rivers and Volcanoes choices on the world creation screen, and the message on the loading screen when the mod refuses a world.
- Rock and ores of 0.9.70, and the gorges and river joins of 0.9.69.
- Black willows and the order of riverside trees of 0.9.71.
- `/rw goto ocean` with a player.
- The story locations of 0.9.81 on raised ground: walking into the village and Tobias' cave, the way between the two times at the Devastation's tower, and its boss.
- The look of frozen soil, and the fans, floodplains and permafrost of 0.9.80.
- The warmer, drier plains of 0.9.89: their trees, grass and animals, and how the change to cold foothills looks. It was worked out for hot worlds; cool and temperate ones get warmer plains as well.
- The map of 0.9.93 on a real screen. It was run with the game's own map and chunk classes and a stand-in for the graphics card: what would be drawn is right, but how it looks, and how long the card takes, is not known.
- The joined rivers of 0.9.99, which were checked as plans and not as blocks.
- The granite mountains of 0.9.98 in dry land, and where mesas end beside them.
- The water effects of 0.9.94 and 0.9.96: how thick the mist under falls and the foam and spray along shores look, whether morning wisps and whitecaps look natural, and what they cost in frames a second. They were drawn outside the game with its own particle code. The numbers to try are the chances in `BlockRiverFall` and `BlockBehaviorSurf` and the sizes in `SprayParticles`.

## Working with other mods
- **Mangroves.** In the terrain step every chunk column filled with the mod's own land gets the map chunk mod data `realisticrivers:mangroves` (one byte, 1) when another mod brings the tree generators `game:redmangrove` and `game:blackmangrove`, in worlds with wetlands. It means this mod decides about mangroves there, also where it plants none. Realistic Tree Heights reads it to skip its own planting, so neither the name nor the value may change (`Terrain/AddedMangroves.cs`).

## Open issues
- **Mountain flanks** are gentler since 0.9.79: the median slope at one peak went from 0.52 to 0.38. If ranges look too soft, `DepthShare` and `MostCut` in `Gullies` are the numbers to try.
- **Small lakeside corners.** In one place a lake's shore still has a straight-sided notch a few blocks across, where it meets the edge of a 64-block cell.
- **Chunks cut off by closing the game.** A chunk past its terrain step when the game closes can lack trees, forest floor or riverside plants. Seen in one of several tries; the cause is not proven.
- **Rivers through high ground.** Where land has no low way to the sea, a large river cuts a deep gorge, more often since 0.9.69. A few steps remain where rivers join.
- **Valleys that end at a tile line.** The land is also made in 16 km tiles, and each cuts its own valleys. A large river's valley can end at the line between two of them, and the river goes on from there in a trench through the plain. Seen at 534700, 507900 on seed 141009142 and at 511800, 526900 on seed 4242.
- **Rivers at tile corners.** Two tiles that touch only at a corner plan without each other, so a large river that runs through the corner can still differ between them (see `SharedCourses`). Of 13 tiles looked at on four seeds, two still have a large river that breaks off: at 492600, 509000 on seed 217953208 and at 508600, 539700 on seed 12345.
- **Ice-age hills at lakes.** A drumlin or esker that reaches a lake ends in a bank a few blocks high.
- **Dry swallow holes.** On seed 2024, 3 of 21 get no stream.
- **Flat circles.** The game's story locations get level ground, which shows as a flat round area on high land.
- **Automatic `river` test run.** It may not finish on a small machine. `terrain` and `worldmap` do.
- **Releases.** Pushing a tag such as `v0.9.79` should publish the zip with its notes. It has not been tried.
