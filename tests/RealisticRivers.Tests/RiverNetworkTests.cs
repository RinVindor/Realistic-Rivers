using System;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Splitting routed drainage into river chains.</summary>
    public class RiverNetworkTests
    {
        [Fact]
        public void ChainsComeAfterTheChainTheyFlowInto()
        {
            const int size = 32;
            var heights = new float[size * size];
            var outlet = new bool[size * size];
            for (int z = 0; z < size; z++)
            {
                for (int x = 0; x < size; x++)
                {
                    // A valley running down to the sea along z = 0, with hillsides on both sides.
                    heights[z * size + x] = z * 1.5f + Math.Abs(x - size / 2) * 2f + (float)ValueNoise.Hash(3, x, z);
                    outlet[z * size + x] = z == 0;
                }
            }

            FlowRouting.Route(size, size, heights, outlet, false, null, out _, out int[] receivers, out int[] order);
            var own = new double[size * size];
            Array.Fill(own, 1.0);
            double[] area = FlowRouting.Accumulate(receivers, order, own);
            var chains = RiverNetwork.ExtractChains(receivers, outlet, area, 8);

            Assert.NotEmpty(chains);
            var seen = new bool[size * size];
            for (int i = 0; i < chains.Count; i++)
            {
                RiverChain chain = chains[i];
                Assert.True(chain.Parent < i, $"chain {i} comes before its parent {chain.Parent}");
                for (int k = 0; k < chain.Cells.Count - 1; k++)
                {
                    int cell = chain.Cells[k];
                    Assert.Equal(receivers[cell], chain.Cells[k + 1]);
                    Assert.False(seen[cell], $"cell {cell} is in two chains");
                    seen[cell] = true;
                }

                int end = chain.Cells[^1];
                if (chain.Parent < 0)
                {
                    Assert.True(outlet[end] || receivers[end] == FlowRouting.NoReceiver);
                }
                else
                {
                    Assert.Contains(end, chains[chain.Parent].Cells);
                }
            }
        }
    }
}
