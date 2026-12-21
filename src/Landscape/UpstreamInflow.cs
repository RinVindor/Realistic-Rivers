using System;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// How much drainage area flows into a rectangle from the land around it. A river planner that routes water only
    /// inside a tile and its margin sees every river start again at the margin's edge, so a river crossing many tiles
    /// never grows. Here the land around the rectangle is routed at a coarse scale, and every coarse cell outside the
    /// rectangle that drains into it hands its whole upstream area to the fine cell where its flow crosses the
    /// rectangle's edge.
    /// </summary>
    public static class UpstreamInflow
    {
        /// <summary>
        /// Land routed around the rectangle, in blocks each way. Not in a source: about the size of the largest basins
        /// on the simulated continents at the default landcover (up to about 2,500 km² on test worlds, some 50 km
        /// across), so their whole area upstream of a tile is counted.
        /// </summary>
        public const int Margin = 49152;

        /// <summary>Where drainage from outside crosses into the rectangle.</summary>
        public readonly struct Entry
        {
            public Entry(double x, double z, double areaKm2)
            {
                X = x;
                Z = z;
                AreaKm2 = areaKm2;
            }

            /// <summary>Block position on the rectangle's edge (inside it) where the flow crosses.</summary>
            public double X { get; }

            public double Z { get; }

            /// <summary>Drainage area, in km², of the land outside upstream of the crossing.</summary>
            public double AreaKm2 { get; }
        }

        /// <summary>
        /// The places where drainage from the land around flows into a rectangle of blocks from
        /// <paramref name="originX"/>, <paramref name="originZ"/> (inclusive) to <paramref name="endX"/>,
        /// <paramref name="endZ"/> (exclusive), with the area each carries.
        /// </summary>
        /// <param name="coarseHeight">Height of the land, in blocks above sea level (negative in the sea), at a block position, smooth at <paramref name="coarseCell"/> scale.</param>
        /// <param name="coarseCell">Side of the coarse cells the land around is routed on, in blocks.</param>
        public static List<Entry> Find(Func<double, double, double> coarseHeight, int coarseCell, int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel)
        {
            var entries = new List<Entry>();

            // Coarse cells aligned to a fixed world grid, so neighbouring tiles route the same land the same way.
            int startCX = FloorDiv(originX - Margin, coarseCell);
            int startCZ = FloorDiv(originZ - Margin, coarseCell);
            int coarseW = FloorDiv(endX + Margin, coarseCell) - startCX + 1;
            int coarseH = FloorDiv(endZ + Margin, coarseCell) - startCZ + 1;
            int count = coarseW * coarseH;
            var heights = new float[count];
            var sea = new bool[count];
            BackgroundWork.For(0, coarseH, threads, cancel, cz =>
            {
                for (int cx = 0; cx < coarseW; cx++)
                {
                    double h = coarseHeight((startCX + cx + 0.5) * coarseCell, (startCZ + cz + 0.5) * coarseCell);
                    heights[cz * coarseW + cx] = (float)h;
                    sea[cz * coarseW + cx] = h < 0;
                }
            });

            cancel.ThrowIfCancellationRequested();
            FlowRouting.Route(coarseW, coarseH, heights, sea, true, null, out _, out int[] receivers, out int[] order);
            double cellKm2 = (double)coarseCell * coarseCell / 1_000_000.0;
            var area = new double[count];
            for (int i = 0; i < count; i++)
            {
                area[i] = sea[i] ? 0 : cellKm2;
            }

            double[] accumulated = FlowRouting.Accumulate(receivers, order, area);
            for (int i = 0; i < count; i++)
            {
                int receiver = receivers[i];
                if (receiver == FlowRouting.NoReceiver || sea[i] || sea[receiver])
                {
                    continue;
                }

                double fromX = (startCX + i % coarseW + 0.5) * coarseCell;
                double fromZ = (startCZ + i / coarseW + 0.5) * coarseCell;
                double toX = (startCX + receiver % coarseW + 0.5) * coarseCell;
                double toZ = (startCZ + receiver / coarseW + 0.5) * coarseCell;
                if (Inside(fromX, fromZ, originX, originZ, endX, endZ) || !Inside(toX, toZ, originX, originZ, endX, endZ))
                {
                    continue;
                }

                entries.Add(new Entry(Math.Clamp(fromX, originX, endX - 1), Math.Clamp(fromZ, originZ, endZ - 1), accumulated[i]));
            }

            return entries;
        }

        private static bool Inside(double x, double z, int originX, int originZ, int endX, int endZ)
        {
            return x >= originX && z >= originZ && x < endX && z < endZ;
        }

        private static int FloorDiv(int value, int divisor)
        {
            return (int)Math.Floor((double)value / divisor);
        }
    }
}
