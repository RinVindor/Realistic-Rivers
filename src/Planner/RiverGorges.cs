using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Gorges cut by waterfalls that have worn their way upstream. Where a river falls quickly, the fall is gathered at one
    /// place farther up and the river runs below it at nearly the level of the foot, between steep walls as high as the
    /// ground it has cut into. The water never rises downstream and stays as planned above the head and below the foot.
    /// Source: a fall over hard rock undercuts it and retreats, leaving a gorge as long as it has travelled (Gilbert (1907),
    /// "Rate of recession of Niagara Falls", USGS Bulletin 306). The sizes below are chosen for the game, not from a source.
    /// </summary>
    internal static class RiverGorges
    {
        /// <summary>Smallest drainage, in km², of a river that cuts a gorge: about 5 blocks wide.</summary>
        public const double MinAreaKm2 = 1.5;

        /// <summary>Planned points over which a river must fall far enough (640 blocks at the default spacing).</summary>
        private const int FallReach = 80;

        /// <summary>Least and greatest fall, in blocks, gathered into a gorge.</summary>
        private const int MinFall = 8;

        /// <summary>Greatest fall gathered into a gorge, in blocks.</summary>
        private const int MaxFall = 40;

        /// <summary>Share of the fast falls that have a gorge; the rest stay runs of rapids.</summary>
        private const double Share = 0.6;

        /// <summary>Least and greatest distance, in points, the fall has worn back past the top of the steep reach.</summary>
        private const int MinRetreat = 16;

        /// <summary>Greatest distance the fall has worn back, in points.</summary>
        private const int MaxRetreat = 64;

        /// <summary>Shortest gorge, in points.</summary>
        private const int MinLength = 20;

        /// <summary>Points along a river between two gorges.</summary>
        private const int Spacing = 120;

        /// <summary>Share of the fall the river still makes along the gorge's floor, as rapids.</summary>
        private const double FloorShare = 0.25;

        /// <summary>The channel's width in a gorge, as a share of its width elsewhere; it is as much deeper.</summary>
        private const double Narrowing = 0.6;

        /// <summary>Points at the foot over which the channel widens again.</summary>
        private const int FootEase = 6;

        /// <summary>Points of the pool under the falls.</summary>
        private const int PoolPoints = 2;

        /// <summary>How much wider that pool is than the river above, in blocks each side.</summary>
        private const double PoolMargin = 2.5;

        /// <summary>Falls at least this high may come in two steps, <see cref="StepPoints"/> apart.</summary>
        private const int TwoStepFall = 12;

        /// <summary>Points between the two steps of a high fall.</summary>
        private const int StepPoints = 4;

        /// <summary>Walls lower than this get the ordinary walkable bank.</summary>
        private const int LeastWall = 4;

        public static void Cut(RiverFormDraft draft)
        {
            foreach ((int start, int end) in draft.Courses())
            {
                int nextFrom = start + 1;
                for (int p = start + 1; p + FallReach < end; p++)
                {
                    if (p < nextFrom || draft[p].AreaKm2 < MinAreaKm2 || draft[p].WaterY - draft[p + FallReach].WaterY < MinFall)
                    {
                        continue;
                    }

                    // The steepest stretch among those that start before this one ends.
                    int top = p;
                    for (int q = p; q <= p + FallReach && q + FallReach < end; q++)
                    {
                        if (draft[q].WaterY - draft[q + FallReach].WaterY > draft[top].WaterY - draft[top + FallReach].WaterY)
                        {
                            top = q;
                        }
                    }

                    int foot = Foot(draft, top);
                    nextFrom = foot + 1;
                    if (draft.Chance(601, draft[foot].X, draft[foot].Z) < Share && CutOne(draft, start, end, top, foot))
                    {
                        nextFrom = foot + Spacing;
                    }
                }
            }
        }

        /// <summary>The first point downstream of <paramref name="top"/> where the water is as low as it gets within reach, or the greatest fall lower.</summary>
        private static int Foot(RiverFormDraft draft, int top)
        {
            int lowest = Math.Max(draft[top + FallReach].WaterY, draft[top].WaterY - MaxFall);
            int foot = top;
            while (draft[foot].WaterY > lowest)
            {
                foot++;
            }

            return foot;
        }

        private static bool CutOne(RiverFormDraft draft, int start, int end, int top, int foot)
        {
            // Start where the steep part starts, then go back into the land above it.
            while (top + 1 < foot && draft[top + 1].WaterY == draft[top].WaterY)
            {
                top++;
            }

            int retreat = MinRetreat + (int)((MaxRetreat - MinRetreat) * draft.Chance(602, draft[foot].X, draft[foot].Z));
            int head = foot;
            while (head > start + 1 && head > top - retreat && draft.Free(head) && draft[head].AreaKm2 >= MinAreaKm2)
            {
                head--;
            }

            if (foot - head < MinLength || !draft.Free(head))
            {
                return false;
            }

            int footWater = draft[foot].WaterY;
            int drop = draft[head].WaterY - footWater;
            if (drop < MinFall || drop > MaxFall)
            {
                return false;
            }

            int floorDrop = (int)Math.Round(drop * FloorShare);
            int falls = drop - floorDrop;
            int upperStep = falls >= TwoStepFall && draft.Chance(603, draft[head].X, draft[head].Z) < 0.5 ? falls / 3 : 0;
            double headHalf = draft[head].HalfWidth;
            for (int p = head + 1; p < foot; p++)
            {
                ref RiverPoint point = ref draft[p];
                double toFoot = (double)(foot - p) / (foot - head);
                int level = footWater + (int)Math.Round(floorDrop * toFoot);
                int below = p - head;
                bool ledge = upperStep > 0 && below <= StepPoints;
                if (ledge)
                {
                    level = draft[head].WaterY - upperStep;
                }

                point.WaterY = Math.Min(point.WaterY, level);
                point.Gorge = point.GroundY - point.WaterY >= LeastWall;
                double ease = Math.Min(1, (double)(foot - p) / FootEase);
                double narrow = 1 - (1 - Narrowing) * ease;
                double half = point.HalfWidth;
                point.HalfWidth = (float)Math.Max(Math.Min(half, 1.5), half * narrow);
                point.Depth = Math.Max(2, (int)Math.Round(point.Depth / narrow));
                int belowFall = upperStep > 0 && !ledge ? below - StepPoints : below;
                if (belowFall <= PoolPoints)
                {
                    // The pool the falls have scoured: a little wider than the river that drops into it, so the whole of
                    // the lip hangs over water.
                    int height = ledge ? upperStep : falls - upperStep;
                    point.HalfWidth = (float)(headHalf + PoolMargin);
                    point.Depth = Math.Max(point.Depth, Math.Clamp(height / 3, 2, 8));
                }
                else if (ledge)
                {
                    point.HalfWidth = (float)headHalf;
                }
            }

            draft[head].Gorge = true;
            HangTributaries(draft, head, foot);
            Resurvey(draft, start, end, head, foot);
            draft.Take(head, foot);
            draft.AddForm(new RiverForm(RiverFormKind.Gorge, draft[head].X, draft[head].Z, (foot - head) * draft.World.SampleSpacing, falls));
            return true;
        }

        /// <summary>
        /// Side streams keep their own level to the gorge's edge and fall in there: their last points, which lie in the
        /// gorge's channel, take the level of its water, so no bed of theirs is built out over it.
        /// </summary>
        private static void HangTributaries(RiverFormDraft draft, int head, int foot)
        {
            foreach ((int start, int end) in draft.Courses())
            {
                if (head >= start && head < end)
                {
                    continue;
                }

                RiverPoint mouth = draft[end - 1];
                int at = Nearest(draft, head, foot, mouth, out double distance);
                if (distance > draft[at].HalfWidth + draft.World.SampleSpacing)
                {
                    continue;
                }

                for (int p = end - 1; p > start; p--)
                {
                    int beside = Nearest(draft, head, foot, draft[p], out double away);
                    if (away > draft[beside].HalfWidth + 2)
                    {
                        break;
                    }

                    draft[p].WaterY = Math.Min(draft[p].WaterY, draft[beside].WaterY);
                }
            }
        }

        private static int Nearest(RiverFormDraft draft, int from, int to, RiverPoint point, out double distance)
        {
            int nearest = from;
            distance = double.PositiveInfinity;
            for (int p = from; p <= to; p++)
            {
                double dx = draft[p].X - point.X;
                double dz = draft[p].Z - point.Z;
                double away = Math.Sqrt(dx * dx + dz * dz);
                if (away < distance)
                {
                    distance = away;
                    nearest = p;
                }
            }

            return nearest;
        }

        /// <summary>Works out the water's slope and speed again along the gorge and a little past it.</summary>
        private static void Resurvey(RiverFormDraft draft, int start, int end, int head, int foot)
        {
            int from = Math.Max(start, head - 2 * RiverTilePlanner.SlopeWindow);
            int to = Math.Min(end - 1, foot + 2 * RiverTilePlanner.SlopeWindow);
            var line = new List<PathPoint>(to - from + 1);
            var water = new int[to - from + 1];
            for (int p = from; p <= to; p++)
            {
                line.Add(new PathPoint(draft[p].X, draft[p].Z, draft[p].AreaKm2));
                water[p - from] = draft[p].WaterY;
            }

            float[] slopes = RiverTilePlanner.SurfaceSlopes(line, water);
            for (int p = Math.Max(from, head - RiverTilePlanner.SlopeWindow); p <= Math.Min(to, foot + RiverTilePlanner.SlopeWindow); p++)
            {
                draft[p].Slope = slopes[p - from];
                draft[p].Velocity = (float)RiverHydraulics.Velocity(draft[p].Depth, draft[p].Slope);
            }
        }
    }
}
