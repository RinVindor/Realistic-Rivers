using System;
using System.IO;
using System.Text;
using System.Threading;
using RealisticRivers.Commands;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// Generates the land around a planned river, then checks what was really built: draws a top-down map of the
    /// generated blocks with the plan laid over it and measures how much of the planned channel holds water and how
    /// closely untouched land matches the terrain prediction. Writes a PNG and a text report to the game's data folder.
    /// </summary>
    public sealed class RiverTestRun
    {
        private const int ChunkSize = 32;
        private const int StallLimitSeconds = 180;
        private const int PredictionStep = 4;

        private readonly RiverPlannerSystem planner;
        private readonly ICoreServerAPI api;
        private readonly int radiusChunks;
        private readonly double minWidth;
        private readonly Action<string> report;
        private readonly Action onFinished;

        private int centreChunkX;
        private int centreChunkZ;
        private int expected;
        private int loaded;
        private long watchdog;
        private DateTime lastProgress;
        private bool finished;

        public RiverTestRun(RiverPlannerSystem planner, ICoreServerAPI api, int radiusChunks, double minWidth, Action<string> report, Action onFinished)
        {
            this.planner = planner;
            this.api = api;
            this.radiusChunks = Math.Clamp(radiusChunks, 1, 64);
            this.minWidth = minWidth;
            this.report = report;
            this.onFinished = onFinished;
        }

        /// <summary>Starts near a block position: on the nearest planned river at least the minimum width, if there is one.</summary>
        public void Start(int nearX, int nearZ)
        {
            planner.RunInBackground(() =>
            {
                RiverTile tile = planner.Tiles.GetForBlock(nearX, nearZ);
                int point = tile.NearestPoint(nearX, nearZ, minWidth, out _);
                if (point < 0)
                {
                    point = tile.NearestPoint(nearX, nearZ, 0, out _);
                }

                int x = point >= 0 ? (int)tile.X[point] : nearX;
                int z = point >= 0 ? (int)tile.Z[point] : nearZ;
                centreChunkX = x / ChunkSize;
                centreChunkZ = z / ChunkSize;
                string river = point >= 0 ? $"a river {tile.HalfWidth[point] * 2:0.#} blocks wide" : "no planned river (none in this tile)";
                return $"Test run: generating {(2 * radiusChunks + 1) * (2 * radiusChunks + 1)} chunk columns around x {x}, z {z}, on {river}.";
            }, message =>
            {
                report(message);
                if (!message.StartsWith("Failed", StringComparison.Ordinal))
                {
                    LoadArea();
                }
                else
                {
                    Finish();
                }
            });
        }

        private void LoadArea()
        {
            int side = 2 * radiusChunks + 1;
            expected = side * side;
            lastProgress = DateTime.UtcNow;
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
            if (Interlocked.Increment(ref loaded) == expected)
            {
                api.Event.EnqueueMainThreadTask(Collect, "realisticrivers-testrun");
            }
        }

        private void OnWatchdog(float deltaSeconds)
        {
            if (finished)
            {
                return;
            }

            if ((DateTime.UtcNow - lastProgress).TotalSeconds > StallLimitSeconds)
            {
                report($"Test run: chunk generation stalled at {loaded} of {expected} columns; checking what is there.");
                Collect();
            }
        }

        /// <summary>Reads the generated columns on the main thread, then analyses them in the background.</summary>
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
            var columns = new GeneratedArea(originX, originZ, side);
            IBlockAccessor blocks = api.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            for (int chunkZ = 0; chunkZ < side / ChunkSize; chunkZ++)
            {
                for (int chunkX = 0; chunkX < side / ChunkSize; chunkX++)
                {
                    IMapChunk mapChunk = api.WorldManager.GetMapChunk(originX / ChunkSize + chunkX, originZ / ChunkSize + chunkZ);
                    if (mapChunk == null)
                    {
                        continue;
                    }

                    for (int i = 0; i < ChunkSize * ChunkSize; i++)
                    {
                        int localX = chunkX * ChunkSize + i % ChunkSize;
                        int localZ = chunkZ * ChunkSize + i / ChunkSize;
                        int column = localZ * side + localX;
                        columns.Generated[column] = true;
                        columns.GroundY[column] = mapChunk.WorldGenTerrainHeightMap[i];
                        int rainY = mapChunk.RainHeightMap[i];
                        pos.Set(originX + localX, rainY, originZ + localZ);
                        Block fluid = blocks.GetBlock(pos, BlockLayersAccess.Fluid);
                        columns.SurfaceY[column] = rainY;
                        columns.Water[column] = fluid != null && fluid.IsLiquid();
                    }
                }
            }

            string folder = api.GetOrCreateDataPath(RiversCommands.DataFolder);
            planner.RunInBackground(() => Analyse(columns, folder), message =>
            {
                report(message);
                Finish();
            });
        }

        private void Finish()
        {
            finished = true;
            onFinished?.Invoke();
        }

        private string Analyse(GeneratedArea area, string folder)
        {
            int side = area.Side;
            int seaLevel = planner.Settings.SeaLevel;
            var noise = new WorldgenNoiseSet(planner.Settings);
            var rgb = new byte[side * side * 3];
            int generated = 0;
            int channelColumns = 0;
            int channelWithWater = 0;
            int strayWater = 0;
            int compared = 0;
            int exact = 0;
            int close = 0;
            long totalError = 0;

            RiverTile tile = null;
            for (int localZ = 0; localZ < side; localZ++)
            {
                for (int localX = 0; localX < side; localX++)
                {
                    int column = localZ * side + localX;
                    if (!area.Generated[column])
                    {
                        continue;
                    }

                    generated++;
                    int x = area.OriginX + localX;
                    int z = area.OriginZ + localZ;
                    if (tile == null || !tile.Contains(x, z))
                    {
                        tile = planner.Tiles.GetForBlock(x, z);
                    }

                    RiverColumn river = tile.Query(x, z);
                    bool water = area.Water[column];
                    int surface = area.SurfaceY[column];
                    (byte r, byte g, byte b) colour;
                    if (river.InChannel && river.WaterY >= seaLevel - 1)
                    {
                        int vanillaGround = planner.Sampler.ExactColumn(noise, x, z).SurfaceY;
                        if (vanillaGround >= seaLevel - 1)
                        {
                            channelColumns++;
                            if (water)
                            {
                                channelWithWater++;
                            }
                        }

                        colour = water ? ((byte)40, (byte)110, (byte)255) : ((byte)230, (byte)30, (byte)30);
                    }
                    else if (water)
                    {
                        bool above = surface >= seaLevel;
                        if (above && !river.Found)
                        {
                            strayWater++;
                        }

                        colour = above && !river.Found ? ((byte)255, (byte)0, (byte)255) : ((byte)20, (byte)40, (byte)110);
                    }
                    else
                    {
                        double shade = Math.Clamp((surface - seaLevel) / 80.0, 0, 1);
                        colour = river.Found
                            ? ((byte)(190 + 40 * shade), (byte)(170 + 40 * shade), (byte)(120 + 40 * shade))
                            : ((byte)(70 + 120 * shade), (byte)(120 + 80 * shade), (byte)(60 + 100 * shade));
                    }

                    int pixel = column * 3;
                    rgb[pixel] = colour.r;
                    rgb[pixel + 1] = colour.g;
                    rgb[pixel + 2] = colour.b;

                    if (!river.Found && localX % PredictionStep == 0 && localZ % PredictionStep == 0)
                    {
                        int error = Math.Abs(planner.Sampler.ExactColumn(noise, x, z).SurfaceY - area.GroundY[column]);
                        compared++;
                        totalError += error;
                        exact += error == 0 ? 1 : 0;
                        close += error <= 2 ? 1 : 0;
                    }
                }
            }

            int centreX = area.OriginX + side / 2;
            int centreZ = area.OriginZ + side / 2;
            string name = $"testrun_{centreX}_{centreZ}";
            PngWriter.Write(Path.Combine(folder, name + ".png"), side, side, rgb);

            var text = new StringBuilder();
            text.AppendLine($"Realistic Rivers test run around x {centreX}, z {centreZ}: {generated} of {side * side} columns generated.");
            text.AppendLine(channelColumns > 0
                ? $"Planned channel on land: {channelColumns} columns, {100.0 * channelWithWater / channelColumns:0.#}% hold water."
                : "Planned channel on land: none in this area.");
            text.AppendLine($"Water above sea level outside any planned river or bank: {strayWater} columns.");
            text.AppendLine(compared > 0
                ? $"Terrain away from rivers vs prediction ({compared} columns): {100.0 * exact / compared:0.#}% exact, {100.0 * close / compared:0.#}% within 2 blocks, mean error {(double)totalError / compared:0.##}."
                : "Terrain away from rivers: nothing to compare.");
            text.Append($"Map: {Path.Combine(folder, name + ".png")} (light blue = river water, red = planned channel without water, tan = banks, magenta = stray water, dark blue = sea or lake).");
            File.WriteAllText(Path.Combine(folder, name + ".txt"), text.ToString());
            return text.ToString();
        }

        private sealed class GeneratedArea
        {
            public GeneratedArea(int originX, int originZ, int side)
            {
                OriginX = originX;
                OriginZ = originZ;
                Side = side;
                Generated = new bool[side * side];
                Water = new bool[side * side];
                GroundY = new int[side * side];
                SurfaceY = new int[side * side];
            }

            public int OriginX { get; }
            public int OriginZ { get; }
            public int Side { get; }
            public bool[] Generated { get; }
            public bool[] Water { get; }
            public int[] GroundY { get; }
            public int[] SurfaceY { get; }
        }
    }
}
