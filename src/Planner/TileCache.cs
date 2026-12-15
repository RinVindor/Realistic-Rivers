using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Vanilla;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Plans tiles on demand and keeps the most recently used ones. Tiles are recomputed from the seed whenever they
    /// are needed again, so nothing is saved. One tile is planned at a time; each plan uses several threads.
    /// </summary>
    public sealed class TileCache
    {
        private readonly TerrainSampler sampler;
        private readonly WorldRiverSettings world;
        private readonly int threads;
        private readonly int capacity;
        private readonly CancellationToken cancel;
        private readonly SemaphoreSlim buildGate = new SemaphoreSlim(1, 1);
        private readonly object entriesLock = new object();
        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>();
        private long useCounter;

        public TileCache(TerrainSampler sampler, WorldRiverSettings world, int threads, int capacity, CancellationToken cancel)
        {
            this.sampler = sampler;
            this.world = world;
            this.threads = threads;
            this.capacity = Math.Max(4, capacity);
            this.cancel = cancel;
        }

        public WorldRiverSettings World => world;

        public int TilesBuilt { get; private set; }

        public double TotalBuildSeconds { get; private set; }

        public int TileXOf(int blockX)
        {
            return TerrainSampler.FloorDiv(blockX, world.TileSize);
        }

        /// <summary>The tile containing a block column, planning it first if needed. Blocks the calling thread.</summary>
        public RiverTile GetForBlock(int blockX, int blockZ)
        {
            return Get(TileXOf(blockX), TileXOf(blockZ));
        }

        /// <summary>A tile, planning it first if needed. Blocks the calling thread; never call it on the main thread.</summary>
        public RiverTile Get(int tileX, int tileZ)
        {
            return EntryFor(tileX, tileZ).Tile.Value;
        }

        /// <summary>Starts planning a tile in the background if it is not planned or being planned.</summary>
        public void Prefetch(int tileX, int tileZ)
        {
            if (tileX < 0 || tileZ < 0 || tileX * world.TileSize >= sampler.Settings.MapSizeX || tileZ * world.TileSize >= sampler.Settings.MapSizeZ)
            {
                return;
            }

            Entry entry = EntryFor(tileX, tileZ);
            if (!entry.Tile.IsValueCreated && Interlocked.Exchange(ref entry.Started, 1) == 0)
            {
                Task.Run(() =>
                {
                    try
                    {
                        _ = entry.Tile.Value;
                    }
                    catch (Exception)
                    {
                        // The error stays in the entry and is reported by whoever needs the tile.
                    }
                });
            }
        }

        /// <summary>Number of tiles held, and how many of them are ready.</summary>
        public (int Held, int Ready) Counts()
        {
            lock (entriesLock)
            {
                int ready = 0;
                foreach (Entry entry in entries.Values)
                {
                    if (entry.Tile.IsValueCreated)
                    {
                        ready++;
                    }
                }

                return (entries.Count, ready);
            }
        }

        private Entry EntryFor(int tileX, int tileZ)
        {
            long key = ((long)tileX << 32) | (uint)tileZ;
            lock (entriesLock)
            {
                if (!entries.TryGetValue(key, out Entry entry))
                {
                    entry = new Entry { Tile = new Lazy<RiverTile>(() => Build(tileX, tileZ), LazyThreadSafetyMode.ExecutionAndPublication) };
                    entries[key] = entry;
                    Evict();
                }

                entry.LastUse = ++useCounter;
                return entry;
            }
        }

        /// <summary>Drops the least recently used finished tiles beyond the capacity. Called with the lock held.</summary>
        private void Evict()
        {
            while (entries.Count > capacity)
            {
                long oldestKey = 0;
                long oldestUse = long.MaxValue;
                foreach (KeyValuePair<long, Entry> pair in entries)
                {
                    if (pair.Value.Tile.IsValueCreated && pair.Value.LastUse < oldestUse)
                    {
                        oldestUse = pair.Value.LastUse;
                        oldestKey = pair.Key;
                    }
                }

                if (oldestUse == long.MaxValue)
                {
                    return;
                }

                entries.Remove(oldestKey);
            }
        }

        private RiverTile Build(int tileX, int tileZ)
        {
            buildGate.Wait(cancel);
            try
            {
                RiverTile tile = RiverTilePlanner.Build(sampler, world, tileX, tileZ, threads, cancel);
                TilesBuilt++;
                TotalBuildSeconds += tile.BuildSeconds;
                return tile;
            }
            finally
            {
                buildGate.Release();
            }
        }

        private sealed class Entry
        {
            public Lazy<RiverTile> Tile;
            public long LastUse;
            public int Started;
        }
    }
}
