using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// How much the ground beside a river is watered by it: the strip along a channel, and the floors of valleys that
    /// carry smaller streams, whose groundwater lies within reach of tree roots however little rain falls. There trees
    /// stand closer than the rain alone would let them, which shows most in dry country, where woodland follows the
    /// rivers through open land (gallery forest).
    /// </summary>
    /// <remarks>
    /// Riparian woodland as strips set by distance from the channel and by height above the water: Naiman and Decamps
    /// (1997), "The ecology of interfaces: riparian zones", Annual Review of Ecology and Systematics 28, 621-658. In dry
    /// country such trees thin out as the groundwater lies deeper, within a few metres: Stromberg, Tiller and Richter
    /// (1996), "Effects of groundwater decline on riparian vegetation of semiarid regions: the San Pedro, Arizona",
    /// Ecological Applications 6(1), 113-131. Widths, depths and densities are chosen for the game, not taken from the
    /// sources.
    /// </remarks>
    public static class Riverside
    {
        /// <summary>Widest riverside strip, in blocks from the channel's edge.</summary>
        public const double MaxReach = 110;

        /// <summary>Height above the river's water, in blocks, up to which the ground is fully watered.</summary>
        public const double WetHeight = 4;

        /// <summary>Height above the river's water, in blocks, from which the river no longer waters the ground.</summary>
        public const double DryHeight = 11;

        /// <summary>Drainage area, in km², from which a valley without a planned river waters its floor at all.</summary>
        public const double LeastValleyKm2 = 0.1;

        /// <summary>Forest density (0 to 1, as in the game's forest map) of a fully watered riverside.</summary>
        public const double FullForest = 0.8;

        /// <summary>Blocks beside the channel left without trees, so trunks do not stand in the water.</summary>
        public const double ClearBank = 1.5;

        /// <summary>Share of a river's strip (see <see cref="ReachFor"/>) that floods keep wet enough for willows.</summary>
        public const double WatersideShare = 0.5;

        /// <summary>Height above the river's water, in blocks, from which the ground is too dry for willows.</summary>
        public const double WatersideHeight = 5;

        /// <summary>Width of a river's strip on each side, in blocks from the channel's edge, for the river's half width.</summary>
        public static double ReachFor(double halfWidth)
        {
            return Math.Min(MaxReach / 1.3, 16 + 2.2 * Math.Pow(Math.Max(0, 2 * halfWidth), 0.8));
        }

        /// <summary>
        /// How much a river waters a column, 0 to 1, from the column's distance beyond the channel's edge and its height
        /// above the water, both in blocks. The strip's edge wanders with noise.
        /// </summary>
        public static double RiverShare(int seed, double x, double z, double fromEdge, double aboveWater, double halfWidth)
        {
            if (fromEdge < 0 || fromEdge >= MaxReach || aboveWater >= DryHeight)
            {
                return 0;
            }

            double reach = ReachFor(halfWidth) * (0.7 + 0.6 * ValueNoise.Sample(seed + 1701, x, z, 70));
            double across = 1 - Smooth((fromEdge - 0.45 * reach) / (0.55 * reach));
            double up = 1 - Smooth((aboveWater - WetHeight) / (DryHeight - WetHeight));
            return across * up;
        }

        /// <summary>
        /// How close to the water a spot beside a river stands for its trees: 1 at the channel's edge and level with the
        /// water, 0 on the drier ground behind and above.
        /// </summary>
        /// <param name="fromEdge">Distance beyond the channel's edge, in blocks.</param>
        /// <param name="aboveWater">Height above the river's water, in blocks.</param>
        /// <param name="halfWidth">Half the river's width, in blocks.</param>
        public static double Waterside(double fromEdge, double aboveWater, double halfWidth)
        {
            double across = 1 - Smooth(fromEdge / (WatersideShare * ReachFor(halfWidth)));
            double up = 1 - Smooth((aboveWater - 1) / (WatersideHeight - 1));
            return across * up;
        }

        /// <summary>
        /// How much a valley's own groundwater waters its floor, 0 to 1: more the more land drains through the valley, on
        /// the floor only.
        /// </summary>
        /// <param name="distance">Distance from the valley's stream line, in blocks.</param>
        /// <param name="areaKm2">Land draining through the valley there, in km².</param>
        /// <param name="aboveFloor">Height above the valley's floor, in blocks.</param>
        public static double ValleyShare(double distance, double areaKm2, double aboveFloor)
        {
            if (areaKm2 <= LeastValleyKm2)
            {
                return 0;
            }

            double strength = 0.75 * Smooth(Math.Log10(areaKm2 / LeastValleyKm2) / 1.5);
            double reach = Math.Min(90, 12 + 10 * Math.Sqrt(areaKm2));
            double across = 1 - Smooth((distance - 0.4 * reach) / (0.6 * reach));
            double up = 1 - Smooth((aboveFloor - 1.5) / 4);
            return strength * across * up;
        }

        /// <summary>
        /// Chance that a spot tried for a tree gets one the game would not have grown, so that the riverside ends up as
        /// dense as its water lets it: none where the game's own forest is as dense already.
        /// </summary>
        /// <param name="share">How watered the spot is, 0 to 1.</param>
        /// <param name="forest">The game's forest density there, 0 to 1.</param>
        /// <param name="gameTries">
        /// Tries the game makes on a chunk at this rain, as a share of its full number (see <see cref="GameTries"/>).
        /// </param>
        public static double ExtraTrees(double share, double forest, double gameTries)
        {
            double wanted = FullForest * Math.Clamp(share, 0, 1);
            return Math.Max(0, wanted * wanted - gameTries * forest * forest);
        }

        /// <summary>
        /// Share of its usual number of tree tries the game makes on dry or hot land: it thins forests there. Follows
        /// GenVegetationAndPatches.genTrees (1.22.7 and 1.23.0-pre4).
        /// </summary>
        /// <param name="rain">Rain at the ground, 0 to 1.</param>
        /// <param name="warmth">The climate map's temperature value at sea level, 0 to 1.</param>
        public static double GameTries(double rain, double warmth)
        {
            double dry = 1 - rain;
            double thinned = 1 - Math.Clamp(2 * (dry - 0.5 + 1.5 * Math.Max(warmth - 0.6, 0)), 0, 0.8);
            return thinned * (1 + 3 * Math.Max(0, rain - 0.75));
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
