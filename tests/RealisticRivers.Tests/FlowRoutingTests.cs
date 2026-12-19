using System;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Priority-flood routing: every cell drains to an outlet, downhill on the filled surface.</summary>
    public class FlowRoutingTests
    {
        private const int Size = 24;

        /// <summary>A tilted plane with a few pits dug into it, so filling has work to do.</summary>
        private static float[] PittedSlope()
        {
            var heights = new float[Size * Size];
            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    heights[z * Size + x] = x * 2f + z * 0.5f + (float)(ValueNoise.Hash(5, x, z) * 3);
                }
            }

            heights[10 * Size + 10] = -5;
            heights[15 * Size + 6] = -8;
            heights[6 * Size + 18] = -2;
            return heights;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EveryCellDrainsDownhillToAnOutlet(bool withFlatPreference)
        {
            float[] heights = PittedSlope();
            var outlet = new bool[Size * Size];
            float[] preference = withFlatPreference ? new float[Size * Size] : null;
            FlowRouting.Route(Size, Size, heights, outlet, true, preference, out float[] filled, out int[] receivers, out int[] order);

            for (int cell = 0; cell < Size * Size; cell++)
            {
                Assert.True(filled[cell] >= heights[cell], $"cell {cell} was lowered by filling");
                int steps = 0;
                int at = cell;
                while (receivers[at] != FlowRouting.NoReceiver)
                {
                    int next = receivers[at];
                    // Without a preference filled ground gets a tiny rise away from the spill point; with one, flats
                    // stay level and the preference orders them instead.
                    bool downhill = withFlatPreference ? filled[next] <= filled[at] : filled[next] < filled[at];
                    Assert.True(downhill, $"cell {at} drains uphill into {next}");
                    at = next;
                    Assert.True(++steps <= Size * Size, "drainage loops");
                }

                int ax = at % Size;
                int az = at / Size;
                Assert.True(ax == 0 || az == 0 || ax == Size - 1 || az == Size - 1, $"cell {cell} ends inside the grid at {at}");
            }
        }

        [Fact]
        public void ReceiverComesBeforeItsDonorsInOrder()
        {
            var outlet = new bool[Size * Size];
            FlowRouting.Route(Size, Size, PittedSlope(), outlet, true, null, out _, out int[] receivers, out int[] order);
            var position = new int[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                position[order[i]] = i;
            }

            Assert.Equal(Size * Size, order.Length);
            for (int cell = 0; cell < Size * Size; cell++)
            {
                if (receivers[cell] != FlowRouting.NoReceiver)
                {
                    Assert.True(position[receivers[cell]] < position[cell]);
                }
            }
        }

        [Fact]
        public void AccumulatedAreaAtOutletsAddsUpToTheWholeGrid()
        {
            var outlet = new bool[Size * Size];
            FlowRouting.Route(Size, Size, PittedSlope(), outlet, true, null, out _, out int[] receivers, out int[] order);
            var own = new double[Size * Size];
            Array.Fill(own, 1.0);
            double[] area = FlowRouting.Accumulate(receivers, order, own);
            double atOutlets = 0;
            for (int cell = 0; cell < Size * Size; cell++)
            {
                Assert.True(area[cell] >= 1);
                if (receivers[cell] == FlowRouting.NoReceiver)
                {
                    atOutlets += area[cell];
                }
            }

            Assert.Equal(Size * Size, atOutlets, 6);
        }

        [Fact]
        public void MarkedOutletsDrainNowhereAndCollectThePit()
        {
            float[] heights = PittedSlope();
            var outlet = new bool[Size * Size];
            int sea = 10 * Size + 10;
            outlet[sea] = true;
            FlowRouting.Route(Size, Size, heights, outlet, false, null, out float[] filled, out int[] receivers, out _);
            for (int cell = 0; cell < Size * Size; cell++)
            {
                int at = cell;
                while (receivers[at] != FlowRouting.NoReceiver)
                {
                    at = receivers[at];
                }

                Assert.Equal(sea, at);
            }

            Assert.Equal(heights[sea], filled[sea]);
        }

        [Fact]
        public void ReusingBuffersGivesTheSameResult()
        {
            float[] heights = PittedSlope();
            var outlet = new bool[Size * Size];
            var preference = new float[Size * Size];
            FlowRouting.Route(Size, Size, heights, outlet, true, preference, out float[] filled, out int[] receivers, out int[] order);

            var buffers = new FlowRouting.RoutingBuffers();
            var filled2 = new float[Size * Size];
            var receivers2 = new int[Size * Size];
            var order2 = new int[Size * Size];
            for (int run = 0; run < 3; run++)
            {
                FlowRouting.Route(Size, Size, heights, outlet, true, preference, filled2, receivers2, order2, buffers);
                Assert.Equal(filled, filled2);
                Assert.Equal(receivers, receivers2);
                Assert.Equal(order, order2);
            }
        }
    }
}
