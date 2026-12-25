using System;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Oxbow lakes on the flood plains of lowland rivers: bends the river has cut through at the neck and left behind, now
    /// still water in the shape of a horseshoe or a crescent, at the river's level, closed off from it by silt.
    /// Source: the bend's radius, 2.2 to 3.2 channel widths, from Leopold and Wolman (1960), "River meanders", GSA
    /// Bulletin 71(6) (most bends lie between 1.5 and 4.3 widths, half of them between 2 and 3). How often they come and
    /// how much of a bend is still water are chosen for the game, not from a source.
    /// </summary>
    internal static class OxbowLakes
    {
        /// <summary>Smallest drainage, in km², of a river with oxbows: about 7 blocks wide.</summary>
        public const double MinAreaKm2 = 3;

        /// <summary>Planned points between two places where an oxbow may lie, and the share of them that try to have one.</summary>
        private const int TryEvery = 10;

        /// <summary>Share of the places tried that have an oxbow.</summary>
        private const double Share = 0.25;

        /// <summary>Points either way over which the water may fall only <see cref="MostFall"/> blocks for the river to be a lowland one (512 blocks in all).</summary>
        private const int SlopeReach = 32;

        /// <summary>Most blocks the water may fall over the reach looked at.</summary>
        private const int MostFall = 1;

        /// <summary>Ground around an oxbow may lie this far above or below its water, in blocks: a flood plain.</summary>
        private const int PlainAbove = 4;

        /// <summary>How far below an oxbow's water the ground around it may lie, in blocks.</summary>
        private const int PlainBelow = 1;

        /// <summary>Least land between an oxbow and any channel, in blocks.</summary>
        private const double LeastGap = 4;

        /// <summary>Share of an oxbow's length at each end over which it narrows away.</summary>
        private const double EndShare = 0.18;

        public static void Place(RiverFormDraft draft)
        {
            foreach ((int start, int end) in draft.Courses())
            {
                for (int p = start + SlopeReach; p + SlopeReach < end; p += TryEvery)
                {
                    RiverPoint river = draft[p];
                    if (river.AreaKm2 < MinAreaKm2 || river.Gorge || river.Belt > 0 || !draft.Free(p)
                        || draft[p - SlopeReach].WaterY - draft[p + SlopeReach].WaterY > MostFall
                        || draft.Chance(661, river.X, river.Z) >= Share)
                    {
                        continue;
                    }

                    int side = draft.Chance(662, river.X, river.Z) < 0.5 ? 1 : -1;
                    (double fx, double fz) = draft.Flow(p, start, end, 6);
                    if (!TryPlace(draft, river, fx, fz, side))
                    {
                        TryPlace(draft, river, fx, fz, -side);
                    }
                }
            }
        }

        /// <summary>Lays an oxbow on one side of a river where the whole of it fits on level ground clear of every channel.</summary>
        private static bool TryPlace(RiverFormDraft draft, RiverPoint river, double fx, double fz, int side)
        {
            double Pick(int salt, double low, double high) => low + (high - low) * draft.Chance(salt, river.X, river.Z);

            double half = Math.Max(2.5, river.HalfWidth * Pick(663, 0.7, 0.95));
            double radius = 2 * river.HalfWidth * Pick(664, 2.2, 3.2);
            double stretch = Pick(665, 0.9, 1.5);
            double lean = Pick(666, -0.35, 0.35);
            double neck = Math.PI * Pick(667, 0.18, 0.34);
            double gap = river.HalfWidth + half + LeastGap + Pick(668, 1, 6);

            // Silt has filled most oxbows from one end: what is left is a crescent.
            double kept = Pick(669, 0.55, 1.5);
            double first = neck;
            double last = 2 * Math.PI - neck;
            if (kept < 1)
            {
                double lost = (1 - kept) * (last - first);
                if (draft.Chance(670, river.X, river.Z) < 0.5)
                {
                    first += lost;
                }
                else
                {
                    last -= lost;
                }
            }

            int count = Math.Max(8, (int)Math.Ceiling(radius * stretch * (last - first) / draft.World.SampleSpacing));
            var line = new RiverPoint[count];
            double middle = gap + radius * stretch * Math.Cos(neck);
            double length = 0;
            for (int i = 0; i < count; i++)
            {
                double share = (double)i / (count - 1);
                double angle = first + (last - first) * share;
                double across = middle - radius * stretch * Math.Cos(angle);
                double along = radius * Math.Sin(angle) + lean * (across - gap);
                double full = Math.Min(1, Math.Min(share, 1 - share) / EndShare);
                RiverPoint point = river;
                point.X = river.X + fx * along - fz * side * across;
                point.Z = river.Z + fz * along + fx * side * across;
                point.HalfWidth = (float)(1 + (half - 1) * Math.Sqrt(full));
                point.Depth = Math.Max(1, (int)Math.Round(Math.Clamp(river.Depth + 1, 2, 4) * full));
                point.Slope = 0;
                point.Velocity = 0;
                point.Shift = 0;
                line[i] = point;
                if (i > 0)
                {
                    length += Math.Sqrt(Math.Pow(point.X - line[i - 1].X, 2) + Math.Pow(point.Z - line[i - 1].Z, 2));
                }
            }

            for (int i = 0; i < count; i++)
            {
                if (!Fits(draft, ref line[i]))
                {
                    return false;
                }
            }

            draft.AddChain(line, ChainForm.Oxbow);
            RiverPoint far = line[count / 2];
            draft.AddForm(new RiverForm(RiverFormKind.Oxbow, far.X, far.Z, length, 2 * half));
            return true;
        }

        /// <summary>Whether a point of an oxbow lies on the plain, clear of channels; sets the ground there.</summary>
        private static bool Fits(RiverFormDraft draft, ref RiverPoint point)
        {
            if (!draft.Inside(point.X, point.Z) || draft.ToChannel(point.X, point.Z) < point.HalfWidth + LeastGap)
            {
                return false;
            }

            int? middle = draft.Above(point.X, point.Z, point.WaterY);
            if (!OnPlain(middle))
            {
                return false;
            }

            double edge = point.HalfWidth + 3;
            point.GroundY = point.WaterY + middle.Value;
            return OnPlain(draft.Above(point.X + edge, point.Z, point.WaterY)) && OnPlain(draft.Above(point.X - edge, point.Z, point.WaterY))
                && OnPlain(draft.Above(point.X, point.Z + edge, point.WaterY)) && OnPlain(draft.Above(point.X, point.Z - edge, point.WaterY));
        }

        private static bool OnPlain(int? above)
        {
            return above is >= -PlainBelow and <= PlainAbove;
        }
    }
}
