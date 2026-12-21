using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Lays down the sediment that rivers carry out of the mountains, on a simulated grid: where a stream's gradient
    /// falls below what it needs to carry its load onward, it drops material and builds its bed up until the gradient
    /// is enough again. Where a steep mountain stream leaves its range for a plain, that builds an alluvial fan, a low
    /// cone spreading from the canyon mouth; along a river that leaves the uplands for a lowland, it fills the valley
    /// floor flat with alluvium, a floodplain bounded by the valley sides; basins between ranges fill up with the debris
    /// of both. Ground is only ever raised, and never under the sea, in lakes or at the grid's pinned edges.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The load is the material worn off upstream, which once rising and wearing balance is the uplift over the stream's
    /// drainage area. The gradient needed to carry it follows a transport law of the same form as the stream power law
    /// the land is worn by (capacity growing with drainage area to the power 1.5 and with gradient), so inside a range,
    /// where the land rises as fast as streams wear it, every channel is already steeper than its load needs, and only
    /// where a stream runs onto ground that rises more slowly than the ground it drains does it build its bed up. This is
    /// the detachment-limited to transport-limited switch at mountain fronts of Whipple and Tucker (2002), JGR 107(B2),
    /// 2039, and the graded (transport-limited) profile of Willgoose, Bras and Rodriguez-Iturbe (1991), Earth Surface
    /// Processes and Landforms 16(3), 237-254; Davy and Lague (2009), JGR 114, F03007 give the general model this is the
    /// steady-state limit of. Alluvial fans as cones built where streams leave confining valleys: Blair and McPherson
    /// (1994), Journal of Sedimentary Research A64(3), 450-489.
    /// </para>
    /// <para>
    /// A channel raised above its surroundings does not stay a ridge: the stream spills over and shifts sideways, so
    /// fans and floodplains spread across the low ground beside the channel at about the channel's own gradient. Here
    /// that is done in one go, by letting the raised bed spread sideways over lower ground and fall away from the
    /// channel at its gradient (a cone around a fan's apex, a nearly flat fill across a lowland valley). The material is
    /// not counted against what was worn away; the rates are tuned on offline previews, not taken from the sources.
    /// </para>
    /// </remarks>
    public static class Sediment
    {
        /// <summary>
        /// Gradient a stream needs to carry its load onward, as a multiple of the gradient it would wear to under the
        /// uplift its load comes from (before <see cref="FrontShare"/> scales it down where the ground rises nearly as
        /// fast). Above 1 because the land stops growing before rising and wearing fully balance, so its channels are
        /// steeper than the balanced gradient; tuned on previews.
        /// </summary>
        public const double TransportShare = 3;

        /// <summary>
        /// Streams lay down sediment only on ground rising more slowly than this share of the mean uplift over their
        /// drainage area, and lay down most where it barely rises: the plains and basins beyond a range's front. Inside
        /// a range, where the ground rises about as fast as the ground upstream, the gradient needed falls to nothing.
        /// </summary>
        public const double FrontShare = 1.0;

        /// <summary>Drainage area, in km², from which a stream lays down sediment: smaller ones are hillslope gullies.</summary>
        public const double MinChannelKm2 = 1.5;

        /// <summary>Thickest fill, in blocks, laid in one place.</summary>
        public const float MaxDepth = 10;

        /// <summary>Least sideways fall of a fill, in blocks per block, so lowland fills stay within their valleys instead of spreading across whole plains.</summary>
        public const double MinSpreadSlope = 0.0015;

        /// <summary>Most sideways fall of a fill, in blocks per block (steep fans stay fans, not mounds).</summary>
        public const double MaxSpreadSlope = 0.05;

        /// <summary>Farthest a fill spreads from the channel that laid it, in blocks.</summary>
        public const double MaxSpread = 4000;

        /// <summary>
        /// How much steeper, as a share, a stream on fully dry land needs its bed to carry its load (see
        /// <see cref="Aridity"/>): floods there are short and carry far more sediment than water, and the fans they build
        /// at range fronts are steeper and thicker, joining along the range's foot into a bajada.
        /// </summary>
        public const double DryFanGain = 0.8;

        /// <summary>How much thicker, as a share, a fill may lie on fully dry land.</summary>
        public const double DryDepthGain = 0.5;

        /// <summary>Fill thinner than this, in blocks, is left out.</summary>
        public const float LeastDepth = 0.05f;

        private static readonly double Sqrt2 = Math.Sqrt(2);

        /// <summary>
        /// Lays down sediment on a simulated grid, raising <paramref name="heights"/> in place.
        /// </summary>
        /// <param name="width">Grid width, in cells.</param>
        /// <param name="height">Grid height, in cells.</param>
        /// <param name="cellBlocks">Side of a cell, in blocks.</param>
        /// <param name="heights">Ground heights above sea level, in blocks; raised where sediment is laid.</param>
        /// <param name="uplift">Uplift per step, in blocks: where the load comes from.</param>
        /// <param name="sea">Sea cells (and fjords): base level is the sea's surface there.</param>
        /// <param name="pinned">Cells held as given (grid edges); water leaves there at their height.</param>
        /// <param name="incision">The stream power rate the land was worn by (see <see cref="LandscapeSimulation.Run"/>).</param>
        /// <param name="dryness">How dry the land is at each cell, 0 to 1 (see <see cref="Aridity"/>), or null for moist land everywhere.</param>
        /// <returns>Thickness of the sediment laid on each cell, in blocks (0 where none).</returns>
        public static float[] Deposit(int width, int height, double cellBlocks, float[] heights, float[] uplift, bool[] sea, bool[] pinned, double incision, float[] dryness = null)
        {
            int count = width * height;
            var outlet = new bool[count];
            for (int i = 0; i < count; i++)
            {
                outlet[i] = sea[i] || pinned[i];
            }

            FlowRouting.Route(width, height, heights, outlet, false, null, out float[] filled, out int[] receivers, out int[] order);
            double cellKm2 = cellBlocks * cellBlocks / 1e6;
            var own = new double[count];
            var load = new double[count];
            for (int i = 0; i < count; i++)
            {
                own[i] = cellKm2;
                load[i] = outlet[i] ? 0 : Math.Max(0, uplift[i]) * cellKm2;
            }

            double[] area = FlowRouting.Accumulate(receivers, order, own);
            double[] carried = FlowRouting.Accumulate(receivers, order, load);

            // The gradient each channel needs, and the bed it would build: downstream first, so each cell sees the bed
            // below it. Lakes hold their inflows at their water level (a fill grades to the lake, it does not bury it).
            var needed = new float[count];
            var bed = new float[count];
            for (int k = 0; k < count; k++)
            {
                int cell = order[k];
                bool lake = filled[cell] > heights[cell] + 0.5f;
                if (sea[cell])
                {
                    bed[cell] = Math.Max(0, heights[cell]);
                    continue;
                }

                if (outlet[cell] || lake)
                {
                    bed[cell] = Math.Max(heights[cell], filled[cell]);
                    continue;
                }

                int receiver = receivers[cell];
                if (receiver == FlowRouting.NoReceiver || area[cell] < MinChannelKm2)
                {
                    bed[cell] = heights[cell];
                    continue;
                }

                // Only where the ground rises more slowly than the ground the load comes from: inside a range (and in its
                // glacial troughs) the streams still wear their beds down as fast as the land rises, and carry all of it.
                double meanUplift = carried[cell] / area[cell];
                double front = Math.Clamp(1 - Math.Max(0, uplift[cell]) / (FrontShare * meanUplift), 0, 1);
                double dry = dryness == null ? 0 : dryness[cell];
                needed[cell] = meanUplift <= 0 ? 0 : (float)(front * NeededGradient(meanUplift, area[cell], incision) * (1 + DryFanGain * dry));
                bool diagonal = cell % width != receiver % width && cell / width != receiver / width;
                double run = (diagonal ? Sqrt2 : 1.0) * cellBlocks;
                float graded = (float)(bed[receiver] + needed[cell] * run);
                float deepest = DeepestAt(heights[cell]) * (float)(1 + DryDepthGain * dry);
                bed[cell] = Math.Max(heights[cell], Math.Min(graded, heights[cell] + deepest));
            }

            // Raised beds spread sideways over lower ground, falling away at their channel's gradient. Each cell keeps
            // the channel cell whose fill stands highest over it, found by sweeping the grid, and the fill is measured
            // by the true distance to it, so a fan is a round cone, not an octagon.
            var source = new int[count];
            var top = new float[count];
            Array.Fill(source, -1);
            Array.Fill(top, float.MinValue);
            var fall = new float[count];
            for (int i = 0; i < count; i++)
            {
                fall[i] = (float)Math.Clamp(needed[i], MinSpreadSlope, MaxSpreadSlope);
                if (!outlet[i] && bed[i] > heights[i] + LeastDepth)
                {
                    source[i] = i;
                    top[i] = bed[i];
                }
            }

            for (int round = 0; round < 2; round++)
            {
                Sweep(width, height, cellBlocks, bed, fall, source, top, outlet, filled, heights, true);
                Sweep(width, height, cellBlocks, bed, fall, source, top, outlet, filled, heights, false);
            }

            var depth = new float[count];
            for (int i = 0; i < count; i++)
            {
                if (top[i] > heights[i] + LeastDepth)
                {
                    depth[i] = top[i] - heights[i];
                    heights[i] = top[i];
                }
            }

            return depth;
        }

        /// <summary>
        /// Thickest fill laid on ground at a height: <see cref="MaxDepth"/> near sea level, thinner higher up, where
        /// <see cref="Relief.Stretch"/> raises every block of height more, so no fill stands more than about
        /// <see cref="MaxDepth"/> stretched blocks thick.
        /// </summary>
        public static float DeepestAt(float height)
        {
            return (float)(MaxDepth / (1 + 2 * Math.Max(0, height) / Relief.DoublingHeight));
        }

        /// <summary>
        /// Gradient, in blocks per block, a stream needs to carry its load onward.
        /// </summary>
        /// <param name="meanUplift">Mean uplift per step over the stream's drainage area, in blocks.</param>
        /// <param name="areaKm2">The stream's drainage area, in km².</param>
        /// <param name="incision">The stream power rate the land was worn by.</param>
        public static double NeededGradient(double meanUplift, double areaKm2, double incision)
        {
            // The stream power law wears ground at incision x sqrt(area) x gradient x SlopeLength per step (see
            // LandscapeSimulation.Run): where that balances the uplift the stream drains, the gradient is uplift over
            // (incision x sqrt(area) x SlopeLength). Carrying the load takes a set share of that.
            double area = Math.Max(areaKm2, LandscapeSimulation.ChannelHeadKm2);
            return TransportShare * meanUplift / (incision * Math.Sqrt(area) * LandscapeSimulation.SlopeLength);
        }

        /// <summary>One sweep of the fills across the grid (forward: from the top left; otherwise from the bottom right).</summary>
        private static void Sweep(int width, int height, double cellBlocks, float[] bed, float[] fall, int[] source, float[] top, bool[] outlet, float[] filled, float[] heights, bool forward)
        {
            int step = forward ? 1 : -1;
            int startZ = forward ? 0 : height - 1;
            int startX = forward ? 0 : width - 1;
            double reach = MaxSpread / cellBlocks;
            for (int zi = 0, z = startZ; zi < height; zi++, z += step)
            {
                for (int xi = 0, x = startX; xi < width; xi++, x += step)
                {
                    int i = z * width + x;
                    if (outlet[i] || filled[i] > heights[i] + 0.5f)
                    {
                        continue;
                    }

                    Take(i, x, z, x - step, z);
                    Take(i, x, z, x - step, z - step);
                    Take(i, x, z, x, z - step);
                    Take(i, x, z, x + step, z - step);
                }
            }

            void Take(int i, int x, int z, int nx, int nz)
            {
                if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                {
                    return;
                }

                int from = source[nz * width + nx];
                if (from < 0 || from == source[i])
                {
                    return;
                }

                double dx = x - from % width;
                double dz = z - from / width;
                double distance = Math.Sqrt(dx * dx + dz * dz);
                if (distance > reach)
                {
                    return;
                }

                // Over ground lower than the fill only: a fill never climbs a rise, so it stays in its valley or basin.
                // A cell the fill does not cover passes no fill on.
                float candidate = (float)(bed[from] - fall[from] * distance * cellBlocks);
                if (candidate > top[i] && candidate > heights[i])
                {
                    top[i] = candidate;
                    source[i] = from;
                }
            }
        }
    }
}
