using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Irregular bends and tidy courses beside shores (0.9.44).</summary>
    public class RiverShapeTests
    {
        [Fact]
        public void OldWorldsKeepTheirBends()
        {
            var old = new WorldRiverSettings { Version = 50 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.IrregularBends);
            Assert.False(old.TidyCourses);
            Assert.True(old.WholeRivers);
            var fresh = new WorldRiverSettings();
            Assert.True(fresh.IrregularBends);
            Assert.True(fresh.TidyCourses);
        }

        [Fact]
        public void IrregularBendsStillPlanTheValleyRiver()
        {
            RiverTile tile = TilePlanningTests.Plan(new TilePlanningTests.CoastValley());
            Assert.True(tile.ChainCount > 0);
        }

        [Fact]
        public void OnlyShortLandStretchesAreCut()
        {
            RiverTile tile = TilePlanningTests.Plan(new TilePlanningTests.CoastValley());
            tile.ShoreRunPoints = WorldRiverSettings.ShoreRunPoints;
            tile.ReachShore = false;
            tile.CutLandOnLakeCourse = true;
            tile.MaxCutLandPoints = 1;
            int cut = 0;
            for (int p = 0; p < tile.PointCount; p++)
            {
                if (tile.OnLakeCourse(p) && !tile.InWater(p) && tile.NearShore(p))
                {
                    cut++;
                    bool neighbourOnLand = (p > 0 && tile.OnLakeCourse(p - 1) && !tile.InWater(p - 1)) || (p + 1 < tile.PointCount && tile.OnLakeCourse(p + 1) && !tile.InWater(p + 1));
                    Assert.False(neighbourOnLand, "a cut stretch is at most one point long");
                }
            }
        }
    }
}
