using System;
using System.Linq;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Trees along rivers (<see cref="Riverside"/>) and plants on coasts (<see cref="CoastPlants"/>), 0.9.56.</summary>
    public class PlantTests
    {
        private const int Seed = 5;

        [Fact]
        public void OldWorldsKeepTheirPlants()
        {
            var old = new WorldRiverSettings { Version = 61 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.RiversideForest);
            Assert.False(old.CoastPlants);
            var fresh = new WorldRiverSettings();
            Assert.True(fresh.RiversideForest);
            Assert.True(fresh.CoastPlants);
        }

        [Fact]
        public void RiversWaterTheirBanksAndNotTheHills()
        {
            Assert.Equal(1, Riverside.RiverShare(Seed, 100, 100, 2, 1, 10));
            Assert.Equal(0, Riverside.RiverShare(Seed, 100, 100, 2, Riverside.DryHeight, 10));
            Assert.Equal(0, Riverside.RiverShare(Seed, 100, 100, -1, 0, 10));
            Assert.Equal(0, Riverside.RiverShare(Seed, 100, 100, Riverside.MaxReach, 1, 100));
            double last = 1;
            for (double fromEdge = 0; fromEdge < Riverside.MaxReach; fromEdge += 5)
            {
                double share = Riverside.RiverShare(Seed, 100, 100, fromEdge, 1, 10);
                Assert.True(share <= last, $"The share rises to {share} at {fromEdge} blocks.");
                last = share;
            }
        }

        [Fact]
        public void NoStripReachesPastTheSearch()
        {
            for (double halfWidth = 0; halfWidth <= 200; halfWidth += 5)
            {
                Assert.True(Riverside.ReachFor(halfWidth) * 1.3 <= Riverside.MaxReach + 1e-9);
            }

            Assert.True(Riverside.ReachFor(20) > Riverside.ReachFor(2));
        }

        [Fact]
        public void ValleysWaterTheirFloorsOnly()
        {
            Assert.Equal(0, Riverside.ValleyShare(0, Riverside.LeastValleyKm2, 0));
            Assert.True(Riverside.ValleyShare(0, 5, 0) > Riverside.ValleyShare(0, 0.3, 0));
            Assert.Equal(0, Riverside.ValleyShare(0, 5, 6));
            Assert.Equal(0, Riverside.ValleyShare(200, 5, 0));
        }

        [Fact]
        public void DryCountryGetsTheMostNewTrees()
        {
            double dry = Riverside.ExtraTrees(1, 0.1, Riverside.GameTries(0.2, 0.6));
            double mild = Riverside.ExtraTrees(1, 0.5, Riverside.GameTries(0.6, 0.5));
            Assert.True(dry > mild && mild > 0);
            Assert.Equal(0, Riverside.ExtraTrees(1, 1, Riverside.GameTries(0.7, 0.5)));
            Assert.Equal(0, Riverside.ExtraTrees(0, 0, 1));
        }

        [Theory]
        [InlineData(0, 0.4)]
        [InlineData(8, 0.3)]
        [InlineData(16, 0.2)]
        [InlineData(22, 0.5)]
        [InlineData(30, 0.1)]
        [InlineData(30, 0.9)]
        public void EveryLivableClimateHasARiversideTree(double temperature, double rain)
        {
            for (double roll = 0; roll < 1; roll += 0.05)
            {
                RiversideTrees.Kind kind = RiversideTrees.Pick(temperature, rain, roll);
                Assert.NotNull(kind);
                Assert.InRange(temperature, kind.Coldest, kind.Warmest);
                Assert.InRange(rain, kind.Driest, kind.Wettest);
            }
        }

        [Fact]
        public void WillowStandsByTheWaterAndOakAndWalnutBehind()
        {
            double Share(string code, double waterside, bool willows, double temperature = 12)
            {
                return Enumerable.Range(0, 1000).Count(i => RiversideTrees.PickByWater(temperature, 0.5, i / 1000.0, waterside, willows).Code == code) / 1000.0;
            }

            Assert.InRange(Share("willow", 1, true), 0.4, 0.75);
            Assert.InRange(Share("willow", 0.3, true), 0.1, 0.4);
            Assert.Equal(0, Share("willow", 0, true));
            Assert.Equal(0, Share("willow", 1, false));
            Assert.Equal(0, Share("willow", 1, true, 27));
            Assert.Equal(0, Share("willow", 1, true, -2));
            Assert.True(Share("englishoak", 0, true) > 5 * Share("englishoak", 1, true));
            Assert.True(Share("walnut", 0, false) > 5 * Share("walnut", 1, false));
        }

        [Fact]
        public void TheWatersideEndsBehindAndAboveTheBank()
        {
            Assert.InRange(Riverside.Waterside(2, 1, 10), 0.9, 1);
            Assert.True(Riverside.Waterside(12, 1, 20) > Riverside.Waterside(12, 1, 3));
            Assert.Equal(0, Riverside.Waterside(60, 1, 20));
            Assert.Equal(0, Riverside.Waterside(2, Riverside.WatersideHeight, 20));
        }

        [Fact]
        public void OnlyWorldsMadeWithItOrderTheirTreesByTheWater()
        {
            var old = new WorldRiverSettings { Version = 72 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.TreesByWater);
            Assert.True(old.RiversideForest);
            Assert.True(new WorldRiverSettings().TreesByWater);
        }

        [Fact]
        public void NoTreeStandsOnIceAndShrubsAreShrubs()
        {
            Assert.Null(RiversideTrees.Pick(-20, 0.5, 0.5));
            for (double roll = 0; roll < 1; roll += 0.1)
            {
                Assert.True(RiversideTrees.Pick(3, 0.5, roll, true).Shrub);
            }
        }

        [Fact]
        public void DunesCarryMoreGrassThanTheBeach()
        {
            double beach = GrassShare(5, 2, false);
            double topOfBeach = GrassShare(24, 3, false);
            double dunes = GrassShare(45, 5, false);
            Assert.Equal(0, beach);
            Assert.True(topOfBeach > 0 && dunes > 3 * topOfBeach, $"Top of the beach {topOfBeach}, dunes {dunes}.");
            Assert.InRange(dunes, 0.2, 0.7);
        }

        [Fact]
        public void BarrierIslandsCarryGrassAndNothingWoody()
        {
            Assert.InRange(GrassShare(-100, 2, true), 0.1, 0.6);
            Assert.Equal(0, GrassShare(-100, 0, true));
            Assert.DoesNotContain(PlantsAt(-100, 2, true, 12, 0), plant => plant == CoastPlants.Plant.Heath || plant == CoastPlants.Plant.Scrub);
        }

        [Fact]
        public void HeathGrowsBehindTheDunesAndDryCoastsStayThin()
        {
            CoastPlants.Plant[] behind = PlantsAt(75, 4, false, 12, 0);
            Assert.Contains(CoastPlants.Plant.Heath, behind);
            Assert.Contains(CoastPlants.Plant.Scrub, behind);
            int wet = PlantsAt(45, 5, false, 12, 0).Count(plant => plant != CoastPlants.Plant.None);
            int dry = PlantsAt(45, 5, false, 12, 1).Count(plant => plant != CoastPlants.Plant.None);
            Assert.True(dry < 0.5 * wet);
            Assert.All(PlantsAt(45, 5, false, -10, 0), plant => Assert.Equal(CoastPlants.Plant.None, plant));
        }

        [Fact]
        public void CliffTopHeathKeepsToTheEdge()
        {
            int near = 0;
            for (int i = 0; i < 4000; i++)
            {
                near += CoastPlants.OnCliffTop(Seed, i % 200, i / 200, 5, 10, 0) != CoastPlants.Plant.None ? 1 : 0;
                Assert.Equal(CoastPlants.Plant.None, CoastPlants.OnCliffTop(Seed, i % 200, i / 200, -1, 10, 0));
                Assert.Equal(CoastPlants.Plant.None, CoastPlants.OnCliffTop(Seed, i % 200, i / 200, CoastPlants.CliffTopReach + 1, 10, 0));
            }

            Assert.InRange(near, 100, 1600);
        }

        private static double GrassShare(double inland, double aboveWater, bool barrier)
        {
            CoastPlants.Plant[] plants = PlantsAt(inland, aboveWater, barrier, 12, 0);
            return plants.Count(plant => plant == CoastPlants.Plant.ShortGrass || plant == CoastPlants.Plant.TallGrass) / (double)plants.Length;
        }

        /// <summary>The plants on a wide patch of columns that all stand alike on an open coast.</summary>
        private static CoastPlants.Plant[] PlantsAt(double inland, double aboveWater, bool barrier, double temperature, double dryness)
        {
            const double exposure = 0.7;
            return Enumerable.Range(0, 200 * 200).Select(i => CoastPlants.OnSand(Seed, i % 200, i / 200, new CoastPlants.Spot
            {
                Inland = inland,
                AboveWater = aboveWater,
                BeachWidth = Shores.BeachWidth(exposure),
                DuneWidth = Shores.DuneWidth(exposure),
                Barrier = barrier,
                Temperature = temperature,
                Dryness = dryness,
            })).ToArray();
        }
    }
}
