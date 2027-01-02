using System;
using System.IO;
using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class MapPageTests
    {
        [Fact]
        public void ShowsWhatWasDrawnAndNothingElse()
        {
            MapPage page = new MapPage();
            Assert.True(page.Empty);

            Assert.True(page.SetTile(3, 31, Tile(7)));
            Assert.False(page.SetTile(3, 31, Tile(7)));
            Assert.True(page.SetTile(3, 31, Tile(8)));

            Assert.True(page.IsDrawn(3, 31));
            Assert.False(page.IsDrawn(31, 3));
            Assert.Equal(Tile(8)[33], page.Full[(((31 * 32) + 1) * MapPage.Size) + (3 * 32) + 1]);
            Assert.Equal(1024, page.Full.Count(pixel => pixel != 0));
            Assert.Equal(64, page.Small.Count(pixel => pixel != 0));
        }

        [Fact]
        public void SmallPictureIsTheAverageColour()
        {
            MapPage page = new MapPage();
            int[] tile = new int[1024];
            for (int i = 0; i < tile.Length; i++)
            {
                tile[i] = Colour(i % 2 == 0 ? 10 : 20);
            }

            page.SetTile(0, 0, tile);
            Assert.Equal(Colour(15), page.Small[0]);
        }

        [Fact]
        public void PicturesUsedAgainStartEmpty()
        {
            MapPage first = new MapPage();
            first.SetTile(0, 0, Tile(1));
            first.Release();
            Assert.False(first.Writable);
            Assert.Throws<InvalidOperationException>(() => first.SetTile(0, 0, Tile(1)));

            MapPage second = new MapPage();
            second.SetTile(5, 5, Tile(1));
            Assert.Equal(0, second.Full[0]);
            Assert.Equal(0, second.Small[0]);
        }

        [Fact]
        public void ComesBackFromDiskTheSame()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".page");
            try
            {
                MapPage page = new MapPage();
                page.SetTile(0, 0, Tile(1));
                page.SetTile(31, 31, Tile(2));
                MapPageFile.Write(path, page);

                MapPage full = MapPageFile.Read(path, true);
                Assert.Equal(page.Drawn, full.Drawn);
                Assert.Equal(page.Full, full.Full);
                Assert.Equal(page.Small, full.Small);

                MapPage small = MapPageFile.Read(path, false);
                Assert.Null(small.Full);
                Assert.Equal(page.Small, small.Small);

                File.WriteAllBytes(path, File.ReadAllBytes(path)[..400]);
                Assert.Null(MapPageFile.Read(path, true));
                File.Delete(path);
                Assert.Null(MapPageFile.Read(path, true));
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static int Colour(int value)
        {
            return (255 << 24) | (value << 16) | (value << 8) | value;
        }

        private static int[] Tile(int seed)
        {
            return Enumerable.Range(0, 1024).Select(i => Colour((i + seed) % 200)).ToArray();
        }
    }
}
