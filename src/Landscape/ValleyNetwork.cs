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

        /// <summary>Share of the sediment under a valley floor that its river has since cut back down through, where it has terraces.</summary>
        public const double TerraceShare = 0.6;

        /// <summary>Deepest a river cuts into its own fill, in blocks.</summary>
        public const double MaxTerraceCut = 8;

        /// <summary>Height of each terrace step above the one below, in blocks.</summary>
        public const double TerraceStep = 2;

        /// <summary>Share of each terrace step's width taken by the slope up to the next tread.</summary>
        public const double RiserShare = 0.3;

        /// <summary>Width of the terraced band beside the floor, in blocks per block the river has cut into its fill.</summary>
        public const double TerraceWidthPerCut = 9;

        /// <summary>Drainage area, in km², from which a river cuts terraces into its fill.</summary>
        public const double TerraceMinAreaKm2 = 2;

        /// <summary>Length scale, in blocks, of the stretches of valley that have terraces and those that do not.</summary>
        public const double TerraceReachBlocks = 3000;

        /// <summary>
        /// Fill, in blocks, that gentle reaches of rivers are taken to have laid down and cut back into even where no
        /// fan or basin fill lies: the ice ages' meltwater and the sea's rise and fall made most lowland rivers fill
        /// their valleys and cut down again, more than once, which is why terraces line so many of them.
        /// </summary>
        public const double ClimateFill = 4;

        /// <summary>Floors on this many blocks of sediment are the widest: a river wanders freely across its own fill.</summary>
        public const double FullFillDepth = 4;

        /// <summary>How much wider a floor on thick sediment is, as a share of its width elsewhere.</summary>
        public const double FillWidening = 1.0;

        /// <summary>
        /// How much narrower, as a share, a valley floor is on fully dry land (see <see cref="Aridity"/>): rare floods cut
        /// down rather than spread, so dry-land rivers run in canyons and washes instead of across wide floodplains.
        /// </summary>
        public const double DryNarrowing = 0.6;

        /// <summary>How much shorter, as a share, the valley sides' reach is on fully dry land, so canyon walls are steep.</summary>
        public const double DrySteepening = 0.5;

        /// <summary>Drainage area, in km², from which a stream's floods sweep dunes off the ground beside it.</summary>
        public const double SweepingAreaKm2 = 0.3;

        /// <summary>Width, in blocks, over which the sand thickens from none to all of it beyond the strip floods keep clear.</summary>
        public const double SweptEdge = 40;

        /// <summary>
        /// Most that the floor of a valley leaving a lake drops below the lake's level per grid corner by cutting into its
        /// own fill, in simulated blocks (see <see cref="LakeBases"/>); where the land itself falls faster, the floor does too.
        /// </summary>
        private const float OutletCut = 0.5f;

        /// <summary>Corners around a lake over which valley floors stay at its level, so none lies below it at the shore.</summary>
        private const int LakeRimCells = 2;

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

        // With sediment: the floor each line's river has cut down to in its fill, at its two ends; null without.
        private readonly float[] lowA;
        private readonly float[] lowB;

        // For each cell, the segments that can reach any point in it: cellStart[c] .. cellStart[c + 1] in cellSegments.
        private readonly int[] cellStart;
        private readonly int[] cellSegments;

        // The same for the wider strips the streams' floods keep clear of sand, made when dry land first asks.
        private readonly Lazy<(int[] Start, int[] Segments)> swept;

        // Drainage area of each line's river, in km².
        private readonly float[] areas;

        // For each corner, the level of the stream, lake or sea its ground drains to (see WaterBelow).
        private readonly float[] waters;

        private ValleyNetwork(int size, double cell, List<float>[] segments, List<float> areas, int[] cellStart, int[] cellSegments, float[] waters)
        {
            this.waters = waters;
            this.areas = areas.ToArray();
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
            if (segments.Length > 10)
            {
                lowA = segments[10].ToArray();
                lowB = segments[11].ToArray();
            }
            this.cellStart = cellStart;
            this.cellSegments = cellSegments;
            swept = new Lazy<(int[] Start, int[] Segments)>(() => Index(size, ax, az, bx, bz, s => SweptReach(this.areas[s]) / cell));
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
        /// <param name="alluvium">
        /// Thickness of the sediment rivers laid at each corner (see <see cref="Sediment"/>), or null. Floors on sediment
        /// are wider, and along some stretches the river has cut back down into its fill and left the old floor as
        /// terraces, steps of flat ground along the valley sides.
        /// </param>
        /// <param name="dryness">
        /// How dry the land is at each corner (see <see cref="Aridity"/>), or null for moist land everywhere: dry valleys
        /// have narrow floors and steep sides, and none of the wet climates' fill-and-cut terraces.
        /// </param>
        /// <param name="sinks">
        /// Corners where water ends on land, or null: the floors and salt lakes of closed basins (see <see cref="Basins"/>).
        /// Streams end there as at the sea, so no valley is cut on through the basin's rim.
        /// </param>
        /// <param name="levelShores">
        /// Valley floors stand no lower than the lake their stream flows into, and deepen only gradually away from a lake
        /// their stream leaves (see <see cref="LakeBases"/>). False lets rivers cut into their fill below a lake's level
        /// right at its shore, as before 0.9.68.
        /// </param>
        public static ValleyNetwork Build(int size, double cell, float[] heights, float[] filled, float seaFloor, Func<double, double, double> surface, double originX, double originZ, int seed, float[] alluvium = null, float[] dryness = null, bool[] sinks = null, bool levelShores = false)
        {
            int count = size * size;
            var outlet = new bool[count];
            for (int i = 0; i < count; i++)
            {
                outlet[i] = heights[i] <= seaFloor + 0.01f || (sinks != null && sinks[i]);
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

            // The lake level each stream corner's floor has to stay above: a river cuts no lower than the lake it ends in.
            float[] lakeBase = levelShores ? LakeBases(size, heights, lakes, outlet, receivers, order) : null;
            for (int i = 0; lakeBase != null && i < count; i++)
            {
                level[i] = Math.Max(level[i], lakeBase[i]);
            }

            // Floor width at each stream corner, from its size and the gradient to the next corner down; lines take
            // their widths from the corners at their two ends, so the floor has no steps where lines join.
            var floorWidth = new float[count];
            var gentleness = new float[count];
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
                gentleness[i] = (float)Math.Clamp((SteepSlope - drop / Math.Max(1, run)) / (SteepSlope - GentleSlope), 0, 1);
                if (dryness != null)
                {
                    floorWidth[i] *= (float)(1 - DryNarrowing * dryness[i]);
                    gentleness[i] *= 1 - dryness[i];
                }
                if (alluvium != null)
                {
                    floorWidth[i] = (float)Math.Min(MaxFloorHalfWidth, floorWidth[i] * (1 + FillWidening * Math.Min(1, alluvium[i] / FullFillDepth)));
                }
            }

            // The floor each river has cut down to in its own fill; like the floor itself, it never rises downstream.
            float[] low = null;
            if (alluvium != null)
            {
                low = new float[count];
                for (int i = 0; i < count; i++)
                {
                    low[i] = level[i];
                    double laid = alluvium[i] + ClimateFill * gentleness[i];
                    if (IsStream(i) && area[i] >= TerraceMinAreaKm2 && laid > 0)
                    {
                        double wx = originX + (i % size) * cell;
                        double wz = originZ + (i / size) * cell;
                        double gate = Math.Clamp((ValueNoise.Sample(seed + 951, wx, wz, TerraceReachBlocks) - 0.4) / 0.2, 0, 1);
                        low[i] = (float)(level[i] - TerraceShare * Math.Min(laid, MaxTerraceCut) * gate * gate * (3 - 2 * gate));
                    }
                }

                for (int k = count - 1; k >= 0; k--)
                {
                    int i = order[k];
                    int r = receivers[i];
                    if (IsStream(i) && IsStream(r) && low[r] > low[i])
                    {
                        low[r] = low[i];
                    }
                }

                for (int i = 0; lakeBase != null && i < count; i++)
                {
                    low[i] = Math.Max(low[i], lakeBase[i]);
                }
            }

            var segments = new List<float>[low == null ? 10 : 12];
            for (int k = 0; k < segments.Length; k++)
            {
                segments[k] = new List<float>();
            }

            var areas = new List<float>();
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
                areas.Add((float)area[i]);
                segments[0].Add(px[i]);
                segments[1].Add(pz[i]);
                segments[2].Add(startH);
                segments[3].Add(endX);
                segments[4].Add(endZ);
                segments[5].Add(endH);
                segments[6].Add((float)floorHere);
                segments[7].Add((float)floorThere);
                double bandHere = 0;
                double bandThere = 0;
                if (low != null)
                {
                    float startLow = low[i];
                    float endLow = intoWater ? Math.Min(startLow, endH) : Math.Min(startLow, low[r]);
                    segments[10].Add(startLow);
                    segments[11].Add(endLow);
                    bandHere = TerraceWidthPerCut * (startH - startLow);
                    bandThere = TerraceWidthPerCut * (endH - endLow);
                }

                double steep = dryness == null ? 1 : 1 - DrySteepening * dryness[i];
                segments[8].Add((float)(floorHere + bandHere + steep * SideReach(floorHere)));
                segments[9].Add((float)(floorThere + bandThere + steep * SideReach(floorThere)));
            }

            List<float> nearReach = segments[8];
            List<float> farReach = segments[9];
            (int[] start, int[] list) = Index(size, segments[0], segments[1], segments[3], segments[4], s => Math.Max(nearReach[s], farReach[s]) / cell);
            return new ValleyNetwork(size, cell, segments, areas, start, list, WaterLevels(size, heights, lakes, outlet, receivers, order, i => IsStream(i) ? level[i] : float.NegativeInfinity));
        }

        /// <summary>The segments that come within their reach of each cell: those of cell c are at start[c] up to start[c + 1] in the list.</summary>
        /// <param name="reachCells">Reach of a segment, in cells.</param>
        private static (int[] Start, int[] Segments) Index(int size, IReadOnlyList<float> fromX, IReadOnlyList<float> fromZ, IReadOnlyList<float> toX, IReadOnlyList<float> toZ, Func<int, double> reachCells)
        {
            int count = size * size;
            var touches = new List<(int Cell, int Segment)>();
            for (int s = 0; s < fromX.Count; s++)
            {
                double reach = reachCells(s);
                int minX = Math.Max(0, (int)Math.Floor(Math.Min(fromX[s], toX[s]) - reach));
                int maxX = Math.Min(size - 1, (int)Math.Floor(Math.Max(fromX[s], toX[s]) + reach));
                int minZ = Math.Max(0, (int)Math.Floor(Math.Min(fromZ[s], toZ[s]) - reach));
                int maxZ = Math.Min(size - 1, (int)Math.Floor(Math.Max(fromZ[s], toZ[s]) + reach));
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    for (int cx = minX; cx <= maxX; cx++)
                    {
                        touches.Add((cz * size + cx, s));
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

            return (start, list);
        }

        /// <summary>
        /// The level of the water each corner's ground drains to, never above the corner itself: a stream's floor, a lake
        /// or the sea. Beside water it is the highest water level next to the corner, as a steep stream's next corner down
        /// lies well below the stretch beside it.
        /// </summary>
        /// <param name="stream">Level of the stream's floor at a corner, or negative infinity where no stream runs.</param>
        private static float[] WaterLevels(int size, float[] heights, float[] lakes, bool[] outlet, int[] receivers, int[] order, Func<int, float> stream)
        {
            var own = new float[heights.Length];
            for (int i = 0; i < own.Length; i++)
            {
                own[i] = outlet[i] ? heights[i] : lakes[i] > heights[i] + LakeDepth ? lakes[i] : stream(i);
            }

            var waters = new float[heights.Length];
            foreach (int i in order)
            {
                int r = receivers[i];
                bool wet = !float.IsNegativeInfinity(own[i]);
                float down = r < 0 ? heights[i] : waters[r];
                waters[i] = wet ? own[i] : Math.Min(heights[i], Math.Max(down, HighestAround(size, own, i, 0)));
            }

            return waters;
        }

        /// <summary>
        /// The level of the water the ground drains to at a point, in the grid's height units: the floor of the stream
        /// below, or a lake or the sea. It has no steps, unlike the relief of <see cref="Shape"/>, which jumps where a
        /// valley's reach ends.
        /// </summary>
        /// <param name="x">Position in grid cells.</param>
        /// <param name="z">Position in grid cells.</param>
        public double WaterBelow(double x, double z)
        {
            int cx = Math.Clamp((int)Math.Floor(x), 0, size - 2);
            int cz = Math.Clamp((int)Math.Floor(z), 0, size - 2);
            double fx = Math.Clamp(x - cx, 0, 1);
            double fz = Math.Clamp(z - cz, 0, 1);
            int c = cz * size + cx;
            double top = waters[c] + (waters[c + 1] - waters[c]) * fx;
            double bottom = waters[c + size] + (waters[c + size + 1] - waters[c + size]) * fx;
            return top + (bottom - top) * fz;
        }

        /// <summary>
        /// The least height of each corner's valley floor beside lakes, never above the corner's own ground; negative
        /// infinity where no lake matters. A stream cuts no lower than the lake it flows into, and near any lake no lower
        /// than its level, less <see cref="OutletCut"/> for each corner further away: a river leaving a lake starts at the
        /// lake's level, or it would have drained it.
        /// </summary>
        private static float[] LakeBases(int size, float[] heights, float[] lakes, bool[] outlet, int[] receivers, int[] order)
        {
            var bases = new float[heights.Length];
            for (int i = 0; i < bases.Length; i++)
            {
                bases[i] = !outlet[i] && lakes[i] > heights[i] + LakeDepth ? lakes[i] : float.NegativeInfinity;
            }

            for (int ring = 0; ring < LakeRimCells; ring++)
            {
                var inner = (float[])bases.Clone();
                for (int i = 0; i < bases.Length; i++)
                {
                    bases[i] = HighestAround(size, inner, i, 0);
                }
            }

            // Forth and back over the grid: every corner sees the lakes on all sides.
            for (int i = 0; i < bases.Length; i++)
            {
                bases[i] = HighestAround(size, bases, i, OutletCut);
            }

            for (int i = bases.Length - 1; i >= 0; i--)
            {
                bases[i] = HighestAround(size, bases, i, OutletCut);
            }

            foreach (int i in order)
            {
                int r = receivers[i];
                float below = r < 0 || outlet[i] ? float.NegativeInfinity : bases[r];
                bases[i] = lakes[i] > heights[i] + LakeDepth ? lakes[i] : Math.Min(Math.Max(bases[i], below), heights[i]);
            }

            return bases;
        }

        /// <summary>The highest of a corner's own value and those of the eight around it, theirs less a drop.</summary>
        private static float HighestAround(int size, float[] values, int i, float drop)
        {
            float highest = values[i];
            for (int z = Math.Max(0, i / size - 1); z <= Math.Min(size - 1, i / size + 1); z++)
            {
                for (int x = Math.Max(0, i % size - 1); x <= Math.Min(size - 1, i % size + 1); x++)
                {
                    highest = Math.Max(highest, values[z * size + x] - drop);
                }
            }

            return highest;
        }

        /// <summary>
        /// Ground across a valley whose river has cut down into its own fill: the floor at the level cut down to, then a
        /// band of terraces (flat treads, each <see cref="TerraceStep"/> above the last, joined by short slopes) up to
        /// about the old floor's level, then the valley side up to the hillside.
        /// </summary>
        /// <returns>The ground, and its height above the tread or floor it stands on (or above the top terrace, on the valley side).</returns>
        private static (double Ground, double Relief) Terraced(double distance, double floor, double reach, double floorLevel, double lowLevel, double surface)
        {
            double cut = Math.Max(0, floorLevel - lowLevel);
            double band = TerraceWidthPerCut * cut;
            reach = Math.Max(reach, floor + band + 1);
            if (distance <= floor)
            {
                return (Math.Min(surface, lowLevel), Math.Max(0, Math.Min(surface, lowLevel) - lowLevel));
            }

            if (distance <= floor + band)
            {
                double rise = cut * (distance - floor) / band;
                double tread = lowLevel + TerraceStep * Math.Floor(rise / TerraceStep);
                double ground = Math.Min(surface, lowLevel + Stair(rise));
                return (ground, Math.Max(0, ground - tread));
            }

            double top = lowLevel + Stair(cut);
            double u = Math.Min(1, (distance - floor - band) / (reach - floor - band));
            double side = Math.Min(surface, top + (surface - top) * u * u * (3 - 2 * u));
            return (side, Math.Max(0, side - top));
        }

        /// <summary>Height of the terrace surface a given rise above the floor: flat treads with a short smooth slope up to each next one.</summary>
        public static double Stair(double rise)
        {
            if (rise <= 0)
            {
                return 0;
            }

            double steps = rise / TerraceStep;
            double whole = Math.Floor(steps);
            double part = steps - whole;
            double up = part <= 1 - RiserShare ? 0 : (part - (1 - RiserShare)) / RiserShare;
            return TerraceStep * (whole + up * up * (3 - 2 * up));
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
        /// The stream line nearest a point among those whose valleys reach it: distance from the line in blocks and the
        /// stream's drainage area in km², or (<see cref="double.MaxValue"/>, 0) where no valley reaches.
        /// </summary>
        /// <param name="x">Position in grid cells.</param>
        /// <param name="z">Position in grid cells.</param>
        public (double Distance, double AreaKm2) Nearest(double x, double z)
        {
            int cx = Math.Clamp((int)Math.Floor(x), 0, size - 1);
            int cz = Math.Clamp((int)Math.Floor(z), 0, size - 1);
            int c = cz * size + cx;
            double best = double.MaxValue;
            double bestArea = 0;
            for (int k = cellStart[c]; k < cellStart[c + 1]; k++)
            {
                int s = cellSegments[k];
                double dx = bx[s] - ax[s];
                double dz = bz[s] - az[s];
                double lengthSquared = dx * dx + dz * dz;
                double t = lengthSquared <= 0 ? 0 : Math.Clamp(((x - ax[s]) * dx + (z - az[s]) * dz) / lengthSquared, 0, 1);
                double ox = x - (ax[s] + t * dx);
                double oz = z - (az[s] + t * dz);
                double distance = Math.Sqrt(ox * ox + oz * oz) * cell;

                // Where lines meet, the larger river's valley wins over a tributary about as near.
                if (distance - 0.002 * areas[s] < best - 0.002 * bestArea)
                {
                    best = distance;
                    bestArea = areas[s];
                }
            }

            return (best, bestArea);
        }

        /// <summary>Farthest from its line, in blocks, a stream's floods sweep sand away.</summary>
        private static double SweptReach(double areaKm2)
        {
            return areaKm2 > SweepingAreaKm2 ? SweptGap(areaKm2) + SweptEdge : 0;
        }

        /// <summary>Distance from a stream's line, in blocks, within which its floods leave no sand.</summary>
        public static double SweptGap(double areaKm2)
        {
            return 10 + 4 * Math.Sqrt(areaKm2);
        }

        /// <summary>
        /// Share of the sand that streams' floods leave at a point: 0 beside a stream, rising smoothly to 1 at the edge of
        /// the strip it sweeps. Unlike <see cref="Nearest"/>, which knows a stream only as far as its valley's sides reach,
        /// it follows each stream over the whole strip, so it has no steps.
        /// </summary>
        /// <param name="x">Position in grid cells.</param>
        /// <param name="z">Position in grid cells.</param>
        public double SandLeft(double x, double z)
        {
            (int[] start, int[] list) = swept.Value;
            int cx = Math.Clamp((int)Math.Floor(x), 0, size - 1);
            int cz = Math.Clamp((int)Math.Floor(z), 0, size - 1);
            int c = cz * size + cx;
            double least = 1;
            for (int k = start[c]; k < start[c + 1]; k++)
            {
                int s = list[k];
                if (areas[s] <= SweepingAreaKm2)
                {
                    continue;
                }

                double dx = bx[s] - ax[s];
                double dz = bz[s] - az[s];
                double lengthSquared = dx * dx + dz * dz;
                double t = lengthSquared <= 0 ? 0 : Math.Clamp(((x - ax[s]) * dx + (z - az[s]) * dz) / lengthSquared, 0, 1);
                double ox = x - (ax[s] + t * dx);
                double oz = z - (az[s] + t * dz);
                least = Math.Min(least, (Math.Sqrt(ox * ox + oz * oz) * cell - SweptGap(areas[s])) / SweptEdge);
            }

            least = Math.Max(0, least);
            return least * least * (3 - 2 * least);
        }

        /// <summary>
        /// How far out of the valleys a point lies: 0 on a valley's floor, rising smoothly over its sides to 1 where they
        /// end, and 1 beyond.
        /// </summary>
        /// <param name="x">Position in grid cells.</param>
        /// <param name="z">Position in grid cells.</param>
        public double OutOfValley(double x, double z)
        {
            int cx = Math.Clamp((int)Math.Floor(x), 0, size - 1);
            int cz = Math.Clamp((int)Math.Floor(z), 0, size - 1);
            int c = cz * size + cx;
            double least = 1;
            for (int k = cellStart[c]; k < cellStart[c + 1]; k++)
            {
                int s = cellSegments[k];
                double dx = bx[s] - ax[s];
                double dz = bz[s] - az[s];
                double lengthSquared = dx * dx + dz * dz;
                double t = lengthSquared <= 0 ? 0 : Math.Clamp(((x - ax[s]) * dx + (z - az[s]) * dz) / lengthSquared, 0, 1);
                double ox = x - (ax[s] + t * dx);
                double oz = z - (az[s] + t * dz);
                double floor = floorA[s] + t * (floorB[s] - floorA[s]);
                double reach = reachA[s] + t * (reachB[s] - reachA[s]);
                least = Math.Min(least, (Math.Sqrt(ox * ox + oz * oz) * cell - floor) / (reach - floor));
            }

            least = Math.Max(0, least);
            return least * least * (3 - 2 * least);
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
                if (lowA != null)
                {
                    double lowLevel = lowA[s] + Math.Min(along, 1) * (lowB[s] - lowA[s]);
                    if (surface <= lowLevel)
                    {
                        continue;
                    }

                    (double terraced, double above) = Terraced(distance, floorA[s] + t * (floorB[s] - floorA[s]), reach, floorLevel, lowLevel, surface);
                    if (terraced < ground)
                    {
                        ground = terraced;
                        relief = above;
                    }

                    continue;
                }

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
