using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>What rivers and frost make of the ground (<see cref="Alluvium"/>, <see cref="FrozenGround"/>) on hand-made land.</summary>
    public class GroundLayerTests
    {
        private const int Seed = 4242;
        private const int Span = 3000;

        /// <summary>Land of one slope and climate, with a stream along z = 1500 and, when wanted, a range of granite in the west.</summary>
        private sealed class PlainLand : Wetlands.IWetlandGround, Alluvium.IAlluvialGround
        {
            public double Slope { get; init; }

            public double Fill { get; init; } = 3;

            public double Warmth { get; init; } = 14;

            public double AboveFloor { get; init; }

            public double StreamKm2 { get; init; } = 40;

            public bool Range { get; init; }

            public bool Lake { get; init; }

            public (double Height, bool Taken) Look(double x, double z)
            {
                return (5 + Wide(x, z), Lake);
            }

            public double Relief(double x, double z)
            {
                return AboveFloor;
            }

            public (double Distance, double AreaKm2) Stream(double x, double z)
            {
                return StreamKm2 > 0 ? (Math.Abs(z - Span / 2), StreamKm2) : (1e6, 0);
            }

            public double Ice(double x, double z)
            {
                return 0;
            }

            public double Sediment(double x, double z)
            {
                return Fill;
            }

            public double Wide(double x, double z)
            {
                return Slope * (Span - x) + (Range && x < 0 ? 60 : 0);
            }

            public RockLayers.Rock Rock(double x, double z)
            {
                return x < 0 ? RockLayers.Rock.Granite : RockLayers.Rock.Shale;
            }

            (double Rain, double Temperature) Wetlands.IWetlandGround.Climate(double x, double z)
            {
                return (170, Warmth);
            }
        }

        private static List<Alluvium.Column> Laid(PlainLand land, int toX = Span)
        {
            var alluvium = new Alluvium(Seed, new LowlandMap(land), land);
            return Columns(toX, alluvium.At);
        }

        private static List<FrozenGround.Column> Frozen(PlainLand land)
        {
            return Columns(Span, new FrozenGround(Seed, 1, new LowlandMap(land), land.Stream).At);
        }

        private static List<T> Columns<T>(int toX, Func<int, int, T> at)
        {
            var columns = new List<T>();
            for (int z = 0; z < Span; z += 7)
            {
                for (int x = 0; x < toX; x += 7)
                {
                    columns.Add(at(x, z));
                }
            }

            return columns;
        }

        [Fact]
        public void FloodplainsHoldSoilOverMudWithClayAndRichGroundInPlaces()
        {
            List<Alluvium.Column> plain = Laid(new PlainLand()).Where(c => c.Kind == Alluvium.Kind.Floodplain).ToList();
            Assert.True(plain.Count > 10000);

            // Floods leave their best soil beside the channel.
            List<Alluvium.Column> all = Laid(new PlainLand());
            int perRow = (Span + 6) / 7;
            double RichShare(int fromZ, int toZ)
            {
                return all.Skip(fromZ / 7 * perRow).Take((toZ - fromZ) / 7 * perRow).Average(c => c.Cover == Alluvium.Cover.RichSoil ? 1.0 : 0);
            }

            Assert.InRange(RichShare(1460, 1540), 0.3, 0.9);
            Assert.True(RichShare(1460, 1540) > 2 * RichShare(0, 1000));
            Assert.InRange(plain.Count(c => c.Clay.Thickness > 0) / (double)plain.Count, 0.01, 0.15);
            Assert.All(plain.Where(c => c.Cover != Alluvium.Cover.MuddyGravel), c => Assert.True(c.Soil >= 3 && c.Soil >= c.Clay.Depth + c.Clay.Thickness));
        }

        [Fact]
        public void EveryColumnOfAClayBedAgreesOnItsClay()
        {
            var land = new PlainLand();
            var alluvium = new Alluvium(Seed, new LowlandMap(land), land);
            var picks = new Dictionary<(int, int), float>();
            for (int z = 0; z < 800; z++)
            {
                for (int x = 0; x < 800; x++)
                {
                    Alluvium.Bed bed = alluvium.BedAt(x, z);
                    if (bed.Thickness > 0)
                    {
                        picks.TryAdd((bed.X, bed.Z), (float)bed.Pick);
                        Assert.Equal(picks[(bed.X, bed.Z)], (float)bed.Pick);
                    }
                }
            }

            Assert.InRange(picks.Count, 20, 100);
        }

        [Fact]
        public void FansHoldGravelOfTheRangeTheyComeFrom()
        {
            List<Alluvium.Column> fans = Laid(new PlainLand { Slope = 0.012, Range = true, AboveFloor = 9 }, 600).Where(c => c.Kind == Alluvium.Kind.Fan).ToList();
            Assert.True(fans.Count > 1000);
            Assert.All(fans, c => Assert.True(c.Gravel >= 3 && c.Gravel <= Alluvium.DeepestFan));
            Assert.InRange(fans.Count(c => c.Cover == Alluvium.Cover.Gravel) / (double)fans.Count, 0.15, 0.9);
            Assert.True(fans.Count(c => c.Rock == RockLayers.Rock.Granite) > 0.8 * fans.Count);
        }

        [Fact]
        public void NoRiverLaidGroundWithoutFillOrStreamOrInALake()
        {
            Assert.DoesNotContain(Laid(new PlainLand { Fill = 0, StreamKm2 = 0 }), c => c.Kind != Alluvium.Kind.None);
            Assert.DoesNotContain(Laid(new PlainLand { Lake = true }), c => c.Kind != Alluvium.Kind.None);
        }

        [Fact]
        public void GroundFreezesInPatchesAndWholeWhereItIsColder()
        {
            double Share(double warmth)
            {
                List<FrozenGround.Column> columns = Frozen(new PlainLand { Warmth = warmth });
                return columns.Count(c => c.Frozen > 0) / (double)columns.Count;
            }

            Assert.Equal(0, Share(5));
            double patches = Share(-1.5);
            Assert.InRange(patches, 0.1, 0.9);
            Assert.True(Share(-12) > 0.95 && Share(-12) > patches);
        }

        [Fact]
        public void IceLiesWithinTheFrozenGround()
        {
            List<FrozenGround.Column> columns = Frozen(new PlainLand { Warmth = -8 }).Where(c => c.Frozen > 0).ToList();
            Assert.Contains(columns, c => c.Ice > 0);
            Assert.All(columns, c => Assert.True(c.Thaw >= 1 && c.OverIce >= 0 && c.OverIce + c.Ice <= c.Frozen));
        }

        [Fact]
        public void PingosRiseFromLevelGroundAndOnlyInColdLowlands()
        {
            var cold = new PlainLand { Warmth = -6 };
            var frozen = new FrozenGround(Seed, 1, new LowlandMap(cold), cold.Stream);
            FrozenGround.Pingo pingo = frozen.NearestPingo(0, 0, 6000);
            Assert.NotNull(pingo);
            Assert.True(frozen.PingoAt(pingo.X + 0.6 * pingo.Radius, pingo.Z).Raise > 1);
            Assert.Equal(0, frozen.PingoAt(pingo.X + 1.5 * pingo.Radius, pingo.Z).Raise, 3);

            var mild = new PlainLand { Warmth = 2 };
            Assert.Null(new FrozenGround(Seed, 1, new LowlandMap(mild), mild.Stream).NearestPingo(0, 0, 6000));
        }

        [Fact]
        public void TheSeaStandsLowInNewWorldsOnly()
        {
            var old = new WorldRiverSettings { Version = 78, OwnTerrain = true };
            WorldRiverSettings.Migrate(old);
            Assert.Equal(165, old.SeaLevelFrom(165));
            Assert.False(old.StoryHeadroom);

            var own = new WorldRiverSettings { OwnTerrain = true };
            Assert.Equal(110, own.SeaLevelFrom(165));
            Assert.Equal(110, own.SeaLevelFrom(220));
            Assert.Equal(55, own.SeaLevelFrom(55));
            Assert.Equal(165, new WorldRiverSettings().SeaLevelFrom(165));
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirGround()
        {
            var old = new WorldRiverSettings { Version = 77 };
            WorldRiverSettings.Migrate(old);
            LandOptions before = old.LandOptions(true, true, 1);
            LandOptions now = new WorldRiverSettings().LandOptions(true, true, 1);
            Assert.False(before.RiverSoils || before.Permafrost);
            Assert.True(now.RiverSoils && now.Permafrost);

            // The simulated grids are the same, so both read the same files.
            Assert.Equal(before.Signature(), now.Signature());
        }
    }
}
