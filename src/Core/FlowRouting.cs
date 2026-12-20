using System;
using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Drainage on a grid: priority-flood depression filling that also assigns every cell the neighbour it drains
    /// into, followed by upstream area accumulation. Every non-outlet cell ends up draining to an outlet.
    /// </summary>
    /// <remarks>
    /// Source: Barnes, Lehman and Mulla (2014), "Priority-flood: An optimal depression-filling and watershed-labeling
    /// algorithm for digital elevation models", Computers and Geosciences 62, 117-127.
    /// </remarks>
    public static class FlowRouting
    {
        /// <summary>Receiver value of an outlet cell (sea or map edge): it drains nowhere.</summary>
        public const int NoReceiver = -1;

        private static readonly int[] NeighbourX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] NeighbourZ = { 0, 1, 1, 1, 0, -1, -1, -1 };

        /// <summary>
        /// Fills depressions and routes flow. Outlets are the cells marked in <paramref name="isOutlet"/>, plus the grid
        /// edge when <paramref name="edgesAreOutlets"/> is set.
        /// </summary>
        /// <param name="heights">Cell heights, row-major (index = z * width + x).</param>
        /// <param name="filledHeights">
        /// Heights with depressions raised to their spill level. Without <paramref name="flatPreference"/> each filled cell
        /// also gets a tiny rise over the cell it drains into, so water always runs downhill; with it, flats stay level.
        /// </param>
        /// <param name="receivers">Index of the neighbour each cell drains into, or <see cref="NoReceiver"/>.</param>
        /// <param name="order">Cells in the order they were reached from the outlets, so every cell comes after its receiver.</param>
        /// <param name="flatPreference">
        /// Optional value per cell, used only on flat and filled ground: there the cells with lower values are reached
        /// first, so water follows the low values instead of running in straight lines from the spill point.
        /// </param>
        public static void Route(int width, int height, float[] heights, bool[] isOutlet, bool edgesAreOutlets, float[] flatPreference, out float[] filledHeights, out int[] receivers, out int[] order)
        {
            int count = width * height;
            filledHeights = new float[count];
            receivers = new int[count];
            order = new int[count];
            Route(width, height, heights, isOutlet, edgesAreOutlets, flatPreference, filledHeights, receivers, order, new RoutingBuffers());
        }

        /// <summary>
        /// As the other overload, writing into arrays the caller owns (each the grid's size) and reusing
        /// <paramref name="buffers"/>, so a simulation that routes every step does not allocate every step.
        /// </summary>
        public static void Route(int width, int height, float[] heights, bool[] isOutlet, bool edgesAreOutlets, float[] flatPreference, float[] filledHeights, int[] receivers, int[] order, RoutingBuffers buffers)
        {
            int count = width * height;
            bool[] visited = buffers.Visited(count);
            if (flatPreference == null)
            {
                RouteRising(width, height, heights, isOutlet, edgesAreOutlets, filledHeights, receivers, order, visited, buffers.Rising);
                return;
            }

            CellQueue open = buffers.Queue;
            open.Clear();
            uint sequence = 0;
            int orderCount = 0;

            for (int i = 0; i < count; i++)
            {
                int x = i % width;
                int z = i / width;
                bool edge = x == 0 || z == 0 || x == width - 1 || z == height - 1;
                if ((isOutlet != null && isOutlet[i]) || (edgesAreOutlets && edge))
                {
                    visited[i] = true;
                    receivers[i] = NoReceiver;
                    filledHeights[i] = heights[i];
                    open.Enqueue(i, heights[i], 0f, sequence++);
                }
            }

            while (open.Count > 0)
            {
                int cell = open.Dequeue();
                order[orderCount++] = cell;
                int cellX = cell % width;
                int cellZ = cell / width;
                float cellHeight = filledHeights[cell];
                for (int direction = 0; direction < NeighbourX.Length; direction++)
                {
                    int nx = cellX + NeighbourX[direction];
                    int nz = cellZ + NeighbourZ[direction];
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                    {
                        continue;
                    }

                    int neighbour = nz * width + nx;
                    if (visited[neighbour])
                    {
                        continue;
                    }

                    visited[neighbour] = true;
                    receivers[neighbour] = cell;
                    if (heights[neighbour] > cellHeight)
                    {
                        filledHeights[neighbour] = heights[neighbour];
                        open.Enqueue(neighbour, heights[neighbour], 0f, sequence++);
                    }
                    else if (flatPreference != null)
                    {
                        // Flat or filled: same level as the cell it drains into, ordered by preference.
                        filledHeights[neighbour] = cellHeight;
                        open.Enqueue(neighbour, cellHeight, flatPreference[neighbour], sequence++);
                    }
                    else
                    {
                        // A tiny rise keeps water running away from the spill point.
                        filledHeights[neighbour] = MathF.BitIncrement(cellHeight);
                        open.Enqueue(neighbour, filledHeights[neighbour], 0f, sequence++);
                    }
                }
            }

            // Cells no outlet could reach (only possible with no outlets at all) drain nowhere.
            for (int i = 0; i < count; i++)
            {
                if (!visited[i])
                {
                    receivers[i] = NoReceiver;
                    filledHeights[i] = heights[i];
                    order[orderCount++] = i;
                }
            }
        }

        /// <summary>
        /// <see cref="Route(int, int, float[], bool[], bool, float[], float[], int[], int[], RoutingBuffers)"/> without a
        /// flat preference. Here every cell is queued strictly higher than the cell it is reached from, so the queue only
        /// ever rises and a radix heap can hold it: the same cells in the same order (height, then the order added), at
        /// a fraction of a general heap's cost.
        /// </summary>
        private static void RouteRising(int width, int height, float[] heights, bool[] isOutlet, bool edgesAreOutlets, float[] filledHeights, int[] receivers, int[] order, bool[] visited, RisingQueue open)
        {
            int count = width * height;
            open.Clear();
            int orderCount = 0;
            for (int z = 0, i = 0; z < height; z++)
            {
                bool edgeRow = z == 0 || z == height - 1;
                for (int x = 0; x < width; x++, i++)
                {
                    bool edge = edgeRow || x == 0 || x == width - 1;
                    if ((isOutlet != null && isOutlet[i]) || (edgesAreOutlets && edge))
                    {
                        visited[i] = true;
                        receivers[i] = NoReceiver;
                        filledHeights[i] = heights[i];
                    }
                }
            }

            // Outlets among outlets only (open sea far from the coast) reach no other cell, so they need no turn in the
            // queue: they go first in the order, and every other cell keeps its place relative to the rest.
            for (int z = 0, i = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++, i++)
                {
                    if (!visited[i])
                    {
                        continue;
                    }

                    if (AmongOutlets(width, height, x, z, visited))
                    {
                        order[orderCount++] = i;
                    }
                    else
                    {
                        open.Enqueue(i, heights[i]);
                    }
                }
            }

            // Neighbour offsets in the same order as NeighbourX and NeighbourZ, so cells are reached in the same order.
            Span<int> offsets = stackalloc int[8];
            for (int direction = 0; direction < offsets.Length; direction++)
            {
                offsets[direction] = NeighbourZ[direction] * width + NeighbourX[direction];
            }

            while (open.Count > 0)
            {
                int cell = open.Dequeue();
                order[orderCount++] = cell;
                int cellZ = cell / width;
                int cellX = cell - cellZ * width;
                float cellHeight = filledHeights[cell];
                bool inside = cellX > 0 && cellZ > 0 && cellX < width - 1 && cellZ < height - 1;
                for (int direction = 0; direction < offsets.Length; direction++)
                {
                    if (!inside)
                    {
                        int nx = cellX + NeighbourX[direction];
                        int nz = cellZ + NeighbourZ[direction];
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                        {
                            continue;
                        }
                    }

                    int neighbour = cell + offsets[direction];
                    if (visited[neighbour])
                    {
                        continue;
                    }

                    visited[neighbour] = true;
                    receivers[neighbour] = cell;

                    // Higher ground keeps its height; lower ground is filled to just above this cell, so water runs away from the spill point.
                    float ground = heights[neighbour];
                    float level = ground > cellHeight ? ground : MathF.BitIncrement(cellHeight);
                    filledHeights[neighbour] = level;
                    open.Enqueue(neighbour, level);
                }
            }

            for (int i = 0; i < count; i++)
            {
                if (!visited[i])
                {
                    receivers[i] = NoReceiver;
                    filledHeights[i] = heights[i];
                    order[orderCount++] = i;
                }
            }
        }

        /// <summary>Whether every neighbour of a cell inside the grid is already reached (an outlet).</summary>
        private static bool AmongOutlets(int width, int height, int x, int z, bool[] visited)
        {
            for (int direction = 0; direction < NeighbourX.Length; direction++)
            {
                int nx = x + NeighbourX[direction];
                int nz = z + NeighbourZ[direction];
                if (nx >= 0 && nz >= 0 && nx < width && nz < height && !visited[nz * width + nx])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Sums each cell's own contribution into every cell downstream of it.</summary>
        public static double[] Accumulate(int[] receivers, int[] order, double[] contribution)
        {
            return Accumulate(receivers, order, contribution, new double[contribution.Length]);
        }

        /// <summary>As the other overload, writing into <paramref name="accumulated"/> (the grid's size), which it returns.</summary>
        public static double[] Accumulate(int[] receivers, int[] order, double[] contribution, double[] accumulated)
        {
            Array.Copy(contribution, accumulated, contribution.Length);
            for (int i = order.Length - 1; i >= 0; i--)
            {
                int cell = order[i];
                int receiver = receivers[cell];
                if (receiver != NoReceiver)
                {
                    accumulated[receiver] += accumulated[cell];
                }
            }

            return accumulated;
        }

        /// <summary>Working memory for <see cref="Route(int, int, float[], bool[], bool, float[], float[], int[], int[], RoutingBuffers)"/>; one per thread.</summary>
        public sealed class RoutingBuffers
        {
            private bool[] visited = Array.Empty<bool>();

            internal CellQueue Queue { get; } = new CellQueue();

            internal RisingQueue Rising { get; } = new RisingQueue();

            internal bool[] Visited(int count)
            {
                if (visited.Length != count)
                {
                    visited = new bool[count];
                }
                else
                {
                    Array.Clear(visited);
                }

                return visited;
            }
        }

        /// <summary>
        /// Binary min-heap of cells ordered by height, then flat preference, then the order they were added. Every key
        /// is unique (the order added breaks ties), so cells come out in exactly the order a general priority queue
        /// with the same keys gives, at a fraction of the cost: the keys are packed into two integers.
        /// </summary>
        internal sealed class CellQueue
        {
            private Entry[] entries = new Entry[1024];

            public int Count { get; private set; }

            public void Clear()
            {
                Count = 0;
            }

            public void Enqueue(int cell, float height, float preference, uint sequence)
            {
                if (Count == entries.Length)
                {
                    Array.Resize(ref entries, entries.Length * 2);
                }

                var entry = new Entry(((ulong)Sortable(height) << 32) | Sortable(preference), sequence, cell);
                int at = Count++;
                while (at > 0)
                {
                    int parent = (at - 1) >> 1;
                    if (!entry.Before(entries[parent]))
                    {
                        break;
                    }

                    entries[at] = entries[parent];
                    at = parent;
                }

                entries[at] = entry;
            }

            public int Dequeue()
            {
                int cell = entries[0].Cell;
                Entry last = entries[--Count];
                int at = 0;
                int count = Count;
                while (true)
                {
                    int child = 2 * at + 1;
                    if (child >= count)
                    {
                        break;
                    }

                    if (child + 1 < count && entries[child + 1].Before(entries[child]))
                    {
                        child++;
                    }

                    if (!entries[child].Before(last))
                    {
                        break;
                    }

                    entries[at] = entries[child];
                    at = child;
                }

                if (count > 0)
                {
                    entries[at] = last;
                }

                return cell;
            }

            /// <summary>A float's bits turned so unsigned order is numeric order; 0 and -0 compare equal, as floats do.</summary>
            internal static uint Sortable(float value)
            {
                uint bits = BitConverter.SingleToUInt32Bits(value == 0f ? 0f : value);
                return (bits & 0x80000000u) != 0 ? ~bits : bits | 0x80000000u;
            }

            private readonly struct Entry
            {
                public Entry(ulong key, uint sequence, int cell)
                {
                    Key = key;
                    Sequence = sequence;
                    Cell = cell;
                }

                public ulong Key { get; }

                public uint Sequence { get; }

                public int Cell { get; }

                public bool Before(Entry other)
                {
                    return Key < other.Key || (Key == other.Key && Sequence < other.Sequence);
                }
            }
        }

        /// <summary>
        /// Radix heap (Ahuja, Mehlhorn, Orlin and Tarjan 1990, "Faster algorithms for the shortest path problem",
        /// Journal of the ACM 37(2)) over heights. Valid only while no height added is below the last one taken out,
        /// which <see cref="RouteRising"/> guarantees. Each bucket keeps the order cells were added in, and equal heights
        /// share a bucket, so cells of equal height come out in the order they were added, as with a general queue keyed
        /// on height and then the order added.
        /// </summary>
        internal sealed class RisingQueue
        {
            private const int Buckets = 33;

            /// <summary>Each bucket's entries, oldest first: the sortable height in the high half, the cell in the low half.</summary>
            private readonly ulong[][] entries = new ulong[Buckets][];
            private readonly int[] sizes = new int[Buckets];
            private int head;
            private uint last;

            public RisingQueue()
            {
                for (int b = 0; b < Buckets; b++)
                {
                    entries[b] = new ulong[64];
                }
            }

            public int Count { get; private set; }

            public void Clear()
            {
                Array.Clear(sizes);
                Count = 0;
                head = 0;
                last = 0;
            }

            public void Enqueue(int cell, float height)
            {
                uint key = CellQueue.Sortable(height);
                Add(Bucket(key), ((ulong)key << 32) | (uint)cell);
                Count++;
            }

            public int Dequeue()
            {
                if (head == sizes[0])
                {
                    sizes[0] = 0;
                    head = 0;
                    int b = 1;
                    while (sizes[b] == 0)
                    {
                        b++;
                    }

                    ulong[] bucket = entries[b];
                    int size = sizes[b];
                    ulong lowest = bucket[0];
                    for (int k = 1; k < size; k++)
                    {
                        if (bucket[k] < lowest)
                        {
                            lowest = bucket[k];
                        }
                    }

                    // Comparing whole entries finds the lowest height (ties on the cell do not matter: only the height is kept).
                    last = (uint)(lowest >> 32);
                    sizes[b] = 0;
                    for (int k = 0; k < size; k++)
                    {
                        ulong entry = bucket[k];
                        Add(Bucket((uint)(entry >> 32)), entry);
                    }
                }

                // Bucket 0 holds the cells at exactly the last height, oldest first.
                Count--;
                return (int)(uint)entries[0][head++];
            }

            private int Bucket(uint key)
            {
                uint differ = key ^ last;
                return differ == 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount(differ);
            }

            private void Add(int bucket, ulong entry)
            {
                int size = sizes[bucket];
                ulong[] items = entries[bucket];
                if (size == items.Length)
                {
                    Array.Resize(ref entries[bucket], size * 2);
                    items = entries[bucket];
                }

                items[size] = entry;
                sizes[bucket] = size + 1;
            }
        }
    }
}
