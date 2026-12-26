using System;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;
using Xunit.Abstractions;

namespace RealisticRivers.Tests
{
    /// <summary>Land beside a lake stands no lower than its water, so shores follow the ground, not the land grid's lines.</summary>
    public class LevelShoreTests
    {
        private readonly ITestOutputHelper output;

        public LevelShoreTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        [Fact]
        public void WaterDoesNotEndAboveLowerLand()
        {
            // The land around two lakes whose flat shores were flooded in some grid squares and dry in others.
            (int crossings, int low) = new MeasuredLand(217953208, 4).LakeShores(33, 32);
            output.WriteLine($"{low} of {crossings} shore crossings have dry ground lower than the water beside it");
            Assert.True(crossings > 1000);
            Assert.True(low * 100 < crossings, $"{low} of {crossings}");
        }

        [Fact]
        public void FlatsJoinedToALakeAreFilledToItsLevel()
        {
            // A lake at 10 with a flat half a block under it to the right, a separate shallow hollow, and dry land at 12.
            const int n = 12;
            var heights = new float[n * n];
            var filled = new float[n * n];
            for (int i = 0; i < heights.Length; i++)
            {
                int x = i % n;
                int z = i / n;
                bool lake = x >= 1 && x <= 3 && z >= 1 && z <= 5;
                bool flat = x >= 4 && x <= 7 && z >= 1 && z <= 5;
                bool hollow = x >= 9 && x <= 10 && z >= 8 && z <= 9;
                heights[i] = lake ? 6 : flat ? 9.5f : hollow ? 11.5f : 12;
                filled[i] = lake || flat ? 10 : 12;
            }

            Assert.Equal(20, Lakes.FillFlats(n, heights, filled, LandscapeWorld.LakeDepth));
            Assert.Equal(6, heights[3 * n + 2]);
            Assert.Equal(10, heights[3 * n + 4]);
            Assert.Equal(10, heights[3 * n + 7]);
            Assert.Equal(11.5f, heights[8 * n + 9]);
            Assert.Equal(0, Lakes.FillFlats(n, heights, filled, LandscapeWorld.LakeDepth));
        }

        [Fact]
        public void RiversDoNotCutBelowTheLakeTheyFlowInto()
        {
            // A gently falling valley over thick fill, with a lake at 8 across it and the sea beyond.
            const int n = 48;
            var heights = new float[n * n];
            var fill = new float[n * n];
            var outlet = new bool[n * n];
            Array.Fill(fill, 12f);
            for (int i = 0; i < heights.Length; i++)
            {
                int x = i % n;
                outlet[i] = x == 0;
                bool lake = x >= 12 && x <= 18 && Math.Abs(i / n - n / 2) <= 3;
                heights[i] = outlet[i] ? LandscapeWorld.SeaFloor : lake ? 2 : 8 + (x < 12 ? (x - 11) * 0.5f : (x - 11) * 0.05f) + Math.Abs(i / n - n / 2) * 0.3f;
            }

            FlowRouting.Route(n, n, heights, outlet, false, null, out float[] filled, out _, out _);
            float level = filled[n / 2 * n + 15];
            double Lowest(bool levelShores)
            {
                double lowest = double.MaxValue;
                for (int seed = 1; seed <= 6; seed++)
                {
                    ValleyNetwork valleys = ValleyNetwork.Build(n, 64, heights, filled, LandscapeWorld.SeaFloor, (x, z) => heights[(int)z * n + (int)x], 0, 0, seed, fill, levelShores: levelShores);
                    for (int x = 21; x < 40; x++)
                    {
                        for (int z = n / 2 - 2; z <= n / 2 + 2; z++)
                        {
                            lowest = Math.Min(lowest, valleys.Shape(x, z, heights[z * n + x]).Ground);
                        }
                    }
                }

                return lowest;
            }

            Assert.True(Lowest(false) < level - 0.5, $"{Lowest(false)} before, lake at {level}");
            Assert.True(Lowest(true) >= level - 0.001, $"{Lowest(true)} now, lake at {level}");
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirShores()
        {
            var old = new WorldRiverSettings { Version = 69 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.LevelShores);
            Assert.True(old.CoastalRims);
            Assert.DoesNotContain("k", old.LandOptions(true, true, 1).Signature());
            Assert.True(new WorldRiverSettings().LevelShores);
        }
    }
}
