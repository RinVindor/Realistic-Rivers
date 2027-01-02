using System;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Planner;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// In worlds locked with <see cref="WorldRiverSettings.OwnTerrain"/>, takes the place of the game's terrain step
    /// (GenTerra): fills each new chunk column with plain rock up to the mod's own ground height, sea water below sea
    /// level where the game's ocean map says ocean and fresh water (or lake ice) elsewhere, and writes the height maps
    /// every later step reads. The game's later steps (rock strata, soil, caves, ores, plants, structures) then run on
    /// this land unchanged. GenTerra's handler is swapped for this one in the same place, so the order of the terrain
    /// pass stays the same; GenTerra itself is not patched.
    /// </summary>
    public class OwnTerrainSystem : ModSystem
    {
        private const int ChunkSize = 32;

        /// <summary>Type name of the game's terrain step, whose chunk handler this system replaces.</summary>
        public const string VanillaTerrainStep = "GenTerra";

        /// <summary>How often the land ahead of players is checked and built if missing, in milliseconds.</summary>
        private const int PrefetchIntervalMs = 2000;

        /// <summary>Land kept built around each player, in blocks: beyond any chunk view distance.</summary>
        private const int PrefetchReach = 2048;

        /// <summary>How far ahead of a moving player the land is built, in blocks, along the way they have been going.</summary>
        private const int PrefetchLead = 4096;

        /// <summary>Blocks a player must move between checks to count as moving; more than <see cref="TeleportBlocks"/> is a jump, with no way ahead.</summary>
        private const int MovedBlocks = 16;

        private const int TeleportBlocks = 2000;

        /// <summary>Lowest level ground of a story location, in blocks above sea level.</summary>
        private const int LowestStoryGround = 2;

        private ICoreServerAPI sapi;
        private GlobalConfig blocks;
        private SimulatedLand land;
        private GenerationFailures failures;
        private StoryAreas story;
        private StoryGround storyGround;
        private float oceanBlocksPerUnit;
        private long chunksFilled;
        private bool wavyCoasts;
        private bool storyShores;
        private long prefetchListener;
        private int prefetching;
        private int prefetchFailuresLogged;
        /// <summary>
        /// Threads that read one chunk column's land side by side (see <see cref="Fill"/>): a quarter of the logical
        /// processors, 1 to 4.
        /// </summary>
        private static readonly int FillThreads = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);

        private Dictionary<string, (double X, double Z)> lastSeen = new Dictionary<string, (double X, double Z)>();

        /// <summary>
        /// What the waves laid on the chunk columns filled but not yet given their soil (see <see cref="ShoreMaterialSystem"/>),
        /// by chunk column; only columns with some sand or shingle are listed.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Landscape.Shores.Material[]> shoreMaterials = new System.Collections.Concurrent.ConcurrentDictionary<long, Landscape.Shores.Material[]>();

        /// <summary>
        /// The volcanic rock of the chunk columns filled but not yet given their rock (see <see cref="VolcanicRockSystem"/>),
        /// by chunk column: per column the rock (<see cref="Landscape.Volcanoes.Rock"/>) in the top 4 bits and the depth
        /// in blocks below; only columns with a volcano are listed.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, ushort[]> volcanicRock = new System.Collections.Concurrent.ConcurrentDictionary<long, ushort[]>();

        /// <summary>
        /// How deep dry land's layered rock reaches under each column of the chunk columns filled but not yet given their
        /// rock (see <see cref="LayeredRockSystem"/>), by chunk column; only chunk columns with some are listed.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, ushort[]> layeredRock = new System.Collections.Concurrent.ConcurrentDictionary<long, ushort[]>();

        /// <summary>
        /// How deep the sand of dry land's dunes reaches under each column of the chunk columns filled but not yet given
        /// their sand (see <see cref="ShoreMaterialSystem"/>), by chunk column; only chunk columns with dunes are listed.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, ushort[]> sandDepths = new System.Collections.Concurrent.ConcurrentDictionary<long, ushort[]>();

        /// <summary>
        /// The columns of chunk columns filled this session that may hold wetlands, until <see cref="ReadWetlands"/> takes
        /// them; an empty array where there turned out to be none. About 100 KB each, so only so many are kept.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, SimulatedLand.Built[]> wetColumns = new System.Collections.Concurrent.ConcurrentDictionary<long, SimulatedLand.Built[]>();

        private const int MostWetColumns = 1000;

        /// <summary>
        /// What rivers and frost made of the ground of the chunk columns filled but not yet given their soil (see
        /// <see cref="GroundLayerSystem"/>), by chunk column; only chunk columns with some are listed.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, SimulatedLand.Layers[]> groundLayers = new System.Collections.Concurrent.ConcurrentDictionary<long, SimulatedLand.Layers[]>();

        /// <summary>Whether the game's terrain step has been replaced in this world.</summary>
        public bool Active { get; private set; }

        /// <summary>Why the mod's own terrain is not active, or null when it is.</summary>
        public string InactiveReason { get; private set; } = "the world has not started";

        /// <summary>Chunk columns filled with the mod's own land this session.</summary>
        public long ChunksFilled => Interlocked.Read(ref chunksFilled);

        /// <summary>Story location areas levelled on the mod's own land so far, or 0.</summary>
        public int StoryAreaCount => story?.Count ?? 0;

        /// <summary>The land shape in use, or null when the mod's own terrain is not active.</summary>
        public SimulatedLand Land => Active ? land : null;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>
        /// After the river planner (1.0) and so after every game world generation system: start-up handlers run in this
        /// order, so the game's region maps and landform data (GenMaps, 0.1) are set up before the planner reads them
        /// here, and the game's terrain step has registered the handler this system replaces.
        /// </summary>
        public override double ExecuteOrder()
        {
            return 1.01;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(OnInitWorldGen, "standard");
            prefetchListener = api.Event.RegisterGameTickListener(OnPrefetchTick, PrefetchIntervalMs);
        }

        public override void Dispose()
        {
            if (sapi != null && prefetchListener != 0)
            {
                sapi.Event.UnregisterGameTickListener(prefetchListener);
                prefetchListener = 0;
            }
        }

        /// <summary>
        /// Builds, in the background and below normal priority, the land around each online player and ahead of the way
        /// they are moving, so new chunk columns rarely wait for a tile (1 to 2 s each) to be built in the middle of
        /// chunk generation. The land is the same either way: this only builds it sooner. Runs on the main thread; one
        /// round of builds at a time.
        /// </summary>
        private void OnPrefetchTick(float deltaSeconds)
        {
            if (!Active)
            {
                return;
            }

            // A command can move a story location while the world runs; the new place needs its building at ground level too.
            storyGround.Raise(StoryLevel);
            if (Volatile.Read(ref prefetching) != 0)
            {
                return;
            }

            int mapX = sapi.WorldManager.MapSizeX;
            int mapZ = sapi.WorldManager.MapSizeZ;
            var areas = new List<(double MinX, double MinZ, double MaxX, double MaxZ)>();
            var seen = new Dictionary<string, (double X, double Z)>();
            foreach (IPlayer player in sapi.World.AllOnlinePlayers)
            {
                Vintagestory.API.Common.Entities.EntityPos pos = player.Entity?.Pos;
                if (pos == null)
                {
                    continue;
                }

                double x = pos.X;
                double z = pos.Z;
                double minX = x - PrefetchReach, maxX = x + PrefetchReach, minZ = z - PrefetchReach, maxZ = z + PrefetchReach;
                if (lastSeen.TryGetValue(player.PlayerUID, out (double X, double Z) before))
                {
                    double dx = x - before.X;
                    double dz = z - before.Z;
                    double moved = Math.Sqrt(dx * dx + dz * dz);
                    if (moved >= MovedBlocks && moved <= TeleportBlocks)
                    {
                        double aheadX = x + dx / moved * PrefetchLead;
                        double aheadZ = z + dz / moved * PrefetchLead;
                        minX = Math.Min(minX, aheadX - PrefetchReach);
                        maxX = Math.Max(maxX, aheadX + PrefetchReach);
                        minZ = Math.Min(minZ, aheadZ - PrefetchReach);
                        maxZ = Math.Max(maxZ, aheadZ + PrefetchReach);
                    }
                }

                seen[player.PlayerUID] = (x, z);
                areas.Add((Math.Max(0, minX), Math.Max(0, minZ), Math.Min(mapX - 1, maxX), Math.Min(mapZ - 1, maxZ)));
            }

            lastSeen = seen;
            if (areas.Count == 0)
            {
                return;
            }

            Volatile.Write(ref prefetching, 1);
            Landscape.LandscapeWorld world = land.World;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    foreach ((double minX, double minZ, double maxX, double maxZ) in areas)
                    {
                        if (minX < maxX && minZ < maxZ)
                        {
                            world.Prepare(minX, minZ, maxX, maxZ, BackgroundWork.Threads);
                        }
                    }
                }
                catch (Exception e)
                {
                    if (Interlocked.Increment(ref prefetchFailuresLogged) <= 3)
                    {
                        sapi.Logger.Warning("[realisticrivers] Building the land ahead of players failed: {0}", e.GetBaseException().Message);
                    }
                }
                finally
                {
                    Volatile.Write(ref prefetching, 0);
                }
            });
        }

        /// <summary>Top of the land with no ocean at a column: a lake's surface where one stands, else the ground.</summary>
        private int SurfaceAt(int x, int z)
        {
            (int ground, int lakeTop, _, _) = land.Column(x, z, 0, false);
            return Math.Max(ground, lakeTop);
        }

        /// <summary>
        /// Height a story location's ground is levelled to, before its bounds. Story locations stand on land the game forced
        /// there, so it comes from the land with no ocean.
        /// </summary>
        private int StoryHeightAt(int x, int z)
        {
            return storyShores ? SurfaceAt(x, z) : land.HeightAt(x, z, 0, false);
        }

        /// <summary>Height of the level ground at a story location centred at a position.</summary>
        private int StoryLevel(int x, int z)
        {
            return StoryAreas.LevelAt(StoryHeightAt(x, z), sapi.World.SeaLevel + LowestStoryGround, storyGround.CeilingAt(x, z));
        }

        private void OnInitWorldGen()
        {
            RiverPlannerSystem planner = sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            planner?.TryStart();
            WorldRiverSettings world = planner?.World;
            if (world == null || !world.OwnTerrain)
            {
                InactiveReason = world == null ? "the river planner did not start" : "this world uses the game's terrain";
                return;
            }

            // The planner chose the world's ground: the mod's own land only where the game's terrain step can be replaced.
            int index = TerrainStepIndex(sapi, out List<ChunkColumnGenerationDelegate> terrainPass);
            if (index < 0 || planner.Ground is not OwnLandGround ground)
            {
                // The planner has said so, and stopped the server unless the owner chose to open the world anyway.
                InactiveReason = "the game's terrain step was not found (another mod may replace it)";
                return;
            }

            blocks = GlobalConfig.GetInstance(sapi);
            land = ground.Land;
            oceanBlocksPerUnit = planner.Settings.OceanBlocksPerUnit;
            storyGround = new StoryGround(sapi);
            story = new StoryAreas(sapi, world.StoryHeadroom ? storyGround.CeilingAt : null);
            failures = planner.Failures;
            wavyCoasts = ground.WavyCoasts;
            storyShores = world.StoryShores;
            terrainPass[index] = OnChunkColumnGen;
            Active = true;
            planner.Compatibility?.CheckTerrainSteps(terrainPass);
            InactiveReason = null;

            // Start building the land around spawn while the server is still starting, so the first chunks rarely wait.
            int spawnX = planner.Settings.MapSizeX / 2;
            int spawnZ = planner.Settings.MapSizeZ / 2;
            try
            {
                Vintagestory.API.Common.Entities.EntityPos spawn = sapi.World.DefaultSpawnPosition;
                if (spawn != null)
                {
                    spawnX = (int)spawn.X;
                    spawnZ = (int)spawn.Z;
                }
            }
            catch (NullReferenceException)
            {
                // The spawn point is not known yet this early in a new world; the map centre stands in.
            }

            if (world.LowSpawn)
            {
                MoveNewWorldSpawn(ground, ref spawnX, ref spawnZ);
            }

            storyGround.Raise(StoryLevel);

            int reach = world.TileSize / 2 + world.Halo;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    ground.Prepare(spawnX - reach, spawnZ - reach, spawnX + reach, spawnZ + reach);
                }
                catch (Exception e)
                {
                    sapi.Logger.Warning("[realisticrivers] Building the land around spawn ahead of time failed: {0}", e.GetBaseException().Message);
                }
            });
            sapi.Logger.Notification("[realisticrivers] The mod's own terrain replaces the game's terrain step in this world.");
        }

        /// <summary>
        /// On a new world's first start, moves the world's spawn from the map's middle to low, level, dry ground near it
        /// about as warm as the game meant (see <see cref="SpawnFinder"/>). Runs before the spawn chunks are made, building
        /// the land around the middle first, which those chunks would wait for anyway.
        /// </summary>
        private void MoveNewWorldSpawn(OwnLandGround ground, ref int spawnX, ref int spawnZ)
        {
            ISaveGame save = sapi.WorldManager.SaveGame;
            if (save == null || !save.IsNew || save.DefaultSpawn != null)
            {
                return;
            }

            try
            {
                // Shown on the loading screen: the wait is several seconds, and the game says nothing meanwhile.
                sapi.Logger.StoryEvent("The mountains rise, and the first rivers look for the sea...");
                var watch = System.Diagnostics.Stopwatch.StartNew();
                int reach = SpawnFinder.SearchRadius + SpawnFinder.SlopeReach;
                ground.Prepare(spawnX - reach, spawnZ - reach, spawnX + reach, spawnZ + reach);
                RiverPlannerSystem planner = sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
                SpawnFinder.Spot? spot = SpawnFinder.Find(ground, spawnX, spawnZ, land.SeaLevelTemperature, land.World.Valleys ? land.World.StreamAt : null, planner.Config.EffectiveThreads());
                if (spot == null)
                {
                    sapi.Logger.Notification("[realisticrivers] No low, level, dry ground within {0} km of the map's middle; the spawn stays there.", SpawnFinder.SearchRadius / 1000);
                    return;
                }

                SpawnFinder.Spot found = spot.Value;
                int middleY = ground.At(spawnX, spawnZ).Height;
                save.DefaultSpawn = new PlayerSpawnPos { x = found.X, y = found.Ground + 1, z = found.Z };
                sapi.Logger.Notification(
                    "[realisticrivers] Spawn moved from the map's middle ({0}, y {1}) to low ground {2:0.#} km away at {3}, y {4}, {5} blocks above sea, about {6:0} °C ({7} ms).",
                    $"{spawnX}, {spawnZ}", middleY, Math.Sqrt(Math.Pow(found.X - spawnX, 2) + Math.Pow(found.Z - spawnZ, 2)) / 1000, $"{found.X}, {found.Z}", found.Ground + 1, found.Ground - ground.SeaLevel, found.Temperature, watch.ElapsedMilliseconds);
                spawnX = found.X;
                spawnZ = found.Z;
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[realisticrivers] Finding low ground for the spawn failed, so it stays at the map's middle: {0}", e.GetBaseException().Message);
            }
        }

        /// <summary>
        /// Where the game's terrain step sits in the terrain pass of standard worlds, or -1 if it is not there (another
        /// mod may have replaced it). Only then can the mod's own land take its place.
        /// </summary>
        public static int TerrainStepIndex(ICoreServerAPI api, out List<ChunkColumnGenerationDelegate> terrainPass)
        {
            IWorldGenHandler handlers = api.Event.GetRegisteredWorldGenHandlers("standard");
            terrainPass = handlers?.OnChunkColumnGen[(int)EnumWorldGenPass.Terrain];
            return terrainPass?.FindIndex(handler => handler.Target?.GetType().Name == VanillaTerrainStep) ?? -1;
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            try
            {
                Fill(request.Chunks, request.ChunkX, request.ChunkZ);
                if (land.Wetlands != null && AddedMangroves.Available(sapi))
                {
                    AddedMangroves.Claim(request.Chunks[0].MapChunk);
                }

                Interlocked.Increment(ref chunksFilled);
            }
            catch (Exception e)
            {
                // The game keeps the chunk column whatever happens here, so it must not stay empty.
                failures.Report("Filling the land failed, so it is plain ground at sea level here", request.ChunkX, request.ChunkZ, e);
                FillPlain(request.Chunks);
            }
        }

        /// <summary>
        /// Plain rock up to the sea's level and the height maps to match, over whatever a failed <see cref="Fill"/> left:
        /// needs nothing but the chunks, so later steps always find ground.
        /// </summary>
        private void FillPlain(IServerChunk[] chunks)
        {
            int ground = sapi.World.SeaLevel;
            chunks[0].Data.SetBlockBulk(0, ChunkSize, ChunkSize, blocks.mantleBlockId);
            for (int y = 1; y <= ground; y++)
            {
                chunks[y / ChunkSize].Data.SetBlockBulk(y % ChunkSize * ChunkSize * ChunkSize, ChunkSize, ChunkSize, blocks.defaultRockId);
            }

            IMapChunk mapChunk = chunks[0].MapChunk;
            for (int i = 0; i < ChunkSize * ChunkSize; i++)
            {
                for (int y = 0; y < chunks.Length * ChunkSize; y++)
                {
                    int index = ChunkIndex3d(i, y);
                    if (y > ground)
                    {
                        chunks[y / ChunkSize].Data[index] = 0;
                    }

                    chunks[y / ChunkSize].Data.SetFluid(index, 0);
                }

                mapChunk.WorldGenTerrainHeightMap[i] = (ushort)ground;
                mapChunk.RainHeightMap[i] = (ushort)ground;
            }

            mapChunk.YMax = (ushort)ground;
        }

        /// <summary>Region map values at a chunk's four corners, read the way the game's terrain step reads them.</summary>
        private readonly struct Corners
        {
            public Corners(IntDataMap2D map, int chunkX, int chunkZ, int chunksPerRegion)
            {
                if (map == null || map.Data == null || map.Data.Length == 0)
                {
                    TopLeft = TopRight = BottomLeft = BottomRight = 0;
                    return;
                }

                float step = (float)map.InnerSize / chunksPerRegion;
                float baseX = chunkX % chunksPerRegion * step;
                float baseZ = chunkZ % chunksPerRegion * step;
                TopLeft = map.GetUnpaddedInt((int)baseX, (int)baseZ);
                TopRight = map.GetUnpaddedInt((int)(baseX + step), (int)baseZ);
                BottomLeft = map.GetUnpaddedInt((int)baseX, (int)(baseZ + step));
                BottomRight = map.GetUnpaddedInt((int)(baseX + step), (int)(baseZ + step));
            }

            public int TopLeft { get; }
            public int TopRight { get; }
            public int BottomLeft { get; }
            public int BottomRight { get; }

            public float At(float fx, float fz)
            {
                return GameMath.BiLerp(TopLeft, TopRight, BottomLeft, BottomRight, fx, fz);
            }

            public int ColorAt(float fx, float fz)
            {
                return GameMath.BiLerpRgbColor(fx, fz, TopLeft, TopRight, BottomLeft, BottomRight);
            }
        }

        /// <summary>
        /// The columns of a chunk column as the land has them (indexed z * 32 + x), for steps after the terrain step that lay
        /// wetlands on it, or null where the mod's own land is not active or has none there. Kept from <see cref="Fill"/>, or
        /// read again where a chunk column was filled in an earlier session.
        /// </summary>
        public SimulatedLand.Built[] ReadWetlands(IMapChunk mapChunk, int chunkX, int chunkZ)
        {
            SimulatedLand here = Land;
            if (here?.Wetlands == null || !here.MayHoldWetlands(chunkX * ChunkSize, chunkZ * ChunkSize, ChunkSize))
            {
                return null;
            }

            if (wetColumns.TryRemove(CellKey.Of(chunkX, chunkZ), out SimulatedLand.Built[] kept))
            {
                return kept.Length > 0 ? kept : null;
            }

            IMapRegion region = mapChunk.MapRegion;
            int chunksPerRegion = sapi.WorldManager.RegionSize / ChunkSize;
            var ocean = new Corners(region.OceanMap, chunkX, chunkZ, chunksPerRegion);
            var columns = new SimulatedLand.Built[ChunkSize * ChunkSize];
            System.Threading.Tasks.Parallel.For(0, ChunkSize, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = FillThreads }, localZ =>
            {
                for (int localX = 0; localX < ChunkSize; localX++)
                {
                    float oceanBlocks = OceanBlocksAt(region, ocean, chunkX, chunkZ, localX, localZ);
                    columns[localZ * ChunkSize + localX] = here.Read(chunkX * ChunkSize + localX, chunkZ * ChunkSize + localZ, oceanBlocks);
                }
            });

            return AnyWetland(columns) ? columns : null;
        }

        private static bool AnyWetland(ReadOnlySpan<SimulatedLand.Built> columns)
        {
            foreach (ref readonly SimulatedLand.Built column in columns)
            {
                if (column.Wetland.Kind != Landscape.Wetlands.Kind.None)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The ocean map's depth at a column, in blocks as the game scales it by world height (integer division included).</summary>
        private float OceanBlocksAt(IMapRegion region, Corners ocean, int chunkX, int chunkZ, int localX, int localZ)
        {
            int regionSize = sapi.WorldManager.RegionSize;
            int chunksPerRegion = regionSize / ChunkSize;
            float value = wavyCoasts
                ? OceanWarp.At(region.OceanMap, chunkX / chunksPerRegion * regionSize, chunkZ / chunksPerRegion * regionSize, regionSize, chunkX * ChunkSize + localX, chunkZ * ChunkSize + localZ, land.Seed)
                : ocean.At(localX / (float)ChunkSize, localZ / (float)ChunkSize);
            return value * oceanBlocksPerUnit;
        }

        private void Fill(IServerChunk[] chunks, int chunkX, int chunkZ)
        {
            IMapChunk mapChunk = chunks[0].MapChunk;
            IMapRegion region = mapChunk.MapRegion;
            int chunksPerRegion = sapi.WorldManager.RegionSize / ChunkSize;
            var ocean = new Corners(region.OceanMap, chunkX, chunkZ, chunksPerRegion);
            var climate = new Corners(region.ClimateMap, chunkX, chunkZ, chunksPerRegion);

            int mapSizeY = sapi.WorldManager.MapSizeY;
            int seaLevel = sapi.World.SeaLevel;
            ushort[] terrainHeight = mapChunk.WorldGenTerrainHeightMap;
            ushort[] rainHeight = mapChunk.RainHeightMap;
            const int Columns = ChunkSize * ChunkSize;
            var heights = new int[Columns];
            var lakeTops = new int[Columns];
            var salt = new bool[Columns];
            var frozen = new bool[Columns];
            var saltLake = new bool[Columns];
            var strataAll = new ushort[Columns];
            var sandAll = new ushort[Columns];
            var shoreAll = new Landscape.Shores.Material[Columns];
            var rockAll = new ushort[Columns];
            var missing = new bool[Columns];
            SimulatedLand.Built[] wet = land.Wetlands != null && land.MayHoldWetlands(chunkX * ChunkSize, chunkZ * ChunkSize, ChunkSize) ? System.Buffers.ArrayPool<SimulatedLand.Built>.Shared.Rent(Columns) : null;
            SimulatedLand.Layers[] layers = land.MayHoldLayers(chunkX * ChunkSize, chunkZ * ChunkSize, ChunkSize) ? new SimulatedLand.Layers[Columns] : null;
            Exception readError = null;
            (int X, int Z, int Radius, int Ceiling)[] storyAreas = story.Current();

            // Every column is read on its own, so the chunk's rows are read side by side on a few threads: this step is on
            // the chunk generation's critical path, and with the game's worldgen threads on it is the slowest stage.
            void ReadColumn(int i)
            {
                int localX = i % ChunkSize;
                int localZ = i / ChunkSize;
                float fx = localX / (float)ChunkSize;
                float fz = localZ / (float)ChunkSize;
                int x = chunkX * ChunkSize + localX;
                int z = chunkZ * ChunkSize + localZ;
                float oceanBlocks = OceanBlocksAt(region, ocean, chunkX, chunkZ, localX, localZ);
                SimulatedLand.Built column = land.Read(x, z, oceanBlocks);
                if (wet != null)
                {
                    wet[i] = column;
                }

                if (layers != null)
                {
                    layers[i] = land.LayersAt(x, z, column);
                }

                heights[i] = column.Ground;
                lakeTops[i] = column.LakeTop;
                bool seaWater = column.SeaWater;
                Landscape.Shores.Material material = column.Shore;
                Landscape.Volcanoes.Rock volcanic = column.Rock;
                int rockDepth = column.RockDepth;
                int strataDepth = column.StrataDepth;
                saltLake[i] = column.SaltLake;
                if (column.SandDepth > 0)
                {
                    sandAll[i] = (ushort)Math.Clamp(column.SandDepth, 0, 255);
                }
                if (storyAreas.Length > 0)
                {
                    int levelled = StoryAreas.Level(x, z, heights[i], storyAreas, StoryHeightAt, seaLevel + LowestStoryGround);
                    if (levelled != heights[i])
                    {
                        // A lake beside a story location keeps its water over the ground easing down into it; on the
                        // location itself the ground stays dry.
                        bool keepLake = storyShores && lakeTops[i] > heights[i] && lakeTops[i] > levelled && !StoryAreas.Inside(x, z, storyAreas);
                        heights[i] = levelled;
                        lakeTops[i] = keepLake ? lakeTops[i] : levelled;
                        material = Landscape.Shores.Material.None;
                        volcanic = Landscape.Volcanoes.Rock.None;
                        strataDepth = 0;
                        saltLake[i] = saltLake[i] && keepLake;
                        if (layers != null)
                        {
                            layers[i] = default;
                        }
                    }
                }

                if (strataDepth > 0)
                {
                    strataAll[i] = (ushort)(Math.Clamp(strataDepth, 1, 4095) | (column.Limestone ? LimestoneFlag : 0));
                }

                if (volcanic != Landscape.Volcanoes.Rock.None)
                {
                    rockAll[i] = (ushort)(((int)volcanic << 12) | Math.Clamp(rockDepth, 1, 4095));
                }

                // Same rules as the game's terrain step: salt water where the ocean map is above one block, lake ice on
                // fresh water where the climate at sea level is below the game's freezing temperature for new water.
                salt[i] = oceanBlocks > 1f || seaWater;
                shoreAll[i] = material;

                if (!salt[i] && heights[i] < seaLevel - 1)
                {
                    int temperature = (climate.ColorAt(fx, fz) >> 16) & 0xFF;
                    float wobble = (float)(ValueNoise.Sample(land.Seed + 505, x, z, 24) - 0.5) / 5f;
                    frozen[i] = Climate.GetScaledAdjustedTemperatureFloat(temperature, 0) + wobble < TerraGenConfig.WaterFreezingTempOnGen;
                }
                else if (land.World.Lakes && lakeTops[i] > heights[i])
                {
                    // A lake above the sea freezes by the same rule at its own height, where the air is colder.
                    int temperature = (climate.ColorAt(fx, fz) >> 16) & 0xFF;
                    float wobble = (float)(ValueNoise.Sample(land.Seed + 505, x, z, 24) - 0.5) / 5f;
                    frozen[i] = Climate.GetScaledAdjustedTemperatureFloat(temperature, lakeTops[i] - seaLevel) + wobble < TerraGenConfig.WaterFreezingTempOnGen;
                }
            }

            // A column that cannot be read is left for FillMissing; the builds behind it have already been tried again.
            void TryReadColumn(int i)
            {
                try
                {
                    ReadColumn(i);
                }
                catch (Exception e)
                {
                    missing[i] = true;
                    Volatile.Write(ref readError, e);
                }
            }

            // Gives columns that could not be read the ground beside them, or where the whole chunk column could not, the
            // land's rough shape; without lakes, rock layers or sand, which could end in walls.
            void FillMissing()
            {
                int[] sources = MissingColumns.Sources(missing, ChunkSize);
                for (int i = 0; i < Columns; i++)
                {
                    if (!missing[i])
                    {
                        continue;
                    }

                    float oceanBlocks = OceanBlocksAt(region, ocean, chunkX, chunkZ, i % ChunkSize, i / ChunkSize);
                    heights[i] = sources[i] >= 0 ? heights[sources[i]] : land.RoughHeight(chunkX * ChunkSize + i % ChunkSize, chunkZ * ChunkSize + i / ChunkSize, oceanBlocks);
                    lakeTops[i] = heights[i];
                    salt[i] = oceanBlocks > 1f;
                    frozen[i] = false;
                    saltLake[i] = false;
                    strataAll[i] = 0;
                    sandAll[i] = 0;
                    shoreAll[i] = Landscape.Shores.Material.None;
                    rockAll[i] = 0;
                    if (layers != null)
                    {
                        layers[i] = default;
                    }
                }

                failures.Report("Building the land failed, so its shape is only rough here", chunkX, chunkZ, readError);
            }

            if (FillThreads > 1)
            {
                System.Threading.Tasks.Parallel.For(0, ChunkSize, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = FillThreads }, row =>
                {
                    for (int i = row * ChunkSize, end = i + ChunkSize; i < end; i++)
                    {
                        TryReadColumn(i);
                    }
                });
            }
            else
            {
                for (int i = 0; i < Columns; i++)
                {
                    TryReadColumn(i);
                }
            }

            if (readError != null)
            {
                FillMissing();
            }

            // The optional layers are kept only where some column has them, as before.
            int lowest = mapSizeY;
            bool anyStrata = false, anySand = false, anyShore = false, anyRock = false;
            for (int i = 0; i < Columns; i++)
            {
                lowest = Math.Min(lowest, heights[i]);
                anyStrata |= strataAll[i] != 0;
                anySand |= sandAll[i] != 0;
                anyShore |= shoreAll[i] != Landscape.Shores.Material.None;
                anyRock |= rockAll[i] != 0;
            }

            ushort[] strata = anyStrata ? strataAll : null;
            ushort[] sand = anySand ? sandAll : null;
            Landscape.Shores.Material[] shore = anyShore ? shoreAll : null;
            ushort[] rock = anyRock ? rockAll : null;

            chunks[0].Data.SetBlockBulk(0, ChunkSize, ChunkSize, blocks.mantleBlockId);
            for (int y = 1; y <= lowest; y++)
            {
                chunks[y / ChunkSize].Data.SetBlockBulk(y % ChunkSize * ChunkSize * ChunkSize, ChunkSize, ChunkSize, blocks.defaultRockId);
            }

            int top = 0;
            for (int i = 0; i < heights.Length; i++)
            {
                int ground = heights[i];
                for (int y = lowest + 1; y <= ground; y++)
                {
                    chunks[y / ChunkSize].Data[ChunkIndex3d(i, y)] = blocks.defaultRockId;
                }

                int surface = ground;
                if (ground < seaLevel - 1)
                {
                    int water = salt[i] ? blocks.saltWaterBlockId : blocks.waterBlockId;
                    for (int y = ground + 1; y < seaLevel; y++)
                    {
                        int fluid = y == seaLevel - 1 && frozen[i] ? blocks.lakeIceBlockId : water;
                        chunks[y / ChunkSize].Data.SetFluid(ChunkIndex3d(i, y), fluid);
                    }

                    surface = seaLevel - 1;
                }
                else if (lakeTops[i] > ground)
                {
                    // A lake the simulation left in a hollow above the sea: still fresh water up to its spill level; a
                    // closed basin's lake, which never spills, is salt.
                    int lakeWater = saltLake[i] ? blocks.saltWaterBlockId : blocks.waterBlockId;
                    for (int y = ground + 1; y <= lakeTops[i]; y++)
                    {
                        int fluid = y == lakeTops[i] && frozen[i] ? blocks.lakeIceBlockId : lakeWater;
                        chunks[y / ChunkSize].Data.SetFluid(ChunkIndex3d(i, y), fluid);
                    }

                    surface = lakeTops[i];
                }

                terrainHeight[i] = (ushort)ground;
                rainHeight[i] = (ushort)surface;
                top = Math.Max(top, surface);
            }

            mapChunk.YMax = (ushort)top;
            if (wet != null && readError == null)
            {
                if (wetColumns.Count > MostWetColumns)
                {
                    wetColumns.Clear();
                }

                Span<SimulatedLand.Built> read = wet.AsSpan(0, Columns);
                wetColumns[CellKey.Of(chunkX, chunkZ)] = AnyWetland(read) ? read.ToArray() : Array.Empty<SimulatedLand.Built>();
            }

            if (wet != null)
            {
                // Large enough for the memory only a full clean-up frees, so not made anew for every chunk column.
                System.Buffers.ArrayPool<SimulatedLand.Built>.Shared.Return(wet);
            }

            if (layers != null && Array.Exists(layers, l => l.River.Kind != Landscape.Alluvium.Kind.None || l.Frost.Frozen > 0))
            {
                if (groundLayers.Count > 200)
                {
                    groundLayers.Clear();
                }

                groundLayers[CellKey.Of(chunkX, chunkZ)] = layers;
            }

            if (shore != null)
            {
                if (shoreMaterials.Count > 20000)
                {
                    // Never taken (the later pass did not run for them): drop them rather than grow without end.
                    shoreMaterials.Clear();
                }

                shoreMaterials[CellKey.Of(chunkX, chunkZ)] = shore;
            }

            if (rock != null)
            {
                if (volcanicRock.Count > 20000)
                {
                    volcanicRock.Clear();
                }

                volcanicRock[CellKey.Of(chunkX, chunkZ)] = rock;
            }

            if (sand != null && shore != null)
            {
                if (sandDepths.Count > 20000)
                {
                    sandDepths.Clear();
                }

                sandDepths[CellKey.Of(chunkX, chunkZ)] = sand;
            }

            if (strata != null)
            {
                if (layeredRock.Count > 20000)
                {
                    layeredRock.Clear();
                }

                layeredRock[CellKey.Of(chunkX, chunkZ)] = strata;
            }
        }

        /// <summary>
        /// Takes how deep the sand of dunes reaches under each column of a chunk column (indexed z * 32 + x, 0 where none),
        /// or null if it has no dunes (or was not filled this session).
        /// </summary>
        public ushort[] TakeSandDepths(int chunkX, int chunkZ)
        {
            return sandDepths.TryRemove(CellKey.Of(chunkX, chunkZ), out ushort[] depths) ? depths : null;
        }

        /// <summary>Set in a column's depth of laid rock where that rock is limestone throughout (see <see cref="Landscape.Karst"/>).</summary>
        public const int LimestoneFlag = 0x8000;

        /// <summary>
        /// Takes how deep each column's rock is laid in dry land's layers (see <see cref="Landscape.Mesas"/>) or, with
        /// <see cref="LimestoneFlag"/>, as limestone (indexed z * 32 + x, 0 where it is neither), or null if no column of the chunk column is (or it was not filled this session).
        /// </summary>
        public ushort[] TakeLayeredRock(int chunkX, int chunkZ)
        {
            return layeredRock.TryRemove(CellKey.Of(chunkX, chunkZ), out ushort[] depths) ? depths : null;
        }

        /// <summary>
        /// Takes the volcanic rock of a chunk column's columns (indexed z * 32 + x; see <see cref="volcanicRock"/>), or
        /// null if no volcano stands on it (or it was not filled this session).
        /// </summary>
        public ushort[] TakeVolcanicRock(int chunkX, int chunkZ)
        {
            return volcanicRock.TryRemove(CellKey.Of(chunkX, chunkZ), out ushort[] rock) ? rock : null;
        }

        /// <summary>
        /// Takes what rivers and frost made of a chunk column's ground (indexed z * 32 + x), or null if there is nothing
        /// (or it was not filled this session).
        /// </summary>
        public SimulatedLand.Layers[] TakeGroundLayers(int chunkX, int chunkZ)
        {
            return groundLayers.TryRemove(CellKey.Of(chunkX, chunkZ), out SimulatedLand.Layers[] layers) ? layers : null;
        }

        /// <summary>
        /// Takes what the waves laid on a chunk column's columns (indexed z * 32 + x), or null if it has no sand or
        /// shingle (or was not filled this session).
        /// </summary>
        public Landscape.Shores.Material[] TakeShoreMaterials(int chunkX, int chunkZ)
        {
            return shoreMaterials.TryRemove(CellKey.Of(chunkX, chunkZ), out Landscape.Shores.Material[] materials) ? materials : null;
        }

        private static int ChunkIndex3d(int columnIndex, int y)
        {
            return (y % ChunkSize * ChunkSize + columnIndex / ChunkSize) * ChunkSize + columnIndex % ChunkSize;
        }
    }
}
