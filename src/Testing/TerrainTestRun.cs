using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using RealisticRivers.Commands;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// Generates the land around a position and checks that the game's later world generation steps ran on it: ground
    /// heights, sea and lake water, what covers the ground (soil, sand, gravel, snow, bare rock), which rocks lie under
    /// it, caves and ores. Writes a top-down map PNG and a text report to the game's data folder. Made for the mod's own
    /// terrain, and works on the game's terrain too, for comparison.
    /// </summary>
    public sealed class TerrainTestRun
    {
        private const int ChunkSize = 32;
        private const int StallLimitSeconds = 180;

        /// <summary>Every this many columns in each direction, the whole column is read for caves and ores.</summary>
        private const int DeepStep = 8;

        private readonly RiverPlannerSystem planner;
        private readonly ICoreServerAPI api;
        private readonly int radiusChunks;
        private readonly Action<string> report;
        private readonly Action onFinished;
        private int centreChunkX;
        private int centreChunkZ;
        private int expected;
        private int loaded;
        private long watchdog;
        private DateTime lastProgress;
        private DateTime startedAt;
        private long firstLoadedTicks;
        private bool finished;
        private Dictionary<string, (double Seconds, long Calls)> stepsAtStart;

        public TerrainTestRun(RiverPlannerSystem planner, ICoreServerAPI api, int radiusChunks, Action<string> report, Action onFinished)
        {
            this.planner = planner;
            this.api = api;
            this.radiusChunks = Math.Clamp(radiusChunks, 1, 64);
            this.report = report;
            this.onFinished = onFinished;
        }

        public void Start(int x, int z)
        {
            centreChunkX = x / ChunkSize;
            centreChunkZ = z / ChunkSize;
            int side = 2 * radiusChunks + 1;
            expected = side * side;
            lastProgress = DateTime.UtcNow;
            startedAt = lastProgress;
            stepsAtStart = WorldGenTimings.Snapshot();
            report($"Terrain test: generating {expected} chunk columns around x {x}, z {z}.");
            for (int dz = -radiusChunks; dz <= radiusChunks; dz++)
            {
                for (int dx = -radiusChunks; dx <= radiusChunks; dx++)
                {
                    var options = new ChunkLoadOptions { KeepLoaded = true, OnLoaded = OnColumnLoaded };
                    api.WorldManager.LoadChunkColumnPriority(centreChunkX + dx, centreChunkZ + dz, options);
                }
            }

            watchdog = api.Event.RegisterGameTickListener(OnWatchdog, 5000);
        }

        private void OnColumnLoaded()
        {
            lastProgress = DateTime.UtcNow;
            Interlocked.CompareExchange(ref firstLoadedTicks, lastProgress.Ticks, 0);
            if (Interlocked.Increment(ref loaded) == expected)
            {
                api.Event.EnqueueMainThreadTask(Collect, "realisticrivers-terraintest");
            }
        }

        private void OnWatchdog(float deltaSeconds)
        {
            if (!finished && (DateTime.UtcNow - lastProgress).TotalSeconds > StallLimitSeconds)
            {
                report($"Terrain test: chunk generation stalled at {loaded} of {expected} columns; checking what is there.");
                Collect();
            }
        }

        /// <summary>What lies on top of a column, for the cover count and the map.</summary>
        private enum Cover : byte
        {
            None,
            Soil,
            Sand,
            Gravel,
            Snow,
            Rock,
            Other,
            Water,
            Salt,
            Ice,
        }

        private void Collect()
        {
            if (finished)
            {
                return;
            }

            finished = true;
            api.Event.UnregisterGameTickListener(watchdog);
            int side = (2 * radiusChunks + 1) * ChunkSize;
            int originX = (centreChunkX - radiusChunks) * ChunkSize;
            int originZ = (centreChunkZ - radiusChunks) * ChunkSize;
            int seaLevel = api.World.SeaLevel;
            var ground = new int[side * side];
            var cover = new Cover[side * side];
            var rocks = new Dictionary<string, int>();
            var deepRocks = new Dictionary<string, int>();
            var ores = new Dictionary<string, int>();
            long deepBlocks = 0;
            long caveAir = 0;
            int columns = 0;
            IBlockAccessor blocks = api.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            for (int localZ = 0; localZ < side; localZ++)
            {
                for (int localX = 0; localX < side; localX++)
                {
                    int x = originX + localX;
                    int z = originZ + localZ;
                    IMapChunk mapChunk = api.WorldManager.GetMapChunk(x / ChunkSize, z / ChunkSize);
                    int column = localZ * side + localX;
                    if (mapChunk == null)
                    {
                        ground[column] = -1;
                        continue;
                    }

                    columns++;
                    int index = (z % ChunkSize) * ChunkSize + x % ChunkSize;
                    int groundY = mapChunk.WorldGenTerrainHeightMap[index];
                    int rainY = mapChunk.RainHeightMap[index];
                    ground[column] = groundY;
                    pos.Set(x, rainY, z);
                    cover[column] = CoverAt(blocks, pos, groundY, rainY);
                    string rock = RockUnder(blocks, pos, groundY);
                    if (rock != null)
                    {
                        rocks[rock] = rocks.GetValueOrDefault(rock) + 1;
                    }

                    if (localX % DeepStep == 0 && localZ % DeepStep == 0)
                    {
                        for (int y = 1; y < groundY - 4; y++)
                        {
                            pos.Y = y;
                            string code = blocks.GetBlock(pos, BlockLayersAccess.Default)?.Code?.Path;
                            deepBlocks++;
                            if (code == null || code == "air")
                            {
                                caveAir++;
                            }
                            else if (code.StartsWith("ore-", StringComparison.Ordinal))
                            {
                                string kind = code.Split('-').ElementAtOrDefault(2) ?? code;
                                ores[kind] = ores.GetValueOrDefault(kind) + 1;
                            }
                            else if (code.StartsWith("rock-", StringComparison.Ordinal))
                            {
                                deepRocks[code[5..]] = deepRocks.GetValueOrDefault(code[5..]) + 1;
                            }
                        }
                    }
                }
            }

            string folder = api.GetOrCreateDataPath(RiversCommands.DataFolder);
            OwnTerrainSystem own = api.ModLoader.GetModSystem<OwnTerrainSystem>();
            string name = $"terraintest_{planner.Settings.Seed}_{centreChunkX * ChunkSize}_{centreChunkZ * ChunkSize}";
            string summary = Timings(own) + Describe(own, side, originX, originZ, seaLevel, columns, ground, cover, rocks, deepRocks, ores, deepBlocks, caveAir);
            DrawMap(Path.Combine(folder, name + ".png"), side, seaLevel, ground, cover);
            File.WriteAllText(Path.Combine(folder, name + ".txt"), summary);
            report(summary.TrimEnd() + $"\nMap and report: {Path.Combine(folder, name)}.png/.txt");
            onFinished?.Invoke();
        }

        /// <summary>How long generating the test area took, and what the land and the river planner spent on it.</summary>
        private string Timings(OwnTerrainSystem own)
        {
            long first = Interlocked.Read(ref firstLoadedTicks);
            double firstSeconds = first == 0 ? double.NaN : (new DateTime(first, DateTimeKind.Utc) - startedAt).TotalSeconds;
            double allSeconds = (lastProgress - startedAt).TotalSeconds;
            var timings = new StringBuilder();
            timings.AppendLine($"Generation time: first chunk column after {firstSeconds:0.0} s, {loaded} of {expected} columns after {allSeconds:0.0} s.");
            if (own?.Land != null)
            {
                Landscape.LandscapeWorld world = own.Land.World;
                timings.AppendLine($"Land timings: {world.WindowsBuilt} wide windows built (mean {world.MeanWindowMilliseconds / 1000.0:0.0} s), {world.TilesBuilt} tiles built (mean {world.MeanTileMilliseconds / 1000.0:0.0} s), {world.GridsLoaded} read back from the land cache; tile pace {own.Land.Pace}.");
            }

            TileCache tiles = planner.Tiles;
            if (tiles != null && tiles.TilesBuilt > 0)
            {
                timings.AppendLine($"River planner: {tiles.TilesBuilt} tiles planned (mean {tiles.TotalBuildSeconds / tiles.TilesBuilt:0.0} s each, land builds included).");
            }

            if (WorldGenTimings.Active)
            {
                timings.Append("During the test: ").Append(WorldGenTimings.Report(stepsAtStart));
                timings.Append("Since the world started: ").Append(WorldGenTimings.Report(null));
            }

            return timings.ToString();
        }

        private static Cover CoverAt(IBlockAccessor blocks, BlockPos pos, int groundY, int rainY)
        {
            Block fluid = blocks.GetBlock(pos, BlockLayersAccess.Fluid);
            string fluidCode = fluid?.Code?.Path;
            if (rainY > groundY && fluidCode != null)
            {
                if (fluidCode.StartsWith("lakeice", StringComparison.Ordinal))
                {
                    return Cover.Ice;
                }

                if (fluidCode.StartsWith("saltwater", StringComparison.Ordinal))
                {
                    return Cover.Salt;
                }

                if (fluid.IsLiquid())
                {
                    return Cover.Water;
                }
            }

            pos.Y = groundY;
            string code = blocks.GetBlock(pos, BlockLayersAccess.Solid)?.Code?.Path ?? string.Empty;
            pos.Y = rainY;
            if (code.StartsWith("soil", StringComparison.Ordinal) || code.StartsWith("forestfloor", StringComparison.Ordinal) || code.StartsWith("peat", StringComparison.Ordinal) || code.StartsWith("clay", StringComparison.Ordinal))
            {
                return Cover.Soil;
            }

            if (code.StartsWith("sand", StringComparison.Ordinal))
            {
                return Cover.Sand;
            }

            if (code.StartsWith("gravel", StringComparison.Ordinal))
            {
                return Cover.Gravel;
            }

            if (code.StartsWith("snow", StringComparison.Ordinal) || code.StartsWith("glacierice", StringComparison.Ordinal) || code.StartsWith("packedglacierice", StringComparison.Ordinal))
            {
                return Cover.Snow;
            }

            if (code.StartsWith("rock", StringComparison.Ordinal) || code.StartsWith("crackedrock", StringComparison.Ordinal))
            {
                return Cover.Rock;
            }

            return code.Length == 0 || code == "air" ? Cover.None : Cover.Other;
        }

        /// <summary>The first rock below the ground's cover, looking at most 12 blocks down.</summary>
        private static string RockUnder(IBlockAccessor blocks, BlockPos pos, int groundY)
        {
            for (int y = groundY; y > Math.Max(0, groundY - 12); y--)
            {
                pos.Y = y;
                string code = blocks.GetBlock(pos, BlockLayersAccess.Solid)?.Code?.Path;
                if (code != null && code.StartsWith("rock-", StringComparison.Ordinal))
                {
                    return code[5..];
                }
            }

            return null;
        }

        private static string Describe(OwnTerrainSystem own, int side, int originX, int originZ, int seaLevel, int columns, int[] ground, Cover[] cover, Dictionary<string, int> rocks, Dictionary<string, int> deepRocks, Dictionary<string, int> ores, long deepBlocks, long caveAir)
        {
            var lines = new StringBuilder();
            lines.AppendLine($"Terrain test of {side} x {side} blocks from x {originX}, z {originZ} ({columns} columns generated).");
            lines.AppendLine(own != null && own.Active
                ? $"Terrain: the mod's own land ({own.ChunksFilled} chunk columns filled this session, {own.StoryAreaCount} story location areas levelled)."
                : $"Terrain: the game's own ({own?.InactiveReason ?? "own terrain system missing"}).");
            if (own?.Land != null)
            {
                Landscape.LandscapeWorld world = own.Land.World;
                lines.AppendLine($"Simulated land: {world.WindowsBuilt} wide windows built (mean {world.MeanWindowMilliseconds / 1000.0:0.0} s each), {world.TilesBuilt} tiles built (mean {world.MeanTileMilliseconds / 1000.0:0.0} s each).");
                Landscape.Shores shores = own.Land.Shores;
                lines.AppendLine(shores == null
                    ? "Coasts shaped by waves: off in this world."
                    : $"Coasts shaped by waves: on; {shores.PatchesBuilt} shore patches of 1 km built (mean {shores.MeanPatchMilliseconds / 1000.0:0.00} s each).");
            }

            int[] heights = ground.Where(h => h >= 0).ToArray();
            if (heights.Length == 0)
            {
                lines.AppendLine("Nothing was generated.");
                return lines.ToString();
            }

            int land = heights.Count(h => h >= seaLevel);
            lines.AppendLine($"Ground height above sea level: lowest {heights.Min() - seaLevel}, mean {heights.Average() - seaLevel:0.0}, highest {heights.Max() - seaLevel}; land {100.0 * land / heights.Length:0.0}% of columns.");
            int highest = Array.IndexOf(ground, heights.Max());
            lines.AppendLine($"Highest point: /tp ={originX + highest % side} ={heights.Max() + 3} ={originZ + highest / side}");
            string sampler = TerrainSamplerBridge.CompareWithGenerated(ground, side, originX, originZ);
            if (sampler != null)
            {
                lines.AppendLine(sampler);
            }

            var counts = new int[Enum.GetValues(typeof(Cover)).Length];
            foreach (Cover kind in cover)
            {
                counts[(int)kind]++;
            }

            lines.Append("Cover:");
            foreach (Cover kind in (Cover[])Enum.GetValues(typeof(Cover)))
            {
                if (counts[(int)kind] > 0)
                {
                    lines.Append($" {kind.ToString().ToLowerInvariant()} {100.0 * counts[(int)kind] / columns:0.0}%;");
                }
            }

            lines.AppendLine();
            lines.AppendLine("Rock under the cover: " + Top(rocks, columns) + ".");
            lines.AppendLine("Rock deep in sampled columns: " + Top(deepRocks, deepBlocks) + ".");
            lines.AppendLine($"Caves: {100.0 * caveAir / Math.Max(1, deepBlocks):0.00}% air below the ground in sampled columns. Ore blocks found: {(ores.Count == 0 ? "none" : string.Join(", ", ores.OrderByDescending(o => o.Value).Select(o => $"{o.Key} {o.Value}")))}.");
            return lines.ToString();
        }

        private static string Top(Dictionary<string, int> counts, long total)
        {
            if (counts.Count == 0)
            {
                return "none";
            }

            return string.Join(", ", counts.OrderByDescending(c => c.Value).Take(8).Select(c => $"{c.Key} {100.0 * c.Value / Math.Max(1, total):0.0}%"));
        }

        private static void DrawMap(string path, int side, int seaLevel, int[] ground, Cover[] cover)
        {
            var rgb = new byte[side * side * 3];
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    int i = z * side + x;
                    if (ground[i] < 0)
                    {
                        continue;
                    }

                    // Light from the north-west: brighter on slopes that face it.
                    int west = x > 0 && ground[i - 1] >= 0 ? ground[i - 1] : ground[i];
                    int north = z > 0 && ground[i - side] >= 0 ? ground[i - side] : ground[i];
                    double shade = Math.Clamp(1 + 0.12 * ((west - ground[i]) + (north - ground[i])), 0.55, 1.35);
                    (int r, int g, int b) = cover[i] switch
                    {
                        Cover.Salt => (40, 80, 150),
                        Cover.Water => (70, 120, 200),
                        Cover.Ice => (190, 215, 235),
                        Cover.Sand => (220, 205, 150),
                        Cover.Gravel => (150, 145, 135),
                        Cover.Snow => (245, 245, 250),
                        Cover.Rock => (120, 115, 110),
                        _ => (95, 150, 75),
                    };
                    if (cover[i] != Cover.Salt && cover[i] != Cover.Water && cover[i] != Cover.Ice)
                    {
                        double lift = Math.Clamp((ground[i] - seaLevel) / 120.0, 0, 1) * 0.35;
                        r = (int)(r + (255 - r) * lift);
                        g = (int)(g + (255 - g) * lift);
                        b = (int)(b + (255 - b) * lift);
                    }
                    else
                    {
                        shade = 1;
                    }

                    rgb[i * 3] = (byte)Math.Clamp(r * shade, 0, 255);
                    rgb[i * 3 + 1] = (byte)Math.Clamp(g * shade, 0, 255);
                    rgb[i * 3 + 2] = (byte)Math.Clamp(b * shade, 0, 255);
                }
            }

            PngWriter.Write(path, side, side, rgb);
        }
    }
}
