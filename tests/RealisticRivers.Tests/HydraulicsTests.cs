using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>River size from drainage area, and the water level profile along a river.</summary>
    public class HydraulicsTests
    {
        [Fact]
        public void SizeGrowsWithDrainageArea()
        {
            double previousWidth = 0;
            double previousDepth = 0;
            foreach (double area in new[] { 0.1, 1, 10, 100, 1000, 10000, 100000 })
            {
                double discharge = RiverHydraulics.Discharge(area);
                double width = RiverHydraulics.Width(discharge);
                double depth = RiverHydraulics.Depth(discharge);
                Assert.True(width > previousWidth);
                Assert.True(depth > previousDepth);
                Assert.True(width > depth * 5, "a river is much wider than it is deep");
                previousWidth = width;
                previousDepth = depth;
            }
        }

        [Fact]
        public void NoAreaMeansNoRiver()
        {
            Assert.Equal(0, RiverHydraulics.Discharge(0));
            Assert.Equal(0, RiverHydraulics.Discharge(-3));
            Assert.Equal(0, RiverHydraulics.Width(-1));
            Assert.Equal(0, RiverHydraulics.Depth(-1));
        }

        [Fact]
        public void RhineSizedBasinMatchesTheDocumentedFit()
        {
            // RiverHydraulics: a Rhine-sized basin (about 185,000 km²) gives about 300 m, and the lower Rhine's
            // 2,300 m³/s gives about 6 m of depth.
            double width = RiverHydraulics.Width(RiverHydraulics.Discharge(185000));
            Assert.InRange(width, 270, 330);
            Assert.InRange(RiverHydraulics.Depth(2300), 5.5, 6.5);
        }

        [Fact]
        public void WaterNeverRisesDownstreamAndStaysInItsBanks()
        {
            int[] ground = { 80, 78, 79, 85, 76, 70, 72, 66, 64, 64, 63 };
            int[] depths = { 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3 };
            const int minWater = 62;
            WaterProfile.Compute(ground, depths, minWater, out int[] water, out int[] bed);
            for (int i = 0; i < ground.Length; i++)
            {
                Assert.True(water[i] >= minWater);
                Assert.Equal(water[i] - depths[i], bed[i]);
                Assert.True(water[i] <= ground[i] - 1 || water[i] == minWater, $"water above its banks at {i}");
                if (i > 0)
                {
                    Assert.True(water[i] <= water[i - 1], $"water rises at {i}");
                }
            }
        }

        [Fact]
        public void RiverCutsThroughARidgeInsteadOfPoolingBehindIt()
        {
            int[] ground = { 70, 70, 90, 70, 70 };
            int[] depths = { 2, 2, 2, 2, 2 };
            WaterProfile.Compute(ground, depths, 0, out int[] water, out _);
            Assert.Equal(water[1], water[2]);
        }

        [Fact]
        public void BendsAreDeeperTheTighterTheyAre()
        {
            Assert.Equal(1, RiverHydraulics.BendDepthFactor(double.PositiveInfinity));
            Assert.Equal(1, RiverHydraulics.BendDepthFactor(200));
            double tight = RiverHydraulics.BendDepthFactor(2.5);
            double gentle = RiverHydraulics.BendDepthFactor(8);
            Assert.True(tight > gentle && gentle > 1, $"tight {tight}, gentle {gentle}");
            Assert.InRange(RiverHydraulics.BendDepthFactor(1), 1.8, 1.9);

            // A river of 100 km² is 1 block deep on straight reaches and 2 in a tight bend.
            double discharge = RiverHydraulics.Discharge(100);
            Assert.Equal(1, RiverHydraulics.ChannelDepth(discharge, true));
            Assert.Equal(2, RiverHydraulics.ChannelDepth(discharge, true, RiverHydraulics.BendDepthFactor(3)));
        }
    }
}
