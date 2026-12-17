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
