using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The sea made from the plates on own land, and the plates' uplift that older worlds keep.</summary>
    public class ContinentsTests
    {
        private static Continents Make(int seed, double landcover, double oceanScale = 1, IEnumerable<(int X, int Z)> forced = null)
        {
            return new Continents(new Plates(seed, 1), seed, landcover, oceanScale, forced);
        }

        /// <summary>Share of land on a coarse grid over a wide square.</summary>
        private static double LandShare(Continents continents, double originX, double originZ)
        {
            int land = 0;
            const int side = 120;
            const double step = 2000;
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    land += continents.OceanValueAt(originX + x * step, originZ + z * step) == 0 ? 1 : 0;
                }
            }

            return (double)land / (side * side);
        }

        [Fact]
        public void PlateUpliftIsUnchanged()
        {
            // Values from 0.9.20's Plates, before it shared its neighbourhood with the continents: older own-land worlds
            // must keep their land exactly.
            var plates = new Plates(2024, 1);
            Assert.Equal(0.1835922046096777, plates.UpliftAt(0, 0));
            Assert.Equal(0.23589938143608039, plates.UpliftAt(512000, 512000));
            Assert.Equal(0.2386377239893827, plates.UpliftAt(123456.5, -98765.25));
            Assert.Equal(0.3995541865300273, plates.UpliftAt(30000, 47000));
            Assert.Equal(0.41504604064788597, plates.UpliftAt(-250000, 800000));
        }

        [Theory]
        [InlineData(1, 0.7)]
        [InlineData(77, 0.7)]
        [InlineData(5, 0.5)]
        [InlineData(9, 0.9)]
        public void LandShareFollowsLandcover(int seed, double landcover)
        {
            // Over about 240 km the share wanders around the target, since continents are tens of km across.
            double share = LandShare(Make(seed, landcover), 300000, 300000);
            Assert.InRange(share, landcover - 0.15, landcover + 0.15);
        }

        [Fact]
        public void FullLandcoverHasNoSea()
        {
            Continents continents = Make(3, 1);
            Assert.Equal(1.0, LandShare(continents, 0, 0));
        }

        [Fact]
        public void ForcedCellsAreLand()
        {
            // Spawn and story locations, in ocean map cells of 32 blocks; with a quarter land, most places are sea.
            var forced = new List<(int X, int Z)>();
            for (int dz = -4; dz <= 4; dz++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    forced.Add((16000 + dx, 16000 + dz));
                }
            }

            Continents continents = Make(11, 0.25, 1, forced);
            foreach ((int cx, int cz) in forced)
            {
                Assert.Equal(0, continents.OceanValueAt((cx + 0.5) * Continents.OceanCell, (cz + 0.5) * Continents.OceanCell));
            }
        }

        [Fact]
        public void SeaDeepensSmoothly()
        {
            // Neighbouring ocean map cells differ by a shelf's step at most, never by a cliff from land to the deep sea.
            Continents continents = Make(21, 0.6);
            int steepest = 0;
            bool sawDeep = false;
            for (int z = 0; z < 400; z++)
            {
                int previous = continents.OceanValueAt(500000, 500000 + z * 40.0 * Continents.OceanCell);
                for (int x = 1; x < 400; x++)
                {
                    int value = continents.OceanValueAt(500000 + x * Continents.OceanCell, 500000 + z * 40.0 * Continents.OceanCell);
                    steepest = Math.Max(steepest, Math.Abs(value - previous));
                    sawDeep |= value > 120;
                    previous = value;
                }
            }

            Assert.True(sawDeep, "no deep sea in the sample");
            Assert.InRange(steepest, 0, 40);
        }

        [Fact]
        public void LandRisesSlowerFarInland()
        {
            // Near the sea the land keeps the plates' full rate; far from it, little of it, so it does not rise to the
            // top of the world. With no sea at all, all land is inland.
            Continents continents = Make(7, 0.6, 5);
            bool sawCoast = false;
            bool sawInland = false;
            for (int i = 0; i < 400; i++)
            {
                double x = 400000 + (i % 20) * 7000;
                double z = 400000 + (i / 20) * 7000;
                if (continents.OceanValueAt(x, z) > 0)
                {
                    continue;
                }

                double distance = continents.InlandDistanceAt(x, z);
                double share = continents.UpliftShareAt(x, z);
                Assert.InRange(share, Continents.InteriorUpliftShare - 1e-9, 1 + 1e-9);
                if (distance <= Continents.InlandFrom)
                {
                    sawCoast = true;
                    Assert.Equal(1, share, 6);
                }

                if (distance >= Continents.InlandTo)
                {
                    sawInland = true;
                    Assert.Equal(Continents.InteriorUpliftShare, share, 6);
                }
            }

            Assert.True(sawCoast && sawInland, "sample missed the coast or the interior");
            Assert.Equal(Continents.InteriorUpliftShare, Make(7, 1).UpliftShareAt(512000, 512000), 6);
        }

        [Fact]
        public void RangesStandFarInlandWhereThePlainsStayLow()
        {
            var plates = new Plates(158900405, 1, true);
            var land = new Continents(plates, 158900405, 1, 1, null);
            int ranges = 0;
            int formerRanges = 0;
            for (int i = 0; i < 10000; i++)
            {
                double x = 400000 + (i % 100) * 2000;
                double z = 400000 + (i / 100) * 2000;
                (double interior, double belts) = plates.BoldRatesAt(x, z);
                Assert.InRange(interior + belts, -1, Plates.MaxRate + 1e-9);
                Assert.InRange(land.RangeShareAt(x, z), Continents.InlandRangeShare - 1e-9, 1 + 1e-9);
                double rate = interior * land.UpliftShareAt(x, z) + belts * land.RangeShareAt(x, z);
                ranges += rate > 0.6 ? 1 : 0;
                formerRanges += plates.UpliftAt(x, z) * land.UpliftShareAt(x, z) > 0.6 ? 1 : 0;
            }

            // Chains across the continent, but most of it lowland still.
            Assert.InRange(ranges, 150, 3000);
            Assert.True(formerRanges < ranges / 10, $"{formerRanges} of {ranges}");
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirInlandRanges()
        {
            var old = new RealisticRivers.Planner.WorldRiverSettings { Version = 74 };
            RealisticRivers.Planner.WorldRiverSettings.Migrate(old);
            Assert.False(old.BoldRanges);
            Assert.True(old.GentleHeights);
            Assert.Equal("6dcrgtslebmafhioupjvkqw6", old.LandOptions(true, true, 1).Signature());
            Assert.Equal("6dcrgtslebmafhioupjvkqnw6", new RealisticRivers.Planner.WorldRiverSettings().LandOptions(true, true, 1).Signature());
        }

        [Fact]
        public void UplandsStandBetweenPlainsFarInlandOnly()
        {
            var plates = new Plates(4242, 1);
            var plain = new Continents(plates, 4242, 0.6, 1, null);
            var hilly = new Continents(plates, 4242, 0.6, 1, null, uplands: true);
            int inland = 0;
            int flat = 0;
            int upland = 0;
            for (int x = 450000; x < 570000; x += 1500)
            {
                for (int z = 450000; z < 570000; z += 1500)
                {
                    double rate = hilly.UplandRateAt(x, z);
                    Assert.Equal(0, plain.UplandRateAt(x, z));
                    Assert.InRange(rate, 0, Continents.UplandRate);
                    double distance = hilly.InlandDistanceAt(x, z);
                    if (distance <= Continents.InlandFrom)
                    {
                        Assert.Equal(0, rate);
                    }
                    else if (distance >= Continents.InlandTo)
                    {
                        inland++;
                        flat += rate < 0.2 * Continents.UplandRate ? 1 : 0;
                        upland += rate > 0.8 * Continents.UplandRate ? 1 : 0;
                    }
                }
            }

            // Both plains and hill country, neither rare.
            Assert.True(inland > 500, $"{inland} points inland");
            Assert.InRange((double)flat / inland, 0.15, 0.7);
            Assert.InRange((double)upland / inland, 0.15, 0.6);
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirPlains()
        {
            var old = new RealisticRivers.Planner.WorldRiverSettings { Version = 65 };
            RealisticRivers.Planner.WorldRiverSettings.Migrate(old);
            Assert.False(old.InlandUplands);
            Assert.True(old.RoundLakes);
            Assert.True(new RealisticRivers.Planner.WorldRiverSettings().InlandUplands);
        }

        [Fact]
        public void SameSeaOnEveryThread()
        {
            Continents continents = Make(42, 0.6, 1.5);
            var first = new int[4000];
            for (int i = 0; i < first.Length; i++)
            {
                first[i] = continents.OceanValueAt(i * 997.0, i * 613.0);
            }

            // A fresh copy read in reverse, and the first copy read from several threads at once.
            Continents again = Make(42, 0.6, 1.5);
            for (int i = first.Length - 1; i >= 0; i--)
            {
                Assert.Equal(first[i], again.OceanValueAt(i * 997.0, i * 613.0));
            }

            Parallel.For(0, first.Length, i => Assert.Equal(first[i], continents.OceanValueAt(i * 997.0, i * 613.0)));
        }
    }
}
