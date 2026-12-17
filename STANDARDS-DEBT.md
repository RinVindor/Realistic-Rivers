# Standards debt

Accepted-but-flagged items (see standards.md). Clear them when the code is next touched or the reason goes away.

| Rule | Where | Why | Clears when |
|---|---|---|---|
| Q4, Q14 | `src/Vanilla/VanillaSeed.cs` | `IWorldManagerAPI.SeedWorldgen` exists only in 1.23; looked up by name once, falls back to `Seed` on 1.22. | 1.22 support is dropped. |
| Q12 | `src/Vanilla/` (LandformPicker, ProvincePicker, VanillaPositionRandom, TerrainSampler, RockSampler) | Short mirrors of vanilla worldgen steps so terrain can be predicted on other threads without touching vanilla's shared state. Each cites the vanilla type it follows. | Vanilla offers a thread-safe way to sample terrain. |
| Q4 | `src/Terrain/StoryAreas.cs` | `GenMaps.forceLandforms` (private) is the only record of where story locations forced land; read by name once, cached, and story levelling switches off with a log line if it is missing. | The game offers a public way to read forced landform areas. |
