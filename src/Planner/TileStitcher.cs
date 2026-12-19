using System;
using System.Collections.Generic;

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
        public static RiverTile Stitch(RiverTile own, RiverTile[] neighbours, out StitchReport report, bool trimAlongside = false, bool joinCorners = false)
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
                    joined.WriteTo(builder);
                }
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

        public override string ToString()
        {
            return $"{Joined} rivers joined to the neighbours' plans (mean move {(Joined > 0 ? OffsetSum / Joined : 0):0} blocks), {Snapped} tributaries moved onto them, {UnjoinedOwn} own and {UnjoinedLead} neighbours' river ends left unjoined, {Trimmed} own rivers cut where they ran alongside a neighbour's, {CornersJoined} rivers joined across corner diagonals and {CornersCut} still ending there";
        }
    }
}
