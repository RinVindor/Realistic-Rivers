using System.Collections.Generic;
using RealisticRivers.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Turns the mod's river water into the game's own still water, so a world can be played on without the mod.
    /// Saved with the world: once on, river water in every loaded chunk is converted, every chunk loaded afterwards is
    /// converted as it loads, and newly generated rivers get the game's water. A river's current is lost; its water
    /// level and shape stay.
    /// </summary>
    public sealed class VanillaWater
    {
        private const string SaveKey = RealisticRiversSystem.ModId + ":vanillawater";
        private const int ChunkSize = 32;

        private readonly ICoreServerAPI sapi;
        private volatile bool on;
        private Dictionary<int, int> swap;

        public VanillaWater(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            byte[] saved = sapi.WorldManager.SaveGame.GetData(SaveKey);
            on = saved != null && saved.Length == 1 && saved[0] == 1;
            sapi.Event.ChunkColumnLoaded += OnChunkColumnLoaded;
        }

        /// <summary>Whether river water is being turned into the game's own water in this world.</summary>
        public bool On => on;

        /// <summary>The game's still water, for rivers generated while this is on (0 if missing).</summary>
        public int StillId => sapi.World.GetBlock(new AssetLocation("game:water-still-7"))?.BlockId ?? 0;

        /// <summary>
        /// Turns conversion on or off for this world. Turning it on converts every loaded chunk and returns how many
        /// blocks changed.
        /// </summary>
        public int Set(bool value)
        {
            on = value;
            sapi.WorldManager.SaveGame.StoreData(SaveKey, new[] { (byte)(value ? 1 : 0) });
            if (!value)
            {
                return 0;
            }

            int changed = 0;
            foreach (long index in new List<long>(sapi.WorldManager.AllLoadedMapchunks.Keys))
            {
                Vec2i column = sapi.WorldManager.MapChunkPosFromChunkIndex2D(index);
                changed += ConvertColumn(column.X, column.Y);
            }

            return changed;
        }

        /// <summary>Asks the server to load the chunk columns within a radius, so they are converted as they load.</summary>
        public int LoadAround(int chunkX, int chunkZ, int radius)
        {
            int asked = 0;
            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    sapi.WorldManager.LoadChunkColumnPriority(chunkX + dx, chunkZ + dz);
                    asked++;
                }
            }

            return asked;
        }

        /// <summary>River water blocks left in loaded chunks (for the automatic test).</summary>
        public int CountRiverWater()
        {
            Dictionary<int, int> table = swap ??= SwapTable();
            int count = 0;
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

                    chunk.Unpack();
                    for (int i = 0; i < ChunkSize * ChunkSize * ChunkSize; i++)
                    {
                        count += table.ContainsKey(chunk.Data.GetFluid(i)) ? 1 : 0;
                    }
                }
            }

            return count;
        }

        private void OnChunkColumnLoaded(Vec2i chunkCoord, IWorldChunk[] chunks)
        {
            if (on)
            {
                ConvertColumn(chunkCoord.X, chunkCoord.Y);
            }
        }

        private int ConvertColumn(int chunkX, int chunkZ)
        {
            Dictionary<int, int> table = swap ??= SwapTable();
            if (table.Count == 0)
            {
                return 0;
            }

            int changed = 0;
            int chunksHigh = sapi.WorldManager.MapSizeY / ChunkSize;
            for (int chunkY = 0; chunkY < chunksHigh; chunkY++)
            {
                IServerChunk chunk = sapi.WorldManager.GetChunk(chunkX, chunkY, chunkZ);
                if (chunk == null)
                {
                    continue;
                }

                chunk.Unpack();
                IChunkBlocks data = chunk.Data;
                int inChunk = 0;
                for (int index = 0; index < ChunkSize * ChunkSize * ChunkSize; index++)
                {
                    if (table.TryGetValue(data.GetFluid(index), out int to))
                    {
                        data.SetFluid(index, to);
                        inChunk++;
                    }
                }

                if (inChunk > 0)
                {
                    changed += inChunk;
                    chunk.MarkModified();
                    sapi.WorldManager.BroadcastChunk(chunkX, chunkY, chunkZ, true);
                }
            }

            return changed;
        }

        /// <summary>Every river water block mapped to the game's still water of the same height.</summary>
        private Dictionary<int, int> SwapTable()
        {
            var table = new Dictionary<int, int>();
            foreach (Block block in sapi.World.Blocks)
            {
                AssetLocation target = RiverWaterCodes.VanillaCode(block);
                if (target == null)
                {
                    continue;
                }

                Block other = sapi.World.GetBlock(target);
                if (other != null && other.BlockId != 0)
                {
                    table[block.BlockId] = other.BlockId;
                }
            }

            return table;
        }
    }
}
