using System;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Gullies and saddles cut into high ranges.</summary>
    public class GulliesTests
    {
        private const double Room = 211;

        private static double Fit(double height)
        {
            return Relief.Fit(height, true, 384, 165, true, true);
        }

        /// <summary>A range along the z axis, 100 simulated blocks high and sloping 1 in 10 to both sides.</summary>
        private static double Ridge(double x, double z)
        {
            return Math.Max(0, 100 - 0.1 * Math.Abs(x));
        }

        [Fact]
        public void HillsAndValleyFloorsAreLeftAsTheyAre()
        {
            using var gullies = new Gullies(7, Room, Ridge, Fit);
            Assert.Equal(0, gullies.CutAt(750, 40, 25, Fit(25), ValleyNetwork.OpenRelief));
            Assert.Equal(0, gullies.CutAt(300, 40, 70, Fit(70), 0));
        }

        [Fact]
        public void FlanksAreCutButNeverBelowTheHillsAtTheirFoot()
        {
            using var gullies = new Gullies(7, Room, Ridge, Fit);
            double deepest = 0;
            double least = double.MaxValue;
            for (int z = 0; z < 2000; z += 10)
            {
                for (int x = 100; x < 680; x += 20)
                {
                    double ground = Ridge(x, z);
                    double cut = gullies.CutAt(x, z, ground, Fit(ground), ValleyNetwork.OpenRelief);
                    Assert.True(cut >= 0);
                    Assert.True(Fit(ground) - cut >= Fit(Relief.GentleFull) - 1e-9);
                    deepest = Math.Max(deepest, cut);
                    least = Math.Min(least, cut);
                }
            }

            Assert.InRange(deepest, 25, 90);
            Assert.True(least < 4);
        }

        [Fact]
        public void TheCutDependsOnThePlaceAloneNotOnWhatWasReadBefore()
        {
            using var one = new Gullies(7, Room, Ridge, Fit);
            using var other = new Gullies(7, Room, Ridge, Fit);
            for (int x = -90000; x < 90000; x += 700)
            {
                one.CutAt(x, x, 80, Fit(80), ValleyNetwork.OpenRelief);
            }

            for (int x = -500; x < 500; x += 13)
            {
                double ground = Ridge(x, 77);
                Assert.Equal(other.CutAt(x, 77, ground, Fit(ground), ValleyNetwork.OpenRelief), one.CutAt(x, 77, ground, Fit(ground), ValleyNetwork.OpenRelief));
            }
        }
    }
}
