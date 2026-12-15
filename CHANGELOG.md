# Changelog

## 0.3.0
- Rivers are now carved into newly generated chunks: channels sized from drainage area, still water whose level steps down towards the sea, tributaries that meet their main river at its level, and sloped banks.
- Rivers are planned in 16 km tiles (with 4 km of land around each tile) instead of one coarse whole-world map. Tiles are planned when needed and ahead of players.
- Small below-sea-level ponds no longer swallow the streams that reach them; rivers flow through them.
- River settings (`CarveRivers`, `RiverMinDrainageKm2`, `RiverWidthScale`) are locked into each world on first start.
- New commands `/realisticrivers find`; `map` now draws your tile's planned rivers and `here` shows the nearest river.
- Config version 2: `BasinMapMaxCells` removed; river and tile cache settings added.

## 0.2.0
- River planner, first step: predicts vanilla terrain height and surface rock for any column without generating it, and builds a whole-world drainage map in the background when a world starts (saved with the world). No blocks are changed yet.
- New admin commands: `/realisticrivers status`, `/realisticrivers map`, `/realisticrivers map detail`, `/realisticrivers here` and `/realisticrivers verify`.
- New config file `ModConfig/realisticrivers.json`.

## 0.1.0
- First version: empty mod that loads on Vintage Story 1.22.7 and 1.23.
