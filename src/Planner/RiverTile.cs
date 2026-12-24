using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// The planned rivers of one tile: points along each river with its size and water level, and for every chunk
    /// inside the tile the river segments close enough to change it.
    /// </summary>
    public sealed class RiverTile
    {
        public int TileX { get; }
        public int TileZ { get; }
        public int OriginX { get; }
        public int OriginZ { get; }
        public int Size { get; }

        /// <summary>The routing grid the tile was planned on, including the margin around it.</summary>
        public PlanningGrid Grid { get; }

        public double[] X { get; }
        public double[] Z { get; }
        public float[] HalfWidth { get; }
        public int[] Depth { get; }
        public int[] WaterY { get; }

        /// <summary>Predicted vanilla ground height at each point.</summary>
        public int[] GroundY { get; }

        /// <summary>Top water block of the lake above sea level each point lies in, or <see cref="WaterProfile.NoLake"/>.</summary>
        public int[] LakeY { get; }

        /// <summary>The world's sea level; vanilla lakes have their surface one block below it.</summary>
        public int SeaLevel { get; }

        /// <summary>Rain-weighted drainage area at each point, in km².</summary>
        public float[] AreaKm2 { get; }

        /// <summary>Water surface slope at each point (drop per block, averaged over about 128 blocks).</summary>
        public float[] Slope { get; }

        /// <summary>Mean flow speed at each point, in m/s.</summary>
        public float[] Velocity { get; }

        /// <summary>How far each point was moved sideways onto lower ground, in blocks (positive = left of the flow).</summary>
        public float[] Shift { get; }

        /// <summary>Whether each point runs through a gorge, between rock walls kept steep.</summary>
        public bool[] Gorge { get; }

        /// <summary>Half the width of the gravel bed of a braided reach at each point, in blocks; 0 elsewhere.</summary>
        public float[] Belt { get; }

        /// <summary>Block x of the middle of that bed beside each point.</summary>
        public double[] BeltX { get; }

        /// <summary>Block z of the middle of that bed beside each point.</summary>
        public double[] BeltZ { get; }

        /// <summary>First point of each river chain; a chain's points run to the next chain's first point.</summary>
        public int[] ChainStart { get; }

        /// <summary>Whether each chain is a delta distributary leaving a larger river near its mouth.</summary>
        public bool[] ChainIsDistributary { get; }

        /// <summary>What each chain is: a river, a side channel of a braided reach, or an oxbow lake.</summary>
        public ChainForm[] ChainForms { get; }

        /// <summary>The gorges, braided reaches and oxbow lakes in the tile (see <see cref="RiverForms"/>).</summary>
        public RiverForm[] Forms { get; }

        /// <summary>For each point, whether it lies in an oxbow lake; null in a tile without any.</summary>
        private readonly bool[] still;

        /// <summary>The river mouths whose coast point lies inside this tile, with what the delta planner made of each.</summary>
        public DeltaPlanner.MouthReport[] Mouths { get; }

        public double BuildSeconds { get; set; }

        /// <summary>What stitching to the neighbouring tiles' plans did, or null for a tile that keeps its own plan.</summary>
        public string StitchSummary { get; set; }

        /// <summary>
        /// When set, a river crossing a lake smaller than <see cref="KeptLakeKm2"/> counts as flowing there (its channel is
        /// cut through the lake bed and the pond around it is filled like any pond beside a river); only large lakes and the
        /// sea are still water on the river's course.
        /// </summary>
        public bool SmallLakesFlow { get; set; }

        /// <summary>
        /// When above 0, a river's course counts as lake from where it first reaches water: every point under water,
        /// and every stretch of land shorter than this many points between two stretches under water, so a course
        /// that weaves along a shore or across a spit is not cut there (see <see cref="RiverColumn.JoinsWater"/>).
        /// Delta branches are left out.
        /// </summary>
        public int ShoreRunPoints
        {
            get => shoreRunPoints;
            set
            {
                shoreRunPoints = value;
                lakeCourse = value > 0 ? LakeCourse(value) : null;
                pointsFromShore = lakeCourse != null ? PointsFromShore(lakeCourse) : null;
            }
        }

        private int shoreRunPoints;
        private bool[] lakeCourse;

        /// <summary>
        /// For points on the lake course, how many points along the chain lie between it and the land where the course
        /// enters or leaves the water (0 for the first or last point in the water); points off the lake course hold 0.
        /// </summary>
        private int[] pointsFromShore;

        /// <summary>
        /// Planned points at each end of a course's stretch through a lake that are still cut where the real ground there
        /// is land. The plan's ground comes from a prediction that can be a block or two off on flat land, which moves a
        /// shore by tens of blocks; without this the river can stop short of the lake it is planned to reach.
        /// </summary>
        public const int ShoreReachPoints = 12;

        /// <summary>
        /// True when a point on the lake course lies within <see cref="ShoreReachPoints"/> of where the course enters or
        /// leaves the water, so real land there is still cut to join the river to the water.
        /// </summary>
        public bool NearShore(int point)
        {
            return pointsFromShore != null && lakeCourse[point]
                && ((ReachShore && pointsFromShore[point] < ShoreReachPoints) || (CutLandOnLakeCourse && !InWater(point) && ShortLandRun(point)) || (CutWholeMouth && InMouthRun(point)));
        }

        /// <summary>
        /// When set, every point of a river's last stretch through the sea (the one its chain ends in, entered from land)
        /// is cut where the real ground there is still land (see <see cref="NearShore"/>), not only the first
        /// <see cref="ShoreReachPoints"/>: the waves' beaches and barriers, which the plan does not see, can reach a few
        /// hundred blocks out from the plan's shore, and the river runs on across them to the water.
        /// </summary>
        public bool CutWholeMouth { get; set; }

        private bool[] mouthRuns;

        private bool InMouthRun(int point)
        {
            bool[] runs = mouthRuns ??= MouthRuns();
            return runs[point];
        }

        /// <summary>For each point, whether it lies in its chain's last stretch on the lake course in the sea, entered from land.</summary>
        private bool[] MouthRuns()
        {
            var runs = new bool[X.Length];
            for (int chain = 0; chain < ChainStart.Length; chain++)
            {
                int start = ChainStart[chain];
                int end = ChainEnd(chain);
                int p = end - 1;
                if (p < start || !lakeCourse[p])
                {
                    continue;
                }

                while (p >= start && lakeCourse[p] && !InRaisedLake(p))
                {
                    p--;
                }

                if (p < start || lakeCourse[p])
                {
                    // The whole chain lies in water, or the run reaches a lake above sea level: left alone.
                    continue;
                }

                for (int q = p + 1; q < end; q++)
                {
                    runs[q] = true;
                }
            }

            return runs;
        }

        /// <summary>
        /// When above 0, only stretches of land on a lake course at most this many points long are cut (see
        /// <see cref="CutLandOnLakeCourse"/>): a short crossing between two reaches of water, not a course that runs
        /// along the shore for a long way before it reaches the water.
        /// </summary>
        public int MaxCutLandPoints { get; set; }

        private int[] landRuns;

        /// <summary>True when a lake-course point on land lies in a stretch of land no longer than <see cref="MaxCutLandPoints"/>.</summary>
        private bool ShortLandRun(int point)
        {
            if (MaxCutLandPoints <= 0)
            {
                return true;
            }

            int[] runs = landRuns ??= LandRuns();
            return runs[point] <= MaxCutLandPoints;
        }

        /// <summary>For each lake-course point on land, the length in points of the stretch of such points it lies in.</summary>
        private int[] LandRuns()
        {
            var runs = new int[X.Length];
            for (int chain = 0; chain < ChainStart.Length; chain++)
            {
                int end = ChainEnd(chain);
                int p = ChainStart[chain];
                while (p < end)
                {
                    if (!lakeCourse[p] || InWater(p))
                    {
                        p++;
                        continue;
                    }

                    int start = p;
                    while (p < end && lakeCourse[p] && !InWater(p))
                    {
                        p++;
                    }

                    for (int q = start; q < p; q++)
                    {
                        runs[q] = p - start;
                    }
                }
            }

            return runs;
        }

        /// <summary>
        /// When set, every point of a course's stretch through water whose planned ground is land (a stretch of shore or
        /// a spit between two reaches of the same water, see <see cref="ShoreRunPoints"/>) is cut like the points near
        /// the shore (see <see cref="NearShore"/>), at the water's level, so the river runs on across it instead of
        /// stopping at the water's edge and starting again beyond the land.
        /// </summary>
        public bool CutLandOnLakeCourse { get; set; }

        /// <summary>When set, real land on the first and last <see cref="ShoreReachPoints"/> points of a course's stretch through water is cut (see <see cref="NearShore"/>).</summary>
        public bool ReachShore { get; set; }

        /// <summary>Distance in points, along each chain, from every lake-course point to the nearest end of its run that meets land.</summary>
        private int[] PointsFromShore(bool[] course)
        {
            var result = new int[X.Length];
            for (int chain = 0; chain < ChainStart.Length; chain++)
            {
                int start = ChainStart[chain];
                int end = ChainEnd(chain);
                int p = start;
                while (p < end)
                {
                    if (!course[p])
                    {
                        p++;
                        continue;
                    }

                    int runStart = p;
                    while (p < end && course[p])
                    {
                        p++;
                    }

                    // A run that starts at the chain's first point has no land upstream; one that ends at the chain's
                    // last point has no land downstream (a mouth in the sea or a junction in the lake).
                    bool entersFromLand = runStart > start;
                    bool leavesToLand = p < end;
                    for (int q = runStart; q < p; q++)
                    {
                        int fromEntry = entersFromLand ? q - runStart : int.MaxValue;
                        int fromExit = leavesToLand ? p - 1 - q : int.MaxValue;
                        result[q] = Math.Min(fromEntry, fromExit);
                    }
                }
            }

            return result;
        }

        /// <summary>True when a point lies on a course that has reached water and is left uncut (see <see cref="ShoreRunPoints"/>).</summary>
        public bool OnLakeCourse(int point)
        {
            return lakeCourse != null && lakeCourse[point];
        }

        /// <summary>
        /// True when two points under water lie in the same body of water on the planning grid, so land between them is
        /// a spit or a stretch of shore; land between two different bodies is the outlet river joining them and is cut.
        /// </summary>
        private bool SameWater(int a, int b)
        {
            if (InRaisedLake(a) || InRaisedLake(b))
            {
                // Lakes above sea level are told apart by their surfaces: a lake holds one level.
                return InRaisedLake(a) && InRaisedLake(b) && Math.Abs(LakeY[a] - LakeY[b]) <= 1;
            }

            int first = Grid.WaterBodyAt(X[a], Z[a]);
            return first >= 0 && first == Grid.WaterBodyAt(X[b], Z[b]);
        }

        /// <summary>
        /// When above 0, a stretch of a course under water counts as reaching a lake or the sea only if at least this many
        /// planned points in a row are under water; shorter stretches are ponds and marsh pools the river runs through
        /// as a flowing river. Set before <see cref="ShoreRunPoints"/>.
        /// </summary>
        public int MinLakeRunPoints { get; set; }

        /// <summary>
        /// Points under water, plus short stretches between two such points of the same water on one chain; when
        /// <see cref="MinLakeRunPoints"/> is set, only those stretches that hold a run of that many points under water.
        /// </summary>
        private bool[] LakeCourse(int maxLandRun)
        {
            var course = new bool[X.Length];
            for (int chain = 0; chain < ChainStart.Length; chain++)
            {
                int start = ChainStart[chain];
                int end = ChainEnd(chain);
                int lastWater = -1;
                for (int p = start; p < end; p++)
                {
                    if (!InWater(p))
                    {
                        continue;
                    }

                    course[p] = true;
                    if (!ChainIsDistributary[chain] && lastWater >= 0 && p - lastWater - 1 <= maxLandRun && SameWater(lastWater, p))
                    {
                        for (int q = lastWater + 1; q < p; q++)
                        {
                            course[q] = true;
                        }
                    }

                    lastWater = p;
                }

                if (MinLakeRunPoints > 0)
                {
                    // Keep only stretches that hold a long run under water: the rest are marsh pools the river runs
                    // through. Bridging is decided on every wet point first, so land between two different bodies of
                    // water (a lake's outlet) stays cut whatever the length of the pools on it.
                    bool[] lake = LakeRuns(start, end);
                    int at = start;
                    while (at < end)
                    {
                        if (!course[at])
                        {
                            at++;
                            continue;
                        }

                        int runStart = at;
                        bool hasLake = false;
                        while (at < end && course[at])
                        {
                            hasLake |= lake[at - start];
                            at++;
                        }

                        if (!hasLake)
                        {
                            for (int q = runStart; q < at; q++)
                            {
                                course[q] = false;
                            }
                        }
                    }
                }
            }

            return course;
        }

        /// <summary>For the points of one chain, whether each lies in a run under water long enough to count as a lake.</summary>
        private bool[] LakeRuns(int start, int end)
        {
            var lake = new bool[end - start];
            int p = start;
            while (p < end)
            {
                if (!InWater(p))
                {
                    p++;
                    continue;
                }

                int runStart = p;
                while (p < end && InWater(p))
                {
                    p++;
                }

                // A run touching the chain's end continues into water beyond it (a mouth or a lake junction), so it counts.
                bool isLake = p - runStart >= MinLakeRunPoints || p == end;
                for (int q = runStart; q < p; q++)
                {
                    lake[q - start] = isLake;
                }
            }

            return lake;
        }

        private readonly Dictionary<int, int[]> segmentsByChunk;

        /// <summary>Downstream direction at each point, averaged over the points either side so it turns smoothly.</summary>
        private readonly double[] flowX;
        private readonly double[] flowZ;

        /// <summary>Segments whose riverside reaches each chunk; made when plants are first grown in the tile.</summary>
        private readonly Retried<Dictionary<int, int[]>> riversideByChunk;

        /// <summary>Points either side used to average a river's direction (16 blocks each way at the default spacing).</summary>
        private const int DirectionReach = 2;
        private readonly int chunksPerSide;

        public RiverTile(int tileX, int tileZ, int size, PlanningGrid grid, RiverTileBuilder points)
        {
            TileX = tileX;
            TileZ = tileZ;
            Size = size;
            OriginX = tileX * size;
            OriginZ = tileZ * size;
            Grid = grid;
            int count = points.Points.Count;
            X = new double[count];
            Z = new double[count];
            HalfWidth = new float[count];
            Depth = new int[count];
            WaterY = new int[count];
            GroundY = new int[count];
            LakeY = new int[count];
            AreaKm2 = new float[count];
            Slope = new float[count];
            Velocity = new float[count];
            Shift = new float[count];
            Gorge = new bool[count];
            Belt = new float[count];
            BeltX = new double[count];
            BeltZ = new double[count];
            for (int p = 0; p < count; p++)
            {
                RiverPoint point = points.Points[p];
                X[p] = point.X;
                Z[p] = point.Z;
                HalfWidth[p] = point.HalfWidth;
                Depth[p] = point.Depth;
                WaterY[p] = point.WaterY;
                GroundY[p] = point.GroundY;
                LakeY[p] = point.LakeY;
                AreaKm2[p] = point.AreaKm2;
                Slope[p] = point.Slope;
                Velocity[p] = point.Velocity;
                Shift[p] = point.Shift;
                Gorge[p] = point.Gorge;
                Belt[p] = point.Belt;
                BeltX[p] = point.BeltX;
                BeltZ[p] = point.BeltZ;
            }

            SeaLevel = points.SeaLevel;
            ChainStart = points.ChainStart.ToArray();
            ChainIsDistributary = points.ChainIsDistributary.ToArray();
            Forms = points.Forms.ToArray();
            ChainForms = new ChainForm[ChainStart.Length];
            for (int chain = 0; chain < points.ChainForms.Count; chain++)
            {
                ChainForms[chain] = points.ChainForms[chain];
                if (ChainForms[chain] == ChainForm.Oxbow)
                {
                    still ??= new bool[count];
                    Array.Fill(still, true, ChainStart[chain], ChainEnd(chain) - ChainStart[chain]);
                }
            }

            Mouths = points.Mouths.FindAll(m => m.X >= OriginX && m.Z >= OriginZ && m.X < OriginX + size && m.Z < OriginZ + size).ToArray();
            chunksPerSide = size / 32;
            segmentsByChunk = IndexSegments(Math.Max(ChannelShape.BankReach, ChannelShape.PondFillMaxReach) + 1);
            riversideByChunk = new Retried<Dictionary<int, int[]>>(() => IndexSegments(Landscape.Riverside.MaxReach));
            (flowX, flowZ) = Directions();
        }

        public int PointCount => X.Length;

        /// <summary>All of a planned point's fields as one value.</summary>
        public RiverPoint Point(int p)
        {
            return new RiverPoint
            {
                X = X[p],
                Z = Z[p],
                HalfWidth = HalfWidth[p],
                Depth = Depth[p],
                WaterY = WaterY[p],
                GroundY = GroundY[p],
                LakeY = LakeY[p],
                AreaKm2 = AreaKm2[p],
                Slope = Slope[p],
                Velocity = Velocity[p],
                Shift = Shift[p],
                Gorge = Gorge[p],
                Belt = Belt[p],
                BeltX = BeltX[p],
                BeltZ = BeltZ[p],
            };
        }

        public int ChainCount => ChainStart.Length;

        /// <summary>Index one past the last point of a chain.</summary>
        public int ChainEnd(int chain)
        {
            return chain + 1 < ChainStart.Length ? ChainStart[chain + 1] : X.Length;
        }

        public int ChunkCountWithRivers => segmentsByChunk.Count;

        public bool Contains(int blockX, int blockZ)
        {
            return blockX >= OriginX && blockZ >= OriginZ && blockX < OriginX + Size && blockZ < OriginZ + Size;
        }

        /// <summary>True when some river reaches into this chunk (chunk coordinates are world chunk numbers).</summary>
        public bool HasRiversInChunk(int chunkX, int chunkZ)
        {
            return segmentsByChunk.ContainsKey(ChunkKey(chunkX, chunkZ));
        }

        /// <summary>
        /// The river reaching a block column: of all segments listed for its chunk, the one whose channel edge is
        /// nearest. Columns outside this tile find nothing.
        /// </summary>
        public RiverColumn Query(int blockX, int blockZ, double reach = ChannelShape.BankReach)
        {
            return Query(segmentsByChunk, blockX, blockZ, reach);
        }

        /// <summary>
        /// The river nearest a block column out to the widest riverside (<see cref="Landscape.Riverside.MaxReach"/>), well
        /// beyond the banks <see cref="Query(int, int, double)"/> looks for.
        /// </summary>
        public RiverColumn QueryRiverside(int blockX, int blockZ)
        {
            return Query(riversideByChunk.Value, blockX, blockZ, Landscape.Riverside.MaxReach);
        }

        /// <summary>True when some river's side reaches into this chunk (see <see cref="QueryRiverside"/>).</summary>
        public bool HasRiversideInChunk(int chunkX, int chunkZ)
        {
            return riversideByChunk.Value.ContainsKey(ChunkKey(chunkX, chunkZ));
        }

        private RiverColumn Query(Dictionary<int, int[]> byChunk, int blockX, int blockZ, double reach)
        {
            var result = new RiverColumn();
            if (!Contains(blockX, blockZ) || !byChunk.TryGetValue(ChunkKey(TerrainFloorDiv(blockX), TerrainFloorDiv(blockZ)), out int[] segments))
            {
                return result;
            }

            double px = blockX + 0.5;
            double pz = blockZ + 0.5;
            double bestEdge = double.MaxValue;
            foreach (int start in segments)
            {
                int end = start + 1;
                double distance = Polyline.DistanceToSegment(X[start], Z[start], X[end], Z[end], px, pz, out double t);
                double halfWidth = HalfWidth[start] + (HalfWidth[end] - HalfWidth[start]) * t;
                double edge = distance - halfWidth;
                if (Belt[start] > 0 && Belt[end] > 0)
                {
                    double fromMiddle = Polyline.DistanceToSegment(BeltX[start], BeltZ[start], BeltX[end], BeltZ[end], px, pz, out double along);
                    double beltEdge = fromMiddle - (Belt[start] + (Belt[end] - Belt[start]) * along);
                    if (beltEdge <= ChannelShape.BankReach && (!result.NearBelt || beltEdge < result.BeltEdge))
                    {
                        result.NearBelt = true;
                        result.BeltEdge = beltEdge;
                        result.BeltWaterY = WaterY[along < 0.5 ? start : end];
                    }
                }

                if (edge < bestEdge)
                {
                    bestEdge = edge;
                    int nearer = t < 0.5 ? start : end;
                    result.Found = true;
                    result.Distance = distance;
                    result.HalfWidth = halfWidth;
                    result.WaterY = WaterY[nearer];
                    result.Depth = (int)Math.Round(Depth[start] + (Depth[end] - Depth[start]) * t);
                    result.Point = nearer;
                    result.UnderLake = InRaisedLake(nearer) && LakeY[nearer] - WaterY[nearer] > 1;
                    result.InLake = lakeCourse != null
                        ? lakeCourse[start] && lakeCourse[end]
                        : InWater(start) && InWater(end) && (!SmallLakesFlow || InLargeWater((int)X[start], (int)Z[start]) || InLargeWater((int)X[end], (int)Z[end]));
                    result.JoinsWater = lakeCourse != null;
                    result.Gorge = Gorge[start] && Gorge[end];
                    result.Oxbow = still != null && still[start];
                    result.NearShore = result.InLake && lakeCourse != null && (NearShore(start) || NearShore(end));
                    double dx = flowX[start] + (flowX[end] - flowX[start]) * t;
                    double dz = flowZ[start] + (flowZ[end] - flowZ[start]) * t;
                    double length = Math.Sqrt(dx * dx + dz * dz);
                    result.FlowX = length > 0 ? dx / length : 0;
                    result.FlowZ = length > 0 ? dz / length : 0;
                }
            }

            if (result.Found && result.DistanceFromEdge > reach && !result.NearBelt)
            {
                result.Found = false;
            }

            return result;
        }

        /// <summary>
        /// True when a block column lies in a lake of at least <see cref="KeptLakeKm2"/> or the sea on the planning grid
        /// (water that pond filling leaves alone).
        /// </summary>
        public bool InLargeWater(int blockX, int blockZ)
        {
            int cell = Grid.CellAt(blockX + 0.5, blockZ + 0.5);
            return cell >= 0 && Grid.LargeWaterCells(KeptLakeKm2)[cell];
        }

        /// <summary>Smallest lake, in km², that pond filling keeps (the same size that counts as a lake for river routing).</summary>
        public const double KeptLakeKm2 = RiverTilePlanner.MinOutletLakeKm2;

        /// <summary>True when the plan's ground at a point lies under the level of lakes and the sea, or in a lake above sea level.</summary>
        public bool InWater(int point)
        {
            return GroundY[point] < SeaLevel - 1 || InRaisedLake(point);
        }

        /// <summary>True when a point lies in a lake above sea level (see <see cref="LakeY"/>).</summary>
        public bool InRaisedLake(int point)
        {
            return LakeY[point] != WaterProfile.NoLake && LakeY[point] > GroundY[point];
        }

        /// <summary>The planned point nearest to a block position, searching every point (for commands, not worldgen).</summary>
        public int NearestPoint(double blockX, double blockZ, double minWidth, out double distance)
        {
            int best = -1;
            distance = double.MaxValue;
            for (int i = 0; i < X.Length; i++)
            {
                if (HalfWidth[i] * 2 < minWidth || !Contains((int)X[i], (int)Z[i]))
                {
                    continue;
                }

                double dx = X[i] - blockX;
                double dz = Z[i] - blockZ;
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d < distance)
                {
                    distance = d;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>The delta apex in this tile nearest to a block position, or -1 when the tile has no delta.</summary>
        public int NearestDeltaApex(double blockX, double blockZ, out double distance)
        {
            int best = -1;
            distance = double.MaxValue;
            for (int chain = 0; chain < ChainStart.Length; chain++)
            {
                int apex = ChainStart[chain];
                if (!ChainIsDistributary[chain] || !Contains((int)X[apex], (int)Z[apex]))
                {
                    continue;
                }

                double dx = X[apex] - blockX;
                double dz = Z[apex] - blockZ;
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d < distance)
                {
                    distance = d;
                    best = apex;
                }
            }

            return best;
        }

        private int ChunkKey(int chunkX, int chunkZ)
        {
            int localX = chunkX - OriginX / 32;
            int localZ = chunkZ - OriginZ / 32;
            if (localX < 0 || localZ < 0 || localX >= chunksPerSide || localZ >= chunksPerSide)
            {
                return -1;
            }

            return localZ * chunksPerSide + localX;
        }

        private static int TerrainFloorDiv(int block)
        {
            return block >= 0 ? block / 32 : (block - 31) / 32;
        }

        private (double[] X, double[] Z) Directions()
        {
            var dirX = new double[X.Length];
            var dirZ = new double[X.Length];
            for (int chain = 0; chain < ChainStart.Length; chain++)
            {
                int first = ChainStart[chain];
                int last = ChainEnd(chain) - 1;
                for (int point = first; point <= last; point++)
                {
                    int before = Math.Max(first, point - DirectionReach);
                    int after = Math.Min(last, point + DirectionReach);
                    double dx = X[after] - X[before];
                    double dz = Z[after] - Z[before];
                    double length = Math.Sqrt(dx * dx + dz * dz);
                    dirX[point] = length > 0 ? dx / length : 0;
                    dirZ[point] = length > 0 ? dz / length : 0;
                }
            }

            return (dirX, dirZ);
        }

        private Dictionary<int, int[]> IndexSegments(double reach)
        {
            var lists = new Dictionary<int, List<int>>();
            for (int chain = 0; chain < ChainStart.Length; chain++)
            {
                int end = ChainEnd(chain);
                for (int start = ChainStart[chain]; start < end - 1; start++)
                {
                    double margin = Math.Max(HalfWidth[start], HalfWidth[start + 1]) + reach;
                    double minX = Math.Min(X[start], X[start + 1]) - margin;
                    double maxX = Math.Max(X[start], X[start + 1]) + margin;
                    double minZ = Math.Min(Z[start], Z[start + 1]) - margin;
                    double maxZ = Math.Max(Z[start], Z[start + 1]) + margin;
                    if (Belt[start] > 0 && Belt[start + 1] > 0)
                    {
                        double bed = Math.Max(Belt[start], Belt[start + 1]) + ChannelShape.BankReach + 1;
                        minX = Math.Min(minX, Math.Min(BeltX[start], BeltX[start + 1]) - bed);
                        maxX = Math.Max(maxX, Math.Max(BeltX[start], BeltX[start + 1]) + bed);
                        minZ = Math.Min(minZ, Math.Min(BeltZ[start], BeltZ[start + 1]) - bed);
                        maxZ = Math.Max(maxZ, Math.Max(BeltZ[start], BeltZ[start + 1]) + bed);
                    }

                    int minChunkX = TerrainFloorDiv((int)Math.Floor(minX));
                    int maxChunkX = TerrainFloorDiv((int)Math.Floor(maxX));
                    int minChunkZ = TerrainFloorDiv((int)Math.Floor(minZ));
                    int maxChunkZ = TerrainFloorDiv((int)Math.Floor(maxZ));
                    for (int chunkZ = minChunkZ; chunkZ <= maxChunkZ; chunkZ++)
                    {
                        for (int chunkX = minChunkX; chunkX <= maxChunkX; chunkX++)
                        {
                            int key = ChunkKey(chunkX, chunkZ);
                            if (key < 0)
                            {
                                continue;
                            }

                            if (!lists.TryGetValue(key, out List<int> list))
                            {
                                list = new List<int>();
                                lists[key] = list;
                            }

                            list.Add(start);
                        }
                    }
                }
            }

            var index = new Dictionary<int, int[]>(lists.Count);
            foreach (KeyValuePair<int, List<int>> entry in lists)
            {
                index[entry.Key] = entry.Value.ToArray();
            }

            return index;
        }
    }
}
