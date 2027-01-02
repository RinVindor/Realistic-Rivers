# Realistic World

The words this mod uses for the land it plans on, the rivers it plans, and what it builds into each chunk.

## Land

**Ground**:
The land rivers are planned on and chunks are filled from: for each column, its height, whether salt water stands there, and its rain. A world has exactly one, chosen when its **world settings** are locked: the **vanilla prediction** or **own land**.
_Avoid_: terrain source, sampler, heights

**Vanilla prediction**:
The **ground** the game's own terrain step would build, worked out ahead of time without generating the chunk.
_Avoid_: vanilla terrain, estimate, GenTerra heights

**Own land**:
The **ground** of worlds that use the mod's own terrain, grown by the landscape simulation and fitted to the game's sea.
_Avoid_: simulated terrain, custom terrain, own terrain heights

**Erosion**:
Valleys cut into the **vanilla prediction** before rivers are planned. **Own land** has its valleys already and is not eroded.
_Avoid_: reshaping, cut (for the whole process)

**Bedrock**:
How hard the rock under **own land** is, from the plates (`Landscape/Bedrock.cs`): an erodibility the landscape simulation wears the land by, so streams cut deep into soft rock and leave hard rock standing. Not the rock blocks, which are **plate rock**.
_Avoid_: rock strata, rock layers

**Plate rock**:
The rock blocks under **own land**, from the same plates as **bedrock** (`Landscape/RockLayers.cs`), laid over the game's rock strata. A place's **geology** is how much of each plate setting it has (range core, folded belt, rift, shield and so on); ores follow it too (`Landscape/OreGround.cs`). Worlds locked before 0.9.70 keep the game's strata.
_Avoid_: bedrock (that is only the hardness)

**Glaciers**:
The ice age's glaciers on **own land** (`Landscape/Glaciers.cs`): the snow line at each place comes from the game's sea-level temperature, 7 °C colder. Above it ice builds up and flows down the valleys, cutting them into U-shaped troughs, below sea level near the open sea only. The snow line never falls onto the lowland, however cold it is (worlds locked before 0.9.50: it does, and cold land is worn flat).
_Avoid_: snow, ice blocks (the game places those itself)

**Fjord**:
A glacial trough on **own land** that ends below sea level, so the sea fills it although the ocean map calls it land. Its water is salt water and rivers end at it as at the sea.

**Sediment** (alluvium):
What rivers lay down on **own land** where they leave ground that rises fast for ground that barely rises (`Landscape/Sediment.cs`): alluvial fans at range fronts, valley floors and basins filled flat. Laid on the wide layer; tiles keep it smooth, and valley floors on it are wider. Worlds locked before 0.9.25 have none.
_Avoid_: silt (that is lakes filling up in the simulation)

**Lake** (raised lake):
A lake above sea level on **own land** (`Landscape/Lakes.cs`): a basin dug behind a sill in a valley, many and deep where the ice-age glaciers were, a few in lake districts elsewhere. Its surface is level; the planner reads it from the **ground** (`GroundColumn.LakeTop`), and rivers cross it at that level and leave over its outlet. Worlds locked before 0.9.27 have none; in worlds locked before 0.9.51 rivers do not know the part of a lake that lies over the ocean map.
_Avoid_: pond (the game's small hollows of water, filled in beside rivers), sea

**Terrace**:
A step of flat ground along a valley side on **own land**, left where a river cut back down into its own fill (`ValleyNetwork`): on sediment, and on gentle reaches of rivers from 2 km², along some stretches of valley and not others.

**Shore** (wave-shaped coast):
The coast of **own land** as the waves reshape it (`Landscape/Shores.cs`), laid over the land near the water line as chunks are filled: beaches and dunes on low coasts, sea cliffs with platforms, stacks and shingle coves where high ground faces the waves, barrier islands with lagoons and bay-mouth bars on shallow seas, estuaries where big rivers meet the sea. Needs continents from the plates. Worlds locked before 0.9.26 have none.
_Avoid_: beach (only one kind of shore), coastline (the water line itself, before or after the waves)

**Exposure**:
How open the sea before a shore is to the waves, 0 to 1 (`Shores.ExposureAt`): from the fetch: how far the sea runs from the shore in each direction before meeting land (up to 3 km, or to deep open sea). Strong on headlands and open coasts, weak in bays and straits.

**Limestone country** (karst):
Patches of **own land** whose rock dissolves in rain (`Landscape/Karst.cs`): laid as limestone, with sinkholes, wide hollows, **swallow holes** and **springs**, and in warm climates limestone towers. Laid over the land as chunks are filled; rivers are planned knowing the swallow holes but not the scattered sinkholes and towers, which keep off streams. Worlds locked before 0.9.52 have none.
_Avoid_: limestone (alone: the game has limestone layers elsewhere too)

**Swallow hole**:
A bowl on a stream's own bed in **limestone country** where the stream vanishes underground (`Landscape/SinkingStreams.cs`), with a steep wall across the end of its valley. The valley below, down to the **spring**, is dry.
_Avoid_: sinkhole (those take no stream), pit

**Spring**:
Where the water of a **swallow hole** comes back up, farther down the same valley. In the river plan the water is carried there, so the river below has its whole basin.
_Avoid_: source (any river's start)

**River landform**:
A **gorge**, **braided reach** or **oxbow lake**, added to a tile's finished river plan (`Planner/RiverForms.cs`), at least 128 blocks inside the tile's edge. Worlds locked before 0.9.54 have none.

**Gorge**:
A narrow cut with steep walls, below a waterfall that has worn its way upstream (`Planner/RiverGorges.cs`). Older worlds also mark a reach squeezed between rock walls as gorge, without a fall.
_Avoid_: canyon (the wide stepped valleys of dry land)

**Braided reach**:
A stretch where a river on a steep, wide valley floor splits into **side channels** that part and join again on a bed of gravel (`Planner/BraidedReaches.cs`).
_Avoid_: delta (the branches at a river's mouth, which do not join again)

**Bar**:
The ground between the channels of a **braided reach**: bare gravel level with the water, or older and grown over a block higher.

**Oxbow lake**:
Still water in a bend a lowland river has left (`Planner/OxbowLakes.cs`), closed off from the river by land.
_Avoid_: pond, lake (alone)

**River-laid ground**:
What rivers left on the land they built on **own land** (`Landscape/Alluvium.cs`), laid by `GroundLayerSystem` after the game's soil: a **fan** (gravel of the range it comes from), a **floodplain** (deep soil, rich soil, muddy old channels and **clay beds**) or an older plain. Which clay a bed holds is decided by `FloodplainClays` from the deposits loaded, never from a list of names. Worlds locked before 0.9.80 have none.
_Avoid_: silt, alluvium (in text players read)

**Permafrost**:
Ground that stays frozen all year in cold lowlands on **own land** (`Landscape/FrozenGround.cs`): frozen soil and ground ice under a layer that thaws, polygons of troughs or stones on level ground, and **pingos** (hills with a core of ice). Worlds locked before 0.9.80 have none.
_Avoid_: frost (that is the game's look of open ground in winter)

**Wetland**:
Waterlogged ground on **own land** (`Landscape/Wetlands.cs`), laid as chunks are filled; rivers are planned without it. Inland: **swamp** (wooded, on mild or warm valley floors), **marsh** (the same, open with reeds), **fen** (cold valley floors, thin peat), **bog** (cool flat ground fed by rain alone, deep peat). On coasts the waves do not reach: **salt marsh** (grass level with the sea, cut by tidal creeks) and **mangrove** (its trees, where it is warm: another mod's where one brings them, else built from kapok). Worlds locked before 0.9.55 have none.
_Avoid_: marsh for all of them (only the open reedy kind), pond

**Stretch**:
How **own land**'s simulated heights are raised before they are fitted to the world (`Landscape/Relief.cs`): low ground keeps about its height, higher ground is raised more and more, so hills and ranges stand tall while coasts and valley floors stay low. Worlds locked before 0.9.24 have none; since 0.9.73 inland plains stay lower and ranges climb to the top of the world at a steady rate (`GentleHeights`). Since 0.9.75 ranges stand wherever plates push together, deep inland too (`BoldRanges`).
_Avoid_: exaggeration, vertical scale (that is the world height / 256 factor applied after it)

**Gully**:
A cut that runs down the flank of a high range on **own land**, with sharp spurs beside it (`Landscape/Gullies.cs`), added as columns are built, finer than the simulation's cells. The low places it leaves in a crest are saddles. Only with `GentleHeights`; without steps between them since 0.9.78 (`SeamlessGullies`), and cut no deeper than the water they drain to since 0.9.79 (`GulliesEndAtWater`).
_Avoid_: valley (those are simulated), crag, ravine (the game's own ravines are caves)

## Rivers

**Tile**:
A square of the world, 16 km across by default, whose rivers are planned together and on their own.
_Avoid_: region, area, plan

**Routing grid**:
The coarse grid over a **tile** on which flow is routed and drainage area summed, 64 blocks a cell by default.
_Avoid_: planning grid cells, heightmap

**Shared drainage**:
The map of the way to the sea that every **tile** of **own land** takes the direction of its rivers from (`Landscape/SharedDrainage.cs`), worked out over hundreds of kilometres so neighbouring tiles agree.
_Avoid_: global routing, flow map

**Shared course**:
The way of a large river through a **tile**, laid on its **routing grid** before the other land is routed so that it comes to and goes on from the rivers of the neighbours that lead (`Planner/SharedCourses.cs`, `Planner/NeighbourRivers.cs`).
_Avoid_: forced path, guide

**Chain**:
One unbranched stretch of river on the **routing grid**, from a source or a junction down to where it joins a larger river or reaches water.
_Avoid_: segment, branch, reach

**Planned point**:
One point on a **chain**'s centre line, with everything the plan knows there: width, depth, water level, slope.
_Avoid_: node, sample, path point (for the finished point)

**Seam**:
A **tile** edge, where neighbouring tiles' plans must agree about every river that crosses it.
_Avoid_: border, tile boundary

**Prevailing wind**:
The one direction the wind mostly blows in a world; it brings the rain and shapes the dunes.
_Avoid_: storm direction

**Rain shadow**:
Dry land behind high ground, seen from where the **prevailing wind** comes from.
_Avoid_: lee desert

## Plants

**Riverside**:
The ground a river or a valley's groundwater keeps moist enough for closer woodland than the rain alone allows.
_Avoid_: riparian zone, bank (that is the channel's edge)

**Waterside**:
The part of a riverside that floods keep wet, next to the channel and little above it, where willows stand; oak and walnut mostly keep to the ground behind it.
_Avoid_: bank, wetland

**Strand**:
Where a column stands on its coast: how far inland, how open to the waves, and whether behind a beach or a cliff.
_Avoid_: coast info, shore data

## Building

**Column outcome**:
What a planned river does to one block column: how high solid ground stays, how high water stands and of what kind, where the bed and any waterfall go, or that the column is left alone.
_Avoid_: carve, column carve, column fill

**Column fill**:
Turning a column's **own land** height into rock and water in the terrain step. Not the same as a **column outcome**, which comes after it.
_Avoid_: fill loop

## Settings

**World settings**:
The river and land settings locked into a world the first time the mod runs in it, so new chunks keep meeting old ones.
_Avoid_: config, mod settings (those are the file new worlds start from)

**World feature**:
One behaviour in the **world settings** that arrived in a given version, with the value worlds locked before that version keep.
_Avoid_: flag, toggle, migration
