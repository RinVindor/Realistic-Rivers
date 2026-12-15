# Realistic Rivers

Realistic Rivers adds river systems to world generation that behave like rivers on Earth. Streams start high in the mountains, join into ever larger rivers, and grow to real-world widths as their drainage basins grow. Their courses follow the land and its geology: they cut wide valleys through soft rock and bend around, or narrow into gorges and rapids through, hard rock. Rivers appear only in newly generated chunks, so start a new world to see them.

## Requirements
- Vintage Story 1.22.7 or 1.23.x (one zip runs on both).

## Building
1. Install the .NET 10 SDK.
2. Set `VINTAGE_STORY` to the game folder (the game installer usually does), or pass `-p:VintageStoryDir=<game folder>`.
3. `dotnet build -c Release`. The mod is packaged to `%APPDATA%\VintagestoryData\Mods\realisticrivers_<version>.zip`, and older zips of this mod there are removed.

## Rules for changes
Read [standards.md](standards.md) and run `python3 tools/check_standards.py` before every build that will be shared. Every change bumps the version in `resources/modinfo.json` and adds a `CHANGELOG.md` entry.
