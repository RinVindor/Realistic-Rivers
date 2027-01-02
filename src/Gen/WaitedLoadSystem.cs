using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Has the rivers planned before the game starts on chunks that something waits for: the spawn chunks of a new world,
    /// and chunks loaded with priority later (after a teleport, for example). With more than one world generation thread
    /// (MaxWorldgenThreads), the game gives up on such a load when its own thread has had nothing to do for 12 seconds, as
    /// if a generator were stuck: at the start it goes on without the spawn chunks, later it stops the server. Planning
    /// the first 16 km tile of rivers takes longer than that. The chunks wait just as long either way; here they
    /// wait before the game starts counting.
    /// </summary>
    public sealed class WaitedLoadSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.waitedload";

        private const int ChunkSize = 32;

        /// <summary>
        /// Chunks around a wanted one that the game makes land for as well: each of the four steps after the land
        /// needs the one before it done in the chunks next to it.
        /// </summary>
        private const int LandAround = 4;

        private static WaitedLoadSystem active;

        private ICoreServerAPI sapi;
        private Harmony harmony;
        private FieldInfo chunkThread;
        private FieldInfo queue;
        private FieldInfo database;
        private MethodInfo isSaved;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;

            // Q14: the game has no event before such a load, and its save can only be asked from another thread later.
            // Q4: ServerSystemSupplyChunks.loadChunkAreaBlocking and chunkthread, ChunkServerThread.requestedChunkColumns and
            // gameDatabase, and GameDatabase.MapChunkExists are not in its API; checked on 1.22.7 and 1.23.0-rc.1. Looked
            // up once; any missing = the game waits for the rivers as it did before.
            MethodInfo load = AccessTools.Method("Vintagestory.Server.ServerSystemSupplyChunks:loadChunkAreaBlocking");
            chunkThread = AccessTools.Field("Vintagestory.Server.ServerSystemSupplyChunks:chunkthread");
            queue = AccessTools.Field("Vintagestory.Server.ChunkServerThread:requestedChunkColumns");
            database = AccessTools.Field("Vintagestory.Server.ChunkServerThread:gameDatabase");
            isSaved = database == null ? null : AccessTools.Method(database.FieldType, "MapChunkExists", new[] { typeof(int), typeof(int) });
            if (!TakesCorners(load) || chunkThread == null || queue == null || !typeof(IEnumerable).IsAssignableFrom(queue.FieldType) || isSaved?.ReturnType != typeof(bool))
            {
                api.Logger.Notification("[realisticrivers] The game's loading of spawn chunks was not found in this game version; with MaxWorldgenThreads above 1 it may give up before the rivers are planned.");
                return;
            }

            active = this;
            harmony = new Harmony(HarmonyId);
            harmony.Patch(load, prefix: new HarmonyMethod(typeof(WaitedLoadSystem), nameof(LoadPrefix)));
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (active == this)
            {
                active = null;
            }
        }

        private static bool TakesCorners(MethodInfo load)
        {
            ParameterInfo[] parameters = load?.GetParameters();
            return parameters?.Length >= 4 && Array.TrueForAll(parameters[..4], parameter => parameter.ParameterType == typeof(int));
        }

        /// <summary>Runs before the game loads the chunks from one corner to the other (the first four arguments), on the thread that waits for them.</summary>
        public static void LoadPrefix(object __instance, int __0, int __1, int __2, int __3)
        {
            active?.PlanFor(__instance, __0, __1, __2, __3);
        }

        private void PlanFor(object supplyChunks, int firstX, int firstZ, int lastX, int lastZ)
        {
            TileCache tiles = sapi.ModLoader.GetModSystem<RiverPlannerSystem>()?.Tiles;
            if (tiles == null || !tiles.NeededByChunks)
            {
                return;
            }

            try
            {
                List<(int TileX, int TileZ)> needed = Needed(tiles, chunkThread.GetValue(supplyChunks), firstX, firstZ, lastX, lastZ);
                if (needed.Count > 0 && sapi.Server.CurrentRunPhase < EnumServerRunPhase.RunGame)
                {
                    // Shown on the loading screen: the wait can be most of a minute, and the game says nothing meanwhile.
                    sapi.Logger.StoryEvent("The rivers carve their beds...");
                }

                foreach ((int tileX, int tileZ) in needed)
                {
                    tiles.Get(tileX, tileZ);
                }
            }
            catch (Exception e)
            {
                // The chunks that need the rivers meet the same error, or try again, and report it.
                sapi.Logger.VerboseDebug("[realisticrivers] Planning rivers ahead of a load failed: {0}", e.GetBaseException().Message);
            }
        }

        /// <summary>
        /// The unplanned tiles that making these chunks would wait for. Chunks already queued count too: the game makes
        /// them first. Land already made needs no plan, so opening a saved world is not held up.
        /// </summary>
        private List<(int TileX, int TileZ)> Needed(TileCache tiles, object thread, int firstX, int firstZ, int lastX, int lastZ)
        {
            var needed = new List<(int TileX, int TileZ)>();
            object save = database.GetValue(thread);
            int mapChunksX = sapi.WorldManager.MapSizeX / ChunkSize;
            int mapChunksZ = sapi.WorldManager.MapSizeZ / ChunkSize;
            for (int chunkZ = Math.Max(0, firstZ - LandAround); chunkZ <= Math.Min(mapChunksZ - 1, lastZ + LandAround); chunkZ++)
            {
                for (int chunkX = Math.Max(0, firstX - LandAround); chunkX <= Math.Min(mapChunksX - 1, lastX + LandAround); chunkX++)
                {
                    AddUnplanned(tiles, save, needed, chunkX, chunkZ, 0);
                }
            }

            foreach (object queued in (IEnumerable)queue.GetValue(thread))
            {
                if (queued is IChunkColumnGenerateRequest request)
                {
                    AddUnplanned(tiles, save, needed, request.ChunkX, request.ChunkZ, LandAround);
                }
            }

            return needed;
        }

        /// <summary>Adds the unplanned tiles within a number of chunks of a chunk column, unless its land is there already.</summary>
        private void AddUnplanned(TileCache tiles, object save, List<(int TileX, int TileZ)> needed, int chunkX, int chunkZ, int around)
        {
            List<(int TileX, int TileZ)> unplanned = tiles.Unplanned((chunkX - around) * ChunkSize, (chunkZ - around) * ChunkSize, (chunkX + around + 1) * ChunkSize - 1, (chunkZ + around + 1) * ChunkSize - 1);
            unplanned.RemoveAll(needed.Contains);
            if (unplanned.Count > 0 && !HasLand(save, chunkX, chunkZ))
            {
                needed.AddRange(unplanned);
            }
        }

        private bool HasLand(object save, int chunkX, int chunkZ)
        {
            IMapChunk mapChunk = sapi.WorldManager.GetMapChunk(chunkX, chunkZ);
            return mapChunk != null ? mapChunk.CurrentPass > EnumWorldGenPass.Terrain : (bool)isSaved.Invoke(save, new object[] { chunkX, chunkZ });
        }
    }
}
