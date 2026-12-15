using System.Collections.Generic;
using RealisticRivers.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// The debug tint of a world's river water: with it on, rivers are filled with water carrying a light magenta tint
    /// so they are easy to spot in game and on the colour-accurate world map. Saved with the world. Switching it
    /// recolours the river water in every loaded chunk and in chunks generated afterwards; chunks that are not loaded
    /// keep the tint they were saved with until the switch is used again while they are loaded.
    /// </summary>
    public sealed class RiverTint
    {
        private const string SaveKey = RealisticRiversSystem.ModId + ":debugtint";
        private const int ChunkSize = 32;

        private readonly ICoreServerAPI sapi;
        private volatile bool debug;

        public RiverTint(ICoreServerAPI sapi, bool defaultDebug)
        {
            this.sapi = sapi;
            byte[] saved = sapi.WorldManager.SaveGame.GetData(SaveKey);
            debug = saved != null && saved.Length == 1 ? saved[0] == 1 : defaultDebug;
        }

        /// <summary>Whether river water generated now gets the debug tint.</summary>
        public bool Debug => debug;

        /// <summary>
        /// Turns the tint on or off for this world, recolours river water in loaded chunks and returns how many blocks
        /// changed.
        /// </summary>
        public int Set(bool on)
        {
            debug = on;
            sapi.WorldManager.SaveGame.StoreData(SaveKey, new[] { (byte)(on ? 1 : 0) });
            Dictionary<int, int> swap = SwapTable(on);
            if (swap.Count == 0)
            {
                return 0;
            }

            int changed = 0;
            int chunksHigh = sapi.WorldManager.MapSizeY / ChunkSize;
            foreach (long index in new List<long>(sapi.WorldManager.AllLoadedMapchunks.Keys))
            {
                Vec2i column = sapi.WorldManager.MapChunkPosFromChunkIndex2D(index);
                for (int chunkY = 0; chunkY < chunksHigh; chunkY++)
                {
                    IServerChunk chunk = sapi.WorldManager.GetChunk(column.X, chunkY, column.Y);
                    if (chunk == null)
                    {
                        continue;
                    }

                    int inChunk = Recolour(chunk, swap);
                    if (inChunk > 0)
                    {
                        changed += inChunk;
                        chunk.MarkModified();
                        sapi.WorldManager.BroadcastChunk(column.X, chunkY, column.Y, true);
                    }
                }
            }

            return changed;
        }

        private static int Recolour(IServerChunk chunk, Dictionary<int, int> swap)
        {
            chunk.Unpack();
            IChunkBlocks data = chunk.Data;
            int changed = 0;
            for (int index = 0; index < ChunkSize * ChunkSize * ChunkSize; index++)
            {
                if (swap.TryGetValue(data.GetFluid(index), out int to))
                {
                    data.SetFluid(index, to);
                    changed++;
                }
            }

            return changed;
        }

        /// <summary>Every river water block of the other tint, mapped to the same block with the wanted tint.</summary>
        private Dictionary<int, int> SwapTable(bool on)
        {
            var swap = new Dictionary<int, int>();
            foreach (Block block in sapi.World.Blocks)
            {
                AssetLocation target = RiverWaterCodes.WithTint(block, on);
                if (target == null || target.Equals(block.Code))
                {
                    continue;
                }

                Block other = sapi.World.GetBlock(target);
                if (other != null && other.BlockId != 0)
                {
                    swap[block.BlockId] = other.BlockId;
                }
            }

            return swap;
        }
    }
}
