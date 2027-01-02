using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Mist comes on cool, calm, clear mornings only, and whitecaps in a strong wind only.</summary>
    public class WaterWeatherTests
    {
        private static double Most(double hour = 6.5, double temperature = 6, double wind = 0.1, double rain = 0, double fog = 0.001)
        {
            return Enumerable.Range(0, 30).Max(day => WaterWeather.MorningMist(day, hour / 24, temperature, wind, rain, fog));
        }

        [Fact]
        public void ACoolCalmMorningHasMist()
        {
            Assert.Equal(1, Most(), 3);
            Assert.Contains(Enumerable.Range(0, 30), day => WaterWeather.MorningMist(day, 6.5 / 24, 6, 0.1, 0, 0.001) == 0);
        }

        [Fact]
        public void OtherWeatherAndHoursHaveNone()
        {
            Assert.Equal(0, Most(hour: 13));
            Assert.Equal(0, Most(hour: 0.5));
            Assert.Equal(0, Most(temperature: 25));
            Assert.Equal(0, Most(temperature: -10));
            Assert.Equal(0, Most(wind: 0.8));
            Assert.Equal(0, Most(rain: 0.5));
            Assert.Equal(0, Most(fog: 0.05));
        }

        [Fact]
        public void WhitecapsNeedAStrongWindAndGrowWithIt()
        {
            double Share(double wind)
            {
                return Enumerable.Range(0, 10000).Count(i => WaterWeather.Whitecap(i * 0.37, i % 100, i / 100, wind) > 0) / 10000.0;
            }

            Assert.Equal(0, Share(0.4));
            Assert.InRange(Share(0.7), 0.08, 0.2);
            Assert.InRange(Share(1), 0.25, 0.35);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(5)]
        public void OneColumnStandsForEachSquare(int size)
        {
            for (int squareX = -4; squareX < 4; squareX++)
            {
                for (int squareZ = -4; squareZ < 4; squareZ++)
                {
                    int found = 0;
                    for (int i = 0; i < size * size; i++)
                    {
                        found += WaterWeather.StandsForSquare((squareX * size) + (i % size), (squareZ * size) + (i / size), size) ? 1 : 0;
                    }

                    Assert.Equal(1, found);
                }
            }
        }
    }
}
