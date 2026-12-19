using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Gives a simulated grid's valleys a block-scale cross-section: a floor that widens with the stream's size and
    /// gentleness, and side slopes that rise from it to meet the hillsides. Read straight from the grid, a valley is
    /// only the smooth trough between two rows of cell corners, so on the map it shows as straight facets along the grid
    /// and has no floor. Here the streams the grid drains along are traced as smoothed lines, and ground near each line
    /// is pulled down toward the stream's level by its distance from the line. Ground is only ever lowered, never
    /// raised, and ridges more than a valley's reach from any stream are left as they are.
    /// </summary>
    /// <remarks>
    /// Floor widths follow channel width (<see cref="RiverHydraulics"/>): a floodplain several channel widths across on
    /// gentle reaches and almost none on steep ones, where a valley is V-shaped. Floodplains of about 2 to 10 channel
    /// widths are typical of alluvial rivers (e.g. Leopold, Wolman and Miller (1964), Fluvial Processes in
    /// Geomorphology, ch. 8); the multiples, slopes and reaches here are tuned on previews, not taken from a source.
    /// </remarks>
    public sealed class ValleyNetwork
    {
        /// <summary>Drainage area, in km², from which a stream gets a shaped valley.</summary>
        public const double MinAreaKm2 = 0.25;

        /// <summary>Floor half-width beyond half the channel's width, in channel widths, on a gentle reach.</summary>
        public const double FloodplainWidths = 2.0;

        /// <summary>Stream gradient (rise over run) up to which the floor has its full width.</summary>
        public const double GentleSlope = 0.004;

        /// <summary>Stream gradient from which the floor is only the channel itself.</summary>
        public const double SteepSlope = 0.03;

        /// <summary>Widest floor half-width, in blocks.</summary>
        public const double MaxFloorHalfWidth = 96;

        /// <summary>Horizontal reach of the valley sides beyond the floor, in blocks, for the smallest streams.</summary>
        public const double MinSideReach = 40;

        /// <summary>Extra side reach per block of floor half-width.</summary>
        public const double SideReachPerFloor = 0.5;

        /// <summary>Farthest a stream line is moved off the grid's corners, in cells, so straight runs wander.</summary>
        public const double WanderCells = 0.35;

        /// <summary>Length scale of the wander, in blocks.</summary>
        public const double WanderBlocks = 160;

        /// <summary>Relief returned where no valley reaches, in blocks.</summary>
        public const double OpenRelief = 100;

        /// <summary>Ground this much above its filled level is a lake, not a stream.</summary>
        private const float LakeDepth = 0.75f;

        private readonly int size;
        private readonly double cell;

        // Segments, all in grid cell units except widths, which are in blocks.
        private readonly float[] ax;
        private readonly float[] az;
        private readonly float[] ah;
        private readonly float[] bx;
        private readonly float[] bz;
        private readonly float[] bh;
        private readonly float[] floorA;
        private readonly float[] floorB;
        private readonly float[] reachA;
        private readonly float[] reachB;

        // For each cell, the segments that can reach any point in it: cellStart[c] .. cellStart[c + 1] in cellSegments.
        private readonly int[] cellStart;
        private readonly int[] cellSegments;

        private ValleyNetwork(int size, double cell, List<float>[] segments, int[] cellStart, int[] cellSegments)
        {
            this.size = size;
            this.cell = cell;
            ax = segments[0].ToArray();
            az = segments[1].ToArray();
            ah = segments[2].ToArray();
            bx = segments[3].ToArray();
            bz = segments[4].ToArray();
            bh = segments[5].ToArray();
            floorA = segments[6].ToArray();
            floorB = segments[7].ToArray();
            reachA = segments[8].ToArray();
            reachB = segments[9].ToArray();
            this.cellStart = cellStart;
            this.cellSegments = cellSegments;
        }

        /// <summary>Stream segments in the network.</summary>
        public int SegmentCount => ax.Length;

        /// <summary>
        /// Traces the streams of a simulated square.
        /// </summary>
        /// <param name="size">Grid side, in cells (corners).</param>
        /// <param name="cell">Side of a cell, in blocks.</param>
        /// <param name="heights">Ground height at each corner.</param>
        /// <param name="filled">Lake surface at each corner, or null.</param>
        /// <param name="seaFloor">Height sea corners are held at; corners at or below it are sea.</param>
        /// <param name="surface">The ground as read from the grid between corners, at a position in grid cells.</param>
        /// <param name="originX">Block x of the grid's first corner (wander noise is read at block positions, so neighbouring grids agree).</param>
        /// <param name="originZ">Block z of the grid's first corner.</param>
        /// <param name="seed">World seed.</param>
        public static ValleyNetwork Build(int size, double cell, float[] heights, float[] filled, float seaFloor, Func<double, double, double> surface, double originX, double originZ, int seed)
        {
            int count = size * size;
            var outlet = new bool[count];
            for (int i = 0; i < count; i++)
            {
                outlet[i] = heights[i] <= seaFloor + 0.01f;
            }

            FlowRouting.Route(size, size, heights, outlet, true, null, out float[] routed, out int[] receivers, out int[] order);
            var own = new double[count];
            Array.Fill(own, cell * cell / 1e6);
            double[] area = FlowRouting.Accumulate(receivers, order, own);
            float[] lakes = filled ?? routed;

            bool IsStream(int i)
            {
                return i >= 0 && !outlet[i] && area[i] >= MinAreaKm2 && lakes[i] <= heights[i] + LakeDepth;
            }

            // The largest stream flowing into each stream corner, so lines can be smoothed through it.
            var mainDonor = new int[count];
            Array.Fill(mainDonor, -1);
            for (int i = 0; i < count; i++)
            {
                int r = receivers[i];
                if (IsStream(i) && r >= 0 && (mainDonor[r] < 0 || area[i] > area[mainDonor[r]]))
                {
                    mainDonor[r] = i;
                }
            }

            // Smoothed positions: each stream corner moves a quarter of the way toward the corners before and after it,
            // which rounds the grid's 45 and 90 degree turns into curves.
            var px = new float[count];
            var pz = new float[count];
            for (int i = 0; i < count; i++)
            {
                double x = i % size;
                double z = i / size;
                int r = receivers[i];
                int d = mainDonor[i];
                if (IsStream(i) && IsStream(r) && d >= 0)
                {
                    x = 0.5 * x + 0.25 * (r % size) + 0.25 * (d % size);
                    z = 0.5 * z + 0.25 * (r / size) + 0.25 * (d / size);
                }

                if (IsStream(i))
                {
                    // Lines along the grid run dead straight for many cells; real valleys wander.
                    double wx = originX + (i % size) * cell;
                    double wz = originZ + (i / size) * cell;
                    x += 2 * WanderCells * (ValueNoise.Sample(seed + 931, wx, wz, WanderBlocks) - 0.5);
                    z += 2 * WanderCells * (ValueNoise.Sample(seed + 932, wx, wz, WanderBlocks) - 0.5);
                }

                px[i] = (float)x;
                pz[i] = (float)z;
            }

            // The floor along each line is the ground on the line itself, lowered where needed so it never rises
            // downstream; taking it from the corners instead would leave the floor below the ground wherever the line
            // runs off them, as a row of pits.
            var level = new float[count];
            for (int i = 0; i < count; i++)
            {
                level[i] = IsStream(i) ? (float)Math.Min(heights[i], surface(px[i], pz[i])) : heights[i];
            }

            for (int k = count - 1; k >= 0; k--)
            {
                int i = order[k];
                int r = receivers[i];
                if (IsStream(i) && IsStream(r) && level[r] > level[i])
                {
                    level[r] = level[i];
                }
            }

            // Floor width at each stream corner, from its size and the gradient to the next corner down; lines take
            // their widths from the corners at their two ends, so the floor has no steps where lines join.
            var floorWidth = new float[count];
            for (int i = 0; i < count; i++)
            {
                int r = receivers[i];
                if (!IsStream(i) || r < 0)
                {
                    continue;
                }

                double run = Math.Sqrt(Square((i % size) - (r % size)) + Square((i / size) - (r / size))) * cell;
                double drop = level[i] - (IsStream(r) ? level[r] : Math.Max(0, Math.Min(level[i], Math.Max(heights[r], lakes[r]))));
                floorWidth[i] = (float)FloorHalfWidth(area[i], drop / Math.Max(1, run));
            }

            var segments = new List<float>[10];
            for (int k = 0; k < segments.Length; k++)
            {
                segments[k] = new List<float>();
            }

            var touches = new List<(int Cell, int Segment)>();
            for (int i = 0; i < count; i++)
            {
                int r = receivers[i];
                if (!IsStream(i) || r < 0)
                {
                    continue;
                }

                // Into the sea or a lake the line ends at the receiving corner itself, at the water's level.
                bool intoWater = !IsStream(r);
                float endX = intoWater ? r % size : px[r];
                float endZ = intoWater ? r / size : pz[r];
                float startH = level[i];
                float endH = intoWater ? Math.Max(0, Math.Min(startH, outlet[r] ? heights[r] : Math.Max(heights[r], lakes[r]))) : Math.Min(startH, level[r]);
                double floorHere = floorWidth[i];
                double floorThere = intoWater ? floorHere : floorWidth[r];
                int segment = segments[0].Count;
                segments[0].Add(px[i]);
                segments[1].Add(pz[i]);
                segments[2].Add(startH);
                segments[3].Add(endX);
                segments[4].Add(endZ);
                segments[5].Add(endH);
                segments[6].Add((float)floorHere);
                segments[7].Add((float)floorThere);
                segments[8].Add((float)(floorHere + SideReach(floorHere)));
                segments[9].Add((float)(floorThere + SideReach(floorThere)));

                double reachCells = Math.Max(segments[8][segment], segments[9][segment]) / cell;
                int minX = Math.Max(0, (int)Math.Floor(Math.Min(px[i], endX) - reachCells));
                int maxX = Math.Min(size - 1, (int)Math.Floor(Math.Max(px[i], endX) + reachCells));
                int minZ = Math.Max(0, (int)Math.Floor(Math.Min(pz[i], endZ) - reachCells));
                int maxZ = Math.Min(size - 1, (int)Math.Floor(Math.Max(pz[i], endZ) + reachCells));
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int cx = minX; cx <= maxX; cx++)
                    {
                        touches.Add((cz * size + cx, segment));
                    }
                }
            }

            var start = new int[count + 1];
            foreach ((int c, int _) in touches)
            {
                start[c + 1]++;
            }

            for (int c = 0; c < count; c++)
            {
                start[c + 1] += start[c];
            }

            var fill = new int[count];
            var list = new int[touches.Count];
            foreach ((int c, int s) in touches)
            {
                list[start[c] + fill[c]++] = s;
            }

            return new ValleyNetwork(size, cell, segments, start, list);
        }

        /// <summary>Half-width of a valley floor, in blocks, for a stream's drainage area and gradient.</summary>
        public static double FloorHalfWidth(double areaKm2, double gradient)
        {
            double channel = RiverHydraulics.Width(RiverHydraulics.Discharge(areaKm2));
            double gentle = Math.Clamp((SteepSlope - gradient) / (SteepSlope - GentleSlope), 0, 1);
            return Math.Min(MaxFloorHalfWidth, channel * (0.5 + FloodplainWidths * gentle));
        }

        private static double Square(double value)
        {
            return value * value;
        }

        private static double SideReach(double floorHalfWidth)
        {
            return MinSideReach + SideReachPerFloor * floorHalfWidth;
        }

        /// <summary>
        /// Ground shaped by the valleys in reach of a point (the lowest result where several reach it), and its height
        /// above the floor of the valley that shaped it (<see cref="OpenRelief"/> where none reaches).
        /// </summary>
        /// <remarks>
        /// Behind a line's upper end, its floor keeps rising at the line's own gradient instead of staying at the end's
        /// level; otherwise each line's upper end would dig a pit into the floor of the line above it.
        /// </remarks>
        /// <param name="x">Position in grid cells.</param>
        /// <param name="z">Position in grid cells.</param>
        /// <param name="surface">Ground height there as read from the grid.</param>
        public (double Ground, double Relief) Shape(double x, double z, double surface)
        {
            int cx = Math.Clamp((int)Math.Floor(x), 0, size - 1);
            int cz = Math.Clamp((int)Math.Floor(z), 0, size - 1);
            int c = cz * size + cx;
            double ground = surface;
            double relief = OpenRelief;
            for (int k = cellStart[c]; k < cellStart[c + 1]; k++)
            {
                int s = cellSegments[k];
                double dx = bx[s] - ax[s];
                double dz = bz[s] - az[s];
                double lengthSquared = dx * dx + dz * dz;
                double along = lengthSquared <= 0 ? 0 : ((x - ax[s]) * dx + (z - az[s]) * dz) / lengthSquared;
                double t = Math.Clamp(along, 0, 1);
                double ox = x - (ax[s] + t * dx);
                double oz = z - (az[s] + t * dz);
                double distance = Math.Sqrt(ox * ox + oz * oz) * cell;
                double reach = reachA[s] + t * (reachB[s] - reachA[s]);
                if (distance >= reach)
                {
                    continue;
                }

                double floorLevel = ah[s] + Math.Min(along, 1) * (bh[s] - ah[s]);
                if (surface <= floorLevel)
                {
                    continue;
                }

                double floor = floorA[s] + t * (floorB[s] - floorA[s]);
                double u = distance <= floor ? 0 : (distance - floor) / (reach - floor);
                double shaped = floorLevel + (surface - floorLevel) * u * u * (3 - 2 * u);
                if (shaped < ground)
                {
                    ground = shaped;
                    relief = shaped - floorLevel;
                }
            }

            return (ground, relief);
        }
    }
}
