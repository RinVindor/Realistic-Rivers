using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Limestone country: where sinkholes and towers stand, which streams vanish, and how rivers are planned through it.</summary>
    public class KarstTests
    {
        private const double LandHeight = 30;
        private const int Middle = 512000;

        /// <summary>Level land 30 blocks above the sea, without streams.</summary>
        private sealed class LevelLand : Karst.IKarstGround
        {
            public (double Height, bool Wet) Look(double x, double z)
            {
                return (LandHeight, false);
            }

            public (double StreamDistance, double StreamAreaKm2, bool Taken, double Ice) Survey(double x, double z, double reach)
            {
                return (1e6, 0, false, 0);
            }

            public List<Karst.Swallow> SwallowsIn(int tileX, int tileZ, Karst karst)
            {
                return new List<Karst.Swallow>();
            }
        }

        private static Karst Make(double temperature)
        {
            const int Seed = 4242;
            var plates = new Plates(Seed, 1);
            var continents = new Continents(plates, Seed, 0.6, 1, null);
            return new Karst(Seed, new Bedrock(plates, continents, Seed), null, (_, _) => temperature, 1, new LevelLand());
        }

        /// <summary>A place in the middle of limestone country.</summary>
        private static (int X, int Z) Limestone(Karst karst)
        {
            for (int z = Middle - 40000; z <= Middle + 40000; z += 1000)
            {
                for (int x = Middle - 40000; x <= Middle + 40000; x += 1000)
                {
                    if (karst.LimestoneAt(x, z) > 0.95 && karst.LimestoneAt(x + 1500, z) > 0.95 && karst.LimestoneAt(x, z + 1500) > 0.95)
                    {
                        return (x, z);
                    }
                }
            }

            throw new InvalidOperationException("no limestone country in 80 km");
        }

        private static List<Karst.Column> Columns(Karst karst, (int X, int Z) from, int step)
        {
            var columns = new List<Karst.Column>();
            for (int z = 0; z < 1500; z += step)
            {
                for (int x = 0; x < 1500; x += step)
                {
                    columns.Add(karst.At(from.X + x, from.Z + z, true));
                }
            }

            return columns;
        }

        [Fact]
        public void WorldsLockedEarlierHaveNoKarst()
        {
            var old = new WorldRiverSettings { Version = 57 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.KarstLandforms);
            var fresh = new WorldRiverSettings();
            WorldRiverSettings.Migrate(fresh);
            Assert.True(fresh.KarstLandforms);
        }

        [Fact]
        public void TowersStandOnlyInWarmCountry()
        {
            Karst cool = Make(10);
            Karst warm = Make(24);
            (int X, int Z) place = Limestone(cool);
            Assert.DoesNotContain(Columns(cool, place, 8), c => c.Kind == Karst.Kind.Tower);
            Assert.Null(cool.Nearest(Karst.Kind.Tower, place.X, place.Z, 4000));
            (double X, double Z, double Radius, double Size)? tower = warm.Nearest(Karst.Kind.Tower, place.X, place.Z, 12000);
            Assert.NotNull(tower);
            Karst.Column middle = warm.At(tower.Value.X, tower.Value.Z, true);
            Assert.Equal(Karst.Kind.Tower, middle.Kind);
            Assert.True(middle.Raise > 5, $"a tower only {middle.Raise:0.0} blocks high");
        }

        [Fact]
        public void SinkholesAreShallowBowlsWithPondsBelowTheirRims()
        {
            Karst karst = Make(10);
            List<Karst.Column> columns = Columns(karst, Limestone(karst), 4);
            Assert.Contains(columns, c => c.Kind == Karst.Kind.Sinkhole);
            Assert.Contains(columns, c => c.Kind == Karst.Kind.None);
            Assert.All(columns, c =>
            {
                Assert.InRange(c.Raise, -40, 0);
                Assert.True(c.Pond == Karst.NoPond || c.Pond <= LandHeight - 3, $"a pond at {c.Pond} in land at {LandHeight}");
            });
        }

        [Fact]
        public void PlanningLeavesScatteredFormsOut()
        {
            Karst karst = Make(10);
            (double X, double Z, double Radius, double Size)? hole = karst.Nearest(Karst.Kind.Sinkhole, Limestone(karst).X, Limestone(karst).Z, 4000);
            Assert.NotNull(hole);
            Assert.True(karst.At(hole.Value.X, hole.Value.Z, true).Raise < -3);
            Assert.Equal(0, karst.At(hole.Value.X, hole.Value.Z, false).Raise);
        }

        [Fact]
        public void TheOrderAskedDoesNotMatter()
        {
            Karst karst = Make(20);
            (int X, int Z) place = Limestone(karst);
            List<Karst.Column> forward = Columns(karst, place, 16);
            Karst other = Make(20);
            for (int k = 1400; k >= 0; k -= 100)
            {
                other.At(place.X + k, place.Z + 1400 - k, true);
            }

            Assert.Equal(forward, Columns(other, place, 16));
        }

        [Fact]
        public void ASwallowHoleIsDeepestInItsMiddleAndLongerUpstream()
        {
            var hole = new Karst.Swallow { X = 100, Z = 200, DownX = 1, DownZ = 0, Radius = 50, Depth = 10 };
            Assert.Equal(10, hole.DepthAt(100, 200), 6);
            Assert.Equal(0, hole.DepthAt(151, 200));
            Assert.Equal(0, hole.DepthAt(100, 251));
            Assert.True(hole.DepthAt(100 - 70, 200) > 0);
            Assert.Equal(0, hole.DepthAt(100 - 50 * Karst.UpstreamStretch - 1, 200));
        }

        private const int N = 128;

        /// <summary>The streams that vanish in the valley.</summary>
        private static List<SinkingStreams.Course> Streams(double limestone, int seed)
        {
            float[] heights = Valley();
            return SinkingStreams.Find(N, 64, heights, null, heights.Select(h => h <= 0).ToArray(), 8, N - 8, _ => limestone, _ => true, seed);
        }

        /// <summary>A valley between two ridges, inside the grid, falling to the sea at its right end.</summary>
        private static float[] Valley()
        {
            var heights = new float[N * N];
            for (int z = 0; z < N; z++)
            {
                for (int x = 0; x < N; x++)
                {
                    int side = Math.Abs(z - 64);
                    double head = Math.Max(0, 30 - x) * 4;
                    double height = 4 + 1.2 * (110 - x) + Math.Min(side, 44 - side) * 1.5 - head + ValueNoise.Hash(7, x, z) * 0.2;
                    heights[z * N + x] = (float)height;
                }
            }

            return heights;
        }

        [Fact]
        public void StreamsVanishOnlyOnLimestone()
        {
            List<SinkingStreams.Course> found = Enumerable.Range(0, 12).SelectMany(seed => Streams(1, seed)).ToList();
            Assert.NotEmpty(found);
            float[] heights = Valley();
            Assert.All(found, course =>
            {
                Assert.InRange(course.AreaKm2, SinkingStreams.MinAreaKm2, SinkingStreams.MaxAreaKm2);
                Assert.True(heights[course.Spring] < heights[course.Hole], "the spring lies above its swallow hole");
            });
            Assert.All(Enumerable.Range(0, 12), seed => Assert.Empty(Streams(0, seed)));
        }

        /// <summary>The coast valley with its river vanishing halfway and coming back 640 blocks on.</summary>
        private sealed class SinkingValley : IGround, ISinkingGround
        {
            internal const int HoleX = 1600;
            internal const int SpringX = 2240;
            private readonly TilePlanningTests.CoastValley valley = new TilePlanningTests.CoastValley();

            public int SeaLevel => valley.SeaLevel;

            public int MapSizeX => valley.MapSizeX;

            public int MapSizeZ => valley.MapSizeZ;

            public bool Erodible => false;

            public GroundColumn At(int x, int z)
            {
                return valley.At(x, z);
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
            }

            public bool StaysWet(int groundY, int rain)
            {
                return valley.StaysWet(groundY, rain);
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
                layers.Fill(1f);
            }

            public List<SunkenStream> SunkenStreams(int minX, int minZ, int maxX, int maxZ)
            {
                return new List<SunkenStream> { new SunkenStream(HoleX, TilePlanningTests.ValleyZ, SpringX, TilePlanningTests.ValleyZ, 2) };
            }

            public bool Leaks(int x, int z)
            {
                return false;
            }
        }

        [Fact]
        public void ARiverEndsInItsSwallowHoleAndStartsAgainAtItsSpring()
        {
            RiverTile tile = TilePlanningTests.Plan(new SinkingValley());
            (SunkenStream stream, int hole, int spring) = Assert.Single(tile.Grid.Swallowed);

            double Nearest(double x, double z, Func<int, IEnumerable<int>> points)
            {
                return Enumerable.Range(0, tile.ChainCount).SelectMany(points).Min(p => Math.Sqrt(Math.Pow(tile.X[p] - x, 2) + Math.Pow(tile.Z[p] - z, 2)));
            }

            IEnumerable<int> All(int chain) => Enumerable.Range(tile.ChainStart[chain], tile.ChainEnd(chain) - tile.ChainStart[chain]);
            Assert.True(Nearest(stream.X, stream.Z, chain => new[] { tile.ChainEnd(chain) - 1 }) < 32, "no river ends in the swallow hole");
            Assert.True(tile.Grid.EndsUnderground(stream.X, stream.Z));
            Assert.True(Nearest(tile.Grid.AnchorX[spring], tile.Grid.AnchorZ[spring], All) < 96, "no river at the spring");

            // The valley between them is dry, and the water is not lost.
            Assert.True(Nearest((stream.X + stream.SpringX) / 2, stream.Z, All) > 96, "a river runs down the dry valley");
            Assert.True(tile.Grid.DrainageKm2[spring] >= tile.Grid.DrainageKm2[hole], "the spring carries less water than fell into the hole");
        }
    }
}
