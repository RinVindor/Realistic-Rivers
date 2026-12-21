using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Plans tiles on demand and keeps the most recently used ones. Tiles are recomputed from the seed whenever they
    /// are needed again, so nothing is saved. One tile is planned at a time; each plan uses several threads.
    /// </summary>
    public sealed class TileCache
    {
        private readonly IGround ground;
        private readonly int seed;
        private readonly WorldRiverSettings world;
        private readonly int threads;
        private readonly int capacity;
        private readonly CancellationToken cancel;
        private readonly SemaphoreSlim buildGate = new SemaphoreSlim(1, 1);
        private readonly object entriesLock = new object();
        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>();
        private long useCounter;

        /// <param name="ground">The ground rivers are planned on.</param>
        /// <param name="world">The world's locked river settings.</param>
        /// <param name="seed">The world's seed.</param>
        /// <param name="threads">Threads each plan uses.</param>
        /// <param name="capacity">Planned tiles kept.</param>
        /// <param name="cancel">Stops planning when the server shuts down.</param>
        public TileCache(IGround ground, WorldRiverSettings world, int seed, int threads, int capacity, CancellationToken cancel)
        {
            this.ground = ground;
            this.seed = seed;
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
            return FloorDiv(blockX, world.TileSize);
        }

        /// <summary>The tile containing a block column, planning it first if needed. Blocks the calling thread.</summary>
        public RiverTile GetForBlock(int blockX, int blockZ)
        {
            return Get(TileXOf(blockX), TileXOf(blockZ));
        }

        /// <summary>
        /// Width, in blocks, of the band each side of a tile edge where the erosion cut of the two tiles is blended, so
        /// the land has no step where tiles meet. Not in the source; wide enough to hide differences between tiles.
        /// </summary>
        public const int EdgeBlend = 256;

        /// <summary>
        /// Blocks of ground erosion removes at a block column, blended across tile edges. Plans neighbouring tiles
        /// when the column is near an edge. Blocks the calling thread.
        /// </summary>
        public double CutAt(int blockX, int blockZ)
        {
            if (world.ErosionStrength <= 0)
            {
                return 0;
            }

            Span<(int Tile, double Weight)> alongX = stackalloc (int, double)[2];
            Span<(int Tile, double Weight)> alongZ = stackalloc (int, double)[2];
            int countX = EdgeWeights(blockX, ground.MapSizeX, alongX);
            int countZ = EdgeWeights(blockZ, ground.MapSizeZ, alongZ);
            double cut = 0;
            for (int i = 0; i < countX; i++)
            {
                for (int j = 0; j < countZ; j++)
                {
                    cut += alongX[i].Weight * alongZ[j].Weight * Get(alongX[i].Tile, alongZ[j].Tile).Grid.CutAt(blockX + 0.5, blockZ + 0.5);
                }
            }

            return cut;
        }

        private int EdgeWeights(int block, int mapSize, Span<(int Tile, double Weight)> weights)
        {
            int size = world.TileSize;
            int tile = FloorDiv(block, size);
            double offset = block + 0.5 - (double)tile * size;
            int lastTile = (mapSize - 1) / size;
            int neighbour = tile;
            double share = 0;
            if (offset < EdgeBlend && tile > 0)
            {
                neighbour = tile - 1;
                share = 0.5 * (1 - offset / EdgeBlend);
            }
            else if (offset > size - EdgeBlend && tile < lastTile)
            {
                neighbour = tile + 1;
                share = 0.5 * (1 - (size - offset) / EdgeBlend);
            }

            weights[0] = (tile, 1 - share);
            if (share <= 0)
            {
                return 1;
            }

            weights[1] = (neighbour, share);
            return 2;
        }

        /// <summary>A tile, planning it first if needed. Blocks the calling thread; never call it on the main thread.</summary>
        public RiverTile Get(int tileX, int tileZ)
        {
            return EntryFor(tileX, tileZ).Tile.Value;
        }

        /// <summary>Starts planning a tile in the background if it is not planned or being planned.</summary>
        public void Prefetch(int tileX, int tileZ)
        {
            if (tileX < 0 || tileZ < 0 || tileX * world.TileSize >= ground.MapSizeX || tileZ * world.TileSize >= ground.MapSizeZ)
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
            // A tile that takes its neighbours' rivers near the edges needs their plans first. They never need another
            // tile's plan in turn, so this cannot wait on itself; they are fetched before taking the build gate.
            RiverTile[] neighbours = null;
            if (world.StitchTiles && world.CarveRivers && !TileStitcher.IsLead(tileX, tileZ))
            {
                // On the mod's own land, build the land under all five plans side by side first; the plans themselves
                // are made one at a time, and would otherwise meet the land's builds one after another.
                int reach = world.TileSize + world.Halo;
                ground.Prepare(tileX * world.TileSize - reach, tileZ * world.TileSize - reach, (tileX + 1) * world.TileSize + reach, (tileZ + 1) * world.TileSize + reach);
                neighbours = new[]
                {
                    Neighbour(tileX - 1, tileZ),
                    Neighbour(tileX + 1, tileZ),
                    Neighbour(tileX, tileZ - 1),
                    Neighbour(tileX, tileZ + 1),
                };
            }

            RiverTile tile;
            buildGate.Wait(cancel);
            try
            {
                tile = RiverTilePlanner.Build(ground, world, seed, tileX, tileZ, threads, cancel);
                TilesBuilt++;
                TotalBuildSeconds += tile.BuildSeconds;
            }
            finally
            {
                buildGate.Release();
            }

            RiverTile result = neighbours != null ? TileStitcher.Stitch(tile, neighbours, out _, world.TrimAlongside, world.JoinCorners, world.WholeRivers, world.TidyCourses) : tile;
            result.SmallLakesFlow = world.FillRaisedPonds && world.SmallLakesFlow && !world.RiversJoinLakes;
            result.MinLakeRunPoints = world.EndAtShore && world.MarshFlow ? WorldRiverSettings.MinLakeRunPoints : 0;
            result.ShoreRunPoints = world.EndAtShore ? WorldRiverSettings.ShoreRunPoints : 0;
            result.ReachShore = world.EndAtShore && world.ReachShore;
            result.CutLandOnLakeCourse = world.WholeRivers;
            result.MaxCutLandPoints = world.TidyCourses ? WorldRiverSettings.ShortLandCutPoints : 0;
            result.CutWholeMouth = world.TidyCourses;
            return result;
        }

        /// <summary>A neighbouring tile's plan, or null beyond the edge of the world.</summary>
        private RiverTile Neighbour(int tileX, int tileZ)
        {
            if (tileX < 0 || tileZ < 0 || (long)tileX * world.TileSize >= ground.MapSizeX || (long)tileZ * world.TileSize >= ground.MapSizeZ)
            {
                return null;
            }

            return Get(tileX, tileZ);
        }

        /// <summary>Whole tiles from a block coordinate, rounding towards negative infinity.</summary>
        private static int FloorDiv(int value, int divisor)
        {
            int quotient = value / divisor;
            if ((value % divisor != 0) && ((value < 0) != (divisor < 0)))
            {
                quotient--;
            }

            return quotient;
        }

        private sealed class Entry
        {
            public Lazy<RiverTile> Tile;
            public long LastUse;
            public int Started;
        }
    }
}
