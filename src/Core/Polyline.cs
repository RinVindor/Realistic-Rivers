using System;
using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>Smoothing, resampling and nearest-point queries on river centre lines.</summary>
    public static class Polyline
    {
        /// <summary>Corner cutting (Chaikin): rounds grid steps into curves. The two end points stay where they are.</summary>
        public static List<PathPoint> Smooth(List<PathPoint> points, int iterations)
        {
            List<PathPoint> current = points;
            for (int pass = 0; pass < iterations && current.Count > 2; pass++)
            {
                var next = new List<PathPoint>(current.Count * 2) { current[0] };
                for (int i = 0; i < current.Count - 1; i++)
                {
                    PathPoint a = current[i];
                    PathPoint b = current[i + 1];
                    next.Add(Lerp(a, b, 0.25));
                    next.Add(Lerp(a, b, 0.75));
                }

                next.Add(current[current.Count - 1]);
                current = next;
            }

            return current;
        }

        /// <summary>
        /// Eases bends tighter than a radius of minWidths channel widths: each such point moves halfway toward the middle
        /// of its two neighbours, repeated until no bend is too tight or the passes run out. The radius is measured
        /// through the points reach steps either side, as the test run measures it. The two end points stay where they
        /// are. Real meanders rarely bend tighter than about two channel widths (Leopold and Wolman 1960, "River
        /// meanders", GSA Bulletin 71: radius of curvature over width clusters between 2 and 3).
        /// </summary>
        public static int LimitBends(List<PathPoint> points, Func<PathPoint, double> width, double minWidths, int reach, int passes)
        {
            int moved = 0;
            for (int pass = 0; pass < passes; pass++)
            {
                bool any = false;
                for (int i = reach; i < points.Count - reach; i++)
                {
                    PathPoint a = points[i - reach];
                    PathPoint b = points[i];
                    PathPoint c = points[i + reach];
                    if (Circumradius(a, b, c) >= minWidths * width(b))
                    {
                        continue;
                    }

                    PathPoint before = points[i - 1];
                    PathPoint after = points[i + 1];
                    points[i] = new PathPoint(b.X + ((before.X + after.X) / 2 - b.X) * 0.5, b.Z + ((before.Z + after.Z) / 2 - b.Z) * 0.5, b.AreaKm2);
                    moved++;
                    any = true;
                }

                if (!any)
                {
                    break;
                }
            }

            return moved;
        }

        /// <summary>Radius of the circle through three points; infinity when they lie on a line.</summary>
        public static double Circumradius(PathPoint a, PathPoint b, PathPoint c)
        {
            double ab = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
            double bc = Math.Sqrt((c.X - b.X) * (c.X - b.X) + (c.Z - b.Z) * (c.Z - b.Z));
            double ca = Math.Sqrt((a.X - c.X) * (a.X - c.X) + (a.Z - c.Z) * (a.Z - c.Z));
            double twiceArea = Math.Abs((b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z));
            return twiceArea <= 1e-9 ? double.PositiveInfinity : ab * bc * ca / (2 * twiceArea);
        }

        /// <summary>Points every <paramref name="spacing"/> blocks along the line, always including both ends.</summary>
        public static List<PathPoint> Resample(List<PathPoint> points, double spacing)
        {
            var result = new List<PathPoint> { points[0] };
            double carried = 0;
            for (int i = 0; i < points.Count - 1; i++)
            {
                PathPoint a = points[i];
                PathPoint b = points[i + 1];
                double length = Distance(a, b);
                double position = spacing - carried;
                while (position < length)
                {
                    result.Add(Lerp(a, b, position / length));
                    position += spacing;
                }

                carried = length - (position - spacing);
            }

            PathPoint end = points[points.Count - 1];
            if (Distance(result[result.Count - 1], end) > 0.5)
            {
                result.Add(end);
            }
            else
            {
                result[result.Count - 1] = end;
            }

            return result;
        }

        /// <summary>Index of the segment nearest to (x, z) and the position along it (0 to 1).</summary>
        public static (int Segment, double T, double Distance) Nearest(List<PathPoint> points, double x, double z)
        {
            int bestSegment = 0;
            double bestT = 0;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < points.Count - 1; i++)
            {
                double distance = DistanceToSegment(points[i].X, points[i].Z, points[i + 1].X, points[i + 1].Z, x, z, out double t);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestSegment = i;
                    bestT = t;
                }
            }

            return (bestSegment, bestT, bestDistance);
        }

        public static double DistanceToSegment(double ax, double az, double bx, double bz, double px, double pz, out double t)
        {
            double dx = bx - ax;
            double dz = bz - az;
            double lengthSquared = dx * dx + dz * dz;
            t = lengthSquared <= 0 ? 0 : Math.Clamp(((px - ax) * dx + (pz - az) * dz) / lengthSquared, 0, 1);
            double cx = ax + dx * t - px;
            double cz = az + dz * t - pz;
            return Math.Sqrt(cx * cx + cz * cz);
        }

        /// <summary>
        /// Moves each point sideways by its offset (positive to the left of the direction of travel), along the line's
        /// direction through the points two either side. With <paramref name="minRadius"/>, a point that moves toward
        /// the centre of a bend of the line stops short of it by that radius, so the moved line never bends tighter
        /// there: a sideways move toward a bend's inside shrinks its radius by the move. The limit holds over
        /// <paramref name="reach"/> points either side of each bend, so the swing eases into it, and any loop the moved
        /// line still makes is cut out where it crosses itself.
        /// </summary>
        /// <param name="width">Channel width at a point; null moves every point its full offset and eases nothing.</param>
        /// <param name="minWidths">Smallest bend radius, in channel widths, left on a bend's inside and eased to after.</param>
        /// <param name="reach">Points either side, per point, through which a bend's radius is measured and its limit holds.</param>
        public static List<PathPoint> Offset(List<PathPoint> line, double[] offsets, Func<PathPoint, double> width, double minWidths, int[] reach)
        {
            int count = line.Count;
            double[] moves = offsets;
            double[] minRadius = null;
            if (width != null)
            {
                minRadius = new double[count];
                for (int i = 0; i < count; i++)
                {
                    minRadius[i] = minWidths * width(line[i]);
                }

                // Room toward each side at each point: the bend's radius less the smallest radius allowed, on its inside.
                var roomLeft = new double[count];
                var roomRight = new double[count];
                for (int i = 0; i < count; i++)
                {
                    roomLeft[i] = double.PositiveInfinity;
                    roomRight[i] = double.PositiveInfinity;
                    int r = Math.Min(reach[i], Math.Min(i, count - 1 - i));
                    if (r < 1)
                    {
                        continue;
                    }

                    // The tightest radius through points from three up to reach either side: a grid corner rounds off
                    // tighter close up than it looks from further along.
                    PathPoint a = line[i - r];
                    PathPoint b = line[i];
                    PathPoint c = line[i + r];
                    double turn = (b.X - a.X) * (c.Z - b.Z) - (b.Z - a.Z) * (c.X - b.X);
                    double radius = Circumradius(a, b, c);
                    for (int k = Math.Min(3, r); k < r; k++)
                    {
                        radius = Math.Min(radius, Circumradius(line[i - k], b, line[i + k]));
                    }

                    double room = Math.Max(0, radius - minRadius[i]);
                    if (turn > 0)
                    {
                        roomLeft[i] = room;
                    }
                    else if (turn < 0)
                    {
                        roomRight[i] = room;
                    }
                }

                moves = new double[count];
                for (int i = 0; i < count; i++)
                {
                    double[] room = offsets[i] > 0 ? roomLeft : roomRight;
                    double limit = double.PositiveInfinity;
                    for (int j = Math.Max(0, i - reach[i]); j <= Math.Min(count - 1, i + reach[i]); j++)
                    {
                        limit = Math.Min(limit, room[j]);
                    }

                    moves[i] = Math.Sign(offsets[i]) * Math.Min(Math.Abs(offsets[i]), limit);
                }
            }

            List<PathPoint> result = Shift(line, moves);
            if (minRadius == null)
            {
                return result;
            }

            // Bends are eased as the planner eases them; where one still ends tighter than the share of the radius
            // that easing must reach, the swing there shrinks until it does not.
            moves = (double[])moves.Clone();
            for (int round = 0; ; round++)
            {
                LimitBends(result, width, minWidths, 3, EasePasses);
                if (round == ShrinkRounds)
                {
                    break;
                }

                var shrink = new bool[count];
                bool any = false;
                for (int i = 3; i < result.Count - 3; i++)
                {
                    if (Circumradius(result[i - 3], result[i], result[i + 3]) >= minRadius[i] * EasedShare)
                    {
                        continue;
                    }

                    any = true;
                    for (int j = Math.Max(0, i - reach[i]); j <= Math.Min(count - 1, i + reach[i]); j++)
                    {
                        shrink[j] = true;
                    }
                }

                if (!any)
                {
                    break;
                }

                for (int i = 0; i < count; i++)
                {
                    if (shrink[i])
                    {
                        moves[i] *= ShrinkStep;
                    }
                }

                result = Shift(line, moves);
            }

            return CutLoops(result, LoopLookahead);
        }

        /// <summary>Passes of <see cref="LimitBends"/> in each round of <see cref="Offset"/>.</summary>
        private const int EasePasses = 200;

        /// <summary>
        /// Share of the smallest bend radius that a bend must reach after easing, or its swing shrinks: so two widths
        /// eased must reach at least 1.7, above the test run's pass mark of 1.5 with room for the later settling moves.
        /// </summary>
        private const double EasedShare = 0.85;

        /// <summary>Rounds of shrinking a swing that still bends too tightly, and the share of the swing kept each round.</summary>
        private const int ShrinkRounds = 12;

        private const double ShrinkStep = 0.75;

        /// <summary>Each point moved sideways by its move, along the line's direction through the points two either side.</summary>
        private static List<PathPoint> Shift(List<PathPoint> line, double[] moves)
        {
            int count = line.Count;
            var result = new List<PathPoint>(count);
            for (int i = 0; i < count; i++)
            {
                PathPoint before = line[Math.Max(0, i - 2)];
                PathPoint after = line[Math.Min(count - 1, i + 2)];
                double dx = after.X - before.X;
                double dz = after.Z - before.Z;
                double length = Math.Sqrt(dx * dx + dz * dz);
                if (length <= 0)
                {
                    result.Add(line[i]);
                    continue;
                }

                result.Add(new PathPoint(line[i].X - dz / length * moves[i], line[i].Z + dx / length * moves[i], line[i].AreaKm2));
            }

            return result;
        }

        /// <summary>Furthest along a line, in points, that <see cref="CutLoops"/> looks for the line crossing itself.</summary>
        public const int LoopLookahead = 64;

        /// <summary>
        /// Cuts out every loop of a line: where a segment crosses a later one within <paramref name="lookahead"/> points,
        /// the points between are dropped and the line runs through the crossing. The two end points stay.
        /// </summary>
        public static List<PathPoint> CutLoops(List<PathPoint> points, int lookahead)
        {
            var result = new List<PathPoint>(points);
            for (int i = 0; i < result.Count - 3; i++)
            {
                for (int j = Math.Min(result.Count - 2, i + lookahead); j >= i + 2; j--)
                {
                    if (Crossing(result[i], result[i + 1], result[j], result[j + 1], out double t))
                    {
                        PathPoint cross = Lerp(result[i], result[i + 1], t);
                        result.RemoveRange(i + 1, j - i);
                        result.Insert(i + 1, cross);
                        break;
                    }
                }
            }

            return result;
        }

        /// <summary>Whether segment a-b crosses segment c-d, and where along a-b (0 to 1).</summary>
        private static bool Crossing(PathPoint a, PathPoint b, PathPoint c, PathPoint d, out double t)
        {
            t = 0;
            double rx = b.X - a.X;
            double rz = b.Z - a.Z;
            double sx = d.X - c.X;
            double sz = d.Z - c.Z;
            double denominator = rx * sz - rz * sx;
            if (Math.Abs(denominator) < 1e-12)
            {
                return false;
            }

            double qx = c.X - a.X;
            double qz = c.Z - a.Z;
            t = (qx * sz - qz * sx) / denominator;
            double u = (qx * rz - qz * rx) / denominator;
            return t >= 0 && t <= 1 && u >= 0 && u <= 1;
        }

        public static PathPoint Lerp(PathPoint a, PathPoint b, double t)
        {
            return new PathPoint(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t, a.AreaKm2 + (b.AreaKm2 - a.AreaKm2) * t);
        }

        private static double Distance(PathPoint a, PathPoint b)
        {
            double dx = b.X - a.X;
            double dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
