using System;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Plunge pools under waterfalls where a river drops over a cliff the land already had: a fault scarp, a caprock edge or
    /// the lip of a hanging valley. The falling water scours the bed below it into a pool, deeper and wider than the river.
    /// The water keeps its planned levels. Falls that have worn a gorge have their pool from <see cref="RiverGorges"/>. The
    /// sizes are chosen for the game, not from a source.
    /// </summary>
    internal static class PlungePools
    {
        /// <summary>Least drop, in blocks between two planned points, that counts as a waterfall.</summary>
        private const int MinFall = 6;

        /// <summary>Points of the pool, from the foot of the fall on.</summary>
        private const int PoolPoints = 2;

        /// <summary>The pool's depth as a share of the fall, and its bounds in blocks.</summary>
        private const double DepthShare = 0.25;

        /// <summary>Least depth of a plunge pool, in blocks.</summary>
        private const int LeastDepth = 2;

        /// <summary>Greatest depth of a plunge pool, in blocks.</summary>
        private const int MostDepth = 7;

        /// <summary>How much wider the pool is than the river, in blocks each side.</summary>
        private const double Margin = 1.5;

        public static void Scour(RiverFormDraft draft)
        {
            foreach ((int start, int end) in draft.Courses())
            {
                for (int foot = start + 1; foot + PoolPoints <= end; foot++)
                {
                    int fall = draft[foot - 1].WaterY - draft[foot].WaterY;

                    // On a slope of several falls in a row the pool lies under the last one.
                    if (fall < MinFall || draft[foot].WaterY - draft[Math.Min(end - 1, foot + 1)].WaterY >= MinFall || !AllFree(draft, foot - 1, foot + PoolPoints - 1))
                    {
                        continue;
                    }

                    int top = foot - 1;
                    while (top > start && draft[top - 1].WaterY - draft[top].WaterY >= MinFall && draft.Free(top - 1))
                    {
                        top--;
                    }

                    fall = draft[top].WaterY - draft[foot].WaterY;
                    int depth = Math.Clamp((int)Math.Round(fall * DepthShare), LeastDepth, MostDepth);
                    for (int p = foot; p < foot + PoolPoints; p++)
                    {
                        ref RiverPoint point = ref draft[p];
                        point.Depth = Math.Max(point.Depth, depth);
                        point.HalfWidth += (float)Margin;
                    }

                    draft.Take(top, foot + PoolPoints - 1);
                    draft.AddForm(new RiverForm(RiverFormKind.Falls, draft[top].X, draft[top].Z, (foot - top) * draft.World.SampleSpacing, fall));
                }
            }
        }

        private static bool AllFree(RiverFormDraft draft, int from, int to)
        {
            for (int p = from; p <= to; p++)
            {
                if (!draft.Free(p))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
