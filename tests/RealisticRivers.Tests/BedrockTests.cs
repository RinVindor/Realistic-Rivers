using System;
using System.Linq;
using System.Threading.Tasks;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Rock hardness from the plates on own land, and the land older worlds keep without it.</summary>
    public class BedrockTests
    {
        private static (Plates Plates, Continents Continents, Bedrock Bedrock) Make(int seed, double landcover)
        {
            var plates = new Plates(seed, 1);
            var continents = new Continents(plates, seed, landcover, 1, null);
            return (plates, continents, new Bedrock(plates, continents, seed));
        }

        [Theory]
        [InlineData(1, 0.7)]
        [InlineData(77, 0.975)]
        [InlineData(4242, 0.5)]
        public void LandWearsAboutAsFastAsBeforeOnAverage(int seed, double landcover)
        {
            // The noise this replaces averaged 1; a different mean would raise or lower all the land.
            (_, Continents continents, Bedrock bedrock) = Make(seed, landcover);
            double sum = 0;
            int count = 0;
            for (int z = 0; z < 160; z++)
            {
                for (int x = 0; x < 160; x++)
                {
                    double bx = 300000 + x * 1500.0;
                    double bz = -200000 + z * 1500.0;
                    if (continents.OceanValueAt(bx, bz) == 0)
                    {
                        float k = bedrock.ErodibilityAt(bx, bz, true);
                        Assert.InRange(k, Bedrock.Hardest, Bedrock.Softest);
                        sum += k;
                        count++;
                    }
                }
            }

            Assert.True(count > 1000);
            Assert.InRange(sum / count, 0.9, 1.12);
        }

        [Fact]
        public void RangeCoresAreHarderThanRifts()
        {
            (Plates plates, _, Bedrock bedrock) = Make(4242, 0.7);
            double hardCore = 0;
            int cores = 0;
            double softRift = 0;
            int rifts = 0;
            for (int z = 0; z < 300; z++)
            {
                for (int x = 0; x < 300; x++)
                {
                    double bx = x * 997.0;
                    double bz = z * 1013.0;
                    Bedrock.Setting s = bedrock.SettingAt(bx, bz);
                    if (s.Core > 0.8)
                    {
                        hardCore += Math.Log(bedrock.ErodibilityAt(bx, bz, false));
                        cores++;
                    }
                    else if (s.Rift > 0.6)
                    {
                        softRift += Math.Log(bedrock.ErodibilityAt(bx, bz, false));
                        rifts++;
                    }
                }
            }

            Assert.True(cores > 50 && rifts > 20, $"{cores} cores, {rifts} rifts");
            Assert.True(hardCore / cores < -0.15, $"core log erodibility {hardCore / cores}");
            Assert.True(softRift / rifts > 0.3, $"rift log erodibility {softRift / rifts}");
        }

        [Fact]
        public void FoldBandsAlternateOnlyOnFineGrids()
        {
            // Across a folded belt the rock alternates hard and soft every half band period; grids too coarse to see the
            // bands get their average instead.
            (_, _, Bedrock bedrock) = Make(4242, 0.7);
            int folded = 0;
            for (int z = 0; z < 200 && folded < 30; z++)
            {
                for (int x = 0; x < 200 && folded < 30; x++)
                {
                    double bx = x * 1531.0;
                    double bz = z * 1499.0;
                    Bedrock.Setting s = bedrock.SettingAt(bx, bz);
                    if (s.Flank < 0.6 || Math.Abs(s.Bands) < 0.8)
                    {
                        continue;
                    }

                    folded++;
                    float fine = bedrock.ErodibilityAt(bx, bz, true);
                    float coarse = bedrock.ErodibilityAt(bx, bz, false);
                    Assert.True(s.Bands > 0 ? fine > coarse * 1.4 : fine < coarse / 1.4, $"bands {s.Bands}, fine {fine}, coarse {coarse}");
                }
            }

            Assert.True(folded >= 10, $"{folded} folded points");
        }

        [Fact]
        public void BedrockIsTheSameOnEveryThread()
        {
            (_, _, Bedrock bedrock) = Make(31, 0.7);
            var points = Enumerable.Range(0, 400).Select(i => (X: i * 3571.0 % 200000 - 100000, Z: i * 7919.0 % 200000 - 100000)).ToArray();
            float[] expected = points.Select(p => bedrock.ErodibilityAt(p.X, p.Z, true)).ToArray();
            var actual = new float[points.Length];
            Parallel.For(0, points.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => actual[k] = bedrock.ErodibilityAt(points[k].X, points[k].Z, true));
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void LandWithoutBedrockIsUnchanged()
        {
            // Values from 0.9.21's land, before rock hardness came from the plates: older own-land worlds must keep it.
            static bool[] NoSea(double originX, double originZ, int step, int size) => new bool[size * size];
            var world = new LandscapeWorld(99, 1, NoSea, new LandOptions { Pace = 3, OceanCoasts = true, ValleyFloors = true });
            Assert.Equal(Golden0, world.Shaped(1000, -2000).Ground);
            Assert.Equal(Golden1, world.Shaped(5210.5, 3077.25).Ground);
        }

        private const double Golden0 = 21.666967288518148;
        private const double Golden1 = 11.456930190527144;
    }
}
