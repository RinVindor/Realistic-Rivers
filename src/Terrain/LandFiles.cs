using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using RealisticRivers.Landscape;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// The files behind <see cref="LandCache"/>: one folder of simulated land per world, each file the exact numbers a
    /// build gave. Names nothing of the game, so the tests can use it.
    /// </summary>
    public sealed class LandFiles : LandscapeWorld.IGridStore
    {
        /// <summary>Changes whenever the simulation would build different land from the same settings, so old files are not used.</summary>
        public const int LandVersion = 1;

        /// <summary>File in each world's folder whose write time says when that world was last opened.</summary>
        public const string OpenedMark = "last-opened.txt";

        private const int Magic = 0x4C525252; // "RRRL"

        /// <summary>The kinds of file the mod puts in a world's folder; the clean-up deletes no others.</summary>
        private static readonly string[] OwnFiles = { "*.bin", "*.bin.*.tmp", OpenedMark };

        private readonly string folder;
        private readonly Action<string, string, Exception> warn;

        /// <param name="folder">The world's folder, made if it is not there.</param>
        /// <param name="warn">Told what was being done, with which file, when that failed.</param>
        public LandFiles(string folder, Action<string, string, Exception> warn)
        {
            this.folder = folder;
            this.warn = warn;
            Directory.CreateDirectory(folder);
        }

        /// <summary>Folder the files go in.</summary>
        public string Folder => folder;

        /// <summary>Notes that the world is open now, so the clean-up takes it for the newest.</summary>
        public void MarkOpened()
        {
            File.WriteAllText(Path.Combine(folder, OpenedMark), "This file's date is when the world was last opened. The land in this folder can be deleted: it is built again when needed.");
        }

        /// <summary>
        /// Deletes the land of the worlds opened longest ago until all of it together takes at most
        /// <paramref name="limitBytes"/>. Never the land in <paramref name="keep"/>, nor any file the mod did not put there.
        /// Returns the folders cleared and the bytes that freed.
        /// </summary>
        /// <param name="root">Folder that holds every world's folder.</param>
        public static (int Folders, long Bytes) CleanUp(string root, string keep, long limitBytes)
        {
            List<(string Folder, long Bytes, DateTime Opened)> worlds = Directory.GetDirectories(root)
                .Select(world => (Folder: world, Bytes: OwnFilesIn(world).Sum(file => file.Length), Opened: LastOpened(world)))
                .OrderBy(world => world.Opened)
                .ToList();
            long total = worlds.Sum(world => world.Bytes);
            string kept = Path.GetFullPath(keep);
            int cleared = 0;
            long freed = 0;
            foreach ((string world, long bytes, _) in worlds)
            {
                if (total - freed <= limitBytes)
                {
                    break;
                }

                if (Path.GetFullPath(world) == kept)
                {
                    continue;
                }

                foreach (FileInfo file in OwnFilesIn(world))
                {
                    file.Delete();
                }

                if (!Directory.EnumerateFileSystemEntries(world).Any())
                {
                    Directory.Delete(world);
                }

                cleared++;
                freed += bytes;
            }

            return (cleared, freed);
        }

        private static List<FileInfo> OwnFilesIn(string world)
        {
            var directory = new DirectoryInfo(world);
            return OwnFiles.SelectMany(pattern => directory.EnumerateFiles(pattern)).DistinctBy(file => file.FullName).ToList();
        }

        /// <summary>When a world was last opened; for folders from before that was noted, when land was last saved there.</summary>
        private static DateTime LastOpened(string world)
        {
            string mark = Path.Combine(world, OpenedMark);
            return File.Exists(mark)
                ? File.GetLastWriteTimeUtc(mark)
                : OwnFilesIn(world).Select(file => file.LastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        }

        public float[][] Load(string key, int length)
        {
            string path = Path.Combine(folder, key + ".bin");
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                using FileStream file = File.OpenRead(path);
                using var reader = new BinaryReader(file);
                if (reader.ReadInt32() != Magic || reader.ReadInt32() != LandVersion)
                {
                    return null;
                }

                int count = reader.ReadInt32();
                int stored = reader.ReadInt32();
                if (count < 1 || count > 8 || stored != length)
                {
                    return null;
                }

                using var inflate = new DeflateStream(file, CompressionMode.Decompress);
                var result = new float[count][];
                byte[] bytes = new byte[length * sizeof(float)];
                for (int a = 0; a < count; a++)
                {
                    inflate.ReadExactly(bytes);
                    result[a] = new float[length];
                    Buffer.BlockCopy(bytes, 0, result[a], 0, bytes.Length);
                }

                return result;
            }
            catch (Exception e)
            {
                warn("reading", key, e);
                return null;
            }
        }

        public void Save(string key, float[][] arrays)
        {
            string path = Path.Combine(folder, key + ".bin");
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                // The clean-up of another world's session may have removed the folder.
                Directory.CreateDirectory(folder);
                using (FileStream file = File.Create(temporary))
                {
                    using var writer = new BinaryWriter(file);
                    writer.Write(Magic);
                    writer.Write(LandVersion);
                    writer.Write(arrays.Length);
                    writer.Write(arrays[0].Length);
                    writer.Flush();
                    using var deflate = new DeflateStream(file, CompressionLevel.Fastest);
                    foreach (float[] array in arrays)
                    {
                        byte[] bytes = new byte[array.Length * sizeof(float)];
                        Buffer.BlockCopy(array, 0, bytes, 0, bytes.Length);
                        deflate.Write(bytes, 0, bytes.Length);
                    }
                }

                File.Move(temporary, path, true);
            }
            catch (Exception e)
            {
                warn("saving", key, e);
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                    // Left for the next start to overwrite.
                }
                catch (UnauthorizedAccessException)
                {
                    // Same.
                }
            }
        }
    }
}
