using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;

namespace RealisticRivers.Tests
{
    /// <summary>
    /// A new world's own land as the game would get it, at one mean temperature, with the figures
    /// <see cref="LandQualityTests"/> judges it by. Put together like <c>SimulatedLand</c>, which needs the game; volcanoes,
    /// the waves' shores, karst, dunes, wetlands and the glaciers' deposits, which only change the ground locally, are left out.
    /// </summary>
    internal sealed class MeasuredLand
    {
        private const int WorldHeight = 384;
        private const int SeaLevel = 165;

        /// <summary>Blocks under the greatest height in which land has no shape left.</summary>
        private const int TopBlocks = 3;
        private const double Landcover = 0.6;

        /// <summary>Ocean blocks per unit of ocean value in a world this high, as the game scales it.</summary>
        private const double OceanBlocksPerUnit = WorldHeight / 256 * 0.33333;

        /// <summary>Depth of the ocean map from which the simulation treats a place as sea (<c>SimulatedLand.SeaDepthBlocks</c>).</summary>
        private const double SeaDepthBlocks = 6;

        private const int Tile = LandscapeWorld.TileCore * LandscapeWorld.TileCell;

        /// <summary>Blocks between the points the figures are taken from.</summary>
        private const int Step = 32;

        /// <summary>Side of the squares local relief is measured in, in points (1 km).</summary>
        private const int ReliefPoints = 32;

        private readonly int seed;
        private readonly Continents continents;
        private readonly Rainfall rainfall;
        private readonly LandscapeWorld world;
        private readonly Gullies gullies;
        private readonly Grids grids = new Grids();

        public MeasuredLand(int seed, double temperature, bool levelShores = true)
        {
            this.seed = seed;
            var plates = new Plates(seed, 1, true);
            continents = new Continents(plates, seed, Landcover, 1, null, true, true);
            rainfall = new Rainfall(plates, continents, seed, Landcover, 1, true);
            var bedrock = new Bedrock(plates, continents, seed, true);
            var glaciers = new Glaciers((x, z) => temperature, WorldHeight / 256.0, true, true, true);
            var aridity = new Aridity((x, z) => (rainfall.RainAt(x, z), temperature), bedrock, seed);
            LandOptions options = new WorldRiverSettings { LevelShores = levelShores }.LandOptions(true, true, 1);
            world = new LandscapeWorld(seed, 1, Sea, options, continents, bedrock, glaciers, aridity, new Scarps(seed, plates, continents, bedrock, true))
            {
                Store = grids,
            };
            gullies = new Gullies(seed, WorldHeight - Relief.GentleHeadroom - SeaLevel, (x, z) => world.Shaped(x, z).Ground, Fit, true);
        }

        /// <summary>Points on land, share of them carved below sea level, and the spread of heights and slopes.</summary>
        public sealed class LandFigures
        {
            public int LandPoints;
            public double BelowSea;
            public double MedianHeight;

            /// <summary>Median, over 1 km squares wholly on land, of the height between the lowest and highest point.</summary>
            public double LocalRelief;

            /// <summary>Share of land steeper than 15 degrees over 32 blocks.</summary>
            public double Steep;

            /// <summary>Share of land within <see cref="TopBlocks"/> of the greatest height land can have.</summary>
            public double AtTheTop;

            public override string ToString()
            {
                return $"land points {LandPoints}, below sea level {BelowSea:P1}, median height {MedianHeight:0}, relief within 1 km {LocalRelief:0} blocks, steeper than 15 degrees {Steep:P1}, flat under the top {AtTheTop:P1}";
            }
        }

        /// <summary>Length and depth of the rivers planned in one tile.</summary>
        public sealed class RiverFigures
        {
            public double KmPerSquareKm;

            /// <summary>Share of river length, of rivers from 6 blocks wide, that is 2 or more blocks deep.</summary>
            public double WideAreDeep;

            /// <summary>Largest drop of the water between neighbouring points, in blocks, away from falls laid out as gorges.</summary>
            public int LargestDrop;

            /// <summary>Largest part of such a drop that no cliff or slope of the land explains, from two points above it to two below, leaving out side streams where they fall into a gorge, by design.</summary>
            public int LargestBareDrop;

            public int WidePoints;

            public override string ToString()
            {
                return $"{KmPerSquareKm:0.00} km of river per km2, rivers from 6 wide 2 or more deep on {WideAreDeep:P0} of their length ({WidePoints} points), largest drop between points {LargestDrop}, of which {LargestBareDrop} at most not over a cliff";
            }
        }

        /// <summary>Measures the land of several tiles together.</summary>
        public LandFigures Measure(params (int X, int Z)[] tiles)
        {
            var heights = new List<double>();
            var reliefs = new List<double>();
            int land = 0;
            int below = 0;
            int steep = 0;
            int atTheTop = 0;
            foreach ((int tileX, int tileZ) in tiles)
            {
                double originX = (double)tileX * Tile;
                double originZ = (double)tileZ * Tile;
                world.Prepare(originX, originZ, originX + Tile, originZ + Tile, Environment.ProcessorCount);
                int points = Tile / Step + 1;
                var ground = new double[points * points];
                Parallel.For(0, points, z =>
                {
                    for (int x = 0; x < points; x++)
                    {
                        ground[z * points + x] = HeightAt(originX + x * Step, originZ + z * Step);
                    }
                });

                for (int z = 0; z < points - 1; z++)
                {
                    for (int x = 0; x < points - 1; x++)
                    {
                        double here = ground[z * points + x];
                        if (double.IsNaN(here))
                        {
                            continue;
                        }

                        land++;
                        heights.Add(here);
                        below += here < -1 ? 1 : 0;
                        atTheTop += here > WorldHeight - Relief.GentleHeadroom - SeaLevel - TopBlocks ? 1 : 0;
                        double slope = Math.Sqrt(Square(ground[z * points + x + 1] - here) + Square(ground[(z + 1) * points + x] - here)) / Step;
                        steep += slope > Math.Tan(Math.PI / 12) ? 1 : 0;
                    }
                }

                for (int z = 0; z + ReliefPoints < points; z += ReliefPoints)
                {
                    for (int x = 0; x + ReliefPoints < points; x += ReliefPoints)
                    {
                        double lowest = double.MaxValue;
                        double highest = double.MinValue;
                        bool whole = true;
                        for (int i = 0; i < ReliefPoints * ReliefPoints && whole; i++)
                        {
                            double here = ground[(z + i / ReliefPoints) * points + x + i % ReliefPoints];
                            whole = !double.IsNaN(here);
                            lowest = Math.Min(lowest, here);
                            highest = Math.Max(highest, here);
                        }

                        if (whole)
                        {
                            reliefs.Add(highest - lowest);
                        }
                    }
                }
            }

            return new LandFigures
            {
                LandPoints = land,
                BelowSea = (double)below / land,
                MedianHeight = Quantile(heights, 0.5),
                LocalRelief = Quantile(reliefs, 0.5),
                Steep = (double)steep / land,
                AtTheTop = (double)atTheTop / land,
            };
        }

        /// <summary>
        /// How far apart, in blocks of world height, a tile and its eastern neighbour build the same ground along the
        /// line where they meet, before the two are blended: the median and the 99th percentile.
        /// </summary>
        public (double Median, double Worst) JoinGap(int tileX, int tileZ)
        {
            world.Prepare((double)tileX * Tile, (double)tileZ * Tile, (tileX + 2.0) * Tile, (tileZ + 1.0) * Tile, Environment.ProcessorCount);
            float[] west = grids.Heights($"t{tileX}_{tileZ}");
            float[] east = grids.Heights($"t{tileX + 1}_{tileZ}");
            int size = LandscapeWorld.TileCore + 2 * LandscapeWorld.TileHalo;
            var gaps = new List<double>();
            for (int z = LandscapeWorld.TileHalo; z < LandscapeWorld.TileHalo + LandscapeWorld.TileCore; z++)
            {
                double a = west[z * size + LandscapeWorld.TileHalo + LandscapeWorld.TileCore];
                double b = east[z * size + LandscapeWorld.TileHalo];
                if (a > 0 || b > 0)
                {
                    gaps.Add(Math.Abs(Fit(Math.Max(a, 0)) - Fit(Math.Max(b, 0))));
                }
            }

            return (Quantile(gaps, 0.5), Quantile(gaps, 0.99));
        }

        /// <summary>
        /// The shores of a tile's lakes above sea level, looked at where lines 8 blocks apart cross them: how many
        /// crossings there are, and at how many the dry ground lies lower than the water right beside it. Shores where the
        /// ocean map begins are left out: what holds lakes back there needs the sea's own share (see <see cref="CoastalRims"/>).
        /// </summary>
        public (int Crossings, int Low) LakeShores(int tileX, int tileZ)
        {
            const int Spacing = 8;
            int originX = tileX * Tile;
            int originZ = tileZ * Tile;
            world.Prepare(originX, originZ, originX + Tile, originZ + Tile, Environment.ProcessorCount);
            int crossings = 0;
            int low = 0;
            Parallel.For(0, Tile / Spacing, row =>
            {
                int z = originZ + row * Spacing;
                for (int x = originX; x + Spacing < originX + Tile; x += Spacing)
                {
                    int left = x;
                    int right = x + Spacing;
                    (int Ground, int LakeTop, double Ocean, bool Fjord) west = Column(left, z);
                    (int Ground, int LakeTop, double Ocean, bool Fjord) east = Column(right, z);
                    bool wetWest = west.LakeTop > west.Ground;
                    if (wetWest == east.LakeTop > east.Ground)
                    {
                        continue;
                    }

                    // Halve the gap down to the two neighbouring columns the shore runs between.
                    while (right - left > 1)
                    {
                        int middle = (left + right) / 2;
                        (int Ground, int LakeTop, double Ocean, bool Fjord) column = Column(middle, z);
                        if (column.LakeTop > column.Ground == wetWest)
                        {
                            (left, west) = (middle, column);
                        }
                        else
                        {
                            (right, east) = (middle, column);
                        }
                    }

                    if (west.Ocean > 0 || east.Ocean > 0 || west.Fjord || east.Fjord)
                    {
                        continue;
                    }

                    Interlocked.Increment(ref crossings);
                    if (wetWest ? east.Ground < west.LakeTop : west.Ground < east.LakeTop)
                    {
                        Interlocked.Increment(ref low);
                    }
                }
            });

            return (crossings, low);
        }

        /// <summary>The same where two wide windows meet, through the simulated heights before they are stretched.</summary>
        public (double Median, double Worst) RegionGap(int windowX, int windowZ)
        {
            double span = (double)LandscapeWorld.WideCore * LandscapeWorld.WideCell;
            Parallel.For(0, 2, east => world.WideAt((windowX + east + 0.5) * span, (windowZ + 0.5) * span));
            float[] west = grids.Heights($"w{windowX}_{windowZ}");
            float[] next = grids.Heights($"w{windowX + 1}_{windowZ}");
            int size = LandscapeWorld.WideCore + 2 * LandscapeWorld.WideHalo;
            var gaps = new List<double>();
            for (int z = LandscapeWorld.WideHalo; z < LandscapeWorld.WideHalo + LandscapeWorld.WideCore; z++)
            {
                double a = west[z * size + LandscapeWorld.WideHalo + LandscapeWorld.WideCore];
                double b = next[z * size + LandscapeWorld.WideHalo];
                if (a > 0 && b > 0)
                {
                    gaps.Add(Math.Abs(a - b));
                }
            }

            return (Quantile(gaps, 0.5), Quantile(gaps, 0.9));
        }

        /// <summary>Plans a tile's rivers, without joining them to its neighbours' (which would build the land of nine tiles), and measures them.</summary>
        public RiverFigures Rivers(int tileX, int tileZ)
        {
            var settings = new WorldRiverSettings { OwnTerrain = true, ErosionStrength = 0, StitchTiles = false };
            RiverTile tile = new TileCache(new Ground(this), settings, seed, Environment.ProcessorCount, 12, CancellationToken.None).Get(tileX, tileZ);
            double blocks = 0;
            int wide = 0;
            int deep = 0;
            int largestDrop = 0;
            int largestBareDrop = 0;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                for (int p = tile.ChainStart[chain]; p < tile.ChainEnd(chain); p++)
                {
                    if (tile.InWater(p) || tile.InRaisedLake(p))
                    {
                        continue;
                    }

                    if (p + 1 < tile.ChainEnd(chain))
                    {
                        blocks += Math.Sqrt(Square(tile.X[p + 1] - tile.X[p]) + Square(tile.Z[p + 1] - tile.Z[p]));
                        if (!tile.Gorge[p + 1] && !tile.InWater(p + 1))
                        {
                            int drop = tile.WaterY[p] - tile.WaterY[p + 1];
                            largestDrop = Math.Max(largestDrop, drop);
                            int above = Math.Max(tile.ChainStart[chain], p - 2);
                            int below = Math.Min(tile.ChainEnd(chain) - 1, p + 3);

                            // The lowest ground just below the fall: a stream may wind back beside the bank it fell over.
                            int foot = tile.GroundY[p + 1];
                            for (int q = p + 2; q <= below; q++)
                            {
                                foot = Math.Min(foot, tile.GroundY[q]);
                            }

                            int bare = drop - Math.Max(0, tile.GroundY[above] - foot);
                            if (bare > largestBareDrop && !FallsIntoGorge(tile, chain, p + 1))
                            {
                                largestBareDrop = bare;
                            }
                        }
                    }

                    if (tile.HalfWidth[p] >= 3)
                    {
                        wide++;
                        deep += tile.Depth[p] >= 2 ? 1 : 0;
                    }
                }
            }

            return new RiverFigures
            {
                KmPerSquareKm = blocks / 1000 / (Square(Tile) / 1e6),
                WideAreDeep = wide == 0 ? 1 : (double)deep / wide,
                WidePoints = wide,
                LargestDrop = largestDrop,
                LargestBareDrop = largestBareDrop,
            };
        }

        /// <summary>Whether a river's point lies in the gorge of another river, where it takes that river's level (see <c>RiverGorges.HangTributaries</c>).</summary>
        private static bool FallsIntoGorge(RiverTile tile, int chain, int point)
        {
            for (int other = 0; other < tile.ChainCount; other++)
            {
                for (int p = tile.ChainStart[other]; other != chain && p < tile.ChainEnd(other); p++)
                {
                    // The planner's own reach, 2 blocks past the channel's edge.
                    if (tile.Gorge[p] && Square(tile.X[p] - tile.X[point]) + Square(tile.Z[p] - tile.Z[point]) <= Square(tile.HalfWidth[p] + 2))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Ground and lake surface of a column in world blocks (equal where there is no lake), how deep the ocean map is there, and whether it is a fjord.</summary>
        private (int Ground, int LakeTop, double Ocean, bool Fjord) Column(int x, int z)
        {
            (double ground, double lake, _, double fjordShare) = world.ShapedWithFjords(x, z);
            bool fjord = ground < -LandscapeWorld.FjordDepth && fjordShare > 0.25;
            double ocean = continents.OceanValueAt(x, z) * OceanBlocksPerUnit;
            int height = (int)Math.Clamp(Math.Round(SeaLevel + Fit(fjord ? ground : Math.Max(ground, 0)) - ocean), 0.4 * SeaLevel, WorldHeight - Relief.GentleHeadroom);
            int lakeTop = !fjord && lake > Math.Max(ground, 0) ? Math.Max(height, (int)Math.Floor(SeaLevel + Fit(lake))) : height;
            return (height, lakeTop, ocean, fjord);
        }

        /// <summary>Height above sea level in blocks, or not a number in the open sea.</summary>
        private double HeightAt(double x, double z)
        {
            if (continents.SeaValueAt(x, z) * OceanBlocksPerUnit > 1)
            {
                return double.NaN;
            }

            (double ground, _, _, double fjord, _, double aboveWater) = world.ShapedWithShores(x, z);
            double fitted = Fit(ground < -LandscapeWorld.FjordDepth && fjord > 0.25 ? ground : Math.Max(ground, 0));
            return fitted - gullies.CutAt(x, z, ground, fitted, aboveWater);
        }

        private bool[] Sea(double originX, double originZ, int step, int size)
        {
            var sea = new bool[size * size];
            Parallel.For(0, size, z =>
            {
                for (int x = 0; x < size; x++)
                {
                    double cellX = Math.Floor((originX + (double)x * step) / 32) * 32;
                    double cellZ = Math.Floor((originZ + (double)z * step) / 32) * 32;
                    sea[z * size + x] = continents.SeaValueAt(cellX, cellZ) * OceanBlocksPerUnit > SeaDepthBlocks;
                }
            });
            return sea;
        }

        private static double Fit(double height)
        {
            return Relief.Fit(height, true, WorldHeight, SeaLevel, true, true);
        }

        private static double Square(double value)
        {
            return value * value;
        }

        private static double Quantile(List<double> values, double share)
        {
            return values.Count == 0 ? double.NaN : values.OrderBy(v => v).ElementAt((int)(share * (values.Count - 1)));
        }

        /// <summary>Keeps every grid the land builds, so two neighbours can be compared before they are blended.</summary>
        private sealed class Grids : LandscapeWorld.IGridStore
        {
            private readonly ConcurrentDictionary<string, float[]> heights = new ConcurrentDictionary<string, float[]>();

            public float[] Heights(string key)
            {
                return heights[key];
            }

            public float[][] Load(string key, int length)
            {
                return null;
            }

            public void Save(string key, float[][] arrays)
            {
                heights[key] = arrays[0];
            }
        }

        /// <summary>The land as the river planner reads it.</summary>
        private sealed class Ground : IGround, IUpstreamGround, IDrainedGround
        {
            private readonly MeasuredLand land;
            private readonly SharedDrainage drainage;

            public Ground(MeasuredLand land)
            {
                this.land = land;
                drainage = new SharedDrainage(land.world.RegionAt, land.world.WideAt, (x, z) => PlanningGrid.RainWeight(land.rainfall.RainAt(x, z)), RiverTilePlanner.MinOceanKm2);
            }

            public int SeaLevel => MeasuredLand.SeaLevel;

            public int MapSizeX => 1024000;

            public int MapSizeZ => 1024000;

            public bool Erodible => false;

            public GroundColumn At(int x, int z)
            {
                (int height, int lakeTop, double ocean, bool fjord) = land.Column(x, z);
                return GroundColumn.OnOwnLand(height, lakeTop, (float)ocean, fjord, false, (int)land.rainfall.RainAt(x, z), SeaLevel, true);
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
                land.world.Prepare(minX, minZ, maxX, maxZ, Environment.ProcessorCount);
            }

            public bool StaysWet(int groundY, int rain)
            {
                return groundY < SeaLevel - 1;
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
                throw new NotSupportedException();
            }

            public SharedDrainage.Crossings FindCrossings(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel, bool courses)
            {
                return drainage.Find(originX, originZ, endX, endZ, threads, cancel, courses);
            }

            public double GroundY(double simulatedHeight)
            {
                return SeaLevel + Fit(simulatedHeight);
            }

            public List<UpstreamInflow.Entry> FindInflow(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel)
            {
                return UpstreamInflow.Find(land.world.WideAt, LandscapeWorld.WideCell, originX, originZ, endX, endZ, threads, cancel, (x, z) => PlanningGrid.RainWeight(land.rainfall.RainAt(x, z)));
            }
        }
    }
}
