using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using RealisticRivers.Blocks;
using RealisticRivers.Commands;
using RealisticRivers.Planner;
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

        /// <summary>Narrowest river, in blocks, whose tile edge crossings the report checks.</summary>
        internal const double SeamMinWidth = 4;

        /// <summary>How far below the rain height to look for water hidden under trees, plants or snow.</summary>
        private const int MaxCoverDepth = 40;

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

        /// <summary>The kinds of place a test run can look at; see <see cref="Start"/>.</summary>
        public static readonly string[] Targets = { "river", "delta", "steep", "fall", "large", "edge", "descent", "deltascan", "network", "spot", "corner", "swallow" };

        /// <summary>
        /// Rings of tiles around the start that "delta" searches (stopping at the first ring with a delta) and
        /// "deltascan" plans in full. 1 = the start tile and the eight around it.
        /// </summary>
        public int DeltaSearchTiles { get; set; } = 1;

        private string target = "river";
        private int targetPoint = -1;
        private RiverTile targetTile;

        /// <summary>Marks a report from a run that only planned and generates no chunks.</summary>
        private const string ScanOnly = "\u0001";

        /// <summary>
        /// Starts near a block position, at a place chosen from the plan of the tile there:
        /// "river" the nearest river at least the minimum width; "delta" the delta of the largest river within
        /// <see cref="DeltaSearchTiles"/> rings of tiles; "steep" the steepest river at least two blocks wide; "descent" the river whose water drops most over about half a kilometre each way; "fall" the biggest drop in water level
        /// between two planned points (a waterfall or step); "large" the widest river on land; "edge" the river
        /// crossing an edge of the tile that its neighbour's plan continues worst. Falls back to the nearest river.
        /// "deltascan" generates nothing: it plans <see cref="DeltaSearchTiles"/> rings of tiles and reports every river
        /// mouth in them (see <see cref="DeltaScan"/>). "spot" centres the map exactly on the given position (a place
        /// a player reported). "swallow" checks which swallow holes a river ends in, in the nearest tile with any within
        /// <see cref="DeltaSearchTiles"/> rings, and centres on the one with the largest stream.
        /// </summary>
        public void Start(int nearX, int nearZ, string kind = "river")
        {
            target = string.IsNullOrWhiteSpace(kind) ? "river" : kind.Trim().ToLowerInvariant();
            planner.RunInBackground(() =>
            {
                RiverTile tile = planner.Tiles.GetForBlock(nearX, nearZ);
                int point = -1;
                string found = null;
                int? edgeX = null;
                int? edgeZ = null;
                switch (target)
                {
                    case "deltascan":
                        {
                            var scan = new DeltaScan(planner);
                            scan.Scan(nearX, nearZ, Math.Max(0, DeltaSearchTiles), false);
                            return ScanOnly + scan.WriteReport(api.GetOrCreateDataPath(RiversCommands.DataFolder), $"{planner.Settings.Seed}_{nearX}_{nearZ}", nearX, nearZ);
                        }

                    case "network":
                        return ScanOnly + NetworkExport.Write(planner.Tiles.GetForBlock(nearX, nearZ), api.GetOrCreateDataPath(RiversCommands.DataFolder), $"{planner.Settings.Seed}_{nearX}_{nearZ}");

                    case "delta":
                        {
                            var scan = new DeltaScan(planner);
                            scan.Scan(nearX, nearZ, Math.Max(1, DeltaSearchTiles), false);
                            scan.WriteReport(api.GetOrCreateDataPath(RiversCommands.DataFolder), $"{planner.Settings.Seed}_{nearX}_{nearZ}", nearX, nearZ);
                            var mouth = scan.LargestDelta(nearX, nearZ);
                            if (mouth != null)
                            {
                                tile = mouth.Value.Tile;
                                point = tile.NearestDeltaApex(mouth.Value.Mouth.X, mouth.Value.Mouth.Z, out _);
                            }

                            found = point >= 0 && IsApex(tile, point) ? $"a delta (river draining {mouth?.Mouth.AreaKm2:0} km²)" : $"no delta within {Math.Max(1, DeltaSearchTiles)} tiles";
                            break;
                        }

                    case "steep":
                        point = BestPoint(tile, p => tile.HalfWidth[p] >= 1 ? tile.Slope[p] : double.NaN);
                        found = point >= 0 ? $"the steepest river, slope {tile.Slope[point] * 100:0.##}%, flow {tile.Velocity[point]:0.##} m/s" : null;
                        break;
                    case "fall":
                        point = BestPoint(tile, p => p + 1 < tile.PointCount && SameChain(tile, p, p + 1) ? tile.WaterY[p] - tile.WaterY[p + 1] : double.NaN);
                        found = point >= 0 ? $"the biggest water drop, {tile.WaterY[point] - tile.WaterY[point + 1]} blocks over one planned step" : null;
                        break;
                    case "large":
                        point = BestPoint(tile, p => tile.InWater(p) ? double.NaN : tile.HalfWidth[p]);
                        found = point >= 0 ? "the widest river on land" : null;
                        break;
                    case "edge":
                        (edgeX, edgeZ, found) = WorstEdgeCrossing(tile);
                        break;
                    case "corner":
                        {
                            // The widest river crossing the diagonal of a corner square of a tile that is stitched to
                            // its neighbours, where two neighbours' plans meet.
                            if (TileStitcher.IsLead(tile.TileX, tile.TileZ))
                            {
                                tile = planner.Tiles.Get(tile.TileX + 1, tile.TileZ);
                            }

                            RiverTile corners = tile;
                            point = BestPoint(corners, p => OnCornerDiagonal(corners, p) ? corners.HalfWidth[p] : double.NaN);
                            found = point >= 0 ? "the widest river crossing a corner square's diagonal" : null;
                            break;
                        }

                    case "spot":
                        (edgeX, edgeZ, found) = (nearX, nearZ, "the requested spot");
                        break;
                    case "swallow":
                        (edgeX, edgeZ, found) = SwallowHoles(tile);
                        break;
                    case "descent":
                        point = BestPoint(tile, p => DropAround(tile, p));
                        found = point >= 0 ? $"the biggest descent ({tile.HalfWidth[point] * 2:0.#} blocks wide), water {DropAround(tile, point):0} blocks lower over {2 * DescentReach * planner.World.SampleSpacing} blocks of river" : null;
                        break;
                }

                if (point >= 0)
                {
                    targetPoint = point;
                    targetTile = tile;
                }

                if (point < 0 && edgeX == null)
                {
                    point = tile.NearestPoint(nearX, nearZ, minWidth, out _);
                    if (point < 0)
                    {
                        point = tile.NearestPoint(nearX, nearZ, 0, out _);
                    }

                    found = target == "river" || found == null ? (target == "river" ? null : $"nothing for target {target}, so the nearest river") : found;
                }

                int x = edgeX ?? (point >= 0 ? (int)tile.X[point] : nearX);
                int z = edgeZ ?? (point >= 0 ? (int)tile.Z[point] : nearZ);
                centreChunkX = x / ChunkSize;
                centreChunkZ = z / ChunkSize;
                string river = point >= 0 ? $"a river {tile.HalfWidth[point] * 2:0.#} blocks wide" : edgeX != null ? (target == "spot" ? "a chosen spot" : target == "swallow" ? "a swallow hole" : "a tile edge") : "no planned river (none in this tile)";
                if (found != null)
                {
                    river += ", " + found;
                }

                return $"Test run ({target}): generating {(2 * radiusChunks + 1) * (2 * radiusChunks + 1)} chunk columns around x {x}, z {z}, on {river}.";
            }, message =>
            {
                if (message.StartsWith(ScanOnly, StringComparison.Ordinal))
                {
                    report(message.Substring(ScanOnly.Length));
                    Finish();
                    return;
                }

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

        /// <summary>How near a swallow hole's middle a river has to end to count as vanishing in it, in blocks.</summary>
        private const double SwallowEnd = 48;

        /// <summary>
        /// Compares the swallow holes of the nearest tile that has any with where its planned rivers end. Returns the
        /// place of the hole with the largest stream, and what was found.
        /// </summary>
        private (int? X, int? Z, string Found) SwallowHoles(RiverTile start)
        {
            if (planner.Ground is not ISinkingGround sinking)
            {
                return (null, null, null);
            }

            int rings = Math.Max(0, DeltaSearchTiles);
            for (int ring = 0; ring <= rings; ring++)
            {
                for (int dz = -ring; dz <= ring; dz++)
                {
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring)
                        {
                            continue;
                        }

                        int minX = start.OriginX + dx * start.Size;
                        int minZ = start.OriginZ + dz * start.Size;
                        List<SunkenStream> streams = sinking.SunkenStreams(minX, minZ, minX + start.Size, minZ + start.Size);
                        if (streams.Count > 0)
                        {
                            return SwallowHoles(planner.Tiles.GetForBlock(minX + start.Size / 2, minZ + start.Size / 2), streams);
                        }
                    }
                }
            }

            return (null, null, null);
        }

        private static (int? X, int? Z, string Found) SwallowHoles(RiverTile tile, List<SunkenStream> streams)
        {
            int taken = 0;
            var list = new StringBuilder();
            foreach (SunkenStream stream in streams.OrderByDescending(s => s.AreaKm2))
            {
                double nearest = double.MaxValue;
                for (int chain = 0; chain < tile.ChainCount; chain++)
                {
                    int end = tile.ChainEnd(chain) - 1;
                    double toX = tile.X[end] - stream.X;
                    double toZ = tile.Z[end] - stream.Z;
                    nearest = Math.Min(nearest, Math.Sqrt(toX * toX + toZ * toZ));
                }

                taken += nearest <= SwallowEnd ? 1 : 0;
                list.Append($"\n  x {stream.X:0}, z {stream.Z:0} (stream draining {stream.AreaKm2:0.0} km²): nearest river end {nearest:0} blocks away");
            }

            SunkenStream largest = streams.MaxBy(s => s.AreaKm2);
            return ((int)largest.X, (int)largest.Z, $"a river ends in {taken} of the {streams.Count} swallow holes of tile {tile.TileX},{tile.TileZ}:{list}\n");
        }

        /// <summary>The point of the tile's own rivers (not delta branches, inside the tile, at or above sea level) with the highest score.</summary>
        /// <summary>True when a planned point lies within a few blocks of the diagonal of one of the tile's corner squares.</summary>
        private static bool OnCornerDiagonal(RiverTile tile, int p)
        {
            double fromWest = tile.X[p] - tile.OriginX;
            double fromNorth = tile.Z[p] - tile.OriginZ;
            double alongX = Math.Min(fromWest, tile.Size - fromWest);
            double alongZ = Math.Min(fromNorth, tile.Size - fromNorth);
            return alongX < TileStitcher.Band && alongZ < TileStitcher.Band && Math.Abs(alongX - alongZ) < 12;
        }

        private static int BestPoint(RiverTile tile, System.Func<int, double> score)
        {
            int best = -1;
            double bestScore = double.MinValue;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                if (tile.ChainIsDistributary[chain] || tile.ChainForms[chain] != ChainForm.Course)
                {
                    continue;
                }

                for (int p = tile.ChainStart[chain]; p < tile.ChainEnd(chain); p++)
                {
                    if (!tile.Contains((int)tile.X[p], (int)tile.Z[p]) || tile.WaterY[p] < tile.SeaLevel - 1)
                    {
                        continue;
                    }

                    double value = score(p);
                    if (!double.IsNaN(value) && value > bestScore)
                    {
                        bestScore = value;
                        best = p;
                    }
                }
            }

            return best;
        }

        /// <summary>Planned points either side of a point over which "descent" measures the water's drop.</summary>
        private const int DescentReach = 32;

        /// <summary>Drop in water level from <see cref="DescentReach"/> points upstream to as many downstream, on one chain.</summary>
        private static double DropAround(RiverTile tile, int p)
        {
            int chain = ChainOf(tile, p);
            if (chain < 0 || tile.HalfWidth[p] < 0.5)
            {
                return double.NaN;
            }

            int up = Math.Max(tile.ChainStart[chain], p - DescentReach);
            int down = Math.Min(tile.ChainEnd(chain) - 1, p + DescentReach);
            return tile.WaterY[up] - tile.WaterY[down];
        }

        internal static int ChainOf(RiverTile tile, int point)
        {
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                if (point >= tile.ChainStart[chain] && point < tile.ChainEnd(chain))
                {
                    return chain;
                }
            }

            return -1;
        }

        private static bool SameChain(RiverTile tile, int a, int b)
        {
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                if (a >= tile.ChainStart[chain] && a < tile.ChainEnd(chain))
                {
                    return b < tile.ChainEnd(chain);
                }
            }

            return false;
        }

        /// <summary>
        /// The crossing of the tile's edges (rivers at least the seam check's width) that the neighbouring tile's plan
        /// continues worst: no river across, or the largest offset.
        /// </summary>
        private (int? X, int? Z, string Found) WorstEdgeCrossing(RiverTile tile)
        {
            (int Dx, int Dz)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
            double worst = -1;
            (int? X, int? Z, string Found) result = (null, null, null);
            foreach ((int dx, int dz) in sides)
            {
                int neighbourX = tile.TileX + dx;
                int neighbourZ = tile.TileZ + dz;
                if (neighbourX < 0 || neighbourZ < 0 || (long)neighbourX * tile.Size >= planner.Settings.MapSizeX || (long)neighbourZ * tile.Size >= planner.Settings.MapSizeZ)
                {
                    continue;
                }

                RiverTile neighbour = planner.Tiles.Get(neighbourX, neighbourZ);
                bool alongX = dz != 0;
                int edge = alongX ? (dz > 0 ? tile.OriginZ + tile.Size : tile.OriginZ) : (dx > 0 ? tile.OriginX + tile.Size : tile.OriginX);
                int from = alongX ? tile.OriginX : tile.OriginZ;
                List<TileSeams.Crossing> theirs = TileSeams.Crossings(neighbour, alongX, edge, from, from + tile.Size, SeamMinWidth / 2);
                foreach (TileSeams.Crossing crossing in TileSeams.Crossings(tile, alongX, edge, from, from + tile.Size, SeamMinWidth))
                {
                    double offset = double.MaxValue;
                    foreach (TileSeams.Crossing other in theirs)
                    {
                        offset = Math.Min(offset, Math.Abs(other.Along - crossing.Along));
                    }

                    double score = Math.Min(offset, 100000);
                    if (score > worst)
                    {
                        worst = score;
                        int along = (int)crossing.Along;
                        int x = alongX ? along : edge;
                        int z = alongX ? edge : along;
                        string how = offset == double.MaxValue || offset > TileSeams.MatchReach ? "no river across the edge in the neighbour's plan" : $"the neighbour's river {offset:0} blocks along the edge";
                        result = (x, z, $"the worst tile edge crossing ({crossing.HalfWidth * 2:0.#} blocks wide, {how})");
                    }
                }
            }

            return result;
        }

        private static bool IsApex(RiverTile tile, int point)
        {
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                if (tile.ChainIsDistributary[chain] && tile.ChainStart[chain] == point)
                {
                    return true;
                }
            }

            return false;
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
                        columns.SurfaceY[column] = rainY;
                        columns.WaterY[column] = TopWaterY(blocks, pos, rainY);
                        columns.Water[column] = columns.WaterY[column] == rainY;
                        columns.Bed[column] = BedKind(blocks, pos, columns.GroundY[column]);
                        if (columns.WaterY[column] >= 0)
                        {
                            pos.Y = columns.WaterY[column];
                            string top = blocks.GetBlock(pos, BlockLayersAccess.Fluid)?.Code?.Path;
                            columns.Ice[column] = top != null && top.StartsWith("lakeice", StringComparison.Ordinal);
                            if (columns.Ice[column] && pos.Y > 0)
                            {
                                pos.Y--;
                                top = blocks.GetBlock(pos, BlockLayersAccess.Fluid)?.Code?.Path;
                            }

                            (columns.Flow[column], columns.Rapid[column]) = FlowOf(top);
                            columns.Salt[column] = top != null && top.StartsWith("saltwater", StringComparison.Ordinal);
                        }
                        else
                        {
                            pos.Y = columns.GroundY[column];
                            columns.GroundBlock[column] = blocks.GetBlock(pos, BlockLayersAccess.Solid)?.BlockId ?? 0;
                            pos.Y++;
                            columns.AboveBlock[column] = blocks.GetBlock(pos, BlockLayersAccess.Solid)?.BlockId ?? 0;
                        }
                    }
                }
            }

            string folder = api.GetOrCreateDataPath(RiversCommands.DataFolder);
            var analysis = new RiverTestAnalysis(planner, api, target, targetTile, targetPoint);
            planner.RunInBackground(() => analysis.Analyse(columns, folder), message =>
            {
                report(message);
                Finish();
            });
        }

        /// <summary>
        /// Highest water block in a column, looking down from the rain height through leaves, plants and air (so a
        /// river under overhanging trees still counts), or -1 when solid ground comes first.
        /// </summary>
        private static int TopWaterY(IBlockAccessor blocks, BlockPos pos, int rainY)
        {
            for (int y = rainY; y > Math.Max(0, rainY - MaxCoverDepth); y--)
            {
                pos.Y = y;
                Block fluid = blocks.GetBlock(pos, BlockLayersAccess.Fluid);
                // Water, or ice on a frozen river (vanilla keeps lake ice in the fluid layer).
                if (fluid != null && fluid.BlockId != 0)
                {
                    return y;
                }

                Block solid = blocks.GetBlock(pos, BlockLayersAccess.Solid);
                bool cover = solid == null || solid.BlockId == 0 || solid.BlockMaterial == EnumBlockMaterial.Leaves
                    || solid.BlockMaterial == EnumBlockMaterial.Plant || solid.BlockMaterial == EnumBlockMaterial.Wood
                    || solid.BlockMaterial == EnumBlockMaterial.Snow;
                if (!cover)
                {
                    return -1;
                }
            }

            return -1;
        }

        /// <summary>Flow code of falling water.</summary>
        private const string FallingFlow = "d";

        /// <summary>Direction recorded for falling water (a waterfall's face): neither still nor flowing sideways.</summary>
        private const sbyte Falling = -2;

        /// <summary>
        /// Flow direction of a water block in 15 degree steps clockwise from north (see <see cref="RiverWater.StepIndex"/>),
        /// -1 for still water or none, and whether it is rapid water. Reads the mod's river water and vanilla's water.
        /// </summary>
        private static (sbyte Direction, bool Rapid) FlowOf(string path)
        {
            if (path == null)
            {
                return (-1, false);
            }

            string[] parts = path.Split('-');
            string flow;
            bool rapid;
            if (parts.Length == 5 && parts[0] == RiverWaterCodes.Family)
            {
                flow = parts[3];
                rapid = parts[2] == RiverWaterCodes.RapidSpeed;
            }
            else if (parts.Length == 3 && (parts[0] == "water" || parts[0] == "rapidwater"))
            {
                flow = parts[1];
                rapid = parts[0] == "rapidwater";
            }
            else
            {
                return (-1, false);
            }

            if (flow == FallingFlow)
            {
                return (Falling, rapid);
            }

            double? degrees = RiverWaterCodes.Degrees(flow);
            return degrees == null ? ((sbyte)-1, false) : ((sbyte)Math.Round(degrees.Value / RiverWaterCodes.StepDegrees), rapid);
        }

        /// <summary>What the top solid block is: 1 gravel, 2 sand, 3 rock, 0 anything else.</summary>
        private static byte BedKind(IBlockAccessor blocks, BlockPos pos, int groundY)
        {
            pos.Y = groundY;
            string path = blocks.GetBlock(pos, BlockLayersAccess.Solid)?.Code?.Path;
            if (path == null)
            {
                return 0;
            }

            if (path.StartsWith("gravel-", StringComparison.Ordinal))
            {
                return 1;
            }

            if (path.StartsWith("sand-", StringComparison.Ordinal))
            {
                return 2;
            }

            return path.StartsWith("rock-", StringComparison.Ordinal) ? (byte)3 : (byte)0;
        }

        private void Finish()
        {
            finished = true;
            onFinished?.Invoke();
        }

    }
}
