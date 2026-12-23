using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>What a planned river does to one block column, decided without the game.</summary>
    public class ColumnOutcomeTests
    {
        private const int SeaLevel = 110;
        private const int TopY = 254;

        private static ColumnRules Rules(bool openSeaMouths = true, bool waterfalls = true, bool vanillaWater = false, bool hillStreams = false, bool bankedLakes = false, bool openIntoWater = true, bool openLakeMouths = false, bool raisedLakes = false)
        {
            return new ColumnRules
            {
                SeaLevel = SeaLevel,
                TopY = TopY,
                Seed = 12345,
                PondBanks = true,
                FillPonds = true,
                FeatheredFill = true,
                Waterfalls = waterfalls,
                MarshFlow = true,
                BankedLakes = bankedLakes,
                RaisedLakes = raisedLakes,
                OpenSeaMouths = openSeaMouths,
                OpenIntoWater = openIntoWater,
                OpenLakeMouths = openLakeMouths,
                VanillaWater = vanillaWater,
                HillStreams = hillStreams,
            };
        }

        private static ColumnRead Read(int groundY, int rainY = -1, bool salt = false, bool freezes = false, int x = 100, int z = 200)
        {
            return new ColumnRead
            {
                X = x,
                Z = z,
                GroundY = groundY,
                RainY = rainY < 0 ? groundY : rainY,
                SaltAtSeaLevel = salt,
                FreezesAt = _ => freezes,
            };
        }

        /// <summary>A flowing river whose centre line is <paramref name="distance"/> blocks away, 6 blocks wide and 3 deep.</summary>
        private static RiverColumn River(double distance = 0, int waterY = 120, bool inLake = false)
        {
            return new RiverColumn
            {
                Found = true,
                Distance = distance,
                HalfWidth = 3,
                WaterY = waterY,
                Depth = 3,
                InLake = inLake,
                FlowX = 1,
                FlowZ = 0,
            };
        }

        private static ColumnOutcome Decide(ColumnRead read, RiverColumn river, double slope = 0.001, bool fillHere = false, ColumnRules? rules = null)
        {
            return ColumnOutcome.Decide(read, river, slope, fillHere, rules ?? Rules());
        }

        [Fact]
        public void NoRiverLeavesTheColumnAlone()
        {
            ColumnOutcome outcome = Decide(Read(130), new RiverColumn());

            Assert.Equal(ColumnChange.None, outcome.Change);
            Assert.Equal(130, outcome.SolidTop);
            Assert.Equal(-1, outcome.WaterTop);
            Assert.False(outcome.Reshape);
        }

        [Fact]
        public void AChannelIsCutToItsBedAndFilledToItsWater()
        {
            ColumnOutcome outcome = Decide(Read(130), River());

            Assert.Equal(ColumnChange.Carve, outcome.Change);
            Assert.Equal(ChannelShape.BedTop(0, 3, 120, 3), outcome.SolidTop);
            Assert.Equal(120, outcome.WaterTop);
            Assert.Equal(WaterKind.Calm, outcome.Water);
            Assert.True(outcome.Reshape && outcome.DressBed && outcome.LayTop);
            Assert.False(outcome.Sunken, "a bed above sea level is not put back after the soil pass");
        }

        [Fact]
        public void SteepReachesAreRapidAndUnknownFlowIsStill()
        {
            Assert.Equal(WaterKind.Rapid, Decide(Read(130), River(), slope: ColumnOutcome.RapidsSlope).Water);
            RiverColumn noFlow = River();
            noFlow.FlowX = 0;
            Assert.Equal(WaterKind.Still, Decide(Read(130), noFlow).Water);
            Assert.Equal(WaterKind.VanillaStill, Decide(Read(130), River(), rules: Rules(vanillaWater: true)).Water);
        }

        [Fact]
        public void BanksAreCutBackBesideTheChannel()
        {
            ColumnOutcome outcome = Decide(Read(140), River(distance: 3 + 10));

            Assert.Equal(ColumnChange.Carve, outcome.Change);
            Assert.True(outcome.SolidTop < 140, "the valley side is cut back");
            Assert.Equal(-1, outcome.WaterTop);
            Assert.False(outcome.DressBed);
            Assert.Equal(WaterKind.None, outcome.Water);
        }

        [Fact]
        public void NothingIsLaidOverSaltWater()
        {
            ColumnOutcome outcome = Decide(Read(SeaLevel - 10, salt: true), River(waterY: SeaLevel - 1));

            Assert.Equal(ColumnChange.None, outcome.Change);
            Assert.False(outcome.Reshape);
            Assert.Equal(-1, outcome.WaterTop);
        }

        [Fact]
        public void SaltWaterIsOnlyCheckedBelowSeaLevelWithOpenMouths()
        {
            Assert.True(ColumnOutcome.NeedsSeaCheck(SeaLevel - 2, Rules()));
            Assert.False(ColumnOutcome.NeedsSeaCheck(SeaLevel - 1, Rules()));
            Assert.False(ColumnOutcome.NeedsSeaCheck(SeaLevel - 10, Rules(openSeaMouths: false)));
        }

        [Fact]
        public void AChannelColumnUnderAPondKeepsItsWater()
        {
            ColumnOutcome outcome = Decide(Read(SeaLevel - 2), River(waterY: SeaLevel - 1));

            Assert.Equal(ColumnChange.KeepPond, outcome.Change);
            Assert.Equal(SeaLevel - 1, outcome.WaterTop);
            Assert.True(outcome.Sunken, "the water is put back after vanilla's soil pass");
            Assert.True(outcome.Reshape, "a pond on the river's course has its floor cut to the channel");
            Assert.True(outcome.SolidTop <= SeaLevel - 2);
            Assert.True(outcome.DressBed);
            Assert.False(outcome.LayTop);
        }

        [Fact]
        public void ALakeOnTheCourseIsNotCut()
        {
            ColumnOutcome outcome = Decide(Read(SeaLevel - 5), River(waterY: SeaLevel - 1, inLake: true));

            Assert.Equal(ColumnChange.KeepPond, outcome.Change);
            Assert.Equal(WaterKind.Still, outcome.Water);
            Assert.Equal(SeaLevel - 5, outcome.SolidTop);
            Assert.False(outcome.Reshape);
            Assert.True(outcome.Sunken);
        }

        [Fact]
        public void ASmallPondBesideTheRiverIsFilledLevelWithItsWater()
        {
            ColumnOutcome outcome = Decide(Read(SeaLevel - 4), River(distance: 3 + 20, waterY: 115), fillHere: true, rules: Rules(openIntoWater: false));

            Assert.Equal(ColumnChange.Carve, outcome.Change);
            Assert.Equal(115, outcome.SolidTop);
            Assert.Equal(-1, outcome.WaterTop);
        }

        [Fact]
        public void ColdWaterFreezesOnTop()
        {
            Assert.True(Decide(Read(130, freezes: true), River()).IceOnTop);
            Assert.False(Decide(Read(130, freezes: false), River()).IceOnTop);
            Assert.True(Decide(Read(SeaLevel - 2, freezes: true), River(waterY: SeaLevel - 1)).IceOnTop);
        }

        [Fact]
        public void AnOwnLandLakeBesideTheRiverIsBankedToItsSurface()
        {
            ColumnOutcome outcome = Decide(Read(120, rainY: 124), River(distance: 3 + 10, waterY: 118), rules: Rules(bankedLakes: true));

            Assert.Equal(ColumnChange.LakeBank, outcome.Change);
            Assert.Equal(124, outcome.SolidTop);
            Assert.Equal(-1, outcome.WaterTop);
            Assert.True(outcome.Reshape);
        }

        [Fact]
        public void BouldersNeedDeepEnoughWaterInHillStreams()
        {
            // Find a rapid column that gets a boulder, then check a one-block-deep stream keeps its water with hill streams.
            int x = 0;
            while (!ColumnOutcome.HasBoulder(12345, x, 0, 0.1))
            {
                x++;
            }

            var shallow = new RiverColumn { Found = true, Distance = 2.9, HalfWidth = 3, WaterY = 120, Depth = 1, FlowX = 1 };
            ColumnOutcome plain = Decide(Read(130, x: x, z: 0), shallow, slope: 0.1);
            ColumnOutcome hill = Decide(Read(130, x: x, z: 0), shallow, slope: 0.1, rules: Rules(hillStreams: true));

            Assert.Equal(plain.SolidTop + 1, plain.WaterTop);
            Assert.True(plain.BoulderSpot);
            Assert.False(hill.BoulderSpot);
            Assert.False(ColumnOutcome.HasBoulder(12345, x, 0, ColumnOutcome.RapidsSlope / 2), "gentle reaches have no boulders");
        }

        [Fact]
        public void AWaterfallHangsOnlyBelowAStepOfTwoOrMore()
        {
            ColumnOutcome outcome = Decide(Read(130), River());
            Assert.True(outcome.MayFall);

            Assert.Equal(-1, outcome.WithFall(outcome.WaterTop + 1, TopY).FallTo);
            Assert.Equal(outcome.WaterTop + 4, outcome.WithFall(outcome.WaterTop + 4, TopY).FallTo);
            Assert.Equal(TopY, outcome.WithFall(TopY + 10, TopY).FallTo);
        }

        [Fact]
        public void NoWaterfallsWithoutTheSettingOrInVanillaWaterOrLakes()
        {
            Assert.False(Decide(Read(130), River(), rules: Rules(waterfalls: false)).MayFall);
            Assert.False(Decide(Read(130), River(), rules: Rules(vanillaWater: true)).MayFall);
            Assert.False(Decide(Read(130), River(inLake: true)).MayFall);
            Assert.Equal(-1, Decide(Read(130), River(), rules: Rules(waterfalls: false)).WithFall(200, TopY).FallTo);
        }

        /// <summary>A river on its course through a lake, close to where it enters the water, 4 blocks beside its channel.</summary>
        private static RiverColumn BesideTheChannelNearTheLakeShore()
        {
            RiverColumn river = River(distance: 3 + 2, waterY: SeaLevel - 1, inLake: true);
            river.JoinsWater = true;
            river.NearShore = true;
            return river;
        }

        [Fact]
        public void NoBanksAreBuiltInALakeWhereTheRiverOpensIntoIt()
        {
            ColumnOutcome outcome = Decide(Read(SeaLevel - 3), BesideTheChannelNearTheLakeShore());

            Assert.Equal(ColumnChange.None, outcome.Change);
            Assert.Equal(SeaLevel - 3, outcome.SolidTop);
        }

        [Fact]
        public void WorldsLockedBeforeOpenIntoWaterKeepTheirBanks()
        {
            ColumnOutcome outcome = Decide(Read(SeaLevel - 3), BesideTheChannelNearTheLakeShore(), rules: Rules(openIntoWater: false));

            Assert.Equal(ColumnChange.Carve, outcome.Change);
            Assert.Equal(SeaLevel - 1, outcome.SolidTop);
        }

        [Fact]
        public void WorldsLockedWithOpenLakeMouthsOnlyKeepBanksOnlyAwayFromLakeShallows()
        {
            ColumnRules version32 = Rules(openIntoWater: false, openLakeMouths: true);
            ColumnOutcome shallows = Decide(Read(SeaLevel - 3), BesideTheChannelNearTheLakeShore(), rules: version32);
            ColumnOutcome pond = Decide(Read(SeaLevel - 3), River(distance: 3 + 2, waterY: SeaLevel - 1), rules: version32);

            Assert.Equal(ColumnChange.None, shallows.Change);
            Assert.Equal(SeaLevel - 1, pond.SolidTop);
        }

        [Fact]
        public void NoBanksAreBuiltInAPondTheRiverRunsBeside()
        {
            ColumnOutcome outcome = Decide(Read(SeaLevel - 3), River(distance: 3 + 2, waterY: SeaLevel - 1));

            Assert.Equal(ColumnChange.None, outcome.Change);
        }

        [Fact]
        public void TheChannelStillRunsOnAcrossTheLakeShallows()
        {
            RiverColumn river = BesideTheChannelNearTheLakeShore();
            river.Distance = 0;
            ColumnOutcome outcome = Decide(Read(SeaLevel - 3), river);

            Assert.Equal(ColumnChange.KeepPond, outcome.Change);
            Assert.Equal(WaterKind.Calm, outcome.Water);
            Assert.True(outcome.Sunken);
        }

        [Fact]
        public void EveryChannelColumnBelowSeaLevelOfAPlannedTileHoldsWater()
        {
            RiverTile tile = TilePlanningTests.Plan(new TilePlanningTests.CoastValley());
            ColumnRules rules = Rules();
            int checkedColumns = 0;
            for (int z = 0; z < tile.Size; z += 7)
            {
                for (int x = 0; x < tile.Size; x += 7)
                {
                    RiverColumn river = tile.Query(x, z);
                    if (!river.InChannel)
                    {
                        continue;
                    }

                    ColumnOutcome fresh = ColumnOutcome.At(tile, Read(SeaLevel - 3, x: x, z: z), rules);
                    Assert.True(fresh.WaterTop >= SeaLevel - 1, $"channel column {x}, {z} below sea level holds no water");
                    Assert.NotEqual(WaterKind.None, fresh.Water);
                    Assert.True(fresh.Sunken, $"channel column {x}, {z} below sea level is not put back after the soil pass");

                    ColumnOutcome sea = ColumnOutcome.At(tile, Read(SeaLevel - 3, salt: true, x: x, z: z), rules);
                    Assert.Equal(ColumnChange.None, sea.Change);
                    checkedColumns++;
                }
            }

            Assert.True(checkedColumns > 20, $"only {checkedColumns} channel columns found");
        }

        [Fact]
        public void RaisedLakeTheRiverMeetsAtItsLevelStays()
        {
            // A lake above sea level, its floor at 125 and its surface at 130; the river's water reaches it at 130.
            ColumnRead lake = Read(125, rainY: 130);
            ColumnRules rules = Rules(bankedLakes: true, raisedLakes: true);

            ColumnOutcome inChannel = Decide(lake, River(distance: 0, waterY: 130), rules: rules);
            ColumnOutcome beside = Decide(lake, River(distance: 6, waterY: 131), rules: rules);

            Assert.Equal(ColumnChange.None, inChannel.Change);
            Assert.False(inChannel.Reshape);
            Assert.Equal(ColumnChange.None, beside.Change);
            Assert.False(beside.Reshape);
        }

        [Fact]
        public void RaisedLakeAboveTheRiverIsStillBanked()
        {
            // The river runs 8 blocks below a perched lake beside it: the lake's edge on the bank is filled as before.
            ColumnOutcome outcome = Decide(Read(125, rainY: 130), River(distance: 6, waterY: 122), rules: Rules(bankedLakes: true, raisedLakes: true));

            Assert.Equal(ColumnChange.LakeBank, outcome.Change);
            Assert.Equal(130, outcome.SolidTop);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(6)]
        public void ARiverPlannedUnderALakeLeavesTheLakeAlone(double distance)
        {
            // The lake's floor at 160 and its surface at 200; the river's course lies under it, its water at 130.
            ColumnRules rules = Rules(bankedLakes: true, raisedLakes: true);
            RiverColumn river = River(distance: distance, waterY: 130);
            river.UnderLake = true;

            Assert.NotEqual(ColumnChange.None, Decide(Read(160, rainY: 200), river, rules: rules).Change);

            rules.WholeLakes = true;
            Assert.Equal(ColumnChange.None, Decide(Read(160, rainY: 200), river, rules: rules).Change);

            // Dry land beside it is still cut.
            Assert.Equal(ColumnChange.Carve, Decide(Read(160), river, rules: rules).Change);
        }

        [Fact]
        public void AChannelClippingAHigherLakeTakesItsWaterAway()
        {
            ColumnRules rules = Rules(bankedLakes: true, raisedLakes: true);
            Assert.Equal(-1, Decide(Read(125, rainY: 130), River(waterY: 122), rules: rules).ClearTo);

            rules.WholeLakes = true;
            ColumnOutcome outcome = Decide(Read(125, rainY: 130), River(waterY: 122), rules: rules);
            Assert.Equal(ColumnChange.Carve, outcome.Change);
            Assert.Equal(122, outcome.WaterTop);
            Assert.Equal(130, outcome.ClearTo);
            Assert.Equal(-1, Decide(Read(125), River(waterY: 122), rules: rules).ClearTo);
        }

        [Fact]
        public void WorldsWithoutRaisedLakesBankTheirLakes()
        {
            ColumnOutcome outcome = Decide(Read(125, rainY: 130), River(distance: 6, waterY: 130), rules: Rules(bankedLakes: true));

            Assert.Equal(ColumnChange.LakeBank, outcome.Change);
        }
    }
}
