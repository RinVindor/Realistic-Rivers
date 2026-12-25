using System;
using System.Collections.Generic;
using System.IO;
using RealisticRivers.Terrain;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The simulated land kept on disk: what is saved comes back exactly, damage is noticed, and old worlds are cleared.</summary>
    public sealed class LandFilesTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "rr-land-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> warnings = new List<string>();

        public void Dispose()
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void SavedLandComesBackExactly()
        {
            LandFiles files = World("a");
            float[][] land = { new[] { 1.5f, -0f, float.Epsilon, 1e30f }, new[] { 0.1f, 0.2f, 0.3f, -4f } };
            files.Save("tile_1_2", land);
            Assert.Equal(land, files.Load("tile_1_2", 4));
            Assert.Null(files.Load("tile_9_9", 4));
            Assert.Empty(warnings);
        }

        [Fact]
        public void LandOfAnotherSizeOrFormatIsNotUsed()
        {
            LandFiles files = World("a");
            files.Save("tile", new[] { new float[4] });
            Assert.Null(files.Load("tile", 5));
            File.WriteAllBytes(Path.Combine(files.Folder, "old.bin"), new byte[64]);
            Assert.Null(files.Load("old", 4));
        }

        [Fact]
        public void ACutOffFileIsReportedAndBuiltAgain()
        {
            LandFiles files = World("a");
            var land = new float[1000];
            for (int i = 0; i < land.Length; i++)
            {
                land[i] = MathF.Sin(i);
            }

            files.Save("tile", new[] { land });
            string path = Path.Combine(files.Folder, "tile.bin");
            byte[] bytes = File.ReadAllBytes(path);
            File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
            Assert.Null(files.Load("tile", land.Length));
            Assert.Single(warnings);
            files.Save("tile", new[] { land });
            Assert.Equal(land, files.Load("tile", land.Length)[0]);
        }

        [Fact]
        public void TheLongestUnusedWorldsAreClearedFirstAndOnlyDownToTheLimit()
        {
            LandFiles oldest = Filled("oldest", 3);
            LandFiles middle = Filled("middle", 2);
            LandFiles newest = Filled("newest", 1);
            LandFiles current = Filled("current", 4);
            long each = Size(middle);
            (int folders, long bytes) = LandFiles.CleanUp(root, current.Folder, 3 * each + each / 2);
            Assert.Equal(1, folders);
            Assert.InRange(bytes, 1, 2 * each);
            Assert.False(Directory.Exists(oldest.Folder));
            Assert.True(Directory.Exists(middle.Folder));
            Assert.True(Directory.Exists(newest.Folder));
            Assert.True(Directory.Exists(current.Folder), "the open world is kept, however long ago it was opened before");
        }

        [Fact]
        public void TheOpenWorldAndFilesOfOthersAreNeverDeleted()
        {
            LandFiles current = Filled("current", 1);
            LandFiles other = Filled("other", 2);
            string note = Path.Combine(other.Folder, "my notes.txt");
            File.WriteAllText(note, "keep");
            LandFiles.CleanUp(root, current.Folder, 0);
            Assert.NotNull(current.Load("tile", 1000));
            Assert.Equal("keep", File.ReadAllText(note));
            Assert.Null(other.Load("tile", 1000));
        }

        [Fact]
        public void AFolderClearedWhileInUseIsMadeAgain()
        {
            LandFiles files = Filled("a", 1);
            LandFiles current = Filled("b", 0);
            LandFiles.CleanUp(root, current.Folder, 0);
            Assert.False(Directory.Exists(files.Folder));
            files.Save("tile", new[] { new float[4] });
            Assert.NotNull(files.Load("tile", 4));
            Assert.Empty(warnings);
        }

        private LandFiles World(string name)
        {
            return new LandFiles(Path.Combine(root, name), (doing, key, error) => warnings.Add($"{doing} {key}: {error.Message}"));
        }

        /// <summary>A world with some land in it, last opened this many days ago.</summary>
        private LandFiles Filled(string name, int daysAgo)
        {
            LandFiles files = World(name);
            files.Save("tile", new[] { new float[1000] });
            files.MarkOpened();
            File.SetLastWriteTimeUtc(Path.Combine(files.Folder, LandFiles.OpenedMark), DateTime.UtcNow.AddDays(-daysAgo));
            return files;
        }

        private static long Size(LandFiles files)
        {
            long total = 0;
            foreach (string file in Directory.GetFiles(files.Folder))
            {
                total += new FileInfo(file).Length;
            }

            return total;
        }
    }
}
