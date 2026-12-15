using System;

namespace RealisticRivers.Core
{
    /// <summary>What a river does to one block column, from its distance to the centre line.</summary>
    public static class ChannelShape
    {
        /// <summary>Horizontal reach of the valley sides cut beside a channel, in blocks.</summary>
        public const double BankReach = 24;

        /// <summary>Within this many blocks of the channel edge, ground lower than the water is built up into a bank.</summary>
        public const double LeveeReach = 2;

        /// <summary>
        /// Valley side steepness: blocks of rise per block of distance from the channel edge. Not in the source;
        /// chosen so banks are walkable slopes rather than walls.
        /// </summary>
        public const double BankSlope = 1.0;

        /// <summary>
        /// Top solid block of the bed at a distance from the centre line: a half-ellipse, deepest in the middle and at
        /// least one block of water everywhere inside the channel.
        /// </summary>
        public static int BedTop(double distance, double halfWidth, int waterY, int depth)
        {
            double fraction = halfWidth <= 0 ? 1 : Math.Min(1, distance / halfWidth);
            int localDepth = Math.Max(1, (int)Math.Ceiling(depth * Math.Sqrt(1 - fraction * fraction)));
            return waterY - localDepth;
        }

        /// <summary>Highest ground allowed at a distance beyond the channel edge, so the valley sides slope up from the water.</summary>
        public static int BankTop(double distanceFromEdge, int waterY)
        {
            return waterY + (int)Math.Ceiling(Math.Max(0, distanceFromEdge) * BankSlope);
        }
    }
}
