using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// The chunk columns waiting to be drawn on the map, each once, in the order they are due. Also remembers the columns
    /// drawn before all their neighbours had arrived: the relief along a chunk's edge needs the chunk beside it, so they
    /// are drawn again when it comes. Safe to use from any thread.
    /// </summary>
    public sealed class MapDrawQueue
    {
        /// <summary>The columns whose pictures read a column's blocks, as steps from it: the game shades each block by those to
        /// its west and north, and draws the water's edge by all four sides.</summary>
        private static readonly (int X, int Z)[] Readers = { (1, 0), (0, 1), (1, 1), (-1, 0), (0, -1) };

        private readonly object gate = new object();
        private readonly PriorityQueue<(int X, int Z), long> order = new PriorityQueue<(int X, int Z), long>();
        private readonly Dictionary<long, (long Due, bool Changed)> waiting = new Dictionary<long, (long Due, bool Changed)>();
        private readonly HashSet<long> unfinished = new HashSet<long>();

        /// <summary>How many columns wait.</summary>
        public int Count
        {
            get
            {
                lock (gate)
                {
                    return waiting.Count;
                }
            }
        }

        /// <summary>The steps from a column to the ones its own picture reads.</summary>
        public static IEnumerable<(int X, int Z)> Neighbours
        {
            get
            {
                foreach ((int x, int z) in Readers)
                {
                    yield return (-x, -z);
                }
            }
        }

        /// <summary>A chunk of this column reached the player: draws it, and the neighbours that were drawn without it.</summary>
        public void Arrived(int chunkX, int chunkZ, long now)
        {
            lock (gate)
            {
                Add(chunkX, chunkZ, now, false);
                foreach ((int x, int z) in Readers)
                {
                    if (unfinished.Contains(CellKey.Of(chunkX + x, chunkZ + z)))
                    {
                        Add(chunkX + x, chunkZ + z, now, false);
                    }
                }
            }
        }

        /// <summary>Blocks of this column changed: draws it at the given time, and the neighbours too if it then looks different.</summary>
        public void Changed(int chunkX, int chunkZ, long due)
        {
            lock (gate)
            {
                Add(chunkX, chunkZ, due, true);
            }
        }

        /// <summary>Tries a column again at the given time.</summary>
        public void Again(int chunkX, int chunkZ, long due, bool changed)
        {
            lock (gate)
            {
                Add(chunkX, chunkZ, due, changed);
            }
        }

        /// <summary>Draws the columns that read this one, which now looks different.</summary>
        public void Spread(int chunkX, int chunkZ, long due)
        {
            lock (gate)
            {
                foreach ((int x, int z) in Readers)
                {
                    Add(chunkX + x, chunkZ + z, due, false);
                }
            }
        }

        /// <summary>Notes whether a column was drawn with all its neighbours there.</summary>
        public void Finished(int chunkX, int chunkZ, bool finished)
        {
            lock (gate)
            {
                if (finished)
                {
                    unfinished.Remove(CellKey.Of(chunkX, chunkZ));
                }
                else
                {
                    unfinished.Add(CellKey.Of(chunkX, chunkZ));
                }
            }
        }

        /// <summary>Takes the next column that is due, if any.</summary>
        public bool TryTake(long now, out int chunkX, out int chunkZ, out bool changed)
        {
            lock (gate)
            {
                while (order.TryPeek(out (int X, int Z) column, out long due) && due <= now)
                {
                    order.Dequeue();
                    long key = CellKey.Of(column.X, column.Z);

                    // A column moved to an earlier time still has its old place in the order; that one is passed over.
                    if (waiting.TryGetValue(key, out (long Due, bool Changed) state) && state.Due == due)
                    {
                        waiting.Remove(key);
                        (chunkX, chunkZ) = column;
                        changed = state.Changed;
                        return true;
                    }
                }
            }

            chunkX = 0;
            chunkZ = 0;
            changed = false;
            return false;
        }

        private void Add(int chunkX, int chunkZ, long due, bool changed)
        {
            long key = CellKey.Of(chunkX, chunkZ);
            bool queued = waiting.TryGetValue(key, out (long Due, bool Changed) state);
            if (queued && state.Due <= due)
            {
                waiting[key] = (state.Due, state.Changed || changed);
                return;
            }

            waiting[key] = (due, changed || (queued && state.Changed));
            order.Enqueue((chunkX, chunkZ), due);
        }
    }
}
