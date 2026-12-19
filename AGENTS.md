# AGENTS.md

Guide for AI agents and human reviewers reading or changing this repository. Start here, then read
[README.md](README.md) (what players see, every command and setting) and [standards.md](standards.md) (the rules a
change must pass).

## What the mod is

Realistic Rivers is a server-and-client code mod for Vintage Story (mod id `realisticrivers`, C#, .NET 10). It adds
river systems to world generation that behave like rivers on Earth: streams start in the hills, join into larger
rivers, grow to real widths with their drainage area, step their water down towards the sea, meander on flat land and
split into deltas at low coasts. Rivers are planned ahead of chunk generation and cut into each chunk as it is made, so
they only appear in newly generated land.

Two terrain modes, chosen per world and locked in on its first start:

- **Vanilla terrain (default).** The mod predicts the height the game's terrain step (`GenTerra`) will produce,
  erodes valleys into that prediction, plans rivers on it, then reshapes and carves each new chunk to match.
- **Own terrain (`OwnTerrain`, experimental).** The mod replaces only the game's terrain-height step with its own
  land, grown by a landscape simulation (plates, river incision, hillslope creep). The game's later steps (rock strata,
  soil, caves, ores, plants, story locations) still run on it. Rivers are planned on the simulated land. This is the
  current direction of development.

## Layout

All C# is in `src/`, one namespace `RealisticRivers`. Each file opens with a `<summary>` that says what it does; read
those first.

| Folder | What lives there |
|---|---|
| `src/RealisticRiversSystem.cs`, `src/RiversConfig.cs` | Entry `ModSystem` (Harmony setup) and `ModConfig/realisticrivers.json`. |
| `src/Core/` | Engine-free algorithms: priority-flood flow routing (`FlowRouting`), stream-power erosion, channel heads, river chains and networks, hydraulic geometry (width, depth, discharge from area), water-level profiles, polylines and meanders, deterministic noise, PNG writer. |
| `src/Vanilla/` | Thread-safe mirrors of vanilla worldgen steps (landforms, provinces, region maps, rock strata, `GenTerra` heights) so terrain can be predicted on planner threads. Each cites the vanilla type it follows. |
| `src/Planner/` | The river planner: 16 km tiles on a 64-block routing grid (`PlanningGrid`, `RiverTilePlanner`, `RiverTile`), tile cache and plan-ahead (`TileCache`, `RiverPlannerSystem`), tile-edge stitching (`TileStitcher`, `TileSeams`), centre-line settling, deltas, settings locked per world (`WorldRiverSettings`), and the warning for other terrain mods. |
| `src/Landscape/` | The landscape simulation behind own terrain: `Plates` (uplift from drifting plates), `LandscapeSimulation` (uplift vs stream power and creep), `LandscapeWorld` (two cached, blended layers: ~98 km windows at 384-block cells and 16 km tiles at 64-block cells). |
| `src/Terrain/` | Own terrain in the game: `OwnTerrainSystem` swaps the `GenTerra` handler in the terrain pass, `SimulatedLand` fits the simulation to world height and the game's ocean map, `StoryAreas` levels ground for story locations. |
| `src/Gen/` | Chunk generation passes: `TerrainReshaperSystem` (lowers columns by planned erosion), `RiverCarverSystem` (channel, banks, water, bed), `RiverRefillSystem` and `RiverPondFillSystem` (undo vanilla passes that refill channels or leave ponds on banks), river water, bed, tint, and conversion back to vanilla water. |
| `src/Blocks/` | The river water block (flows in 24 directions, 15 degrees apart) and its block codes. |
| `src/Commands/` | `/realisticrivers` admin and test commands (see README). |
| `src/Testing/` | In-game test runs that generate land and measure what was really built, plus the automatic test mode. |
| `resources/` | `modinfo.json` and assets (`resources/assets/realisticrivers/`). |
| `tools/` | `check_standards.py` and scripts that generate textures and block variants. |
| `tests/` | Unit tests for `src/Core` and `src/Landscape` (not part of the mod build). |

### Data flow (one new chunk)

1. `RiverPlannerSystem` reads vanilla worldgen settings once, locks `WorldRiverSettings` into the world.
2. When a chunk needs it (or ahead of players), `TileCache` plans the 16 km tile it lies in: sample ground (vanilla
   prediction or own land) onto the grid, fill and route flow, erode (vanilla mode only), find channel heads, build
   chains, size them, set water levels, meander, settle, add deltas, stitch with neighbour tiles. Tiles are
   recomputed from the seed when needed again; nothing is saved.
3. Terrain pass: own terrain (if on) or vanilla fills the column, the reshaper applies erosion (vanilla mode), the
   carver cuts the planned rivers in, the refill pass repairs channels after vanilla's soil pass.
4. Vegetation pass: pond fill removes stray still water beside rivers.

## Building

Requires the .NET 10 SDK and a Vintage Story install to reference (`VintagestoryAPI.dll`, `Mods/VSEssentials.dll`,
`Mods/VSSurvivalMod.dll`, `Lib/0Harmony.dll`, etc.).

```
dotnet build -c Release -p:VintageStoryDir=<game folder>
```

or set `VINTAGE_STORY` to the game folder. A Release build also zips the mod into the game's `Mods` folder and
removes older zips of this mod there.

**Supported games: 1.22.7 and 1.23.x, from one zip.** Every change must build with **zero warnings against both**.
Where the API differs, use a feature check at run time (see standards Q13, and `src/Vanilla/VanillaSeed.cs` for the
pattern), never `#if` or warning suppression.

Before sharing a build:

```
python3 tools/check_standards.py
dotnet format RealisticRivers.csproj --verify-no-changes
```

There is no CI; both checks are run by hand.

## Testing

**Unit tests** cover the code that needs no game (`src/Core` and `src/Landscape`, compiled straight into the test
project, so no Vintage Story install is needed):

```
dotnet test tests/RealisticRivers.Tests
```

They check the guarantees the rest of the mod leans on: flow routing drains every cell downhill to an outlet, river
size grows with drainage area, water never rises downstream, chains come after the chain they join, valleys only
lower the ground, and own land is the same whatever order and thread it is read on. Add a test when you change one of
those guarantees. The test project is excluded from the mod build.

**In-game testing** runs on a dedicated server with its own data folder:

- `/realisticrivers testrun [radius] [minWidth] [target]` generates the land around a chosen river and writes a map
  (built blocks with the plan over it), a text report and a CSV to `VintagestoryData/RealisticRivers/`. Targets
  include `river`, `large`, `steep`, `fall`, `descent`, `delta`, `edge`, `corner`, `spot`, `network`, `terrain`.
- `ModConfig/realisticrivers-autotest.json` with `{ "Enabled": true, "Target": "terrain,river,large" }` runs those
  targets near spawn (or `CentreX`/`CentreZ`) as soon as the world is ready, then shuts down. One run takes several
  minutes per world.
- A report passes when channel water is at least 99%, there are 0 breaks and 0 rivers stopping short of the water,
  bends are at least 1.5 channel widths, tile seams match within one width, and the log has no mod errors.
- Use several seeds and both terrain modes; a single lowland seed hides hill, rapid and waterfall problems.
- Many planner and simulation changes can be checked faster in a small console program that references the built
  DLL and game DLLs, without starting the game.

## Rules that bite

- **Read [standards.md](standards.md).** Q1 to Q14: no warning suppression, no transpilers or IL, no decompiler-style
  names, reflection only when cached and null-checked, one shared helper per job, zero warnings on both games.
  Accepted exceptions are listed in [STANDARDS-DEBT.md](STANDARDS-DEBT.md).
- **Every mod change bumps `version` in `resources/modinfo.json` and adds a [CHANGELOG.md](CHANGELOG.md) entry.**
  Changes to docs alone do not.
- **World settings are locked per world.** Anything that changes where rivers go must be a new flag in
  `WorldRiverSettings` with a version migration that keeps it off for older worlds, or new chunks will not meet old
  ones. Raise `CurrentVersion` and add the migration.
- **Determinism.** Plans and simulated land must be identical for the same seed whatever order chunks and tiles are
  made in and on whatever thread. Use `ValueNoise` and position-seeded randomness, never shared mutable vanilla
  state.
- **Worldgen runs off the main thread.** Planner work happens on its own threads, but a chunk pass waits for its
  tile's plan (and, on own terrain, its simulated land), so every second spent there delays chunk generation.
- **No always-on per-frame client hooks.** They caused stutter in an earlier mod.
- **Repo hygiene.** No personal paths, machine names or private notes in committed files.

## Known open issues (as of 0.9.x)

- **Speed.** 0.9.8 cut each 16 km simulated tile to about 3 s and each ~98 km window to about 5 s, and built land is
  now kept on disk. The first planned river tile in a new area still waits for about nine simulated tiles, so the
  first chunks there are slow. Measure per stage before cutting further (sampling `LandscapeWorld` per cell with
  blending is a known hot spot).
- **Seams on own land.** Visible straight seams where simulated tiles or windows blend (rough on one side, smooth on
  the other; sea-floor depth steps); land that differs between neighbouring chunks.
- **Coasts.** Rivers that run along the shore before entering the sea. (Stair-stepped and straight shorelines were
  fixed in 0.9.9 and 0.9.10, and strips of bank land running into the sea at river mouths in 0.9.12.)
- **Blocky surface patches** (sand, gravel, rock bands) with straight edges, likely vanilla per-region maps applied
  over own-terrain heights.
- **Dry columns.** A few single columns mid-channel stay dry on the largest rivers (cause not yet found).
- The planner treats only ground below sea level as sea, so it does not know about lakes above sea level.
- Story-location levelling is not seen by the planner's ground sampling (small mismatch there).

## Background reading

- [CREDITS.md](CREDITS.md): the papers behind flow routing, hydraulic geometry, meanders, stream power and more.
- [CHANGELOG.md](CHANGELOG.md): what each version changed and why; the best history of design decisions in this repo.
