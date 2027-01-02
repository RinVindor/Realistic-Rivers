using Newtonsoft.Json.Linq;
using RealisticRivers.Terrain;
using Xunit;

namespace RealisticRivers.Tests
{
    public class HeightSharesTests
    {
        private const double GameSea = 165 / 384.0;
        private const double LowSea = 110 / 384.0;

        [Fact]
        public void HeightsKeepTheirPlaceBetweenTheSeaAndTheTopOfTheWorld()
        {
            Assert.Equal(0, HeightShares.Moved(0, GameSea, LowSea), 6);
            Assert.Equal(LowSea, HeightShares.Moved(GameSea, GameSea, LowSea), 6);
            Assert.Equal(1, HeightShares.Moved(1, GameSea, LowSea), 6);

            // Halfway up the land, and halfway down the sea.
            Assert.Equal((LowSea + 1) / 2, HeightShares.Moved((GameSea + 1) / 2, GameSea, LowSea), 6);
            Assert.Equal(LowSea / 2, HeightShares.Moved(GameSea / 2, GameSea, LowSea), 6);
        }

        [Fact]
        public void OnlyTheNamedNumbersMoveWhereverTheyStand()
        {
            JToken file = JToken.Parse("{ blocklayers: [ { maxY: 0.5, minTemp: -10, blockCodeByMin: [ { minY: 0.5 } ] } ], transitionSize: 0.5 }");
            Assert.Equal(2, HeightShares.Move(file, GameSea, LowSea, "MinY", "MaxY"));
            double moved = HeightShares.Moved(0.5, GameSea, LowSea);
            Assert.Equal(moved, (double)file["blocklayers"][0]["maxY"], 6);
            Assert.Equal(moved, (double)file["blocklayers"][0]["blockCodeByMin"][0]["minY"], 6);
            Assert.Equal(-10, (int)file["blocklayers"][0]["minTemp"]);
            Assert.Equal(0.5, (double)file["transitionSize"]);
        }
    }
}
