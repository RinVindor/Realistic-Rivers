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

        /// <summary>Glacial erosion rate, as <c>incision</c> is for streams, as a multiple of the stream rate (see <see cref="IceLine"/>).</summary>
        public const double IceIncision = 2.5;

        /// <summary>
        /// Ice flux, in km² of ice per step, from which ice is a valley glacier that cuts its bed and spreads across its
        /// valley. Thinner ice (the snowfields and ice caps on summits and high slopes) barely moves and wears little: it
        /// leaves the work there to streams and creep, so the peaks between glaciers keep standing.
        /// </summary>
        public const double GlacierKm2 = 0.5;

        /// <summary>Height above (below) the equilibrium line, in blocks, at which a cell gains (loses) a full cell of ice each step.</summary>
        public const double BalanceRange = 30;

        /// <summary>Most ice a cell gains each step high above the equilibrium line, in cells' worth.</summary>
        public const double MostGain = 2;

        /// <summary>Most ice a cell loses each step below the equilibrium line, in cells' worth, as a multiple of one cell's worth.</summary>
        public const double MostMelt = 0.5;

        /// <summary>Ice thickness, in blocks, of a glacier fed by 1 km² of ice.</summary>
        public const double IceThickness = 14;

        /// <summary>How thickness grows with the ice feeding a glacier: as its flux to this power.</summary>
        public const double ThicknessExponent = 0.3;

        /// <summary>Ice floats, and stops cutting its bed, in water deeper than this share of its thickness.</summary>
        public const double FloatShare = 0.9;

        /// <summary>Fall of the ice surface away from a glacier's centre line, in blocks per block: sets how far the ice spreads across its valley.</summary>
        public const double IceSurfaceSlope = 0.05;

        /// <summary>Share of its height above the glacier's bed that ice-covered valley side loses each step, under full ice (the valley widens into a U).</summary>
        public const double SideWear = 0.004;

        /// <summary>Ice cover, in blocks, under which a valley side wears at the full <see cref="SideWear"/>.</summary>
        public const double FullWearCover = 12;

        private static readonly double Sqrt2 = Math.Sqrt(2);

        /// <summary>Bands of rows the per-cell steps that do not depend on each other are split into, run side by side.</summary>
        private static readonly int RowBands = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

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

        /// <summary>
        /// The ice age's equilibrium line at each cell, in blocks above sea level, or null for no glaciers. Above it snow
        /// builds up into ice that flows down the valleys (by the same routes as water) until it has melted away below
        /// the line. A glacier cuts its bed faster than a stream and, unlike a stream, below the level it flows into, so
        /// glaciers that reach the sea carve their valleys below sea level (fjords, once the sea floods them); the ice
        /// also spreads across its valley and wears the sides back, widening the valley into a U with a broad floor.
        /// </summary>
        /// <remarks>
        /// The glacier as ice flux routed down the valleys from the mass balance above and below the equilibrium line,
        /// cutting its bed by a stream-power-like law, follows the simplified glacial erosion models of Braun, Zwartz
        /// and Tomkin (1999), Annals of Glaciology 28, 282-290, and Deal and Prasicek (2021), Geophysical Research Letters
        /// 48(1), e2020GL089263; U-shaped valleys growing as ice wears the valley sides: Harbor (1992), GSA Bulletin
        /// 104(10), 1364-1375. The rates are tuned for game heights on previews, not taken from the sources.
        /// </remarks>
        public float[] IceLine { get; set; }

        /// <summary>
        /// Lowest height glaciers may cut each cell's bed to, in blocks above sea level, or null for the sea floor
        /// everywhere (see <see cref="Glaciers.LowestBedAt"/>).
        /// </summary>
        public float[] LowestBed { get; set; }

        /// <summary>
        /// Share of the rain falling on each cell that reaches the streams (see <see cref="Aridity.RunoffShare"/>), or null
        /// for all of it everywhere. Drainage area is summed weighted by it, so streams on dry land carry less water and
        /// wear their beds more slowly, while a river fed from wetter land upstream keeps its flow as it crosses dry land.
        /// </summary>
        public float[] Runoff { get; set; }

        /// <summary>Thickness of the ice over each cell at the end of <see cref="Run"/>, in blocks (0 where there was none, and with no <see cref="IceLine"/>).</summary>
        public float[] Ice { get; private set; }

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
            for (int i = 0; i < count; i++)
            {
                ownArea[i] = Runoff == null ? cellKm2 : cellKm2 * Runoff[i];
            }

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
            bool glaciers = IceLine != null && AnyIce(Heights, IceLine, outlet, Uplift, steps);
            float[] iceFlux = glaciers ? new float[count] : null;
            float[] iceSurface = glaciers ? new float[count] : null;
            float[] iceBed = glaciers ? new float[count] : null;
            float[] iceTop = glaciers ? new float[count] : null;
            for (int step = 0; step < steps; step++)
            {
                FlowRouting.Route(Width, Height, Heights, outlet, false, null, filled, receivers, order, buffers);
                ScatterReceivers(step, outlet, filled, receivers);
                FlowRouting.Accumulate(receivers, order, ownArea, area);
                if (glaciers)
                {
                    FlowIce(outlet, receivers, order, cellKm2, iceFlux);
                }

                Rows(z =>
                {
                    for (int i = z * Width, end = i + Width; i < end; i++)
                    {
                        if (!outlet[i])
                        {
                            Heights[i] += Uplift[i];
                        }
                    }
                });

                // Downstream first, so each cell sees its receiver's new height (the implicit update).
                for (int k = 0; k < count; k++)
                {
                    int cell = order[k];
                    int receiver = receivers[cell];
                    if (receiver == FlowRouting.NoReceiver || outlet[cell] || (glaciers && iceFlux[cell] >= GlacierKm2))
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
                    if (IsSea[receiver] || (glaciers && below < 0))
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

                if (glaciers)
                {
                    CarveIce(outlet, receivers, order, iceFlux, iceSurface, iceBed, iceTop, incision * IceIncision, slopeCells, seaFloor);
                }

                if (diffusion > 0)
                {
                    Diffuse(outlet, laplace, (float)diffusion);
                }
            }

            if (glaciers)
            {
                Ice = new float[count];
                for (int i = 0; i < count; i++)
                {
                    Ice[i] = Math.Max(0, iceSurface[i] - Heights[i]);
                }
            }
            else
            {
                Ice = new float[count];
            }

            FlowRouting.Route(Width, Height, Heights, outlet, false, null, filled, receivers, order, buffers);
            Filled = filled;
            Receivers = receivers;
            DrainageKm2 = FlowRouting.Accumulate(receivers, order, ownArea, area);
        }

        /// <summary>
        /// Whether any land cell can ever reach its equilibrium line in the steps given (so glaciers can form at all);
        /// in warm places the glacier work is skipped entirely.
        /// </summary>
        private static bool AnyIce(float[] heights, float[] iceLine, bool[] outlet, float[] uplift, int steps)
        {
            for (int i = 0; i < heights.Length; i++)
            {
                if (!outlet[i] && iceLine[i] < Glaciers.NoIce && heights[i] + uplift[i] * steps > iceLine[i])
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Routes ice down the valleys: each cell gains ice above its equilibrium line and loses it below, in cells' worth
        /// (km²) of ice per step, and passes what is left to the cell it drains into. Upstream cells first.
        /// </summary>
        private void FlowIce(bool[] outlet, int[] receivers, int[] order, double cellKm2, float[] flux)
        {
            Array.Clear(flux);
            for (int k = order.Length - 1; k >= 0; k--)
            {
                int cell = order[k];
                if (outlet[cell])
                {
                    flux[cell] = 0;
                    continue;
                }

                double balance = Math.Clamp((Heights[cell] - IceLine[cell]) / BalanceRange, -MostMelt, MostGain);
                float ice = (float)Math.Max(0, flux[cell] + balance * cellKm2);
                flux[cell] = ice;
                int receiver = receivers[cell];
                if (ice > 0 && receiver != FlowRouting.NoReceiver && !outlet[receiver])
                {
                    flux[receiver] += ice;
                }
            }
        }

        /// <summary>
        /// Glacial erosion for one step: glaciers cut their beds towards the ground they flow onto (the sea floor too,
        /// below sea level), and the ice that spreads across each valley wears its sides down towards the glacier's bed.
        /// </summary>
        private void CarveIce(bool[] outlet, int[] receivers, int[] order, float[] flux, float[] surface, float[] bed, float[] top, double rate, double slopeCells, float seaFloor)
        {
            int count = Heights.Length;
            for (int i = 0; i < count; i++)
            {
                if (flux[i] >= GlacierKm2)
                {
                    surface[i] = Heights[i] + (float)(IceThickness * Math.Pow(flux[i], ThicknessExponent));
                    bed[i] = Heights[i];
                    top[i] = surface[i];
                }
                else
                {
                    surface[i] = float.MinValue;
                    bed[i] = Heights[i];
                    top[i] = Heights[i];
                }
            }

            // The ice surface falls away from each glacier's centre; it spreads over cells it stands above, but not past
            // a ridge higher than itself.
            float fall = (float)(IceSurfaceSlope * CellBlocks);
            for (int round = 0; round < 2; round++)
            {
                SpreadIce(surface, bed, top, outlet, fall, true);
                SpreadIce(surface, bed, top, outlet, fall, false);
            }

            // Glacier beds, downstream first: an implicit cut towards the ground below, not held at the sea's surface.
            for (int k = 0; k < count; k++)
            {
                int cell = order[k];
                int receiver = receivers[cell];
                if (flux[cell] < GlacierKm2 || receiver == FlowRouting.NoReceiver || outlet[cell])
                {
                    continue;
                }

                // Ice floats off its bed in water deeper than about nine tenths of its thickness, and stops cutting there.
                double thickness = IceThickness * Math.Pow(flux[cell], ThicknessExponent);
                float below = Math.Max(Heights[receiver], Math.Max(seaFloor, (float)(-FloatShare * thickness)));
                if (LowestBed != null)
                {
                    below = Math.Max(below, LowestBed[cell]);
                }

                if (Heights[cell] <= below)
                {
                    continue;
                }

                bool diagonal = cell % Width != receiver % Width && cell / Width != receiver / Width;
                double distance = diagonal ? Sqrt2 : 1.0;
                double factor = rate * Erodibility[cell] * Math.Sqrt(flux[cell]) / (distance * slopeCells);
                Heights[cell] = (float)((Heights[cell] + factor * below) / (1 + factor));
            }

            // Valley sides under the spreading ice wear down towards the bed of the glacier that covers them.
            for (int i = 0; i < count; i++)
            {
                if (outlet[i] || flux[i] >= GlacierKm2)
                {
                    continue;
                }

                // Sides wear back towards a parabola across the valley, from the glacier's bed at its centre to its ice
                // surface where the ice ends (the classic cross-section of a glaciated valley): a flat floor that rises
                // ever more steeply into the walls. Only the trough is worn, so a fjord is a narrow arm of the sea between
                // walls, not drowned land all around.
                float cover = surface[i] - Heights[i];
                if (cover <= 0)
                {
                    continue;
                }

                float thickness = top[i] - bed[i];
                float across = top[i] - surface[i];
                float floor = bed[i] + across * across / Math.Max(1, thickness);
                if (Heights[i] <= floor)
                {
                    continue;
                }

                double wear = SideWear * Math.Min(1.5, Erodibility[i]) * Math.Min(1, cover / FullWearCover);
                Heights[i] -= (float)(wear * (Heights[i] - floor));
            }
        }

        /// <summary>
        /// One sweep of the ice surface across the grid (forward: from the top left; otherwise from the bottom right):
        /// a cell takes a neighbour's surface less the fall over the distance, and that glacier's bed and centre surface, where that stands
        /// higher than its own surface and its ground.
        /// </summary>
        private void SpreadIce(float[] surface, float[] bed, float[] top, bool[] outlet, float fall, bool forward)
        {
            float diagonalFall = fall * (float)Sqrt2;
            int step = forward ? 1 : -1;
            int startZ = forward ? 0 : Height - 1;
            int startX = forward ? 0 : Width - 1;

            for (int zi = 0, z = startZ; zi < Height; zi++, z += step)
            {
                for (int xi = 0, x = startX; xi < Width; xi++, x += step)
                {
                    int i = z * Width + x;
                    if (outlet[i])
                    {
                        continue;
                    }

                    Take(i, x - step, z, fall);
                    Take(i, x - step, z - step, diagonalFall);
                    Take(i, x, z - step, fall);
                    Take(i, x + step, z - step, diagonalFall);
                }
            }

            void Take(int i, int nx, int nz, float drop)
            {
                if (nx < 0 || nz < 0 || nx >= Width || nz >= Height)
                {
                    return;
                }

                int n = nz * Width + nx;
                float candidate = surface[n] - drop;
                if (candidate > surface[i] && candidate > Heights[i])
                {
                    surface[i] = candidate;
                    bed[i] = bed[n];
                    top[i] = top[n];
                }
            }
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
            // Each cell's pick reads only heights and filled levels and writes only its own receiver, so rows can be
            // done side by side and give the same picks as one after another.
            Rows(z => ScatterRow(step, z, outlet, filled, receivers));
        }

        private void ScatterRow(int step, int z, bool[] outlet, float[] filled, int[] receivers)
        {
            Span<int> candidates = stackalloc int[8];
            Span<double> odds = stackalloc double[8];
            for (int x = 0; x < Width; x++)
            {
                int cell = z * Width + x;
                if (outlet[cell] || filled[cell] > Heights[cell])
                {
                    continue;
                }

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
            Rows(z =>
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
            });

            Rows(z =>
            {
                for (int i = z * Width, end = i + Width; i < end; i++)
                {
                    if (!outlet[i])
                    {
                        Heights[i] += rate * laplace[i];
                    }
                }
            });
        }

        /// <summary>
        /// Runs a job for every row, in bands of rows side by side. Only for jobs where each row reads what no other row
        /// writes in the same call, so the result is the same as one row after another.
        /// </summary>
        private void Rows(Action<int> row)
        {
            int bands = Math.Min(RowBands, Height);
            if (bands <= 1)
            {
                for (int z = 0; z < Height; z++)
                {
                    row(z);
                }

                return;
            }

            BackgroundWork.For(0, bands, band =>
            {
                int from = band * Height / bands;
                int to = (band + 1) * Height / bands;
                for (int z = from; z < to; z++)
                {
                    row(z);
                }
            });
        }
    }
}
