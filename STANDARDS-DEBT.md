# Standards debt

Accepted-but-flagged items (see standards.md). Clear them when the code is next touched or the reason goes away.

| Rule | Where | Why | Clears when |
|---|---|---|---|
| Q4, Q14 | `src/Vanilla/VanillaSeed.cs` | `IWorldManagerAPI.SeedWorldgen` exists only in 1.23; looked up by name once, falls back to `Seed` on 1.22. | 1.22 support is dropped. |
| Q12 | `src/Vanilla/` (LandformPicker, ProvincePicker, VanillaPositionRandom, TerrainSampler, RockSampler) | Short mirrors of vanilla worldgen steps so terrain can be predicted on other threads without touching vanilla's shared state. Each cites the vanilla type it follows. | Vanilla offers a thread-safe way to sample terrain. |
| Q4 | `src/Terrain/StoryAreas.cs` | `GenMaps.forceLandforms` (private) is the only record of where story locations forced land; read by name once, cached, and story levelling switches off with a log line if it is missing. | The game offers a public way to read forced landform areas. |
| Q4, Q14 | `src/Terrain/StoryGround.cs` | `WorldGenStoryStructure.schematicData` (internal) holds the one height the game adds to sea level when it places a story building, and the type of `Placement` is in another namespace in 1.23 than in 1.22; both are read by name once, and the buildings are left to the game, with a log line, if they are missing. | The game places story buildings on the ground, or offers a public way to set their height. |
| Q4, Q14 | `src/Terrain/TerrainSamplerBridge.cs` | Algernon's Terrain Sampler is an optional mod with no API to plug another terrain into; its `GetBlockColumnHeight` overloads and `WorldMapCoordinate.X/Z` are found by name once per world start and patched with prefixes, and left alone (with a log line) when missing. | The sampler offers a public way to register a height source. |
| Q4, Q14 | `src/Compat/FarseerTableFix.cs` | Farseer 1.4.0 (built for 1.22) never creates its `region` table on 1.23; its `FarRegionDB` methods and the game's protected `SQLiteDBConnection.sqliteConn` are found by name once at start, and the fix turns itself off when the shapes change. | Farseer supports 1.23 (then delete the file). |
| Q4 | `src/Gen/BeachTreeSystem.cs` | The game's tree and shrub steps (`GenVegetationAndPatches.genTrees`, `genShrubs`, private) offer no working hook to keep trees off a spot; found by name once at start and given their heights (`heightmap`, private) without the beaches, and left alone with a log line if they are missing. | The game asks its placement hooks for every tree, in both supported versions. |
