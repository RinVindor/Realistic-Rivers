using System;
using System.Linq;
using System.Threading.Tasks;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The landscape simulation behind own terrain, and the valleys shaped into it.</summary>
    public class LandscapeTests
    {
        private const int Size = 48;
        private const double Cell = 64;

        private static LandscapeSimulation SimulatedSquare(int seed)
        {
            var sim = new LandscapeSimulation(Size, Size, Cell);
            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int i = z * Size + x;
                    sim.Uplift[i] = 0.3f + 0.4f * ValueNoise.Sample(seed, x * Cell, z * Cell, 1500);
                    sim.IsSea[i] = x == 0;
                    sim.Heights[i] = sim.IsSea[i] ? LandscapeWorld.SeaFloor : 5 + x * 0.5f;
                }
            }

            sim.Run(120, LandscapeWorld.Incision, LandscapeWorld.TileDiffusion, 0.05, LandscapeWorld.SeaFloor);
            return sim;
        }

        private static double Bilinear(float[] heights, double x, double z)
        {
            int x0 = Math.Clamp((int)Math.Floor(x), 0, Size - 2);
            int z0 = Math.Clamp((int)Math.Floor(z), 0, Size - 2);
            double fx = Math.Clamp(x - x0, 0, 1);
            double fz = Math.Clamp(z - z0, 0, 1);
            double top = heights[z0 * Size + x0] + (heights[z0 * Size + x0 + 1] - heights[z0 * Size + x0]) * fx;
            double bottom = heights[(z0 + 1) * Size + x0] + (heights[(z0 + 1) * Size + x0 + 1] - heights[(z0 + 1) * Size + x0]) * fx;
            return top + (bottom - top) * fz;
        }

        [Fact]
        public void SimulationIsRepeatableAndGrowsLand()
        {
            LandscapeSimulation first = SimulatedSquare(11);
            LandscapeSimulation second = SimulatedSquare(11);
            Assert.Equal(first.Heights, second.Heights);
            Assert.All(first.Heights, height => Assert.False(float.IsNaN(height) || float.IsInfinity(height)));
            Assert.True(first.Heights.Max() > 20, "uplift should raise hills above the starting ramp");
        }

        [Fact]
        public void ValleysOnlyLowerTheGround()
        {
            LandscapeSimulation sim = SimulatedSquare(23);
            float[] heights = sim.Heights;
            ValleyNetwork valleys = ValleyNetwork.Build(Size, Cell, heights, sim.Filled, LandscapeWorld.SeaFloor, (x, z) => Bilinear(heights, x, z), 0, 0, 23);
            Assert.True(valleys.SegmentCount > 0, "the simulated land should have streams to trace");

            int lowered = 0;
            for (double z = 0.25; z < Size - 1; z += 0.5)
            {
                for (double x = 0.25; x < Size - 1; x += 0.5)
                {
                    double surface = Bilinear(heights, x, z);
                    (double ground, double relief) = valleys.Shape(x, z, surface);
                    Assert.True(ground <= surface + 1e-9, $"ground raised at ({x}, {z})");
                    Assert.True(relief >= 0, $"negative relief at ({x}, {z})");
                    if (ground < surface - 0.5)
                    {
                        lowered++;
                    }
                }
            }

            Assert.True(lowered > 0, "no ground was shaped into a valley");
        }

        [Fact]
        public void HeightAboveTheWaterBelowHasNoSteps()
        {
            LandscapeSimulation sim = SimulatedSquare(23);
            float[] heights = sim.Heights;
            ValleyNetwork valleys = ValleyNetwork.Build(Size, Cell, heights, sim.Filled, LandscapeWorld.SeaFloor, (x, z) => Bilinear(heights, x, z), 0, 0, 23);
            const double Step = 0.001;
            double steepest = heights.Zip(heights.Skip(1), (one, next) => (double)Math.Abs(next - one)).Max();
            double highest = 0;
            double jump = 0;
            for (double z = 1.25; z < Size - 2; z += 1)
            {
                double before = 0;
                for (double x = 1; x < Size - 2; x += Step)
                {
                    double above = valleys.Shape(x, z, Bilinear(heights, x, z)).Ground - valleys.WaterBelow(x, z);
                    jump = x > 1 ? Math.Max(jump, Math.Abs(above - before)) : jump;
                    highest = Math.Max(highest, above);
                    before = above;
                }
            }

            Assert.True(highest > 5, $"at most {highest:0.0} above the water");
            Assert.True(jump < Math.Max(1, steepest) * Step * 20, $"a step of {jump:0.000}");
        }

        [Fact]
        public void FloorsWidenWithSizeAndNarrowOnSteepReaches()
        {
            Assert.True(ValleyNetwork.FloorHalfWidth(100, ValleyNetwork.GentleSlope) > ValleyNetwork.FloorHalfWidth(1, ValleyNetwork.GentleSlope));
            Assert.True(ValleyNetwork.FloorHalfWidth(100, ValleyNetwork.SteepSlope) < ValleyNetwork.FloorHalfWidth(100, ValleyNetwork.GentleSlope));
            Assert.True(ValleyNetwork.FloorHalfWidth(1e7, 0) <= ValleyNetwork.MaxFloorHalfWidth);
        }

        [Fact]
        public void WorldLandIsTheSameWhateverOrderAndThreadItIsReadOn()
        {
            static bool[] NoSea(double originX, double originZ, int step, int size) => new bool[size * size];

            var points = Enumerable.Range(0, 40).Select(i => (X: 1000.0 + i * 397 % 9000, Z: -2000.0 + i * 613 % 9000)).ToArray();
            var inOrder = new LandscapeWorld(99, 1, NoSea, new LandOptions { Pace = 3, OceanCoasts = true, ValleyFloors = true });
            var expected = points.Select(p => inOrder.Shaped(p.X, p.Z)).ToArray();

            var shuffled = new LandscapeWorld(99, 1, NoSea, new LandOptions { Pace = 3, OceanCoasts = true, ValleyFloors = true });
            var actual = new (double Ground, double Lake, double Relief)[points.Length];
            Parallel.For(0, points.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            {
                int i = points.Length - 1 - k;
                actual[i] = shuffled.Shaped(points[i].X, points[i].Z);
            });

            Assert.Equal(expected, actual);
        }
    }
}
