using Xunit;
using Xunit.Abstractions;

namespace RealisticRivers.Tests
{
    /// <summary>
    /// Whether the finished land is good, not only the formulas behind it: new worlds from fixed seeds are built and
    /// measured, and must stay inside wide limits. The limits hold what 0.9.61 gives with some room, so they catch land
    /// that drowns, goes flat or tears apart, not small changes of taste; narrow them when the land gets better.
    /// The figures are printed for every land, to compare before and after a change. Takes about ten minutes, so it has
    /// its own category (see README, "Unit tests").
    /// </summary>
    public abstract class LandQuality
    {
        private static readonly (int X, int Z)[] Tiles = { (31, 31), (34, 33) };
        private readonly ITestOutputHelper output;

        protected LandQuality(ITestOutputHelper output)
        {
            this.output = output;
        }

        protected void Check(int seed, double temperature)
        {
            var world = new MeasuredLand(seed, temperature);
            MeasuredLand.LandFigures land = world.Measure(Tiles);
            (double median, double worst) = world.JoinGap(Tiles[0].X, Tiles[0].Z);
            MeasuredLand.RiverFigures rivers = world.Rivers(Tiles[0].X, Tiles[0].Z);
            output.WriteLine($"seed {seed} at {temperature} degrees");
            output.WriteLine($"  {land}");
            output.WriteLine($"  neighbouring tiles before blending: median gap {median:0.0} blocks, 99th percentile {worst:0}");
            (double regionMedian, double regionWorst) = world.RegionGap(8, 8);
            output.WriteLine($"  neighbouring regions before blending: median gap {regionMedian:0.0} simulated blocks, 90th percentile {regionWorst:0.0}");
            output.WriteLine($"  {rivers}");

            Assert.True(land.LandPoints > 50000, "too little land to judge");
            Assert.True(land.BelowSea < 0.10, "much of the land lies below sea level");
            Assert.InRange(land.MedianHeight, 15, 140);
            Assert.InRange(land.LocalRelief, 20, 130);
            Assert.InRange(land.Steep, 0.008, 0.15);
            Assert.InRange(median, 0, 6);
            Assert.InRange(worst, 0, 70);
            // Up to 3.4 with ranges that stand inland too; it is blended away over kilometres.
            Assert.InRange(regionMedian, 0, 4.5);
            Assert.InRange(regionWorst, 0, 10);
            Assert.True(land.AtTheTop < 0.02, "mountains end in flat tops under the top of the world");
            Assert.InRange(rivers.KmPerSquareKm, 0.4, 2.2);
            Assert.True(rivers.WideAreDeep > 0.9, "wide rivers are shallow");
            // Rivers fall as far as the cliffs they cross are high, but not where the land has none.
            Assert.InRange(rivers.LargestBareDrop, 0, 8);
            Assert.InRange(rivers.LargestDrop, 0, 80);
        }
    }

    [Trait("Category", "LandQuality")]
    public class MildLandQualityTests : LandQuality
    {
        public MildLandQualityTests(ITestOutputHelper output)
            : base(output)
        {
        }

        [Theory]
        [InlineData(4242)]
        [InlineData(12345)]
        [InlineData(2024)]
        [InlineData(9182)]
        public void MildLandIsDryVariedAndWellWatered(int seed)
        {
            Check(seed, 15);
        }
    }

    /// <summary>Cold enough for ice-age glaciers down to the lowlands, which once drowned half the land.</summary>
    [Trait("Category", "LandQuality")]
    public class ColdLandQualityTests : LandQuality
    {
        public ColdLandQualityTests(ITestOutputHelper output)
            : base(output)
        {
        }

        [Theory]
        [InlineData(4242)]
        [InlineData(12345)]
        [InlineData(2024)]
        [InlineData(9182)]
        public void ColdLandIsDryVariedAndWellWatered(int seed)
        {
            Check(seed, 4);
        }
    }
}
