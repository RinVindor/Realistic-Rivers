using System;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// A square-celled grid laid over the world, sampled from the world's ground (<see cref="IGround"/>), with flow routed to the
    /// sea and drainage area summed downstream.
    /// </summary>
    public sealed class PlanningGrid
    {
        public int OriginX { get; }
        public int OriginZ { get; }
        public int CellSize { get; }
        public int Width { get; }
        public int Height { get; }

        /// <summary>Predicted surface height of each cell's sample column.</summary>
        public float[] Heights { get; }

        /// <summary>Cells whose ground is below sea level, which vanilla fills with sea or lake water.</summary>
        public bool[] Sea { get; }

        /// <summary>
        /// Block x of the spot a river through each cell passes: the cell's centre, or with lake finding the middle of
        /// the water a low cell holds (see <see cref="Sample"/>).
        /// </summary>
        public float[] AnchorX { get; }

        /// <summary>Block z of the spot a river through each cell passes (see <see cref="AnchorX"/>).</summary>
        public float[] AnchorZ { get; }

        /// <summary>
        /// With lake finding, cells whose centre is at most this many blocks above the sea are searched for ponds and
        /// lakes. Not in a source: vanilla's lowland hollows that fill with water lie on land within a few blocks of the
        /// sea's level.
        /// </summary>
        public const int LakeSearchBand = 6;

        /// <summary>Spots searched across a low cell, each way (so 4 × 4 per cell).</summary>
        public const int LakeSearchSteps = 4;

        /// <summary>
        /// Searched spots under water that make a cell a lake cell. Not in a source: a quarter of the cell, so water that
        /// fills a good part of a cell is routed through, and a puddle in a corner is not.
        /// </summary>
        public const int LakeSearchMinWet = 4;

        /// <summary>
        /// Cells on the floor or salt lake of a closed basin (see <see cref="GroundColumn.Closed"/>): water ends there, so
        /// they are outlets too (see <see cref="Route"/>), though they hold no sea. Cells where a stream falls into a
        /// swallow hole become sinks as well when flow is routed.
        /// </summary>
        public bool[] Sinks { get; }

        /// <summary>
        /// Cells of the dry valleys between a swallow hole and its spring, where no stream starts (see
        /// <see cref="SunkenStream"/>), or null where no stream vanishes.
        /// </summary>
        public bool[] DryBeds { get; private set; }

        /// <summary>Streams that vanish on this grid, with the cells they vanish and come back up in.</summary>
        public List<(SunkenStream Stream, int Hole, int Spring)> Swallowed { get; } = new List<(SunkenStream Stream, int Hole, int Spring)>();

        /// <summary>Vanilla rainfall, 0 to 255.</summary>
        public byte[] Rain { get; }

        /// <summary>
        /// Relative erodibility of the rock under each cell, by depth (see <see cref="StreamPowerErosion.Layers"/>);
        /// null until <see cref="Sample"/> is asked for rock.
        /// </summary>
        public float[] Erodibility { get; private set; }

        /// <summary>Blocks cut from each cell by erosion (0 or more); all zero until <see cref="Erode"/> runs.</summary>
        public float[] Cut { get; }

        /// <summary>Water cells that take river flow out of the grid: the sea and large lakes (see <see cref="Route"/>).</summary>
        public bool[] Outlets { get; private set; }

        public int[] Receivers { get; private set; }
        public float[] FilledHeights { get; private set; }

        /// <summary>Upstream drainage area in km².</summary>
        public double[] DrainageKm2 { get; private set; }

        /// <summary>Upstream drainage area in km², weighted by rainfall (what river size is computed from).</summary>
        public double[] WetDrainageKm2 { get; private set; }

        public PlanningGrid(int originX, int originZ, int cellSize, int width, int height)
        {
            OriginX = originX;
            OriginZ = originZ;
            CellSize = cellSize;
            Width = width;
            Height = height;
            Heights = new float[width * height];
            Sea = new bool[width * height];
            Rain = new byte[width * height];
            Sinks = new bool[width * height];
            lakes = new bool[width * height];
            Cut = new float[width * height];
            AnchorX = new float[width * height];
            AnchorZ = new float[width * height];
        }

        public double CellAreaKm2 => (double)CellSize * CellSize / 1_000_000.0;

        /// <summary>Block x, z of a cell's sample column (its centre).</summary>
        public (int X, int Z) SamplePoint(int cellX, int cellZ)
        {
            return (OriginX + cellX * CellSize + CellSize / 2, OriginZ + cellZ * CellSize + CellSize / 2);
        }

        /// <summary>Cell index containing a block position, or -1 outside the grid.</summary>
        public int CellAt(double blockX, double blockZ)
        {
            int cellX = (int)Math.Floor((blockX - OriginX) / CellSize);
            int cellZ = (int)Math.Floor((blockZ - OriginZ) / CellSize);
            if (cellX < 0 || cellZ < 0 || cellX >= Width || cellZ >= Height)
            {
                return -1;
            }

            return cellZ * Width + cellX;
        }

        /// <summary>
        /// Samples every cell from the ground, in parallel. With <paramref name="withRock"/>, on ground that offers its
        /// rock (<see cref="IGround.Erodible"/>), it also reads how easily each cell's rock erodes, for <see cref="Erode"/>.
        /// With <paramref name="findLakes"/>, a cell whose centre is dry but low (<see cref="LakeSearchBand"/>) is searched
        /// on a finer grid: where enough of it lies under water it counts as water at the lowest wet spot's height, and
        /// rivers through it pass the middle of that water, so they run through ponds and lakes instead of past their
        /// edges.
        /// </summary>
        /// <param name="lakeSurfaces">Cells under a lake above sea level take the lake's surface as their height, so water is routed across it level.</param>
        public void Sample(IGround ground, int threads, CancellationToken cancel, bool withRock = false, bool findLakes = false, bool lakeSurfaces = false)
        {
            bool rock = withRock && ground.Erodible;
            Erodibility = rock ? new float[Width * Height * StreamPowerErosion.Layers] : null;
            int seaLevel = ground.SeaLevel;
            BackgroundWork.For(0, Height, threads, cancel, cellZ =>
            {
                for (int cellX = 0; cellX < Width; cellX++)
                {
                    (int x, int z) = SamplePoint(cellX, cellZ);
                    GroundColumn column = ground.At(x, z);
                    int cell = cellZ * Width + cellX;
                    Heights[cell] = lakeSurfaces ? column.LakeTop : column.Height;
                    lakes[cell] = column.InLake;
                    Sea[cell] = column.Height < seaLevel - 1;
                    Rain[cell] = (byte)Math.Clamp(column.Rain, 0, 255);
                    Sinks[cell] = column.Closed && !Sea[cell];
                    AnchorX[cell] = x;
                    AnchorZ[cell] = z;
                    if (findLakes && !Sea[cell] && !(lakeSurfaces && column.InLake) && column.Height <= seaLevel + LakeSearchBand)
                    {
                        FindLake(ground, cellX, cellZ, cell, seaLevel);
                    }

                    if (rock)
                    {
                        ground.FillErodibility(x, z, column.Height, Erodibility.AsSpan(cell * StreamPowerErosion.Layers, StreamPowerErosion.Layers));
                    }
                }
            });
        }

        /// <summary>
        /// In closed basins that hold a salt lake, leaves only the lake as the place where rivers end: its dry floor lets
        /// them run on to the water. Floors without a lake (playas) still end them.
        /// </summary>
        public void OpenLakeFloors()
        {
            var reached = new Queue<int>();
            for (int i = 0; i < Sinks.Length; i++)
            {
                if (Sinks[i] && lakes[i])
                {
                    reached.Enqueue(i);
                }
            }

            while (reached.Count > 0)
            {
                int cell = reached.Dequeue();
                int cellX = cell % Width;
                int cellZ = cell / Width;
                for (int z = Math.Max(0, cellZ - 1); z <= Math.Min(Height - 1, cellZ + 1); z++)
                {
                    for (int x = Math.Max(0, cellX - 1); x <= Math.Min(Width - 1, cellX + 1); x++)
                    {
                        int next = z * Width + x;
                        if (Sinks[next] && !lakes[next])
                        {
                            Sinks[next] = false;
                            reached.Enqueue(next);
                        }
                    }
                }
            }
        }

        /// <summary>Searches a low dry cell on a finer grid and makes it a lake cell where enough of it is under water.</summary>
        private void FindLake(IGround ground, int cellX, int cellZ, int cell, int seaLevel)
        {
            int wet = 0;
            int lowest = int.MaxValue;
            double sumX = 0;
            double sumZ = 0;
            int step = CellSize / LakeSearchSteps;
            for (int j = 0; j < LakeSearchSteps; j++)
            {
                for (int i = 0; i < LakeSearchSteps; i++)
                {
                    int x = OriginX + cellX * CellSize + i * step + step / 2;
                    int z = OriginZ + cellZ * CellSize + j * step + step / 2;
                    int height = ground.At(x, z).Height;
                    if (height < seaLevel - 1)
                    {
                        wet++;
                        lowest = Math.Min(lowest, height);
                        sumX += x;
                        sumZ += z;
                    }
                }
            }

            if (wet < LakeSearchMinWet)
            {
                return;
            }

            Heights[cell] = lowest;
            Sea[cell] = true;
            AnchorX[cell] = (float)(sumX / wet);
            AnchorZ[cell] = (float)(sumZ / wet);
        }

        /// <summary>Cells either way along the edge searched for one that leads into the grid (see <see cref="InflowCell"/>): 8 cells is 512 blocks at the default size.</summary>
        public const int InflowSearchCells = 8;

        /// <summary>Rows of cells inward from the edge searched, one after another, until one leads into the grid (see <see cref="InflowCell"/>).</summary>
        public const int InflowSearchDepth = 16;

        /// <summary>Steps a cell's flow is followed to see that it leads into the grid rather than straight back out of it.</summary>
        private const int InflowLeadSteps = 24;

        /// <summary>
        /// The cell that drainage crossing into the grid at a block position on its edge is added to: of the cells one in
        /// from that edge within <see cref="InflowSearchCells"/> along it, the lowest whose flow leads into the grid (it
        /// runs <see cref="InflowLeadSteps"/> steps without leaving it, or ends in water); where none does, the next row
        /// in, and so on for <see cref="InflowSearchDepth"/> rows (where the edge of the grid drains outward, the river
        /// from outside joins the first stream inside that does not). The land around the grid is
        /// routed at a coarser scale, so its river can cross a cell or two away from the fine valley it belongs to.
        /// Returns -1 when no cell there leads in (the flow would only leave again).
        /// </summary>
        public int InflowCell(double blockX, double blockZ)
        {
            if (Receivers == null || Width < 3 || Height < 3)
            {
                return -1;
            }

            int start = laid == null ? -1 : laid.StartOf(blockX, blockZ);
            if (start >= 0)
            {
                return start;
            }

            int cx = Math.Clamp((int)Math.Floor((blockX - OriginX) / CellSize), 0, Width - 1);
            int cz = Math.Clamp((int)Math.Floor((blockZ - OriginZ) / CellSize), 0, Height - 1);

            // Which edge the crossing is on: search along it, one cell in.
            int toWest = cx;
            int toEast = Width - 1 - cx;
            int toNorth = cz;
            int toSouth = Height - 1 - cz;
            int nearest = Math.Min(Math.Min(toWest, toEast), Math.Min(toNorth, toSouth));
            bool alongZ = nearest == toWest || nearest == toEast;
            int fixedX = nearest == toWest ? 1 : Width - 2;
            int fixedZ = nearest == toNorth ? 1 : Height - 2;
            int inX = nearest == toWest ? 1 : nearest == toEast ? -1 : 0;
            int inZ = nearest == toNorth ? 1 : nearest == toSouth ? -1 : 0;
            int best = -1;
            float bestHeight = float.MaxValue;
            for (int depth = 0; depth < InflowSearchDepth && best < 0; depth++)
            {
                for (int offset = -InflowSearchCells; offset <= InflowSearchCells; offset++)
                {
                    int x = alongZ ? fixedX + inX * depth : Math.Clamp(cx + offset, 1, Width - 2);
                    int z = alongZ ? Math.Clamp(cz + offset, 1, Height - 2) : fixedZ + inZ * depth;
                    if (x < 1 || z < 1 || x > Width - 2 || z > Height - 2)
                    {
                        continue;
                    }

                    int cell = z * Width + x;
                    if (Heights[cell] < bestHeight && LeadsIn(cell))
                    {
                        best = cell;
                        bestHeight = Heights[cell];
                    }
                }
            }

            return best;
        }

        /// <summary>True when a cell's flow runs <see cref="InflowLeadSteps"/> steps without leaving the grid, or ends in water inside it.</summary>
        private bool LeadsIn(int cell)
        {
            for (int step = 0; step < InflowLeadSteps; step++)
            {
                int next = Receivers[cell];
                if (next == FlowRouting.NoReceiver)
                {
                    int x = cell % Width;
                    int z = cell / Width;
                    bool onEdge = x == 0 || z == 0 || x == Width - 1 || z == Height - 1;
                    return !onEdge;
                }

                cell = next;
            }

            return true;
        }

        /// <summary>True when a cell or one of its eight neighbours is water.</summary>
        public bool NearWater(int cell)
        {
            int cellX = cell % Width;
            int cellZ = cell / Width;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cellX + dx;
                    int z = cellZ + dz;
                    if (x >= 0 && z >= 0 && x < Width && z < Height && Sea[z * Width + x])
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// How many times wider than one cell the valleys erosion cuts are, each side. Not in the source; two cells
        /// (128 blocks) gives valley sides that lean back from the river at hill-like slopes.
        /// </summary>
        public const int ValleyWideningPasses = 2;

        /// <summary>
        /// Cuts valleys into the sampled heights with stream power erosion (see <see cref="StreamPowerErosion"/>).
        /// Land is never cut below sea level or by more than <paramref name="maxCut"/> blocks; water cells are left
        /// alone. Fills <see cref="Cut"/> and lowers <see cref="Heights"/>, so routing afterwards follows the valleys.
        /// </summary>
        public void Erode(double strength, int maxCut, int seaLevel, double minOutletKm2, int seed)
        {
            if (strength <= 0 || Erodibility == null)
            {
                return;
            }

            int count = Width * Height;
            var original = (float[])Heights.Clone();
            var floor = new float[count];
            var wetArea = new double[count];
            double cellArea = CellAreaKm2;
            for (int i = 0; i < count; i++)
            {
                floor[i] = Sea[i] ? Heights[i] : Math.Max(Heights[i] - maxCut, Math.Min(Heights[i], seaLevel));
                wetArea[i] = cellArea * RainWeight(Rain[i]);
            }

            bool[] outlets = LargeWater(minOutletKm2);
            StreamPowerErosion.Run(Width, Height, Heights, outlets, floor, wetArea, Erodibility, strength, FlatPreference(seed));
            for (int i = 0; i < count; i++)
            {
                Cut[i] = original[i] - Heights[i];
            }

            StreamPowerErosion.WidenValleys(Width, Height, Cut, Sea, ValleyWideningPasses);
            for (int i = 0; i < count; i++)
            {
                Cut[i] = Math.Clamp(Cut[i], 0, original[i] - floor[i]);
                Heights[i] = original[i] - Cut[i];
            }
        }

        /// <summary>
        /// Blocks cut at a block position, interpolated between the cell centres around it (0 outside the grid).
        /// </summary>
        public double CutAt(double blockX, double blockZ)
        {
            double gx = (blockX - OriginX) / CellSize - 0.5;
            double gz = (blockZ - OriginZ) / CellSize - 0.5;
            int x0 = (int)Math.Floor(gx);
            int z0 = (int)Math.Floor(gz);
            double fx = gx - x0;
            double fz = gz - z0;
            double a = CutClamped(x0, z0);
            double b = CutClamped(x0 + 1, z0);
            double c = CutClamped(x0, z0 + 1);
            double d = CutClamped(x0 + 1, z0 + 1);
            return (a * (1 - fx) + b * fx) * (1 - fz) + (c * (1 - fx) + d * fx) * fz;
        }

        private float CutClamped(int cellX, int cellZ)
        {
            return Cut[Math.Clamp(cellZ, 0, Height - 1) * Width + Math.Clamp(cellX, 0, Width - 1)];
        }

        /// <summary>
        /// Routes flow and sums drainage areas. Water ends in the sea, in lakes of at least
        /// <paramref name="minOutletKm2"/>, in closed basins (<see cref="Sinks"/>), and (when asked) off the grid edge.
        /// Smaller ponds are crossed by the rivers that reach them, so they do not cut the drainage network into thousands
        /// of tiny basins.
        /// </summary>
        /// <param name="seed">World seed, for the pattern water follows across flat ground.</param>
        /// <param name="inflows">
        /// Optional drainage flowing into the grid from beyond it (see <see cref="IUpstreamGround"/>). Each is added, weighted
        /// by the rain over the land it comes from where that is known and by the rain there otherwise, to the cell near its crossing that leads into the grid (see <see cref="InflowCell"/>).
        /// </param>
        /// <param name="sunken">Optional streams that vanish underground (see <see cref="Sink"/>).</param>
        /// <param name="wideSwallows">Streams that vanish keep to their own valleys, and rivers larger than a hole's own stream may vanish in it (see <see cref="WorldRiverSettings.WideSwallows"/>).</param>
        public void Route(bool edgesAreOutlets, double minOutletKm2, int seed, IReadOnlyList<Landscape.UpstreamInflow.Entry> inflows = null, IReadOnlyList<SunkenStream> sunken = null, bool wideSwallows = false)
        {
            Outlets = LargeWater(minOutletKm2);
            for (int i = 0; i < Outlets.Length; i++)
            {
                Outlets[i] |= Sinks[i];
            }

            bool lead = wideSwallows && sunken != null && sunken.Count > 0;
            List<SunkenStream> led = lead ? new List<SunkenStream>(sunken) : null;
            float[] preference = FlatPreference(seed);
            RouteOver(lead ? WithValleysOf(led) : Heights, edgesAreOutlets, preference, inflows, out float[] filled, out int[] receivers, out int[] order);
            SumOwn(receivers, inflows, out double[] area, out double[] wetArea);
            while (lead && led.RemoveAll(LargeRiverAt(FlowRouting.Accumulate(receivers, order, area))) > 0)
            {
                // That valley's trench drew a large river out of its own: the stream takes its chance without one.
                RouteOver(WithValleysOf(led), edgesAreOutlets, preference, inflows, out filled, out receivers, out order);
                SumOwn(receivers, inflows, out area, out wetArea);
            }

            FilledHeights = filled;
            Receivers = receivers;

            int[] drains = receivers;
            if (sunken != null && sunken.Count > 0)
            {
                drains = Sink(sunken, FlowRouting.Accumulate(receivers, order, area), wideSwallows);
            }

            DrainageKm2 = FlowRouting.Accumulate(drains, order, area);
            WetDrainageKm2 = FlowRouting.Accumulate(drains, order, wetArea);
        }

        /// <summary>
        /// How much higher another way out may lie, in blocks, for a river to take it rather than run up into a lake that
        /// stands above its ground, where its water would have to stand above the land for kilometres. Not in a source:
        /// 10 left more such rivers on test worlds than 30 did, and 30 made them rarer than before
        /// <see cref="WorldRiverSettings.SharedFlow"/>.
        /// </summary>
        private const float LakeRise = 30;

        /// <summary>
        /// Basin, in km², from which a river takes the shared way to the sea; smaller streams run to the nearest such river
        /// as on any grid. Not in a source: sent the shared way too, small streams on flat land ran side by side for
        /// kilometres, and 8 left more of them than 20.
        /// </summary>
        private const double SharedRiverKm2 = 20;

        /// <summary>Cells under a lake above sea level.</summary>
        private readonly bool[] lakes;

        /// <summary>Where water leaves the grid (see <see cref="LeaveOnlyAt"/>), or null where every edge is a way out.</summary>
        private Ways ways;

        /// <summary>The large rivers whose courses are given (see <see cref="Follow"/>), or null.</summary>
        private IReadOnlyList<Landscape.SharedDrainage.Course> shared;

        /// <summary>Those courses on this grid, once it is routed.</summary>
        private SharedCourses laid;

        /// <summary>The large rivers of the tiles beside this one that lead, which the courses follow.</summary>
        private NeighbourRivers guides;

        /// <summary>
        /// Makes water leave the grid only over the given stretches of its edge, which lie on the way to the sea of the
        /// land as a whole, so that this grid and its neighbours lead the same river the same way.
        /// </summary>
        /// <param name="groundY">Y of the ground at a simulated height.</param>
        public void LeaveOnlyAt(IReadOnlyList<Landscape.SharedDrainage.Exit> exits, Func<double, double> groundY, int seaLevel)
        {
            const double Half = Landscape.LandscapeWorld.WideCell / 2.0;
            ways = new Ways(Heights.Length, seaLevel);
            var nearest = new double[Heights.Length];
            Array.Fill(nearest, double.MaxValue);
            foreach (Landscape.SharedDrainage.Exit exit in exits)
            {
                for (int cellZ = 0; cellZ < Height; cellZ++)
                {
                    bool edgeRow = cellZ == 0 || cellZ == Height - 1;
                    for (int cellX = 0; cellX < Width; cellX += edgeRow ? 1 : Width - 1)
                    {
                        (int x, int z) = SamplePoint(cellX, cellZ);
                        double alongX = Math.Abs(x - exit.X);
                        double alongZ = Math.Abs(z - exit.Z);
                        int cell = cellZ * Width + cellX;
                        if (alongX <= Half && alongZ <= Half && alongX + alongZ < nearest[cell])
                        {
                            nearest[cell] = alongX + alongZ;
                            ways.Open[cell] = true;
                            ways.Levels[cell] = (float)groundY(exit.Level);
                            ways.Costs[cell] = (float)exit.Cost;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Makes the large rivers run as the tiles beside this one have them (see <see cref="SharedCourses"/>). Only for grids
        /// whose ways out are given (see <see cref="LeaveOnlyAt"/>).
        /// </summary>
        public void Follow(IReadOnlyList<Landscape.SharedDrainage.Course> courses, NeighbourRivers neighbours)
        {
            shared = courses;
            guides = neighbours;
        }

        /// <summary>Routes water over the given heights to the outlets and off the grid, by the ways given or over every edge.</summary>
        /// <param name="inflows">Drainage from beyond the grid, which decides with the grid's own which rivers are large (see <see cref="SharedRiverKm2"/>).</param>
        private void RouteOver(float[] heights, bool edgesAreOutlets, float[] preference, IReadOnlyList<Landscape.UpstreamInflow.Entry> inflows, out float[] filled, out int[] receivers, out int[] order)
        {
            if (ways == null)
            {
                FlowRouting.Route(Width, Height, heights, Outlets, edgesAreOutlets, preference, out filled, out receivers, out order);
                return;
            }

            var surface = new float[heights.Length];
            var ends = new bool[heights.Length];
            var levels = new float[heights.Length];
            var steps = new float[heights.Length];
            for (int i = 0; i < heights.Length; i++)
            {
                // Small ponds at sea level are crossed at their surface, not along their floor.
                surface[i] = Sea[i] ? Math.Max(heights[i], ways.SeaLevel - 1) : heights[i];
                ends[i] = Outlets[i] || ways.Open[i];
                levels[i] = Outlets[i] ? surface[i] : ways.Levels[i];

                // The pattern makes some flat ground dearer to cross than other, so rivers wander over it.
                double wander = 0.1 + 3 * Math.Pow(preference[i], 3);
                steps[i] = (float)(Landscape.SharedDrainage.StepCost(surface[i] - ways.SeaLevel, CellSize) * wander);
            }

            float[] costs = ways.Costs;
            if (shared != null)
            {
                costs = (float[])costs.Clone();
                laid = new SharedCourses(this, surface, steps, lakes, LakeRise, guides);
                laid.Lay(shared, ends, levels, costs);
                foreach (int cell in laid.Cells)
                {
                    ends[cell] = true;
                    surface[cell] = levels[cell] = laid.Beds[cell];
                    costs[cell] = laid.Costs[cell];
                }
            }

            var land = new SeawardRouting.Land(Width, surface, steps, (float)Landscape.SharedDrainage.ClimbCost, lakes, LakeRise);
            SeawardRouting routing = SeawardRouting.Route(land, ends, levels, costs);
            int[] reached = laid == null ? routing.Order : JoinCourses(routing);
            SumOwn(routing.Receivers, inflows, out double[] area, out _);
            double[] basins = FlowRouting.Accumulate(routing.Receivers, reached, area);
            for (int i = 0; i < ends.Length; i++)
            {
                ends[i] |= basins[i] >= SharedRiverKm2;
            }

            // Smaller streams find their own way to those rivers.
            FlowRouting.Route(Width, Height, surface, ends, false, preference, out filled, out receivers, out int[] streams);
            order = new int[streams.Length];
            int at = 0;
            foreach (int cell in reached)
            {
                if (ends[cell])
                {
                    receivers[cell] = routing.Receivers[cell];
                    order[at++] = cell;
                }
            }

            foreach (int cell in streams)
            {
                if (!ends[cell])
                {
                    order[at++] = cell;
                }
            }
        }

        /// <summary>
        /// Lets the shared courses, which the land was routed to as if they were outlets, run on to where they end.
        /// Returns the cells in an order in which each comes after its receiver.
        /// </summary>
        private int[] JoinCourses(SeawardRouting routing)
        {
            var order = new List<int>(routing.Order.Length);
            order.AddRange(Array.FindAll(routing.Order, cell => routing.Receivers[cell] == FlowRouting.NoReceiver && laid.Next[cell] == FlowRouting.NoReceiver));
            order.AddRange(laid.Cells);
            order.AddRange(Array.FindAll(routing.Order, cell => routing.Receivers[cell] != FlowRouting.NoReceiver));
            foreach (int cell in laid.Cells)
            {
                routing.Receivers[cell] = laid.Next[cell];
            }

            return order.ToArray();
        }

        /// <summary>The edge cells water leaves a grid at, the level it needs there, and what the rest of its way costs.</summary>
        private sealed class Ways
        {
            public Ways(int count, int seaLevel)
            {
                SeaLevel = seaLevel;
                Open = new bool[count];
                Levels = new float[count];
                Costs = new float[count];
            }

            public int SeaLevel { get; }

            public bool[] Open { get; }

            public float[] Levels { get; }

            public float[] Costs { get; }
        }

        /// <summary>What each cell sheds itself, in km², plain and weighted by its rain, with what flows into the grid from beyond it.</summary>
        private void SumOwn(int[] receivers, IReadOnlyList<Landscape.UpstreamInflow.Entry> inflows, out double[] area, out double[] wetArea)
        {
            Receivers = receivers;
            double cellArea = CellAreaKm2;
            area = new double[Heights.Length];
            wetArea = new double[Heights.Length];
            for (int i = 0; i < area.Length; i++)
            {
                area[i] = cellArea;
                wetArea[i] = cellArea * RainWeight(Rain[i]);
            }

            if (inflows == null)
            {
                return;
            }

            foreach (Landscape.UpstreamInflow.Entry entry in inflows)
            {
                int target = InflowCell(entry.X, entry.Z);
                if (target >= 0)
                {
                    area[target] += entry.AreaKm2;
                    wetArea[target] += entry.WetAreaKm2 ?? entry.AreaKm2 * RainWeight(Rain[target]);
                }
            }
        }

        /// <summary>Whether a river too large to vanish runs through a stream's hole, by the drainage of each cell in km².</summary>
        private Predicate<SunkenStream> LargeRiverAt(double[] area)
        {
            return stream =>
            {
                int hole = CellAt(stream.X, stream.Z);
                return hole >= 0 && area[hole] > WidestSwallowedKm2;
            };
        }

        /// <summary>
        /// The grid's heights with the valley of each vanishing stream lowered into a trench that only falls, for routing
        /// alone. On gentle land this grid's few samples can miss a shallow valley and lead its stream past the hole.
        /// </summary>
        private float[] WithValleysOf(IReadOnlyList<SunkenStream> sunken)
        {
            var lowered = (float[])Heights.Clone();
            foreach (SunkenStream stream in sunken)
            {
                float bed = float.MaxValue;
                int last = -1;
                for (int k = 1; stream.Valley != null && k < stream.Valley.Count; k++)
                {
                    (double fromX, double fromZ) = stream.Valley[k - 1];
                    (double toX, double toZ) = stream.Valley[k];
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(toX - fromX), Math.Abs(toZ - fromZ)) / (CellSize / 4.0)));
                    for (int step = 0; step <= steps; step++)
                    {
                        double t = step / (double)steps;
                        int cell = CellAt(fromX + (toX - fromX) * t, fromZ + (toZ - fromZ) * t);
                        if (cell < 0 || cell == last || Outlets[cell])
                        {
                            continue;
                        }

                        last = cell;
                        if (DistanceTo(cell, stream.X, stream.Z) > PitReach)
                        {
                            bed = Math.Min(bed, Heights[cell] - ValleyTrench);
                        }

                        lowered[cell] = Math.Min(lowered[cell], bed);
                    }
                }
            }

            return lowered;
        }

        /// <summary>
        /// Distance from a hole's middle, in blocks, within which the ground may be the pit's own: its depth is not carried
        /// down the trench, which would draw other rivers in.
        /// </summary>
        private const double PitReach = Landscape.Karst.WidestSwallow * Landscape.Karst.UpstreamStretch;

        /// <summary>How far below the ground a vanishing stream's valley is laid for routing, in blocks: more than the land's block-scale roughness.</summary>
        private const float ValleyTrench = 2;

        /// <summary>Farthest, in cells, the cell a stream vanishes in may lie from its swallow hole, and the one it returns in from its spring.</summary>
        private const double SwallowReach = 2.5;

        /// <summary>
        /// Largest basin, in km², a stream at a swallow hole may have here and still vanish: this grid can lay the divides
        /// of gentle land elsewhere than the land's own tile did.
        /// </summary>
        private const double MostSwallowedKm2 = 1.6 * Landscape.SinkingStreams.MaxAreaKm2;

        /// <summary>
        /// The same, in km², where nothing smaller reaches the hole: this grid sometimes runs a river from the next valley,
        /// or from beyond the land's tile, past it. Not in a source: above the 8 to 17 km² of such rivers in test tiles.
        /// </summary>
        private const double WidestSwallowedKm2 = 24;

        /// <summary>Most cells a dry valley is followed from its swallow hole to its spring.</summary>
        private const int MaxDryCells = 48;

        /// <summary>
        /// Ends each vanishing stream at its swallow hole and starts it again at its spring: the cell of the stream's
        /// course nearest the hole becomes an outlet at the hole's middle, and the water that reaches it is handed to the
        /// cell nearest the spring farther down the same course. Where the grid
        /// has no stream of a fitting size at the hole, nothing changes.
        /// </summary>
        /// <param name="area">Drainage of each cell before any stream vanishes, in km².</param>
        /// <param name="wideSwallows">Whether a hole no stream of a fitting size reaches takes a larger river that does.</param>
        /// <returns>The cell each cell's water goes to, underground stretches included.</returns>
        private int[] Sink(IReadOnlyList<SunkenStream> sunken, double[] area, bool wideSwallows)
        {
            var drains = (int[])Receivers.Clone();
            DryBeds = new bool[Receivers.Length];
            foreach (SunkenStream stream in sunken)
            {
                int hole = NearestCell(stream, area, MostSwallowedKm2);
                if (hole < 0 && wideSwallows)
                {
                    hole = NearestCell(stream, area, WidestSwallowedKm2);
                }

                if (hole < 0 || DryBeds[hole])
                {
                    continue;
                }

                var bed = new List<int>();
                int spring = -1;
                int asFar = -1;
                double nearest = SwallowReach * CellSize;
                double away = Math.Sqrt(Math.Pow(stream.SpringX - stream.X, 2) + Math.Pow(stream.SpringZ - stream.Z, 2));
                int cell = Receivers[hole];
                for (int step = 0; step < MaxDryCells && cell != FlowRouting.NoReceiver && !Sea[cell] && !Sinks[cell]; step++)
                {
                    double distance = DistanceTo(cell, stream.SpringX, stream.SpringZ);
                    if (distance < nearest)
                    {
                        nearest = distance;
                        spring = bed.Count;
                    }

                    if (asFar < 0 && DistanceTo(cell, stream.X, stream.Z) >= away)
                    {
                        asFar = bed.Count;
                    }

                    bed.Add(cell);
                    cell = Receivers[cell];
                }

                bool atSpring = spring >= 2;
                if (!atSpring)
                {
                    // The grid's course leaves the valley another way: the water returns as far down that way instead.
                    spring = asFar >= 2 ? asFar : bed.Count - 1;
                }

                if (spring < 2)
                {
                    continue;
                }

                // The bed leaks: what the dry valley's sides shed joins the stream underground instead of gathering into a
                // river of its own, down to where a side stream too large to lose comes in.
                int back = bed[spring];
                bool leaks = true;
                for (int k = 0; k < spring; k++)
                {
                    DryBeds[bed[k]] = true;
                    leaks &= LargestSideStream(bed[k], k == 0 ? hole : bed[k - 1], area) < Landscape.SinkingStreams.SideStreamKm2;
                    if (leaks)
                    {
                        drains[bed[k]] = back;
                    }
                }

                drains[hole] = back;
                Receivers[hole] = FlowRouting.NoReceiver;
                Outlets[hole] = true;
                Sinks[hole] = true;
                AnchorX[hole] = (float)stream.X;
                AnchorZ[hole] = (float)stream.Z;
                if (atSpring)
                {
                    AnchorX[back] = (float)stream.SpringX;
                    AnchorZ[back] = (float)stream.SpringZ;
                }

                Swallowed.Add((stream, hole, back));
            }

            return drains;
        }

        /// <summary>Largest drainage, in km², among the cells that drain into a cell, but for the one its own valley comes from.</summary>
        private double LargestSideStream(int cell, int from, double[] area)
        {
            double largest = 0;
            for (int z = Math.Max(0, cell / Width - 1); z <= Math.Min(Height - 1, cell / Width + 1); z++)
            {
                for (int x = Math.Max(0, cell % Width - 1); x <= Math.Min(Width - 1, cell % Width + 1); x++)
                {
                    int side = z * Width + x;
                    if (side != from && Receivers[side] == cell)
                    {
                        largest = Math.Max(largest, area[side]);
                    }
                }
            }

            return largest;
        }

        /// <summary>The cell nearest a swallow hole among those a stream of its size, up to a largest basin in km², runs through, or -1.</summary>
        private int NearestCell(SunkenStream stream, double[] area, double mostKm2)
        {
            int middle = CellAt(stream.X, stream.Z);
            if (middle < 0)
            {
                return -1;
            }

            int best = -1;
            double nearest = SwallowReach * CellSize;
            int reach = (int)Math.Ceiling(SwallowReach);
            for (int z = Math.Max(1, middle / Width - reach); z <= Math.Min(Height - 2, middle / Width + reach); z++)
            {
                for (int x = Math.Max(1, middle % Width - reach); x <= Math.Min(Width - 2, middle % Width + reach); x++)
                {
                    int cell = z * Width + x;
                    double distance = DistanceTo(cell, stream.X, stream.Z);
                    if (distance < nearest && !Outlets[cell] && Receivers[cell] != FlowRouting.NoReceiver
                        && area[cell] >= 0.4 * stream.AreaKm2 && area[cell] <= mostKm2)
                    {
                        nearest = distance;
                        best = cell;
                    }
                }
            }

            return best;
        }

        private double DistanceTo(int cell, double x, double z)
        {
            double dx = AnchorX[cell] - x;
            double dz = AnchorZ[cell] - z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// Fits the cells where streams start (see <see cref="ChannelHeads"/>) to the streams that vanish: a dry valley's
        /// bed leaks, so what little drains into it starts no stream, and where a stream vanishes one starts again at its
        /// spring, however small. On rock that leaks (<see cref="ISinkingGround.Leaks"/>) streams start only from basins
        /// of <see cref="LeakyHeadKm2"/>, the size from which the land has valleys for them.
        /// </summary>
        public void MatchHeads(bool[] heads, double minKm2, ISinkingGround ground)
        {
            for (int cell = 0; cell < heads.Length; cell++)
            {
                if (heads[cell] && DrainageKm2[cell] < LeakyHeadKm2)
                {
                    (int x, int z) = SamplePoint(cell % Width, cell / Width);
                    heads[cell] = !ground.Leaks(x, z);
                }
            }

            if (Swallowed.Count == 0)
            {
                return;
            }

            var river = new bool[heads.Length];
            void Follow(int cell)
            {
                while (cell != FlowRouting.NoReceiver && !river[cell])
                {
                    river[cell] = true;
                    cell = Receivers[cell];
                }
            }

            for (int cell = 0; cell < heads.Length; cell++)
            {
                heads[cell] &= !DryBeds[cell];
                if (heads[cell] || WetDrainageKm2[cell] >= minKm2)
                {
                    Follow(cell);
                }
            }

            // A spring's stream may vanish again farther down, so go round until nothing changes.
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach ((_, int hole, int spring) in Swallowed)
                {
                    if (river[hole] && !heads[spring])
                    {
                        heads[spring] = true;
                        Follow(spring);
                        changed = true;
                    }
                }
            }
        }

        /// <summary>Least basin, in km², from which a stream starts on rock that leaks (see <see cref="MatchHeads"/>).</summary>
        public const double LeakyHeadKm2 = 1.2 * Landscape.ValleyNetwork.MinAreaKm2;

        /// <summary>Whether a river that ends at a block position has fallen into a swallow hole.</summary>
        public bool EndsUnderground(double x, double z)
        {
            foreach ((SunkenStream stream, _, _) in Swallowed)
            {
                if (Math.Abs(stream.X - x) < CellSize && Math.Abs(stream.Z - z) < CellSize)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Wavelength, in blocks, of the pattern water follows across flat ground. Not in the source; about the size of
        /// vanilla's smaller hills, so streams wander over a plain instead of crossing it in straight lines.
        /// </summary>
        public const double FlatPatternBlocks = 384;

        /// <summary>Smooth noise per cell from world position, so every tile sees the same pattern.</summary>
        private float[] FlatPreference(int seed)
        {
            var preference = new float[Width * Height];
            for (int cellZ = 0; cellZ < Height; cellZ++)
            {
                for (int cellX = 0; cellX < Width; cellX++)
                {
                    (int x, int z) = SamplePoint(cellX, cellZ);
                    preference[cellZ * Width + cellX] = ValueNoise.Sample(seed, x, z, FlatPatternBlocks);
                }
            }

            return preference;
        }

        private int[] waterBodies;
        private readonly object largeWaterLock = new object();
        private readonly Dictionary<double, bool[]> largeWater = new Dictionary<double, bool[]>();

        /// <summary>Water cells in connected bodies of at least the given area, or touching the grid edge; worked out once per area and kept.</summary>
        public bool[] LargeWaterCells(double minKm2)
        {
            lock (largeWaterLock)
            {
                if (!largeWater.TryGetValue(minKm2, out bool[] cells))
                {
                    cells = LargeWater(minKm2);
                    largeWater[minKm2] = cells;
                }

                return cells;
            }
        }

        /// <summary>Water cells in connected bodies of at least the given area, or touching the grid edge.</summary>
        private bool[] LargeWater(double minKm2)
        {
            int count = Width * Height;
            var result = new bool[count];
            var seen = new bool[count];
            var body = new List<int>();
            var stack = new Stack<int>();
            for (int start = 0; start < count; start++)
            {
                if (!Sea[start] || seen[start])
                {
                    continue;
                }

                body.Clear();
                bool touchesEdge = false;
                seen[start] = true;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int cell = stack.Pop();
                    body.Add(cell);
                    int x = cell % Width;
                    int z = cell / Width;
                    touchesEdge |= x == 0 || z == 0 || x == Width - 1 || z == Height - 1;
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            int nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= Width || nz >= Height)
                            {
                                continue;
                            }

                            int neighbour = nz * Width + nx;
                            if (Sea[neighbour] && !seen[neighbour])
                            {
                                seen[neighbour] = true;
                                stack.Push(neighbour);
                            }
                        }
                    }
                }

                if (touchesEdge || body.Count * CellAreaKm2 >= minKm2)
                {
                    foreach (int cell in body)
                    {
                        result[cell] = true;
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// A label per water cell naming the connected body of water it belongs to (8-connected, as for
        /// <see cref="LargeWaterCells"/>), or -1 for land. Computed once and cached.
        /// </summary>
        public int[] WaterBodies()
        {
            lock (largeWaterLock)
            {
                if (waterBodies != null)
                {
                    return waterBodies;
                }

                int count = Width * Height;
                var labels = new int[count];
                Array.Fill(labels, -1);
                var stack = new Stack<int>();
                int next = 0;
                for (int start = 0; start < count; start++)
                {
                    if (!Sea[start] || labels[start] >= 0)
                    {
                        continue;
                    }

                    labels[start] = next;
                    stack.Push(start);
                    while (stack.Count > 0)
                    {
                        int cell = stack.Pop();
                        int x = cell % Width;
                        int z = cell / Width;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx;
                                int nz = z + dz;
                                if (nx < 0 || nz < 0 || nx >= Width || nz >= Height)
                                {
                                    continue;
                                }

                                int neighbour = nz * Width + nx;
                                if (Sea[neighbour] && labels[neighbour] < 0)
                                {
                                    labels[neighbour] = next;
                                    stack.Push(neighbour);
                                }
                            }
                        }
                    }

                    next++;
                }

                waterBodies = labels;
                return labels;
            }
        }

        /// <summary>The water body at a block position (see <see cref="WaterBodies"/>): the cell's own, else the nearest water cell around it; -1 if none.</summary>
        public int WaterBodyAt(double blockX, double blockZ)
        {
            int[] labels = WaterBodies();
            int cell = CellAt(blockX, blockZ);
            if (cell < 0)
            {
                return -1;
            }

            if (labels[cell] >= 0)
            {
                return labels[cell];
            }

            int x = cell % Width;
            int z = cell / Width;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    int nz = z + dz;
                    if (nx >= 0 && nz >= 0 && nx < Width && nz < Height && labels[nz * Width + nx] >= 0)
                    {
                        return labels[nz * Width + nx];
                    }
                }
            }

            return -1;
        }

        /// <summary>
        /// Share of rain that becomes river flow, relative to a world-average climate. Not in the source; vanilla
        /// rainfall 0 to 255 is mapped linearly to 0 to 2 so a mid-rainfall climate counts its area once.
        /// </summary>
        public static double RainWeight(double rain)
        {
            return rain / 127.5;
        }
    }
}
