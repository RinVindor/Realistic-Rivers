using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Moves river centre lines sideways onto low ground. The routing grid is 64 blocks across, so a planned line can
    /// run along the side of a hill that the real valley floor passes a few dozen blocks away; carving it there cuts a
    /// deep trench through rock with soft, low ground next to it. Where a channel would cut deep, the ground across the
    /// river is sampled and the line moves to the lowest spot within reach, with the move spread smoothly along the
    /// river so the course stays a gentle curve. A river finds the lowest way down its valley.
    /// </summary>
    public static class ChannelSettler
    {
        /// <summary>
        /// Banks at least this many blocks above the estimated water mark a channel cut into a slope. Not in a source;
        /// chosen to leave ordinary lowland banks (one to three blocks) alone.
        /// </summary>
        private const int MinCut = 4;

        /// <summary>Sideways distances sampled on each side of the river, in blocks. Not in a source; half a routing cell at most.</summary>
        private static readonly double[] Offsets = { 8, 16, 24, 32 };

        /// <summary>A spot must be at least this many blocks lower to be worth moving to. Not in a source.</summary>
        private const int MinGain = 2;

        /// <summary>Points on each side a wanted move is held over, so a short low spot moves a stretch of river.</summary>
        private const int Spread = 6;

        /// <summary>
        /// Points on each side a move is eased over: at the 8-block spacing, a 32-block move bends in over about
        /// 100 blocks, a gentle curve rather than a jog. Not in a source.
        /// </summary>
        private const int Ease = 12;

        /// <summary>
        /// Sideways moves for every point of every line (positive = to the left of the flow), or null for a line that
        /// stays put. Ends that must stay put (a tributary's junction, the mouth, a distributary's apex) are held.
        /// </summary>
        /// <param name="lines">Centre lines; null entries are skipped.</param>
        /// <param name="groundY">Predicted ground height at every point.</param>
        /// <param name="ground">The ground, for heights beside the lines.</param>
        /// <param name="waterEstimate">Rough water level at every point, to judge how deep the channel cuts.</param>
        /// <param name="lakeSurface">Lakes above sea level count as ground at their surface (see <see cref="RiverTilePlanner.PredictedGround"/>).</param>
        public static double[][] Plan(List<PathPoint>[] lines, int[][] groundY, int[][] waterEstimate, IGround ground, PlanningGrid grid, int threads, CancellationToken cancel, bool lakeSurface = false)
        {
            var work = new List<(int Line, int Point)>();
            for (int i = 0; i < lines.Length; i++)
            {
                List<PathPoint> line = lines[i];
                if (line == null || line.Count < 2 * Ease + 3)
                {
                    continue;
                }

                for (int p = Ease; p < line.Count - Ease; p++)
                {
                    if (groundY[i][p] - waterEstimate[i][p] >= MinCut)
                    {
                        work.Add((i, p));
                    }
                }
            }

            var wanted = new double[lines.Length][];
            if (work.Count == 0)
            {
                return wanted;
            }

            var moves = new double[work.Count];
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads), CancellationToken = cancel };
            Parallel.For(0, work.Count, options, index =>
            {
                (int i, int p) = work[index];
                moves[index] = BestMove(lines[i], p, groundY[i][p], (x, z) => RiverTilePlanner.PredictedGround(ground, grid, x, z, lakeSurface));
            });

            for (int index = 0; index < work.Count; index++)
            {
                if (moves[index] == 0)
                {
                    continue;
                }

                (int i, int p) = work[index];
                wanted[i] ??= new double[lines[i].Count];
                wanted[i][p] = moves[index];
            }

            for (int i = 0; i < wanted.Length; i++)
            {
                if (wanted[i] != null)
                {
                    wanted[i] = LimitInBends(lines[i], SmoothMoves(wanted[i]));
                }
            }

            return wanted;
        }

        /// <summary>
        /// Tightest bend a move may leave, in channel widths. Real bends have a radius of about two to three channel
        /// widths (Leopold and Wolman 1960, "River meanders", GSA Bulletin 71(6)); 2 is the lower end of that.
        /// </summary>
        private const double MinBendWidths = 2.0;

        /// <summary>Tightest bend a move may leave, in blocks, however narrow the river. Not in a source.</summary>
        private const double MinBendRadius = 16;

        /// <summary>
        /// Scales moves down where they would push a line towards the inside of a bend further than the bend allows.
        /// Moving every point of a curve sideways by the same distance shrinks the radius of a bend on that side by
        /// that distance; past the radius the curve folds over itself into a sharp corner. The scale is eased along
        /// the river so the moves stay smooth.
        /// </summary>
        private static double[] LimitInBends(List<PathPoint> line, double[] moves)
        {
            int count = moves.Length;
            var factor = new double[count];
            for (int p = 0; p < count; p++)
            {
                factor[p] = 1;
                if (moves[p] == 0 || p < 2 || p >= count - 2)
                {
                    continue;
                }

                PathPoint a = line[p - 2];
                PathPoint b = line[p];
                PathPoint c = line[p + 2];
                double cross = (b.X - a.X) * (c.Z - b.Z) - (b.Z - a.Z) * (c.X - b.X);
                double radius = Circumradius(a, b, c);
                if (double.IsInfinity(radius))
                {
                    continue;
                }

                // Left() points to (dz, -dx): a bend with positive cross turns away from it, so its centre lies on the
                // negative side of the moves.
                double centreSide = cross > 0 ? -1 : 1;
                if (Math.Sign(moves[p]) != centreSide)
                {
                    continue;
                }

                double width = RiverHydraulics.Width(RiverHydraulics.Discharge(b.AreaKm2));
                double allowed = Math.Max(0, radius - Math.Max(MinBendRadius, MinBendWidths * width));
                factor[p] = Math.Min(1, allowed / Math.Abs(moves[p]));
            }

            // Hold the smallest scale over the ease window, then ease it in and out like the moves themselves.
            var held = new double[count];
            for (int p = 0; p < count; p++)
            {
                double low = 1;
                for (int q = Math.Max(0, p - Ease); q <= Math.Min(count - 1, p + Ease); q++)
                {
                    low = Math.Min(low, factor[q]);
                }

                held[p] = low;
            }

            var limited = new double[count];
            for (int p = 0; p < count; p++)
            {
                double sum = 0;
                double weights = 0;
                for (int q = Math.Max(0, p - Ease); q <= Math.Min(count - 1, p + Ease); q++)
                {
                    double weight = Ease + 1 - Math.Abs(q - p);
                    sum += held[q] * weight;
                    weights += weight;
                }

                // The average of the held scales near a point never exceeds the scale that point allows.
                limited[p] = moves[p] * sum / weights;
            }

            return limited;
        }

        private static double Circumradius(PathPoint a, PathPoint b, PathPoint c)
        {
            double ab = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
            double bc = Math.Sqrt((c.X - b.X) * (c.X - b.X) + (c.Z - b.Z) * (c.Z - b.Z));
            double ca = Math.Sqrt((a.X - c.X) * (a.X - c.X) + (a.Z - c.Z) * (a.Z - c.Z));
            double cross = Math.Abs((b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X));
            return cross < 1e-9 ? double.PositiveInfinity : ab * bc * ca / (2 * cross);
        }

        /// <summary>A copy of the line with each point moved sideways by its move.</summary>
        public static List<PathPoint> Apply(List<PathPoint> line, double[] moves)
        {
            var moved = new List<PathPoint>(line.Count);
            for (int p = 0; p < line.Count; p++)
            {
                (double leftX, double leftZ) = Left(line, p);
                PathPoint point = line[p];
                moved.Add(new PathPoint(point.X + leftX * moves[p], point.Z + leftZ * moves[p], point.AreaKm2));
            }

            return moved;
        }

        /// <summary>The sideways move to the lowest ground within reach, 0 if nothing is clearly lower.</summary>
        private static double BestMove(List<PathPoint> line, int p, int groundHere, Func<double, double, int> sampleGround)
        {
            (double leftX, double leftZ) = Left(line, p);
            PathPoint point = line[p];
            int best = groundHere - MinGain + 1;
            double bestMove = 0;
            foreach (double offset in Offsets)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    double move = side * offset;
                    int ground = sampleGround(point.X + leftX * move, point.Z + leftZ * move);
                    if (ground < best)
                    {
                        best = ground;
                        bestMove = move;
                    }
                }
            }

            return bestMove;
        }

        /// <summary>
        /// Spreads each move to the points around it (keeping the larger move where two meet), then averages over a
        /// window so the line eases into and out of the move. The first and last points never move.
        /// </summary>
        private static double[] SmoothMoves(double[] moves)
        {
            int count = moves.Length;
            var spread = new double[count];
            for (int p = 0; p < count; p++)
            {
                if (moves[p] == 0)
                {
                    continue;
                }

                for (int q = Math.Max(0, p - Spread); q <= Math.Min(count - 1, p + Spread); q++)
                {
                    if (Math.Abs(moves[p]) > Math.Abs(spread[q]))
                    {
                        spread[q] = moves[p];
                    }
                }
            }

            var smooth = new double[count];
            for (int p = 0; p < count; p++)
            {
                double sum = 0;
                double weights = 0;
                for (int q = p - Ease; q <= p + Ease; q++)
                {
                    double weight = Ease + 1 - Math.Abs(q - p);
                    sum += (q >= 0 && q < count ? spread[q] : 0) * weight;
                    weights += weight;
                }

                smooth[p] = sum / weights;
            }

            // Hold both ends: ease the moves to zero over the last points.
            for (int p = 0; p <= Ease && p < count; p++)
            {
                double hold = (double)p / (Ease + 1);
                smooth[p] *= hold;
                smooth[count - 1 - p] *= hold;
            }

            return smooth;
        }

        /// <summary>Unit vector to the left of the flow at a point, from the points either side.</summary>
        private static (double X, double Z) Left(List<PathPoint> line, int p)
        {
            PathPoint before = line[Math.Max(0, p - 1)];
            PathPoint after = line[Math.Min(line.Count - 1, p + 1)];
            double dx = after.X - before.X;
            double dz = after.Z - before.Z;
            double length = Math.Sqrt(dx * dx + dz * dz);
            return length > 0 ? (dz / length, -dx / length) : (0, 0);
        }
    }
}
