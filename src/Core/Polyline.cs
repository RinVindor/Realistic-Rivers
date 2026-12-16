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
