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
        /// <param name="filledHeights">Heights with depressions raised to their spill level, plus a small rise so water always runs downhill.</param>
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
            var visited = new bool[count];
            var open = new PriorityQueue<int, (float, float, int)>();
            int sequence = 0;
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
                    open.Enqueue(i, (heights[i], 0f, sequence++));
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
                        open.Enqueue(neighbour, (heights[neighbour], 0f, sequence++));
                    }
                    else if (flatPreference != null)
                    {
                        // Flat or filled: same level as the cell it drains into, ordered by preference.
                        filledHeights[neighbour] = cellHeight;
                        open.Enqueue(neighbour, (cellHeight, flatPreference[neighbour], sequence++));
                    }
                    else
                    {
                        // A tiny rise keeps water running away from the spill point.
                        filledHeights[neighbour] = MathF.BitIncrement(cellHeight);
                        open.Enqueue(neighbour, (filledHeights[neighbour], 0f, sequence++));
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

        /// <summary>Sums each cell's own contribution into every cell downstream of it.</summary>
        public static double[] Accumulate(int[] receivers, int[] order, double[] contribution)
        {
            var accumulated = (double[])contribution.Clone();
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
    }
}
