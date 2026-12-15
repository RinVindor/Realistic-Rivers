# Realistic Rivers

Realistic Rivers adds river systems to world generation that behave like rivers on Earth. Streams start high in the mountains, join into ever larger rivers, and grow to real-world widths as their drainage basins grow. Their courses follow the land and its geology: they cut wide valleys through soft rock and bend around, or narrow into gorges and rapids through, hard rock. Rivers appear only in newly generated chunks, so start a new world to see them.

## Requirements
- Vintage Story 1.22.7 or 1.23.x (one zip runs on both).

## Status
Version 0.2.0 plans rivers but does not place them yet. It predicts the terrain vanilla will generate, works out where water drains, and draws maps of it, so the plan can be checked before any blocks change.

## Commands
All need the `controlserver` privilege.

| Command | What it does |
|---|---|
| `/realisticrivers status` | Whether the planner is running and the state of the whole-world basin map. |
| `/realisticrivers map` | Draws the whole-world basin map to `VintagestoryData/RealisticRivers/basinmap.png`. |
| `/realisticrivers map detail` | Draws a close map around you (32-block cells) with predicted rivers to `VintagestoryData/RealisticRivers/detailmap_<x>_<z>.png`. |
| `/realisticrivers here` | The planned basin and river size where you stand, plus the predicted and actual ground height and rock. |
| `/realisticrivers verify [radius]` | Compares predicted ground height and top rock with the loaded chunks within `radius` chunks (default 3). |

## Config
`ModConfig/realisticrivers.json`, created on first start:

| Setting | Default | Meaning |
|---|---|---|
| `BasinMapMaxCells` | 512 | Most cells across the world in the basin map. Higher is finer and slower to build. |
| `PlannerThreads` | 0 | Threads the planner may use; 0 uses half the processor cores. |
| `MapMinRiverKm2` | 0.5 | Smallest drainage area, in km², drawn as a river on the maps. |
| `DetailMapSizeKm` | 8 | Width of the detail map in km. |

## Building
1. Install the .NET 10 SDK.
2. Set `VINTAGE_STORY` to the game folder (the game installer usually does), or pass `-p:VintageStoryDir=<game folder>`.
3. `dotnet build -c Release`. The mod is packaged to `%APPDATA%\VintagestoryData\Mods\realisticrivers_<version>.zip`, and older zips of this mod there are removed.

## Rules for changes
Read [standards.md](standards.md) and run `python3 tools/check_standards.py` before every build that will be shared. Every change bumps the version in `resources/modinfo.json` and adds a `CHANGELOG.md` entry.
