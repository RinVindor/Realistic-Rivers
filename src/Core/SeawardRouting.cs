using System;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Drainage on a grid whose outlets may stand higher than the ground around them and lie at different distances from
    /// the sea. As in <see cref="FlowRouting"/>, water leaves every hollow over its lowest rim; where several ways out are
    /// equally low, which on flat and filled ground is everywhere, it takes the way that costs least to the sea, in distance
    /// and in ground to climb (which the river then cuts through). Grids that overlap and are given the same levels and
    /// costs at their edges so send their water the same way.
    /// </summary>
    /// <remarks>
    /// Source: Barnes, Lehman and Mulla (2014), "Priority-flood: An optimal depression-filling and watershed-labeling
    /// algorithm for digital elevation models", Computers and Geosciences 62, 117-127, with Dijkstra's cheapest way
    /// in place of the order cells were reached in.
    /// </remarks>
    public sealed class SeawardRouting
    {
        private const float Diagonal = 1.41421356f;

        private static readonly int[] NeighbourX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] NeighbourZ = { 0, 1, 1, 1, 0, -1, -1, -1 };

        private SeawardRouting(int count)
        {
            Levels = new float[count];
            Costs = new float[count];
            Receivers = new int[count];
            Order = new int[count];
        }

        /// <summary>Level water stands at before it can leave each cell: its height, or the rim of the hollow it lies in.</summary>
        public float[] Levels { get; }

        /// <summary>Cost of the way from each cell to the sea.</summary>
        public float[] Costs { get; }

        /// <summary>Index of the neighbour each cell drains into, or <see cref="FlowRouting.NoReceiver"/>.</summary>
        public int[] Receivers { get; }

        /// <summary>Cells in the order they were reached from the outlets, so every cell comes after its receiver.</summary>
        public int[] Order { get; }

        /// <param name="land">The grid.</param>
        /// <param name="outlets">Cells water leaves the grid at.</param>
        /// <param name="outletLevels">Level water must reach to leave at each outlet; its height where that is higher. Read at outlets only; null for their heights.</param>
        /// <param name="outletCosts">Cost of the way on to the sea from each outlet. Read at outlets only; null for none.</param>
        public static SeawardRouting Route(in Land land, bool[] outlets, float[] outletLevels = null, float[] outletCosts = null)
        {
            float[] heights = land.Heights;
            int width = land.Width;
            int height = heights.Length / width;
            var routing = new SeawardRouting(heights.Length);
            float[] levels = routing.Levels;
            float[] costs = routing.Costs;
            Array.Fill(routing.Receivers, FlowRouting.NoReceiver);
            Array.Fill(levels, float.PositiveInfinity);
            var done = new bool[heights.Length];

            // The highest lake on each cell's way, and whether the way runs up into it from lower ground.
            float[] lakes = land.Lakes == null ? null : new float[heights.Length];
            bool[] backed = lakes == null ? null : new bool[heights.Length];
            var open = new FlowRouting.CellQueue();
            uint sequence = 0;
            int reached = 0;
            for (int i = 0; i < heights.Length; i++)
            {
                if (outlets[i])
                {
                    if (lakes != null)
                    {
                        lakes[i] = land.Lakes[i] ? heights[i] : float.NegativeInfinity;
                    }

                    levels[i] = outletLevels == null ? heights[i] : Math.Max(heights[i], outletLevels[i]);
                    costs[i] = outletCosts == null ? 0 : outletCosts[i];
                    open.Enqueue(i, levels[i], costs[i], sequence++);
                }
            }

            while (open.Count > 0)
            {
                int cell = open.Dequeue();
                if (done[cell])
                {
                    continue;
                }

                done[cell] = true;
                routing.Order[reached++] = cell;
                int cellX = cell % width;
                int cellZ = cell / width;
                for (int direction = 0; direction < NeighbourX.Length; direction++)
                {
                    int nx = cellX + NeighbourX[direction];
                    int nz = cellZ + NeighbourZ[direction];
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                    {
                        continue;
                    }

                    int neighbour = nz * width + nx;
                    if (done[neighbour] || outlets[neighbour])
                    {
                        continue;
                    }

                    float climb = Math.Max(0, heights[cell] - heights[neighbour]);
                    float lake = lakes == null ? float.NegativeInfinity : lakes[cell];
                    bool under = lakes != null && (backed[cell] || heights[neighbour] < lake - LakeStep);
                    float below = levels[cell] + (under && !backed[cell] ? land.LakeRise : 0);
                    float level = Math.Max(heights[neighbour], below);
                    float length = NeighbourX[direction] != 0 && NeighbourZ[direction] != 0 ? Diagonal : 1;
                    float cost = costs[cell] + land.StepCosts[neighbour] * length + climb * land.ClimbCost;

                    // Ground above the water level here was already reached from a cell as low or lower: it drains there.
                    bool flooded = heights[neighbour] <= below;
                    if (level < levels[neighbour] || (level == levels[neighbour] && flooded && cost < costs[neighbour]))
                    {
                        levels[neighbour] = level;
                        costs[neighbour] = cost;
                        routing.Receivers[neighbour] = cell;
                        if (lakes != null)
                        {
                            lakes[neighbour] = land.Lakes[neighbour] ? Math.Max(heights[neighbour], lake) : lake;
                            backed[neighbour] = under && flooded;
                        }

                        open.Enqueue(neighbour, level, cost, sequence++);
                    }
                }
            }

            // Cells no outlet could reach (only possible with no outlets at all) drain nowhere.
            for (int i = 0; i < heights.Length; i++)
            {
                if (!done[i])
                {
                    levels[i] = heights[i];
                    routing.Order[reached++] = i;
                }
            }

            return routing;
        }

        /// <summary>
        /// How far a lake may stand over the cell beside it, in units of height, and still take in its water at no extra
        /// cost: grids round heights, and shores are uneven.
        /// </summary>
        private const float LakeStep = 2;

        /// <summary>What <see cref="Route"/> reads of a grid's land.</summary>
        public readonly struct Land
        {
            /// <param name="width">Cells along x.</param>
            /// <param name="heights">Cell heights, row-major (index = z * width + x); a lake's surface where there is one.</param>
            /// <param name="stepCosts">Cost of crossing each cell, for a step of one cell's side.</param>
            /// <param name="climbCost">Cost of each unit of height a way to the sea climbs.</param>
            /// <param name="lakes">Cells under a lake above the sea, or null where that is not known.</param>
            /// <param name="lakeRise">
            /// How much higher another way out may be, in units of height, for water to take it rather than run up into a
            /// lake that stands above its ground.
            /// </param>
            public Land(int width, float[] heights, float[] stepCosts, float climbCost, bool[] lakes = null, float lakeRise = 0)
            {
                Width = width;
                Heights = heights;
                StepCosts = stepCosts;
                ClimbCost = climbCost;
                Lakes = lakes;
                LakeRise = lakeRise;
            }

            public int Width { get; }

            public float[] Heights { get; }

            public float[] StepCosts { get; }

            public float ClimbCost { get; }

            public bool[] Lakes { get; }

            public float LakeRise { get; }
        }
    }
}
