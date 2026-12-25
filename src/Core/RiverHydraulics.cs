using System;

namespace RealisticRivers.Core
{
    /// <summary>River size from drainage area, 1 block = 1 metre.</summary>
    /// <remarks>
    /// Channels are sized as full (bankfull) channels, not for the water of an average day. What counts is that width and
    /// depth fit measured channels of the same basin; the flow in between is only a step on the way. Checked against 55
    /// gauged streams in Pennsylvania and Maryland (Chaplin (2005), USGS Scientific Investigations Report 2005-5147:
    /// bankfull width 14.65 A^0.449 and mean depth 0.875 A^0.330, in feet, for A in square miles). At 10, 100 and 500 km²
    /// they are 8, 23 and 47 m wide and 0.4, 0.9 and 1.5 m deep on average; here 10, 22 and 39 m and 0.6, 1.1 and 1.7 m.
    /// </remarks>
    public static class RiverHydraulics
    {
        /// <summary>
        /// The flow in m³/s a channel is sized by, from drainage area in km².
        /// Source: Génevaux, Galin, Guérin, Peytavie and Beneš (2013), "Terrain Generation Using Procedural Models
        /// Based on Hydrology", ACM Transactions on Graphics 32(4): Q = 0.42 A^0.69. They call it the mean flow, but for the
        /// small basins of a game world it lies between a real river's mean flow and its bankfull flow: 10 m³/s at 100 km²,
        /// where a rainy country's streams carry 1 to 2 on average and about 29 when full (Chaplin (2005), see the class).
        /// <see cref="Width"/>'s own coefficient makes up for the difference.
        /// </summary>
        public static double Discharge(double drainageAreaKm2)
        {
            return drainageAreaKm2 <= 0 ? 0 : 0.42 * Math.Pow(drainageAreaKm2, 0.69);
        }

        /// <summary>
        /// Bankfull width in metres from discharge.
        /// Source: exponent 0.5 from Leopold and Maddock (1953), USGS Professional Paper 252. The coefficient 7 is not
        /// in the source; it was fitted so a Thames-sized basin gives about 55 m and a Rhine-sized basin about 300 m.
        /// </summary>
        public static double Width(double discharge)
        {
            return 7.0 * Math.Sqrt(Math.Max(0, discharge));
        }

        /// <summary>
        /// Mean depth in metres from discharge.
        /// Source: exponent 0.4 from Leopold and Maddock (1953), USGS Professional Paper 252. The coefficient 0.27 is
        /// not in the source; it was fitted to the lower Rhine (about 6 m deep at about 2,300 m³/s).
        /// </summary>
        public static double Depth(double discharge)
        {
            return 0.27 * Math.Pow(Math.Max(0, discharge), 0.4);
        }

        /// <summary>
        /// How many times <see cref="Depth"/> the deepest point of a full channel lies below the water, in worlds with
        /// deep water. <see cref="Depth"/> is the mean depth at <see cref="Discharge"/>, but a channel is cut to hold its
        /// bankfull flow, about 3 times that at 100 km² (which gives 3^0.4, about 1.55 times the depth, by the same
        /// exponent), and the half-ellipse the channel is carved as (<see cref="ChannelShape.BedTop"/>) has a mean depth of
        /// pi/4 of its deepest point. 1.55 x 4/pi is about 2. Checked against regional bankfull curves: about 1.1 m mean
        /// bankfull depth at 100 km² (Dunne and Leopold (1978), "Water in Environmental Planning", fig. 16-18), where this
        /// gives a 1.4 m deepest point and a 1.1 m mean.
        /// </summary>
        public const double BankfullDepthGain = 2;

        /// <summary>
        /// Deepest point of a channel below its water, in whole blocks, at least 1: the mean depth at <see cref="Discharge"/>, or,
        /// in worlds with deep water, the full channel's (see <see cref="BankfullDepthGain"/>).
        /// </summary>
        /// <param name="scale">The world's depth multiplier (see <c>WorldRiverSettings.DepthScale</c>), 1 for real-world depths.</param>
        public static int ChannelDepth(double discharge, bool bankfull, double scale = 1)
        {
            return Math.Max(1, (int)Math.Round(Depth(discharge) * (bankfull ? BankfullDepthGain : 1) * scale));
        }

        /// <summary>
        /// How many times deeper than in a straight reach the bed is scoured in a bend whose centre-line radius is
        /// <paramref name="radiusOverWidth"/> channel widths, at least 1.
        /// Source: Thorne (1997), in "Applied Fluvial Geomorphology for River Engineering and Management", maximum bend
        /// depth over mean crossing depth, D_max / D_mean = 2.07 - 0.19 ln(R_c / W - 2), from bends of rivers in the UK
        /// and the USA with R_c / W above 2. <see cref="ChannelDepth"/> is already the deepest point of the half-ellipse
        /// channel, pi/4 of which is its mean, so the factor over it is pi/4 of Thorne's ratio. Not in the source: radii
        /// tighter than 2.2 widths are read as 2.2 (the formula grows without bound towards 2).
        /// </summary>
        public static double BendDepthFactor(double radiusOverWidth)
        {
            double ratio = 2.07 - 0.19 * Math.Log(Math.Max(radiusOverWidth, 2.2) - 2);
            return Math.Max(1, Math.PI / 4 * ratio);
        }

        /// <summary>
        /// <see cref="ChannelDepth"/> scaled by <paramref name="factor"/> (from <see cref="BendDepthFactor"/>), in whole
        /// blocks, at least 1.
        /// </summary>
        /// <param name="scale">The world's depth multiplier, 1 for real-world depths.</param>
        /// <param name="least">Least depth in blocks before the factor and the multiplier (see <see cref="FullDepth"/>), 0 for none.</param>
        public static int ChannelDepth(double discharge, bool bankfull, double factor, double scale, double least = 0)
        {
            double depth = Math.Max(least, Depth(discharge) * (bankfull ? BankfullDepthGain : 1));
            return Math.Max(1, (int)Math.Round(depth * Math.Max(1, factor) * scale));
        }

        /// <summary>
        /// Least depth in blocks of a river <paramref name="width"/> blocks wide, before rounding, in worlds with fuller
        /// rivers. Not in a source, chosen for play: at true scale nearly every river that fits on a map is a single block
        /// deep, which reads as a puddle whatever its width. The square root gives 2 blocks from about 5.5 wide, 3 from
        /// about 15, 4 from 29 and 5 from 48, and meets the real-world depth at about 300 wide.
        /// </summary>
        public static double FullDepth(double width)
        {
            return 0.65 * Math.Sqrt(Math.Max(0, width));
        }

        /// <summary>
        /// Most times deeper than its ordinary reaches a river runs where rock walls squeeze it narrower (see
        /// <see cref="GorgeFactor"/>). Source: in bedrock canyons the flow plunges into scoured pools; Venditti et al.
        /// (2014), "Flow in bedrock canyons", Nature 513, 534-537, measured pools in the Fraser River's canyons about 3 to
        /// 4 times the depth of the reaches between; the Congo's lower canyon is over 200 m deep, some 10 times its
        /// alluvial reaches (Jackson et al. (2009), "Three-dimensional flow structure and bed morphology in large
        /// elongate meander loops"; Oberg et al. (2009), Congo flow measurements). 4 is used: the largest rivers a game
        /// world holds are far smaller than the Congo.
        /// </summary>
        public const double MaxGorgeFactor = 4;

        /// <summary>
        /// How many times deeper, and narrower, a channel of natural width <paramref name="naturalWidth"/> runs where
        /// rock walls leave it only <paramref name="confinedWidth"/>: the same flow through a narrower section, its
        /// cross-section kept (width times depth), between 1 and <see cref="MaxGorgeFactor"/>.
        /// </summary>
        public static double GorgeFactor(double naturalWidth, double confinedWidth)
        {
            return confinedWidth <= 0 ? MaxGorgeFactor : Math.Clamp(naturalWidth / confinedWidth, 1, MaxGorgeFactor);
        }

        /// <summary>
        /// Roughness of a natural channel with some stones and weeds.
        /// Source: Chow (1959), Open-Channel Hydraulics, table 5-6: natural streams, clean and winding, n = 0.033 to
        /// 0.045; 0.035 is used.
        /// </summary>
        public const double ManningRoughness = 0.035;

        /// <summary>Gentlest water surface slope used for speed; flatter reaches are treated as this.</summary>
        public const double MinSlope = 0.0002;

        /// <summary>
        /// Mean flow speed in m/s from depth (as the hydraulic radius of a wide channel) and water surface slope.
        /// Source: Manning's equation, v = R^(2/3) S^(1/2) / n (Manning 1891; in Chow 1959, section 5-6).
        /// </summary>
        public static double Velocity(double depth, double slope)
        {
            return Math.Pow(Math.Max(0.1, depth), 2.0 / 3.0) * Math.Sqrt(Math.Max(MinSlope, slope)) / ManningRoughness;
        }
    }
}
