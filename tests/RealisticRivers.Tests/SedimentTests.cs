using System;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Sediment laid down by rivers (fans, filled floors) and the terraces cut into it.</summary>
    public class SedimentTests
    {
        private const int Size = 64;
        private const double Cell = LandscapeWorld.WideCell;

        /// <summary>A range in the west (fast uplift) beside a plain that barely rises, with the sea along the east edge.</summary>
        private static LandscapeSimulation RangeAndPlain(Func<int, float> uplift)
        {
            var sim = new LandscapeSimulation(Size, Size, Cell);
            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int i = z * Size + x;
                    sim.IsSea[i] = x == Size - 1;
                    sim.Uplift[i] = uplift(x);
                    sim.Heights[i] = sim.IsSea[i] ? LandscapeWorld.SeaFloor : 2 + 10 * ValueNoise.Sample(5, x * Cell, z * Cell, 1500);
                }
            }

            sim.Run(300, LandscapeWorld.Incision, LandscapeWorld.WideDiffusion, 0.05, LandscapeWorld.SeaFloor);
            return sim;
        }

        private static float[] Deposit(LandscapeSimulation sim, out float[] before)
        {
            before = (float[])sim.Heights.Clone();
            return Sediment.Deposit(Size, Size, Cell, sim.Heights, sim.Uplift, sim.IsSea, sim.Pinned, LandscapeWorld.Incision);
        }

        [Fact]
        public void StreamsLeavingARangeFillThePlainBeyondItsFront()
        {
            LandscapeSimulation sim = RangeAndPlain(x => x < 24 ? 0.65f : 0.02f);
            float[] depth = Deposit(sim, out float[] before);
            double range = 0;
            double nearFront = 0;
            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int i = z * Size + x;
                    Assert.True(sim.Heights[i] >= before[i], "sediment only raises the ground");
                    Assert.Equal(before[i] + depth[i], sim.Heights[i], 3);
                    if (sim.IsSea[i])
                    {
                        Assert.Equal(0, depth[i]);
                    }

                    if (x < 20)
                    {
                        range = Math.Max(range, depth[i]);
                    }
                    else if (x >= 25 && x < 33)
                    {
                        nearFront += depth[i];
                    }
                }
            }

            Assert.True(range < 0.5, $"streams inside the range carry all their load (deepest fill there {range:0.00})");
            Assert.True(nearFront / (8 * Size) > 0.3, $"the plain just beyond the front should be filled (mean {nearFront / (8 * Size):0.00})");
            // The filled plain slopes down from the range front to the sea, as a fan or alluvial plain does.
            double FilledAt(int x) => Enumerable.Range(0, Size).Average(z => sim.Heights[z * Size + x]);
            Assert.True(FilledAt(28) > FilledAt(54) + 2, "the fill should fall away from the range front");
            Assert.All(depth, d => Assert.True(d <= Sediment.MaxDepth + 1e-3));
        }

        [Fact]
        public void LandRisingEverywhereAlikeLaysNoSediment()
        {
            LandscapeSimulation sim = RangeAndPlain(x => 0.4f);
            float[] depth = Deposit(sim, out _);
            Assert.True(depth.Max() < 0.5, $"deepest fill {depth.Max():0.00}");
        }

        [Fact]
        public void FillsAreThinnerHighUpWhereTheStretchRaisesThemMore()
        {
            Assert.Equal(Sediment.MaxDepth, Sediment.DeepestAt(0), 3);
            Assert.True(Sediment.DeepestAt(60) < Sediment.DeepestAt(10));
            double stretched = Relief.Stretch(60 + Sediment.DeepestAt(60)) - Relief.Stretch(60);
            Assert.InRange(stretched, 0, 1.6 * Sediment.MaxDepth);
        }

        [Fact]
        public void NeededGradientFallsDownstreamAndRisesWithTheLoad()
        {
            double small = Sediment.NeededGradient(0.5, 1, LandscapeWorld.Incision);
            double large = Sediment.NeededGradient(0.5, 100, LandscapeWorld.Incision);
            Assert.True(large < small);
            Assert.True(Sediment.NeededGradient(1, 10, LandscapeWorld.Incision) > Sediment.NeededGradient(0.5, 10, LandscapeWorld.Incision));
        }

        [Fact]
        public void TerraceStairHasFlatTreadsAndNeverFalls()
        {
            double step = ValleyNetwork.TerraceStep;
            Assert.Equal(0, ValleyNetwork.Stair(0));
            Assert.Equal(0, ValleyNetwork.Stair(0.5 * step));
            Assert.Equal(step, ValleyNetwork.Stair(step), 9);
            Assert.Equal(step, ValleyNetwork.Stair(1.5 * step), 9);
            double previous = 0;
            for (double rise = 0; rise < 4 * step; rise += 0.01)
            {
                double s = ValleyNetwork.Stair(rise);
                Assert.True(s >= previous - 1e-9);
                previous = s;
            }
        }

        [Fact]
        public void RiversCutTerracesIntoTheirFillAndNeverRaiseTheGround()
        {
            var sim = new LandscapeSimulation(48, 48, 64);
            for (int z = 0; z < 48; z++)
            {
                for (int x = 0; x < 48; x++)
                {
                    int i = z * 48 + x;
                    sim.Uplift[i] = 0.3f + 0.4f * ValueNoise.Sample(23, x * 64.0, z * 64.0, 1500);
                    sim.IsSea[i] = x == 0;
                    sim.Heights[i] = sim.IsSea[i] ? LandscapeWorld.SeaFloor : 5 + x * 0.5f;
                }
            }

            sim.Run(120, LandscapeWorld.Incision, LandscapeWorld.TileDiffusion, 0.05, LandscapeWorld.SeaFloor);
            float[] heights = sim.Heights;
            double Surface(double x, double z)
            {
                int x0 = Math.Clamp((int)Math.Floor(x), 0, 46);
                int z0 = Math.Clamp((int)Math.Floor(z), 0, 46);
                double fx = Math.Clamp(x - x0, 0, 1);
                double fz = Math.Clamp(z - z0, 0, 1);
                double top = heights[z0 * 48 + x0] * (1 - fx) + heights[z0 * 48 + x0 + 1] * fx;
                double bottom = heights[(z0 + 1) * 48 + x0] * (1 - fx) + heights[(z0 + 1) * 48 + x0 + 1] * fx;
                return top * (1 - fz) + bottom * fz;
            }

            var fill = Enumerable.Repeat(6f, 48 * 48).ToArray();
            ValleyNetwork plain = ValleyNetwork.Build(48, 64, heights, sim.Filled, LandscapeWorld.SeaFloor, Surface, 0, 0, 23);
            ValleyNetwork terraced = ValleyNetwork.Build(48, 64, heights, sim.Filled, LandscapeWorld.SeaFloor, Surface, 0, 0, 23, fill);
            int deeper = 0;
            for (double z = 0.25; z < 47; z += 0.5)
            {
                for (double x = 0.25; x < 47; x += 0.5)
                {
                    double surface = Surface(x, z);
                    (double ground, double relief) = terraced.Shape(x, z, surface);
                    Assert.True(ground <= surface + 1e-9, $"ground raised at ({x}, {z})");
                    Assert.True(relief >= 0);
                    if (ground < plain.Shape(x, z, surface).Ground - 0.5)
                    {
                        deeper++;
                    }
                }
            }

            Assert.True(deeper > 0, "somewhere a river should have cut down into its fill");
        }
    }
}
