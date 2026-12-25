using System;

namespace RealisticRivers.Core
{
    /// <summary>
    /// River incision on a height grid: the stream power law, height change = -K A^m S^n, solved with the implicit
    /// method that needs only one pass from the outlets upstream per time step. Run with no uplift, so it only cuts
    /// valleys into land that vanilla has already built.
    /// </summary>
    /// <remarks>
    /// Source: Braun and Willett (2013), "A very efficient O(n), implicit and parallel method to solve the stream power
    /// equation governing fluvial incision and landscape evolution", Geomorphology 180-181, 170-179. With n = 1 their
    /// update for a cell i draining into r is h_i = (h_i + F h_r) / (1 + F), F = K dt A_i^m / distance(i, r).
    /// m = 0.5, n = 1: Whipple and Tucker (1999), "Dynamics of the stream-power river incision model", JGR 104(B8),
    /// give m/n of 0.35 to 0.6.
    /// </remarks>
    public static class StreamPowerErosion
    {
        /// <summary>Drainage area exponent.</summary>
        public const double AreaExponent = 0.5;

        /// <summary>
        /// Time steps per run. Not in the source; enough for incision to work its way from the coast into the hills
        /// at the strengths used here, while a 16 km tile still erodes in about a second.
        /// </summary>
        public const int Steps = 40;

        /// <summary>Flow is routed again every this many steps, as valleys deepen and capture neighbours.</summary>
        public const int RouteEvery = 5;

        /// <summary>
        /// Incision per step for K = 1 and 1 km² of drainage over one cell length, in the same units as the heights.
        /// Not in the source; tuned on predicted vanilla terrain so hills are cut by gullies and valleys some 5 to 30
        /// blocks deep, soft rock more than hard, while vanilla's lowland (mostly within a few blocks of sea level)
        /// barely changes.
        /// </summary>
        public const double BaseRate = 0.1;

        /// <summary>Layers of rock hardness stored per cell, each <see cref="LayerThickness"/> blocks deep.</summary>
        public const int Layers = 16;

        /// <summary>Depth of each stored layer of rock hardness, in blocks.</summary>
        public const int LayerThickness = 4;

        /// <summary>
        /// Lowers the heights in place.
        /// </summary>
        /// <param name="heights">Cell heights in blocks, row-major; changed in place.</param>
        /// <param name="isOutlet">Cells that take flow out of the grid (sea, large lakes); never cut.</param>
        /// <param name="floor">Lowest height each cell may be cut to.</param>
        /// <param name="wetAreaKm2">Each cell's own rain-weighted area in km².</param>
        /// <param name="erodibility">
        /// Relative K per cell and depth layer: index cell * <see cref="Layers"/> + layer, layer = depth cut so far /
        /// <see cref="LayerThickness"/>, the last layer repeating below.
        /// </param>
        /// <param name="strength">Multiplies the time eroded; 0 does nothing.</param>
        /// <param name="flatPreference">Passed to the flow routing; see <see cref="FlowRouting.Route"/>.</param>
        public static void Run(int width, int height, float[] heights, bool[] isOutlet, float[] floor, double[] wetAreaKm2, float[] erodibility, double strength, float[] flatPreference)
        {
            if (strength <= 0)
            {
                return;
            }

            int count = width * height;
            var original = (float[])heights.Clone();
            int[] receivers = null;
            int[] order = null;
            double[] area = null;
            double rate = BaseRate * strength;
            for (int step = 0; step < Steps; step++)
            {
                if (step % RouteEvery == 0)
                {
                    FlowRouting.Route(width, height, heights, isOutlet, true, flatPreference, out _, out receivers, out order);
                    area = FlowRouting.Accumulate(receivers, order, wetAreaKm2);
                }

                // Downstream cells first, so each cell sees its receiver's new height (the implicit update).
                for (int k = 0; k < count; k++)
                {
                    int cell = order[k];
                    int receiver = receivers[cell];
                    if (receiver == FlowRouting.NoReceiver || isOutlet[cell])
                    {
                        continue;
                    }

                    float own = heights[cell];
                    float below = heights[receiver];
                    if (own <= below)
                    {
                        // A filled hollow or flat: water stands here and does not cut.
                        continue;
                    }

                    bool diagonal = cell % width != receiver % width && cell / width != receiver / width;
                    double distance = diagonal ? Math.Sqrt(2) : 1.0;
                    int layer = Math.Min(Layers - 1, (int)((original[cell] - own) / LayerThickness));
                    double factor = rate * erodibility[cell * Layers + layer] * Math.Pow(area[cell], AreaExponent) / distance;
                    float lowered = (float)((own + factor * below) / (1 + factor));
                    heights[cell] = Math.Max(lowered, floor[cell]);
                }
            }
        }

        /// <summary>
        /// Widens cut valleys: each cell is cut at least as deep as a weighted average of the cuts around it, so the
        /// valley sides lean back from the river instead of standing as one-cell slots. Not in the source; a stand-in
        /// for hillslope processes, applied to the cut rather than the land so vanilla's own hills keep their shape.
        /// </summary>
        /// <param name="cut">Depth cut per cell (0 or more), changed in place.</param>
        /// <param name="passes">Each pass reaches one cell further from the river.</param>
        public static void WidenValleys(int width, int height, float[] cut, bool[] isOutlet, int passes)
        {
            var next = new float[cut.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                for (int z = 0; z < height; z++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int cell = z * width + x;
                        if (isOutlet[cell])
                        {
                            next[cell] = 0;
                            continue;
                        }

                        double sum = 0;
                        double weights = 0;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx;
                                int nz = z + dz;
                                if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                                {
                                    continue;
                                }

                                double weight = dx == 0 && dz == 0 ? 4 : dx == 0 || dz == 0 ? 2 : 1;
                                sum += cut[nz * width + nx] * weight;
                                weights += weight;
                            }
                        }

                        next[cell] = Math.Max(cut[cell], (float)(sum / weights));
                    }
                }

                Array.Copy(next, cut, cut.Length);
            }
        }
    }
}
