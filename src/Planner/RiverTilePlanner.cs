using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>Point lists collected while a tile is planned.</summary>
    public sealed class RiverTileBuilder
    {
        /// <summary>Planned points of every chain, one chain after another.</summary>
        public List<RiverPoint> Points { get; } = new List<RiverPoint>();

        public List<int> ChainStart { get; } = new List<int>();
        public List<bool> ChainIsDistributary { get; } = new List<bool>();

        /// <summary>Every river mouth the delta planner looked at, for the delta scan report.</summary>
        public List<DeltaPlanner.MouthReport> Mouths { get; } = new List<DeltaPlanner.MouthReport>();

        /// <summary>What each chain is; chains past the end of the list are rivers' own courses.</summary>
        public List<ChainForm> ChainForms { get; } = new List<ChainForm>();

        /// <summary>The landforms added to the rivers (see <see cref="RiverForms"/>).</summary>
        public List<RiverForm> Forms { get; } = new List<RiverForm>();

        public int SeaLevel { get; set; }
    }

    /// <summary>
    /// Plans the rivers of one tile from predicted vanilla terrain: routes flow on a grid covering the tile and a
    /// margin around it, turns the drainage network into smooth centre lines, sizes each river from its drainage
    /// area and sets water levels from the exact predicted ground along the line.
    /// </summary>
    public static class RiverTilePlanner
    {
        /// <summary>Corner-cutting passes applied to grid paths; three turn 64-block steps into gentle curves.</summary>
        private const int SmoothingPasses = 3;

        /// <summary>
        /// Smallest lake, in km², that rivers end in. Not in the source; smaller ponds are crossed instead, because
        /// vanilla scatters many small below-sea-level hollows that would otherwise each swallow a tiny basin.
        /// </summary>
        public const double MinOutletLakeKm2 = 1.0;

        /// <summary>
        /// Smallest body of water, in km², that rivers end in when lakes drain (see
        /// <see cref="WorldRiverSettings.LakesDrain"/>): the sea, or an inland sea. Smaller lakes fill up and spill, so a
        /// river entering one leaves it again at its lowest shore and carries on to the sea, as lakes in wet climates
        /// do. Not in the source; well above vanilla's largest lakes and well below its oceans.
        /// </summary>
        public const double MinOceanKm2 = 100.0;

        /// <summary>Smallest water body rivers end in, for a world's settings.</summary>
        public static double OutletKm2(WorldRiverSettings world)
        {
            return world.LakesDrain ? MinOceanKm2 : MinOutletLakeKm2;
        }

        /// <param name="neighbours">The plans of the tiles beside it that lead (see <see cref="TileStitcher"/>), which its large rivers then follow, or null.</param>
        public static RiverTile Build(IGround ground, WorldRiverSettings world, int seed, int tileX, int tileZ, int threads, CancellationToken cancel, RiverTile[] neighbours = null)
        {
            var watch = Stopwatch.StartNew();
            int tileSize = world.TileSize;
            int cell = world.CellSize;
            int originX = Math.Max(0, tileX * tileSize - world.Halo);
            int originZ = Math.Max(0, tileZ * tileSize - world.Halo);
            int endX = Math.Min(ground.MapSizeX, (tileX + 1) * tileSize + world.Halo);
            int endZ = Math.Min(ground.MapSizeZ, (tileZ + 1) * tileSize + world.Halo);
            int width = Math.Max(2, (endX - originX) / cell);
            int height = Math.Max(2, (endZ - originZ) / cell);

            ground.Prepare(originX, originZ, endX, endZ);
            var grid = new PlanningGrid(originX, originZ, cell, width, height);
            // Only ground that offers its rock is eroded: the mod's own land is already worn by its landscape simulation.
            grid.Sample(ground, threads, cancel, world.ErosionStrength > 0, world.FlowThroughLakes, world.RaisedLakes);
            if (world.RiversReachSaltLakes)
            {
                grid.OpenLakeFloors();
            }

            grid.Erode(world.ErosionStrength, world.MaxCutDepth, ground.SeaLevel, MinOutletLakeKm2, seed);
            cancel.ThrowIfCancellationRequested();
            List<Landscape.UpstreamInflow.Entry> inflow = null;
            if (world.SharedFlow && world.RegionalLand && world.WholeBasins && ground is IDrainedGround drained)
            {
                Landscape.SharedDrainage.Crossings crossings = drained.FindCrossings(originX, originZ, originX + width * cell, originZ + height * cell, threads, cancel, world.SharedCourses);
                inflow = crossings.Entries;
                grid.LeaveOnlyAt(crossings.Exits, drained.GroundY, ground.SeaLevel);
                if (world.SharedCourses && neighbours != null)
                {
                    grid.Follow(crossings.Courses, NeighbourRivers.Of(grid, neighbours, tileX, tileZ, tileSize));
                }
            }
            else if (world.WholeBasins && ground is IUpstreamGround upstream)
            {
                inflow = upstream.FindInflow(originX, originZ, originX + width * cell, originZ + height * cell, threads, cancel);
            }

            List<SunkenStream> sunken = ground is ISinkingGround sinking ? sinking.SunkenStreams(originX, originZ, endX, endZ) : null;
            grid.Route(true, OutletKm2(world), seed, inflow, sunken, world.WideSwallows);
            cancel.ThrowIfCancellationRequested();

            var points = new RiverTileBuilder();
            if (world.CarveRivers)
            {
                PlanRivers(ground, world, seed, grid, tileX * tileSize, tileZ * tileSize, tileSize, inflow, points, threads, cancel);
            }

            var tile = new RiverTile(tileX, tileZ, tileSize, grid, points);
            tile.BuildSeconds = watch.Elapsed.TotalSeconds;
            return tile;
        }

        private static void PlanRivers(IGround ground, WorldRiverSettings world, int seed, PlanningGrid grid, int tileOriginX, int tileOriginZ, int tileSize, List<Landscape.UpstreamInflow.Entry> inflow, RiverTileBuilder points, int threads, CancellationToken cancel)
        {
            bool[] heads = world.HillStreams ? ChannelHeads.Find(grid.Width, grid.Heights, grid.Receivers, grid.WetDrainageKm2, grid.Outlets, grid.CellSize, world.HollowHeads) : null;
            if (heads != null && ground is ISinkingGround sinking)
            {
                grid.MatchHeads(heads, world.MinDrainageKm2, sinking);
            }

            List<RiverChain> chains = RiverNetwork.ExtractChains(grid.Receivers, grid.Outlets, grid.WetDrainageKm2, world.MinDrainageKm2, heads);
            foreach (RiverChain chain in chains)
            {
                // A river ending in a closed basin ends on its floor or in its salt lake, or in a swallow hole: no
                // mouth is pushed on into open water and no delta is laid, as there is no sea to build them into.
                if (chain.EndsInWater && grid.Sinks[chain.Cells[chain.Cells.Count - 1]])
                {
                    chain.EndsInWater = false;
                }
            }
            bool[] needed = ChainsReachingTile(chains, grid, tileOriginX, tileOriginZ, tileSize);

            // Centre lines, parents first so a tributary can end exactly on its parent's line.
            var lines = new List<PathPoint>[chains.Count];
            for (int i = 0; i < chains.Count; i++)
            {
                if (!needed[i])
                {
                    continue;
                }

                RiverChain chain = chains[i];
                var gridPath = new List<PathPoint>(chain.Cells.Count);
                foreach (int cellIndex in chain.Cells)
                {
                    gridPath.Add(new PathPoint(grid.AnchorX[cellIndex] + 0.5, grid.AnchorZ[cellIndex] + 0.5, grid.WetDrainageKm2[cellIndex]));
                }

                // The joining cell belongs to the parent; size the end of a tributary by its own flow.
                if (chain.Parent >= 0 && gridPath.Count >= 2)
                {
                    PathPoint last = gridPath[gridPath.Count - 1];
                    gridPath[gridPath.Count - 1] = new PathPoint(last.X, last.Z, gridPath[gridPath.Count - 2].AreaKm2);
                }

                List<PathPoint> smooth = Polyline.Smooth(gridPath, SmoothingPasses);
                if (chain.Parent >= 0 && lines[chain.Parent] != null)
                {
                    List<PathPoint> parentLine = lines[chain.Parent];
                    PathPoint end = smooth[smooth.Count - 1];
                    (int segment, double t, _) = Polyline.Nearest(parentLine, end.X, end.Z);
                    PathPoint onParent = Polyline.Lerp(parentLine[segment], parentLine[segment + 1], t);
                    smooth[smooth.Count - 1] = new PathPoint(onParent.X, onParent.Z, end.AreaKm2);
                }

                List<PathPoint> resampled = smooth.Count >= 2 ? Polyline.Resample(smooth, world.SampleSpacing) : smooth;
                lines[i] = EaseBends(Meander(resampled, world, seed, chain.Parent >= 0, grid), world);
            }

            int seaLevel = ground.SeaLevel;
            if (world.LakesDrain)
            {
                for (int i = 0; i < chains.Count; i++)
                {
                    if (lines[i] != null && lines[i].Count >= 2 && chains[i].Parent < 0 && chains[i].EndsInWater)
                    {
                        ExtendMouth(lines[i], ground, grid, seaLevel, world.SampleSpacing, world.FollowLand, world.TidyCourses ? seed + i : (int?)null);
                    }
                }
            }

            // Deltas: distributaries are extra lines after the chains, each remembering the river and apex it leaves from.
            var allLines = new List<List<PathPoint>>(lines);
            var deltaParent = new List<int>();
            var deltaApex = new List<int>();
            if (world.Deltas)
            {
                for (int i = 0; i < chains.Count; i++)
                {
                    if (lines[i] == null || chains[i].Parent >= 0 || !chains[i].EndsInWater)
                    {
                        continue;
                    }

                    var mouth = new DeltaPlanner.MouthReport();
                    List<DeltaPlanner.Distributary> branches = DeltaPlanner.Plan(lines[i], grid, seaLevel, world.SampleSpacing, world.WidthScale, seed + i, world.DeltaMinAreaKm2, mouth, world.DeltasIntoFirstLake, world.SeawardDeltas);
                    points.Mouths.Add(mouth);
                    for (int b = 0; b < branches.Count; b++)
                    {
                        allLines.Add(EaseBends(Meander(branches[b].Line, world, seed + 977 * (b + 1), false, grid), world));
                        deltaParent.Add(i);
                        deltaApex.Add(branches[b].ApexIndex);
                    }
                }
            }

            int[][] lakeY = null;
            int[][] groundY = PredictGround(ground, grid, allLines.ToArray(), threads, cancel, world.RaisedLakes ? (lakeY = new int[allLines.Count][]) : null);
            double[][] shifts = null;
            if (world.FollowLand)
            {
                groundY = SettleOnLowGround(ground, world, grid, chains, lines, allLines, deltaParent, deltaApex, groundY, lakeY, threads, cancel, out shifts);
            }

            points.SeaLevel = seaLevel;
            var junctionWater = new int[chains.Count][];
            int[][] profileY = InflowLevels.Apply(ground, grid, inflow, chains, allLines, groundY);
            for (int i = 0; i < allLines.Count; i++)
            {
                List<PathPoint> line = allLines[i];
                if (line == null || line.Count < 2)
                {
                    continue;
                }

                int count = line.Count;
                var depths = new int[count];
                var bedDepths = new int[count];
                var halfWidths = new float[count];
                for (int p = 0; p < count; p++)
                {
                    double discharge = RiverHydraulics.Discharge(line[p].AreaKm2);
                    halfWidths[p] = (float)Math.Max(0.5, RiverHydraulics.Width(discharge) * world.WidthScale / 2);
                    depths[p] = RiverHydraulics.ChannelDepth(discharge, world.DeepWater, world.DepthScale);
                }

                for (int p = 0; p < count; p++)
                {
                    // Fuller rivers and pools in bends deepen the bed only; the water's level and speed follow the
                    // real-world depth of a straight reach.
                    double factor = world.BendPools ? RiverHydraulics.BendDepthFactor(BendRadius(line, p, 2 * halfWidths[p]) / (2 * halfWidths[p])) : 1;
                    double least = world.FullerRivers ? RiverHydraulics.FullDepth(2 * halfWidths[p]) : 0;
                    bedDepths[p] = RiverHydraulics.ChannelDepth(RiverHydraulics.Discharge(line[p].AreaKm2), world.DeepWater, factor, world.DepthScale, least);
                }

                int floor = seaLevel - 1;
                bool distributary = i >= chains.Count;
                RiverChain chain = distributary ? null : chains[i];
                if (chain != null && chain.Parent >= 0 && junctionWater[chain.Parent] != null)
                {
                    List<PathPoint> parentLine = lines[chain.Parent];
                    PathPoint end = line[count - 1];
                    (int segment, double t, _) = Polyline.Nearest(parentLine, end.X, end.Z);
                    floor = Math.Max(floor, junctionWater[chain.Parent][t < 0.5 ? segment : segment + 1]);
                }

                WaterProfile.Compute(profileY[i], depths, floor, distributary ? null : lakeY?[i], out int[] waterY, out _);
                if (distributary)
                {
                    // A distributary leaves the main river at its level and never stands above it.
                    int[] mainWater = junctionWater[deltaParent[i - chains.Count]];
                    int apexWater = mainWater != null ? mainWater[deltaApex[i - chains.Count]] : floor;
                    for (int p = 0; p < count; p++)
                    {
                        waterY[p] = Math.Max(floor, Math.Min(waterY[p], apexWater));
                    }
                }
                else
                {
                    junctionWater[i] = waterY;
                }

                var gorge = new bool[count];
                if (world.GorgePools && !distributary)
                {
                    SqueezeThroughGorges(ground, line, waterY, groundY[i], lakeY?[i], halfWidths, bedDepths, seaLevel, gorge);
                }

                float[] slopes = SurfaceSlopes(line, waterY);
                points.ChainStart.Add(points.Points.Count);
                points.ChainIsDistributary.Add(distributary);
                for (int p = 0; p < count; p++)
                {
                    points.Points.Add(new RiverPoint
                    {
                        X = line[p].X,
                        Z = line[p].Z,
                        HalfWidth = halfWidths[p],
                        Depth = bedDepths[p],
                        WaterY = waterY[p],
                        GroundY = groundY[i][p],
                        LakeY = lakeY?[i] != null ? lakeY[i][p] : WaterProfile.NoLake,
                        AreaKm2 = (float)line[p].AreaKm2,
                        Slope = slopes[p],
                        Velocity = (float)RiverHydraulics.Velocity(depths[p], slopes[p]),
                        Shift = shifts?[i] != null && p < shifts[i].Length ? (float)shifts[i][p] : 0f,
                        Gorge = gorge[p],
                    });
                }
            }
        }

        /// <summary>
        /// Moves channels that would cut into hillsides onto the lower ground beside them (see <see cref="ChannelSettler"/>),
        /// then puts every junction back together: a tributary's mouth goes to the nearest point of its moved parent and
        /// a distributary's head to its river's moved apex, easing the last few points with them. Returns the ground
        /// predicted along the moved lines.
        /// </summary>
        /// <param name="lakeY">With lakes above sea level known, each point's lake surface (see <see cref="PredictGround"/>), refilled for the moved lines; else null.</param>
        private static int[][] SettleOnLowGround(IGround ground, WorldRiverSettings world, PlanningGrid grid, List<RiverChain> chains, List<PathPoint>[] lines, List<List<PathPoint>> allLines, List<int> deltaParent, List<int> deltaApex, int[][] groundY, int[][] lakeY, int threads, CancellationToken cancel, out double[][] moves)
        {
            // A lake's surface is the ground a channel would run on there: its floor is no low ground to move onto.
            int[][] surface = groundY;
            if (lakeY != null)
            {
                surface = new int[groundY.Length][];
                for (int i = 0; i < groundY.Length; i++)
                {
                    if (groundY[i] != null)
                    {
                        surface[i] = new int[groundY[i].Length];
                        for (int p = 0; p < groundY[i].Length; p++)
                        {
                            surface[i][p] = Math.Max(groundY[i][p], lakeY[i][p]);
                        }
                    }
                }
            }

            int seaLevel = ground.SeaLevel;
            var estimate = new int[allLines.Count][];
            for (int i = 0; i < allLines.Count; i++)
            {
                if (allLines[i] == null || allLines[i].Count < 2)
                {
                    continue;
                }

                var depths = new int[allLines[i].Count];
                for (int p = 0; p < depths.Length; p++)
                {
                    depths[p] = RiverHydraulics.ChannelDepth(RiverHydraulics.Discharge(allLines[i][p].AreaKm2), world.DeepWater, world.DepthScale);
                }

                WaterProfile.Compute(surface[i], depths, seaLevel - 1, out estimate[i], out _);
            }

            List<PathPoint>[] all = allLines.ToArray();
            moves = ChannelSettler.Plan(all, surface, estimate, ground, grid, threads, cancel, lakeY != null);
            bool anyMoved = false;
            for (int i = 0; i < all.Length; i++)
            {
                if (moves[i] != null)
                {
                    all[i] = ChannelSettler.Apply(all[i], moves[i]);
                    anyMoved = true;
                }
            }

            if (!anyMoved)
            {
                return groundY;
            }

            // Junctions, parents first (chains are ordered parents first; distributaries come after all chains).
            for (int i = 0; i < all.Length; i++)
            {
                List<PathPoint> line = all[i];
                if (line == null || line.Count < 2)
                {
                    continue;
                }

                if (i < chains.Count && chains[i].Parent >= 0 && all[chains[i].Parent] != null)
                {
                    List<PathPoint> parent = all[chains[i].Parent];
                    PathPoint end = line[line.Count - 1];
                    (int segment, double t, _) = Polyline.Nearest(parent, end.X, end.Z);
                    PathPoint target = Polyline.Lerp(parent[segment], parent[segment + 1], t);
                    all[i] = EaseEnd(line, target, false);
                }
                else if (i >= chains.Count)
                {
                    List<PathPoint> main = all[deltaParent[i - chains.Count]];
                    PathPoint apex = main[Math.Min(deltaApex[i - chains.Count], main.Count - 1)];
                    all[i] = EaseEnd(line, apex, true);
                }
            }

            for (int i = 0; i < all.Length; i++)
            {
                allLines[i] = all[i];
                if (i < lines.Length)
                {
                    lines[i] = all[i];
                }
            }

            return PredictGround(ground, grid, all, threads, cancel, lakeY);
        }

        /// <summary>Moves one end of a line onto a target point, easing the move out over the points next to it.</summary>
        private static List<PathPoint> EaseEnd(List<PathPoint> line, PathPoint target, bool start)
        {
            int count = line.Count;
            int endIndex = start ? 0 : count - 1;
            double shiftX = target.X - line[endIndex].X;
            double shiftZ = target.Z - line[endIndex].Z;
            if (Math.Abs(shiftX) < 1e-6 && Math.Abs(shiftZ) < 1e-6)
            {
                return line;
            }

            var eased = new List<PathPoint>(line);
            int span = Math.Min(EaseJunctionPoints, count - 1);
            for (int k = 0; k <= span; k++)
            {
                int p = start ? k : count - 1 - k;
                double weight = 1.0 - (double)k / (span + 1);
                PathPoint point = line[p];
                eased[p] = new PathPoint(point.X + shiftX * weight, point.Z + shiftZ * weight, point.AreaKm2);
            }

            return eased;
        }

        /// <summary>Points over which a junction that moved is eased back into the line. Not in a source.</summary>
        private const int EaseJunctionPoints = 6;

        /// <summary>
        /// Bends a centre line into gentle meanders: a sideways offset that swings with a wavelength and amplitude set
        /// by the river's width, kept within half a routing cell so the river stays in its valley. A tributary's end
        /// stays on its parent's line.
        /// Source: Leopold and Wolman (1960), "River meanders", Geological Society of America Bulletin 71(6):
        /// wavelength 10.9 W^1.01, amplitude 2.7 W^1.1 (W = channel width).
        /// </summary>
        /// <summary>
        /// Largest sideways swing as a share of the wavelength. Not in the source; below Leopold and Wolman's 0.25 so
        /// small streams, whose wavelength is held at two routing cells, do not turn into tight zigzags.
        /// </summary>
        private const double MaxSwingPerWavelength = 0.15;

        /// <summary>Smallest bend radius, in channel widths, that <see cref="EaseBends"/> leaves (see <see cref="Polyline.LimitBends"/>).</summary>
        private const double MinBendWidths = 2;

        /// <summary>Eases bends tighter than <see cref="MinBendWidths"/> when the world asks for it.</summary>
        private static List<PathPoint> EaseBends(List<PathPoint> line, WorldRiverSettings world)
        {
            if (world.LimitBends && line.Count > 6)
            {
                Polyline.LimitBends(line, p => Math.Max(1, RiverHydraulics.Width(RiverHydraulics.Discharge(p.AreaKm2)) * world.WidthScale), MinBendWidths, 3, 200);
            }

            return line;
        }

        /// <summary>
        /// Points over which a meander eases out before water, each way. Not in a source: 16 points (128 blocks at the
        /// default spacing), about one lowland bend.
        /// </summary>
        private const int CalmReach = 16;

        /// <summary>
        /// Eases the meander's swing to nothing where the course passes within a cell of a pond, lake or the sea, so it
        /// runs into the water along its routed line instead of swinging blindly across the water's edge.
        /// </summary>
        private static void CalmNearWater(List<PathPoint> line, double[] offsets, PlanningGrid grid)
        {
            int count = offsets.Length;
            var near = new bool[count];
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                int cell = grid.CellAt(line[i].X, line[i].Z);
                near[i] = cell >= 0 && grid.NearWater(cell);
                any |= near[i];
            }

            if (!any)
            {
                return;
            }

            int lastNear = int.MinValue / 2;
            var distance = new int[count];
            for (int i = 0; i < count; i++)
            {
                if (near[i])
                {
                    lastNear = i;
                }

                distance[i] = i - lastNear;
            }

            lastNear = int.MaxValue / 2;
            for (int i = count - 1; i >= 0; i--)
            {
                if (near[i])
                {
                    lastNear = i;
                }

                int toWater = Math.Min(distance[i], lastNear - i);
                offsets[i] *= Math.Clamp((double)toWater / CalmReach, 0, 1);
            }
        }

        /// <summary>
        /// Radius of the centre line's bend at a point, in blocks, measured over about one channel width each way
        /// (at least <see cref="MinBendReach"/> blocks): arc length over the angle turned; infinite on a straight reach.
        /// </summary>
        /// <summary>Smallest drainage, in km², of a river that is squeezed through gorges (see <see cref="SqueezeThroughGorges"/>). Not in a source: below it the channel is only a few blocks wide.</summary>
        public const double GorgeMinAreaKm2 = 20;

        /// <summary>
        /// Height above the water, in blocks, from which the ground beside a channel counts as a rock wall (see
        /// <see cref="SqueezeThroughGorges"/>). Not in a source: a cliff a player cannot step up.
        /// </summary>
        public const int GorgeWallHeight = 6;

        /// <summary>Height above the water, in blocks, the walls must reach a little further out for the reach to be a gorge. Not in a source.</summary>
        public const int GorgeRimHeight = 10;

        /// <summary>Planned points either way over which a gorge's narrowing and deepening are spread, so they come and go gradually.</summary>
        private const int GorgeEase = 6;

        /// <summary>
        /// Where a river runs between rock walls, it runs narrower and deeper through the gap, the same flow through a
        /// narrower section (see <see cref="RiverHydraulics.GorgeFactor"/>), so big rivers have deep reaches in their
        /// gorges and canyons. The ground is read across the channel at every point of rivers draining at least
        /// <see cref="GorgeMinAreaKm2"/>: the reach is a gorge where both sides are walled (see <see cref="WallRise"/>).
        /// Not in a source: the gap the rock leaves narrows with the height of the lower wall, by one natural width per
        /// <see cref="GorgeRimHeight"/> blocks of wall above <see cref="GorgeWallHeight"/>. Lakes and the sea are left alone. The bed never goes below a fifth of the way from the world's floor to
        /// the water.
        /// </summary>
        private static void SqueezeThroughGorges(IGround ground, List<PathPoint> line, int[] waterY, int[] groundY, int[] lakeY, float[] halfWidths, int[] bedDepths, int seaLevel, bool[] gorge)
        {
            int count = line.Count;
            var factors = new double[count];
            bool any = false;
            for (int p = 0; p < count; p++)
            {
                factors[p] = 1;
                if (line[p].AreaKm2 < GorgeMinAreaKm2 || groundY[p] < seaLevel - 1 || (lakeY != null && lakeY[p] != WaterProfile.NoLake && lakeY[p] > groundY[p]))
                {
                    continue;
                }

                int before = Math.Max(0, p - 1);
                int after = Math.Min(count - 1, p + 1);
                double dx = line[after].X - line[before].X;
                double dz = line[after].Z - line[before].Z;
                double length = Math.Sqrt(dx * dx + dz * dz);
                if (length <= 0)
                {
                    continue;
                }

                // Unit vector across the channel.
                double nx = -dz / length;
                double nz = dx / length;
                double natural = 2 * halfWidths[p];
                int left = WallRise(ground, line[p].X, line[p].Z, nx, nz, waterY[p], natural);
                int right = WallRise(ground, line[p].X, line[p].Z, -nx, -nz, waterY[p], natural);
                if (left < 0 || right < 0)
                {
                    continue;
                }

                // The higher the lower of the two walls, the narrower the gap the rock leaves the river.
                double squeeze = 1 + (double)(Math.Min(left, right) - GorgeWallHeight) / GorgeRimHeight;
                factors[p] = RiverHydraulics.GorgeFactor(natural, natural / squeeze);
                any |= factors[p] > 1;
            }

            if (!any)
            {
                return;
            }

            // Each point takes the largest factor near it, tapered, so a gorge narrows and deepens over a few points.
            var eased = new double[count];
            for (int p = 0; p < count; p++)
            {
                double best = 1;
                for (int k = Math.Max(0, p - GorgeEase); k <= Math.Min(count - 1, p + GorgeEase); k++)
                {
                    double taper = 1 - (double)Math.Abs(k - p) / (GorgeEase + 1);
                    best = Math.Max(best, 1 + (factors[k] - 1) * taper);
                }

                eased[p] = best;
            }

            for (int p = 0; p < count; p++)
            {
                if (eased[p] <= 1)
                {
                    continue;
                }

                halfWidths[p] = (float)Math.Max(1, halfWidths[p] / eased[p]);
                gorge[p] = factors[p] > 1;
                int floorLimit = Math.Max(1, waterY[p] - (int)Math.Ceiling(0.2 * waterY[p]));
                bedDepths[p] = Math.Min(floorLimit, Math.Max(bedDepths[p], (int)Math.Round(bedDepths[p] * eased[p])));
            }
        }

        /// <summary>
        /// How high, in blocks above the water, the rock wall on one side of a channel rises: the ground stands at least
        /// <see cref="GorgeWallHeight"/> above the water within 4 blocks of the channel's natural edge, and goes on rising
        /// to at least <see cref="GorgeRimHeight"/> above it within three widths more; the height there is returned. -1
        /// where there is no such wall.
        /// </summary>
        private static int WallRise(IGround ground, double x, double z, double nx, double nz, int waterY, double naturalWidth)
        {
            double reach = naturalWidth / 2 + 4;
            for (double d = 2; d <= reach; d += 2)
            {
                if (ground.At((int)Math.Floor(x + nx * d), (int)Math.Floor(z + nz * d)).LakeTop < waterY + GorgeWallHeight)
                {
                    continue;
                }

                double rim = d + Math.Max(8, 3 * naturalWidth);
                int rimY = ground.At((int)Math.Floor(x + nx * rim), (int)Math.Floor(z + nz * rim)).LakeTop;
                return rimY >= waterY + GorgeRimHeight ? rimY - waterY : -1;
            }

            return -1;
        }

        private static double BendRadius(List<PathPoint> line, int p, double width)
        {
            double reach = Math.Max(MinBendReach, width);
            int before = p;
            double back = 0;
            while (before > 0 && back < reach)
            {
                back += Distance(line[before], line[before - 1]);
                before--;
            }

            int after = p;
            double ahead = 0;
            while (after < line.Count - 1 && ahead < reach)
            {
                ahead += Distance(line[after], line[after + 1]);
                after++;
            }

            if (before == p || after == p || back <= 0 || ahead <= 0)
            {
                return double.PositiveInfinity;
            }

            double inAngle = Math.Atan2(line[p].Z - line[before].Z, line[p].X - line[before].X);
            double outAngle = Math.Atan2(line[after].Z - line[p].Z, line[after].X - line[p].X);
            double turned = Math.Abs(Math.IEEERemainder(outAngle - inAngle, 2 * Math.PI));
            return turned < 1e-6 ? double.PositiveInfinity : (back + ahead) / turned;
        }

        /// <summary>Shortest reach either way, in blocks, over which a bend's radius is measured (small streams' wobbles are shorter).</summary>
        private const double MinBendReach = 6;

        private static List<PathPoint> Meander(List<PathPoint> line, WorldRiverSettings world, int seed, bool endOnParent, PlanningGrid grid)
        {
            int count = line.Count;
            if (count < 3)
            {
                return line;
            }

            double maxAmplitude = world.CellSize * 0.375;
            double minWavelength = world.CellSize * 2;
            double taper = world.CellSize * 0.75;
            double phase = ValueNoise.Hash(seed, (int)Math.Floor(line[0].X), (int)Math.Floor(line[0].Z)) * 2 * Math.PI;
            double phase0 = phase * 10;
            double secondPhase = ValueNoise.Hash(seed + 1, (int)Math.Floor(line[0].X), (int)Math.Floor(line[0].Z)) * 2 * Math.PI;
            var offsets = new double[count];
            double travelled = 0;
            double totalLength = 0;
            for (int i = 1; i < count; i++)
            {
                totalLength += Distance(line[i - 1], line[i]);
            }

            double wanderPhase = secondPhase * 3;
            for (int i = 0; i < count; i++)
            {
                double width = Math.Max(1, RiverHydraulics.Width(RiverHydraulics.Discharge(line[i].AreaKm2)) * world.WidthScale);
                if (i > 0)
                {
                    double step = Distance(line[i - 1], line[i]);
                    travelled += step;
                    double wavelength = Math.Max(minWavelength, 10.9 * Math.Pow(width, 1.01));
                    if (world.IrregularBends)
                    {
                        // Real bends come at uneven spacing: the wavelength wanders either way along the river.
                        wavelength *= 1 + BendLengthSpread * (2 * ValueNoise.Sample(seed + 6, travelled / (BendLengthNoise * wavelength), phase0 * 11, 1) - 1);
                    }

                    phase += 2 * Math.PI * step / wavelength;
                }

                // Real bends are irregular: the swing grows and fades along the river (slow noise along its length).
                double wavelengthHere = Math.Max(minWavelength, 10.9 * Math.Pow(width, 1.01));
                double envelope = 0.35 + 0.65 * ValueNoise.Sample(seed + 2, travelled / wavelengthHere, phase0, 3);
                double swingCap = maxAmplitude;
                double swingShare = MaxSwingPerWavelength;
                if (world.SlopeMeanders)
                {
                    // Lowland rivers swing as far as Leopold and Wolman's amplitude; steep ones keep the narrow swing.
                    double lowland = LowlandShare(ValleySlope(line, i, wavelengthHere, grid));
                    swingCap += lowland * (2.7 * Math.Pow(width, 1.1) - swingCap);
                    swingShare += lowland * (LowlandSwingPerWavelength - swingShare);
                }

                double amplitude = envelope * Math.Min(Math.Min(swingCap, 2.7 * Math.Pow(width, 1.1)), wavelengthHere * swingShare);
                double fade = Math.Min(1, travelled / taper);
                if (endOnParent)
                {
                    fade = Math.Min(fade, (totalLength - travelled) / taper);
                }

                double shape = 0.75 * Math.Sin(phase) + 0.25 * Math.Sin(1.73 * phase + secondPhase);
                if (world.IrregularBends)
                {
                    // Bends lean downstream or upstream by a varying amount (the skew of a Kinoshita curve).
                    double skew = BendSkew * (2 * ValueNoise.Sample(seed + 7, travelled / (BendLengthNoise * wavelengthHere), phase0 * 13, 1) - 1);
                    shape += skew * Math.Cos(3 * phase);
                }

                offsets[i] = amplitude * Math.Clamp(fade, 0, 1) * shape;
                if (world.SlopeMeanders)
                {
                    // Small streams wander on a short, irregular wavelength of their own.
                    double small = Math.Clamp((WobbleFadeWidth - width) / (WobbleFadeWidth - WobbleFullWidth), 0, 1);
                    double wobble;
                    if (world.StreamWander)
                    {
                        // A swing on a carrier wave, its size and length varied by slow noise along the stream.
                        double spread = world.IrregularBends ? IrregularWanderSpread : WanderLengthSpread;
                        double wanderLength = WobbleWavelength * (1 - spread + 2 * spread * ValueNoise.Sample(seed + 4, travelled, phase0 * 5, WanderNoiseLength));
                        if (i > 0)
                        {
                            wanderPhase += 2 * Math.PI * Distance(line[i - 1], line[i]) / wanderLength;
                        }

                        double wanderSwing = WanderSwingMin + (WanderSwingMax - WanderSwingMin) * ValueNoise.Sample(seed + 5, travelled, phase0 * 3, WanderNoiseLength);
                        wobble = wanderSwing * Math.Sin(wanderPhase);
                        if (world.IrregularBends)
                        {
                            // A second, unrelated swing on top, and quieter stretches where the stream runs nearly straight.
                            double calm = ValueNoise.Sample(seed + 8, travelled, phase0 * 17, WanderCalmLength);
                            wobble = wanderSwing * Math.Clamp(1.6 * calm - 0.1, 0.15, 1) * (0.7 * Math.Sin(wanderPhase) + 0.3 * Math.Sin(2.37 * wanderPhase + secondPhase));
                        }
                    }
                    else
                    {
                        wobble = (ValueNoise.Sample(seed + 3, travelled, phase0 * 7, WobbleWavelength) - 0.5) * 2 * WobbleWavelength * (world.MeanderWithinBends ? WobbleShareWide : WobbleShare);
                    }

                    offsets[i] += small * Math.Clamp(fade, 0, 1) * wobble;
                }
            }

            if (world.FlowThroughLakes)
            {
                CalmNearWater(line, offsets, grid);
            }

            if (!world.MeanderWithinBends)
            {
                return Polyline.Offset(line, offsets, null, 0, null);
            }

            var reach = new int[count];
            for (int i = 0; i < count; i++)
            {
                double width = Math.Max(1, RiverHydraulics.Width(RiverHydraulics.Discharge(line[i].AreaKm2)) * world.WidthScale);
                double wavelength = Math.Max(minWavelength, 10.9 * Math.Pow(width, 1.01));
                reach[i] = Math.Max(3, (int)Math.Round(wavelength / 4 / Math.Max(1, world.SampleSpacing)));
            }

            return Polyline.Offset(line, offsets, p => Math.Max(1, RiverHydraulics.Width(RiverHydraulics.Discharge(p.AreaKm2)) * world.WidthScale), MinBendWidths, reach);
        }

        /// <summary>
        /// Largest sideways swing as a share of the wavelength on lowland reaches. Not in the source; keeps the swing
        /// within Leopold and Wolman's amplitude (2.7 W^1.1 over 10.9 W, about 0.25) plus room for irregular bends, and
        /// brings the most winding lowland reaches to a sinuosity of about 1.7 to 2.0, as on real lowland rivers
        /// (Danube, Rhine, Elbe main stems measured against the plan).
        /// </summary>
        private const double LowlandSwingPerWavelength = 0.3;

        /// <summary>Valley slope at or below which a river meanders fully, and at or above which it keeps the narrow swing.</summary>
        private const double LowlandSlope = 0.001;

        /// <summary>Valley slope from which a river keeps the narrow swing.</summary>
        private const double SteepSlope = 0.01;

        /// <summary>
        /// Wavelength, in blocks, of the small wander of streams under 5 blocks wide, and its swing as a share of it
        /// (about 1.15 sinuosity). Not in the source; small real streams measured against the plan wander on 30 to 60 m.
        /// </summary>
        private const double WobbleWavelength = 45;

        /// <summary>Swing of the small wander, as a share of its wavelength.</summary>
        private const double WobbleShare = 0.12;

        /// <summary>
        /// The small wander's share once meanders keep within bends: single-octave noise averages about a quarter of its
        /// full swing, so 0.12 gave a sinuosity near 1.03 on small streams; 0.25 brings it to about 1.1 to 1.15.
        /// </summary>
        private const double WobbleShareWide = 0.25;

        /// <summary>
        /// Smallest and largest sideways swing, in blocks, of a small stream's wander on its carrier wave. Not in a source:
        /// a swing of about 5.5 blocks on a 45-block wave gives the sinuosity of about 1.15 measured on small real
        /// streams; the tightest bend, about 7 to 9 blocks, is eased to two widths like any other.
        /// </summary>
        private const double WanderSwingMin = 3.5;

        /// <summary>Greatest swing of a small stream's wander, in blocks.</summary>
        private const double WanderSwingMax = 7;

        /// <summary>Share by which a small stream's wander wavelength varies either way, and the length of the slow noise varying it, in blocks.</summary>
        private const double WanderLengthSpread = 0.2;

        /// <summary>Length of the slow noise that varies the wander, in blocks.</summary>
        private const double WanderNoiseLength = 180;

        /// <summary>
        /// With <see cref="WorldRiverSettings.IrregularBends"/>: share by which a bend's wavelength varies either way along
        /// a river, and the length of the noise varying it, in wavelengths. Real meander trains vary their spacing by about
        /// a third either way about the mean of some 10 to 14 widths (Leopold and Wolman (1960), "River meanders",
        /// GSA Bulletin 71, 769-794, fig. 1 scatter); 0.35 is used.
        /// </summary>
        private const double BendLengthSpread = 0.35;

        /// <summary>Length of the noise that varies the bends, in bend wavelengths.</summary>
        private const double BendLengthNoise = 2.5;

        /// <summary>
        /// With <see cref="WorldRiverSettings.IrregularBends"/>: largest skew of a bend, as the share of a third harmonic
        /// added to its swing (Kinoshita (1961), the skewed and flattened sine-generated curve, in Parker, Sawai and
        /// Ikeda (1982), "Bend theory of river meanders. Part 2", J. Fluid Mech. 115, 303-314). Not in the source as a
        /// number: about the skew of natural bends there.
        /// </summary>
        private const double BendSkew = 0.18;

        /// <summary>With <see cref="WorldRiverSettings.IrregularBends"/>: share by which a small stream's wander wavelength varies either way. Not in a source.</summary>
        private const double IrregularWanderSpread = 0.45;

        /// <summary>With <see cref="WorldRiverSettings.IrregularBends"/>: length, in blocks, of the noise that quiets a small stream's wander in stretches. Not in a source.</summary>
        private const double WanderCalmLength = 420;

        /// <summary>Stream widths, in blocks, below which the small wander is full and above which it is gone.</summary>
        private const double WobbleFullWidth = 4;

        /// <summary>Stream width, in blocks, from which the small wander is gone.</summary>
        private const double WobbleFadeWidth = 8;

        /// <summary>1 on lowland (slope at or below <see cref="LowlandSlope"/>), 0 on steep ground, log-linear between.</summary>
        private static double LowlandShare(double slope)
        {
            if (slope <= LowlandSlope)
            {
                return 1;
            }

            return Math.Clamp(Math.Log(SteepSlope / slope) / Math.Log(SteepSlope / LowlandSlope), 0, 1);
        }

        /// <summary>Slope of the valley along a line around a point, from the planning grid's heights over about one wavelength.</summary>
        private static double ValleySlope(List<PathPoint> line, int i, double wavelength, PlanningGrid grid)
        {
            int up = i;
            int down = i;
            double along = 0;
            while (along < wavelength / 2 && (up > 0 || down < line.Count - 1))
            {
                if (up > 0)
                {
                    along += Distance(line[up - 1], line[up]);
                    up--;
                }

                if (down < line.Count - 1)
                {
                    along += Distance(line[down], line[down + 1]);
                    down++;
                }
            }

            int upper = grid.CellAt(line[up].X, line[up].Z);
            int lower = grid.CellAt(line[down].X, line[down].Z);
            if (upper < 0 || lower < 0 || along <= 0)
            {
                return 0;
            }

            return Math.Abs(grid.Heights[upper] - grid.Heights[lower]) / along;
        }

        private static double Distance(PathPoint a, PathPoint b)
        {
            double dx = b.X - a.X;
            double dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Furthest a river mouth is traced past the end of its planned line, in blocks.</summary>
        private const double MaxMouthExtension = 768;

        /// <summary>Planned points in a row that must lie over water for it to count as the open sea (64 blocks at the default spacing).</summary>
        private const int OpenWaterPoints = 8;

        /// <summary>Directions tried when tracing a mouth, in radians either side of the river's own direction.</summary>
        private static readonly double[] MouthTurns = { 0, 0.5, -0.5, 1.0, -1.0 };

        /// <summary>
        /// Carries a river that ends in sea or lake water on the 64-block routing grid on to open water block by block.
        /// The grid blurs small coastal lakes and the sea together, so a river can end in a lake a stone's throw from
        /// the sea. Starting from the end, this follows the river's direction (or, failing that, up to about 60 degrees
        /// either side) using the exact predicted ground until it has crossed land and reached a stretch of open
        /// water; the shortest such path is added. Lines that already end in open water are left alone.
        /// </summary>
        /// <param name="tidySeed">
        /// With <see cref="WorldRiverSettings.TidyCourses"/>, a seed: the mouth is traced to the water beyond the waves'
        /// shores where the ground knows them (see <see cref="IShoreGround"/>), and the traced stretch swings gently
        /// (see <see cref="WanderMouth"/>) instead of running dead straight. Null for the older straight trace.
        /// </param>
        private static void ExtendMouth(List<PathPoint> line, IGround ground, PlanningGrid grid, int seaLevel, double spacing, bool dryShores, int? tidySeed = null)
        {
            IShoreGround shores = tidySeed.HasValue ? ground as IShoreGround : null;
            PathPoint end = line[line.Count - 1];
            PathPoint before = line[Math.Max(0, line.Count - 5)];
            double heading = Math.Atan2(end.Z - before.Z, end.X - before.X);
            List<PathPoint> best = null;
            foreach (double turn in MouthTurns)
            {
                List<PathPoint> path = TraceToOpenWater(end, heading + turn, ground, grid, seaLevel, spacing, dryShores, shores);
                if (path != null && (best == null || path.Count < best.Count))
                {
                    best = path;
                }
            }

            if (best == null)
            {
                return;
            }

            if (tidySeed.HasValue)
            {
                WanderMouth(end, best, tidySeed.Value);
            }

            int join = line.Count - 1;
            line.AddRange(best);
            if (dryShores)
            {
                RoundCorner(line, join, best.Count - OpenWaterPoints, spacing);
            }
        }

        /// <summary>
        /// Reach of the curve that rounds the corner where a traced mouth leaves its river, in blocks along the line on
        /// each side of the corner. Real bends have a radius of about two to three channel widths (Leopold and Wolman
        /// 1960, "River meanders", GSA Bulletin 71(6)); this is long enough that even a 60 degree turn of a wide lowland
        /// river bends at least that gently. The value itself is not in the source.
        /// </summary>
        private const double MouthCornerReach = 120;

        /// <summary>
        /// Replaces the points within <see cref="MouthCornerReach"/> of a corner with a smooth curve (a cubic Hermite
        /// spline) that leaves the river along its own direction and joins the traced path along the path's direction,
        /// so the water bends gradually instead of turning a tight corner. At most <paramref name="downstreamLimit"/>
        /// points after the corner are used, so the mouth still reaches open water where it was traced to.
        /// </summary>
        private static void RoundCorner(List<PathPoint> line, int corner, int downstreamLimit, double spacing)
        {
            int reach = (int)Math.Round(MouthCornerReach / spacing);
            int back = Math.Min(reach, corner - 1);
            int ahead = Math.Min(reach, Math.Min(downstreamLimit, line.Count - 2 - corner));
            if (back < 2 || ahead < 2)
            {
                return;
            }

            int from = corner - back;
            int to = corner + ahead;
            PathPoint a = line[from];
            PathPoint b = line[to];
            (double tax, double taz) = Direction(line[from - 1], line[from + 1]);
            (double tbx, double tbz) = Direction(line[to - 1], line[to + 1]);
            double chord = Distance(a, b);
            int samples = Math.Max(8, (int)Math.Ceiling(chord / spacing) * 4);
            var curve = new List<PathPoint>(samples + 1);
            for (int k = 0; k <= samples; k++)
            {
                double t = (double)k / samples;
                double t2 = t * t;
                double t3 = t2 * t;
                double h00 = 2 * t3 - 3 * t2 + 1;
                double h10 = t3 - 2 * t2 + t;
                double h01 = -2 * t3 + 3 * t2;
                double h11 = t3 - t2;
                double x = h00 * a.X + h10 * chord * tax + h01 * b.X + h11 * chord * tbx;
                double z = h00 * a.Z + h10 * chord * taz + h01 * b.Z + h11 * chord * tbz;
                double area = a.AreaKm2 + (b.AreaKm2 - a.AreaKm2) * t;
                curve.Add(new PathPoint(x, z, area));
            }

            List<PathPoint> resampled = Polyline.Resample(curve, spacing);
            line.RemoveRange(from, to - from + 1);
            line.InsertRange(from, resampled);
        }

        private static (double X, double Z) Direction(PathPoint from, PathPoint to)
        {
            double dx = to.X - from.X;
            double dz = to.Z - from.Z;
            double length = Math.Sqrt(dx * dx + dz * dz);
            return length > 0 ? (dx / length, dz / length) : (0, 0);
        }

        /// <summary>
        /// Points from a mouth in one direction to open water, or null if it never gets there or crosses no land. With
        /// <paramref name="dryShores"/>, shallow water that vanilla fills in dry climates counts as land.
        /// </summary>
        private static List<PathPoint> TraceToOpenWater(PathPoint start, double heading, IGround ground, PlanningGrid grid, int seaLevel, double spacing, bool dryShores, IShoreGround shores = null)
        {
            var path = new List<PathPoint>();
            double stepX = Math.Cos(heading) * spacing;
            double stepZ = Math.Sin(heading) * spacing;
            bool crossedLand = false;
            int water = 0;
            for (int step = 1; step * spacing <= MaxMouthExtension; step++)
            {
                double x = start.X + stepX * step;
                double z = start.Z + stepZ * step;
                if (grid.CellAt(x, z) < 0)
                {
                    return null;
                }

                int blockX = (int)Math.Floor(x);
                int blockZ = (int)Math.Floor(z);
                GroundColumn column = ground.At(blockX, blockZ);
                int groundY = shores != null ? shores.ShoreHeight(blockX, blockZ) : ErosionShift.NewSurface(column.Height, grid.CutAt(x, z), seaLevel);
                path.Add(new PathPoint(x, z, start.AreaKm2));
                bool wet = dryShores ? ground.StaysWet(groundY, column.Rain) : groundY < seaLevel - 1;
                crossedLand |= !wet;
                water = wet ? water + 1 : 0;
                if (water >= OpenWaterPoints)
                {
                    return crossedLand ? path : null;
                }
            }

            return null;
        }

        /// <summary>
        /// Swings a traced mouth (see <see cref="ExtendMouth"/>) gently from side to side, a lowland bend of about 11 river
        /// widths, its swing a sixth of that, easing in from the old end and out over the last stretch in open water, so
        /// a river crossing a coastal plain does not run there in a ruler-straight line. Not in a source beyond the bend
        /// length of Leopold and Wolman (1960) used by the meanders.
        /// </summary>
        private static void WanderMouth(PathPoint from, List<PathPoint> path, int seed)
        {
            int count = path.Count;
            int land = count - OpenWaterPoints;
            if (land < 4)
            {
                return;
            }

            double width = Math.Max(2, RiverHydraulics.Width(RiverHydraulics.Discharge(from.AreaKm2)));
            double wavelength = Math.Max(96, 10.9 * width);
            double phase = ValueNoise.Hash(seed, (int)from.X, (int)from.Z) * 2 * Math.PI;
            PathPoint previous = from;
            double travelled = 0;
            var moved = new PathPoint[count];
            for (int i = 0; i < count; i++)
            {
                PathPoint p = path[i];
                double dx = p.X - previous.X;
                double dz = p.Z - previous.Z;
                double step = Math.Sqrt(dx * dx + dz * dz);
                travelled += step;
                double ease = Math.Min(1, Math.Min(travelled / (wavelength / 2), (double)Math.Max(0, land - i) / OpenWaterPoints));
                double length = step > 0 ? step : 1;
                double swing = wavelength / 6 * ease * Math.Sin(phase + 2 * Math.PI * travelled / wavelength);
                moved[i] = new PathPoint(p.X - dz / length * swing, p.Z + dx / length * swing, p.AreaKm2);
                previous = p;
            }

            for (int i = 0; i < count; i++)
            {
                path[i] = moved[i];
            }
        }

        /// <summary>Points on each side used to measure the water surface slope (8 points = 64 blocks at the default spacing).</summary>
        internal const int SlopeWindow = 8;

        /// <summary>Water surface slope at each point, measured over a window so one-block steps average out.</summary>
        internal static float[] SurfaceSlopes(List<PathPoint> line, int[] waterY)
        {
            int count = line.Count;
            var along = new double[count];
            for (int i = 1; i < count; i++)
            {
                along[i] = along[i - 1] + Distance(line[i - 1], line[i]);
            }

            var slopes = new float[count];
            for (int i = 0; i < count; i++)
            {
                int upstream = Math.Max(0, i - SlopeWindow);
                int downstream = Math.Min(count - 1, i + SlopeWindow);
                double length = along[downstream] - along[upstream];
                slopes[i] = length > 0 ? (float)Math.Max(0, (waterY[upstream] - waterY[downstream]) / length) : 0f;
            }

            return slopes;
        }

        /// <summary>Chains with a cell near the tile, plus every chain they flow into (whose water levels they need).</summary>
        private static bool[] ChainsReachingTile(List<RiverChain> chains, PlanningGrid grid, int tileOriginX, int tileOriginZ, int tileSize)
        {
            int margin = grid.CellSize * 2;
            var needed = new bool[chains.Count];
            for (int i = 0; i < chains.Count; i++)
            {
                foreach (int cellIndex in chains[i].Cells)
                {
                    (int x, int z) = grid.SamplePoint(cellIndex % grid.Width, cellIndex / grid.Width);
                    if (x >= tileOriginX - margin && z >= tileOriginZ - margin && x < tileOriginX + tileSize + margin && z < tileOriginZ + tileSize + margin)
                    {
                        needed[i] = true;
                        break;
                    }
                }
            }

            // Chains are ordered parents first, so walking backwards reaches every child before its parent.
            for (int i = chains.Count - 1; i >= 0; i--)
            {
                if (needed[i] && chains[i].Parent >= 0)
                {
                    needed[chains[i].Parent] = true;
                }
            }

            return needed;
        }

        /// <summary>
        /// Exact predicted ground height at every point, computed in parallel: the ground's height lowered by this tile's
        /// erosion cut.
        /// </summary>
        /// <param name="lakeY">
        /// When not null (worlds whose rivers know lakes above sea level), filled with the top water block of the lake at
        /// each point, or <see cref="WaterProfile.NoLake"/> where there is none.
        /// </param>
        private static int[][] PredictGround(IGround ground, PlanningGrid grid, List<PathPoint>[] lines, int threads, CancellationToken cancel, int[][] lakeY = null)
        {
            var heights = new int[lines.Length][];
            var work = new List<(int Line, int Point)>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] == null)
                {
                    continue;
                }

                heights[i] = new int[lines[i].Count];
                if (lakeY != null)
                {
                    lakeY[i] = new int[lines[i].Count];
                }

                for (int p = 0; p < lines[i].Count; p++)
                {
                    work.Add((i, p));
                }
            }

            BackgroundWork.For(0, work.Count, threads, cancel, index =>
            {
                (int line, int point) = work[index];
                PathPoint position = lines[line][point];
                if (lakeY == null)
                {
                    heights[line][point] = PredictedGround(ground, grid, position.X, position.Z);
                    return;
                }

                GroundColumn column = ground.At((int)Math.Floor(position.X), (int)Math.Floor(position.Z));
                heights[line][point] = ErosionShift.NewSurface(column.Height, grid.CutAt(Math.Floor(position.X) + 0.5, Math.Floor(position.Z) + 0.5), ground.SeaLevel);
                lakeY[line][point] = column.InLake ? column.LakeTop : WaterProfile.NoLake;
            });

            return heights;
        }

        /// <summary>Predicted ground of the block column at a position: the ground's height lowered by this tile's erosion.</summary>
        /// <param name="lakeSurface">Where a lake above sea level stands, its surface instead of its floor.</param>
        internal static int PredictedGround(IGround ground, PlanningGrid grid, double x, double z, bool lakeSurface = false)
        {
            int blockX = (int)Math.Floor(x);
            int blockZ = (int)Math.Floor(z);
            GroundColumn column = ground.At(blockX, blockZ);
            int height = ErosionShift.NewSurface(column.Height, grid.CutAt(blockX + 0.5, blockZ + 0.5), ground.SeaLevel);
            return lakeSurface ? Math.Max(height, column.LakeTop) : height;
        }
    }
}
