using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Which way water flows over the whole land, so that every river tile leads its rivers the same way. A tile routed
    /// alone takes every edge of its grid for a way out and, on wide flat land, picks the one that happens to be nearest;
    /// its neighbours pick others, and two large rivers then run into each other head-on. Here the way to the sea is worked
    /// out on the coarse layer first, over hundreds of kilometres with nothing but the sea to drain into, then on the wide
    /// layer over squares of several tiles, whose edges take their levels and distances from the coarse map.
    /// </summary>
    public sealed class SharedDrainage
    {
        /// <summary>
        /// Cost of climbing one block of the finished land on the way to the sea, in blocks of distance. The river cuts
        /// through what it climbs, so it goes far around before it digs deep. Not in a source: of 0 to 1000, the value
        /// that left the shallowest trenches on test worlds.
        /// </summary>
        public const double ClimbCost = 1000;

        /// <summary>
        /// Height above the sea, in blocks of the finished land, at which a way costs twice what it does at sea level, so
        /// water crossing a filled hollow keeps to its low ground. Not in a source: values from half to twice this gave
        /// the same rivers on test worlds.
        /// </summary>
        public const double DearHeight = 19;

        /// <summary>
        /// Blocks of the finished land to a simulated block, for costs only. Not in a source: about what
        /// <see cref="Relief"/> gives lowland in a world 384 blocks tall.
        /// </summary>
        private const double Stretch = 2.4;

        /// <summary>Side of the squares the wide layer is routed in, in blocks: 4 river tiles at their default size, which then agree exactly.</summary>
        private const int SquareBlocks = 65536;

        /// <summary>Coarse cells the coarse map is routed over beyond each of its squares: 131 km, to reach a sea from the middle of a continent.</summary>
        private const int SeaMapMargin = 32;

        /// <summary>Cells along each side of the coarse map: one square with its margins.</summary>
        private const int SeaMapSide = LandscapeWorld.RegionCore + 2 * SeaMapMargin;

        /// <summary>Routed squares kept in memory of each kind; past that all are let go and those needed are routed again.</summary>
        private const int MostKept = 16;

        /// <summary>Smallest basin, in km², of a river whose way is followed upstream (see <see cref="UpstreamInflow.Entry.Course"/>). Not in a source.</summary>
        private const double CourseFromKm2 = 20;

        /// <summary>Wide-layer cells a river's way is followed upstream: about the side of a river tile.</summary>
        private const int CourseCells = 43;

        /// <summary>
        /// Smallest basin, in km², of a river that is followed from tile to tile (see <see cref="Crossings.Courses"/>). Not
        /// in a source: about the size from which a river is wide enough for a break to show.
        /// </summary>
        public const double SharedCourseKm2 = 100;

        /// <summary>Most wide-layer cells a river may run outside a rectangle and still count as running along its edge.</summary>
        private const int MostCellsOutside = 4;

        private readonly Func<double, double, double> regionHeight;
        private readonly Func<double, double, double> wideHeight;
        private readonly Func<double, double, double> rainWeight;
        private readonly double minSeaKm2;
        private readonly LandscapeWorld.IGridStore store;
        private readonly ConcurrentDictionary<long, Retried<SeaMap>> seaMaps = new ConcurrentDictionary<long, Retried<SeaMap>>();
        private readonly ConcurrentDictionary<long, Retried<WideMap>> wideMaps = new ConcurrentDictionary<long, Retried<WideMap>>();

        /// <param name="regionHeight">Height of the land, in simulated blocks above sea level, on the coarse layer (see <see cref="LandscapeWorld.RegionAt"/>).</param>
        /// <param name="wideHeight">The same on the wide layer (see <see cref="LandscapeWorld.WideAt"/>).</param>
        /// <param name="rainWeight">What a km² at a block position counts for its rain (1 on average), or null.</param>
        /// <param name="minSeaKm2">Smallest body of salt water that rivers end in.</param>
        /// <param name="store">Where coarse maps are kept between sessions, or null.</param>
        public SharedDrainage(Func<double, double, double> regionHeight, Func<double, double, double> wideHeight, Func<double, double, double> rainWeight, double minSeaKm2, LandscapeWorld.IGridStore store = null)
        {
            this.regionHeight = regionHeight;
            this.wideHeight = wideHeight;
            this.rainWeight = rainWeight;
            this.minSeaKm2 = minSeaKm2;
            this.store = store;
        }

        /// <summary>A stretch of a rectangle's edge, one wide-layer cell long, over which its water leaves for good.</summary>
        public readonly struct Exit
        {
            public Exit(double x, double z, double level, double cost)
            {
                X = x;
                Z = z;
                Level = level;
                Cost = cost;
            }

            /// <summary>Block position on the rectangle's edge (inside it) of the middle of the stretch.</summary>
            public double X { get; }

            public double Z { get; }

            /// <summary>Level water must reach to get to the sea from here, in simulated blocks above sea level.</summary>
            public double Level { get; }

            /// <summary>Cost of the way from here to the sea (see <see cref="StepCost"/> and <see cref="ClimbCost"/>).</summary>
            public double Cost { get; }
        }

        /// <summary>Where the water of a rectangle comes in from outside and where it leaves.</summary>
        public sealed class Crossings
        {
            public List<UpstreamInflow.Entry> Entries { get; } = new List<UpstreamInflow.Entry>();

            public List<Exit> Exits { get; } = new List<Exit>();

            /// <summary>The large rivers of the rectangle, each after the one it joins.</summary>
            public List<Course> Courses { get; } = new List<Course>();
        }

        /// <summary>The way one large river takes through a rectangle, or one of its large branches down to where it joins.</summary>
        public sealed class Course
        {
            /// <param name="points">See <see cref="Points"/>.</param>
            /// <param name="joins">See <see cref="Joins"/>.</param>
            /// <param name="entry">Where the river comes into the rectangle, or null where it starts inside.</param>
            public Course(IReadOnlyList<(double X, double Z)> points, bool joins, (double X, double Z)? entry)
            {
                Points = points;
                Joins = joins;
                Entered = entry.HasValue;
                Entry = entry ?? default;
            }

            /// <summary>Middles of the wide-layer cells along the way, upstream from its end.</summary>
            public IReadOnlyList<(double X, double Z)> Points { get; }

            /// <summary>Whether the way ends on a larger river (its last cell is the first point) instead of where the water leaves.</summary>
            public bool Joins { get; }

            /// <summary>Whether the river comes in from outside, at <see cref="Entry"/>.</summary>
            public bool Entered { get; }

            /// <summary>Block position of the <see cref="UpstreamInflow.Entry"/> the river comes in by.</summary>
            public (double X, double Z) Entry { get; }
        }

        /// <summary>Cost of a way over level ground.</summary>
        /// <param name="height">Height of the ground above sea level, in blocks of the finished land.</param>
        /// <param name="length">Length of the way, in blocks.</param>
        public static double StepCost(double height, double length)
        {
            double above = Math.Max(0, height) / DearHeight;
            return length * (1 + above * above);
        }

        /// <summary>Works out the crossings of the rectangle of blocks from the origin (inclusive) to the end (exclusive).</summary>
        /// <param name="courses">
        /// Also follow the large rivers (see <see cref="Crossings.Courses"/>), and count a river that leaves the rectangle and
        /// comes back in only once.
        /// </param>
        public Crossings Find(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel, bool courses = false)
        {
            WideMap map = WideMapAt((originX + endX) / 2.0, (originZ + endZ) / 2.0, threads);
            cancel.ThrowIfCancellationRequested();
            SeawardRouting routing = map.Routing;
            int count = map.Heights.Length;
            var inside = new bool[count];
            var area = new double[count];
            var wetArea = new double[count];
            for (int i = 0; i < count; i++)
            {
                (double x, double z) = map.MiddleOf(i);
                inside[i] = x >= originX && z >= originZ && x < endX && z < endZ;

                // The rectangle's own land is left out: the planner counts it itself.
                area[i] = inside[i] ? 0 : WideMap.LandKm2(map.Heights[i]);
                wetArea[i] = map.Rain[i] * area[i];
            }

            // Whether each cell's water comes through the rectangle from there on, nearest the outlets first.
            var returns = new bool[count];
            foreach (int cell in routing.Order)
            {
                int receiver = routing.Receivers[cell];
                returns[cell] = inside[cell] || (receiver != FlowRouting.NoReceiver && returns[receiver]);
            }

            double[] outside = courses ? SinceInside(routing, inside, area) : FlowRouting.Accumulate(routing.Receivers, routing.Order, area);
            double[] wetOutside = courses ? SinceInside(routing, inside, wetArea) : FlowRouting.Accumulate(routing.Receivers, routing.Order, wetArea);
            var crossings = new Crossings();
            for (int i = 0; i < count; i++)
            {
                int receiver = routing.Receivers[i];
                if (receiver == FlowRouting.NoReceiver || inside[i] == inside[receiver])
                {
                    continue;
                }

                (double x, double z) = map.MiddleOf(inside[i] ? receiver : i);
                x = Math.Clamp(x, originX, endX - 1);
                z = Math.Clamp(z, originZ, endZ - 1);
                if (!inside[i])
                {
                    crossings.Entries.Add(new UpstreamInflow.Entry(x, z, outside[i], rainWeight == null ? null : wetOutside[i], map.CourseTo(i)));
                }
                else if (!returns[receiver])
                {
                    crossings.Exits.Add(new Exit(x, z, routing.Levels[i], routing.Costs[i]));
                }
            }

            if (courses)
            {
                AddCourses(map, inside, (x, z) => (Math.Clamp(x, originX, endX - 1), Math.Clamp(z, originZ, endZ - 1)), crossings.Courses);
            }

            return crossings;
        }

        /// <summary>
        /// Sums what flows to each cell outside a rectangle since it last left the rectangle, so that a river which leaves
        /// and comes back in is not counted twice.
        /// </summary>
        private static double[] SinceInside(SeawardRouting routing, bool[] inside, double[] amounts)
        {
            var sums = (double[])amounts.Clone();
            for (int k = routing.Order.Length - 1; k >= 0; k--)
            {
                int cell = routing.Order[k];
                int receiver = routing.Receivers[cell];
                if (receiver != FlowRouting.NoReceiver && !inside[cell] && !inside[receiver])
                {
                    sums[receiver] += sums[cell];
                }
            }

            return sums;
        }

        /// <summary>Follows the large rivers through the cells inside a rectangle, main stems first.</summary>
        /// <param name="clamp">Moves a position to the rectangle's edge where it lies outside.</param>
        private static void AddCourses(WideMap map, bool[] inside, Func<double, double, (double X, double Z)> clamp, List<Course> courses)
        {
            int[] receivers = map.Routing.Receivers;
            var donors = new Dictionary<int, List<int>>();
            var mouths = new List<int>();
            var alongEdge = new HashSet<int>();
            for (int cell = 0; cell < inside.Length; cell++)
            {
                if (!inside[cell] || map.Basins[cell] < SharedCourseKm2)
                {
                    continue;
                }

                // A river that leaves for a few cells only is taken to run along the edge.
                var between = new List<int>();
                int next = receivers[cell];
                for (; between.Count < MostCellsOutside && next != FlowRouting.NoReceiver && !inside[next]; next = receivers[next])
                {
                    between.Add(next);
                }

                if (next != FlowRouting.NoReceiver && inside[next])
                {
                    AddDonor(next, cell);
                    alongEdge.UnionWith(between);
                }
                else
                {
                    mouths.Add(cell);
                }
            }

            // Large rivers that come in from outside.
            for (int cell = 0; cell < inside.Length; cell++)
            {
                int next = receivers[cell];
                if (!inside[cell] && map.Basins[cell] >= SharedCourseKm2 && next != FlowRouting.NoReceiver && inside[next] && !alongEdge.Contains(cell))
                {
                    AddDonor(next, cell);
                }
            }

            void AddDonor(int to, int from)
            {
                donors.TryAdd(to, new List<int>());
                donors[to].Add(from);
            }

            mouths.Sort((a, b) => map.Basins[b].CompareTo(map.Basins[a]));
            var open = new Queue<(int Cell, int Joined)>();
            mouths.ForEach(mouth => open.Enqueue((mouth, -1)));
            while (open.Count > 0)
            {
                (int cell, int joined) = open.Dequeue();
                var points = new List<(double X, double Z)>();
                if (joined >= 0)
                {
                    points.Add(map.MiddleOf(joined));
                }

                (double X, double Z)? entry = null;
                while (cell >= 0)
                {
                    (double x, double z) = map.MiddleOf(cell);
                    points.Add(clamp(x, z));
                    if (!inside[cell])
                    {
                        entry = clamp(x, z);
                        break;
                    }

                    if (!donors.TryGetValue(cell, out List<int> branches))
                    {
                        break;
                    }

                    // On up the largest branch; the others are followed later, down to here.
                    branches.Sort((a, b) => map.Basins[b].CompareTo(map.Basins[a]));
                    for (int i = 1; i < branches.Count; i++)
                    {
                        open.Enqueue((branches[i], cell));
                    }

                    for (int between = receivers[branches[0]]; between != cell; between = receivers[between])
                    {
                        (x, z) = map.MiddleOf(between);
                        points.Add(clamp(x, z));
                    }

                    cell = branches[0];
                }

                courses.Add(new Course(points, joined >= 0, entry));
            }
        }

        private WideMap WideMapAt(double x, double z, int threads)
        {
            // Shifted by half a square, so the middle of the usual world, where players start, lies inside one.
            int squareX = (int)Math.Floor(x / SquareBlocks + 0.5);
            int squareZ = (int)Math.Floor(z / SquareBlocks + 0.5);
            return Kept(wideMaps, squareX, squareZ, () => BuildWideMap(squareX, squareZ, threads));
        }

        private WideMap BuildWideMap(int squareX, int squareZ, int threads)
        {
            const int Cell = LandscapeWorld.WideCell;
            int fromX = squareX * SquareBlocks - SquareBlocks / 2;
            int fromZ = squareZ * SquareBlocks - SquareBlocks / 2;
            var map = new WideMap(FloorDiv(fromX - UpstreamInflow.Margin, Cell), FloorDiv(fromZ - UpstreamInflow.Margin, Cell), (SquareBlocks + 2 * UpstreamInflow.Margin) / Cell + 1);
            int side = map.Side;
            var surface = new float[map.Heights.Length];
            var steps = new float[map.Heights.Length];
            ReadByWindow(map, threads, (z, fromCell, toCell) =>
            {
                for (int i = z * side + fromCell; i < z * side + toCell; i++)
                {
                    (double x, double blockZ) = map.MiddleOf(i);
                    double height = wideHeight(x, blockZ);
                    map.Heights[i] = (float)height;
                    map.Rain[i] = height < 0 ? 0 : (float)(rainWeight?.Invoke(x, blockZ) ?? 1);
                    surface[i] = (float)Math.Max(height, 0);
                    steps[i] = (float)StepCost(height * Stretch, Cell);
                }
            });

            SeaMap seaMap = SeaMapAt(fromX + SquareBlocks / 2.0, fromZ + SquareBlocks / 2.0);
            bool[] outlets = LargeSeas(side, map.Heights, Cell);
            var levels = new float[outlets.Length];
            var costs = new float[outlets.Length];
            for (int i = 0; i < outlets.Length; i++)
            {
                if (!outlets[i] && OnEdge(i, side))
                {
                    outlets[i] = true;
                    (double x, double z) = map.MiddleOf(i);
                    (levels[i], costs[i]) = seaMap.At(x, z);
                }
            }

            map.Take(SeawardRouting.Route(new SeawardRouting.Land(side, surface, steps, (float)(ClimbCost * Stretch)), outlets, levels, costs));
            return map;
        }

        /// <summary>
        /// Goes over a map's rows window by window of the wide layer, each window's rows side by side. The land keeps only a
        /// few windows in memory, and rows across the whole map would need more of them at once.
        /// </summary>
        /// <param name="read">Reads part of a row: the row, and its cells from the second number up to the third.</param>
        private static void ReadByWindow(WideMap map, int threads, Action<int, int, int> read)
        {
            const int Window = LandscapeWorld.WideCore;
            for (int fromZ = 0; fromZ < map.Side; fromZ = NextWindow(map.StartZ + fromZ) - map.StartZ)
            {
                for (int fromX = 0; fromX < map.Side; fromX = NextWindow(map.StartX + fromX) - map.StartX)
                {
                    int toX = Math.Min(NextWindow(map.StartX + fromX) - map.StartX, map.Side);
                    int toZ = Math.Min(NextWindow(map.StartZ + fromZ) - map.StartZ, map.Side);
                    int first = fromX;
                    BackgroundWork.For(fromZ, toZ, threads, CancellationToken.None, z => read(z, first, toX));
                }
            }

            static int NextWindow(int cell)
            {
                return (FloorDiv(cell, Window) + 1) * Window;
            }
        }

        private SeaMap SeaMapAt(double x, double z)
        {
            // The same squares as the coarse layer's.
            const double Span = (double)LandscapeWorld.RegionCore * LandscapeWorld.RegionCell;
            int squareX = (int)Math.Floor(x / Span + 0.5);
            int squareZ = (int)Math.Floor(z / Span + 0.5);
            return Kept(seaMaps, squareX, squareZ, () => LoadOrBuildSeaMap(squareX, squareZ));
        }

        private SeaMap LoadOrBuildSeaMap(int squareX, int squareZ)
        {
            const double Cell = LandscapeWorld.RegionCell;
            const int FirstCell = LandscapeWorld.RegionCore / 2 + SeaMapMargin;
            double originX = (squareX * LandscapeWorld.RegionCore - FirstCell) * Cell;
            double originZ = (squareZ * LandscapeWorld.RegionCore - FirstCell) * Cell;
            string key = $"s{squareX}_{squareZ}";
            float[][] stored = store?.Load(key, SeaMapSide * SeaMapSide);
            if (stored != null && stored.Length == 2)
            {
                return new SeaMap(originX, originZ, stored[0], stored[1]);
            }

            // The coarse layer's squares under the map's corners, sides and middle are built side by side.
            BackgroundWork.For(0, 9, part =>
            {
                const double Half = (SeaMapSide - 1) / 2.0 * Cell;
                regionHeight(originX + part % 3 * Half, originZ + part / 3 * Half);
            });

            var heights = new float[SeaMapSide * SeaMapSide];
            BackgroundWork.For(0, SeaMapSide, z =>
            {
                for (int x = 0; x < SeaMapSide; x++)
                {
                    heights[z * SeaMapSide + x] = (float)regionHeight(originX + x * Cell, originZ + z * Cell);
                }
            });

            bool[] outlets = LargeSeas(SeaMapSide, heights, LandscapeWorld.RegionCell);
            for (int i = 0; i < outlets.Length; i++)
            {
                outlets[i] |= OnEdge(i, SeaMapSide);
            }

            float[] surface = Array.ConvertAll(heights, height => Math.Max(height, 0));
            float[] steps = Array.ConvertAll(heights, height => (float)StepCost(height * Stretch, Cell));
            SeawardRouting routing = SeawardRouting.Route(new SeawardRouting.Land(SeaMapSide, surface, steps, (float)(ClimbCost * Stretch)), outlets);
            store?.Save(key, new[] { routing.Levels, routing.Costs });
            return new SeaMap(originX, originZ, routing.Levels, routing.Costs);
        }

        private static T Kept<T>(ConcurrentDictionary<long, Retried<T>> maps, int squareX, int squareZ, Func<T> build)
            where T : class
        {
            long key = CellKey.Of(squareX, squareZ);
            if (!maps.ContainsKey(key) && maps.Count >= MostKept)
            {
                maps.Clear();
            }

            return maps.GetOrAdd(key, _ => new Retried<T>(build)).Value;
        }

        /// <summary>Cells of the bodies of salt water large enough for rivers to end in.</summary>
        private bool[] LargeSeas(int side, float[] heights, int cell)
        {
            var sea = new bool[heights.Length];
            var seen = new bool[heights.Length];
            double cellKm2 = (double)cell * cell / 1_000_000;
            for (int start = 0; start < heights.Length; start++)
            {
                if (seen[start] || heights[start] >= 0)
                {
                    continue;
                }

                var body = new List<int> { start };
                seen[start] = true;
                for (int next = 0; next < body.Count; next++)
                {
                    int x = body[next] % side;
                    int z = body[next] / side;
                    for (int nz = Math.Max(z - 1, 0); nz <= Math.Min(z + 1, side - 1); nz++)
                    {
                        for (int nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, side - 1); nx++)
                        {
                            int neighbour = nz * side + nx;
                            if (!seen[neighbour] && heights[neighbour] < 0)
                            {
                                seen[neighbour] = true;
                                body.Add(neighbour);
                            }
                        }
                    }
                }

                if (body.Count * cellKm2 >= minSeaKm2)
                {
                    body.ForEach(i => sea[i] = true);
                }
            }

            return sea;
        }

        private static bool OnEdge(int cell, int side)
        {
            int x = cell % side;
            int z = cell / side;
            return x == 0 || z == 0 || x == side - 1 || z == side - 1;
        }

        private static int FloorDiv(int value, int divisor)
        {
            return (int)Math.Floor((double)value / divisor);
        }

        /// <summary>The wide layer over one square of river tiles and the land around it, routed to the sea.</summary>
        private sealed class WideMap
        {
            /// <param name="startX">First wide-layer cell along x, counted from the world's corner.</param>
            /// <param name="startZ">First wide-layer cell along z.</param>
            /// <param name="side">Cells along each side.</param>
            public WideMap(int startX, int startZ, int side)
            {
                StartX = startX;
                StartZ = startZ;
                Side = side;
                Heights = new float[side * side];
                Rain = new float[side * side];
            }

            public int StartX { get; }

            public int StartZ { get; }

            public int Side { get; }

            public float[] Heights { get; }

            /// <summary>What each cell's area counts for its rain (1 on average).</summary>
            public float[] Rain { get; }

            public SeawardRouting Routing { get; private set; }

            /// <summary>Basin of each cell, in km².</summary>
            public double[] Basins { get; private set; }

            /// <summary>The cell of the largest branch that flows into each cell, or -1.</summary>
            public int[] Branches { get; private set; }

            /// <summary>Land in a cell of the given height, in km²: none in the sea.</summary>
            public static double LandKm2(float height)
            {
                return height < 0 ? 0 : (double)LandscapeWorld.WideCell * LandscapeWorld.WideCell / 1_000_000;
            }

            public (double X, double Z) MiddleOf(int cell)
            {
                return ((StartX + cell % Side + 0.5) * LandscapeWorld.WideCell, (StartZ + cell / Side + 0.5) * LandscapeWorld.WideCell);
            }

            /// <summary>Takes the finished routing, and finds the largest branch that flows into each cell.</summary>
            public void Take(SeawardRouting routing)
            {
                Routing = routing;
                Basins = FlowRouting.Accumulate(routing.Receivers, routing.Order, Array.ConvertAll(Heights, LandKm2));
                Branches = new int[Basins.Length];
                Array.Fill(Branches, -1);
                for (int cell = 0; cell < Branches.Length; cell++)
                {
                    int receiver = routing.Receivers[cell];
                    if (receiver != FlowRouting.NoReceiver && (Branches[receiver] < 0 || Basins[cell] > Basins[Branches[receiver]]))
                    {
                        Branches[receiver] = cell;
                    }
                }
            }

            /// <summary>The way a river came to a cell, upstream from it along its largest branch; empty for small streams.</summary>
            public List<(double X, double Z)> CourseTo(int cell)
            {
                var course = new List<(double X, double Z)>();
                for (; cell >= 0 && course.Count < CourseCells && Basins[cell] >= CourseFromKm2; cell = Branches[cell])
                {
                    course.Add(MiddleOf(cell));
                }

                return course;
            }
        }

        /// <summary>Levels and costs of the way to the sea over one square of the coarse layer and the land around it.</summary>
        private sealed class SeaMap
        {
            private readonly double originX;
            private readonly double originZ;
            private readonly float[] levels;
            private readonly float[] costs;

            public SeaMap(double originX, double originZ, float[] levels, float[] costs)
            {
                this.originX = originX;
                this.originZ = originZ;
                this.levels = levels;
                this.costs = costs;
            }

            /// <summary>Level and cost at a block position, blended between the coarse cells around it.</summary>
            public (float Level, float Cost) At(double x, double z)
            {
                double gridX = Math.Clamp((x - originX) / LandscapeWorld.RegionCell, 0, SeaMapSide - 1.001);
                double gridZ = Math.Clamp((z - originZ) / LandscapeWorld.RegionCell, 0, SeaMapSide - 1.001);
                int corner = (int)gridZ * SeaMapSide + (int)gridX;
                return (Blend(levels, corner, gridX % 1, gridZ % 1), Blend(costs, corner, gridX % 1, gridZ % 1));
            }

            private static float Blend(float[] values, int corner, double shareX, double shareZ)
            {
                double near = values[corner] * (1 - shareX) + values[corner + 1] * shareX;
                double far = values[corner + SeaMapSide] * (1 - shareX) + values[corner + SeaMapSide + 1] * shareX;
                return (float)(near * (1 - shareZ) + far * shareZ);
            }
        }
    }
}
