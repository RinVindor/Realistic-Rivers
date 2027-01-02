# Numbers that shape the land and rivers

Made by `python3 tools/list_tuned_numbers.py` from the code; change the code, not this file.

These numbers are part of what a world is. Changing one changes new land in worlds that already exist, and
leaves steps where it meets the old, so a change needs its own setting in `WorldRiverSettings`, off for worlds
made before it. Lengths are in blocks unless a line says otherwise.

## The land

### Relief

| Number | Value | What it does |
| --- | --- | --- |
| `DoublingHeight` | 25 | Height above sea level, in simulated blocks, at which ground is stretched to twice its height. |
| `GentleFrom` | 10 | Height above sea level, in simulated blocks, up to which ground keeps its height with gentle heights: coasts, plains and most valley floors. |
| `GentleFull` | 30 | Height above sea level, in simulated blocks, from which ground is stretched at the full `GentleSteepness` with gentle heights. |
| `GentleSteepness` | 2.5 | Times steeper high ground is made with gentle heights; it stays the same however high the ground is. |
| `Headroom` | 16 | Blocks kept free between the highest peak and the top of the world. |
| `KneeShare` | 0.6 | Share of the room above sea level that land keeps its simulated height in; higher land is eased down to fit. |
| `KeenKneeShare` | 0.5 | The same where peaks keep their shapes: easing starts lower, which leaves them room to differ in height. |
| `GentleHeadroom` | 8 | Blocks kept free above the highest peak with gentle heights: enough to stand and build a little on a summit. |
| `PlainsWorldHeight` | 384 | Height of world, in blocks, above which only ranges use the added room with gentle heights: plains and hills stand as high above the sea as in a world of this height, so they are no colder in a taller one. |
| `RangeHeight` | 100 | Simulated height above sea level, in blocks, of a range's crest with gentle heights; great ranges' summits stand higher and are eased under the top. |
| `RangeShare` | 0.95 | Share of the room above sea level that ground at `RangeHeight` reaches with gentle heights. |
| `RangeTurn` | 14 | Simulated blocks over which the hills' steepness turns into the ranges' above `GentleFull`. |

### LandscapeWorld

| Number | Value | What it does |
| --- | --- | --- |
| `WideCell` | 384 | Side of a wide-layer cell, in blocks. |
| `WideCore` | 160 | Wide-layer cells each window owns along a side; neighbouring windows own the next ones. |
| `WideHalo` | 48 | Extra wide-layer cells simulated around a window's own area, so its edges do not shape the land it owns. |
| `WideBlend` | 24 | Wide-layer cells over which neighbouring windows' heights blend, centred on the boundary between them. |
| `RegionCell` | 4096 | Side of a cell of the coarse layer under the wide one, in blocks (see `Regional`). Cells half this size made neighbouring windows agree no better and took five times as long. |
| `RegionCore` | 64 | Coarse cells each square of the coarse layer owns along a side (262,144 blocks). |
| `RegionHalo` | 16 | Extra coarse cells simulated around a square's own area. |
| `RegionBlend` | 8 | Coarse cells over which neighbouring squares' heights blend. |
| `RegionalSteps` | 200 | Steps a wide window runs from the coarse layer's land, which is already near its balance. |
| `TileCell` | 64 | Side of a tile-layer cell, in blocks. |
| `TileCore` | 256 | Tile-layer cells each tile owns along a side (16,384 blocks). |
| `TileHalo` | 32 | Extra tile-layer cells simulated around a tile's own area. |
| `TileBlend` | 32 | Tile-layer cells over which neighbouring tiles' heights blend, centred on the boundary between them. |
| `WideSteps` | 600 | Steps the wide layer runs: enough for rising and wearing to roughly balance. |
| `TileSteps` | 400 | Steps the tile layer runs to grow its finer valleys. |
| `SettleSteps` | 30 | Steps without uplift after the tile's detail is laid on the wide layer, letting streams cut through the small hollows that leaves. |
| `UpliftPerStep` | 0.65 | Uplift per step, in blocks, where the plates' relative rate is 1. |
| `Incision` | 0.36 | Stream power rate (see `Run`). |
| `WideDiffusion` | 2400 | Hillslope creep in the wide layer, blocks² per step: wide cells stand for whole hillsides. |
| `TileDiffusion` | 150 | Hillslope creep in the tile layer, blocks² per step. |
| `SeaFloor` | -20 | Height sea cells are held at, in blocks below sea level. |
| `DetailCells` | 16 | Tile-layer cells: detail finer than this many cells (about 1 km) comes from the tile layer, the rest from the wide layer. |
| `DryLandFloor` | 1 | Lowest start height, in blocks above sea level, of tile land under the wide layer's sea (see `dryLand`). |
| `WarpBlocks` | 110 | Farthest the tile land is read away from a position when valleys are shaped, in blocks. |
| `WarpWavelength` | 1200 | Length scale of that shift, in blocks. The shift changes by at most about 4 x amplitude / wavelength per block (0.37 here, 0.4 for the finer shift; under 1 together), so the land is bent but never folded over. |
| `FineWarpBlocks` | 30 | A finer shift on top, in blocks, so bends come at several sizes. |
| `FineWarpWavelength` | 300 | Length scale of the finer shift, in blocks. |
| `FjordDepth` | 1 | Depth below sea level, in blocks, from which wide-layer land carved by glaciers is taken as a fjord: sea that reaches inland along the drowned valley (see `ShapedWithFjords`). |
| `SedimentSmoothing` | 0.85 | Share of the tile layer's detail taken away on thick sediment (see `Sediment`): fans and floodplains are smooth, not dissected like the hills around them. |
| `SmoothDepth` | 4 | Sediment thickness, in blocks, from which the tile detail on it is smoothed the full `SedimentSmoothing`. |
| `LakeDepth` | 0.75 | Least depth, in simulated blocks, of the filled level over a tile corner for the corner to hold a lake; shallower filled ground is a flat the streams run across. |

### LandscapeSimulation

| Number | Value | What it does |
| --- | --- | --- |
| `AreaExponent` | StreamPowerErosion.AreaExponent | Drainage area exponent m (n = 1), as in `AreaExponent`. |
| `ChannelHeadKm2` | 0.1 | Drainage area, in km², below which ground wears at the rate of this area: above a channel head, hillslope processes rather than a stream carry the material, and they do not slow as the area gets small. Without this a fine grid's tiny areas would make every slope between valleys far steeper (and the land far higher) than a coarse grid's of the same land. Not from a source; about one coarse cell. |
| `SlopeLength` | 64 | Distance, in blocks, that slopes in the incision rate are measured over. |
| `IceIncision` | 2.5 | Glacial erosion rate, as `incision` is for streams, as a multiple of the stream rate (see `IceLine`). |
| `GlacierKm2` | 0.5 | Ice flux, in km² of ice per step, from which ice is a valley glacier that cuts its bed and spreads across its valley. Thinner ice (the snowfields and ice caps on summits and high slopes) barely moves and wears little: it leaves the work there to streams and creep, so the peaks between glaciers keep standing. |
| `BalanceRange` | 30 | Height above (below) the equilibrium line, in blocks, at which a cell gains (loses) a full cell of ice each step. |
| `MostGain` | 2 | Most ice a cell gains each step high above the equilibrium line, in cells' worth. |
| `MostMelt` | 0.5 | Most ice a cell loses each step below the equilibrium line, in cells' worth, as a multiple of one cell's worth. |
| `IceThickness` | 14 | Ice thickness, in blocks, of a glacier fed by 1 km² of ice. |
| `ThicknessExponent` | 0.3 | How thickness grows with the ice feeding a glacier: as its flux to this power. |
| `FloatShare` | 0.9 | Ice floats, and stops cutting its bed, in water deeper than this share of its thickness. |
| `IceSurfaceSlope` | 0.05 | Fall of the ice surface away from a glacier's centre line, in blocks per block: sets how far the ice spreads across its valley. |
| `SideWear` | 0.004 | Share of its height above the glacier's bed that ice-covered valley side loses each step, under full ice (the valley widens into a U). |
| `FullWearCover` | 12 | Ice cover, in blocks, under which a valley side wears at the full `SideWear`. |

### Plates

| Number | Value | What it does |
| --- | --- | --- |
| `PlateSpacing` | 24000 | Spacing of plate centres, in blocks, at landform scale 1. Not in a source; gives a range every few days' walk. |
| `BeltHalfWidth` | 3500 | Half-width of a mountain belt, in blocks, at landform scale 1. Not in a source. |
| `BoundaryWander` | 4000 | How far plate boundaries wander from straight lines, in blocks, at landform scale 1. |
| `SpurWander` | 0.35 | Size of the middle bends on plate boundaries, as a share of `BoundaryWander`. Tuned on previews. |
| `NotchWander` | 0.14 | The same for the smallest bends. |
| `MaxRate` | 1.4 | Highest relative uplift rate, reached where belts meet. Not in a source. |
| `BoldBelt` | 1.25 | Uplift rate of the belt between two plates that push together fast, with bold ranges (see `BoldRatesAt`). |
| `BoldClosing` | 0.5 | Closing speed at which such a belt rises at about two thirds of that rate; plates close at up to about 2. |
| `Neighbours` | 25 | Plate cells looked at around a position: the 5 by 5 block of cells around the one it falls in. |

### Continents

| Number | Value | What it does |
| --- | --- | --- |
| `OceanCell` | 32 | Size of the game's ocean map cells, in blocks. |
| `DeepestOcean` | 255 | Highest value of the game's ocean map (deepest sea). |
| `ContinentPlates` | 3.5 | Continents span about this many plate spacings, at ocean scale 1. |
| `ShelfFall` | 1.3 | How far below the coast's level a place must lie, in elevation units, for the ocean map to reach its deepest. |
| `ShelfReach` | 0.2 | With a deep shelf (see the constructor), how far below the coast's level a place must lie, as a share of `ShelfFall`, for the sea to reach the shelf's own depth. |
| `ShelfDepthShare` | 0.25 | With a deep shelf, the sea's depth over the outer shelf, as a share of `DeepestOcean` (about 21 blocks). |
| `ForcedLandReach` | 512 | Distance, in blocks, over which forced land (spawn, story locations) eases back into the sea around it. |
| `InteriorUpliftShare` | 0.3 | Share of the plates' uplift rate that the land keeps deep inside a continent (see `UpliftAt`). |
| `InlandRangeShare` | 0.85 | The same share for the ranges where plates push together, with bold ranges (see `RangeShareAt`). |
| `InlandFrom` | 3000 | Distance from the open sea, in blocks, from which the land rises more slowly. |
| `InlandTo` | 18000 | Distance from the open sea, in blocks, from which the land rises at `InteriorUpliftShare` of the plates' rate. |
| `InlandCap` | 24000 | Farthest distance from the sea that is measured, in blocks. |
| `InlandCell` | 1024 | Side of the cells distance from the sea is measured between, in blocks. |
| `OpenSeaValue` | 18 | Ocean map value above which a place is open sea (about 6 blocks deep on a world 256 blocks high). |
| `UplandRate` | 0.17 | Uplift rate added in the middle of an upland deep inland, where the plains around it rise at about 0.05 to 0.15. |
| `UplandSpacing` | 13000 | Distance from one upland to the next, in blocks, about; and of the spurs and basins along their edges. |
| `UplandSpurs` | 5000 | Distance from one spur or basin to the next along the edges of an upland, in blocks, about. |
| `UplandFrom` | 0.45 | Noise from which land is upland, and the span to the upland's full rate. |
| `UplandSpan` | 0.18 | Rise of the noise from the edge of an upland to its full rate. |
| `CalibrationSide` | 96 | Samples along each side of the area measured to find the level that gives the wanted share of land. |
| `ArcOffset` | 2.2 | Distance inland of the boundary, as a share of the plates' belt half-width, at which a continental arc's volcanoes stand: the volcanic front lies where the sinking plate is about 100 km deep, behind the coastal range. |
| `ArcSpread` | 0.55 | Half-width of the band a continental arc's volcanoes stand in, as a share of the belt half-width. |

### Bedrock

| Number | Value | What it does |
| --- | --- | --- |
| `BandPeriod` | 2500 | Distance between neighbouring hard (or soft) bands of a fold-and-thrust belt, in blocks. |
| `Hardest` | 0.35f | Lowest erodibility given (the hardest rock). |
| `Softest` | 3f | Highest erodibility given (the softest rock). |
| `PlutonSpacing` | 3000 | Plutons are placed one or none in each square of this side, in blocks. |
| `PlutonShare` | 0.3 | Share of those squares that hold a pluton. |
| `MeanShift` | 0.10 | Added to the logarithm of every erodibility, so land on average wears as fast as the noise it replaces (mean 1) and the land keeps about its height. Measured on previews of several seeds. |
| `Variety` | 1.2 | Strength of the variety within one kind of rock, as a range of the logarithm of the erodibility. Tuned on previews: valleys on plains bend, and the land keeps its height. |

### Alluvium

| Number | Value | What it does |
| --- | --- | --- |
| `Edge` | 0.35 | Least share of a kind of ground from which a column is part of it. |
| `FanSlope` | 0.004 | Slope of the wide land, as rise over run, from which its fill is a fan. |
| `FullFanSlope` | 0.011 | Slope at which it is fully one. |
| `LeastFront` | 7 | Height, in simulated blocks, high ground within `FrontReach` must rise over its fill to send fans out onto it. |
| `FullFront` | 20 | Height, in simulated blocks, of that high ground from which its fans reach fully out. |
| `FrontReach` | 1100 | Farthest a fan reaches from the front of its range, in blocks. |
| `LeastFill` | 0.3 | Fill, in simulated blocks, from which ground counts as built by rivers. |
| `FullFill` | 1.3 | Fill, in simulated blocks, from which ground fully counts as built by rivers. |
| `SmallestStream` | 1 | Smallest basin, in km², of a stream with a floodplain. |
| `DeepestFan` | 10 | Thickest gravel under a fan, in blocks. |
| `BedSpacing` | 80 | Spacing of the clay beds of floodplains, in blocks: one or none in each square of this side. |
| `BedShare` | 0.5 | Share of those squares that hold a bed. |
| `SmallestBed` | 8 | Smallest mean radius of a clay bed, in blocks. |
| `LargestBed` | 19 | Largest mean radius of a clay bed, in blocks. |
| `BedReach` | 5 | Blocks under the ground a clay bed usually reaches down to: there a clay's own limits of height are read. |
| `SourceStep` | 320 | Spacing, in blocks, of the steps the source of a place's gravel is followed up the land in. |
| `MostSourceSteps` | 14 | Most steps the source of a place's gravel is followed up the land in. |
| `SourceCells` | 9 | Spacing of the points a source is looked up at, in cells of the map. |
| `Beside` | 30 | Farthest to the side a column is read, in blocks. |

### Aridity

| Number | Value | What it does |
| --- | --- | --- |
| `ClimateCell` | 1024 | Spacing of the points the climate and rock are read at, in blocks; both change slowly, so they are interpolated between them. |
| `WetRain` | 0.40 | Rain share (rain / 255) at 15 °C from which land is moist: dryness 0. |
| `DryRain` | 0.16 | Rain share at 15 °C below which land is fully dry: dryness 1. |
| `RainPerDegree` | 0.004 | How much more rain a degree warmer needs to stay as moist, as a share of the 0 to 255 range. |
| `RunoffLoss` | 0.5 | Share of the rain that no longer reaches the streams on fully dry land (see `RunoffAt`): little falls, much of it evaporates or soaks into dry ground before it gathers, so streams there carry less water and wear the land more slowly. |

### Basins

| Number | Value | What it does |
| --- | --- | --- |
| `BlockCells` | 48 | Cells per side of the squares that each hold at most one closed basin: 3 km at 64-block cells. |
| `MinDryness` | 0.45 | Dryness from which basins close (see `Aridity`). |
| `Chance` | 0.8 | Chance that a square on fully dry land holds a closed basin. |
| `MinAreaKm2` | 2 | Drainage area, in km², a valley needs at the sill for a basin behind it. |
| `MinDepth` | 3.5f | Shallowest and deepest a basin is dug below its sill, in simulated blocks. |
| `MaxDepth` | 8 | Deepest a basin is dug below its sill, in simulated blocks. |
| `MaxCells` | 9000 | Most cells one basin takes (about 37 km² at 64-block cells). |
| `MinCells` | 40 | Fewest cells a basin needs, and fewest of them on its flat floor. |
| `MinFloorCells` | 12 | Fewest flat floor cells. |
| `FloorShare` | 0.55f | Share of the basin's depth, below the sill, at which its floor is filled flat. |
| `BalanceShare` | 0.35 | Area of salt lake, as a share of its catchment's runoff-weighted area (see `RunoffShare`), on land just dry enough for basins to close; the share falls with the square of the remaining moisture. |
| `MinLakeCells` | 10 | Fewest cells of water that make a salt lake; less leaves a dry playa. |
| `LakeDish` | 2.2f | How far a salt lake's floor dips below the flat floor at its middle, in simulated blocks. |
| `PlayaDish` | 0.3f | How far a playa dips at its middle, in simulated blocks (barely: it is flat to the eye). |
| `MinFloor` | 1f | Lowest floor, in simulated blocks above sea level. |
| `LakeDepth` | 0.75f | Depth of water, in simulated blocks, from which a cell holds the lake (as `LakeDepth`). |
| `RimHeight` | 0.3f | Height, in simulated blocks, that ground beside lower land outside a basin keeps over its sill. |
| `SillRamp` | 4 | Cells along the valley over which a basin deepens from its sill. |
| `SitesPerSquare` | 3 | Most closed basins in one tile. |

### CoastPlants

| Number | Value | What it does |
| --- | --- | --- |
| `ColdestGrass` | -6 | Coldest mean temperature, in °C, dune grass grows at. |
| `WaveReach` | 1.6 | Height above the water's top, in blocks, below which the waves keep sand bare. |
| `BarrierWaveReach` | 0.6 | The same on a barrier island, which stands lower altogether: its whole crest can lie a block above the water. |
| `CliffTopReach` | 45 | How far inland of a cliff's edge its heath reaches, in blocks. |

### CoastalRims

| Number | Value | What it does |
| --- | --- | --- |
| `ShoreCells` | 2 | Cells around drowned ground that hold no lake back: at 64-block cells, about as far as beaches, dunes and cliffs (see `Shores`) change the ground. |

### DryLand

| Number | Value | What it does |
| --- | --- | --- |
| `StrataReach` | 48 | Blocks below the surface down to which stepped land's rock is laid in its layers. |
| `WholeDepth` | 4095 | As `StrataReach`, where only beds are laid (see `IsBedded`): down to sea level or the old rock. Beds keep their levels, so their lower edge must not follow the ground. |
| `SandCell` | 256 | Spacing, in blocks, of the points sand supply is worked out at (see `SandSupply`). |
| `FloorTolerance` | 0.12 | Height, in simulated blocks, above a closed basin's flat level up to which ground is still its floor. |
| `SteppedWeight` | 0.3 | Weight of the steps from which a column counts as stepped land (and its rock is laid in layers). |
| `BasinSandRise` | 3 | Height, in simulated blocks, above a closed basin's flat floor over which its sides come to hold all their sand. |

### Dunes

| Number | Value | What it does |
| --- | --- | --- |
| `SlipSlope` | 0.65 | Slope of a dune's slip face, rise over run (sand's angle of repose is about 33°). |
| `MaxHeight` | 13 | Tallest dune, in world blocks of a world 256 high, where sand is plentiful. |
| `RidgeSpacing` | 150 | Spacing of transverse ridges, in blocks, for the tallest dunes; smaller dunes stand closer. |
| `LinearSpacing` | 260 | Spacing of linear dunes, in blocks. |
| `BarchanCell` | 110 | Side of the squares that each hold at most one barchan, in blocks. |
| `RidgeSupply` | 0.45 | Sand supply below which dunes are lone barchans, and above which they join into ridges. |
| `SheetSupply` | 0.08 | Supply below which no sand lies at all. |
| `WindBendWavelength` | 3200 | Length scale, in blocks, over which the wind's direction bends. |
| `RegimeWavelength` | 22000 | Length scale, in blocks, of how settled the wind is (one direction or two). |

### FrozenGround

| Number | Value | What it does |
| --- | --- | --- |
| `PatchyBelow` | -1 | Mean temperature at the ground, in °C, below which frozen ground lies in patches. |
| `WholeBelow` | -7 | Mean temperature at the ground, in °C, below which the ground is frozen everywhere. |
| `GentleSlope` | 0.07 | Slope, as rise over run, up to which the ground is as frozen as its climate allows, and from which it is not taken as lowland. |
| `SteepSlope` | 0.14 | Slope from which ground is too steep for permafrost to show. |
| `Edge` | 0.35 | Share from which a column is frozen. |
| `PolygonSpacing` | 21 | Spacing of the middles of the polygons, in blocks. |
| `MoistRain` | 95 | Rain (0 to 255) from which polygons have muddy troughs over ice; drier ones have borders of stones. |
| `PingoSpacing` | 900 | Pingos are placed one or none in each square of this side, in blocks. |
| `PingoShare` | 0.6 | Share of those squares that hold a pingo, where the ground suits one. |
| `PingoTemperature` | -3 | Warmest mean temperature at the ground, in °C, a pingo stands at. |
| `PingoCountry` | 0 | Warmest mean temperature at sea level, in °C, of country with pingos: they belong to cold lowlands, not to cold heights. |
| `SmallestPingo` | 22 | Smallest radius of a pingo, in blocks. |
| `LargestPingo` | 52 | Largest radius of a pingo, in blocks. |
| `Beside` | 30 | Farthest to the side a column is read, in blocks. |

### GlacialDeposits

| Number | Value | What it does |
| --- | --- | --- |
| `DrumlinPatch` | 1024 | Side of the squares drumlins are placed in, in blocks. |
| `DrumlinSpacingAlong` | 520 | Spacing of drumlins along and across the ice's flow, in blocks. |
| `DrumlinSpacingAcross` | 210 | Distance from one drumlin to the next across the ice's flow, in blocks, before each is moved a little. |
| `DrumlinIce` | 4 | Least ice thickness, in simulated blocks, over a drumlin. |
| `DrumlinSlope` | 0.035 | Steepest ground, in simulated blocks per block, a drumlin stands on. |
| `FieldWavelength` | 5000 | Wavelength, in blocks, of the noise that gathers drumlins into fields. |
| `EskerPatch` | 2048 | Side of the squares eskers start in, in blocks; at most one each. |
| `EskerIce` | 3 | Least ice thickness, in simulated blocks, where an esker starts. |
| `EskerChance` | 0.55 | Chance that a square under the ice has an esker. |
| `EskerStep` | 24 | Length of one step of an esker's course, in blocks. |
| `EskerLongest` | 1950 | Longest and shortest esker, in blocks (shorter ones are left out). |
| `EskerShortest` | 360 | Least length of an esker, in blocks; shorter ones are left out. |
| `EskerTries` | 10 | Spots tried for an esker's start in each square. |

### GlacialLandforms

| Number | Value | What it does |
| --- | --- | --- |
| `CirqueRadius` | 420 | Radius of a cirque, in blocks: most real cirques are 0.5 to 1.5 km across. |
| `TarnDepthMin` | 1 | Least and most depth, in simulated blocks, of a cirque's floor below its lip (the tarn's depth). |
| `TarnDepthMax` | 2.5 | Greatest depth of a tarn below its lip, in simulated blocks. |
| `MaxCirqueCut` | 7 | Deepest a cirque is dug into the ground, in simulated blocks: high up the land is stretched taller (see `Relief`), so a few simulated blocks are tens of blocks in the world there. |
| `CirqueChance` | 0.85 | Chance that a glacier's head has a cirque. |
| `CirqueBack` | 2 | Cells upstream from a glacier's head to the middle of its cirque. |
| `SideShare` | 0.4 | A side valley hangs only where it carries at most this share of the ice of the trough it joins. |
| `HangShare` | 0.55 | Share of the difference in ice thickness between trough and side valley that the side valley's floor is left above the trough's. |
| `MaxHang` | 6 | Highest step, in simulated blocks, a hanging valley is left above the trough. |
| `MinHang` | 1.5 | Lowest step, in simulated blocks, worth making. |
| `SideStreamKm2` | 0.3 | Drainage area, in km², a side stream without its own glacier needs to be left hanging. |
| `HangGrade` | 0.006 | Least fall of a hanging valley's floor towards its lip, in simulated blocks per block. |
| `MaxHangCells` | 1500 | Most cells a hanging valley's raised floor may take. |
| `MaxRimStep` | 0.75 | With `confined` hanging valleys, how far a raised floor may stand above ground beside it that it does not drain to, in simulated blocks: more, and its edge would show as a wall. |
| `LipCells` | 3 | With `confined` hanging valleys, cells from the lip within which the floor may drop off to the trough. |
| `MoraineIce` | 2 | Ice thickness, in blocks, from which a cell counts as under the glacier for its moraines. |
| `MoraineShare` | 0.25 | Height of a moraine, in simulated blocks, as a share of the thickest ice beside it. |
| `MoraineMin` | 1.2 | Least and most height of a moraine ridge, in simulated blocks. |
| `MoraineMax` | 4.5 | Greatest height of a moraine ridge, in simulated blocks. |
| `MoraineBreaks` | 900 | Wavelength, in blocks, of the noise that breaks moraine ridges into stretches with gaps. |

### Glaciers

| Number | Value | What it does |
| --- | --- | --- |
| `IceAgeCooling` | 7 | How much colder the ice age was than the game's climate, in °C. |
| `IceLineTemperature` | -3 | Mean yearly temperature at the equilibrium line, in °C. |
| `LapseRate` | 1 / (1.5 * 4.25) | Fall of the game's temperature with height, in °C per block (on a world 256 blocks high). |
| `LowestIceLine` | -40 | Lowest equilibrium line given, in blocks (below sea level: snow builds up even at the shore). |
| `SparedLowlandLine` | 14 | Lowest equilibrium line given where the lowland is spared (see the constructor), in the simulation's blocks: about where it lies at 9 °C at sea level on a world 384 blocks high. Ice then gathers on hills and ranges and flows down from them, however cold it is. |
| `FjordReach` | 3000 | Distance from the open sea, in blocks, up to which glaciers cut as deep below sea level as they can, where the lowland is spared. |
| `FjordEnd` | 9000 | Distance from the open sea, in blocks, from which glaciers no longer cut below sea level, where the lowland is spared. |
| `InlandBedRise` | 1.0 / 1500 | Rise of the lowest glacier bed farther inland than `FjordEnd`, in the simulation's blocks per block. |
| `NoIce` | 400 | Equilibrium lines above this height, in blocks, are taken as no ice at all: no land reaches them. |
| `ClimateCell` | 1024 | Spacing of the points the climate is read at, in blocks; it changes slowly, so it is interpolated between them. |

### GroundSlope

| Number | Value | What it does |
| --- | --- | --- |
| `Spacing` | 16 | Distance between lattice points, in blocks; it divides the planning grid's cells, whose corners then need one point each. |
| `Reach` | 24 | Distance on each side of a lattice point over which its slope is measured, in blocks. |
| `Remembered` | 1024 | Lattice points each thread remembers; a power of two. |

### Gullies

| Number | Value | What it does |
| --- | --- | --- |
| `Spacing` | 260 | Distance between neighbouring large gullies, in blocks. |
| `DepthShare` | 0.22 | Depth of the largest gullies, as a share of the room above sea level. |
| `Sets` | 3 | Sets of gullies, each smaller than the one before it. |
| `SetDepth` | 0.42 | Depth of each set as a share of the one before it. |
| `SetSpacing` | 0.45 | Spacing of each set as a share of the one before it. |
| `MostCut` | 0.6 | Share of its height above the valley floor that one set of gullies takes from ground near the floor: all sets together take less than the whole, so gullies end above the valley they run into. |
| `CrestSlope` | 0.01 | Slope of the simulated land, as rise over run, up to which ground is crest or flat and has no gullies. |
| `FlankSlope` | 0.06 | Slope from which gullies are cut to their full depth. |
| `SaddleDepth` | 0.45 | Depth of the saddles in crests, as a share of the largest gullies' depth. |
| `BoldSaddleDepth` | 0.8 | The same with `BoldRanges`, whose ranges have broader tops. |
| `SaddleSpacing` | 170 | Distance over which crests rise and fall between peaks and saddles, in blocks. |
| `PatchReach` | 1.5 | Distance from its middle at which a patch of waves has faded out, as a share of the spacing: where the weight in `Waves` reaches 0. |
| `Lattice` | 16 | Distance between the points whose heights give the land's slope, in blocks; the planning grid's cells are a multiple of it. |
| `Remembered` | 16384 | Points each thread remembers; a power of two, enough for several rows of a planning grid, so its corners are read once. |

### Karst

| Number | Value | What it does |
| --- | --- | --- |
| `SmallCell` | 96 | Side of the squares that hold at most one small sinkhole or tower each, in blocks. |
| `WideCell` | 384 | Side of the squares that hold at most one wide hollow each, in blocks. |
| `RockCell` | 512 | Spacing of the points the rock and climate are read at, in blocks; both change slowly. |
| `RockShare` | 0.25 | Limestone share from which the ground's rock is laid as limestone. |
| `RockReach` | 48 | Deepest that limestone is laid, in blocks. |
| `TowerTemperature` | 15 | Mean temperature at sea level, in °C, at which towers begin to stand; full from `TowerWarmth` warmer. |
| `TowerWarmth` | 5 | See `TowerTemperature`. |
| `TowerSeaDepth` | 14 | Deepest sea, in blocks, towers stand in. |
| `NoPond` | int.MinValue | No pond in a sinkhole. |
| `UpstreamStretch` | 1.9 | How far a swallow hole reaches up its stream's bed, as a multiple of its radius: the stream has cut its bed down towards it. |
| `NarrowestSwallow` | 44 | Radius of the smallest swallow holes, in blocks. |
| `WidestSwallow` | 62 | Radius of the largest swallow holes, in blocks. |
| `RimWobble` | 0.3 | Share by which a sinkhole's outline swings in and out of its circle. |

### Lakes

| Number | Value | What it does |
| --- | --- | --- |
| `BlockCells` | 16 | Cells per side of the squares that each hold at most one lake: 1 km at 64-block cells. |
| `MinAreaKm2` | 0.8 | Drainage area, in km², a valley needs at the sill to hold a lake. |
| `GlacialChance` | 0.7 | Chance that a square in or just below the ice-age glaciers' valleys holds a lake. |
| `DistrictChance` | 0.35 | Chance that a square holds a lake at the heart of a lake district, away from the glaciers. |
| `DistrictWavelength` | 24000 | Wavelength, in blocks, of the noise that gathers lakes away from the glaciers into districts. |
| `GlacialIce` | 2 | Ice thickness, in blocks, from which a valley counts as glacial (see `Dig`'s ice). |
| `IceReach` | 0.85f | Share of the ice's thickness kept for each cell further downstream: glacial lakes reach a few cells past the ice's end (moraines). |
| `DeepGain` | 1.5f | How much deeper a basin is dug in worlds with deep lakes, for the same reach up the valley: the floor along the valley's lowest ground sits this many times the basin's depth below the sill instead of once, so the water's middle is deep and only its edges shallow. The shore moves out only a little (the water reaches ground up to gain / (1 + gain) of the depth above the sill instead of half). Tuned on offline counts. |
| `MaxCells` | 3000 | Most cells one lake's basin takes. |
| `SillRamp` | 3 | Cells along the valley over which a basin deepens from its sill, so the sill itself stays a bar of undug ground. |
| `MinLevel` | 1.5f | Lowest lake surface, in simulated blocks above sea level. |
| `MinFloor` | 0.5f | Lowest lake floor, in simulated blocks above sea level: lakes are fresh water standing above the sea, never reaching below it. |
| `BowlKnee` | 0.5f | With bowls (see `Dig`), the share of the room between a lake's level and `MinFloor` down to which a basin keeps the depths it was dug to; deeper than that, depths are drawn together so the deepest point just reaches the lowest floor and the bed slopes on down to it instead of lying flat. |
| `BowlShoreDepth` | 0.25f | Least depth, in simulated blocks beyond a lake's own least depth, that a bowl keeps under a lake's shore cells (see `Bowl`). |
| `RimHeight` | 0.3f | Height, in simulated blocks, that ground beside lower land outside a basin keeps over the lake, so the water does not run out there. |
| `SameLevel` | 0.01f | Water levels closer than this, in simulated blocks, are one lake's. |
| `SitesPerSquare` | 3 | Sills tried in each square, best first, until one holds a lake. |
| `Retries` | 2 | Times a basin too big for `MaxCells` is tried again at half the depth. |

### LandscapeWorld.Building

| Number | Value | What it does |
| --- | --- | --- |
| `RegionShift` | RegionCell * RegionCore / 2.0 | Shifts the coarse layer's squares by half their side, so the middle of the usual world of 1,024,000 blocks, where players start, lies well inside one of them. |

### LowlandMap

| Number | Value | What it does |
| --- | --- | --- |
| `Cell` | 64 | Spacing of the points, in blocks. |

### Mesas

| Number | Value | What it does |
| --- | --- | --- |
| `ThinLayer` | 7 | Thinnest layer, in world blocks of a world 256 high (scaled with the world's height). |
| `ThickLayer` | 13 | Thickest layer, in world blocks of a world 256 high. |
| `ThicknessWavelength` | 9000 | Length scale, in blocks, of how the layers thicken and thin. |
| `Dip` | 1.6 | How far the layers dip up or down over the land, in layers, either way. |
| `DipWavelength` | 24000 | Length scale, in blocks, of the layers' dip. |
| `BenchShare` | 0.62 | Share of a layer, from its base, that wears to a flat bench (the top of the cap below). |
| `BenchRise` | 0.06 | How far each bench still rises across its width, as a share of the layer. |
| `ScreeTop` | 0.42 | Share of a layer's height reached at the top of the scree slope, at the cliff's foot. |
| `CliffShare` | 0.035 | Share of a layer, below its top, over which the cliff rises: the less, the steeper. |
| `RemnantLayers` | 1.7 | Most a remnant stands above the land around it, in layers (see `RemnantAt`). |
| `MesaWavelength` | 700 | Length scale, in blocks, of mesas: the larger remnants. |
| `ButteWavelength` | 240 | Length scale, in blocks, of buttes and spires: the smaller remnants, and the bays in mesas' edges. |

### OreGround

| Number | Value | What it does |
| --- | --- | --- |
| `Richest` | 3 | Highest factor given. |
| `Poorest` | 0.3 | Lowest factor given. |

### PlainsClimate

| Number | Value | What it does |
| --- | --- | --- |
| `PlainsTop` | 90 | Height above the sea, in blocks of a world 384 high or more, up to which land counts as plains and its whole height is lifted. |
| `MountainFoot` | 190 | Height above the sea, in the same blocks, from which land counts as mountains and gets no lift. |
| `WarmthPerBlock` | 1 / 1.5 | Units of the game's climate map's temperature (4.25 to a °C) the air cools per block. |
| `RainPerBlock` | 0.5 | Units of the climate map's rain (0 to 255) the game adds per block above the sea. |

### Rainfall

| Number | Value | What it does |
| --- | --- | --- |
| `Cell` | 1024 | Spacing of the points rain and ground are worked out at, in blocks; read smoothly between them. |
| `Fetch` | 48 | How far upwind the air is followed, in cells (about 49 km): by then its earlier history has worn off. |
| `SeaRecharge` | 6000 | Distance over open sea, in blocks, in which dry air makes up about two thirds of its missing moisture. |
| `LandDrying` | 30000 | Distance over flat land, in blocks, in which moist air loses about two thirds of what it can lose there. |
| `InlandMoisture` | 0.36 | Moisture the air settles at far inland, on a world with plenty of sea, as a share of sea air's: rain that falls on land partly evaporates and falls again. |
| `AllLandMoisture` | 0.5 | The same on a world that is all land, whose air has no sea to draw on. |
| `PlentyOfSea` | 0.7 | Land share up to which `InlandMoisture` holds; above it the moisture rises to `AllLandMoisture`. |
| `ClimbLoss` | 2.4 | How much moisture climbing takes out of the air, per unit of height climbed (a high coastal range is about 1 high). |
| `ClimbRain` | 2.0 | How much more rain falls where the land rises along the wind, per unit of height per `SlopeRun`. |
| `SinkDrying` | 2.2 | How much rain fails where the air sinks behind high ground, per unit of height per `SlopeRun`. |
| `LowlandUplift` | 0.3 | Uplift up to which land is lowland that the air crosses without climbing. |
| `SlopeRun` | 3 * Cell | Distance along the wind, in blocks, the land's rise is measured over. |
| `SeaAirRain` | 1.55 | How wet sea air over flat ground is, before rain levels off towards the wettest the game knows: rain of w comes out as 1 - e^-w of the game's 0 to 255, so this gives about three quarters of it. |
| `StormShare` | 0.9 | How much wetter or drier than usual whole regions are, either way, as a share: storms keep to tracks, so some country far from any range or sea gets more of them than the rest. |
| `StormWavelength` | 26000 | Length scale, in blocks, of the storm tracks' pattern. |
| `WindSpread` | 0.4 | Angle, in radians, between the three winds that are averaged, so ranges cast soft shadows, not streaks. |
| `LocalShare` | 0.25 | Share of the game's own rain noise that is kept on top, for patches of wetter and drier ground. |
| `WetCoastRain` | 170 | Rain, 0 to 255, from which a coast counts as wet (see `IsWetCoast`). |
| `CoastReach` | 4000 | Farthest a wet coast reaches inland, in blocks. |
| `ShadowRain` | 80 | Rain, 0 to 255, up to which land behind high ground counts as a rain shadow (see `IsRainShadow`). |
| `ShadowContrast` | 1.6 | How many times wetter than the shadow the land across the high ground must be. |
| `ShadowReach` | 9000 | How far upwind the wetter side of the high ground is looked for, in blocks. |

### Riverside

| Number | Value | What it does |
| --- | --- | --- |
| `MaxReach` | 110 | Widest riverside strip, in blocks from the channel's edge. |
| `WetHeight` | 4 | Height above the river's water, in blocks, up to which the ground is fully watered. |
| `DryHeight` | 11 | Height above the river's water, in blocks, from which the river no longer waters the ground. |
| `LeastValleyKm2` | 0.1 | Drainage area, in km², from which a valley without a planned river waters its floor at all. |
| `FullForest` | 0.8 | Forest density (0 to 1, as in the game's forest map) of a fully watered riverside. |
| `ClearBank` | 1.5 | Blocks beside the channel left without trees, so trunks do not stand in the water. |
| `WatersideShare` | 0.5 | Share of a river's strip (see `ReachFor`) that floods keep wet enough for willows. |
| `WatersideHeight` | 5 | Height above the river's water, in blocks, from which the ground is too dry for willows. |

### RiversideTrees

| Number | Value | What it does |
| --- | --- | --- |
| `WillowColdest` | 1 | Lowest mean temperature black willow grows at, in °C: about that of Manitoba. |
| `WillowWarmest` | 23 | Highest mean temperature black willow grows at, in °C: about that of southern Texas. |

### RockLayers

| Number | Value | What it does |
| --- | --- | --- |
| `Cell` | 32 | Spacing of the points the geology is read at, in blocks; between them it is interpolated. |
| `BedThickness` | 11 | Mean thickness of a flat bed, in blocks of a world 256 high. |
| `FoldedBeds` | 12 | Beds in one period of a folded belt (`BandPeriod`): the first half are its hard band, the rest its soft one. |
| `DipRun` | 2.7 | Blocks a folded bed moves towards the range for each block down: about a 20 degree dip. |
| `PipeSpacing` | 700 | Kimberlite pipes are placed one or none in each square of this side, in blocks. |
| `StepBeds` | 26 | Thickness of beds over old rock from which land is stepped in full (see `BedsAt`), in blocks of a world 256 high: two of the thicker layers of `Mesas`. |
| `GraniteEdge` | 0.45 | How far into a granite body (0 outside, 1 inside) steps are gone: a little before its granite starts. |
| `GraniteFade` | 0.35 | Stretch before `GraniteEdge` over which steps fade out. |
| `PipeShare` | 0.3 | Share of those squares that hold a pipe, on an old continental interior. |
| `IslandArcReach` | 3 | What the strength of an arc between two oceanic plates is multiplied by to give how far a place belongs to it. Strengths run far below 1 on land (maps of four worlds: half of all island arc under 0.12, continental arcs 0.15 at most, rifts 0.5), where the volcanoes' own chances are raised the same way. |
| `ContinentalArcReach` | 6 | As `IslandArcReach`, for arcs on a continent. |
| `RiftReach` | 2 | As `IslandArcReach`, for rifts. |
| `KeptAcross` | 128 | Readings kept, on a side of the square of places they are kept for: 4 km. |
| `Beds` | 128 | Flat beds kept, half of them below sea level; more than the tallest world needs. |

### Scarps

| Number | Value | What it does |
| --- | --- | --- |
| `SiteSpacing` | 7000 | One scarp (or row of cuestas) is placed, or none, in each square of this side, in blocks. |
| `ShiftReach` | 640 | Distance from a face's middle, in blocks, within which `Shift` moves the ground it reads. |
| `FootReach` | 110 | Ground this far from a face's middle on its low side, in blocks, is drawn up to the face's foot. |
| `LipReach` | 190 | Ground this far from a face's middle on its high side, in blocks, is drawn up to the face's lip. |
| `RampHalf` | 64 | Distance either side of a face's middle over which a tile's corners ramp up, in blocks: one cell, so slanting faces are not stepped. |
| `GapAreaKm2` | 1.5 | Drainage area, in km², from which a stream keeps its bed through a rising scarp (see `Raise`). |
| `GapSlope` | 0.035 | Slope of the sides of the gap such a stream keeps, in simulated blocks per block. |
| `CapErodibility` | 0.35 | Erodibility of the rock behind a scarp's lip, as a share of the rock around: the hard layer or fresh fault block that holds the face up. |
| `CapReach` | 700 | How far behind the lip that hard rock reaches, in blocks. |
| `SeaClearance` | 1500 | Least distance, in blocks, between the open sea and any part of a scarp's face. |
| `LongestHalf` | 7500 | Half the greatest length of a scarp, in blocks: how far from its middle one may reach. |
| `DeepestBack` | 6500 | Greatest distance behind a scarp's face at which it still changes the ground, in blocks. |
| `RowSpacing` | 1700 | Distance between the rows of scarps of one cuesta country, in blocks. |

### Sediment

| Number | Value | What it does |
| --- | --- | --- |
| `TransportShare` | 3 | Gradient a stream needs to carry its load onward, as a multiple of the gradient it would wear to under the uplift its load comes from (before `FrontShare` scales it down where the ground rises nearly as fast). Above 1 because the land stops growing before rising and wearing fully balance, so its channels are steeper than the balanced gradient; tuned on previews. |
| `FrontShare` | 1.0 | Streams lay down sediment only on ground rising more slowly than this share of the mean uplift over their drainage area, and lay down most where it barely rises: the plains and basins beyond a range's front. Inside a range, where the ground rises about as fast as the ground upstream, the gradient needed falls to nothing. |
| `MinChannelKm2` | 1.5 | Drainage area, in km², from which a stream lays down sediment: smaller ones are hillslope gullies. |
| `MaxDepth` | 10 | Thickest fill, in blocks, laid in one place. |
| `MinSpreadSlope` | 0.0015 | Least sideways fall of a fill, in blocks per block, so lowland fills stay within their valleys instead of spreading across whole plains. |
| `MaxSpreadSlope` | 0.05 | Most sideways fall of a fill, in blocks per block (steep fans stay fans, not mounds). |
| `MaxSpread` | 4000 | Farthest a fill spreads from the channel that laid it, in blocks. |
| `DryFanGain` | 0.8 | How much steeper, as a share, a stream on fully dry land needs its bed to carry its load (see `Aridity`): floods there are short and carry far more sediment than water, and the fans they build at range fronts are steeper and thicker, joining along the range's foot into a bajada. |
| `DryDepthGain` | 0.5 | How much thicker, as a share, a fill may lie on fully dry land. |
| `LeastDepth` | 0.05f | Fill thinner than this, in blocks, is left out. |

### SharedDrainage

| Number | Value | What it does |
| --- | --- | --- |
| `ClimbCost` | 1000 | Cost of climbing one block of the finished land on the way to the sea, in blocks of distance. The river cuts through what it climbs, so it goes far around before it digs deep. Not in a source: of 0 to 1000, the value that left the shallowest trenches on test worlds. |
| `DearHeight` | 19 | Height above the sea, in blocks of the finished land, at which a way costs twice what it does at sea level, so water crossing a filled hollow keeps to its low ground. Not in a source: values from half to twice this gave the same rivers on test worlds. |
| `Stretch` | 2.4 | Blocks of the finished land to a simulated block, for costs only. Not in a source: about what `Relief` gives lowland in a world 384 blocks tall. |
| `SquareBlocks` | 65536 | Side of the squares the wide layer is routed in, in blocks: 4 river tiles at their default size, which then agree exactly. |
| `SeaMapMargin` | 32 | Coarse cells the coarse map is routed over beyond each of its squares: 131 km, to reach a sea from the middle of a continent. |
| `SeaMapSide` | LandscapeWorld.RegionCore + 2 * SeaMapMargin | Cells along each side of the coarse map: one square with its margins. |
| `MostKept` | 16 | Routed squares kept in memory of each kind; past that all are let go and those needed are routed again. |
| `CourseFromKm2` | 20 | Smallest basin, in km², of a river whose way is followed upstream (see `Course`). Not in a source. |
| `CourseCells` | 43 | Wide-layer cells a river's way is followed upstream: about the side of a river tile. |
| `SharedCourseKm2` | 100 | Smallest basin, in km², of a river that is followed from tile to tile (see `Courses`). Not in a source: about the size from which a river is wide enough for a break to show. |
| `MostCellsOutside` | 4 | Most wide-layer cells a river may run outside a rectangle and still count as running along its edge. |

### Shores

| Number | Value | What it does |
| --- | --- | --- |
| `Water` | -1 | Height, relative to sea level, of the top of the sea's water (the water's top block is one below sea level). |
| `Cell` | 8 | Side of a patch cell, in blocks. |
| `Core` | 128 | Cells each patch owns along a side. |
| `Halo` | 64 | Extra cells read around a patch's own area, so its edges do not change the coast it owns. |
| `BeachSmoothing` | 3 | Radius of the smoothing that gives a low coast its wave-straightened outline, in cells (three box passes). |
| `BarrierSmoothing` | 20 | Radius of the smoothing whose outline barriers and bay-mouth bars follow, in cells (three box passes). |
| `CliffFrom` | 8 | Relief, in blocks above the water within `ReliefReach` cells, from which a coast starts to be cliffed. |
| `CliffTo` | 20 | Relief from which a coast is fully cliffed, where the waves are strong. |
| `ReliefReach` | 8 | Cells around a point in which its relief is measured (the highest ground there). |
| `WideReliefReach` | 25 | Cells around a point in which the relief that keeps barriers away is measured. |
| `CliffSlope` | 3.5 | Steepest rise of a cliff face, in blocks per block. |
| `BarrierDepth` | 6 | Deepest water, in blocks, in which barriers are built. |
| `EstuaryAreaKm2` | 12 | Drainage area, in km², from which a river ends in an estuary. |
| `MaxEstuaryLength` | 480 | Farthest an estuary reaches inland, in blocks (within a patch's margin). |
| `ExposureStep` | 128 | Spacing of the points exposure is measured at, in blocks. |
| `RayStep` | 256 | Length of one step of an exposure ray, in blocks. |
| `RaySteps` | 24 | Steps of an exposure ray. |
| `RayFreeSteps` | 3 | Steps at a ray's start over which land does not block it (the point may stand a little inland). |
| `RayDirections` | 16 | Directions exposure rays are cast in. |
| `FullyOpen` | 7 | Open directions out of `RayDirections` for full exposure. |
| `SeaValue` | 18 | Game ocean value from which a ray is over open sea (about 6 blocks deep on a world 256 high). |
| `DeepSeaValue` | 45 | Game ocean value from which a ray has reached deep open sea and counts as fully open (about 15 blocks deep). |
| `FullFetch` | 3000 | Fetch, in blocks, over which a direction counts as fully open. |

### SinkingStreams

| Number | Value | What it does |
| --- | --- | --- |
| `MinAreaKm2` | 0.9 | Smallest basin, in km², of a stream that is swallowed: smaller ones may carry no river at all. |
| `MaxAreaKm2` | 5 | Largest basin, in km², of a stream that is swallowed: larger rivers cut down faster than their beds leak. |
| `SiteCells` | 24 | Side, in cells, of the squares that hold at most one swallow hole each. |
| `SiteShare` | 0.7 | Share of those squares with a fitting stream that get one. |
| `MinDryCells` | 6 | Shortest dry valley between a swallow hole and its spring, in cells. |
| `MaxDryCells` | 22 | Longest dry valley, in cells. |
| `SideStreamKm2` | 0.25 | Basin, in km², of a side stream that ends the dry valley: the spring rises above where it comes in. |
| `SteepestBed` | 0.07 | Steepest bed, as rise over run, a stream is swallowed on. |

### UpstreamInflow

| Number | Value | What it does |
| --- | --- | --- |
| `Margin` | 49152 | Land routed around the rectangle, in blocks each way. Not in a source: about the size of the largest basins on the simulated continents at the default landcover (up to about 2,500 km² on test worlds, some 50 km across), so their whole area upstream of a tile is counted. |

### ValleyNetwork

| Number | Value | What it does |
| --- | --- | --- |
| `MinAreaKm2` | 0.25 | Drainage area, in km², from which a stream gets a shaped valley. |
| `FloodplainWidths` | 2.0 | Floor half-width beyond half the channel's width, in channel widths, on a gentle reach. |
| `GentleSlope` | 0.004 | Stream gradient (rise over run) up to which the floor has its full width. |
| `SteepSlope` | 0.03 | Stream gradient from which the floor is only the channel itself. |
| `MaxFloorHalfWidth` | 96 | Widest floor half-width, in blocks. |
| `MinSideReach` | 40 | Horizontal reach of the valley sides beyond the floor, in blocks, for the smallest streams. |
| `SideReachPerFloor` | 0.5 | Extra side reach per block of floor half-width. |
| `WanderCells` | 0.35 | Farthest a stream line is moved off the grid's corners, in cells, so straight runs wander. |
| `WanderBlocks` | 160 | Length scale of the wander, in blocks. |
| `OpenRelief` | 100 | Relief returned where no valley reaches, in blocks. |
| `TerraceShare` | 0.6 | Share of the sediment under a valley floor that its river has since cut back down through, where it has terraces. |
| `MaxTerraceCut` | 8 | Deepest a river cuts into its own fill, in blocks. |
| `TerraceStep` | 2 | Height of each terrace step above the one below, in blocks. |
| `RiserShare` | 0.3 | Share of each terrace step's width taken by the slope up to the next tread. |
| `TerraceWidthPerCut` | 9 | Width of the terraced band beside the floor, in blocks per block the river has cut into its fill. |
| `TerraceMinAreaKm2` | 2 | Drainage area, in km², from which a river cuts terraces into its fill. |
| `TerraceReachBlocks` | 3000 | Length scale, in blocks, of the stretches of valley that have terraces and those that do not. |
| `ClimateFill` | 4 | Fill, in blocks, that gentle reaches of rivers are taken to have laid down and cut back into even where no fan or basin fill lies: the ice ages' meltwater and the sea's rise and fall made most lowland rivers fill their valleys and cut down again, more than once, which is why terraces line so many of them. |
| `FullFillDepth` | 4 | Floors on this many blocks of sediment are the widest: a river wanders freely across its own fill. |
| `FillWidening` | 1.0 | How much wider a floor on thick sediment is, as a share of its width elsewhere. |
| `DryNarrowing` | 0.6 | How much narrower, as a share, a valley floor is on fully dry land (see `Aridity`): rare floods cut down rather than spread, so dry-land rivers run in canyons and washes instead of across wide floodplains. |
| `DrySteepening` | 0.5 | How much shorter, as a share, the valley sides' reach is on fully dry land, so canyon walls are steep. |
| `SweepingAreaKm2` | 0.3 | Drainage area, in km², from which a stream's floods sweep dunes off the ground beside it. |
| `SweptEdge` | 40 | Width, in blocks, over which the sand thickens from none to all of it beyond the strip floods keep clear. |
| `OutletCut` | 0.5f | Most that the floor of a valley leaving a lake drops below the lake's level per grid corner by cutting into its own fill, in simulated blocks (see `LakeBases`); where the land itself falls faster, the floor does too. |
| `LakeRimCells` | 2 | Corners around a lake over which valley floors stay at its level, so none lies below it at the shore. |
| `LakeDepth` | 0.75f | Ground this much above its filled level is a lake, not a stream. |

### Volcanoes

| Number | Value | What it does |
| --- | --- | --- |
| `SmallCell` | 1600 | Side of the cells arc and rift volcanoes are placed on, in blocks: at most one volcano each. |
| `BigCell` | 8000 | Side of the cells hotspot volcanoes are placed on, in blocks. |
| `SmallReach` | 2600 | Farthest an arc or rift volcano reaches from its centre, in blocks. |
| `BigReach` | 6000 | Farthest a hotspot volcano reaches from its centre, in blocks. |
| `StratoCurve` | 5 | Steepness of a stratovolcano's flank profile: the summit slope is about this many times height over radius. |
| `MaxAmount` | 6 | Most volcanoes asked for, as a multiple of the default (the config's amount times the world's geologic activity). |
| `DefaultGeologicActivity` | 0.05 | The game's geologic activity world setting at its default, "Rare", for which volcanoes are as many as the config's amount says. |
| `HeatReach` | 1.3 | How far a volcano's heat reaches, as a multiple of its radius (see `HeatAt`). |
| `MinRockDepth` | 4 | Least depth, in blocks, of the volcanic rock under a volcano's surface. |
| `SitesPerBigCell` | 5 | Possible sites along each side of a big cell. |
| `CoreFull` | 0.3 | Share of a volcano's radius out to which its middle is fully hot (see `CoreHeatAt`). |
| `CoreEdge` | 0.6 | Share of a volcano's radius at which its middle's heat has fallen to 0. |
| `VentFull` | 96 | Most blocks from a volcano's centre at which its vent is fully hot (see `VentHeatAt`). |
| `VentEdge` | 224 | Blocks from a volcano's centre at which its vent's heat has fallen to 0 (see `VentHeatAt`). |

### WetlandPlants

| Number | Value | What it does |
| --- | --- | --- |
| `CypressTemperature` | 13 | Temperature, in °C, from which swamps grow bald cypress; colder ones grow river birch. |
| `PapyrusTemperature` | 23 | Temperature, in °C, from which papyrus takes over from the reeds of milder climates. |
| `WillowShare` | 0.35 | Share of a swamp's trees that are black willow, in games that have it. |
| `SwampSpacing` | 7 | Spacing of the points a swamp's trees may stand at, in blocks. |
| `MangroveSpacing` | 6 | Spacing of the points a mangrove's trees may stand at, in blocks. |
| `AddedMangroveSpacing` | 8 | The same for the mangroves of another mod, which are about twice the size of this mod's own. |
| `RedMangroveOnly` | 0 | Distance inland of the sea's edge, in blocks, up to which mangroves are nearly all red. |
| `BlackMangroveMostly` | 40 | Distance inland, in blocks, from which mangroves on ground out of the water are mostly black. |
| `SmallestMangrove` | 0.55 | Smallest size a mangrove of another mod is grown at; 1 is its typical size. |
| `LargestMangrove` | 1.4 | Largest size a mangrove of another mod is grown at. |
| `TallMangroveTemperature` | 25 | Temperature at sea level, in °C, from which such mangroves reach their full size. |
| `BogSpacing` | 13 | Spacing of the points a bog's few stunted trees may stand at, in blocks. |

### Wetlands

| Number | Value | What it does |
| --- | --- | --- |
| `Cell` | 64 | Spacing of the points flatness, streams and climate are read at, in blocks. |
| `ClimateCell` | 512 | Spacing of the points the climate is read at, in blocks. |
| `Edge` | 0.35 | Share from which a column is part of a wetland. |
| `FenTemperature` | 5 | Temperature, in °C at the ground's own height, below which river wetlands are fens and above which they are swamps or marshes. |
| `WarmestBog` | 10 | Warmest a bog grows, in °C at the ground's own height. |
| `Coldest` | -7 | Coldest an inland wetland is, in °C at the ground's own height: colder ground stays frozen. |
| `MangroveTemperature` | 20 | Temperature at sea level, in °C, from which sheltered coasts grow mangroves instead of salt marsh. |
| `SmallestStream` | 1 | Smallest basin, in km², of a stream with wetlands on its valley floor. |
| `MarshTop` | Shores.Water | Height, relative to sea level, of a salt marsh's top: level with the sea's top water block. |
| `MarshInland` | 170 | Farthest a salt marsh reaches inland from the land's own water line, in blocks. |
| `MarshSeaward` | 67 | Farthest a salt marsh reaches out over the shallow sea floor from there, in blocks. |

## Rivers

### BraidedReaches

| Number | Value | What it does |
| --- | --- | --- |
| `MinAreaKm2` | 5 | Smallest drainage, in km², of a river that braids: about 8 blocks wide. |
| `MaxSlope` | 0.035 | Steepest valley a river braids in; steeper ones are held in rock. |
| `BankfullShare` | 3 | Bankfull flow over `Discharge`, as for the depth of a full channel (`BankfullDepthGain`). |
| `SlopeReach` | 32 | Points either way over which the valley's slope is measured. |
| `BedWidths` | 2.4 | Half the width of a braided bed, in widths of the single channel, and its bounds in blocks. |
| `MinHalfBed` | 14 | Least half width of a braided bed, in blocks. |
| `MaxHalfBed` | 60 | Greatest half width of a braided bed, in blocks. |
| `FloorAbove` | 4 | Ground of the valley floor may lie this far above or below the water, in blocks, where bars are laid. |
| `FloorBelow` | 2 | How far below the water the valley floor may lie where bars are laid, in blocks. |
| `LookEvery` | 3 | Points between two looks across the valley floor. |
| `EvenReach` | 20 | Points either way over which the river's bends are evened out for the bed's middle line. |
| `MinLength` | 30 | Shortest braided reach, in points. |
| `EndEase` | 10 | Points at each end over which the bed widens from the single channel. |
| `CountryBlocks` | 2500 | Size, in blocks, of the stretches of country whose rivers braid and those whose do not, and the share that do. |
| `CountryShare` | 0.6 | Share of the country whose rivers may braid. |
| `SwingLength` | 10 | Length of a side channel's swing across the bed, in half widths of the bed: it crosses at up to about 30 degrees. |
| `MainShare` | 0.65 | Width of the main channel in a braided reach, as a share of its single channel's. |

### ChannelSettler

| Number | Value | What it does |
| --- | --- | --- |
| `MinCut` | 4 | Banks at least this many blocks above the estimated water mark a channel cut into a slope. Not in a source; chosen to leave ordinary lowland banks (one to three blocks) alone. |
| `MinGain` | 2 | A spot must be at least this many blocks lower to be worth moving to. Not in a source. |
| `Spread` | 6 | Points on each side a wanted move is held over, so a short low spot moves a stretch of river. |
| `Ease` | 12 | Points on each side a move is eased over: at the 8-block spacing, a 32-block move bends in over about 100 blocks, a gentle curve rather than a jog. Not in a source. |
| `MinBendWidths` | 2.0 | Tightest bend a move may leave, in channel widths. Real bends have a radius of about two to three channel widths (Leopold and Wolman 1960, "River meanders", GSA Bulletin 71(6)); 2 is the lower end of that. |
| `MinBendRadius` | 16 | Tightest bend a move may leave, in blocks, however narrow the river. Not in a source. |

### DeltaPlanner

| Number | Value | What it does |
| --- | --- | --- |
| `MinAreaKm2` | 25 | Smallest rain-weighted drainage area, in km², that builds a delta: about a 13-block river. Orton and Reading (1993), "Variability of deltaic processes in terms of sediment supply, with particular emphasis on grain size", Sedimentology 40, describe deltas on rivers of every size, down to small fan deltas, wherever a river brings sediment onto a low coast. The exact cut-off is not in the source: a scan of 125 tiles on five seeds (0.8.1) found only one river mouth over 100 km² (the old value), because coasts in a world with much ocean split the land into many small basins, while 25 to 100 km² mouths came about ten per seed. |
| `LargeAreaKm2` | 250 | Drainage area, in km², from which a delta gets a second pair of distributaries. Not in the source. |
| `ReceivingWaterBlocks` | 512 | Shortest stretch of water, in blocks along the river, that counts as the lake or sea a delta builds into. Not in the source; shorter stretches are ponds the river crosses, which trap little of its sediment. |
| `MinApexDistance` | 192 | Shortest distance, in blocks, from the apex to the water for a delta to have room to spread. |
| `PondBlocks` | 128 | Longest stretch of water, in blocks along the river, that counts as a pond the apex can lie beyond. Not in the source. |
| `BranchWaterPoints` | 12 | Points in a row in water that end a distributary when ponds are crossed (96 blocks at the default spacing, more than a routing cell across). Not in the source. |
| `ReportAreaKm2` | 5 | Smallest drainage area, in km², whose mouth the report measures the apex of even without a delta. |
| `MaxApexRise` | 6 | Highest ground at the apex above the water, in blocks, for the coast to count as low. Not in the source. |
| `ApexWidths` | 12 | Apex distance inland, in river widths at the mouth. Not in the source. |
| `DischargeExponent` | 0.69 | Exponent linking discharge to drainage area (see `Discharge`). |

### InflowLevels

| Number | Value | What it does |
| --- | --- | --- |
| `SamplesPerSide` | 6 | Samples along each side of a wide-layer cell. |
| `ValleyShare` | 0.25 | Share of a cell's samples that must lie at or under a level for it to count as the valley a river follows there: a pit or pond beside the river is smaller. Not in a source: with 0.1 single ponds pulled rivers down to sea level on a test world, and 0.5 missed the valley itself. |

### OxbowLakes

| Number | Value | What it does |
| --- | --- | --- |
| `MinAreaKm2` | 3 | Smallest drainage, in km², of a river with oxbows: about 7 blocks wide. |
| `TryEvery` | 10 | Planned points between two places where an oxbow may lie, and the share of them that try to have one. |
| `Share` | 0.25 | Share of the places tried that have an oxbow. |
| `SlopeReach` | 32 | Points either way over which the water may fall only `MostFall` blocks for the river to be a lowland one (512 blocks in all). |
| `MostFall` | 1 | Most blocks the water may fall over the reach looked at. |
| `PlainAbove` | 4 | Ground around an oxbow may lie this far above or below its water, in blocks: a flood plain. |
| `PlainBelow` | 1 | How far below an oxbow's water the ground around it may lie, in blocks. |
| `LeastGap` | 4 | Least land between an oxbow and any channel, in blocks. |
| `EndShare` | 0.18 | Share of an oxbow's length at each end over which it narrows away. |

### PlanningGrid

| Number | Value | What it does |
| --- | --- | --- |
| `LakeSearchBand` | 6 | With lake finding, cells whose centre is at most this many blocks above the sea are searched for ponds and lakes. Not in a source: vanilla's lowland hollows that fill with water lie on land within a few blocks of the sea's level. |
| `LakeSearchSteps` | 4 | Spots searched across a low cell, each way (so 4 × 4 per cell). |
| `LakeSearchMinWet` | 4 | Searched spots under water that make a cell a lake cell. Not in a source: a quarter of the cell, so water that fills a good part of a cell is routed through, and a puddle in a corner is not. |
| `InflowSearchCells` | 8 | Cells either way along the edge searched for one that leads into the grid (see `InflowCell`): 8 cells is 512 blocks at the default size. |
| `InflowSearchDepth` | 16 | Rows of cells inward from the edge searched, one after another, until one leads into the grid (see `InflowCell`). |
| `InflowLeadSteps` | 24 | Steps a cell's flow is followed to see that it leads into the grid rather than straight back out of it. |
| `ValleyWideningPasses` | 2 | How many times wider than one cell the valleys erosion cuts are, each side. Not in the source; two cells (128 blocks) gives valley sides that lean back from the river at hill-like slopes. |
| `LakeRise` | 30 | How much higher another way out may lie, in blocks, for a river to take it rather than run up into a lake that stands above its ground, where its water would have to stand above the land for kilometres. Not in a source: 10 left more such rivers on test worlds than 30 did, and 30 made them rarer than before `SharedFlow`. |
| `SharedRiverKm2` | 20 | Basin, in km², from which a river takes the shared way to the sea; smaller streams run to the nearest such river as on any grid. Not in a source: sent the shared way too, small streams on flat land ran side by side for kilometres, and 8 left more of them than 20. |
| `PitReach` | Landscape.Karst.WidestSwallow * Landscape.Karst.UpstreamStretch | Distance from a hole's middle, in blocks, within which the ground may be the pit's own: its depth is not carried down the trench, which would draw other rivers in. |
| `ValleyTrench` | 2 | How far below the ground a vanishing stream's valley is laid for routing, in blocks: more than the land's block-scale roughness. |
| `SwallowReach` | 2.5 | Farthest, in cells, the cell a stream vanishes in may lie from its swallow hole, and the one it returns in from its spring. |
| `MostSwallowedKm2` | 1.6 * Landscape.SinkingStreams.MaxAreaKm2 | Largest basin, in km², a stream at a swallow hole may have here and still vanish: this grid can lay the divides of gentle land elsewhere than the land's own tile did. |
| `WidestSwallowedKm2` | 24 | The same, in km², where nothing smaller reaches the hole: this grid sometimes runs a river from the next valley, or from beyond the land's tile, past it. Not in a source: above the 8 to 17 km² of such rivers in test tiles. |
| `MaxDryCells` | 48 | Most cells a dry valley is followed from its swallow hole to its spring. |
| `LeakyHeadKm2` | 1.2 * Landscape.ValleyNetwork.MinAreaKm2 | Least basin, in km², from which a stream starts on rock that leaks (see `MatchHeads`). |
| `FlatPatternBlocks` | 384 | Wavelength, in blocks, of the pattern water follows across flat ground. Not in the source; about the size of vanilla's smaller hills, so streams wander over a plain instead of crossing it in straight lines. |

### PlungePools

| Number | Value | What it does |
| --- | --- | --- |
| `MinFall` | 6 | Least drop, in blocks between two planned points, that counts as a waterfall. |
| `PoolPoints` | 2 | Points of the pool, from the foot of the fall on. |
| `DepthShare` | 0.25 | The pool's depth as a share of the fall, and its bounds in blocks. |
| `LeastDepth` | 2 | Least depth of a plunge pool, in blocks. |
| `MostDepth` | 7 | Greatest depth of a plunge pool, in blocks. |
| `Margin` | 1.5 | How much wider the pool is than the river, in blocks each side. |

### RiverForms

| Number | Value | What it does |
| --- | --- | --- |
| `EdgeMargin` | 128 | Blocks from the tile's edge within which nothing is changed. Not in a source: more than the strip past a shared edge that a neighbouring tile copies (`TileStitcher`) and the reach of a river's banks together. |

### RiverGorges

| Number | Value | What it does |
| --- | --- | --- |
| `MinAreaKm2` | 1.5 | Smallest drainage, in km², of a river that cuts a gorge: about 5 blocks wide. |
| `FallReach` | 80 | Planned points over which a river must fall far enough (640 blocks at the default spacing). |
| `MinFall` | 8 | Least and greatest fall, in blocks, gathered into a gorge. |
| `MaxFall` | 40 | Greatest fall gathered into a gorge, in blocks. |
| `Share` | 0.6 | Share of the fast falls that have a gorge; the rest stay runs of rapids. |
| `MinRetreat` | 16 | Least and greatest distance, in points, the fall has worn back past the top of the steep reach. |
| `MaxRetreat` | 64 | Greatest distance the fall has worn back, in points. |
| `MinLength` | 20 | Shortest gorge, in points. |
| `Spacing` | 120 | Points along a river between two gorges. |
| `FloorShare` | 0.25 | Share of the fall the river still makes along the gorge's floor, as rapids. |
| `Narrowing` | 0.6 | The channel's width in a gorge, as a share of its width elsewhere; it is as much deeper. |
| `FootEase` | 6 | Points at the foot over which the channel widens again. |
| `PoolPoints` | 2 | Points of the pool under the falls. |
| `PoolMargin` | 2.5 | How much wider that pool is than the river above, in blocks each side. |
| `TwoStepFall` | 12 | Falls at least this high may come in two steps, `StepPoints` apart. |
| `StepPoints` | 4 | Points between the two steps of a high fall. |
| `LeastWall` | 4 | Walls lower than this get the ordinary walkable bank. |

### RiverTilePlanner

| Number | Value | What it does |
| --- | --- | --- |
| `SmoothingPasses` | 3 | Corner-cutting passes applied to grid paths; three turn 64-block steps into gentle curves. |
| `MinOutletLakeKm2` | 1.0 | Smallest lake, in km², that rivers end in. Not in the source; smaller ponds are crossed instead, because vanilla scatters many small below-sea-level hollows that would otherwise each swallow a tiny basin. |
| `MinOceanKm2` | 100.0 | Smallest body of water, in km², that rivers end in when lakes drain (see `LakesDrain`): the sea, or an inland sea. Smaller lakes fill up and spill, so a river entering one leaves it again at its lowest shore and carries on to the sea, as lakes in wet climates do. Not in the source; well above vanilla's largest lakes and well below its oceans. |
| `EaseJunctionPoints` | 6 | Points over which a junction that moved is eased back into the line. Not in a source. |
| `MaxSwingPerWavelength` | 0.15 | Bends a centre line into gentle meanders: a sideways offset that swings with a wavelength and amplitude set by the river's width, kept within half a routing cell so the river stays in its valley. A tributary's end stays on its parent's line. Source: Leopold and Wolman (1960), "River meanders", Geological Society of America Bulletin 71(6): wavelength 10.9 W^1.01, amplitude 2.7 W^1.1 (W = channel width). Largest sideways swing as a share of the wavelength. Not in the source; below Leopold and Wolman's 0.25 so small streams, whose wavelength is held at two routing cells, do not turn into tight zigzags. |
| `MinBendWidths` | 2 | Smallest bend radius, in channel widths, that `EaseBends` leaves (see `LimitBends`). |
| `CalmReach` | 16 | Points over which a meander eases out before water, each way. Not in a source: 16 points (128 blocks at the default spacing), about one lowland bend. |
| `GorgeMinAreaKm2` | 20 | Radius of the centre line's bend at a point, in blocks, measured over about one channel width each way (at least `MinBendReach` blocks): arc length over the angle turned; infinite on a straight reach. Smallest drainage, in km², of a river that is squeezed through gorges (see `SqueezeThroughGorges`). Not in a source: below it the channel is only a few blocks wide. |
| `GorgeWallHeight` | 6 | Height above the water, in blocks, from which the ground beside a channel counts as a rock wall (see `SqueezeThroughGorges`). Not in a source: a cliff a player cannot step up. |
| `GorgeRimHeight` | 10 | Height above the water, in blocks, the walls must reach a little further out for the reach to be a gorge. Not in a source. |
| `GorgeEase` | 6 | Planned points either way over which a gorge's narrowing and deepening are spread, so they come and go gradually. |
| `MinBendReach` | 6 | Shortest reach either way, in blocks, over which a bend's radius is measured (small streams' wobbles are shorter). |
| `LowlandSwingPerWavelength` | 0.3 | Largest sideways swing as a share of the wavelength on lowland reaches. Not in the source; keeps the swing within Leopold and Wolman's amplitude (2.7 W^1.1 over 10.9 W, about 0.25) plus room for irregular bends, and brings the most winding lowland reaches to a sinuosity of about 1.7 to 2.0, as on real lowland rivers (Danube, Rhine, Elbe main stems measured against the plan). |
| `LowlandSlope` | 0.001 | Valley slope at or below which a river meanders fully, and at or above which it keeps the narrow swing. |
| `SteepSlope` | 0.01 | Valley slope from which a river keeps the narrow swing. |
| `WobbleWavelength` | 45 | Wavelength, in blocks, of the small wander of streams under 5 blocks wide, and its swing as a share of it (about 1.15 sinuosity). Not in the source; small real streams measured against the plan wander on 30 to 60 m. |
| `WobbleShare` | 0.12 | Swing of the small wander, as a share of its wavelength. |
| `WobbleShareWide` | 0.25 | The small wander's share once meanders keep within bends: single-octave noise averages about a quarter of its full swing, so 0.12 gave a sinuosity near 1.03 on small streams; 0.25 brings it to about 1.1 to 1.15. |
| `WanderSwingMin` | 3.5 | Smallest and largest sideways swing, in blocks, of a small stream's wander on its carrier wave. Not in a source: a swing of about 5.5 blocks on a 45-block wave gives the sinuosity of about 1.15 measured on small real streams; the tightest bend, about 7 to 9 blocks, is eased to two widths like any other. |
| `WanderSwingMax` | 7 | Greatest swing of a small stream's wander, in blocks. |
| `WanderLengthSpread` | 0.2 | Share by which a small stream's wander wavelength varies either way, and the length of the slow noise varying it, in blocks. |
| `WanderNoiseLength` | 180 | Length of the slow noise that varies the wander, in blocks. |
| `BendLengthSpread` | 0.35 | With `IrregularBends`: share by which a bend's wavelength varies either way along a river, and the length of the noise varying it, in wavelengths. Real meander trains vary their spacing by about a third either way about the mean of some 10 to 14 widths (Leopold and Wolman (1960), "River meanders", GSA Bulletin 71, 769-794, fig. 1 scatter); 0.35 is used. |
| `BendLengthNoise` | 2.5 | Length of the noise that varies the bends, in bend wavelengths. |
| `BendSkew` | 0.18 | With `IrregularBends`: largest skew of a bend, as the share of a third harmonic added to its swing (Kinoshita (1961), the skewed and flattened sine-generated curve, in Parker, Sawai and Ikeda (1982), "Bend theory of river meanders. Part 2", J. Fluid Mech. 115, 303-314). Not in the source as a number: about the skew of natural bends there. |
| `IrregularWanderSpread` | 0.45 | With `IrregularBends`: share by which a small stream's wander wavelength varies either way. Not in a source. |
| `WanderCalmLength` | 420 | With `IrregularBends`: length, in blocks, of the noise that quiets a small stream's wander in stretches. Not in a source. |
| `WobbleFullWidth` | 4 | Stream widths, in blocks, below which the small wander is full and above which it is gone. |
| `WobbleFadeWidth` | 8 | Stream width, in blocks, from which the small wander is gone. |
| `MaxMouthExtension` | 768 | Furthest a river mouth is traced past the end of its planned line, in blocks. |
| `OpenWaterPoints` | 8 | Planned points in a row that must lie over water for it to count as the open sea (64 blocks at the default spacing). |
| `MouthCornerReach` | 120 | Reach of the curve that rounds the corner where a traced mouth leaves its river, in blocks along the line on each side of the corner. Real bends have a radius of about two to three channel widths (Leopold and Wolman 1960, "River meanders", GSA Bulletin 71(6)); this is long enough that even a 60 degree turn of a wide lowland river bends at least that gently. The value itself is not in the source. |
| `SlopeWindow` | 8 | Points on each side used to measure the water surface slope (8 points = 64 blocks at the default spacing). |

### SharedCourses

| Number | Value | What it does |
| --- | --- | --- |
| `Reach` | 10 * LandscapeWorld.WideCell | Farthest a river may keep from its shared course along x and z, in blocks: a river follows the land's own valleys, which the shared map is too coarse to see. |
| `EndReach` | 1.5 * LandscapeWorld.WideCell | Farthest a river may come in or leave from where its shared course does, in blocks: half the shared cell it runs through and the cell beside it. |
| `Wall` | 100000 | Height given to land out of a river's reach, in blocks: above any world. |
| `Bank` | 1000 | Height added to the land where a neighbour's rivers are used but has none, in blocks: crossed only where there is no other way. |
| `MostRise` | 3 | How much higher than its best way out, or than the ground it came through, a river may be led to keep to its neighbours' rivers, in blocks. |
| `GuideCost` | 0.05f | Share of the usual cost to follow a neighbour's river. |

### TileStitcher

| Number | Value | What it does |
| --- | --- | --- |
| `Band` | 1536 | Width of the band along each edge where the neighbour's rivers are used, in blocks. Not in a source. |
| `JoinReach` | 640 | Furthest apart, in blocks, two river ends can be and still be joined at the inner side of the band. Not in a source. |
| `EasePoints` | 32 | Planned points over which a joined river eases onto its new course and level (256 blocks at the default spacing). Not in a source. |
| `PastEdge` | 64 | A lead tile's points this far past the shared edge are kept, so the river runs on across it. |
| `SnapReach` | 256 | Furthest a cut-off tributary end is moved to reach a river from the neighbour's plan, in blocks. Not in a source. |
| `CornerJoinReach` | 192 | Furthest apart, in blocks, two neighbours' river ends at a corner diagonal can be and still be joined. Not in a source. |
| `CornerJoinRise` | 2 | Most the joined river's water may start above the other's, in blocks. Not in a source. |
| `MendReach` | 1024 | True when following the joins downstream from one piece reaches another (joining them back would make a loop). Furthest, in blocks, a river that ends on dry land after stitching is led on to reach another river. Not in a source: about the largest disagreement between two neighbouring tiles' plans found on test worlds. |
| `MendRise` | 1 | Highest, in blocks, the river a loose end is led to may stand above the end's own water. Not in a source. |
| `MendEasePoints` | 96 | Planned points, at most, over which a mended end eases onto its new course (as many as the move needs, at 8 blocks a point). |
| `MaxDownhillCells` | 64 | Most planning grid cells a loose end is led along downhill (see `LeadDownhill`): 64 cells is 4 km at the default cell size. |
| `LooseTip` | 4 | Last points of another line that do not count as a river to end on (see `TouchesOther`). |
| `AlongsideGap` | 24 | Extra gap, in blocks, between the banks of two rivers that still counts as running alongside each other. Not in a source. |

## Rivers: shapes and sizes

### ChannelHeads

| Number | Value | What it does |
| --- | --- | --- |
| `AreaSlopeKm2` | 0.0002 | Threshold of drainage area (km²) times slope squared for a channel to begin. |
| `MinAreaKm2` | 0.02 | Smallest drainage area, in km², that starts a stream however steep the ground. Not in the source: about five 64-block planning cells, the least the grid can follow as a line. |
| `MinConvergence` | 2.0 | With hollows required, the least drainage a stream head needs, as a multiple of a strip one cell wide running the length of its flow path. Not in the source: 2 is the lowest value that cleared the combs on offline previews of the mod's own land. |

### ChannelShape

| Number | Value | What it does |
| --- | --- | --- |
| `BankReach` | 24 | Horizontal reach of the valley sides cut beside a channel, in blocks. |
| `LeveeReach` | 2 | Within this many blocks of the channel edge, ground lower than the water is built up into a bank. |
| `PondBankReach` | 3 | Width, in blocks beyond the channel edge, of the bank built where a pond touches a flowing river. Not in the source: wide enough to read as a strip of land between still and moving water. |
| `PondFillReach` | 64 | Reach, in blocks beyond the channel edge, within which small ponds beside a river are filled in with ground (see `FillPonds`). Not in the source: about the width of the lowland flats where vanilla's scattered sea-level hollows crowd a river. |
| `PondTouchReach` | 6 | With whole-pond filling, a pond is filled when any of it lies within this many blocks of a flowing channel's edge. Not in a source: just past the pond bank, so only ponds that crowd the river go. |
| `MaxFilledPondColumns` | 1600 | Largest pond, in block columns, that whole-pond filling fills; bigger water is a lake and stays. Not in a source: about a 40 by 40 block pond. |
| `LakeShoreReach` | 16 | Where a river runs beside water too big to fill, the strip of it filled into a shore, in blocks beyond the channel edge (wandering 40% either way). Not in a source: a natural levee a few blocks to a couple of dozen wide. |
| `PondFillWander` | 0.4 | How far the edge of the filled band wanders either way, as a share of `PondFillReach`. |
| `PondFillMaxReach` | PondFillReach * (1 + PondFillWander) | The farthest the filled band can reach beyond the channel edge, in blocks. |
| `ShoreWidth` | 1.5 | Width of the level shore beside the water, in blocks beyond the channel edge: ground here is cut down to the water's own level, like a vanilla lake shore, so animals and players can walk straight out of the river and drink from it. Not in the source; chosen so every channel has at least one level ring of shore. |
| `GentleBankReach` | 4 | Horizontal reach of the gentle lower bank beyond the shore, in blocks. |
| `GentleBankSlope` | 0.5 | Lower bank steepness: blocks of rise per block of distance. Not in the source; half a block per block, so the first steps up from the water come every second block instead of every block. |
| `BankSlope` | 1.0 | Valley side steepness above the lower bank: blocks of rise per block of distance. Not in the source; chosen so banks are walkable slopes rather than walls. |
| `GorgeWallSlope` | 4 | Steepness of the walls kept beside a channel in a gorge, in blocks of rise per block of distance. Not in a source: near-vertical rock. |

### RiverHydraulics

| Number | Value | What it does |
| --- | --- | --- |
| `BankfullDepthGain` | 2 | How many times `Depth` the deepest point of a full channel lies below the water, in worlds with deep water. `Depth` is the mean depth at `Discharge`, but a channel is cut to hold its bankfull flow, about 3 times that at 100 km² (which gives 3^0.4, about 1.55 times the depth, by the same exponent), and the half-ellipse the channel is carved as (`BedTop`) has a mean depth of pi/4 of its deepest point. 1.55 x 4/pi is about 2. Checked against regional bankfull curves: about 1.1 m mean bankfull depth at 100 km² (Dunne and Leopold (1978), "Water in Environmental Planning", fig. 16-18), where this gives a 1.4 m deepest point and a 1.1 m mean. |
| `MaxGorgeFactor` | 4 | Most times deeper than its ordinary reaches a river runs where rock walls squeeze it narrower (see `GorgeFactor`). Source: in bedrock canyons the flow plunges into scoured pools; Venditti et al. (2014), "Flow in bedrock canyons", Nature 513, 534-537, measured pools in the Fraser River's canyons about 3 to 4 times the depth of the reaches between; the Congo's lower canyon is over 200 m deep, some 10 times its alluvial reaches (Jackson et al. (2009), "Three-dimensional flow structure and bed morphology in large elongate meander loops"; Oberg et al. (2009), Congo flow measurements). 4 is used: the largest rivers a game world holds are far smaller than the Congo. |
| `ManningRoughness` | 0.035 | Roughness of a natural channel with some stones and weeds. Source: Chow (1959), Open-Channel Hydraulics, table 5-6: natural streams, clean and winding, n = 0.033 to 0.045; 0.035 is used. |
| `MinSlope` | 0.0002 | Gentlest water surface slope used for speed; flatter reaches are treated as this. |

### StreamPowerErosion

| Number | Value | What it does |
| --- | --- | --- |
| `AreaExponent` | 0.5 | Drainage area exponent. |
| `Steps` | 40 | Time steps per run. Not in the source; enough for incision to work its way from the coast into the hills at the strengths used here, while a 16 km tile still erodes in about a second. |
| `RouteEvery` | 5 | Flow is routed again every this many steps, as valleys deepen and capture neighbours. |
| `BaseRate` | 0.1 | Incision per step for K = 1 and 1 km² of drainage over one cell length, in the same units as the heights. Not in the source; tuned on predicted vanilla terrain so hills are cut by gullies and valleys some 5 to 30 blocks deep, soft rock more than hard, while vanilla's lowland (mostly within a few blocks of sea level) barely changes. |
| `Layers` | 16 | Layers of rock hardness stored per cell, each `LayerThickness` blocks deep. |
| `LayerThickness` | 4 | Depth of each stored layer of rock hardness, in blocks. |
