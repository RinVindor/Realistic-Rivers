using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Core;
using RealisticRivers.Vanilla;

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
        /// <param name="ground">Predicted ground at every point.</param>
        /// <param name="waterEstimate">Rough water level at every point, to judge how deep the channel cuts.</param>
        public static double[][] Plan(List<PathPoint>[] lines, int[][] ground, int[][] waterEstimate, TerrainSampler sampler, PlanningGrid grid, int threads, CancellationToken cancel)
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
                    if (ground[i][p] - waterEstimate[i][p] >= MinCut)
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
            using var noiseSets = new ThreadLocal<WorldgenNoiseSet>(() => new WorldgenNoiseSet(sampler.Settings));
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads), CancellationToken = cancel };
            Parallel.For(0, work.Count, options, index =>
            {
                (int i, int p) = work[index];
                moves[index] = BestMove(lines[i], p, ground[i][p], (x, z) => RiverTilePlanner.PredictedGround(sampler, grid, noiseSets.Value, x, z));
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
                    wanted[i] = SmoothMoves(wanted[i]);
                }
            }

            return wanted;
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
