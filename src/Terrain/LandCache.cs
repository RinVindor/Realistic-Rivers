using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using RealisticRivers.Landscape;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// Keeps the simulated land's built windows and tiles on disk, one folder per world, so a world opened again
    /// reads them back in a fraction of a second instead of simulating them again. Files hold the exact numbers a
    /// build gives, so loaded and rebuilt land always match. Deleting the folder is safe: the land is rebuilt.
    /// </summary>
    public sealed class LandCache : LandscapeWorld.IGridStore
    {
        /// <summary>Changes whenever the simulation would build different land from the same settings, so old files are not used.</summary>
        public const int LandVersion = 1;

        private const int Magic = 0x4C525252; // "RRRL"

        private readonly ICoreServerAPI sapi;
        private readonly string folder;
        private int failuresLogged;

        private LandCache(ICoreServerAPI sapi, string folder)
        {
            this.sapi = sapi;
            this.folder = folder;
        }

        /// <summary>Folder the files go in.</summary>
        public string Folder => folder;

        /// <summary>The cache for this world's land, or null if its folder cannot be made.</summary>
        public static LandCache For(ICoreServerAPI sapi, int seed, double landformScale, int pace, bool dryLand, bool plateCoasts, bool plateRock = false, bool glaciers = false, bool stretchedIce = false, bool sediment = false, bool lakes = false, int widePace = 1, bool deepLakes = false, bool lakeBowls = false, bool glacialForms = false, bool arid = false, bool scarps = false, bool confinedHangs = false, bool spareLowland = false, bool landRain = false)
        {
            try
            {
                string world = sapi.WorldManager.SaveGame.SavegameIdentifier ?? "world";
                foreach (char bad in Path.GetInvalidFileNameChars())
                {
                    world = world.Replace(bad, '_');
                }

                string signature = $"{seed}_{landformScale:0.###}_{pace}{(dryLand ? "d" : string.Empty)}{(plateCoasts ? "c" : string.Empty)}{(plateRock ? "r" : string.Empty)}{(glaciers ? "g" : string.Empty)}{(stretchedIce ? "t" : string.Empty)}{(sediment ? "s" : string.Empty)}{(lakes ? "l" : string.Empty)}{(deepLakes ? "e" : string.Empty)}{(lakeBowls ? "b" : string.Empty)}{(glacialForms ? "m" : string.Empty)}{(arid ? "a" : string.Empty)}{(scarps ? "f" : string.Empty)}{(confinedHangs ? "h" : string.Empty)}{(spareLowland ? "i" : string.Empty)}{(landRain ? "o" : string.Empty)}{(widePace > 1 ? $"w{widePace}" : string.Empty)}_v{LandVersion}".Replace(',', '.');
                string folder = Path.Combine(sapi.GetOrCreateDataPath(Commands.RiversCommands.DataFolder), "Land", world + "_" + signature);
                Directory.CreateDirectory(folder);
                return new LandCache(sapi, folder);
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[realisticrivers] Simulated land will not be kept between sessions: {0}", e.Message);
                return null;
            }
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
                Report("reading", key, e);
                return null;
            }
        }

        public void Save(string key, float[][] arrays)
        {
            string path = Path.Combine(folder, key + ".bin");
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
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
                Report("saving", key, e);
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

        private void Report(string doing, string key, Exception e)
        {
            if (Interlocked.Increment(ref failuresLogged) <= 3)
            {
                sapi.Logger.Warning("[realisticrivers] Simulated land cache: {0} {1} failed: {2}", doing, key, e.Message);
            }
        }
    }
}
