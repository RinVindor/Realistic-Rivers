using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Makes rivers meet across tile edges. Each tile is planned on its own, and near an edge two neighbouring plans
    /// can disagree about where a river crosses. Tiles are coloured like a chessboard: a "lead" tile keeps its own plan,
    /// and each of the other tiles, whose four neighbours are all lead tiles, takes its neighbours' rivers for a band
    /// along each edge. Inside the band its own rivers are dropped, and where one of its rivers reaches the band it is
    /// eased onto the matching river of the neighbour's plan, so both tiles carve the same river at the edge. A lead
    /// tile never depends on another tile, so tiles can still be planned in any order.
    /// </summary>
    public static class TileStitcher
    {
        /// <summary>Width of the band along each edge where the neighbour's rivers are used, in blocks. Not in a source.</summary>
        public const double Band = 1536;

        /// <summary>Furthest apart, in blocks, two river ends can be and still be joined at the inner side of the band. Not in a source.</summary>
        public const double JoinReach = 640;

        /// <summary>Planned points over which a joined river eases onto its new course and level (256 blocks at the default spacing). Not in a source.</summary>
        public const int EasePoints = 32;

        /// <summary>A lead tile's points this far past the shared edge are kept, so the river runs on across it.</summary>
        private const double PastEdge = 64;

        /// <summary>Furthest a cut-off tributary end is moved to reach a river from the neighbour's plan, in blocks. Not in a source.</summary>
        private const double SnapReach = 256;

        /// <summary>Lead tiles keep their own plan; the others take their neighbours' rivers near the edges.</summary>
        public static bool IsLead(int tileX, int tileZ)
        {
            return ((tileX + tileZ) & 1) == 0;
        }

        /// <summary>
        /// The tile's plan with its neighbours' rivers along each edge. <paramref name="neighbours"/> holds the tiles to
        /// the west, east, north and south, null where there is none (the edge of the world).
        /// </summary>
        /// <param name="trimAlongside">
        /// Cut an own river kept in a band (one with no matching river in the neighbour's plan) where it comes alongside
        /// one of the neighbour's rivers, and join it there, so the band never holds two rivers side by side in one
        /// valley (the two plans can even disagree about which way that valley drains).
        /// </param>
        /// <param name="joinCorners">
        /// In a corner square, where the bands of two neighbours meet on the diagonal, join a river that leaves one
        /// neighbour's band across the diagonal to the other neighbour's matching river, instead of cutting it there.
        /// </param>
        /// <param name="mendEnds">
        /// After stitching, a river that still ends on dry land inside the tile (neither in water nor on another river) is
        /// led on to the nearest river within <see cref="MendReach"/> that does not stand above it (see <see cref="MendLooseEnds"/>).
        /// </param>
        /// <param name="smoothMends">A loose end led downhill follows a smoothed path instead of straight lines between grid cells.</param>
        public static RiverTile Stitch(RiverTile own, RiverTile[] neighbours, out StitchReport report, bool trimAlongside = false, bool joinCorners = false, bool mendEnds = false, bool smoothMends = false)
        {
            report = new StitchReport();
            var pieces = new List<Piece>();
            var ownRuns = new List<Piece>();
            var leadRuns = new List<Piece>();

            // The tile's own rivers, cut where they enter a band.
            for (int chain = 0; chain < own.ChainCount; chain++)
            {
                Line line = Line.FromChain(own, chain);
                line.MarkCore((x, z) => Zone(own, neighbours, x, z) < 0);
                int start = 0;
                while (start < line.Count)
                {
                    if (!line.Core[start])
                    {
                        start++;
                        continue;
                    }

                    int end = start;
                    while (end + 1 < line.Count && line.Core[end + 1])
                    {
                        end++;
                    }

                    var piece = new Piece
                    {
                        Line = line.Range(start, end),
                        Source = line,
                        SourceStart = start,
                        SourceEnd = end,
                        Own = true,
                        OpenStart = start > 0 ? Zone(own, neighbours, line[start - 1].X, line[start - 1].Z) : -1,
                        OpenEnd = end + 1 < line.Count ? Zone(own, neighbours, line[end + 1].X, line[end + 1].Z) : -1,
                    };
                    ownRuns.Add(piece);
                    start = end + 1;
                }
            }

            // The neighbours' rivers inside each band.
            for (int side = 0; side < 4; side++)
            {
                RiverTile lead = neighbours[side];
                if (lead == null)
                {
                    continue;
                }

                for (int chain = 0; chain < lead.ChainCount; chain++)
                {
                    Line line = Line.FromChain(lead, chain);
                    int start = 0;
                    while (start < line.Count)
                    {
                        if (!InBand(own, neighbours, side, line[start].X, line[start].Z))
                        {
                            start++;
                            continue;
                        }

                        int end = start;
                        while (end + 1 < line.Count && InBand(own, neighbours, side, line[end + 1].X, line[end + 1].Z))
                        {
                            end++;
                        }

                        bool innerBefore = start > 0 && Zone(own, neighbours, line[start - 1].X, line[start - 1].Z) < 0;
                        bool innerAfter = end + 1 < line.Count && Zone(own, neighbours, line[end + 1].X, line[end + 1].Z) < 0;
                        leadRuns.Add(new Piece
                        {
                            Line = line.Range(start, end),
                            Side = side,
                            OpenStart = innerBefore ? side : -1,
                            OpenEnd = innerAfter ? side : -1,
                            CornerStart = start > 0 ? AcrossDiagonal(own, neighbours, side, line[start - 1].X, line[start - 1].Z) : -1,
                            CornerEnd = end + 1 < line.Count ? AcrossDiagonal(own, neighbours, side, line[end + 1].X, line[end + 1].Z) : -1,
                        });
                        start = end + 1;
                    }
                }
            }

            // Join each own river that runs into a band to the neighbour's river leaving the band there, and back.
            var candidates = new List<(double Distance, Piece OwnRun, Piece LeadRun, bool OwnFlowsOut)>();
            foreach (Piece ownRun in ownRuns)
            {
                foreach (Piece leadRun in leadRuns)
                {
                    if (ownRun.OpenEnd >= 0 && leadRun.OpenStart == ownRun.OpenEnd && Similar(ownRun.Line[ownRun.Line.Count - 1].AreaKm2, leadRun.Line[0].AreaKm2))
                    {
                        double d = Distance(ownRun.Line, ownRun.Line.Count - 1, leadRun.Line, 0);
                        if (d <= JoinReach)
                        {
                            candidates.Add((d, ownRun, leadRun, true));
                        }
                    }

                    if (ownRun.OpenStart >= 0 && leadRun.OpenEnd == ownRun.OpenStart && Similar(ownRun.Line[0].AreaKm2, leadRun.Line[leadRun.Line.Count - 1].AreaKm2))
                    {
                        double d = Distance(ownRun.Line, 0, leadRun.Line, leadRun.Line.Count - 1);
                        if (d <= JoinReach)
                        {
                            candidates.Add((d, ownRun, leadRun, false));
                        }
                    }
                }
            }

            candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            foreach ((double distance, Piece ownRun, Piece leadRun, bool ownFlowsOut) in candidates)
            {
                if (ownFlowsOut && ownRun.Next == null && leadRun.Previous == null)
                {
                    ownRun.Next = leadRun;
                    leadRun.Previous = ownRun;
                    report.Joined++;
                    report.OffsetSum += distance;
                }
                else if (!ownFlowsOut && ownRun.Previous == null && leadRun.Next == null)
                {
                    ownRun.Previous = leadRun;
                    leadRun.Next = ownRun;
                    report.Joined++;
                    report.OffsetSum += distance;
                }
            }

            foreach (Piece ownRun in ownRuns)
            {
                if (ownRun.Next != null)
                {
                    EaseEndOnto(ownRun.Line, ownRun.Next.Line, 0);
                }
                else if (ownRun.OpenEnd >= 0)
                {
                    KeepOwnTail(ownRun, leadRuns, report, trimAlongside);
                }

                if (ownRun.Previous != null)
                {
                    Line before = ownRun.Previous.Line;
                    EaseStartOnto(ownRun.Line, before, before.Count - 1);
                }
                else if (ownRun.OpenStart >= 0)
                {
                    KeepOwnHead(ownRun, leadRuns, trimAlongside);
                    report.UnjoinedOwn++;
                }
            }

            if (joinCorners)
            {
                JoinCorners(leadRuns, report);
            }

            foreach (Piece leadRun in leadRuns)
            {
                report.UnjoinedLead += (leadRun.OpenStart >= 0 && leadRun.Previous == null ? 1 : 0) + (leadRun.OpenEnd >= 0 && leadRun.Next == null ? 1 : 0);
            }

            pieces.AddRange(ownRuns);
            pieces.AddRange(leadRuns);

            var builder = new RiverTileBuilder { SeaLevel = own.SeaLevel };
            builder.Mouths.AddRange(own.Mouths);
            var lines = new List<Line>();
            foreach (Piece piece in pieces)
            {
                if (piece.Previous != null)
                {
                    continue;
                }

                var joined = new Line(piece.Line.Distributary);
                for (Piece part = piece; part != null; part = part.Next)
                {
                    // Joined pieces share their meeting point: the eased end already sits on the next piece's start.
                    joined.Append(part.Line, part.Previous != null ? 1 : 0);
                }

                if (joined.Count >= 2)
                {
                    lines.Add(joined);
                }
            }

            if (mendEnds)
            {
                MendLooseEnds(own, lines, report, smoothMends);
            }

            foreach (Line line in lines)
            {
                line.WriteTo(builder);
            }

            var stitched = new RiverTile(own.TileX, own.TileZ, own.Size, own.Grid, builder);
            stitched.BuildSeconds = own.BuildSeconds;
            stitched.StitchSummary = report.ToString();
            return stitched;
        }

        /// <summary>
        /// Which band a position lies in: 0 to 3 for the band along the west, east, north or south edge (the nearest
        /// edge that has a lead neighbour, when it is closer than <see cref="Band"/>), or -1 for the tile's own core.
        /// Positions beyond an edge count as that edge's band.
        /// </summary>
        private static int Zone(RiverTile own, RiverTile[] neighbours, double x, double z)
        {
            int best = -1;
            double bestDistance = Band;
            for (int side = 0; side < 4; side++)
            {
                if (neighbours[side] == null)
                {
                    continue;
                }

                double d = EdgeDistance(own, side, x, z);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = side;
                }
            }

            return best;
        }

        /// <summary>Whether a lead neighbour's point is used: in the band of its side, and no further than a little past the edge.</summary>
        private static bool InBand(RiverTile own, RiverTile[] neighbours, int side, double x, double z)
        {
            return EdgeDistance(own, side, x, z) >= -PastEdge && Zone(own, neighbours, x, z) == side;
        }

        /// <summary>Distance from a position into the tile, measured from one edge (negative beyond it).</summary>
        private static double EdgeDistance(RiverTile own, int side, double x, double z)
        {
            return side switch
            {
                0 => x - own.OriginX,
                1 => own.OriginX + own.Size - x,
                2 => z - own.OriginZ,
                _ => own.OriginZ + own.Size - z,
            };
        }

        /// <summary>
        /// The other band side a lead neighbour's point lies in when it is inside this tile but past the diagonal of a
        /// corner square (in another neighbour's band), or -1.
        /// </summary>
        private static int AcrossDiagonal(RiverTile own, RiverTile[] neighbours, int side, double x, double z)
        {
            for (int edge = 0; edge < 4; edge++)
            {
                if (EdgeDistance(own, edge, x, z) < 0)
                {
                    return -1;
                }
            }

            int zone = Zone(own, neighbours, x, z);
            return zone >= 0 && zone != side ? zone : -1;
        }

        /// <summary>Furthest apart, in blocks, two neighbours' river ends at a corner diagonal can be and still be joined. Not in a source.</summary>
        private const double CornerJoinReach = 192;

        /// <summary>Most the joined river's water may start above the other's, in blocks. Not in a source.</summary>
        private const int CornerJoinRise = 2;

        /// <summary>
        /// Joins each neighbour's river that leaves its band across a corner square's diagonal to the other neighbour's
        /// matching river coming out of the diagonal there, easing the second onto the first, so the river runs on
        /// through the corner instead of stopping at the diagonal.
        /// </summary>
        private static void JoinCorners(List<Piece> leadRuns, StitchReport report)
        {
            var candidates = new List<(double Distance, Piece From, Piece To)>();
            foreach (Piece from in leadRuns)
            {
                if (from.CornerEnd < 0)
                {
                    continue;
                }

                foreach (Piece to in leadRuns)
                {
                    if (to == from || to.Side != from.CornerEnd || to.CornerStart != from.Side
                        || !Similar(from.Line[from.Line.Count - 1].AreaKm2, to.Line[0].AreaKm2))
                    {
                        continue;
                    }

                    // Only rivers the two plans nearly agree on: close together, and the second no higher than the
                    // first (easing would otherwise drop the second river's whole water below its own ground).
                    double d = Distance(from.Line, from.Line.Count - 1, to.Line, 0);
                    if (d <= CornerJoinReach && to.Line[0].WaterY <= from.Line[from.Line.Count - 1].WaterY + CornerJoinRise)
                    {
                        candidates.Add((d, from, to));
                    }
                }
            }

            candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            foreach ((double distance, Piece from, Piece to) in candidates)
            {
                if (from.Next != null || to.Previous != null || Reaches(to, from))
                {
                    continue;
                }

                from.Next = to;
                to.Previous = from;
                EaseStartOnto(to.Line, from.Line, from.Line.Count - 1);
                report.CornersJoined++;
            }

            foreach (Piece run in leadRuns)
            {
                report.CornersCut += run.CornerEnd >= 0 && run.Next == null ? 1 : 0;
            }
        }

        /// <summary>True when following the joins downstream from one piece reaches another (joining them back would make a loop).</summary>
        /// <summary>
        /// Furthest, in blocks, a river that ends on dry land after stitching is led on to reach another river. Not in a
        /// source: about the largest disagreement between two neighbouring tiles' plans found on test worlds.
        /// </summary>
        public const double MendReach = 1024;

        /// <summary>Highest, in blocks, the river a loose end is led to may stand above the end's own water. Not in a source.</summary>
        private const int MendRise = 1;

        /// <summary>Planned points, at most, over which a mended end eases onto its new course (as many as the move needs, at 8 blocks a point).</summary>
        private const int MendEasePoints = 96;

        /// <summary>
        /// Leads every river that ends on dry land inside the tile on to the nearest point of another river within
        /// <see cref="MendReach"/>, whose water is no higher than its own (or only a block higher), easing its last points
        /// onto it. Two tiles' plans can disagree about where a river runs, and where stitching found no match in the
        /// neighbour's plan, the tile's own river used to stop in the middle of the land. Ends in water, on another river
        /// already, in a swallow hole, or at the tile's edge (where the next tile carries the river on) are left alone, as are ends
        /// with no river in reach.
        /// </summary>
        private static void MendLooseEnds(RiverTile own, List<Line> lines, StitchReport report, bool smooth)
        {
            for (int index = 0; index < lines.Count; index++)
            {
                Line line = lines[index];
                int last = line.Count - 1;
                ref RiverPoint end = ref line[last];
                if (!InsideAwayFromEdge(own, end.X, end.Z) || own.Grid?.EndsUnderground(end.X, end.Z) == true || OnWater(end, own.SeaLevel) || TouchesOther(lines, index, end, own.SeaLevel))
                {
                    continue;
                }

                Line best = null;
                int bestAt = -1;
                double bestDistance = MendReach;
                for (int other = 0; other < lines.Count; other++)
                {
                    if (other == index)
                    {
                        continue;
                    }

                    Line candidate = lines[other];
                    for (int j = 0; j < candidate.Count; j++)
                    {
                        if (candidate[j].WaterY > end.WaterY + MendRise)
                        {
                            continue;
                        }

                        double d = Distance(line, last, candidate, j);
                        if (d < bestDistance)
                        {
                            bestDistance = d;
                            best = candidate;
                            bestAt = j;
                        }
                    }
                }

                if (best == null)
                {
                    if (LeadDownhill(own, lines, index, smooth))
                    {
                        report.Mended++;
                    }
                    else
                    {
                        report.LooseEnds++;
                    }

                    continue;
                }

                EaseLooseEnd(line, best[bestAt], Math.Min(last, Math.Clamp((int)Math.Ceiling(bestDistance / 8), 4, MendEasePoints)));
                report.Mended++;
            }
        }

        /// <summary>Most planning grid cells a loose end is led along downhill (see <see cref="LeadDownhill"/>): 64 cells is 4 km at the default cell size.</summary>
        private const int MaxDownhillCells = 64;

        /// <summary>
        /// For a loose end with no river in reach that stands no higher: follows the tile's own drainage downhill from
        /// the end, cell by cell on the planning grid, until it comes within reach of a river no higher than the water
        /// there (where the end is then eased onto it) or reaches water. The water never rises along the way. Returns
        /// false, changing nothing, when neither is found within <see cref="MaxDownhillCells"/>.
        /// </summary>
        private static bool LeadDownhill(RiverTile own, List<Line> lines, int index, bool smooth)
        {
            PlanningGrid grid = own.Grid;
            if (grid?.Receivers == null)
            {
                return false;
            }

            Line line = lines[index];
            RiverPoint end = line[line.Count - 1];
            int cell = grid.CellAt(end.X, end.Z);
            var path = new List<(double X, double Z, int Ground)>();
            int water = end.WaterY;
            double x = end.X;
            double z = end.Z;
            for (int steps = 0; steps < MaxDownhillCells && cell >= 0; steps++)
            {
                int next = grid.Receivers[cell];
                if (next == FlowRouting.NoReceiver || grid.Sea[cell])
                {
                    return Extend(line, path, water, null, own.SeaLevel, smooth);
                }

                x = grid.AnchorX[next] + 0.5;
                z = grid.AnchorZ[next] + 0.5;
                path.Add((x, z, (int)Math.Round(grid.Heights[next])));
                cell = next;
                if (grid.Sea[cell])
                {
                    return Extend(line, path, water, null, own.SeaLevel, smooth);
                }

                // A river within reach of this cell, no higher than the water carried down to here.
                int level = Math.Min(water, (int)Math.Round(grid.Heights[cell]) - 1);
                double bestDistance = grid.CellSize * 1.5;
                RiverPoint? best = null;
                for (int other = 0; other < lines.Count; other++)
                {
                    if (other == index)
                    {
                        continue;
                    }

                    Line candidate = lines[other];
                    for (int j = 0; j < candidate.Count; j++)
                    {
                        double dx = candidate[j].X - x;
                        double dz = candidate[j].Z - z;
                        double d = Math.Sqrt(dx * dx + dz * dz);
                        if (d < bestDistance && candidate[j].WaterY <= Math.Max(level, end.WaterY) + MendRise)
                        {
                            bestDistance = d;
                            best = candidate[j];
                        }
                    }
                }

                if (best.HasValue)
                {
                    path.RemoveAt(path.Count - 1);
                    return Extend(line, path, water, best.Value, own.SeaLevel, smooth);
                }
            }

            return false;
        }

        /// <summary>
        /// Appends a downhill path to a line, every 8 blocks, with the ground read from the planning grid's cells and the
        /// water one block under it but never rising, then runs on to <paramref name="target"/>, a point on another river, when there is one.
        /// </summary>
        private static bool Extend(Line line, List<(double X, double Z, int Ground)> path, int water, RiverPoint? target, int seaLevel, bool smooth)
        {
            RiverPoint template = line[line.Count - 1];
            var stops = new List<(double X, double Z, int Ground)>(path);
            if (target.HasValue)
            {
                stops.Add((target.Value.X, target.Value.Z, target.Value.GroundY));
            }

            if (smooth)
            {
                stops = SmoothStops(template, stops);
            }

            double fromX = template.X;
            double fromZ = template.Z;
            int fromGround = template.GroundY;
            foreach ((double toX, double toZ, int toGround) in stops)
            {
                double length = Math.Sqrt((toX - fromX) * (toX - fromX) + (toZ - fromZ) * (toZ - fromZ));
                int count = Math.Max(1, (int)Math.Round(length / 8));
                for (int k = 1; k <= count; k++)
                {
                    double t = (double)k / count;
                    RiverPoint point = template;
                    point.X = fromX + (toX - fromX) * t;
                    point.Z = fromZ + (toZ - fromZ) * t;
                    point.GroundY = (int)Math.Round(fromGround + (toGround - fromGround) * t);
                    point.LakeY = WaterProfile.NoLake;
                    water = Math.Max(Math.Min(water, point.GroundY - 1), seaLevel - 1);
                    point.WaterY = water;
                    line.AddPoint(point);
                }

                fromX = toX;
                fromZ = toZ;
                fromGround = toGround;
            }

            return true;
        }

        /// <summary>
        /// Two passes of corner cutting (Chaikin) over a downhill path from <paramref name="start"/>, keeping its first and
        /// last stops, so it curves instead of running in straight lines between grid cells.
        /// </summary>
        private static List<(double X, double Z, int Ground)> SmoothStops(RiverPoint start, List<(double X, double Z, int Ground)> stops)
        {
            var points = new List<(double X, double Z, int Ground)> { (start.X, start.Z, start.GroundY) };
            points.AddRange(stops);
            for (int pass = 0; pass < 2 && points.Count >= 3; pass++)
            {
                var next = new List<(double X, double Z, int Ground)> { points[0] };
                for (int i = 0; i + 1 < points.Count; i++)
                {
                    var a = points[i];
                    var b = points[i + 1];
                    next.Add((a.X * 0.75 + b.X * 0.25, a.Z * 0.75 + b.Z * 0.25, (int)Math.Round(a.Ground * 0.75 + b.Ground * 0.25)));
                    next.Add((a.X * 0.25 + b.X * 0.75, a.Z * 0.25 + b.Z * 0.75, (int)Math.Round(a.Ground * 0.25 + b.Ground * 0.75)));
                }

                next.Add(points[points.Count - 1]);
                points = next;
            }

            points.RemoveAt(0);
            return points;
        }

        /// <summary>Moves a line's last <paramref name="span"/> points so it ends on <paramref name="target"/>, its water ramping down to the target's.</summary>
        private static void EaseLooseEnd(Line line, RiverPoint target, int span)
        {
            int last = line.Count - 1;
            double shiftX = target.X - line[last].X;
            double shiftZ = target.Z - line[last].Z;
            int fromWater = line[last - span].WaterY;
            int targetWater = Math.Min(target.WaterY, line[last].WaterY);
            for (int k = 0; k <= span; k++)
            {
                int i = last - span + k;
                // Smoothstep weight: the course leaves its old line gently and meets the other river along it.
                double t = span > 0 ? (double)k / span : 1;
                double weight = t * t * (3 - 2 * t);
                line[i].X += shiftX * weight;
                line[i].Z += shiftZ * weight;
                int ramp = (int)Math.Round(fromWater + (targetWater - fromWater) * t);
                line[i].WaterY = Math.Max(targetWater, Math.Min(line[i].WaterY, ramp));
            }
        }

        /// <summary>True for a position inside the tile and more than <see cref="PastEdge"/> blocks from each of its edges.</summary>
        private static bool InsideAwayFromEdge(RiverTile own, double x, double z)
        {
            return x - own.OriginX > PastEdge && z - own.OriginZ > PastEdge && own.OriginX + own.Size - x > PastEdge && own.OriginZ + own.Size - z > PastEdge;
        }

        /// <summary>True when the plan has a point's ground under the sea's level or under a lake above it.</summary>
        private static bool OnWater(RiverPoint point, int seaLevel)
        {
            return point.GroundY < seaLevel - 1 || (point.LakeY != WaterProfile.NoLake && point.LakeY > point.GroundY);
        }

        /// <summary>Last points of another line that do not count as a river to end on (see <see cref="TouchesOther"/>).</summary>
        private const int LooseTip = 4;

        /// <summary>True when a point lies within the channel of another line (or 2 blocks of its edge).</summary>
        private static bool TouchesOther(List<Line> lines, int index, RiverPoint point, int seaLevel)
        {
            for (int other = 0; other < lines.Count; other++)
            {
                if (other == index)
                {
                    continue;
                }

                // Another river's own loose end beside this one is no river to end on: both stop there.
                Line line = lines[other];
                int reachable = OnWater(line[line.Count - 1], seaLevel) ? line.Count : line.Count - LooseTip;
                for (int j = 0; j < reachable; j++)
                {
                    double dx = line[j].X - point.X;
                    double dz = line[j].Z - point.Z;
                    double reach = line[j].HalfWidth + 2;
                    if (dx * dx + dz * dz <= reach * reach)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool Reaches(Piece from, Piece target)
        {
            for (Piece part = from; part != null; part = part.Next)
            {
                if (part == target)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Similar(double areaA, double areaB)
        {
            double low = Math.Max(1e-3, Math.Min(areaA, areaB));
            return Math.Max(areaA, areaB) / low <= 3;
        }

        /// <summary>Extra gap, in blocks, between the banks of two rivers that still counts as running alongside each other. Not in a source.</summary>
        private const double AlongsideGap = 24;

        /// <summary>True when a point of a line lies within its own and a neighbour's river's half widths plus <see cref="AlongsideGap"/> of that river.</summary>
        private static bool AlongsideLead(Line line, int i, List<Piece> leadRuns)
        {
            foreach (Piece lead in leadRuns)
            {
                for (int j = 0; j < lead.Line.Count; j++)
                {
                    if (Distance(line, i, lead.Line, j) < line[i].HalfWidth + lead.Line[j].HalfWidth + AlongsideGap)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static double Distance(Line a, int i, Line b, int j)
        {
            double dx = a[i].X - b[j].X;
            double dz = a[i].Z - b[j].Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// Moves the downstream end of a line onto a point of the next river, easing the move, size and water level in
        /// over the last points. The water never ends below the next river's level and never rises downstream.
        /// </summary>
        private static void EaseEndOnto(Line line, Line next, int at)
        {
            int last = line.Count - 1;
            int span = Math.Min(EasePoints, last);
            double shiftX = next[at].X - line[last].X;
            double shiftZ = next[at].Z - line[last].Z;
            int targetWater = next[at].WaterY;
            for (int i = 0; i <= last; i++)
            {
                line[i].WaterY = Math.Max(line[i].WaterY, targetWater);
            }

            int fromWater = line[last - span].WaterY;
            for (int k = 0; k <= span; k++)
            {
                int i = last - span + k;
                double weight = span > 0 ? (double)k / span : 1;
                line[i].X += shiftX * weight;
                line[i].Z += shiftZ * weight;
                line[i].HalfWidth = (float)(line[i].HalfWidth + (next[at].HalfWidth - line[i].HalfWidth) * weight);
                line[i].Depth = (int)Math.Round(line[i].Depth + (next[at].Depth - line[i].Depth) * weight);
                line[i].AreaKm2 = (float)(line[i].AreaKm2 + (next[at].AreaKm2 - line[i].AreaKm2) * weight);
                int ramp = (int)Math.Round(fromWater + (targetWater - fromWater) * weight);
                line[i].WaterY = Math.Max(targetWater, Math.Min(line[i].WaterY, ramp));
            }
        }

        /// <summary>
        /// Moves the upstream end of a line onto a point of the river it comes from, easing the move, size and water
        /// level out over the first points. The water never starts above that river's level and never rises downstream.
        /// </summary>
        private static void EaseStartOnto(Line line, Line before, int at)
        {
            int last = line.Count - 1;
            int span = Math.Min(EasePoints, last);
            double shiftX = before[at].X - line[0].X;
            double shiftZ = before[at].Z - line[0].Z;
            int sourceWater = before[at].WaterY;
            for (int i = 0; i <= last; i++)
            {
                line[i].WaterY = Math.Min(line[i].WaterY, sourceWater);
            }

            int toWater = line[span].WaterY;
            for (int k = 0; k <= span; k++)
            {
                double weight = span > 0 ? 1 - (double)k / span : 1;
                line[k].X += shiftX * weight;
                line[k].Z += shiftZ * weight;
                line[k].HalfWidth = (float)(line[k].HalfWidth + (before[at].HalfWidth - line[k].HalfWidth) * weight);
                line[k].Depth = (int)Math.Round(line[k].Depth + (before[at].Depth - line[k].Depth) * weight);
                line[k].AreaKm2 = (float)(line[k].AreaKm2 + (before[at].AreaKm2 - line[k].AreaKm2) * weight);
                int ramp = (int)Math.Round(toWater + (sourceWater - toWater) * weight);
                line[k].WaterY = Math.Min(sourceWater, Math.Max(line[k].WaterY, ramp));
            }
        }

        /// <summary>
        /// An own river that runs into a band with no matching river in the neighbour's plan keeps its own course to
        /// its end. If that end was a junction, it now joins the nearest of the neighbour's rivers instead.
        /// </summary>
        private static void KeepOwnTail(Piece run, List<Piece> leadRuns, StitchReport report, bool trimAlongside)
        {
            Line source = run.Source;
            int end = run.SourceEnd + 1;
            while (end + 1 < source.Count && !source.Core[end + 1])
            {
                end++;
            }

            if (trimAlongside)
            {
                for (int i = run.SourceEnd + 1; i <= end; i++)
                {
                    if (AlongsideLead(source, i, leadRuns))
                    {
                        end = i;
                        report.Trimmed++;
                        break;
                    }
                }
            }

            Line tail = source.Range(run.SourceEnd + 1, end);
            run.Line.Append(tail, 0);
            int last = run.Line.Count - 1;
            Piece nearest = null;
            int nearestIndex = -1;
            double nearestDistance = SnapReach;
            foreach (Piece lead in leadRuns)
            {
                for (int i = 0; i < lead.Line.Count; i++)
                {
                    double d = Distance(run.Line, last, lead.Line, i);
                    if (d < nearestDistance)
                    {
                        nearestDistance = d;
                        nearest = lead;
                        nearestIndex = i;
                    }
                }
            }

            if (nearest != null)
            {
                Line target = nearest.Line;
                int span = Math.Min(EasePoints / 4, last);
                double shiftX = target[nearestIndex].X - run.Line[last].X;
                double shiftZ = target[nearestIndex].Z - run.Line[last].Z;
                for (int k = 0; k <= span; k++)
                {
                    int i = last - span + k;
                    double weight = span > 0 ? (double)k / span : 1;
                    run.Line[i].X += shiftX * weight;
                    run.Line[i].Z += shiftZ * weight;
                }

                int floor = target[nearestIndex].WaterY;
                for (int i = 0; i <= last; i++)
                {
                    run.Line[i].WaterY = Math.Max(run.Line[i].WaterY, floor);
                }

                report.Snapped++;
            }
            else
            {
                report.UnjoinedOwn++;
            }
        }

        /// <summary>An own river that starts in a band with no matching river there keeps its own upstream course.</summary>
        private static void KeepOwnHead(Piece run, List<Piece> leadRuns, bool trimAlongside)
        {
            Line source = run.Source;
            int start = run.SourceStart - 1;
            while (start - 1 >= 0 && !source.Core[start - 1])
            {
                start--;
            }

            if (trimAlongside)
            {
                for (int i = run.SourceStart - 1; i >= start; i--)
                {
                    if (AlongsideLead(source, i, leadRuns))
                    {
                        start = i;
                        break;
                    }
                }
            }

            Line head = source.Range(start, run.SourceStart - 1);
            head.Append(run.Line, 0);
            run.Line = head;
        }

        private sealed class Piece
        {
            public Line Line;
            public Line Source;
            public int SourceStart;
            public int SourceEnd;
            public bool Own;
            public int Side = -1;

            /// <summary>The band side a run continues into before its first point, or -1.</summary>
            public int OpenStart = -1;

            /// <summary>The band side a run continues into after its last point, or -1.</summary>
            public int OpenEnd = -1;

            /// <summary>For a neighbour's run, the other band it comes from across a corner square's diagonal, or -1.</summary>
            public int CornerStart = -1;

            /// <summary>For a neighbour's run, the other band it runs into across a corner square's diagonal, or -1.</summary>
            public int CornerEnd = -1;

            public Piece Previous;
            public Piece Next;
        }

        /// <summary>A river line being stitched: its points in order, downstream last.</summary>
        private sealed class Line
        {
            private RiverPoint[] points = new RiverPoint[16];

            /// <summary>For an own tile's line: whether each point lies in the tile's core. Null for neighbours' lines.</summary>
            public bool[] Core;

            public Line(bool distributary)
            {
                Distributary = distributary;
            }

            public bool Distributary { get; }

            public int Count { get; private set; }

            /// <summary>A point of the line, to read or change in place.</summary>
            public ref RiverPoint this[int i] => ref points[i];

            public static Line FromChain(RiverTile tile, int chain)
            {
                var line = new Line(tile.ChainIsDistributary[chain]);
                for (int p = tile.ChainStart[chain]; p < tile.ChainEnd(chain); p++)
                {
                    line.Add(tile.Point(p));
                }

                return line;
            }

            public void MarkCore(Func<double, double, bool> isCore)
            {
                Core = new bool[Count];
                for (int i = 0; i < Count; i++)
                {
                    Core[i] = isCore(points[i].X, points[i].Z);
                }
            }

            public Line Range(int first, int last)
            {
                var range = new Line(Distributary);
                for (int i = first; i <= last; i++)
                {
                    range.Add(points[i]);
                }

                return range;
            }

            public void Append(Line other, int skip)
            {
                for (int i = skip; i < other.Count; i++)
                {
                    Add(other.points[i]);
                }
            }

            public void WriteTo(RiverTileBuilder builder)
            {
                builder.ChainStart.Add(builder.Points.Count);
                builder.ChainIsDistributary.Add(Distributary);
                for (int i = 0; i < Count; i++)
                {
                    builder.Points.Add(points[i]);
                }
            }

            public void AddPoint(RiverPoint point)
            {
                Add(point);
            }

            private void Add(RiverPoint point)
            {
                if (Count == points.Length)
                {
                    Array.Resize(ref points, points.Length * 2);
                }

                points[Count++] = point;
            }
        }
    }

    /// <summary>What stitching did to one tile, for the test report.</summary>
    public sealed class StitchReport
    {
        /// <summary>Own rivers joined to a neighbour's river at the inner side of a band.</summary>
        public int Joined;

        /// <summary>Sum of the distances joined rivers were moved, in blocks.</summary>
        public double OffsetSum;

        /// <summary>Own rivers cut off at a band that kept their own course there (no matching river).</summary>
        public int UnjoinedOwn;

        /// <summary>Ends of neighbours' rivers at the inner side of a band with no own river to join.</summary>
        public int UnjoinedLead;

        /// <summary>Own rivers kept in a band that were cut where they came alongside a neighbour's river.</summary>
        public int Trimmed;

        /// <summary>Own tributaries whose end was moved onto a neighbour's river.</summary>
        public int Snapped;

        /// <summary>Neighbours' rivers joined to each other across a corner square's diagonal.</summary>
        public int CornersJoined;

        /// <summary>Neighbours' rivers still ending at a corner square's diagonal with no river to join.</summary>
        public int CornersCut;

        /// <summary>Rivers that ended on dry land and were led on to another river (see <see cref="TileStitcher.MendLooseEnds"/>).</summary>
        public int Mended;

        /// <summary>Rivers that end on dry land with no other river in reach.</summary>
        public int LooseEnds;

        public override string ToString()
        {
            return $"{Joined} rivers joined to the neighbours' plans (mean move {(Joined > 0 ? OffsetSum / Joined : 0):0} blocks), {Snapped} tributaries moved onto them, {UnjoinedOwn} own and {UnjoinedLead} neighbours' river ends left unjoined, {Trimmed} own rivers cut where they ran alongside a neighbour's, {CornersJoined} rivers joined across corner diagonals and {CornersCut} still ending there{(Mended + LooseEnds > 0 ? $", {Mended} loose ends led on to another river and {LooseEnds} left" : string.Empty)}";
        }
    }
}
