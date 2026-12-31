using System.Diagnostics;
using System.Reflection;
using System.Threading;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Keeps land that was being made when the game was closed out of the save. The game waits 10 seconds for a chunk
    /// column in the making, then unloads the mods and saves every column past the terrain pass. Planning a new 16 km
    /// tile can take longer; its column would then finish without rivers and stay that way. This last step of the terrain
    /// pass holds such a column until the save is written: the game does not save a column still in that pass, and makes
    /// it anew the next time the world is played.
    /// </summary>
    public class UnfinishedColumnSystem : ModSystem
    {
        /// <summary>After every other terrain step of the mod, so that whichever was cut short, the column is held.</summary>
        private const double AfterAllTerrainSteps = 10;

        /// <summary>Longest wait, in milliseconds. The game itself gives its threads a minute to end after saving.</summary>
        private const int LongestWaitMs = 45000;

        /// <summary>Longest wait, in milliseconds, on a game version that does not tell when the save is written.</summary>
        private const int BlindWaitMs = 10000;

        private const int PollMs = 10;

        private ICoreServerAPI sapi;
        private RiverPlannerSystem planner;
        private int told;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override double ExecuteOrder()
        {
            return AfterAllTerrainSteps;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            planner = api.ModLoader.GetModSystem<RiverPlannerSystem>();
            api.Event.ChunkColumnGeneration(OnTerrainDone, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnTerrainDone(IChunkColumnGenerateRequest request)
        {
            if (planner?.Failures?.Stopping != true)
            {
                return;
            }

            // The game sets this flag right after the save, to end its threads.
            FieldInfo savedFlag = sapi.World.GetType().Assembly.GetType("Vintagestory.Server.ServerThread")?.GetField("shouldExit", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (Interlocked.Exchange(ref told, 1) == 0)
            {
                sapi.Logger.Notification("[realisticrivers] The game closed while chunk column {0}, {1} was being made; it is left out of the save and made again next time.", request.ChunkX, request.ChunkZ);
            }

            Stopwatch waited = Stopwatch.StartNew();
            int longest = savedFlag != null ? LongestWaitMs : BlindWaitMs;
            while (waited.ElapsedMilliseconds < longest && savedFlag?.GetValue(null) is not true)
            {
                Thread.Sleep(PollMs);
            }
        }
    }
}
