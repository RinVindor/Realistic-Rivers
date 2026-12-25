using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Landscape;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// Keeps the simulated land's built windows and tiles on disk, one folder per world, so a world opened again
    /// reads them back in a fraction of a second instead of simulating them again (see <see cref="LandFiles"/>). Loaded and
    /// rebuilt land always match, so deleting a folder is safe; the longest unused ones are cleared beyond a size limit.
    /// </summary>
    public sealed class LandCache : LandscapeWorld.IGridStore
    {
        private readonly ICoreServerAPI sapi;
        private readonly LandFiles files;
        private int failuresLogged;
        private const long BytesPerMegabyte = 1024 * 1024;

        private LandCache(ICoreServerAPI sapi, string folder)
        {
            this.sapi = sapi;
            files = new LandFiles(folder, Report);
        }

        /// <summary>Folder the files go in.</summary>
        public string Folder => files.Folder;

        /// <summary>The cache for this world's land, or null if its folder cannot be made.</summary>
        public static LandCache For(ICoreServerAPI sapi, int limitMegabytes, int seed, double landformScale, int pace, bool dryLand, bool plateCoasts, bool plateRock = false, bool glaciers = false, bool stretchedIce = false, bool sediment = false, bool lakes = false, int widePace = 1, bool deepLakes = false, bool lakeBowls = false, bool glacialForms = false, bool arid = false, bool scarps = false, bool confinedHangs = false, bool spareLowland = false, bool landRain = false, bool roundLakes = false, bool uplands = false, bool regional = false)
        {
            try
            {
                string world = sapi.WorldManager.SaveGame.SavegameIdentifier ?? "world";
                foreach (char bad in Path.GetInvalidFileNameChars())
                {
                    world = world.Replace(bad, '_');
                }

                string signature = $"{seed}_{landformScale:0.###}_{pace}{(dryLand ? "d" : string.Empty)}{(plateCoasts ? "c" : string.Empty)}{(plateRock ? "r" : string.Empty)}{(glaciers ? "g" : string.Empty)}{(stretchedIce ? "t" : string.Empty)}{(sediment ? "s" : string.Empty)}{(lakes ? "l" : string.Empty)}{(deepLakes ? "e" : string.Empty)}{(lakeBowls ? "b" : string.Empty)}{(glacialForms ? "m" : string.Empty)}{(arid ? "a" : string.Empty)}{(scarps ? "f" : string.Empty)}{(confinedHangs ? "h" : string.Empty)}{(spareLowland ? "i" : string.Empty)}{(landRain ? "o" : string.Empty)}{(roundLakes ? "u" : string.Empty)}{(uplands ? "p" : string.Empty)}{(regional ? "j" : string.Empty)}{(widePace > 1 ? $"w{widePace}" : string.Empty)}_v{LandFiles.LandVersion}".Replace(',', '.');
                string root = Path.Combine(sapi.GetOrCreateDataPath(Commands.RiversCommands.DataFolder), "Land");
                var cache = new LandCache(sapi, Path.Combine(root, world + "_" + signature));
                cache.CleanUp(root, limitMegabytes);
                return cache;
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[realisticrivers] Simulated land will not be kept between sessions: {0}", e.Message);
                return null;
            }
        }

        public float[][] Load(string key, int length)
        {
            return files.Load(key, length);
        }

        public void Save(string key, float[][] arrays)
        {
            files.Save(key, arrays);
        }

        /// <summary>Marks this world as opened now and, in the background, clears the land of the longest unused worlds beyond the limit.</summary>
        private void CleanUp(string root, int limitMegabytes)
        {
            Task.Run(() =>
            {
                try
                {
                    files.MarkOpened();
                    (int folders, long bytes) = LandFiles.CleanUp(root, files.Folder, limitMegabytes * BytesPerMegabyte);
                    if (folders > 0)
                    {
                        sapi.Logger.Notification("[realisticrivers] Cleared the simulated land kept for {0} worlds not opened for longest ({1:0} MB); it is built again if they are opened.", folders, (double)bytes / BytesPerMegabyte);
                    }
                }
                catch (Exception e)
                {
                    Report("clearing", root, e);
                }
            });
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
