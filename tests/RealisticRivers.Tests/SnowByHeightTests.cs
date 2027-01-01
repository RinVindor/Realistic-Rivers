using RealisticRivers.Terrain;
using Xunit;

namespace RealisticRivers.Tests
{
    public class SnowByHeightTests
    {
        [Theory]
        [InlineData(-10, 0.3f, 0.1f)]
        [InlineData(1, 0.3f, 0.1f)]
        [InlineData(-10, 0, 0)]
        [InlineData(3, 0.3f, -0.2f)]
        [InlineData(1.2f, 0, -0.08f)]
        public void SnowFallsInTheColdAndMeltsInTheWarmth(float temperature, float rain, float layers)
        {
            Assert.Equal(layers, SnowByHeight.Fallen(temperature, rain), 4);
        }
    }
}
