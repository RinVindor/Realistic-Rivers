using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Grows a landscape on a grid the way real ones form: the land rises at each cell's uplift rate while rivers cut
    /// it down by the stream power law and hillslopes creep downhill, until rising and wearing roughly balance. Closed
    /// hollows fill to their spill height (lakes) and slowly silt up. The result has connected ridges, valleys that
    /// branch into tributaries, and rivers that run all the way to the sea or a lake, because water shaped all of it.
    /// </summary>
    /// <remarks>
    /// Sources: the implicit stream power solver of Braun and Willett (2013), Geomorphology 180-181, 170-179 (see
    /// <see cref="StreamPowerErosion"/>); linear hillslope diffusion (Culling 1960; Roering et al. 1999, Water Resources
    /// Research 35(3) use its nonlinear form); priority-flood lake filling of Barnes et al. (2014) (see
    /// <see cref="FlowRouting"/>). Uplift against stream power reaching a steady state: Whipple and Tucker (1999), JGR
    /// 104(B8), 17661-17674. The rates below are in game units and tuned for game heights, not taken from a source.
    /// </remarks>
    public sealed class LandscapeSimulation
    {
        /// <summary>Drainage area exponent m (n = 1), as in <see cref="StreamPowerErosion.AreaExponent"/>.</summary>
        public const double AreaExponent = StreamPowerErosion.AreaExponent;

        /// <summary>
        /// Drainage area, in km², below which ground wears at the rate of this area: above a channel head, hillslope
        /// processes rather than a stream carry the material, and they do not slow as the area gets small. Without this
        /// a fine grid's tiny areas would make every slope between valleys far steeper (and the land far higher) than a
        /// coarse grid's of the same land. Not from a source; about one coarse cell.
        /// </summary>
        public const double ChannelHeadKm2 = 0.1;

        /// <summary>Distance, in blocks, that slopes in the incision rate are measured over.</summary>
        public const double SlopeLength = 64;

        private static readonly double Sqrt2 = Math.Sqrt(2);

        public LandscapeSimulation(int width, int height, double cellBlocks)
        {
            Width = width;
            Height = height;
            CellBlocks = cellBlocks;
            int count = width * height;
            Heights = new float[count];
            Uplift = new float[count];
            Erodibility = new float[count];
            IsSea = new bool[count];
            Pinned = new bool[count];
            Array.Fill(Erodibility, 1f);
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>Side of one cell, in blocks.</summary>
        public double CellBlocks { get; }

        /// <summary>Ground height of each cell relative to sea level, in blocks; the starting land, changed by <see cref="Run"/>.</summary>
        public float[] Heights { get; }

        /// <summary>Uplift per step, in blocks.</summary>
        public float[] Uplift { get; }

        /// <summary>Relative erodibility K of each cell's rock, 1 for average rock.</summary>
        public float[] Erodibility { get; }

        /// <summary>Sea cells: fixed base level, water leaves the grid there.</summary>
        public bool[] IsSea { get; }

        /// <summary>Cells whose height is held as given (the edges of a tile, set from the coarse layer); water leaves the grid there too.</summary>
        public bool[] Pinned { get; }

        /// <summary>Heights with lakes filled to their spill level, after <see cref="Run"/>.</summary>
        public float[] Filled { get; private set; }

        /// <summary>Upstream drainage area of each cell in km², after <see cref="Run"/>.</summary>
        public double[] DrainageKm2 { get; private set; }

        /// <summary>The cell each cell drains into, or <see cref="FlowRouting.NoReceiver"/>, after <see cref="Run"/>.</summary>
        public int[] Receivers { get; private set; }

        /// <summary>
        /// Runs the simulation.
        /// </summary>
        /// <param name="steps">Time steps.</param>
        /// <param name="incision">
        /// Stream power rate per step for K = 1 and 1 km² of drainage, with slope measured per <see cref="SlopeLength"/>
        /// blocks, so the same rate gives the same land at any cell size.
        /// </param>
        /// <param name="diffusion">Hillslope diffusion per step, in blocks² (held under a stable share of a cell).</param>
        /// <param name="silting">Share of a lake's depth filled with sediment per step.</param>
        /// <param name="seaFloor">Height sea cells are held at, in blocks below sea level (negative).</param>
        public void Run(int steps, double incision, double diffusion, double silting, float seaFloor)
        {
            int count = Width * Height;
            double cellKm2 = CellBlocks * CellBlocks / 1e6;
            var ownArea = new double[count];
            Array.Fill(ownArea, cellKm2);
            var outlet = new bool[count];
            for (int i = 0; i < count; i++)
            {
                outlet[i] = IsSea[i] || Pinned[i];
                if (IsSea[i])
                {
                    Heights[i] = Math.Min(Heights[i], seaFloor);
                }
            }

            double slopeCells = CellBlocks / SlopeLength;
            diffusion = Math.Clamp(diffusion / (CellBlocks * CellBlocks), 0, 0.2);
            var laplace = new float[count];
            var filled = new float[count];
            var receivers = new int[count];
            var order = new int[count];
            var area = new double[count];
            var buffers = new FlowRouting.RoutingBuffers();
            for (int step = 0; step < steps; step++)
            {
                FlowRouting.Route(Width, Height, Heights, outlet, false, null, filled, receivers, order, buffers);
                ScatterReceivers(step, outlet, filled, receivers);
                FlowRouting.Accumulate(receivers, order, ownArea, area);

                for (int i = 0; i < count; i++)
                {
                    if (!outlet[i])
                    {
                        Heights[i] += Uplift[i];
                    }
                }

                // Downstream first, so each cell sees its receiver's new height (the implicit update).
                for (int k = 0; k < count; k++)
                {
                    int cell = order[k];
                    int receiver = receivers[cell];
                    if (receiver == FlowRouting.NoReceiver || outlet[cell])
                    {
                        continue;
                    }

                    if (filled[cell] > Heights[cell] - Uplift[cell] + 1e-3f)
                    {
                        // Under a lake: sediment settles instead of the bed being cut.
                        Heights[cell] += (float)(silting * (filled[cell] - Heights[cell]));
                        continue;
                    }

                    // Base level is the receiver's ground, or the water surface of the lake it drains into.
                    // Rivers cut down to the sea's surface, not its floor: land beside the sea never wears below sea level.
                    float below = Math.Max(Heights[receiver], filled[receiver]);
                    if (IsSea[receiver])
                    {
                        below = Math.Max(below, 0);
                    }

                    if (Heights[cell] <= below)
                    {
                        continue;
                    }

                    bool diagonal = cell % Width != receiver % Width && cell / Width != receiver / Width;
                    double distance = diagonal ? Sqrt2 : 1.0;
                    double factor = incision * Erodibility[cell] * AreaPower(Math.Max(area[cell], ChannelHeadKm2)) / (distance * slopeCells);
                    Heights[cell] = (float)((Heights[cell] + factor * below) / (1 + factor));
                }

                if (diffusion > 0)
                {
                    Diffuse(outlet, laplace, (float)diffusion);
                }
            }

            FlowRouting.Route(Width, Height, Heights, outlet, false, null, filled, receivers, order, buffers);
            Filled = filled;
            Receivers = receivers;
            DrainageKm2 = FlowRouting.Accumulate(receivers, order, ownArea, area);
        }

        /// <summary>Drainage area raised to <see cref="AreaExponent"/>; a square root for the usual m = 0.5, which is far cheaper than a general power.</summary>
        private static double AreaPower(double area)
        {
            return AreaExponent == 0.5 ? Math.Sqrt(area) : Math.Pow(area, AreaExponent);
        }

        /// <summary>
        /// Lets water on open slopes take any lower neighbour, picked at random each step with odds rising steeply with
        /// the drop, instead of always the single lowest one. Always taking the lowest sends water down a smooth face
        /// in dead straight parallel lines along the grid, which never join; real flow wanders, so neighbouring
        /// gullies capture each other and the face breaks into branching valleys. Lake cells keep their spill route.
        /// </summary>
        private void ScatterReceivers(int step, bool[] outlet, float[] filled, int[] receivers)
        {
            Span<int> candidates = stackalloc int[8];
            Span<double> odds = stackalloc double[8];
            for (int cell = 0; cell < receivers.Length; cell++)
            {
                if (outlet[cell] || filled[cell] > Heights[cell])
                {
                    continue;
                }

                int x = cell % Width;
                int z = cell / Width;
                int found = 0;
                double total = 0;
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx;
                        int nz = z + dz;
                        if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= Width || nz >= Height)
                        {
                            continue;
                        }

                        int neighbour = nz * Width + nx;
                        double drop = Heights[cell] - filled[neighbour];
                        if (drop <= 0)
                        {
                            continue;
                        }

                        double slope = drop / (dx != 0 && dz != 0 ? Sqrt2 : 1.0);
                        candidates[found] = neighbour;
                        odds[found] = slope * slope;
                        total += odds[found];
                        found++;
                    }
                }

                if (found < 2)
                {
                    continue;
                }

                double pick = ValueNoise.Hash(step, x, z) * total;
                for (int k = 0; k < found; k++)
                {
                    pick -= odds[k];
                    if (pick <= 0 || k == found - 1)
                    {
                        receivers[cell] = candidates[k];
                        break;
                    }
                }
            }
        }

        /// <summary>A cell's height for hillslope creep: the sea's surface for sea cells, so slopes creep down to the shore, not the sea floor.</summary>
        private float Level(int cell)
        {
            return IsSea[cell] ? Math.Max(Heights[cell], 0) : Heights[cell];
        }

        private void Diffuse(bool[] outlet, float[] laplace, float rate)
        {
            for (int z = 0; z < Height; z++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = z * Width + x;
                    float centre = Level(i);
                    float sum = 0;
                    int n = 0;
                    if (x > 0)
                    {
                        sum += Level(i - 1);
                        n++;
                    }

                    if (x < Width - 1)
                    {
                        sum += Level(i + 1);
                        n++;
                    }

                    if (z > 0)
                    {
                        sum += Level(i - Width);
                        n++;
                    }

                    if (z < Height - 1)
                    {
                        sum += Level(i + Width);
                        n++;
                    }

                    laplace[i] = sum - n * centre;
                }
            }

            for (int i = 0; i < laplace.Length; i++)
            {
                if (!outlet[i])
                {
                    Heights[i] += rate * laplace[i];
                }
            }
        }
    }
}
