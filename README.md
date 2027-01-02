# Realistic World

Realistic World makes the land and rivers of a new world behave like those on Earth. It was called Realistic Rivers until version 0.9.76; its mod id, files and folders still carry that name, so worlds and settings carry on. Streams start high in the mountains, join into ever larger rivers, and grow to real-world widths as their drainage basins grow. Their courses follow the land and its geology: they cut wide valleys through soft rock and bend around, or narrow into gorges and rapids through, hard rock. Rivers appear only in newly generated chunks, so start a new world to see them.

## Requirements
- Vintage Story 1.22.7 or 1.23.x (one zip runs on both). On 1.23 the mod manager may note that the mod names an older game version; it works all the same.

## What it does
The mod works in two ways. Each new world gets one of them, and keeps it.

**Rivers on the game's own terrain** (the default). The mod predicts the terrain the game will make, wears valleys into it (deeper in soft rock, shallower in hard rock) and cuts rivers along them.

**The mod's own land** (`OwnTerrain`, experimental, off by default; see [Config](#config)). Moving plates raise continents, mountain ranges and volcanoes, and rivers, ice, wind and waves shape them:
- Mountains with valleys, cirques, moraines and fjords; plateaus, scarps and cuestas; mesas, canyons, dunes and salt lakes where it is dry; limestone country with sinkholes and towers.
- Coasts with beaches, cliffs, barrier islands and lagoons.
- Rock that follows the plates: granite in the mountains, folded stripes of hard and soft rock beside them, sediments on plains and in rifts, and ores where such rock holds them.
- Rain that follows the land: wet coasts, and dry country behind the ranges.
- Lakes above sea level, swamps, bogs and salt marshes, woodland along rivers and plants on dunes. With the Realistic Tree Heights mod, its red and black mangroves grow on warm sheltered coasts.
- Fans of gravel at the foot of ranges, floodplains of rich soil with beds of red and blue clay (and the clays other mods add), and permafrost with ground ice and pingos in cold lowlands.
- Gorges, waterfalls with plunge pools, braided reaches and oxbow lakes.

On both, rivers:
- are as wide as real rivers with the same drainage, and at least as deep as suits their width;
- flow downhill all the way to the sea or a lake, with a current that carries swimmers and boats;
- wind in bends, split into deltas, and have beds of gravel or sand from the rock around them;
- freeze over where it is cold;
- foam on steep reaches, and fall with spray, mist and a roar.

On any land, waves foam along the sea's beaches and break into spray against its cliffs, more in a strong wind, which also brings whitecaps on open water. Large lakes have small waves, and thin mist lies over rivers, lakes and swamps on cool, calm mornings.

The mod also draws the minimap and the world map, in every world: new land shows as soon as its chunks arrive, a large explored map opens quickly, and it zooms out further. It takes the place of the Fast Map mod, which keeps drawing the map as long as it is installed.

Rivers and land only appear in chunks generated after the mod is added. Do not remove the mod from a world without reading about `vanillawater` below. Mods that replace the game's terrain make rivers miss the land they were planned for, and do not work with `OwnTerrain`.

`CHANGELOG.md` lists what each version changed, and which changes need a new world.

## Commands
All need the `controlserver` privilege.

Every command starts with `/rw` (`/realisticrivers` before version 0.9.76).

| Command | What it does |
|---|---|
| `/rw status` | Whether the planner is running, this world's river settings, how many tiles are planned, and warnings about other terrain mods or terrain that does not match the prediction. |
| `/rw map` | Draws the planned rivers of the 16 km tile you are in to `VintagestoryData/RealisticRivers/tilemap_<x>_<z>.png`. |
| `/rw map detail` | Draws a close drainage map around you (32-block cells) to `VintagestoryData/RealisticRivers/detailmap_<x>_<z>.png`. |
| `/rw here` | The nearest planned river (distance, width, depth, water level, drainage), plus the predicted ground height before and after erosion, the actual height, and rock. On the mod's own land also which landforms, river-laid ground and permafrost you stand on. |
| `/rw find [minWidth]` | Teleports you to the nearest planned river in your tile that is at least `minWidth` blocks wide (default 4). |
| `/rw goto <kind> [radiusKm]` | On worlds with the mod's own land: teleports you to the nearest place of a kind, searching out to `radiusKm` (default 4). Sea: `ocean` (the edge of the nearest sea, on either kind of land, searching out to 200 km unless you give a radius). Land: `mountain`, `plateau`, `valley`, `fjord`, `lake`, `volcano`, `caldera`, `cinder`, `faultscarp`, `cuesta`, `escarpment`. Left by ice: `cirque`, `hanging`, `moraine`, `drumlin`, `esker`. Dry country: `mesa`, `butte`, `canyon`, `dune`, `playa`, `saltlake`. Limestone: `sinkhole`, `tower`, `swallowhole`, `spring`. Coasts: `beach`, `coastdunes`, `cliff`, `barrier`, `lagoon`, `estuary`, `saltmarsh`, `mangrove`, `wetcoast`. Rivers: `gorge`, `waterfall`, `braided`, `oxbow`, `riverside`. Wetlands: `swamp`, `marsh`, `fen`, `bog`. Behind the ranges: `rainshadow`. Rock: `rangecore`, `foldbelt`, `riftbasin`, `shield`, `volcanicarc`. Ground: `fan`, `floodplain`, `claybed`, `permafrost`, `pingo`. |
| `/rw rocks` | On worlds whose rock follows the plates: the geology where you stand, the rock from the ground down, and which ores are commoner or rarer here than in the game. |
| `/rw clays` | The clays floodplains can hold in this world, those of other mods included, and how common each is where you stand. |
| `/rw rain` | On worlds whose rain follows the land: how much rain the region where you stand gets, how far the sea is, whether you are on a wet coast or in a rain shadow, and where the prevailing wind comes from. |
| `/rw coast [maxKm]` | Teleports you to dry land at the edge of the sea nearest to the world's spawn, searching out to `maxKm` (default 200). Handy on worlds with large continents, where spawn can lie far inland. |
| `/rw mouth [radiusTiles]` | Teleports you to the bank of the river whose mouth into the sea is nearest to the world's spawn. Plans the 16 km tiles around spawn out to `radiusTiles` rings (default 2, at most 4; about ten seconds a tile), nearest first. |
| `/rw testrun [radiusChunks] [minWidth] [target]` | Generates the land around a river in your 16 km tile (default 16 chunks each way), then saves `testrun_<target>_<x>_<z>.png` (what was really built, with the planned centre lines drawn over it), a text report and a `.csv` of the planned points to `VintagestoryData/RealisticRivers/`. Targets: `river` (nearest river at least `minWidth` blocks wide, default 6), `delta`, `steep` (steepest river), `fall` (biggest drop in water level), `large` (widest river on land), `edge` (the river crossing a tile edge that the neighbouring tile continues worst), `deltascan` (plans the tiles around the start and writes the river mouth report below, generating nothing), `spot` (centres the map exactly where you stand). The `delta` target goes to the delta of the largest river within `DeltaSearchTiles` rings of tiles. Works from the server console. |
| `/rw vanillawater [on\|off] [radiusChunks]` | Before removing the mod from a world: `on` turns the mod's river water into the game's own still water in every loaded chunk, in the chunk columns within `radiusChunks` of you (they are loaded for it), in every chunk loaded afterwards and in newly generated rivers. The current is lost; the water stays where it is. `off` stops converting. Saved with the world. |
| `/rw deltas [radiusTiles]` | Plans the 16 km tiles around you out to this many rings (default 1, at most 4; no chunks generated) and saves `deltascan_<seed>_<x>_<z>.txt` and `.png` to `VintagestoryData/RealisticRivers/`: every river mouth with its drainage area, the height of the coast where a delta would split, and whether it got a delta or why not (too small, coast too steep). On the map, magenta marks deltas, red too steep, yellow too small. |
| `/rw seams [minWidth]` | Checks the four edges of the 16 km tile you are in: whether the neighbouring tiles' plans continue each river at least `minWidth` blocks wide (default 4) at the same place, size and water level. |
| `/rw tint [on\|off]` | Turns the light magenta debug tint of this world's river water on or off (no argument switches it). Recolours river water in every loaded chunk and in chunks generated afterwards; saved with the world. Makes rivers easy to spot in game and on the colour-accurate world map while the water still shows its flow. |
| `/rw terrain [radiusChunks]` | Generates the land around you (default 8 chunks each way), then saves `terraintest_<seed>_<x>_<z>.png` (a shaded top-down map) and `.txt` to `VintagestoryData/RealisticRivers/`: whether the mod's own terrain or the game's made it, ground heights, how much is land, what covers the ground (soil, sand, gravel, snow, bare rock, water, ice), the rocks under it, cave air and ores found. |
| `/rw plants [radiusChunks]` | Generates the land around you (default 8 chunks each way) and counts what grows on it, to check the trees along rivers and the plants on coasts. Saves `planttest_<seed>_<x>_<z>.png` (a map with tree crowns dark green, dune grass yellow-green, reeds teal, heath and flowers purple) and `.txt` (trees by kind and by distance from the nearest river, plants by kind, how many the mod added) to `VintagestoryData/RealisticRivers/`. |
| `/rw worldmap [radiusBlocks] [generate]` | Maps the land already generated around you (default 1024 blocks each way, up to 4096), reading the saved chunks without generating new ones unless you add `generate`. Saves to `VintagestoryData/RealisticRivers/worldmap/`: `worldmap_<seed>_<x>_<z>_r<radius>.png` (relief coloured by height above sea, water by depth, snow whitened, grid every 512 blocks, red ring = you, yellow cross = world spawn), `..._climate.png` (temperature, black line at 0 °C), `.txt` (heights, water depth bands per kind of water, temperatures by height, deepest and highest spots with /tp, trees by wood, height, climate and ground), `.csv` (every 16 blocks, with the trees standing there, the tallest of them and the forest density the game gives the spot), `..._trees.png` (every tree's crown as a disc coloured by its height) and `..._trees.csv` (one row per tree: position, ground, height, crown width, wood, leaves, what it stands on and in, temperature, rainfall, forest density, fertility). The newest export is also copied as `worldmap_latest.*`. Works from the server console (centred on the spawn). |
| `/rw profile [start\|stop\|save]` | Records where time goes while playing, to find what makes generation slow and what makes the game lag or stutter. `start` begins (the `ProfileGameplay` setting starts it with every world), `stop` saves the report, `save` saves it and keeps recording, nothing shows how it is going. Server ticks and each player's render frames are timed, and slow ones (50 ms or more) are broken down by the game's own frame profiler into what they spent their time on; garbage collection pauses, chunk generation (columns loaded and generated, the generation queue, the river planner's and own land's build times, and each world generation step when `ProfileGameplay` was on as the world loaded) are recorded too. Saves `<time>_server.txt` and `.csv` to `VintagestoryData/RealisticRivers/profile/`, and each player's `<time>_client.txt` and `.csv` there on their own computer, every 5 minutes and when the world closes. |
| `/rw verify [radius]` | Compares predicted ground height (after erosion) and top rock with the loaded chunks within `radius` chunks (default 3). |

These work on each player's own map and need no privilege:

| Command | What it does |
|---|---|
| `.map status` | How many chunks were drawn on the map and how long they took, how many wait, and how much is on the graphics card. |
| `.map redraw` | Makes the whole map again from the saved chunks. |
| `.map purgedb` | The game's own command: forgets the explored map. |

## Config
`ModConfig/realisticrivers.json`, created on first start. The river and erosion settings are copied into a world the first time the mod runs in it and stay fixed for that world, so rivers always line up across old and new chunks. Change them before creating a new world. The most used ones can also be picked for one world on the world creation screen (Customize, World generation): Land shape, Rivers and Volcanoes.

| Setting | Default | Meaning |
|---|---|---|
| `OwnTerrain` | false | Experimental. New worlds get the mod's own land in place of the game's terrain shape; the game's soil, climate, caves, plants and story locations still generate on it, rock and ores follow the plates, and story locations get level ground. In this version the land comes from a landscape simulation (plates raise ranges and decide where continents and oceans are, rivers carve valleys; the game's landcover and ocean scale settings still set how much is sea), new areas take a few seconds to simulate before their first chunks appear (built land is kept in the data folder under RealisticRivers/Land, see `LandCacheLimitMB`, and can be deleted safely), and rivers are planned and cut along its valleys. Locked into each world; existing worlds keep the game's terrain. Other terrain mods do not work with it. |
| `VolcanoAmount` | 1.0 | With `OwnTerrain`, how many volcanoes new worlds get where the plates feed them (island and continental arcs, hotspots, rifts): 0 for none, 2 for twice as many, up to 3. The world's geologic activity setting scales it further (Rare as set here, Common twice as many, None none). Hot springs and cave lava gather at volcanoes. Locked into each world. |
| `OwnLandPondFixes` | true | For testing, with `OwnTerrain`. On, new worlds fill in the game's small ponds next to rivers and build banks where still water meets a river. Off leaves them as the game makes them. Locked into each world. |
| `CarveRivers` | true | Whether new worlds get rivers. Locked into each world. |
| `RiverMinDrainageKm2` | 0.5 | Smallest rain-weighted drainage area, in km², that becomes a river. Lower gives more, smaller streams. Locked into each world. |
| `RiverWidthScale` | 1.0 | Multiplies every river's width. Locked into each world. |
| `RiverDepthScale` | 1.0 | Multiplies every river's depth, from 0.5 to 4. At 1, rivers up to 5 blocks wide are 1 to 2 deep, those from about 6 wide 2, from 15 wide 3 and from 30 wide 4, about a block more in bends. Big rivers in gorges run deeper still. Locked into each new world. |
| `ErosionStrength` | 1.0 | How strongly rivers wear valleys into the land: 0 keeps vanilla's land, 2 cuts deeper and wider, up to 5. Locked into each world. Worlds started before 0.5.0 keep 0 so their new chunks match the old ones. |
| `ErosionMaxCutDepth` | 60 | Deepest cut erosion may make, in blocks. Locked into each world. |
| `RiverDeltas` | true | Large, slow rivers split into a delta of several channels where they reach the sea or a big lake. Locked into each world. Worlds started before 0.6.0 keep this off. |
| `RiverCurrent` | true | River water flows downstream in 24 directions, 15 degrees apart (rapid water on steep reaches), and pushes swimmers and boats. Off fills rivers with still water. Applies to chunks generated while it is set. |
| `PlannerThreads` | 0 | Threads the planner may use; 0 uses half the processor cores. |
| `OpenMismatchedWorlds` | false | The mod does not open a world whose new land would not match the land already there: one last played with a newer version of the mod, one whose stored river settings are damaged, or one on the mod's own terrain while the game's terrain step is missing (another mod may replace it). The server stops before anything is generated, and the log says why. True opens it anyway. Not locked into the world. |
| `FastLavaLight` | true | Lights the lava on cave floors in one pass per chunk column. The game alone takes up to seconds there, during which no chunks are made. Other glowing blocks in new chunks are lit as the game does it, with less memory. Works on any terrain. Not locked into the world. |
| `FastSunlight` | true | Works out the sunlight of new chunks several times faster than the game, with the same result. Works on any terrain. Not locked into the world. |
| `WaterEffects` | 1.0 | How much mist, foam and spray there is at waterfalls, on rivers and lakes and along the sea: 0 for none, up to 3. Also follows the game's particle setting. Read by each player's game. Not locked into the world. |
| `FastWorldMap` | true | Draws the minimap and the world map with the mod's own map layer. Off leaves them to the game. Read by each player's game when a world is opened. Not locked into the world. |
| `WorldMapMinZoom` | 0.1 | How far the world map zooms out with `FastWorldMap`, in screen pixels for each block: from 0.05 to 0.25, where the game stops. |
| `LandCacheLimitMB` | 500 | Most disk space the simulated land kept for all worlds together may take (about 30 MB per explored world). When a world is opened, the land of the worlds not opened for longest is cleared beyond it, and built again if they are opened. Not locked into the world. |
| `TileCacheSize` | 12 | Planned 16 km tiles kept in memory (each takes a few seconds to plan and roughly 5 to 10 MB). |
| `PlanAheadOfPlayers` | true | Plans the tiles around players in the background so chunk generation rarely waits. |
| `DebugTintRivers` | false | New worlds start with river water tinted light magenta (see `tint`). Each world then keeps its own setting. |
| `ProfileGameplay` | false | Runs the gameplay profiler (see `profile`) from the moment every world loads, which also times each world generation step. Read by the server and by each player's game. Not locked into the world. |
| `MapMinRiverKm2` | 0.5 | Smallest drainage area, in km², drawn as a river on the detail map. |
| `DetailMapSizeKm` | 8 | Width of the detail map in km. |

## Automatic test run
For a test server only: a file `ModConfig/realisticrivers-autotest.json` containing `{ "Enabled": true }` makes the server run one test run near the world spawn as soon as the world is ready, then shut down. The extra target `terrain` runs the `/rw terrain` check, `plants` the `/rw plants` count, and `worldmap` the `/rw worldmap` export of chunks already generated (radius `WorldMapRadius`, default 1024 blocks). Optional settings: `RadiusChunks` (16), `MinRiverWidth` (6), `Target` (one or more of the `testrun` targets separated by commas, run one after another; default `river`), `DeltaSearchTiles` (1, rings of tiles the `delta` and `deltascan` targets look through), the extra target `vanillawater` (turns the river water left loaded by earlier targets into the game's water and logs how many blocks are left; the world's setting is switched back off after), `CentreX` and `CentreZ` (world block coordinates to start from instead of the spawn; with the `spot` target the map is centred there), `ShutDownWhenDone` (true). The mod never creates this file.

## Building
1. Install the .NET 10 SDK.
2. Set `VINTAGE_STORY` to the game folder (the game installer usually does), or pass `-p:VintageStoryDir=<game folder>`.
3. `dotnet build -c Release`. The mod is packaged to `%APPDATA%\VintagestoryData\Mods\realisticworlds_<version>.zip`, and older zips of this mod there are removed, also those named `realisticrivers`.

## Unit tests
`dotnet test tests/RealisticRivers.Tests --filter "Category!=LandQuality"` runs the unit tests (about a minute). They need no game install and are not part of the mod build.

`--filter "Category=LandQuality" --logger "console;verbosity=detailed"` instead builds land from fixed seeds, warm and cold, checks that it is neither drowned, flat nor torn, and prints its figures (about six minutes). Run it before and after every change to the land.

GitHub runs both on every pull request, with the standards check and a build for each supported game version.

## Working on the mod
[CONTRIBUTING.md](CONTRIBUTING.md) says where the mod stands, how to change and test it, and what is still open.

## Rules for changes
Read [standards.md](standards.md) and run `python3 tools/check_standards.py` before every build that will be shared. Every change bumps the version in `resources/modinfo.json` and adds a `CHANGELOG.md` entry.

## Licence
[MIT](LICENSE). The game's own code and files are not part of it.
