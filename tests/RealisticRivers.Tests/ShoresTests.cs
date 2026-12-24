using System;
using System.Linq;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Coasts shaped by the waves (<see cref="Shores"/>) on hand-made ground.</summary>
    public class ShoresTests
    {
        private const double W = Shores.Water;

        /// <summary>A straight coast along x = 0 (land to the west), its ground given by distance inland, facing open ocean to the east.</summary>
        private static Shores StraightCoast(Func<double, double> groundByInland, Shores.StreamQuery streams = null, int seed = 11, bool shallowSea = false)
        {
            float[] Grid(double originX, double originZ, int step, int size)
            {
                var result = new float[size * size];
                for (int z = 0; z < size; z++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        result[z * size + x] = (float)groundByInland(-(originX + x * step));
                    }
                }

                return result;
            }

            // The ocean map: land west of the coast, deep open sea from 2 km east of it.
            // (Or a wide sea that stays shallow, as on worlds with little sea.)
            int Ocean(double x, double z) => x < 0 ? 0 : shallowSea ? 25 : (int)Math.Min(255, 20 + x / 20);
            return new Shores(seed, Grid, Ocean, streams);
        }

        /// <summary>Low land rising gently from the water, a gently deepening sea floor.</summary>
        private static double LowCoast(double inland)
        {
            return inland >= 0 ? W + 0.5 + inland * 0.04 : W - 3 + inland * 0.01;
        }

        /// <summary>A steep hillside rising from the water, a steep sea floor.</summary>
        private static double HighCoast(double inland)
        {
            return inland >= 0 ? W + 0.5 + inland * 0.5 : W - 6 + inland * 0.05;
        }

        [Fact]
        public void StrandFollowsTheCoast()
        {
            Shores low = StraightCoast(LowCoast);
            Shores.Strand beach = low.StrandAt(-10, 500);
            Shores.Strand behind = low.StrandAt(-60, 500);
            Assert.True(beach.Found && behind.Found);
            Assert.InRange(behind.Inland - beach.Inland, 40, 60);
            Assert.True(beach.Beach > 0.5 && beach.Cliff < 0.5);
            Shores.Strand cliff = StraightCoast(HighCoast).StrandAt(-40, 500);
            Assert.True(cliff.Cliff > 0.5);
            Assert.False(low.StrandAt(-6000, 500).Found);
        }

        [Fact]
        public void LowOpenCoastGetsASandyBeachAboveTheWater()
        {
            Shores shores = StraightCoast(LowCoast);
            int sandy = 0;
            int dry = 0;
            for (int z = 0; z < 2000; z += 16)
            {
                for (int inland = 0; inland <= 20; inland += 4)
                {
                    Shores.Column column = shores.At(-inland, z, LowCoast(inland));
                    sandy += column.Material == Shores.Material.Sand ? 1 : 0;
                    dry += column.Ground >= W ? 1 : 0;
                }
            }

            Assert.True(sandy > 0.8 * 126 * 6, $"only {sandy} sandy columns");
            Assert.True(dry > 0.6 * 126 * 6, $"only {dry} dry columns");

            // The berm stands a block or more above the water's top.
            Assert.True(shores.At(-30, 500, LowCoast(30)).Ground >= W + 1);
        }

        [Fact]
        public void AWideShallowSeaStillBringsWavesAndBeaches()
        {
            Shores shores = StraightCoast(LowCoast, shallowSea: true);
            Assert.True(shores.ExposureAt(0, 500) > 0.9);
            Assert.Equal(Shores.Material.Sand, shores.At(-15, 500, LowCoast(15)).Material);
        }

        [Fact]
        public void HighOpenCoastIsCutIntoACliffWithAPlatformAtItsFoot()
        {
            Shores shores = StraightCoast(HighCoast);
            int cliffs = 0;
            for (int z = 0; z < 2000; z += 32)
            {
                // Walk inland: the ground stays at or under the water over the platform, then climbs steeply.
                double steepest = 0;
                double previous = shores.At(0, z, HighCoast(0)).Ground;
                Assert.True(previous < W + 0.5, $"old water line still dry at z {z}: {previous}");
                for (int inland = 1; inland <= 120; inland++)
                {
                    double here = shores.At(-inland, z, HighCoast(inland)).Ground;
                    Assert.True(here <= HighCoast(inland) + 1e-6, "a cliff only takes ground away");
                    steepest = Math.Max(steepest, here - previous);
                    previous = here;
                }

                cliffs += steepest >= 2.5 ? 1 : 0;
            }

            Assert.True(cliffs >= 60, $"only {cliffs} of 63 cross-sections have a cliff face");
        }

        [Fact]
        public void GroundFarFromTheCoastIsLeftAlone()
        {
            Shores shores = StraightCoast(LowCoast);
            foreach (double inland in new[] { 1200.0, 3000.0, -1500.0, -4000.0 })
            {
                double ground = LowCoast(inland);
                Shores.Column column = shores.At(-inland, 700, ground);
                Assert.Equal(ground, column.Ground, 6);
                Assert.Equal(Shores.Material.None, column.Material);
            }
        }

        [Fact]
        public void PatchesAgreeWhicheverIsBuiltFirstAndJoinSmoothly()
        {
            // Two worlds read the same columns in opposite orders across a patch edge (at z = 1024).
            Shores first = StraightCoast(LowCoast);
            Shores second = StraightCoast(LowCoast);
            var columns = Enumerable.Range(0, 40).Select(k => (X: -(k % 8) * 5.0, Z: 1000.0 + k * 1.5)).ToArray();
            double[] a = columns.Select(c => first.At(c.X, c.Z, LowCoast(-c.X)).Ground).ToArray();
            double[] b = columns.Reverse().Select(c => second.At(c.X, c.Z, LowCoast(-c.X)).Ground).Reverse().ToArray();
            Assert.Equal(a, b);

            for (int inland = -60; inland <= 60; inland += 6)
            {
                double before = first.At(-inland, 1023.5, LowCoast(inland)).Ground;
                double after = first.At(-inland, 1024.5, LowCoast(inland)).Ground;
                Assert.True(Math.Abs(before - after) < 0.6, $"step of {after - before:0.00} across the patch edge {inland} blocks inland");
            }
        }

        [Fact]
        public void BigRiversEndInSaltEstuariesThatWidenTowardTheSea()
        {
            // A river along z = 500 reaching the coast, with a large drainage area.
            Shores shores = StraightCoast(HighCoast, (x, z) => (Math.Abs(z - 500), 400));
            Shores.Column mouth = shores.At(-60, 500, HighCoast(60));
            Assert.True(mouth.Ground < W - 1, $"estuary mouth at {mouth.Ground}");
            Assert.True(mouth.Sea);
            Assert.Equal(Shores.Feature.Estuary, mouth.Feature);

            double WidthAt(double inland)
            {
                int width = 0;
                for (int dz = -250; dz <= 250; dz += 2)
                {
                    width += shores.At(-inland, 500 + dz, HighCoast(inland)).Ground < W ? 2 : 0;
                }

                return width;
            }

            Assert.True(WidthAt(80) > WidthAt(350), $"estuary {WidthAt(80)} wide near the sea, {WidthAt(350)} far up");

            // Small streams get none.
            Shores small = StraightCoast(HighCoast, (x, z) => (Math.Abs(z - 500), 2));
            Assert.Equal(HighCoast(150), small.At(-150, 500, HighCoast(150)).Ground, 6);
        }

        [Fact]
        public void ShallowSeasBeforeLowCoastsGetBarriersWithLagoonsBehindThem()
        {
            // A very low coast with a wide shallow sea before it, along 24 km: some stretch must have a barrier.
            static double Flat(double inland) => inland >= 0 ? W + 0.5 + inland * 0.01 : W - Math.Min(12, 0.5 - inland * 0.006);
            Shores shores = StraightCoast(Flat);
            int barriers = 0;
            int lagoons = 0;
            for (int z = 0; z < 24000; z += 64)
            {
                for (int off = 0; off <= 600; off += 8)
                {
                    Shores.Feature feature = shores.At(off, z, Flat(-off)).Feature;
                    barriers += feature == Shores.Feature.Barrier ? 1 : 0;
                    lagoons += feature == Shores.Feature.Lagoon ? 1 : 0;
                }
            }

            Assert.True(barriers > 20, $"{barriers} barrier columns");
            Assert.True(lagoons > 20, $"{lagoons} lagoon columns");
        }

        [Fact]
        public void SignedDistanceIsZeroOnTheLineAndGrowsAwayFromIt()
        {
            const int n = 64;
            var field = new float[n * n];
            for (int i = 0; i < n * n; i++)
            {
                field[i] = (float)Math.Clamp((i % n - 31.5 + 0.3) / 3, -1, 1);
            }

            float[] d = Shores.SignedDistance(field, n);
            Assert.True(d[10 * n + 40] > 0 && d[10 * n + 20] < 0);
            Assert.InRange(d[10 * n + 40] - d[10 * n + 39], Shores.Cell - 0.5, Shores.Cell + 0.5);
            Assert.InRange(d[10 * n + 31], -Shores.Cell, 0.01);
        }
    }
}
