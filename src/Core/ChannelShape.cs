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
        /// Width, in blocks beyond the channel edge, of the bank built where a pond touches a flowing river. Not in the
        /// source: wide enough to read as a strip of land between still and moving water.
        /// </summary>
        public const double PondBankReach = 3;

        /// <summary>
        /// Reach, in blocks beyond the channel edge, within which small ponds beside a river are filled in with ground
        /// (see <see cref="RealisticRivers.Planner.WorldRiverSettings.FillPonds"/>). Not in the source: about the width of the
        /// lowland flats where vanilla's scattered sea-level hollows crowd a river.
        /// </summary>
        public const double PondFillReach = 64;

        /// <summary>
        /// With whole-pond filling, a pond is filled when any of it lies within this many blocks of a flowing channel's
        /// edge. Not in a source: just past the pond bank, so only ponds that crowd the river go.
        /// </summary>
        public const double PondTouchReach = 6;

        /// <summary>
        /// Largest pond, in block columns, that whole-pond filling fills; bigger water is a lake and stays. Not in a
        /// source: about a 40 by 40 block pond.
        /// </summary>
        public const int MaxFilledPondColumns = 1600;

        /// <summary>
        /// Where a river runs beside water too big to fill, the strip of it filled into a shore, in blocks beyond the
        /// channel edge (wandering 40% either way). Not in a source: a natural levee a few blocks to a couple of
        /// dozen wide.
        /// </summary>
        public const double LakeShoreReach = 16;

        /// <summary>How far the edge of the filled band wanders either way, as a share of <see cref="PondFillReach"/>.</summary>
        public const double PondFillWander = 0.4;

        /// <summary>The farthest the filled band can reach beyond the channel edge, in blocks.</summary>
        public const double PondFillMaxReach = PondFillReach * (1 + PondFillWander);

        /// <summary>
        /// Width of the level shore beside the water, in blocks beyond the channel edge: ground here is cut down to the
        /// water's own level, like a vanilla lake shore, so animals and players can walk straight out of the river and
        /// drink from it. Not in the source; chosen so every channel has at least one level ring of shore.
        /// </summary>
        public const double ShoreWidth = 1.5;

        /// <summary>Horizontal reach of the gentle lower bank beyond the shore, in blocks.</summary>
        public const double GentleBankReach = 4;

        /// <summary>
        /// Lower bank steepness: blocks of rise per block of distance. Not in the source; half a block per block, so
        /// the first steps up from the water come every second block instead of every block.
        /// </summary>
        public const double GentleBankSlope = 0.5;

        /// <summary>
        /// Valley side steepness above the lower bank: blocks of rise per block of distance. Not in the source;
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

        /// <summary>Steepness of the walls kept beside a channel in a gorge, in blocks of rise per block of distance. Not in a source: near-vertical rock.</summary>
        public const double GorgeWallSlope = 4;

        /// <summary>
        /// Highest ground allowed at a distance beyond the edge of a channel in a gorge: a block of ledge at the water,
        /// then rock walls rising <see cref="GorgeWallSlope"/> blocks per block.
        /// </summary>
        public static int GorgeBankTop(double distanceFromEdge, int waterY)
        {
            return waterY + 1 + (int)Math.Ceiling(Math.Max(0, distanceFromEdge - 1) * GorgeWallSlope);
        }

        /// <summary>
        /// Highest ground allowed at a distance beyond the channel edge: level with the water on the shore, then a
        /// gentle lower bank, then valley sides that slope up from it.
        /// </summary>
        public static int BankTop(double distanceFromEdge, int waterY)
        {
            double beyondShore = Math.Max(0, distanceFromEdge - ShoreWidth);
            double gentle = Math.Min(beyondShore, GentleBankReach);
            double steep = Math.Max(0, beyondShore - GentleBankReach);
            return waterY + (int)Math.Ceiling(gentle * GentleBankSlope + steep * BankSlope);
        }
    }
}
