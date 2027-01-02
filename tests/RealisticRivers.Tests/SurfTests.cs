using System;
using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Waves foam where the sea meets land, come in towards it, and leave pools and inlets alone.</summary>
    public class SurfTests
    {
        private readonly struct Coast : IShoreCells
        {
            private readonly Func<int, int, ShoreCell> cells;

            public Coast(Func<int, int, ShoreCell> cells)
            {
                this.cells = cells;
            }

            public ShoreCell At(int dx, int dz)
            {
                return cells(dx, dz);
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void AStraightBeachIsFoundWithItsDirection(int distance)
        {
            ShoreSide shore = Surf.FindShore(new Coast((dx, dz) => dx >= distance ? ShoreCell.Beach : ShoreCell.Water));
            Assert.Equal(distance, shore.Distance);
            Assert.Equal(1, shore.TowardsX, 6);
            Assert.Equal(0, shore.TowardsZ, 6);
            Assert.False(shore.Cliff);
        }

        [Fact]
        public void OpenSeaHasNoShore()
        {
            Assert.False(Surf.FindShore(new Coast((dx, dz) => ShoreCell.Water)).Found);
            Assert.False(Surf.FindShore(new Coast((dx, dz) => dx > Surf.Reach ? ShoreCell.Cliff : ShoreCell.Water)).Found);
        }

        [Fact]
        public void ACliffIsTold()
        {
            Assert.True(Surf.FindShore(new Coast((dx, dz) => dz <= -1 ? ShoreCell.Cliff : ShoreCell.Water)).Cliff);
        }

        [Fact]
        public void NarrowWaterHasNoWaves()
        {
            Coast channel = new Coast((dx, dz) => Math.Abs(dx) >= 1 ? ShoreCell.Beach : ShoreCell.Water);
            Assert.False(Surf.FindShore(channel).Found);

            Coast pool = new Coast((dx, dz) => dx >= 1 || dx <= -5 ? ShoreCell.Beach : ShoreCell.Water);
            Assert.Equal(0, Surf.Openness(pool, Surf.FindShore(pool)));

            Coast sea = new Coast((dx, dz) => dx >= 1 ? ShoreCell.Beach : ShoreCell.Water);
            Assert.Equal(1, Surf.Openness(sea, Surf.FindShore(sea)));
        }

        [Fact]
        public void WavesComeInTowardsTheShoreAndPause()
        {
            double[] times = Enumerable.Range(0, 7000).Select(i => i / 100.0).ToArray();
            double[] near = times.Select(t => Surf.Wave(t, 100, 200, 1, Surf.SeaPeriod)).ToArray();
            double[] far = times.Select(t => Surf.Wave(t, 100, 200, 3, Surf.SeaPeriod)).ToArray();
            Assert.InRange(near.Count(wave => wave == 0) / (double)near.Length, 0.5, 0.8);
            Assert.All(near, wave => Assert.InRange(wave, 0, 1));

            // The same wave, 1.4 seconds earlier two blocks farther out.
            int earlier = (int)Math.Round(0.2 * Surf.SeaPeriod * 100);
            for (int i = earlier; i < near.Length; i++)
            {
                Assert.Equal(near[i], far[i - earlier], 6);
            }
        }
    }
}
