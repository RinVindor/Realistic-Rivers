using System.Linq;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Rivers kept whole, sized by their whole basin, with a depth multiplier and deep reaches in gorges (0.9.43).</summary>
    public class WholeRiversTests
    {
        [Fact]
        public void OldWorldsKeepTheirRivers()
        {
            var old = new WorldRiverSettings { Version = 49 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.WholeRivers);
            Assert.False(old.WholeBasins);
            Assert.False(old.GorgePools);
            Assert.Equal(1, old.DepthScale);
            var fresh = new WorldRiverSettings();
            Assert.True(fresh.WholeRivers);
            Assert.True(fresh.WholeBasins);
            Assert.True(fresh.GorgePools);
        }

        [Fact]
        public void DepthScaleMultipliesTheChannel()
        {
            double discharge = RiverHydraulics.Discharge(1000);
            int real = RiverHydraulics.ChannelDepth(discharge, true);
            Assert.Equal(real, RiverHydraulics.ChannelDepth(discharge, true, 1));
            Assert.Equal((int)System.Math.Round(RiverHydraulics.Depth(discharge) * RiverHydraulics.BankfullDepthGain * 2), RiverHydraulics.ChannelDepth(discharge, true, 2));
        }

        [Fact]
        public void ConfigDepthScaleIsLockedIntoNewWorlds()
        {
            var config = new RiversConfig { RiverDepthScale = 2.5 };
            config.Migrate();
            Assert.Equal(2.5, WorldRiverSettings.FromConfig(config).DepthScale);
            var tooDeep = new RiversConfig { RiverDepthScale = 40 };
            tooDeep.Migrate();
            Assert.Equal(4, tooDeep.RiverDepthScale);
        }

        [Fact]
        public void GorgesKeepTheCrossSection()
        {
            Assert.Equal(1, RiverHydraulics.GorgeFactor(20, 30));
            Assert.Equal(2, RiverHydraulics.GorgeFactor(20, 10));
            Assert.Equal(RiverHydraulics.MaxGorgeFactor, RiverHydraulics.GorgeFactor(20, 1));
        }

        [Fact]
        public void GorgeWallsStaySteep()
        {
            int water = 100;
            Assert.True(ChannelShape.GorgeBankTop(3, water) > ChannelShape.BankTop(3, water));
            Assert.Equal(water + 1, ChannelShape.GorgeBankTop(0.5, water));
        }

        [Fact]
        public void InflowEntersOnTheUpstreamEdge()
        {
            // Land falling 1 block per 100 towards the west, everywhere land: the land east of the rectangle crosses its east
            // edge into it, and nothing comes in across its west edge.
            double Height(double x, double z) => 50 + (x - 100000) / 100.0;
            var entries = UpstreamInflow.Find(Height, 384, 100000, 100000, 116384, 116384, 2, CancellationToken.None);
            Assert.NotEmpty(entries);
            double east = entries.Where(e => e.X >= 116384 - 1).Sum(e => e.AreaKm2);
            double west = entries.Where(e => e.X <= 100000).Sum(e => e.AreaKm2);
            Assert.True(east > 200, $"the land east of the rectangle drains through it ({east:0} km²)");
            Assert.Equal(0, west);
        }

        [Fact]
        public void InflowFromOutsideGrowsTheRiver()
        {
            var ground = new TilePlanningTests.CoastValley();
            RiverTile plain = TilePlanningTests.Plan(ground);
            RiverTile fed = TilePlanningTests.Plan(new UpstreamCoastValley());
            Assert.True(fed.AreaKm2.Max() > plain.AreaKm2.Max() + 100, $"inflow adds to the largest river ({plain.AreaKm2.Max():0} -> {fed.AreaKm2.Max():0} km²)");
        }

        [Fact]
        public void LandBetweenReachesOfTheSameWaterIsCut()
        {
            RiverTile tile = TilePlanningTests.Plan(new TilePlanningTests.CoastValley());
            tile.ShoreRunPoints = WorldRiverSettings.ShoreRunPoints;
            tile.ReachShore = true;
            tile.CutLandOnLakeCourse = true;
            for (int p = 0; p < tile.PointCount; p++)
            {
                if (tile.OnLakeCourse(p) && !tile.InWater(p))
                {
                    Assert.True(tile.NearShore(p), "land on a course through water is cut");
                }
            }
        }

        /// <summary>The coast valley, with 500 km² of drainage flowing in where the valley leaves the grid upstream.</summary>
        internal sealed class UpstreamCoastValley : IGround, IUpstreamGround
        {
            private readonly double? wetAreaKm2;

            /// <param name="wetAreaKm2">The same drainage weighted by the rain over it, or null to leave that out.</param>
            public UpstreamCoastValley(double? wetAreaKm2 = null)
            {
                this.wetAreaKm2 = wetAreaKm2;
            }

            private readonly TilePlanningTests.CoastValley inner = new TilePlanningTests.CoastValley();

            public int SeaLevel => inner.SeaLevel;

            public int MapSizeX => inner.MapSizeX;

            public int MapSizeZ => inner.MapSizeZ;

            public bool Erodible => false;

            public GroundColumn At(int x, int z) => inner.At(x, z);

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
            }

            public bool StaysWet(int groundY, int rain) => true;

            public void FillErodibility(int x, int z, int surfaceY, System.Span<float> layers)
            {
            }

            public System.Collections.Generic.List<UpstreamInflow.Entry> FindInflow(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel)
            {
                // The valley runs east to the coast, so its upstream end is the grid's west edge.
                var list = new System.Collections.Generic.List<UpstreamInflow.Entry>();
                list.Add(new UpstreamInflow.Entry(originX, TilePlanningTests.ValleyZ, 500, wetAreaKm2));
                return list;
            }
        }
    }
}
