using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using RealisticRivers.Blocks;
using RealisticRivers.Commands;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// Draws the land a world really has around a position, as it is saved: ground height, sea, lake and river water
    /// with its depth, snow and the temperature. Only chunks already generated are read unless asked to generate the
    /// rest, so a player's world can be mapped without changing it. Writes a relief map PNG, a temperature map PNG, a
    /// tree map PNG, a text report, a CSV and a list of every tree to the game's data folder
    /// (RealisticRivers/worldmap), and copies them to fixed "latest" names so the newest export is always easy to find.
    /// </summary>
    public sealed class WorldMapExport
    {
        public const string Folder = RiverPlannerSystem.WorldMapTarget;
        public const string LatestName = "worldmap_latest";
        public const int DefaultRadius = 1024;
        public const int MaxRadius = 4096;

        private const int ChunkSize = 32;

        /// <summary>Largest side of the map images in pixels; wider areas are sampled every few blocks.</summary>
        private const int MaxPixels = 2048;

        /// <summary>Temperature and rainfall are read every this many blocks.</summary>
        private const int ClimateStep = 16;

        /// <summary>Chunk columns loaded and read together; small enough that reading one batch is not a long pause.</summary>
        private const int BatchColumns = WorldMapTrees.SquareColumns * WorldMapTrees.SquareColumns;

        private const int StallLimitSeconds = 120;

        /// <summary>Water deeper than this is not followed further down.</summary>
        private const int MaxDepthScan = 400;

        /// <summary>Grid lines on the maps every this many blocks.</summary>
        private const int GridBlocks = 512;

        private readonly ICoreServerAPI api;
        private readonly int radius;
        private readonly bool generate;
        private readonly bool explored;

        /// <summary>
        /// With a radius of 0, the map covers every area of the world that has been generated: the map regions (512
        /// blocks) the save holds, found by spreading out from the world spawn and the online players across regions
        /// up to <see cref="ExploredGapRegions"/> apart.
        /// </summary>
        public bool Explored => explored;

        /// <summary>Explored areas this many map regions apart (or fewer) are still found from one another.</summary>
        private const int ExploredGapRegions = 2;

        /// <summary>Most map regions the explored search looks at (about 10,000 km² of the world).</summary>
        private const int MaxExploredRegions = 40000;
        private readonly Action<string> report;
        private readonly Action onFinished;

        private int centreX;
        private int centreZ;
        private int originX;
        private int originZ;
        private int side;
        private int scale;
        private int pixels;
        private int seaLevel;
        private Vec3d playerPos;

        // Per pixel: ground (top solid block under any water), water top (-1 dry), what the water is, snow on top.
        private short[] ground;
        private short[] waterTop;
        private WaterKind[] water;
        private bool[] snow;
        private bool[] read;

        private int climateSide;
        private float[] temperature;
        private float[] rainfall;
        private float[] forest;
        private WorldMapTrees trees;

        // At the temperature sample spots, on the mod's own land: the ground and lake top the land simulation gives.
        private SimulatedLand land;
        private int[] modelGround;
        private int[] modelLakeTop;
        private int[] worldGround;
        private int[] worldWaterTop;

        private readonly Dictionary<int, WaterKind> fluidKinds = new();
        private readonly Dictionary<int, bool> snowBlocks = new();

        private List<(int X, int Z)> columns;
        private readonly ConcurrentQueue<(int X, int Z)> existing = new();
        private int existTests;
        private int existAnswered;
        private int batchStart;
        private List<(int X, int Z)> batch;
        private HashSet<long> loadedByUs;
        private int batchExpected;
        private int batchLoaded;
        private int columnsRead;
        private int columnsUnfinished;
        private long watchdog;
        private DateTime lastProgress;
        private DateTime startedAt;
        private DateTime lastReport;
        private bool finished;
        private bool batchCollected;
        private int batchesStarted;

        private enum WaterKind : byte
        {
            None,
            Sea,
            Lake,
            River,
            Ice,
        }

        /// <param name="radiusBlocks">Blocks mapped in each direction; 0 maps every explored area instead (see <see cref="Explored"/>).</param>
        public WorldMapExport(ICoreServerAPI api, int radiusBlocks, bool generate, Action<string> report, Action onFinished)
        {
            this.api = api;
            explored = radiusBlocks <= 0;
            radius = explored ? 0 : Math.Clamp(radiusBlocks, ChunkSize, MaxRadius);
            this.generate = generate && !explored;
            this.report = report;
            this.onFinished = onFinished;
        }

        /// <param name="player">Position marked on the map as the player's, or null.</param>
        public void Start(int x, int z, Vec3d player)
        {
            centreX = x;
            centreZ = z;
            playerPos = player;
            seaLevel = api.World.SeaLevel;
            if (explored)
            {
                // The game answers region tests only asynchronously once the world runs, so the search goes in waves.
                FindExploredRegions(x, z, regions =>
                {
                    if (regions.Count == 0)
                    {
                        regions.Add((x / api.WorldManager.RegionSize, z / api.WorldManager.RegionSize));
                    }

                    Begin(regions);
                });
                return;
            }

            Begin(null);
        }

        private void Begin(List<(int X, int Z)> regions)
        {
            int x = centreX;
            int z = centreZ;
            int firstChunkX = Math.Max(0, (x - radius) / ChunkSize);
            int firstChunkZ = Math.Max(0, (z - radius) / ChunkSize);
            int lastChunkX = Math.Min(api.World.BlockAccessor.MapSizeX / ChunkSize - 1, (x + radius - 1) / ChunkSize);
            int lastChunkZ = Math.Min(api.World.BlockAccessor.MapSizeZ / ChunkSize - 1, (z + radius - 1) / ChunkSize);
            int chunksPerRegion = api.WorldManager.RegionSize / ChunkSize;
            if (regions != null)
            {
                firstChunkX = regions.Min(r => r.X) * chunksPerRegion;
                firstChunkZ = regions.Min(r => r.Z) * chunksPerRegion;
                lastChunkX = (regions.Max(r => r.X) + 1) * chunksPerRegion - 1;
                lastChunkZ = (regions.Max(r => r.Z) + 1) * chunksPerRegion - 1;
            }

            originX = firstChunkX * ChunkSize;
            originZ = firstChunkZ * ChunkSize;
            side = Math.Max(lastChunkX - firstChunkX + 1, lastChunkZ - firstChunkZ + 1) * ChunkSize;
            scale = Math.Max(1, (side + MaxPixels - 1) / MaxPixels);
            pixels = side / scale;
            ground = new short[pixels * pixels];
            waterTop = new short[pixels * pixels];
            water = new WaterKind[pixels * pixels];
            snow = new bool[pixels * pixels];
            read = new bool[pixels * pixels];
            climateSide = (side + ClimateStep - 1) / ClimateStep;
            temperature = new float[climateSide * climateSide];
            rainfall = new float[climateSide * climateSide];
            Array.Fill(temperature, float.NaN);
            Array.Fill(rainfall, float.NaN);
            forest = new float[climateSide * climateSide];
            Array.Fill(forest, float.NaN);
            land = api.ModLoader.GetModSystem<OwnTerrainSystem>()?.Land;
            if (land != null)
            {
                modelGround = new int[climateSide * climateSide];
                modelLakeTop = new int[climateSide * climateSide];
                worldGround = new int[climateSide * climateSide];
                worldWaterTop = new int[climateSide * climateSide];
                Array.Fill(modelGround, int.MinValue);
            }

            columns = new List<(int X, int Z)>();
            if (regions != null)
            {
                foreach ((int regionX, int regionZ) in regions)
                {
                    for (int chunkZ = regionZ * chunksPerRegion; chunkZ < (regionZ + 1) * chunksPerRegion; chunkZ++)
                    {
                        for (int chunkX = regionX * chunksPerRegion; chunkX < (regionX + 1) * chunksPerRegion; chunkX++)
                        {
                            columns.Add((chunkX, chunkZ));
                        }
                    }
                }
            }
            else
            {
                for (int chunkZ = firstChunkZ; chunkZ <= lastChunkZ; chunkZ++)
                {
                    for (int chunkX = firstChunkX; chunkX <= lastChunkX; chunkX++)
                    {
                        columns.Add((chunkX, chunkZ));
                    }
                }
            }

            startedAt = DateTime.UtcNow;
            lastProgress = startedAt;
            lastReport = startedAt;
            watchdog = api.Event.RegisterGameTickListener(OnWatchdog, 5000);
            report($"World map: {side} x {side} blocks from x {originX}, z {originZ} ({columns.Count} chunk columns, 1 pixel = {scale} block{(scale > 1 ? "s" : "")}); " +
                (generate ? "chunks not yet made will be generated." : "only chunks already generated are read; the rest stays blank."));

            if (generate)
            {
                StartBatches(columns);
                return;
            }

            // Find which columns the save already has; loaded ones need no test.
            var toTest = new List<(int X, int Z)>();
            foreach ((int X, int Z) column in columns)
            {
                if (api.WorldManager.GetMapChunk(column.X, column.Z) != null)
                {
                    existing.Enqueue(column);
                }
                else
                {
                    toTest.Add(column);
                }
            }

            existTests = toTest.Count;
            if (existTests == 0)
            {
                StartBatches(existing.ToList());
                return;
            }

            foreach ((int X, int Z) column in toTest)
            {
                (int X, int Z) captured = column;
                api.WorldManager.TestMapChunkExists(column.X, column.Z, exists =>
                {
                    if (exists)
                    {
                        existing.Enqueue(captured);
                    }

                    lastProgress = DateTime.UtcNow;
                    if (Interlocked.Increment(ref existAnswered) == existTests)
                    {
                        api.Event.EnqueueMainThreadTask(() => StartBatches(existing.ToList()), "realisticrivers-worldmap");
                    }
                });
            }
        }

        /// <summary>
        /// Finds the map regions the save holds around the world spawn, the online players and a start position,
        /// spreading from each one found to those up to <see cref="ExploredGapRegions"/> away, and hands them to
        /// <paramref name="onFound"/> on the main thread.
        /// </summary>
        private void FindExploredRegions(int x, int z, Action<List<(int X, int Z)>> onFound)
        {
            int regionSize = api.WorldManager.RegionSize;
            int regionsX = api.World.BlockAccessor.MapSizeX / regionSize;
            int regionsZ = api.World.BlockAccessor.MapSizeZ / regionSize;
            var seen = new HashSet<long>();
            var found = new List<(int X, int Z)>();
            var wave = new List<(int X, int Z)>();

            void Around(int regionX, int regionZ)
            {
                for (int dz = -ExploredGapRegions; dz <= ExploredGapRegions; dz++)
                {
                    for (int dx = -ExploredGapRegions; dx <= ExploredGapRegions; dx++)
                    {
                        int rx = regionX + dx;
                        int rz = regionZ + dz;
                        if (rx >= 0 && rz >= 0 && rx < regionsX && rz < regionsZ && seen.Count < MaxExploredRegions && seen.Add(Key(rx, rz)))
                        {
                            wave.Add((rx, rz));
                        }
                    }
                }
            }

            var starts = new List<(double X, double Z)> { (x, z) };
            EntityPos spawn = api.World.DefaultSpawnPosition;
            if (spawn != null)
            {
                starts.Add((spawn.X, spawn.Z));
            }

            foreach (IPlayer player in api.World.AllOnlinePlayers)
            {
                if (player.Entity?.Pos != null)
                {
                    starts.Add((player.Entity.Pos.X, player.Entity.Pos.Z));
                }
            }

            foreach ((double startX, double startZ) in starts)
            {
                Around((int)(startX / regionSize), (int)(startZ / regionSize));
            }

            void TestWave()
            {
                if (finished)
                {
                    return;
                }

                if (wave.Count == 0)
                {
                    onFound(found);
                    return;
                }

                List<(int X, int Z)> testing = wave.ToList();
                wave.Clear();
                var hits = new ConcurrentQueue<(int X, int Z)>();
                int answered = 0;
                void Answer((int X, int Z) region, bool exists)
                {
                    if (exists)
                    {
                        hits.Enqueue(region);
                    }

                    lastProgress = DateTime.UtcNow;
                    if (Interlocked.Increment(ref answered) == testing.Count)
                    {
                        api.Event.EnqueueMainThreadTask(() =>
                        {
                            foreach ((int X, int Z) hit in hits)
                            {
                                found.Add(hit);
                                Around(hit.X, hit.Z);
                            }

                            TestWave();
                        }, "realisticrivers-worldmap");
                    }
                }

                foreach ((int X, int Z) region in testing)
                {
                    (int X, int Z) captured = region;
                    if (api.WorldManager.GetMapRegion(region.X, region.Z) != null)
                    {
                        Answer(captured, true);
                    }
                    else
                    {
                        api.WorldManager.TestMapRegionExists(region.X, region.Z, exists => Answer(captured, exists));
                    }
                }
            }

            TestWave();
        }

        private void StartBatches(List<(int X, int Z)> toRead)
        {
            if (finished || Interlocked.Exchange(ref batchesStarted, 1) == 1)
            {
                return;
            }

            // Square by square, row by row: trees are told apart once the squares around theirs are read, so columns read
            // in the order the save answered would all have to be kept.
            columns = toRead.OrderBy(column => WorldMapTrees.SquareOf(column.X, column.Z).Z).ThenBy(column => WorldMapTrees.SquareOf(column.X, column.Z).X).ToList();
            trees = new WorldMapTrees(columns);
            if (!generate)
            {
                report($"World map: {columns.Count} chunk columns are already generated; reading them.");
            }

            batchStart = 0;
            NextBatch();
        }

        private void NextBatch()
        {
            if (finished)
            {
                return;
            }

            if (batchStart >= columns.Count)
            {
                Finish();
                return;
            }

            batch = columns.GetRange(batchStart, Math.Min(BatchColumns, columns.Count - batchStart));
            batchStart += batch.Count;
            loadedByUs = new HashSet<long>();
            batchCollected = false;
            var toLoad = new List<(int X, int Z)>();
            foreach ((int X, int Z) column in batch)
            {
                if (api.WorldManager.GetMapChunk(column.X, column.Z) == null)
                {
                    toLoad.Add(column);
                    loadedByUs.Add(Key(column.X, column.Z));
                }
            }

            batchExpected = toLoad.Count;
            batchLoaded = 0;
            if (batchExpected == 0)
            {
                CollectBatch();
                return;
            }

            foreach ((int X, int Z) column in toLoad)
            {
                var options = new ChunkLoadOptions { KeepLoaded = true, OnLoaded = OnColumnLoaded };
                api.WorldManager.LoadChunkColumnPriority(column.X, column.Z, options);
            }
        }

        private static long Key(int chunkX, int chunkZ) => ((long)chunkZ << 32) | (uint)chunkX;

        private void OnColumnLoaded()
        {
            lastProgress = DateTime.UtcNow;
            if (Interlocked.Increment(ref batchLoaded) == batchExpected)
            {
                api.Event.EnqueueMainThreadTask(CollectBatch, "realisticrivers-worldmap");
            }
        }

        private void OnWatchdog(float deltaSeconds)
        {
            if (finished || (DateTime.UtcNow - lastProgress).TotalSeconds <= StallLimitSeconds)
            {
                return;
            }

            lastProgress = DateTime.UtcNow;
            if (batch == null)
            {
                report($"World map: the save answered for {existAnswered} of {existTests} chunk columns; going on with those.");
                StartBatches(existing.ToList());
            }
            else
            {
                report($"World map: loading stalled at {batchLoaded} of {batchExpected} chunk columns of a batch; reading what is there.");
                CollectBatch();
            }
        }

        private void CollectBatch()
        {
            if (finished || batchCollected)
            {
                return;
            }

            batchCollected = true;
            lastProgress = DateTime.UtcNow;
            IBlockAccessor blocks = api.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            foreach ((int X, int Z) column in batch)
            {
                IMapChunk mapChunk = api.WorldManager.GetMapChunk(column.X, column.Z);
                if (mapChunk != null && mapChunk.CurrentPass < EnumWorldGenPass.Done)
                {
                    // Still being made (waiting for its neighbours): its height map is there but the world does not
                    // serve its blocks yet, so its water and snow would read as missing.
                    columnsUnfinished++;
                    trees.Skip(column.X, column.Z);
                }
                else if (mapChunk != null)
                {
                    ReadColumn(blocks, mapChunk, column.X, column.Z, pos);
                    trees.Read(blocks, mapChunk, column.X, column.Z);
                    columnsRead++;
                }
                else
                {
                    trees.Skip(column.X, column.Z);
                }
            }

            UnloadOurs();
            if ((DateTime.UtcNow - lastReport).TotalSeconds >= 15)
            {
                lastReport = DateTime.UtcNow;
                report($"World map: {batchStart} of {columns.Count} chunk columns read.");
            }

            NextBatch();
        }

        /// <summary>Unloads the columns this export loaded, unless a player has come near them meanwhile.</summary>
        private void UnloadOurs()
        {
            int keepBlocks = (api.Server.Config.MaxChunkRadius + 2) * ChunkSize;
            foreach (long key in loadedByUs)
            {
                int chunkX = (int)(key & 0xffffffff);
                int chunkZ = (int)(key >> 32);
                bool nearPlayer = false;
                foreach (IPlayer player in api.World.AllOnlinePlayers)
                {
                    EntityPos at = player.Entity?.Pos;
                    if (at != null && Math.Abs(at.X - (chunkX * ChunkSize + ChunkSize / 2)) < keepBlocks && Math.Abs(at.Z - (chunkZ * ChunkSize + ChunkSize / 2)) < keepBlocks)
                    {
                        nearPlayer = true;
                        break;
                    }
                }

                if (!nearPlayer)
                {
                    api.WorldManager.UnloadChunkColumn(chunkX, chunkZ);
                }
            }
        }

        private void ReadColumn(IBlockAccessor blocks, IMapChunk mapChunk, int chunkX, int chunkZ, BlockPos pos)
        {
            int baseX = chunkX * ChunkSize;
            int baseZ = chunkZ * ChunkSize;
            for (int localZ = 0; localZ < ChunkSize; localZ++)
            {
                int z = baseZ + localZ;
                int offsetZ = z - originZ;
                bool pixelRow = offsetZ % scale == 0 && offsetZ / scale < pixels;
                bool climateRow = offsetZ % ClimateStep == ClimateStep / 2;
                if (!pixelRow && !climateRow)
                {
                    continue;
                }

                for (int localX = 0; localX < ChunkSize; localX++)
                {
                    int x = baseX + localX;
                    int offsetX = x - originX;
                    bool pixel = pixelRow && offsetX % scale == 0 && offsetX / scale < pixels;
                    bool climate = climateRow && offsetX % ClimateStep == ClimateStep / 2;
                    if (!pixel && !climate)
                    {
                        continue;
                    }

                    int index = localZ * ChunkSize + localX;
                    (int groundY, int top, WaterKind kind, bool snowy) = ReadSpot(blocks, pos, x, z, mapChunk.WorldGenTerrainHeightMap[index], mapChunk.RainHeightMap[index]);
                    if (pixel)
                    {
                        int at = offsetZ / scale * pixels + offsetX / scale;
                        ground[at] = (short)groundY;
                        waterTop[at] = (short)top;
                        water[at] = kind;
                        snow[at] = snowy;
                        read[at] = true;
                    }

                    if (climate)
                    {
                        pos.Set(x, Math.Max(groundY, top) + 1, z);
                        ClimateCondition conditions = blocks.GetClimateAt(pos, EnumGetClimateMode.WorldGenValues, 0);
                        int cell = offsetZ / ClimateStep * climateSide + offsetX / ClimateStep;
                        if (conditions != null)
                        {
                            temperature[cell] = conditions.Temperature;
                            rainfall[cell] = conditions.WorldgenRainfall;
                            forest[cell] = conditions.ForestDensity;
                        }

                        if (land != null)
                        {
                            // The ocean map is left out: inland it changes nothing, and lakes are what this checks.
                            (modelGround[cell], modelLakeTop[cell], _, _) = land.Column(x, z, 0);
                            worldGround[cell] = groundY;
                            worldWaterTop[cell] = top;
                        }
                    }
                }
            }
        }

        /// <summary>The ground under any water at a column, the top of the water (-1 if dry), the water's kind and snow.</summary>
        private (int Ground, int Top, WaterKind Kind, bool Snow) ReadSpot(IBlockAccessor blocks, BlockPos pos, int x, int z, int terrainY, int rainY)
        {
            int mapTop = api.WorldManager.MapSizeY - 1;
            if (rainY > terrainY + 1)
            {
                // The height map can lag behind the blocks (or sit on the sea floor under ice or plants): where the rain
                // stops on water, the water is read from its top down.
                pos.Set(x, Math.Min(rainY, mapTop), z);
                if (FluidKind(blocks, pos) != WaterKind.None)
                {
                    terrainY = rainY;
                }
            }

            pos.Set(x, Math.Min(terrainY + 1, mapTop), z);
            WaterKind above = FluidKind(blocks, pos);
            pos.Y = terrainY;
            WaterKind at = FluidKind(blocks, pos);
            if (above == WaterKind.None && at == WaterKind.None)
            {
                pos.Y = Math.Min(terrainY + 1, mapTop);
                return (terrainY, -1, WaterKind.None, IsSnow(blocks.GetBlock(pos, BlockLayersAccess.Solid)));
            }

            // The height map can sit at the water's surface or above a carved channel: find the bed, then the top.
            int bed = terrainY;
            if (at != WaterKind.None)
            {
                while (bed > 1 && terrainY - bed < MaxDepthScan)
                {
                    bed--;
                    pos.Y = bed;
                    if (FluidKind(blocks, pos) == WaterKind.None)
                    {
                        break;
                    }
                }
            }

            int top = bed;
            WaterKind kind = WaterKind.None;
            for (int y = bed + 1; y <= mapTop && y - bed <= MaxDepthScan; y++)
            {
                pos.Y = y;
                WaterKind here = FluidKind(blocks, pos);
                if (here == WaterKind.None)
                {
                    break;
                }

                top = y;
                if (kind == WaterKind.None || kind == WaterKind.Ice)
                {
                    kind = here;
                }
            }

            pos.Y = top;
            if (FluidKind(blocks, pos) == WaterKind.Ice)
            {
                kind = WaterKind.Ice;
            }

            return top > bed ? (bed, top, kind, false) : (terrainY, -1, WaterKind.None, false);
        }

        private WaterKind FluidKind(IBlockAccessor blocks, BlockPos pos)
        {
            Block fluid = blocks.GetBlock(pos, BlockLayersAccess.Fluid);
            if (fluid == null || fluid.Id == 0)
            {
                return WaterKind.None;
            }

            if (!fluidKinds.TryGetValue(fluid.Id, out WaterKind kind))
            {
                string path = fluid.Code?.Path ?? string.Empty;
                kind = path.StartsWith("lakeice", StringComparison.Ordinal) ? WaterKind.Ice
                    : path.StartsWith("saltwater", StringComparison.Ordinal) ? WaterKind.Sea
                    : path.StartsWith(RiverWaterCodes.Family, StringComparison.Ordinal) ? WaterKind.River
                    : fluid.IsLiquid() ? WaterKind.Lake
                    : WaterKind.None;
                fluidKinds[fluid.Id] = kind;
            }

            return kind;
        }

        private bool IsSnow(Block block)
        {
            if (block == null || block.Id == 0)
            {
                return false;
            }

            if (!snowBlocks.TryGetValue(block.Id, out bool isSnow))
            {
                string path = block.Code?.Path ?? string.Empty;
                isSnow = path.StartsWith("snow", StringComparison.Ordinal) || path.Contains("glacierice", StringComparison.Ordinal);
                snowBlocks[block.Id] = isSnow;
            }

            return isSnow;
        }

        private void Finish()
        {
            if (finished)
            {
                return;
            }

            finished = true;
            api.Event.UnregisterGameTickListener(watchdog);
            string folder = Path.Combine(api.GetOrCreateDataPath(RiversCommands.DataFolder), Folder);
            Directory.CreateDirectory(folder);
            string name = explored ? $"worldmap_{VanillaSeed.WorldgenSeed(api)}_explored" : $"worldmap_{VanillaSeed.WorldgenSeed(api)}_{centreX}_{centreZ}_r{radius}";
            var written = new List<string>();
            try
            {
                PngWriter.Write(Path.Combine(folder, name + ".png"), pixels, pixels, DrawRelief());
                PngWriter.Write(Path.Combine(folder, name + "_climate.png"), pixels, pixels, DrawClimate());
                PngWriter.Write(Path.Combine(folder, name + "_trees.png"), pixels, pixels, DrawTrees());
                trees.WriteList(Path.Combine(folder, name + "_trees.csv"), seaLevel);
                File.WriteAllText(Path.Combine(folder, name + ".txt"), Describe(name));
                File.WriteAllText(Path.Combine(folder, name + ".csv"), Grid());
                foreach (string suffix in new[] { ".png", "_climate.png", "_trees.png", ".txt", ".csv", "_trees.csv" })
                {
                    File.Copy(Path.Combine(folder, name + suffix), Path.Combine(folder, LatestName + suffix), true);
                    written.Add(name + suffix);
                }
            }
            catch (IOException e)
            {
                report($"World map: could not write the files in {folder}: {e.Message}");
                onFinished?.Invoke();
                return;
            }

            double seconds = (DateTime.UtcNow - startedAt).TotalSeconds;
            report($"World map done in {seconds:0} s: {columnsRead} chunk columns read. Files in {folder}: {string.Join(", ", written)} (also copied as {LatestName}.*).");
            onFinished?.Invoke();
        }

        private int PixelOf(double x, double z, out int pixelX, out int pixelZ)
        {
            pixelX = (int)Math.Floor((x - originX) / scale);
            pixelZ = (int)Math.Floor((z - originZ) / scale);
            return pixelX >= 0 && pixelZ >= 0 && pixelX < pixels && pixelZ < pixels ? pixelZ * pixels + pixelX : -1;
        }

        private float ClimateAt(float[] values, int pixel)
        {
            int cellX = Math.Min(climateSide - 1, pixel % pixels * scale / ClimateStep);
            int cellZ = Math.Min(climateSide - 1, pixel / pixels * scale / ClimateStep);
            return values[cellZ * climateSide + cellX];
        }

        /// <summary>Surface height of a pixel: the water's top where there is water.</summary>
        private int Surface(int i) => waterTop[i] >= 0 ? waterTop[i] : ground[i];

        /// <summary>Brightness from a light in the north-west, scaled to the true slope.</summary>
        private double Shade(int x, int z)
        {
            int i = z * pixels + x;
            int west = x > 0 && read[i - 1] ? Surface(i - 1) : Surface(i);
            int north = z > 0 && read[i - pixels] ? Surface(i - pixels) : Surface(i);
            double slope = ((west - Surface(i)) + (north - Surface(i))) / (double)scale;
            return Math.Clamp(1 + 0.15 * slope, 0.5, 1.4);
        }

        private static (double R, double G, double B) Ramp((double At, int R, int G, int B)[] stops, double value)
        {
            if (value <= stops[0].At)
            {
                return (stops[0].R, stops[0].G, stops[0].B);
            }

            for (int s = 1; s < stops.Length; s++)
            {
                if (value <= stops[s].At)
                {
                    double t = (value - stops[s - 1].At) / (stops[s].At - stops[s - 1].At);
                    return (
                        stops[s - 1].R + (stops[s].R - stops[s - 1].R) * t,
                        stops[s - 1].G + (stops[s].G - stops[s - 1].G) * t,
                        stops[s - 1].B + (stops[s].B - stops[s - 1].B) * t);
                }
            }

            (double _, int r, int g, int b) = stops[^1];
            return (r, g, b);
        }

        private static readonly (double At, int R, int G, int B)[] LandStops =
        {
            (0, 96, 160, 80), (40, 160, 190, 100), (90, 200, 180, 115), (150, 165, 130, 90), (220, 140, 135, 130), (300, 245, 245, 245),
        };

        private static readonly (double At, int R, int G, int B)[] SeaStops = { (1, 120, 195, 230), (40, 10, 35, 105) };

        private static readonly (double At, int R, int G, int B)[] RiverStops = { (1, 120, 225, 235), (16, 15, 110, 160) };

        private static readonly (double At, int R, int G, int B)[] LakeStops = { (1, 150, 210, 240), (24, 25, 55, 150) };

        private static readonly (double At, int R, int G, int B)[] TemperatureStops =
        {
            (-25, 110, 40, 150), (-10, 60, 90, 220), (0, 200, 230, 255), (8, 120, 200, 120), (16, 220, 220, 80), (24, 240, 140, 50), (32, 200, 40, 40),
        };

        private static readonly (double At, int R, int G, int B)[] TreeStops =
        {
            (2, 190, 215, 90), (8, 95, 175, 75), (16, 20, 120, 80), (30, 20, 60, 110), (50, 75, 10, 90),
        };

        private byte[] DrawRelief()
        {
            var rgb = new byte[pixels * pixels * 3];
            for (int z = 0; z < pixels; z++)
            {
                for (int x = 0; x < pixels; x++)
                {
                    int i = z * pixels + x;
                    (double r, double g, double b) colour;
                    if (!read[i])
                    {
                        colour = ((x / 8 + z / 8) % 2 == 0 ? 40 : 52, 40, 40);
                    }
                    else if (water[i] != WaterKind.None)
                    {
                        int depth = waterTop[i] - ground[i];
                        colour = water[i] switch
                        {
                            WaterKind.Ice => (215, 235, 245),
                            WaterKind.Sea => Ramp(SeaStops, depth),
                            WaterKind.River => Ramp(RiverStops, depth),
                            _ => Ramp(LakeStops, depth),
                        };
                    }
                    else
                    {
                        colour = Ramp(LandStops, ground[i] - seaLevel);
                        if (snow[i])
                        {
                            colour = (colour.r + (250 - colour.r) * 0.65, colour.g + (250 - colour.g) * 0.65, colour.b + (255 - colour.b) * 0.65);
                        }

                        double shade = Shade(x, z);
                        colour = (colour.r * shade, colour.g * shade, colour.b * shade);
                    }

                    Put(rgb, i, colour, GridFactor(x, z));
                }
            }

            Markers(rgb);
            return rgb;
        }

        private byte[] DrawClimate()
        {
            var rgb = new byte[pixels * pixels * 3];
            for (int z = 0; z < pixels; z++)
            {
                for (int x = 0; x < pixels; x++)
                {
                    int i = z * pixels + x;
                    float here = ClimateAt(temperature, i);
                    if (!read[i] || float.IsNaN(here))
                    {
                        Put(rgb, i, ((x / 8 + z / 8) % 2 == 0 ? 40 : 52, 40, 40), 1);
                        continue;
                    }

                    (double r, double g, double b) colour = Ramp(TemperatureStops, here);
                    double shade = water[i] != WaterKind.None ? 0.7 : 0.75 + 0.25 * Shade(x, z);

                    // The freezing line in black.
                    bool freezing = false;
                    if (x + 1 < pixels && z + 1 < pixels)
                    {
                        float east = ClimateAt(temperature, i + 1);
                        float south = ClimateAt(temperature, i + pixels);
                        freezing = (here < 0) != (east < 0) || (here < 0) != (south < 0);
                    }

                    Put(rgb, i, freezing ? (0, 0, 0) : (colour.r * shade, colour.g * shade, colour.b * shade), GridFactor(x, z));
                }
            }

            Markers(rgb);
            return rgb;
        }

        private byte[] DrawTrees()
        {
            var rgb = new byte[pixels * pixels * 3];
            short[] heights = trees.HeightMap(originX, originZ, pixels, scale);
            for (int z = 0; z < pixels; z++)
            {
                for (int x = 0; x < pixels; x++)
                {
                    int i = z * pixels + x;
                    if (!read[i])
                    {
                        Put(rgb, i, ((x / 8 + z / 8) % 2 == 0 ? 40 : 52, 40, 40), GridFactor(x, z));
                        continue;
                    }

                    double shade = Shade(x, z);
                    (double r, double g, double b) colour = heights[i] > 0 ? Ramp(TreeStops, heights[i])
                        : water[i] != WaterKind.None ? (150, 185, 215)
                        : (222 * shade, 220 * shade, 214 * shade);
                    Put(rgb, i, colour, GridFactor(x, z));
                }
            }

            Markers(rgb);
            return rgb;
        }

        private double GridFactor(int x, int z)
        {
            bool onX = (originX + x * scale) % GridBlocks < scale;
            bool onZ = (originZ + z * scale) % GridBlocks < scale;
            return onX || onZ ? 0.7 : 1;
        }

        private static void Put(byte[] rgb, int i, (double R, double G, double B) colour, double factor)
        {
            rgb[i * 3] = (byte)Math.Clamp(colour.R * factor, 0, 255);
            rgb[i * 3 + 1] = (byte)Math.Clamp(colour.G * factor, 0, 255);
            rgb[i * 3 + 2] = (byte)Math.Clamp(colour.B * factor, 0, 255);
        }

        /// <summary>The player as a red cross in a ring, the world's spawn as a yellow cross.</summary>
        private void Markers(byte[] rgb)
        {
            int size = Math.Max(6, pixels / 120);
            EntityPos spawn = api.World.DefaultSpawnPosition;
            if (spawn != null && PixelOf(spawn.X, spawn.Z, out int spawnX, out int spawnZ) >= 0)
            {
                Cross(rgb, spawnX, spawnZ, size, (255, 230, 0), false);
            }

            if (playerPos != null && PixelOf(playerPos.X, playerPos.Z, out int playerX, out int playerZ) >= 0)
            {
                Cross(rgb, playerX, playerZ, size, (230, 20, 20), true);
            }
        }

        private void Cross(byte[] rgb, int centreXPixel, int centreZPixel, int size, (int R, int G, int B) colour, bool ring)
        {
            for (int d = -size; d <= size; d++)
            {
                for (int w = -1; w <= 1; w++)
                {
                    Dot(rgb, centreXPixel + d, centreZPixel + w, colour);
                    Dot(rgb, centreXPixel + w, centreZPixel + d, colour);
                }
            }

            if (ring)
            {
                for (int step = 0; step < 360; step += 2)
                {
                    double angle = step * Math.PI / 180;
                    Dot(rgb, centreXPixel + (int)Math.Round(size * 1.6 * Math.Cos(angle)), centreZPixel + (int)Math.Round(size * 1.6 * Math.Sin(angle)), colour);
                }
            }
        }

        private void Dot(byte[] rgb, int x, int z, (int R, int G, int B) colour)
        {
            if (x >= 0 && z >= 0 && x < pixels && z < pixels)
            {
                int i = z * pixels + x;
                rgb[i * 3] = (byte)colour.R;
                rgb[i * 3 + 1] = (byte)colour.G;
                rgb[i * 3 + 2] = (byte)colour.B;
            }
        }

        private string Describe(string name)
        {
            var lines = new StringBuilder();
            var culture = CultureInfo.InvariantCulture;
            int mapHeight = api.WorldManager.MapSizeY;
            OwnTerrainSystem own = api.ModLoader.GetModSystem<OwnTerrainSystem>();
            lines.AppendLine(culture, $"World map {name}, made {DateTime.Now:yyyy-MM-dd HH:mm} local time by Realistic World {api.ModLoader.GetMod(RealisticRiversSystem.ModId)?.Info?.Version}.");
            lines.AppendLine(culture, $"Seed {VanillaSeed.WorldgenSeed(api)}; world {api.World.BlockAccessor.MapSizeX} x {api.World.BlockAccessor.MapSizeZ} blocks, height {mapHeight}, sea level {seaLevel}.");
            lines.AppendLine(own != null && own.Active ? "Terrain: the mod's own land." : $"Terrain: the game's own ({own?.InactiveReason ?? "own terrain system missing"}).");
            lines.AppendLine(culture, $"Area: x {originX} to {originX + side - 1}, z {originZ} to {originZ + side - 1} ({side} x {side} blocks) {(explored ? "covering every generated map region found from the spawn and the players" : $"around x {centreX}, z {centreZ}")}.");
            lines.AppendLine(culture, $"Images: {pixels} x {pixels} pixels, 1 pixel = {scale} block{(scale > 1 ? "s" : "")}; pixel (px, py) is block x = {originX} + px*{scale}, z = {originZ} + py*{scale}. North (-z) is up, east (+x) right. Grid lines every {GridBlocks} blocks, on multiples of {GridBlocks}.");
            int readCount = read.Count(r => r);
            lines.AppendLine(culture, $"Generated: {columnsRead} chunk columns read, {100.0 * readCount / read.Length:0.0}% of the area ({(generate ? "missing chunks were generated" : "only chunks already generated; the rest is the dark checker pattern")}); {columnsUnfinished} chunk columns still being generated were left out (blank).");
            lines.AppendLine("Map colours: land by height above sea (green 0, yellow-green 40, tan 90, brown 150, grey 220, white 300+), lit from the north-west; snow on the ground is whitened. Water by depth: sea blue (light 1 block, navy 40+), lakes and other still or game water lighter blue (navy 24+), the mod's river water cyan (deep teal 16+), ice pale. Red cross in a ring: the player; yellow cross: the world's spawn.");
            lines.AppendLine("Climate map: temperature at the surface (purple -25, blue -10, pale 0, green 8, yellow 16, orange 24, red 32 C), black line at 0 C.");
            lines.AppendLine("Tree map: each tree's crown as a disc, coloured by the tree's height in blocks (yellow-green 2, green 8, dark green 16, navy 30, purple 50+), over the ground in grey and water in pale blue.");
            lines.AppendLine();

            if (readCount == 0)
            {
                lines.AppendLine("No generated land was found in this area.");
                return lines.ToString();
            }

            if (playerPos != null)
            {
                lines.AppendLine(Spot("Player", playerPos.X, playerPos.Y, playerPos.Z));
            }

            EntityPos spawn = api.World.DefaultSpawnPosition;
            if (spawn != null)
            {
                lines.AppendLine(Spot("World spawn", spawn.X, spawn.Y, spawn.Z));
            }

            var dryGround = new List<int>();
            var depths = new Dictionary<WaterKind, List<int>>();
            int highest = -1;
            var deepest = new Dictionary<WaterKind, int>();
            for (int i = 0; i < read.Length; i++)
            {
                if (!read[i])
                {
                    continue;
                }

                if (water[i] == WaterKind.None)
                {
                    dryGround.Add(ground[i] - seaLevel);
                    if (highest < 0 || ground[i] > ground[highest])
                    {
                        highest = i;
                    }
                }
                else
                {
                    WaterKind kind = water[i];
                    int depth = waterTop[i] - ground[i];
                    if (!depths.TryGetValue(kind, out List<int> list))
                    {
                        depths[kind] = list = new List<int>();
                    }

                    list.Add(depth);
                    if (!deepest.TryGetValue(kind, out int deepestAt) || depth > waterTop[deepestAt] - ground[deepestAt])
                    {
                        deepest[kind] = i;
                    }
                }
            }

            lines.AppendLine(culture, $"Land {100.0 * dryGround.Count / readCount:0.0}% of generated columns, water {100.0 - 100.0 * dryGround.Count / readCount:0.0}%.");
            if (dryGround.Count > 0)
            {
                dryGround.Sort();
                lines.AppendLine(culture, $"Dry ground above sea level: lowest {dryGround[0]}, median {dryGround[dryGround.Count / 2]}, mean {dryGround.Average():0.0}, 90th percentile {dryGround[(int)(dryGround.Count * 0.9)]}, highest {dryGround[^1]} (absolute y {dryGround[^1] + seaLevel} of {mapHeight}).");
                lines.Append("Height bands (blocks above sea, share of dry ground):");
                for (int band = Math.Min(0, dryGround[0] / 25 * 25); band <= dryGround[^1]; band += 25)
                {
                    int count = dryGround.Count(h => h >= band && h < band + 25);
                    if (count > 0)
                    {
                        lines.Append(culture, $" {band}-{band + 24}: {100.0 * count / dryGround.Count:0.0}%;");
                    }
                }

                lines.AppendLine();
                lines.AppendLine(culture, $"Highest dry point: /tp ={originX + highest % pixels * scale} ={ground[highest] + 2} ={originZ + highest / pixels * scale}");
            }

            foreach (WaterKind kind in new[] { WaterKind.Sea, WaterKind.Lake, WaterKind.River, WaterKind.Ice })
            {
                if (!depths.TryGetValue(kind, out List<int> list))
                {
                    continue;
                }

                list.Sort();
                string label = kind switch
                {
                    WaterKind.Sea => "Sea (salt water)",
                    WaterKind.Lake => "Still fresh water (lakes, ponds, the game's water)",
                    WaterKind.River => "River water (the mod's)",
                    _ => "Frozen water (ice on top)",
                };
                int at = deepest[kind];
                lines.AppendLine(culture, $"{label}: {100.0 * list.Count / readCount:0.0}% of columns; depth median {list[list.Count / 2]}, mean {list.Average():0.0}, 90th percentile {list[(int)(list.Count * 0.9)]}, deepest {list[^1]} at /tp ={originX + at % pixels * scale} ={waterTop[at] + 2} ={originZ + at / pixels * scale}.");
                lines.Append("  Depth bands:");
                foreach ((int low, int high) in new[] { (1, 1), (2, 2), (3, 4), (5, 8), (9, 16), (17, 32), (33, 64), (65, 128), (129, MaxDepthScan + 1) })
                {
                    int count = list.Count(d => d >= low && d <= high);
                    if (count > 0)
                    {
                        lines.Append(culture, $" {(low == high ? low.ToString(culture) : $"{low}-{high}")}: {100.0 * count / list.Count:0.0}%;");
                    }
                }

                lines.AppendLine();
            }

            var landTemps = new List<float>();
            for (int i = 0; i < read.Length; i++)
            {
                float t = ClimateAt(temperature, i);
                if (read[i] && water[i] == WaterKind.None && !float.IsNaN(t))
                {
                    landTemps.Add(t);
                }
            }

            if (landTemps.Count > 0)
            {
                landTemps.Sort();
                lines.AppendLine(culture, $"Temperature on dry ground (worldgen value at the surface, C): coldest {landTemps[0]:0.0}, median {landTemps[landTemps.Count / 2]:0.0}, warmest {landTemps[^1]:0.0}; below 0 C on {100.0 * landTemps.Count(t => t < 0) / landTemps.Count:0.0}% of dry ground.");
                lines.Append("Median temperature by height above sea:");
                for (int band = 0; band <= dryGround[^1]; band += 50)
                {
                    var inBand = new List<float>();
                    for (int i = 0; i < read.Length; i++)
                    {
                        float t = ClimateAt(temperature, i);
                        int h = ground[i] - seaLevel;
                        if (read[i] && water[i] == WaterKind.None && !float.IsNaN(t) && h >= band && h < band + 50)
                        {
                            inBand.Add(t);
                        }
                    }

                    if (inBand.Count > 0)
                    {
                        inBand.Sort();
                        lines.Append(culture, $" {band}-{band + 49}: {inBand[inBand.Count / 2]:0.0};");
                    }
                }

                lines.AppendLine();
            }

            if (land != null)
            {
                lines.AppendLine(LandCheck());
            }

            lines.AppendLine();
            lines.Append(trees.Describe(LandSpots(), ClimateStep * ClimateStep, seaLevel));
            lines.AppendLine();
            lines.Append(culture, $"CSV ({name}.csv): one row every {ClimateStep} blocks: x, z, ground (top solid block y), water_top (y, or -1), depth, water (none, sea, lake, river, ice), snow, temperature_c, rainfall (0-1), trees standing on the {ClimateStep} x {ClimateStep} blocks around the spot, tallest_tree (height in blocks, 0 without trees), forest_density (0-1, the share of forest the game's world generation gives the spot)");
            lines.AppendLine(land != null ? ", and the mod's own land there: land_ground and land_lake_top (equal to the ground where it has no lake)." : ".");
            lines.AppendLine(culture, $"Tree list ({name}_trees.csv): one row for every tree: x, z (the trunk), ground (y of the block it rises from), above_sea, height (blocks from the ground to the top leaf), crown_width (across a circle of the crown's area), trunk_blocks (blocks the trunk stands on), wood (what its logs are; kinds of tree can share a wood, and every bamboo stalk is a row), leaves (the leaves it has most of, empty for none), standing_on (ground block), water_depth (0 if dry), water (none, salt or fresh; kapok standing in salt water is this mod's mangrove; redmangrove and blackmangrove are another mod's), and there temperature_c, rainfall (0-1), forest_density (0-1), fertility (0-1).");
            return lines.ToString();
        }

        /// <summary>The spots of the CSV grid that were read, for the tree counts by climate.</summary>
        private List<WorldMapTrees.LandSpot> LandSpots()
        {
            var spots = new List<WorldMapTrees.LandSpot>();
            for (int cell = 0; cell < climateSide * climateSide; cell++)
            {
                int x = originX + cell % climateSide * ClimateStep + ClimateStep / 2;
                int z = originZ + cell / climateSide * ClimateStep + ClimateStep / 2;
                int i = PixelOf(x, z, out _, out _);
                if (i >= 0 && read[i])
                {
                    spots.Add(new WorldMapTrees.LandSpot(x, z, ground[i] - seaLevel, water[i] == WaterKind.None, temperature[cell], rainfall[cell], forest[cell]));
                }
            }

            return spots;
        }

        /// <summary>
        /// On the mod's own land: where the world's lakes disagree with the land simulation's (a lake the land has but the
        /// world lacks, or still water the land has none of), which shows chunks made from different land.
        /// </summary>
        private string LandCheck()
        {
            var culture = CultureInfo.InvariantCulture;
            int compared = 0;
            int missing = 0;
            int extra = 0;
            int groundOff = 0;
            var missingSpots = new List<string>();
            for (int cell = 0; cell < modelGround.Length; cell++)
            {
                if (modelGround[cell] == int.MinValue)
                {
                    continue;
                }

                compared++;
                int x = originX + cell % climateSide * ClimateStep + ClimateStep / 2;
                int z = originZ + cell / climateSide * ClimateStep + ClimateStep / 2;
                bool modelLake = modelLakeTop[cell] > modelGround[cell] + 1 && modelGround[cell] >= seaLevel;
                bool worldWater = worldWaterTop[cell] > worldGround[cell];
                if (modelLake && !worldWater)
                {
                    missing++;
                    if (missingSpots.Count < 5)
                    {
                        missingSpots.Add(string.Create(culture, $"/tp ={x} ={modelLakeTop[cell] + 2} ={z} (lake top {modelLakeTop[cell]}, world ground {worldGround[cell]})"));
                    }
                }
                else if (!modelLake && worldWater && worldGround[cell] >= seaLevel && worldWaterTop[cell] - worldGround[cell] > 3)
                {
                    extra++;
                }

                if (!modelLake && !worldWater && Math.Abs(modelGround[cell] - worldGround[cell]) > 6)
                {
                    groundOff++;
                }
            }

            string summary = string.Create(culture, $"Land check against the mod's own land at {compared} spots every {ClimateStep} blocks: {missing} where the land has a lake above sea level but the world has no water");
            summary += missingSpots.Count > 0 ? " (" + string.Join("; ", missingSpots) + ")" : string.Empty;
            summary += string.Create(culture, $", {extra} with still water over 3 deep above sea level that the land has no lake for, {groundOff} dry spots whose ground is more than 6 blocks off the land's (rivers, story locations and the game's later steps change some ground).");
            return summary;
        }

        private string Spot(string label, double x, double y, double z)
        {
            var culture = CultureInfo.InvariantCulture;
            int i = PixelOf(x, z, out _, out _);
            string here = $"{label} at x {x:0}, y {y:0}, z {z:0} ({y - seaLevel:0} above sea level)";
            if (i < 0 || !read[i])
            {
                return here + ", outside the mapped land.";
            }

            float t = ClimateAt(temperature, i);
            string waterText = water[i] == WaterKind.None ? "dry" : $"{water[i].ToString().ToLowerInvariant()} water {waterTop[i] - ground[i]} deep";
            return string.Create(culture, $"{here}: ground y {ground[i]} ({ground[i] - seaLevel} above sea), {waterText}, temperature {t:0.0} C.");
        }

        private string Grid()
        {
            var culture = CultureInfo.InvariantCulture;
            var csv = new StringBuilder();
            csv.AppendLine("x,z,ground,water_top,depth,water,snow,temperature_c,rainfall,trees,tallest_tree,forest_density" + (land != null ? ",land_ground,land_lake_top" : string.Empty));
            (int[] treeCount, int[] tallest) = trees.PerCell(originX, originZ, climateSide, ClimateStep);
            for (int cellZ = 0; cellZ < climateSide; cellZ++)
            {
                for (int cellX = 0; cellX < climateSide; cellX++)
                {
                    int x = originX + cellX * ClimateStep + ClimateStep / 2;
                    int z = originZ + cellZ * ClimateStep + ClimateStep / 2;
                    int i = PixelOf(x, z, out _, out _);
                    if (i < 0 || !read[i])
                    {
                        continue;
                    }

                    float t = temperature[cellZ * climateSide + cellX];
                    float rain = rainfall[cellZ * climateSide + cellX];
                    int depth = waterTop[i] >= 0 ? waterTop[i] - ground[i] : 0;
                    int cell = cellZ * climateSide + cellX;
                    string model = land != null && modelGround[cell] != int.MinValue ? string.Create(culture, $",{modelGround[cell]},{modelLakeTop[cell]}") : land != null ? ",," : string.Empty;
                    csv.AppendLine(culture, $"{x},{z},{ground[i]},{waterTop[i]},{depth},{water[i].ToString().ToLowerInvariant()},{(snow[i] ? 1 : 0)},{t:0.0},{rain:0.00},{treeCount[cell]},{tallest[cell]},{forest[cell]:0.00}{model}");
                }
            }

            return csv.ToString();
        }
    }
}
