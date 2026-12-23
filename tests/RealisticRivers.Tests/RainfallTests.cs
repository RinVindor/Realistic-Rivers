using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Rain that follows the land: wet windward coasts and slopes, rain shadows, and rivers sized by the rain over their basin.</summary>
    public class RainfallTests
    {
        private const double Landcover = 0.6;

        private static (Plates Plates, Continents Continents, Rainfall Rain) World(int seed, double rainScale = 1)
        {
            var plates = new Plates(seed, 1);
            var continents = new Continents(plates, seed, Landcover, 1, null, true);
            return (plates, continents, new Rainfall(plates, continents, seed, Landcover, rainScale));
        }

        [Fact]
        public void RainIsTheSameWhateverOrderItIsReadIn()
        {
            Rainfall first = World(4242).Rain;
            Rainfall second = World(4242).Rain;
            const int count = 400;
            double X(int i) => 500000 + 173.0 * i;
            double Z(int i) => 480000 + 97.0 * (i * 7 % count);
            var forward = new double[count];
            var backward = new double[count];
            for (int i = 0; i < count; i++)
            {
                forward[i] = first.RainAt(X(i), Z(i));
            }

            Parallel.For(0, count, i => backward[count - 1 - i] = second.RainAt(X(count - 1 - i), Z(count - 1 - i)));
            Assert.Equal(forward, backward);
            Assert.All(forward, rain => Assert.InRange(rain, 0, 255));
        }

        [Theory]
        [InlineData(4242)]
        [InlineData(777)]
        [InlineData(12345)]
        public void RangesAreWetUpwindAndDryBehind(int seed)
        {
            (Plates plates, Continents continents, Rainfall rain) = World(seed);
            double wet = 0;
            double dry = 0;
            int crests = 0;
            for (int i = 0; i < 6400; i++)
            {
                double x = 440000 + i % 80 * 1500;
                double z = 440000 + i / 80 * 1500;
                (double ux, double uz) = (x - 2000 * rain.Wind.X, z - 2000 * rain.Wind.Z);
                (double dx, double dz) = (x + 3500 * rain.Wind.X, z + 3500 * rain.Wind.Z);

                // A crest across the wind, with clearly lower land on both sides of it.
                double here = plates.UpliftAt(x, z);
                if (here < 0.6 || plates.UpliftAt(ux, uz) > here - 0.25 || plates.UpliftAt(dx, dz) > here - 0.25
                    || new[] { (x, z), (ux, uz), (dx, dz) }.Any(p => continents.SeaValueAt(p.Item1, p.Item2) > 0))
                {
                    continue;
                }

                wet += rain.RainAt(ux, uz);
                dry += rain.RainAt(dx, dz);
                crests++;
            }

            Assert.True(crests >= 10, $"only {crests} crests found");
            Assert.True(wet > 1.35 * dry, $"upwind {wet / crests:0}, behind {dry / crests:0} over {crests} crests");
        }

        [Fact]
        public void CoastsTheWindBlowsOntoAreWetterThanThoseItLeaves()
        {
            double onshore = 0;
            double offshore = 0;
            int onshoreCount = 0;
            int offshoreCount = 0;
            foreach (int seed in new[] { 4242, 777, 12345 })
            {
                (_, Continents continents, Rainfall rain) = World(seed);
                for (int i = 0; i < 22500; i++)
                {
                    double x = 425000 + i % 150 * 1000;
                    double z = 425000 + i / 150 * 1000;
                    if (continents.SeaValueAt(x, z) > 0 || continents.InlandDistanceAt(x, z) > 4000)
                    {
                        continue;
                    }

                    // Broad sea on one side and broad land on the other, not a strait or an island.
                    bool Sea(double along) => continents.SeaValueAt(x + along * rain.Wind.X, z + along * rain.Wind.Z) > Continents.OpenSeaValue;
                    bool seaUpwind = Sea(-5000) && Sea(-10000);
                    bool seaDownwind = Sea(5000) && Sea(10000);
                    if (seaUpwind && !Sea(5000) && !Sea(10000))
                    {
                        onshore += rain.RainAt(x, z);
                        onshoreCount++;
                    }
                    else if (seaDownwind && !Sea(-5000) && !Sea(-10000))
                    {
                        offshore += rain.RainAt(x, z);
                        offshoreCount++;
                    }
                }
            }

            Assert.True(onshoreCount > 50 && offshoreCount > 50);
            Assert.True(onshore / onshoreCount > 1.3 * offshore / offshoreCount, $"onshore {onshore / onshoreCount:0}, offshore {offshore / offshoreCount:0}");
        }

        [Fact]
        public void LocalPatchesStayWithinTheirShare()
        {
            Rainfall rain = World(4242).Rain;
            double region = rain.RainAt(500000, 500000);
            Assert.InRange(rain.LocalRain(500000, 500000, 127), region - 1, region + 1);
            double widest = Rainfall.LocalShare * 128 + 1;
            Assert.InRange(rain.LocalRain(500000, 500000, 0), Math.Max(0, region - widest), region);
            Assert.InRange(rain.LocalRain(500000, 500000, 255), region, Math.Min(255, region + widest));

            // The game's precipitation setting still counts: a world without rain has none.
            Rainfall none = World(4242, 0).Rain;
            Assert.Equal(0, none.LocalRain(500000, 500000, 0));
        }

        [Fact]
        public void TheRainbringingWindShapesTheDunes()
        {
            foreach (int seed in new[] { 1, 777, 4242 })
            {
                Assert.Equal(new Dunes(seed, 1).Wind, World(seed).Rain.Wind);
            }
        }

        [Fact]
        public void InflowIsWeightedByTheRainOverItsBasin()
        {
            // Land falling west into the rectangle, with rain only far upstream: none falls where the rivers enter.
            double Height(double x, double z) => 50 + (x - 100000) / 100.0;
            var even = UpstreamInflow.Find(Height, 384, 100000, 100000, 116384, 116384, 2, CancellationToken.None, (x, z) => 2);
            Assert.NotEmpty(even);
            Assert.All(even, e => Assert.Equal(2 * e.AreaKm2, e.WetAreaKm2.Value, 6));
            var far = UpstreamInflow.Find(Height, 384, 100000, 100000, 116384, 116384, 2, CancellationToken.None, (x, z) => x > 130000 ? 2 : 0);
            double area = far.Sum(e => e.AreaKm2);
            Assert.InRange(far.Sum(e => e.WetAreaKm2.Value), 0.2 * area, 1.9 * area);
            Assert.All(UpstreamInflow.Find(Height, 384, 100000, 100000, 116384, 116384, 2, CancellationToken.None), e => Assert.Null(e.WetAreaKm2));
        }

        [Fact]
        public void ARiverFromWetMountainsStaysLargeInADesert()
        {
            // The same 500 km² flows in; what it carries is set by the rain upstream, not by the rain where it enters.
            RiverTile byEntry = TilePlanningTests.Plan(new WholeRiversTests.UpstreamCoastValley());
            RiverTile fromWet = TilePlanningTests.Plan(new WholeRiversTests.UpstreamCoastValley(900));
            RiverTile fromDry = TilePlanningTests.Plan(new WholeRiversTests.UpstreamCoastValley(20));
            Assert.True(fromWet.AreaKm2.Max() > 900);
            Assert.True(fromDry.AreaKm2.Max() < byEntry.AreaKm2.Max());
            Assert.True(byEntry.AreaKm2.Max() < fromWet.AreaKm2.Max());
        }

        [Fact]
        public void OlderWorldsKeepTheGamesRain()
        {
            Assert.True(new WorldRiverSettings().LandRain);
            var older = new WorldRiverSettings { Version = 57 };
            WorldRiverSettings.Migrate(older);
            Assert.False(older.LandRain);
        }
    }
}
