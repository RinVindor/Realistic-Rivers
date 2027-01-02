using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The land a world's settings ask for, and the name its files are kept under.</summary>
    public class LandOptionsTests
    {
        [Fact]
        public void LandIsKeptUnderTheNamesItAlwaysHad()
        {
            // As written by 0.9.65 for new worlds and for worlds locked in 0.9.31: another name would build all their land again.
            var world = new WorldRiverSettings { RegionalLand = false, CoastalRims = false, LevelShores = false, GentleHeights = false, BoldRanges = false };
            Assert.Equal("6dcrgtslebmafhioupw6", world.LandOptions(true, true, 1).Signature());
            Assert.Equal("6dcrgtslebmafhioupjw6", new WorldRiverSettings { CoastalRims = false, LevelShores = false, GentleHeights = false, BoldRanges = false }.LandOptions(true, true, 1).Signature());
            Assert.Equal("6dcrgtslebmafhioupjvw6", new WorldRiverSettings { LevelShores = false, GentleHeights = false, BoldRanges = false }.LandOptions(true, true, 1).Signature());
            var locked = new WorldRiverSettings { Version = 72 };
            WorldRiverSettings.Migrate(locked);
            Assert.Equal("6dcrgtslebmafhioupjvkw6", locked.LandOptions(true, true, 1).Signature());
            var old = new WorldRiverSettings { Version = 42 };
            WorldRiverSettings.Migrate(old);
            Assert.Equal("6dcrgtslw6", old.LandOptions(true, false, 1).Signature());
            Assert.Equal("1", new LandOptions().Signature());
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirGullies()
        {
            var old = new WorldRiverSettings { Version = 75 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.LandOptions(true, true, 1).SeamlessGullies);
            Assert.False(old.LandOptions(true, true, 1).GulliesEndAtWater);
            Assert.True(old.BoldRanges);

            // The simulated grids are the same, so both read the same files.
            LandOptions now = new WorldRiverSettings().LandOptions(true, true, 1);
            Assert.True(now.SeamlessGullies && now.GulliesEndAtWater);
            Assert.Equal(old.LandOptions(true, true, 1).Signature(), now.Signature());
        }

        [Fact]
        public void WorldsFromBeforeGulliesEndedAtWaterKeepTheirs()
        {
            var old = new WorldRiverSettings { Version = 76 };
            WorldRiverSettings.Migrate(old);
            LandOptions land = old.LandOptions(true, true, 1);
            Assert.True(land.SeamlessGullies);
            Assert.False(land.GulliesEndAtWater);
        }

        [Fact]
        public void WorldsFromBeforeDryLandWasSeamlessKeepTheirs()
        {
            var old = new WorldRiverSettings { Version = 79 };
            WorldRiverSettings.Migrate(old);
            LandOptions now = new WorldRiverSettings().LandOptions(true, true, 1);
            Assert.False(old.LandOptions(true, true, 1).SeamlessDryLand);
            Assert.True(now.SeamlessDryLand);

            // The simulated grids are the same, so both read the same files.
            Assert.Equal(old.LandOptions(true, true, 1).Signature(), now.Signature());
        }

        [Fact]
        public void WorldsFromBeforeMesasKeptOffGraniteKeepTheirs()
        {
            var old = new WorldRiverSettings { Version = 81 };
            WorldRiverSettings.Migrate(old);
            LandOptions now = new WorldRiverSettings().LandOptions(true, true, 1);
            Assert.False(old.LandOptions(true, true, 1).StepsOnBeds);
            Assert.True(now.StepsOnBeds);
            Assert.False(new WorldRiverSettings { PlateStrata = false }.LandOptions(true, true, 1).StepsOnBeds);

            // The simulated grids are the same, so both read the same files.
            Assert.Equal(old.LandOptions(true, true, 1).Signature(), now.Signature());
        }

        [Fact]
        public void OptionsThatNeedAnotherAreOffWithoutIt()
        {
            LandOptions flat = new WorldRiverSettings { Fjords = false, PlateRock = false, ValleyFloors = false }.LandOptions(true, true, 1);
            Assert.False(flat.GlacialForms || flat.ConfinedHangs || flat.SpareLowland || flat.Scarps || flat.Limestone || flat.Wetlands);
            Assert.Equal(0, new WorldRiverSettings { PlateCoasts = false }.LandOptions(false, false, 1).VolcanoAmount);
        }
    }
}
