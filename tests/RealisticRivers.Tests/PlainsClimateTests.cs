using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The climate of plains that stand above the sea (see <see cref="PlainsClimate"/>).</summary>
    public class PlainsClimateTests
    {
        private static double Temperature(int climate, double height)
        {
            return (((climate >> 16) & 0xFF) - height * PlainsClimate.WarmthPerBlock) / 4.25 - 20;
        }

        [Theory]
        [InlineData(30)]
        [InlineData(64)]
        [InlineData(88)]
        public void PlainsHaveTheClimateOfTheMap(int height)
        {
            // 24 °C, rain 80 of 255, and some geologic activity.
            const int Climate = (187 << 16) | (80 << 8) | 17;
            int lifted = PlainsClimate.Lifted(Climate, PlainsClimate.Lift(height, 1));

            Assert.Equal(Temperature(Climate, 0), Temperature(lifted, height), 0.2);
            Assert.Equal(80, ((lifted >> 8) & 0xFF) + height * PlainsClimate.RainPerBlock, 1.0);
            Assert.Equal(17, lifted & 0xFF);
        }

        [Fact]
        public void SeaAndMountainsKeepTheGamesClimate()
        {
            Assert.Equal(0, PlainsClimate.Lift(-5, 1));
            Assert.Equal(0, PlainsClimate.Lift(PlainsClimate.MountainFoot, 1));
            Assert.Equal(0, PlainsClimate.Lift(250, 1));
        }

        [Fact]
        public void HigherGroundIsNeverWarmer()
        {
            double before = 0;
            for (int height = 0; height <= 270; height++)
            {
                double cooled = height - PlainsClimate.Lift(height, 1);
                Assert.True(cooled >= before - 1e-9, $"warmer at {height} blocks than below it");
                before = cooled;
            }
        }

        [Fact]
        public void ClimateStaysInTheMapsRange()
        {
            Assert.Equal((255 << 16) | 9, PlainsClimate.Lifted((240 << 16) | (20 << 8) | 9, 80));
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirClimateAndRivers()
        {
            var old = new WorldRiverSettings { Version = 80 };
            WorldRiverSettings.Migrate(old);
            LandOptions before = old.LandOptions(true, true, 1);
            LandOptions now = new WorldRiverSettings().LandOptions(true, true, 1);

            Assert.False(before.PlainsClimate || old.RiversReachSaltLakes);
            Assert.True(now.PlainsClimate && new WorldRiverSettings().RiversReachSaltLakes);
            Assert.Equal(before.Signature(), now.Signature());
        }
    }
}
