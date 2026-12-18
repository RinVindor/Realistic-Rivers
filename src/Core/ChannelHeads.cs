using System;
using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Where streams start on steep ground. A channel begins where drainage area times the square of the slope passes a
    /// threshold, so on steep hillsides a stream forms from a much smaller area than on gentle land.
    /// </summary>
    /// <remarks>
    /// Source: Montgomery and Dietrich (1988), "Where do channels begin?", Nature 336, 232-234; and Montgomery and
    /// Dietrich (1992), "Channel initiation and the problem of landscape scale", Science 255, 826-830: channel heads
    /// follow A S² ≈ C, with C from about 25 to 500 m² in the field. Here C = 200 m² (0.0002 km²), which meets the
    /// usual 0.5 km² river threshold at a slope of 2%.
    /// </remarks>
    public static class ChannelHeads
    {
        /// <summary>Threshold of drainage area (km²) times slope squared for a channel to begin.</summary>
        public const double AreaSlopeKm2 = 0.0002;

        /// <summary>
        /// Smallest drainage area, in km², that starts a stream however steep the ground. Not in the source: about five
        /// 64-block planning cells, the least the grid can follow as a line.
        /// </summary>
        public const double MinAreaKm2 = 0.02;

        /// <summary>
        /// With hollows required, the least drainage a stream head needs, as a multiple of a strip one cell wide running
        /// the length of its flow path. Not in the source: 2 is the lowest value that cleared the combs on offline
        /// previews of the mod's own land.
        /// </summary>
        public const double MinConvergence = 2.0;

        /// <summary>
        /// True for each cell that starts a stream on steep ground: drainage at least <see cref="MinAreaKm2"/> and
        /// drainage times the slope to its receiver squared at least <see cref="AreaSlopeKm2"/>.
        /// </summary>
        /// <param name="heights">Cell heights in blocks.</param>
        /// <param name="receivers">Each cell's receiver (<see cref="FlowRouting.NoReceiver"/> for outlets).</param>
        /// <param name="areaKm2">Drainage area per cell.</param>
        /// <param name="isWater">Outlet cells (sea, large lakes), which never start a stream.</param>
        /// <param name="cellSize">Cell size in blocks (1 block = 1 m).</param>
        /// <param name="needHollow">
        /// Streams start only where the hillside gathers water from a hollow (see <see cref="MinConvergence"/>). On an
        /// even slope every cell's flow runs straight down beside its neighbours' and none gathers more than its own
        /// strip, so without this each cell of a long steep hillside starts its own stream, in parallel lines one cell
        /// apart. Real channels begin in hollows, where flow from the slopes on either side meets.
        /// </param>
        public static bool[] Find(int width, float[] heights, int[] receivers, double[] areaKm2, bool[] isWater, int cellSize, bool needHollow = false)
        {
            double[] flowLength = needHollow ? FlowLength(width, receivers, cellSize) : null;
            double cellKm = cellSize / 1000.0;
            var heads = new bool[heights.Length];
            for (int cell = 0; cell < heights.Length; cell++)
            {
                int receiver = receivers[cell];
                if (receiver == FlowRouting.NoReceiver || (isWater != null && isWater[cell]) || areaKm2[cell] < MinAreaKm2)
                {
                    continue;
                }

                bool diagonal = cell % width != receiver % width && cell / width != receiver / width;
                double run = (diagonal ? Math.Sqrt(2) : 1.0) * cellSize;
                double slope = (heights[cell] - heights[receiver]) / run;
                heads[cell] = slope > 0 && areaKm2[cell] * slope * slope >= AreaSlopeKm2;
                if (heads[cell] && flowLength != null)
                {
                    double strip = (flowLength[cell] / 1000.0 + cellKm) * cellKm;
                    heads[cell] = areaKm2[cell] >= MinConvergence * strip;
                }
            }

            return heads;
        }

        /// <summary>Length in blocks of the longest flow path reaching each cell from upstream (0 for cells nothing drains into).</summary>
        public static double[] FlowLength(int width, int[] receivers, int cellSize)
        {
            int count = receivers.Length;
            var donors = new int[count];
            for (int cell = 0; cell < count; cell++)
            {
                if (receivers[cell] != FlowRouting.NoReceiver)
                {
                    donors[receivers[cell]]++;
                }
            }

            var length = new double[count];
            var ready = new Queue<int>();
            for (int cell = 0; cell < count; cell++)
            {
                if (donors[cell] == 0)
                {
                    ready.Enqueue(cell);
                }
            }

            while (ready.Count > 0)
            {
                int cell = ready.Dequeue();
                int receiver = receivers[cell];
                if (receiver == FlowRouting.NoReceiver)
                {
                    continue;
                }

                bool diagonal = cell % width != receiver % width && cell / width != receiver / width;
                double step = (diagonal ? Math.Sqrt(2) : 1.0) * cellSize;
                length[receiver] = Math.Max(length[receiver], length[cell] + step);
                if (--donors[receiver] == 0)
                {
                    ready.Enqueue(receiver);
                }
            }

            return length;
        }
    }
}
