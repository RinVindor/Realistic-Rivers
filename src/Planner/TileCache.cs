using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Plans tiles on demand and keeps the most recently used ones. Tiles are recomputed from the seed whenever they
    /// are needed again, so nothing is saved. One tile is planned at a time; each plan uses several threads. Plans that
    /// chunk generation is waiting for (and the neighbours they need) go before plans started ahead of players. A plan
    /// that fails is tried again (see <see cref="Retried{T}"/>).
    /// </summary>
    public sealed class TileCache
    {
        private readonly IGround ground;
        private readonly int seed;
        private readonly WorldRiverSettings world;
        private readonly int threads;
        private readonly int capacity;
        private readonly CancellationToken cancel;
        private readonly object gateLock = new object();
        private readonly List<Waiter> waiting = new List<Waiter>();
        private bool gateBusy;
        private long waitOrder;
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

        /// <summary>Whether chunks have the planned erosion cut out of them: only the game's own terrain is reshaped (see CutAt).</summary>
        private bool ErodesChunks => world.ErosionStrength > 0 && !world.OwnTerrain;

        /// <summary>Whether making a chunk waits for its tile's plan: for its rivers or for its erosion.</summary>
        public bool NeededByChunks => world.CarveRivers || ErodesChunks;

        /// <summary>
        /// The tiles under an area, and those whose erosion reaches into it across a tile edge, that are not planned yet.
        /// Plans nothing.
        /// </summary>
        public List<(int TileX, int TileZ)> Unplanned(int minX, int minZ, int maxX, int maxZ)
        {
            int reach = ErodesChunks ? EdgeBlend : 0;
            int firstX = TileXOf(Math.Max(0, minX - reach));
            int lastX = TileXOf(Math.Min(ground.MapSizeX - 1, maxX + reach));
            int firstZ = TileXOf(Math.Max(0, minZ - reach));
            int lastZ = TileXOf(Math.Min(ground.MapSizeZ - 1, maxZ + reach));
            var unplanned = new List<(int TileX, int TileZ)>();
            lock (entriesLock)
            {
                for (int tileZ = firstZ; tileZ <= lastZ; tileZ++)
                {
                    for (int tileX = firstX; tileX <= lastX; tileX++)
                    {
                        if (!entries.TryGetValue(CellKey.Of(tileX, tileZ), out Entry entry) || !entry.Tile.IsReady)
                        {
                            unplanned.Add((tileX, tileZ));
                        }
                    }
                }
            }

            return unplanned;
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

        /// <summary>
        /// A tile, planning it first if needed. Blocks the calling thread; never call it on the main thread. Something is
        /// waiting for this tile, so its plan (and its neighbours', which it needs first) goes before those started ahead.
        /// </summary>
        public RiverTile Get(int tileX, int tileZ)
        {
            Entry entry = EntryFor(tileX, tileZ);
            if (!entry.Tile.IsReady)
            {
                MarkUrgent(entry, tileX, tileZ);
            }

            return entry.Tile.Value;
        }

        /// <summary>Plans that something waits for go first at the gate; so do the neighbours a stitched tile needs first.</summary>
        private void MarkUrgent(Entry entry, int tileX, int tileZ)
        {
            entry.Urgent = true;
            if (world.StitchTiles && world.CarveRivers && !TileStitcher.IsLead(tileX, tileZ))
            {
                foreach ((int nx, int nz) in new[] { (tileX - 1, tileZ), (tileX + 1, tileZ), (tileX, tileZ - 1), (tileX, tileZ + 1) })
                {
                    if (nx >= 0 && nz >= 0 && (long)nx * world.TileSize < ground.MapSizeX && (long)nz * world.TileSize < ground.MapSizeZ)
                    {
                        EntryFor(nx, nz).Urgent = true;
                    }
                }
            }
        }

        /// <summary>Starts planning a tile in the background if it is not planned or being planned.</summary>
        public void Prefetch(int tileX, int tileZ)
        {
            if (tileX < 0 || tileZ < 0 || tileX * world.TileSize >= ground.MapSizeX || tileZ * world.TileSize >= ground.MapSizeZ)
            {
                return;
            }

            Entry entry = EntryFor(tileX, tileZ);
            if (!entry.Tile.IsReady && Interlocked.Exchange(ref entry.Started, 1) == 0)
            {
                Task.Run(() =>
                {
                    try
                    {
                        _ = entry.Tile.Value;
                    }
                    catch (Exception)
                    {
                        // Whoever needs the tile meets the error, or a later try (see Retried), and reports it. The
                        // next look ahead may start one, so the tile can be ready before its chunks are.
                        Volatile.Write(ref entry.Started, 0);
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
                    if (entry.Tile.IsReady)
                    {
                        ready++;
                    }
                }

                return (entries.Count, ready);
            }
        }

        private Entry EntryFor(int tileX, int tileZ)
        {
            long key = CellKey.Of(tileX, tileZ);
            lock (entriesLock)
            {
                if (!entries.TryGetValue(key, out Entry entry))
                {
                    entry = new Entry();
                    Entry created = entry;
                    entry.Tile = new Retried<RiverTile>(() => Build(created, tileX, tileZ));
                    entries[key] = entry;
                    Evict();
                }

                entry.LastUse = ++useCounter;
                return entry;
            }
        }

        /// <summary>Drops the least recently used finished (or failed) tiles beyond the capacity. Called with the lock held.</summary>
        private void Evict()
        {
            while (entries.Count > capacity)
            {
                long oldestKey = 0;
                long oldestUse = long.MaxValue;
                foreach (KeyValuePair<long, Entry> pair in entries)
                {
                    if ((pair.Value.Tile.IsReady || pair.Value.Tile.HasFailed) && pair.Value.LastUse < oldestUse)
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

        private RiverTile Build(Entry entry, int tileX, int tileZ)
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
                if (entry.Urgent)
                {
                    MarkUrgent(entry, tileX, tileZ);
                }

                neighbours = new[]
                {
                    Neighbour(tileX - 1, tileZ),
                    Neighbour(tileX + 1, tileZ),
                    Neighbour(tileX, tileZ - 1),
                    Neighbour(tileX, tileZ + 1),
                };
            }

            RiverTile tile;
            EnterGate(entry);
            try
            {
                tile = RiverTilePlanner.Build(ground, world, seed, tileX, tileZ, threads, cancel, neighbours);
                TilesBuilt++;
                TotalBuildSeconds += tile.BuildSeconds;
            }
            finally
            {
                LeaveGate();
            }

            RiverTile result = neighbours != null ? TileStitcher.Stitch(tile, neighbours, out _, world.TrimAlongside, world.JoinCorners, world.WholeRivers, world.TidyCourses) : tile;
            if (world.RiverLandforms && world.CarveRivers)
            {
                result = RiverForms.Add(result, ground, world, seed);
            }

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

            // Not Get: whether it is urgent comes from the tile that needs it (see MarkUrgent).
            return EntryFor(tileX, tileZ).Tile.Value;
        }

        /// <summary>
        /// Waits for the turn to plan: one plan at a time, and when several wait, urgent ones (see <see cref="Get"/>) first,
        /// then in the order they came.
        /// </summary>
        private void EnterGate(Entry entry)
        {
            Waiter waiter;
            lock (gateLock)
            {
                if (!gateBusy)
                {
                    gateBusy = true;
                    return;
                }

                waiter = new Waiter(entry, ++waitOrder);
                waiting.Add(waiter);
            }

            try
            {
                waiter.Go.Wait(cancel);
            }
            catch (OperationCanceledException)
            {
                lock (gateLock)
                {
                    if (waiting.Remove(waiter))
                    {
                        throw;
                    }
                }

                // The turn was handed over as the wait was cancelled: pass it on.
                LeaveGate();
                throw;
            }
        }

        private void LeaveGate()
        {
            lock (gateLock)
            {
                if (waiting.Count == 0)
                {
                    gateBusy = false;
                    return;
                }

                int next = 0;
                for (int i = 1; i < waiting.Count; i++)
                {
                    Waiter best = waiting[next];
                    Waiter candidate = waiting[i];
                    if ((candidate.Entry.Urgent && !best.Entry.Urgent) || (candidate.Entry.Urgent == best.Entry.Urgent && candidate.Order < best.Order))
                    {
                        next = i;
                    }
                }

                Waiter chosen = waiting[next];
                waiting.RemoveAt(next);
                chosen.Go.Set();
            }
        }

        private sealed class Waiter
        {
            public Waiter(Entry entry, long order)
            {
                Entry = entry;
                Order = order;
            }

            public Entry Entry { get; }

            public long Order { get; }

            public ManualResetEventSlim Go { get; } = new ManualResetEventSlim(false);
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
            public Retried<RiverTile> Tile;
            public long LastUse;
            public int Started;

            /// <summary>Something waits for this plan (see <see cref="MarkUrgent"/>).</summary>
            public volatile bool Urgent;
        }
    }
}
