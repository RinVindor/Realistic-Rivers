using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using RealisticRivers.Blocks;
using RealisticRivers.Commands;
using RealisticRivers.Core;
using RealisticRivers.Gen;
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

        /// <summary>Narrowest river, in blocks, whose tile edge crossings the report checks.</summary>
        private const double SeamMinWidth = 4;

        /// <summary>How far below the rain height to look for water hidden under trees, plants or snow.</summary>
        private const int MaxCoverDepth = 40;

        /// <summary>Stray water this close to a planned river's bank counts as a possible leak.</summary>
        private const int LeakReach = 16;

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
        public static readonly string[] Targets = { "river", "delta", "steep", "fall", "large", "edge", "descent", "deltascan", "network", "spot", "corner" };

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
        /// a player reported).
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
                string river = point >= 0 ? $"a river {tile.HalfWidth[point] * 2:0.#} blocks wide" : edgeX != null ? (target == "spot" ? "a chosen spot" : "a tile edge") : "no planned river (none in this tile)";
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
                if (tile.ChainIsDistributary[chain])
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

        private static int ChainOf(RiverTile tile, int point)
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

        /// <summary>
        /// How high the tile's land and rivers reach: the highest ground on the planning grid, the highest river water,
        /// and the share of river points (inside the tile, own rivers) by height above sea level.
        /// </summary>
        private static string HeightSummary(RiverTile tile)
        {
            int seaLevel = tile.SeaLevel;
            float highestLand = float.MinValue;
            for (int cell = 0; cell < tile.Grid.Heights.Length; cell++)
            {
                (int x, int z) = tile.Grid.SamplePoint(cell % tile.Grid.Width, cell / tile.Grid.Width);
                if (tile.Contains(x, z))
                {
                    highestLand = Math.Max(highestLand, tile.Grid.Heights[cell]);
                }
            }

            int[] bands = { 10, 20, 40, 80 };
            var counts = new int[bands.Length];
            int points = 0;
            int highestWater = int.MinValue;
            int highestSource = int.MinValue;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                if (tile.ChainIsDistributary[chain])
                {
                    continue;
                }

                int start = tile.ChainStart[chain];
                if (tile.Contains((int)tile.X[start], (int)tile.Z[start]))
                {
                    highestSource = Math.Max(highestSource, tile.WaterY[start]);
                }

                for (int p = start; p < tile.ChainEnd(chain); p++)
                {
                    if (!tile.Contains((int)tile.X[p], (int)tile.Z[p]))
                    {
                        continue;
                    }

                    points++;
                    int above = tile.WaterY[p] - seaLevel;
                    highestWater = Math.Max(highestWater, tile.WaterY[p]);
                    for (int band = 0; band < bands.Length; band++)
                    {
                        counts[band] += above >= bands[band] ? 1 : 0;
                    }
                }
            }

            if (points == 0)
            {
                return $"Heights in tile {tile.TileX},{tile.TileZ}: highest land {highestLand - seaLevel:0} blocks above sea level; no rivers.";
            }

            var line = new StringBuilder($"Heights in tile {tile.TileX},{tile.TileZ}: highest land {highestLand - seaLevel:0} blocks above sea level (64-block cells), highest river water {highestWater - seaLevel} blocks, highest river start {highestSource - seaLevel} blocks; river points at least ");
            for (int band = 0; band < bands.Length; band++)
            {
                line.Append($"{(band > 0 ? ", " : string.Empty)}{bands[band]} blocks up: {100.0 * counts[band] / points:0.#}%");
            }

            return line.Append($" (of {points}).").ToString();
        }

        /// <summary>
        /// The tile's land and its drainage on the planning grid, by height above sea level: how much land there is at
        /// each height, how many cells drain enough to carry a river, and the largest drainage reached. Tells apart
        /// "no high land", "high land that never gathers enough water" and "rivers lost after the grid".
        /// </summary>
        private static string GridHeightSummary(RiverTile tile, double minDrainageKm2, bool hillStreams, bool hollowHeads)
        {
            PlanningGrid grid = tile.Grid;
            bool[] heads = hillStreams && grid.Receivers != null ? ChannelHeads.Find(grid.Width, grid.Heights, grid.Receivers, grid.WetDrainageKm2, grid.Outlets, grid.CellSize, hollowHeads) : null;
            int[] bands = { 0, 10, 20, 40, 80 };
            var land = new int[bands.Length];
            var rivers = new int[bands.Length];
            var largest = new double[bands.Length];
            var wetMean = new double[bands.Length];
            for (int cell = 0; cell < grid.Heights.Length; cell++)
            {
                (int x, int z) = grid.SamplePoint(cell % grid.Width, cell / grid.Width);
                if (!tile.Contains(x, z) || grid.Sea[cell])
                {
                    continue;
                }

                double above = grid.Heights[cell] - tile.SeaLevel;
                for (int band = 0; band < bands.Length; band++)
                {
                    if (above < bands[band])
                    {
                        continue;
                    }

                    land[band]++;
                    double drainage = grid.WetDrainageKm2 != null ? grid.WetDrainageKm2[cell] : 0;
                    rivers[band] += drainage >= minDrainageKm2 || (heads != null && heads[cell]) ? 1 : 0;
                    largest[band] = Math.Max(largest[band], drainage);
                    wetMean[band] += PlanningGrid.RainWeight(grid.Rain[cell]);
                }
            }

            var line = new StringBuilder("Planning grid by height above sea level (land cells / cells draining enough for a river or starting a hill stream / largest drainage km² / mean rain weight): ");
            for (int band = 0; band < bands.Length; band++)
            {
                line.Append($"{(band > 0 ? "; " : string.Empty)}{bands[band]}+: {land[band]} / {rivers[band]} / {largest[band]:0.##} / {(land[band] > 0 ? wetMean[band] / land[band] : 0):0.##}");
            }

            return line.Append('.').ToString();
        }

        /// <summary>Map of the tile's planning grid: land height, sea, cells that drain enough for a river, planned points.</summary>
        private static void DrawGrid(RiverTile tile, double minDrainageKm2, string path)
        {
            PlanningGrid grid = tile.Grid;
            int width = grid.Width;
            int height = grid.Height;
            var rgb = new byte[width * height * 3];
            for (int cell = 0; cell < width * height; cell++)
            {
                double above = grid.Heights[cell] - tile.SeaLevel;
                byte grey = (byte)Math.Clamp(60 + above * 195 / 160, 0, 255);
                (byte r, byte g, byte b) colour = grid.Sea[cell] ? ((byte)20, (byte)40, (byte)110)
                    : grid.WetDrainageKm2 != null && grid.WetDrainageKm2[cell] >= minDrainageKm2 ? ((byte)0, (byte)200, (byte)220)
                    : (grey, grey, grey);
                rgb[cell * 3] = colour.r;
                rgb[cell * 3 + 1] = colour.g;
                rgb[cell * 3 + 2] = colour.b;
            }

            for (int p = 0; p < tile.PointCount; p++)
            {
                int cell = grid.CellAt(tile.X[p], tile.Z[p]);
                if (cell >= 0)
                {
                    rgb[cell * 3] = 230;
                    rgb[cell * 3 + 1] = 30;
                    rgb[cell * 3 + 2] = 30;
                }
            }

            PngWriter.Write(path, width, height, rgb);
        }

        /// <summary>
        /// Side view of the target river's chain from its start to its end: bed (brown), water (blue) and the ground
        /// cut away above it (tan) along the river, 2 pixels per block of height, with the tested area marked in grey.
        /// </summary>
        private void DrawProfile(RiverTile tile, int point, GeneratedArea area, string path)
        {
            int chain = ChainOf(tile, point);
            if (chain < 0)
            {
                return;
            }

            int start = tile.ChainStart[chain];
            int count = tile.ChainEnd(chain) - start;
            int low = int.MaxValue;
            int high = int.MinValue;
            for (int p = start; p < start + count; p++)
            {
                low = Math.Min(low, Math.Min(tile.GroundY[p], tile.WaterY[p]));
                high = Math.Max(high, Math.Max(tile.GroundY[p], tile.WaterY[p]));
            }

            const int Scale = 2;
            int width = Math.Clamp(count, 2, 4000);
            int height = Math.Clamp((high - low + 8) * Scale, 32, 1200);
            var rgb = new byte[width * height * 3];
            for (int column = 0; column < width; column++)
            {
                int p = start + (int)((long)column * count / width);
                bool inArea = tile.X[p] >= area.OriginX && tile.X[p] < area.OriginX + area.Side && tile.Z[p] >= area.OriginZ && tile.Z[p] < area.OriginZ + area.Side;
                for (int row = 0; row < height; row++)
                {
                    int y = high + 4 - row / Scale;
                    int bedTop = tile.WaterY[p] - tile.Depth[p];
                    (byte r, byte g, byte b) colour = y <= bedTop ? ((byte)120, (byte)90, (byte)60)
                        : y <= tile.WaterY[p] ? ((byte)40, (byte)110, (byte)255)
                        : y <= tile.GroundY[p] ? ((byte)200, (byte)170, (byte)130)
                        : inArea ? ((byte)215, (byte)215, (byte)215) : ((byte)245, (byte)245, (byte)245);
                    if (y == tile.SeaLevel - 1 && y > tile.WaterY[p] && y > tile.GroundY[p])
                    {
                        colour = ((byte)20, (byte)40, (byte)110);
                    }

                    int pixel = (row * width + column) * 3;
                    rgb[pixel] = colour.r;
                    rgb[pixel + 1] = colour.g;
                    rgb[pixel + 2] = colour.b;
                }
            }

            PngWriter.Write(path, width, height, rgb);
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
            planner.RunInBackground(() => Analyse(columns, folder), message =>
            {
                report(message);
                Finish();
            });
        }

        /// <summary>Code of a block by id, for test spot labels.</summary>
        private string BlockName(int id) => api.World.GetBlock(id)?.Code?.ToShortString() ?? "air";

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

        /// <summary>
        /// Flow direction of a water block in 15 degree steps clockwise from north (see <see cref="RiverWater.StepIndex"/>),
        /// -1 for still water or none, and whether it is rapid water. Reads the mod's river water and vanilla's water.
        /// </summary>
        /// <summary>Flow code of falling water.</summary>
        private const string FallingFlow = "d";

        /// <summary>Direction recorded for falling water (a waterfall's face): neither still nor flowing sideways.</summary>
        private const sbyte Falling = -2;

        /// <summary>Direction recorded for still water.</summary>
        private const sbyte Still = -1;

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

        private string Analyse(GeneratedArea area, string folder)
        {
            int side = area.Side;
            int seaLevel = planner.Settings.SeaLevel;
            var noise = new WorldgenNoiseSet(planner.Settings);
            var rgb = new byte[side * side * 3];
            int generated = 0;
            int channelColumns = 0;
            int channelWithWater = 0;
            int channelCovered = 0;
            int gravelBeds = 0;
            int sandBeds = 0;
            int rockBeds = 0;
            int iced = 0;
            int channelWrongLevel = 0;
            var levelSpots = new Spots();
            var flow = new FlowCounts();
            int stillColumns = 0;
            int strayNearRivers = 0;
            int bankWater = 0;
            var leakSpots = new Spots();
            int strayWater = 0;
            var shoreSteps = new int[3];
            int compared = 0;
            int exact = 0;
            int close = 0;
            long totalError = 0;
            int erodedColumns = 0;
            int maxErosionCut = 0;
            long totalErosionCut = 0;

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
                    int waterY = area.WaterY[column];
                    bool water = waterY >= 0;
                    int surface = area.SurfaceY[column];
                    (byte r, byte g, byte b) colour;
                    if (river.InChannel && river.WaterY >= seaLevel - 1 && !(river.JoinsWater && river.InLake))
                    {
                        // Every planned channel column counts, including stretches through ponds and lakes, which must
                        // stay under water too. There the water stands at the lake's level.
                        channelColumns++;
                        gravelBeds += area.Bed[column] == 1 ? 1 : 0;
                        sandBeds += area.Bed[column] == 2 ? 1 : 0;
                        rockBeds += area.Bed[column] == 3 ? 1 : 0;
                        iced += area.Ice[column] ? 1 : 0;
                        if (water && (Math.Abs(waterY - river.WaterY) <= 1 || waterY == seaLevel - 1))
                        {
                            CountShore(area, localX, localZ, waterY, shoreSteps);
                            channelWithWater++;
                            channelCovered += area.Water[column] ? 0 : 1;
                            if (!river.InLake)
                            {
                                stillColumns += area.Flow[column] == Still ? 1 : 0;
                                CountFlow(area.Flow[column], area.Rapid[column], river, flow);
                            }
                        }
                        else if (water)
                        {
                            channelWrongLevel++;
                            levelSpots.Add(x, Math.Max(waterY, river.WaterY) + 3, z, $"water at {waterY}, planned {river.WaterY}");
                        }
                        else
                        {
                            levelSpots.Add(x, Math.Max(area.GroundY[column], river.WaterY) + 3, z, $"dry, planned water at {river.WaterY}, ground {area.GroundY[column]} {BlockName(area.GroundBlock[column])} under {BlockName(area.AboveBlock[column])}");
                        }

                        colour = water ? ((byte)40, (byte)110, (byte)255) : ((byte)230, (byte)30, (byte)30);
                    }
                    else if (water)
                    {
                        bool above = waterY >= seaLevel;
                        if (above && river.Found && !river.InLake && !river.InChannel)
                        {
                            // Water standing on a bank: the river has spilled, or a pond reaches the river.
                            bankWater++;
                            leakSpots.Add(x, waterY + 3, z, area.Flow[column] == Still ? "standing" : "moving");
                        }

                        if (above && !river.Found)
                        {
                            strayWater++;
                            strayNearRivers += NearRiver(tile, x, z) ? 1 : 0;
                        }

                        colour = above && !river.Found ? ((byte)255, (byte)0, (byte)255) : ((byte)20, (byte)40, (byte)110);
                    }
                    else
                    {
                        double shade = Math.Clamp((surface - seaLevel) / 160.0, 0, 1);
                        colour = river.Found && !(river.JoinsWater && river.InLake)
                            ? ((byte)(190 + 40 * shade), (byte)(170 + 40 * shade), (byte)(120 + 40 * shade))
                            : ((byte)(70 + 120 * shade), (byte)(120 + 80 * shade), (byte)(60 + 100 * shade));
                    }

                    int pixel = column * 3;
                    rgb[pixel] = colour.r;
                    rgb[pixel + 1] = colour.g;
                    rgb[pixel + 2] = colour.b;

                    if (!river.Found && localX % PredictionStep == 0 && localZ % PredictionStep == 0)
                    {
                        int vanilla = planner.Sampler.ExactColumn(noise, x, z).SurfaceY;
                        int predicted = planner.ErodedSurface(vanilla, x, z);
                        int error = Math.Abs(predicted - area.GroundY[column]);
                        int cut = vanilla - predicted;
                        erodedColumns += cut > 0 ? 1 : 0;
                        maxErosionCut = Math.Max(maxErosionCut, cut);
                        totalErosionCut += cut;
                        compared++;
                        totalError += error;
                        exact += error == 0 ? 1 : 0;
                        close += error <= 2 ? 1 : 0;
                    }
                }
            }

            (int checkedPoints, int dryPoints, int breaks, int lakeDry, Spots lakeDrySpots) = CountBreaks(area);
            int centreX = area.OriginX + side / 2;
            int centreZ = area.OriginZ + side / 2;
            string name = $"testrun_{target}_{centreX}_{centreZ}";
            DrawPlan(area, rgb);
            PngWriter.Write(Path.Combine(folder, name + ".png"), side, side, rgb);
            if (targetTile != null && targetPoint >= 0)
            {
                DrawProfile(targetTile, targetPoint, area, Path.Combine(folder, name + "_profile.png"));
            }

            var summary = new StringBuilder();
            summary.AppendLine($"Realistic Rivers test run around x {centreX}, z {centreZ}: {generated} of {side * side} columns generated.");
            summary.AppendLine(channelColumns > 0
                ? $"Planned channel on land: {channelColumns} columns, {100.0 * channelWithWater / channelColumns:0.#}% hold water at the planned level ({channelCovered} of them under trees, plants or snow), {channelWrongLevel} hold water at another level, {channelColumns - channelWithWater - channelWrongLevel} are dry.{levelSpots}"
                : "Planned channel on land: none in this area.");
            if (channelColumns > 0)
            {
                summary.AppendLine($"Channel bed (top block): {100.0 * gravelBeds / channelColumns:0.#}% gravel, {100.0 * sandBeds / channelColumns:0.#}% sand, {100.0 * rockBeds / channelColumns:0.#}% bare rock, the rest other blocks or boulders. Frozen surface: {100.0 * iced / channelColumns:0.#}%.");
            }

            summary.AppendLine(checkedPoints > 0
                ? $"Breaks along the rivers: {breaks} ({dryPoints} of {checkedPoints} centre-line points without water)."
                : "Breaks along the rivers: no centre-line points in this area.");
            if (planner.World.EndAtShore)
            {
                summary.AppendLine($"Planned points left uncut as lake or sea that are dry land in the world: {lakeDry} (spits along a shore, or a river stopping short).{lakeDrySpots}");
            }
            if (flow.Flowing > 0 || channelWithWater > 0)
            {
                summary.AppendLine($"Current: {flow.Flowing} river water columns outside lakes flow and {stillColumns} are still; {(flow.Flowing > 0 ? 100.0 * flow.Downstream / flow.Flowing : 0):0.#}% of the flowing ones point downstream (within 45 degrees of the plan) and {(flow.Flowing > 0 ? 100.0 * flow.Matching / flow.Flowing : 0):0.#}% match the planned direction to the nearest 15 degrees; {flow.Rapid} are rapids.");
            }

            (double bendWidths, int bendX, int bendZ, int sharpBends) = SharpestBend(area);
            if (bendWidths < double.MaxValue)
            {
                summary.AppendLine($"Sharpest bend of a river 2 or more blocks wide: radius {bendWidths:0.##} channel widths at x {bendX}, z {bendZ}; {sharpBends} planned points bend tighter than {SharpBendWidths} widths.");
            }

            if (planner.World.EndAtShore)
            {
                (int shores, int shortShores, int shortX, int shortZ, int shortY) = CountShoreGaps(area);
                summary.AppendLine(shores > 0
                    ? $"Rivers meeting a lake or the sea: {shores} places where a course enters or leaves the water, {shortShores} stop short of it (land between the river and the water){(shortShores > 0 ? $", first at /tp ={shortX} ={shortY} ={shortZ}" : string.Empty)}."
                    : "Rivers meeting a lake or the sea: none in this area.");
            }

            var stillSpots = new Spots();
            (int stillMeetsFlowing, int stillMeetsFlowingOutsideLakes) = StillMeetsFlowing(area, stillSpots);
            summary.AppendLine($"Still water touching flowing river water: {stillMeetsFlowing} edges, {stillMeetsFlowingOutsideLakes} of them away from where the plan crosses a lake or meets the sea (ponds left open to the river).{stillSpots}");

            int shoreSides = shoreSteps[0] + shoreSteps[1] + shoreSteps[2];
            if (shoreSides > 0)
            {
                summary.AppendLine($"Shore beside the water: {100.0 * shoreSteps[0] / shoreSides:0.#}% level with the water, {100.0 * shoreSteps[1] / shoreSides:0.#}% one block up, {100.0 * shoreSteps[2] / shoreSides:0.#}% two or more blocks up ({shoreSides} edges).");
            }

            RiverTile heightTile = planner.Tiles.GetForBlock(centreX, centreZ);
            summary.AppendLine(HeightSummary(heightTile));
            summary.AppendLine(GridHeightSummary(heightTile, planner.World.MinDrainageKm2, planner.World.HillStreams, planner.World.HollowHeads));
            DrawGrid(heightTile, planner.World.MinDrainageKm2, Path.Combine(folder, name + "_grid.png"));
            summary.AppendLine($"Planning grid of the tile: {Path.Combine(folder, name + "_grid.png")} (grey = land by height, white at 160 blocks up; dark blue = sea and lakes; cyan = grid cells draining at least {planner.World.MinDrainageKm2:0.##} km², where rivers start; red = planned river points).");
            if (targetTile != null && targetPoint >= 0)
            {
                int chain = ChainOf(targetTile, targetPoint);
                int first = targetTile.ChainStart[chain];
                int last = targetTile.ChainEnd(chain) - 1;
                summary.AppendLine($"Target river from its start to its end: {(last - first) * planner.World.SampleSpacing} blocks, water from {targetTile.WaterY[first] - seaLevel} to {targetTile.WaterY[last] - seaLevel} blocks above sea level. Profile: {Path.Combine(folder, name + "_profile.png")} (brown = bed, blue = water, tan = ground cut away for the channel, grey = tested area, 2 pixels per block).");
            }

            summary.AppendLine(TileSeams.Describe(planner.Tiles, planner.Tiles.TileXOf(centreX), planner.Tiles.TileXOf(centreZ), SeamMinWidth));
            RiverTile centreTile = planner.Tiles.GetForBlock(centreX, centreZ);
            summary.AppendLine(centreTile.StitchSummary != null
                ? $"Stitching of tile {centreTile.TileX},{centreTile.TileZ} to its neighbours: {centreTile.StitchSummary}."
                : $"Tile {centreTile.TileX},{centreTile.TileZ} keeps its own plan{(planner.World.StitchTiles ? "; its neighbours take its rivers along the shared edges" : " (tiles are not stitched in this world)")}.");
            summary.AppendLine($"Water above sea level outside any planned river or bank: {strayWater} columns, {strayNearRivers} of them within {LeakReach} blocks of a bank (vanilla ponds and springs at least {ChannelShape.BankReach} blocks from the channel).");
            summary.AppendLine($"Water above sea level on the banks beside a channel (spills, or ponds reaching the river): {bankWater} columns.{leakSpots}");
            long pondsFilled = api.ModLoader.GetModSystem<RiverPondFillSystem>()?.ColumnsFilled ?? 0;
            summary.AppendLine(planner.World.FillRaisedPonds
                ? $"Raised pond columns filled beside rivers since the server started: {pondsFilled}."
                : "Raised ponds beside rivers are not filled in this world.");
            RiverPondFillSystem ponds = api.ModLoader.GetModSystem<RiverPondFillSystem>();
            if (planner.World.WholePonds && ponds != null)
            {
                summary.AppendLine($"Whole-pond filling since the server started: {ponds.PondsSeen} ponds found in chunks with rivers, {ponds.PondsFilled} filled whole ({ponds.PondsTooFar} too far from a river), {ponds.LakesSeen} too big (lakes), {ponds.LakeShoreColumns} lake shore columns filled, {ponds.ChunksWithoutAccessor} chunks skipped without the world access.");
            }
            if (compared > 0)
            {
                summary.AppendLine($"Erosion away from rivers: {100.0 * erodedColumns / compared:0.#}% of sampled columns lowered, mean {(double)totalErosionCut / compared:0.#} blocks, deepest {maxErosionCut}.");
            }

            summary.AppendLine(compared > 0
                ? $"Terrain away from rivers vs prediction (after erosion) ({compared} columns): {100.0 * exact / compared:0.#}% exact, {100.0 * close / compared:0.#}% within 2 blocks, mean error {(double)totalError / compared:0.##}."
                : "Terrain away from rivers: nothing to compare.");
            summary.Append($"Map: {Path.Combine(folder, name + ".png")} (light blue = river water, red = planned channel without water, tan = banks, magenta = stray water, dark blue = sea or lake; white dots = planned centre line, yellow squares = ends of planned river lines).");
            File.WriteAllText(Path.Combine(folder, name + ".txt"), summary.ToString());
            File.WriteAllText(Path.Combine(folder, name + ".csv"), PlannedLines(area));
            return summary.ToString();
        }

        /// <summary>
        /// Counts a flowing river column, whether its flow points downstream (within 45 degrees of the plan) and whether
        /// it matches the plan's direction to the nearest 15 degree step.
        /// </summary>
        private static void CountFlow(sbyte direction, bool rapid, RiverColumn river, FlowCounts counts)
        {
            if (direction < 0)
            {
                return;
            }

            counts.Flowing++;
            counts.Rapid += rapid ? 1 : 0;
            int planned = RiverWater.StepIndex(river.FlowX, river.FlowZ);
            int difference = Math.Abs(direction - planned) % RiverWaterCodes.Directions;
            difference = Math.Min(difference, RiverWaterCodes.Directions - difference);
            counts.Downstream += difference * RiverWaterCodes.StepDegrees <= 45 ? 1 : 0;
            counts.Matching += difference == 0 ? 1 : 0;
        }

        /// <summary>
        /// Walks every planned river's centre line through the generated area and counts points with no water within
        /// one block (a sideways step from the line allows for rounding), and the runs of such points: each run is one
        /// place where land crosses the river.
        /// </summary>
        private static bool WetNear(GeneratedArea area, int localX, int localZ)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (area.WaterY[(localZ + dz) * area.Side + localX + dx] >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private (int Checked, int Dry, int Breaks, int LakeDry, Spots LakeDrySpots) CountBreaks(GeneratedArea area)
        {
            int lakeDry = 0;
            var lakeDrySpots = new Spots();
            int checkedPoints = 0;
            int dryPoints = 0;
            int breaks = 0;
            int seaLevel = planner.Settings.SeaLevel;
            foreach ((int tileX, int tileZ) in TilesTouching(area))
            {
                RiverTile tile = planner.Tiles.Get(tileX, tileZ);
                for (int chain = 0; chain < tile.ChainCount; chain++)
                {
                    bool inBreak = false;
                    for (int point = tile.ChainStart[chain]; point < tile.ChainEnd(chain); point++)
                    {
                        int localX = (int)Math.Floor(tile.X[point]) - area.OriginX;
                        int localZ = (int)Math.Floor(tile.Z[point]) - area.OriginZ;
                        bool inside = localX >= 1 && localZ >= 1 && localX < area.Side - 1 && localZ < area.Side - 1
                            && tile.Contains((int)Math.Floor(tile.X[point]), (int)Math.Floor(tile.Z[point]))
                            && area.Generated[localZ * area.Side + localX] && tile.WaterY[point] >= seaLevel - 1;
                        if (inside && tile.OnLakeCourse(point))
                        {
                            // Left uncut as lake or sea: count it when the real ground there is dry land.
                            if (!WetNear(area, localX, localZ))
                            {
                                lakeDry++;
                                lakeDrySpots.Add((int)Math.Floor(tile.X[point]), area.GroundY[localZ * area.Side + localX] + 3, (int)Math.Floor(tile.Z[point]));
                            }

                            inBreak = false;
                            continue;
                        }

                        if (!inside)
                        {
                            inBreak = false;
                            continue;
                        }

                        checkedPoints++;
                        bool wet = false;
                        for (int dz = -1; dz <= 1 && !wet; dz++)
                        {
                            for (int dx = -1; dx <= 1 && !wet; dx++)
                            {
                                wet = area.WaterY[(localZ + dz) * area.Side + localX + dx] >= 0;
                            }
                        }

                        if (!wet)
                        {
                            dryPoints++;
                            breaks += inBreak ? 0 : 1;
                        }

                        inBreak = !wet;
                    }
                }
            }

            return (checkedPoints, dryPoints, breaks, lakeDry, lakeDrySpots);
        }

        /// <summary>
        /// Where a course enters or leaves a lake or the sea, checks that water runs unbroken from the last planned
        /// point on land through the first <see cref="RiverTile.ShoreReachPoints"/> points in the water (real water or
        /// the river cut on to reach it). Returns how many such shores lie in the area, how many have a dry point there
        /// (the river stops short of the water), and the first dry point found.
        /// </summary>
        private (int Shores, int Short, int X, int Z, int Y) CountShoreGaps(GeneratedArea area)
        {
            int shores = 0;
            int stopShort = 0;
            int firstX = 0;
            int firstZ = 0;
            int firstY = 0;
            int seaLevel = planner.Settings.SeaLevel;
            foreach ((int tileX, int tileZ) in TilesTouching(area))
            {
                RiverTile tile = planner.Tiles.Get(tileX, tileZ);
                for (int chain = 0; chain < tile.ChainCount; chain++)
                {
                    int start = tile.ChainStart[chain];
                    int end = tile.ChainEnd(chain);
                    for (int p = start + 1; p < end; p++)
                    {
                        bool entry = tile.OnLakeCourse(p) && !tile.OnLakeCourse(p - 1);
                        bool exit = !tile.OnLakeCourse(p) && tile.OnLakeCourse(p - 1);
                        if (!entry && !exit)
                        {
                            continue;
                        }

                        // From the last land point into the water: forwards at an entry, backwards at an exit.
                        int step = entry ? 1 : -1;
                        int first = entry ? p - 1 : p;
                        bool counted = false;
                        bool dry = false;
                        int dryX = 0;
                        int dryZ = 0;
                        int dryY = 0;
                        for (int k = 0; k <= RiverTile.ShoreReachPoints && !dry; k++)
                        {
                            int q = first + k * step;
                            if (q < start || q >= end || (k > 0 && !tile.OnLakeCourse(q)))
                            {
                                break;
                            }

                            int blockX = (int)Math.Floor(tile.X[q]);
                            int blockZ = (int)Math.Floor(tile.Z[q]);
                            int localX = blockX - area.OriginX;
                            int localZ = blockZ - area.OriginZ;
                            if (localX < 1 || localZ < 1 || localX >= area.Side - 1 || localZ >= area.Side - 1 || !tile.Contains(blockX, blockZ)
                                || !area.Generated[localZ * area.Side + localX] || tile.WaterY[q] < seaLevel - 1)
                            {
                                counted = false;
                                break;
                            }

                            counted = true;
                            bool wet = false;
                            for (int dz = -1; dz <= 1 && !wet; dz++)
                            {
                                for (int dx = -1; dx <= 1 && !wet; dx++)
                                {
                                    wet = area.WaterY[(localZ + dz) * area.Side + localX + dx] >= 0;
                                }
                            }

                            if (!wet)
                            {
                                dry = true;
                                dryX = blockX;
                                dryZ = blockZ;
                                dryY = area.GroundY[localZ * area.Side + localX] + 2;
                            }
                        }

                        if (!counted)
                        {
                            continue;
                        }

                        shores++;
                        if (dry)
                        {
                            if (stopShort == 0)
                            {
                                (firstX, firstZ, firstY) = (dryX, dryZ, dryY);
                            }

                            stopShort++;
                        }
                    }
                }
            }

            return (shores, stopShort, firstX, firstZ, firstY);
        }

        /// <summary>Points either side used to measure a bend (24 blocks each way at the default spacing).</summary>
        private const int BendReach = 3;

        /// <summary>Bends tighter than this many channel widths count as sharp. Real bends are about 2 to 3 widths (Leopold and Wolman 1960).</summary>
        private const double SharpBendWidths = 1.5;

        /// <summary>
        /// The sharpest bend of the planned centre lines inside the area, as its radius in channel widths (from the
        /// circle through a point and the points 24 blocks either side), and how many points bend more tightly than
        /// <see cref="SharpBendWidths"/>.
        /// </summary>
        private (double Widths, int X, int Z, int Sharp) SharpestBend(GeneratedArea area)
        {
            double best = double.MaxValue;
            int bestX = 0;
            int bestZ = 0;
            int sharp = 0;
            foreach ((int tileX, int tileZ) in TilesTouching(area))
            {
                RiverTile tile = planner.Tiles.Get(tileX, tileZ);
                for (int chain = 0; chain < tile.ChainCount; chain++)
                {
                    int first = tile.ChainStart[chain] + BendReach;
                    int last = tile.ChainEnd(chain) - 1 - BendReach;
                    for (int point = first; point <= last; point++)
                    {
                        int x = (int)Math.Floor(tile.X[point]);
                        int z = (int)Math.Floor(tile.Z[point]);
                        int localX = x - area.OriginX;
                        int localZ = z - area.OriginZ;
                        if (localX < 0 || localZ < 0 || localX >= area.Side || localZ >= area.Side || !tile.Contains(x, z) || tile.HalfWidth[point] < 1)
                        {
                            continue;
                        }

                        double radius = Circumradius(tile.X[point - BendReach], tile.Z[point - BendReach], tile.X[point], tile.Z[point], tile.X[point + BendReach], tile.Z[point + BendReach]);
                        double widths = radius / (2 * tile.HalfWidth[point]);
                        sharp += widths < SharpBendWidths ? 1 : 0;
                        if (widths < best)
                        {
                            best = widths;
                            bestX = x;
                            bestZ = z;
                        }
                    }
                }
            }

            return (best, bestX, bestZ, sharp);
        }

        /// <summary>
        /// Draws the plan over the map: a white dot at every planned point and a yellow square at both ends of each
        /// river line, so the shape of the plan can be compared with the water that was built.
        /// </summary>
        private void DrawPlan(GeneratedArea area, byte[] rgb)
        {
            foreach ((int tileX, int tileZ) in TilesTouching(area))
            {
                RiverTile tile = planner.Tiles.Get(tileX, tileZ);
                for (int chain = 0; chain < tile.ChainCount; chain++)
                {
                    int first = tile.ChainStart[chain];
                    int last = tile.ChainEnd(chain) - 1;
                    for (int point = first; point <= last; point++)
                    {
                        int x = (int)Math.Floor(tile.X[point]);
                        int z = (int)Math.Floor(tile.Z[point]);
                        if (!tile.Contains(x, z))
                        {
                            continue;
                        }

                        bool end = point == first || point == last;
                        int reach = end ? 1 : 0;
                        for (int dz = -reach; dz <= reach; dz++)
                        {
                            for (int dx = -reach; dx <= reach; dx++)
                            {
                                int localX = x + dx - area.OriginX;
                                int localZ = z + dz - area.OriginZ;
                                if (localX < 0 || localZ < 0 || localX >= area.Side || localZ >= area.Side)
                                {
                                    continue;
                                }

                                int pixel = (localZ * area.Side + localX) * 3;
                                rgb[pixel] = 255;
                                rgb[pixel + 1] = 255;
                                rgb[pixel + 2] = end ? (byte)0 : (byte)255;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Every planned point of the rivers that reach the area, one line each, for checking the plan's shape:
        /// tile, chain, whether the chain is a delta branch, point, position, half width, water level, predicted
        /// ground and the sideways move onto lower ground.
        /// </summary>
        private string PlannedLines(GeneratedArea area)
        {
            var csv = new StringBuilder("tileX,tileZ,chain,distributary,point,x,z,halfWidth,waterY,groundY,shift\n");
            foreach ((int tileX, int tileZ) in TilesTouching(area))
            {
                RiverTile tile = planner.Tiles.Get(tileX, tileZ);
                for (int chain = 0; chain < tile.ChainCount; chain++)
                {
                    bool reaches = false;
                    for (int point = tile.ChainStart[chain]; point < tile.ChainEnd(chain) && !reaches; point++)
                    {
                        reaches = tile.X[point] >= area.OriginX && tile.Z[point] >= area.OriginZ && tile.X[point] < area.OriginX + area.Side && tile.Z[point] < area.OriginZ + area.Side;
                    }

                    if (!reaches)
                    {
                        continue;
                    }

                    for (int point = tile.ChainStart[chain]; point < tile.ChainEnd(chain); point++)
                    {
                        csv.Append(FormattableString.Invariant($"{tileX},{tileZ},{chain},{(tile.ChainIsDistributary[chain] ? 1 : 0)},{point - tile.ChainStart[chain]},{tile.X[point]:0.#},{tile.Z[point]:0.#},{tile.HalfWidth[point]:0.#},{tile.WaterY[point]},{tile.GroundY[point]},{tile.Shift[point]:0.#}\n"));
                    }
                }
            }

            return csv.ToString();
        }

        private static double Circumradius(double ax, double az, double bx, double bz, double cx, double cz)
        {
            double ab = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            double bc = Math.Sqrt((cx - bx) * (cx - bx) + (cz - bz) * (cz - bz));
            double ca = Math.Sqrt((ax - cx) * (ax - cx) + (az - cz) * (az - cz));
            double cross = Math.Abs((bx - ax) * (cz - az) - (bz - az) * (cx - ax));
            return cross < 1e-9 ? double.MaxValue : ab * bc * ca / (2 * cross);
        }

        private IEnumerable<(int TileX, int TileZ)> TilesTouching(GeneratedArea area)
        {
            int first = planner.Tiles.TileXOf(area.OriginX);
            int last = planner.Tiles.TileXOf(area.OriginX + area.Side - 1);
            int firstZ = planner.Tiles.TileXOf(area.OriginZ);
            int lastZ = planner.Tiles.TileXOf(area.OriginZ + area.Side - 1);
            for (int tileZ = firstZ; tileZ <= lastZ; tileZ++)
            {
                for (int tileX = first; tileX <= last; tileX++)
                {
                    yield return (tileX, tileZ);
                }
            }
        }

        private static readonly (int Dx, int Dz)[] NeighbourSides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        /// <summary>
        /// Counts the dry ground next to a river water column by how far it stands above the water's top block:
        /// 0 = level (walk straight out), 1 = one block up, 2 = two or more.
        /// </summary>
        private static void CountShore(GeneratedArea area, int localX, int localZ, int waterY, int[] steps)
        {
            int side = area.Side;
            foreach ((int dx, int dz) in NeighbourSides)
            {
                int nx = localX + dx;
                int nz = localZ + dz;
                if (nx < 0 || nz < 0 || nx >= side || nz >= side)
                {
                    continue;
                }

                int neighbour = nz * side + nx;
                if (!area.Generated[neighbour] || area.WaterY[neighbour] >= 0)
                {
                    continue;
                }

                int step = area.GroundY[neighbour] - waterY;
                steps[Math.Clamp(step, 0, 2)]++;
            }
        }

        private static bool NearRiver(RiverTile tile, int x, int z)
        {
            for (int dz = -LeakReach; dz <= LeakReach; dz += LeakReach / 2)
            {
                for (int dx = -LeakReach; dx <= LeakReach; dx += LeakReach / 2)
                {
                    if (tile.Query(x + dx, z + dz).Found)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Tallies of the river water's current over the checked channel columns.</summary>
        private sealed class FlowCounts
        {
            public int Flowing;
            public int Downstream;
            public int Matching;
            public int Rapid;
        }

        /// <summary>
        /// Counts edges between a column of flowing water and a column of still water beside it at about the same level,
        /// all of them and those whose still side is not part of a lake the plan crosses.
        /// </summary>
        private (int All, int OutsideLakes) StillMeetsFlowing(GeneratedArea area, Spots spots)
        {
            int side = area.Side;
            int all = 0;
            int outside = 0;
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    int column = z * side + x;
                    if (!area.Generated[column] || area.WaterY[column] < 0 || area.Flow[column] < 0)
                    {
                        continue;
                    }

                    for (int direction = 0; direction < 4; direction++)
                    {
                        int nx = x + (direction == 0 ? 1 : direction == 1 ? -1 : 0);
                        int nz = z + (direction == 2 ? 1 : direction == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= side || nz >= side)
                        {
                            continue;
                        }

                        int neighbour = nz * side + nx;
                        if (!area.Generated[neighbour] || area.WaterY[neighbour] < 0 || area.Flow[neighbour] != Still || area.Ice[neighbour] || Math.Abs(area.WaterY[neighbour] - area.WaterY[column]) > 1)
                        {
                            continue;
                        }

                        all++;
                        RiverTile tile = planner.Tiles.GetForBlock(area.OriginX + nx, area.OriginZ + nz);
                        RiverColumn river = tile.Query(area.OriginX + nx, area.OriginZ + nz);
                        if (!river.InLake && !area.Salt[neighbour])
                        {
                            // The sea where a river opens into it is not a pond left open to the river.
                            outside++;
                            spots.Add(area.OriginX + nx, area.WaterY[neighbour] + 3, area.OriginZ + nz, river.Found ? (river.InChannel ? "pond in the channel" : "pond beside the river") : "pond off the plan");
                        }
                    }
                }
            }

            return (all, outside);
        }

        /// <summary>
        /// Up to a few places to look at in game, at least <see cref="SpotSpacing"/> blocks apart, written as /tp commands
        /// with a height a little above the surface.
        /// </summary>
        private sealed class Spots
        {
            private const int MaxSpots = 5;
            private const int SpotSpacing = 48;
            private readonly List<(int X, int Y, int Z, string Note)> spots = new List<(int X, int Y, int Z, string Note)>();

            public void Add(int x, int y, int z, string note = null)
            {
                if (spots.Count >= MaxSpots)
                {
                    return;
                }

                foreach ((int X, int Y, int Z, string Note) spot in spots)
                {
                    if (Math.Abs(spot.X - x) < SpotSpacing && Math.Abs(spot.Z - z) < SpotSpacing)
                    {
                        return;
                    }
                }

                spots.Add((x, y, z, note));
            }

            public override string ToString()
            {
                if (spots.Count == 0)
                {
                    return string.Empty;
                }

                var spotList = new StringBuilder(" Look at:");
                foreach ((int X, int Y, int Z, string Note) spot in spots)
                {
                    spotList.Append($" /tp ={spot.X} ={spot.Y} ={spot.Z}{(spot.Note != null ? $" ({spot.Note})" : string.Empty)};");
                }

                return spotList.ToString().TrimEnd(';');
            }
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
                WaterY = new int[side * side];
                Bed = new byte[side * side];
                Ice = new bool[side * side];
                Flow = new sbyte[side * side];
                Rapid = new bool[side * side];
                GroundY = new int[side * side];
                SurfaceY = new int[side * side];
                GroundBlock = new int[side * side];
                Salt = new bool[side * side];
                AboveBlock = new int[side * side];
            }

            public int OriginX { get; }
            public int OriginZ { get; }
            public int Side { get; }
            public bool[] Generated { get; }
            /// <summary>Water shows at the rain height (not hidden under trees or plants).</summary>
            public bool[] Water { get; }

            /// <summary>Top solid block kind, see <see cref="BedKind"/>.</summary>
            public byte[] Bed { get; }

            /// <summary>The top of the water is ice.</summary>
            public bool[] Ice { get; }

            /// <summary>Flow direction of the water just under the surface (index into the compass directions), -1 still or none.</summary>
            public sbyte[] Flow { get; }

            /// <summary>The water just under the surface is rapid water.</summary>
            public bool[] Rapid { get; }

            /// <summary>Highest water block, or -1.</summary>
            public int[] WaterY { get; }
            public int[] GroundY { get; }
            public int[] SurfaceY { get; }

            /// <summary>The water just under the surface is salt water (the sea).</summary>
            public bool[] Salt { get; }

            /// <summary>Solid block id at the terrain height, kept for dry columns to name what fills a dry channel.</summary>
            public int[] GroundBlock { get; }

            /// <summary>Solid block id one above the terrain height, kept for dry columns.</summary>
            public int[] AboveBlock { get; }
        }
    }
}
