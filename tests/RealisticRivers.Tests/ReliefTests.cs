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
