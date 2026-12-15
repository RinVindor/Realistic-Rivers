using System;
using RealisticRivers.Core;
using Vintagestory.API.Common;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// The water blocks a river is filled with. Rivers carry a current: vanilla's own flowing water blocks, full height
    /// and pointing downstream, push swimmers and floating things along the way creeks from springs do. Steep reaches
    /// get vanilla's rapid water, which pushes harder and foams. Lakes and ponds the river passes through stay still.
    /// The blocks are vanilla's, so buckets, drinking and every other use of water work as usual; and because they are
    /// full height, the water never drains away. Where a player changes the river, vanilla turns the water next to the
    /// change back into still water.
    /// </summary>
    public sealed class RiverWater
    {
        /// <summary>Vanilla's flow directions, in the order of <see cref="DirectionIndex"/>: north is -Z, east is +X.</summary>
        private static readonly string[] Directions = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };

        private readonly int[] flowing = new int[Directions.Length];
        private readonly int[] rapid = new int[Directions.Length];

        public RiverWater(IWorldAccessor world, bool current)
        {
            StillId = world.GetBlock(new AssetLocation("game:water-still-7"))?.BlockId ?? 0;
            for (int i = 0; i < Directions.Length; i++)
            {
                flowing[i] = current ? world.GetBlock(new AssetLocation("game:water-" + Directions[i] + "-7"))?.BlockId ?? StillId : StillId;
                rapid[i] = current ? world.GetBlock(new AssetLocation("game:rapidwater-" + Directions[i] + "-7"))?.BlockId ?? flowing[i] : flowing[i];
            }
        }

        public int StillId { get; }

        /// <summary>
        /// 4 x 4 ordered dither thresholds (Bayer 1973), in sixteenths. Used to mix the two compass directions either side
        /// of the river's true direction in proportion, so a bend turns gradually instead of in 45 degree bands.
        /// </summary>
        private static readonly int[] DitherThresholds = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        /// <summary>
        /// The water block for a channel column, from the river's direction and the slope of its water surface.
        /// Vanilla water flows in only eight directions; a direction between two of them is drawn as a fine, even mix
        /// of both, weighted by how close it is to each.
        /// </summary>
        public int For(RiverColumn river, bool still, double slope, int blockX, int blockZ)
        {
            if (still || (river.FlowX == 0 && river.FlowZ == 0))
            {
                return StillId;
            }

            double octants = OctantPosition(river.FlowX, river.FlowZ);
            int lower = (int)Math.Floor(octants);
            double towardsUpper = octants - lower;
            double threshold = (DitherThresholds[(blockZ & 3) * 4 + (blockX & 3)] + 0.5) / 16;
            int direction = (((towardsUpper > threshold ? lower + 1 : lower) % 8) + 8) % 8;
            return slope >= RiverBed.RapidsSlope ? rapid[direction] : flowing[direction];
        }

        /// <summary>A horizontal direction in compass steps clockwise from north (-Z), 0 to 8.</summary>
        private static double OctantPosition(double dx, double dz)
        {
            double angle = Math.Atan2(dx, -dz);
            double octants = angle / (Math.PI / 4);
            return octants < 0 ? octants + 8 : octants;
        }

        /// <summary>The nearest of the eight compass directions to a horizontal direction (index into vanilla's flow codes).</summary>
        public static int DirectionIndex(double dx, double dz)
        {
            // Angle measured clockwise from north (-Z) towards east (+X).
            double angle = Math.Atan2(dx, -dz);
            int octant = (int)Math.Round(angle / (Math.PI / 4));
            return ((octant % 8) + 8) % 8;
        }

        /// <summary>The flow code ("n", "se"...) of a direction index.</summary>
        public static string DirectionCode(int index)
        {
            return Directions[index];
        }
    }
}
