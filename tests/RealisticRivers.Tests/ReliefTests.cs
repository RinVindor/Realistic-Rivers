using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Stretching the simulated land's heights so higher ground stands taller.</summary>
    public class ReliefTests
    {
        [Fact]
        public void LowGroundKeepsAboutItsHeightAndHighGroundRisesMore()
        {
            Assert.Equal(0, Relief.Stretch(0));
            Assert.Equal(-12, Relief.Stretch(-12));
            Assert.InRange(Relief.Stretch(2), 2, 2.2);
            Assert.Equal(2 * Relief.DoublingHeight, Relief.Stretch(Relief.DoublingHeight), 9);
            Assert.True(Relief.Stretch(50) / 50 > Relief.Stretch(20) / 20);
        }

        [Fact]
        public void StretchKeepsTheOrderOfHeights()
        {
            double previous = double.MinValue;
            for (double h = -30; h <= 200; h += 0.5)
            {
                double s = Relief.Stretch(h);
                Assert.True(s > previous);
                previous = s;
            }
        }

        [Theory]
        [InlineData(-8)]
        [InlineData(0)]
        [InlineData(3.5)]
        [InlineData(40)]
        [InlineData(180)]
        public void UnstretchUndoesStretch(double height)
        {
            Assert.Equal(height, Relief.Unstretch(Relief.Stretch(height)), 9);
        }

        [Theory]
        [InlineData(256, 110)]
        [InlineData(384, 165)]
        public void HighRangesKeepTheirPeaks(int mapSizeY, int seaLevel)
        {
            double room = mapSizeY - Relief.Headroom - seaLevel;
            double Keen(double height) => Relief.Fit(height, true, mapSizeY, seaLevel, true);

            // Two summits 20 simulated blocks apart: pressed flat before, clearly different now.
            Assert.True(Relief.Fit(85, true, mapSizeY, seaLevel) - Relief.Fit(65, true, mapSizeY, seaLevel) < 0.02 * room);
            Assert.True(Keen(85) - Keen(65) > 0.07 * room);

            // Always rising, without a step or a kink, never over the top, and as before on low ground.
            for (double h = 0.5; h < 200; h += 0.5)
            {
                double rise = Keen(h) - Keen(h - 0.5);
                Assert.True(rise > 0);
                Assert.True(Keen(h) < room);
                Assert.InRange(Keen(h + 0.5) - Keen(h) - rise, -0.35, 0.35);
            }

            Assert.Equal(Relief.Fit(12, true, mapSizeY, seaLevel), Keen(12), 9);
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirRegionsAndTops()
        {
            var old = new RealisticRivers.Planner.WorldRiverSettings { Version = 67 };
            RealisticRivers.Planner.WorldRiverSettings.Migrate(old);
            Assert.False(old.RegionalLand);
            Assert.False(old.KeenPeaks);
            Assert.True(old.PlungePools);
        }

        [Fact]
        public void StretchedLandPutsTheSnowLineLowerInSimulatedBlocks()
        {
            var plain = new Glaciers((x, z) => 10);
            var stretched = new Glaciers((x, z) => 10, stretched: true);
            float line = plain.IceLineAt(0, 0);
            Assert.Equal(Relief.Unstretch(line), stretched.IceLineAt(0, 0), 3);
            Assert.True(stretched.IceLineAt(0, 0) < line);

            // Too warm for ice stays too warm.
            Assert.Equal(Glaciers.NoIce, new Glaciers((x, z) => 90, stretched: true).IceLineAt(0, 0));
        }
    }
}
