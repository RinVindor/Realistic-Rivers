using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Sand dunes of dry land's sand seas (ergs), per block column. Wind blows sand up a dune's gentle windward side and
    /// it slides down the steep lee face (the slip face, at sand's angle of repose), so dunes are asymmetric and their
    /// shape follows how much sand there is and how the wind blows:
    /// <list type="bullet">
    /// <item>Little sand and one wind: barchans, lone crescents with their horns pointing downwind.</item>
    /// <item>More sand: the crescents join into barchanoid and then transverse ridges across the wind, with wavy crests.</item>
    /// <item>Winds from two directions: long linear (seif) dunes running along the wind, with sharp crests, sometimes
    /// joining in Y-junctions.</item>
    /// </list>
    /// Every world has one prevailing wind; its direction bends gently from place to place, and how settled it is (one
    /// wind or two) changes over tens of kilometres. Between dunes lies a thin sheet of sand.
    /// </summary>
    /// <remarks>
    /// Dune types by sand supply and wind variability: Wasson and Hyde (1983), "Factors determining desert dune type",
    /// Nature 304, 337-339; barchan shape and the slip face at the angle of repose (about 33°): Bagnold (1941), The Physics
    /// of Blown Sand and Desert Dunes; linear dunes under bimodal winds: Tsoar (1983), Sedimentology 30, 567-578. Sizes
    /// and spacings are scaled down to game distances and tuned on previews, not taken from the sources.
    /// </remarks>
    public sealed class Dunes
    {
        /// <summary>Slope of a dune's slip face, rise over run (sand's angle of repose is about 33°).</summary>
        public const double SlipSlope = 0.65;

        /// <summary>Tallest dune, in world blocks of a world 256 high, where sand is plentiful.</summary>
        public const double MaxHeight = 13;

        /// <summary>Spacing of transverse ridges, in blocks, for the tallest dunes; smaller dunes stand closer.</summary>
        public const double RidgeSpacing = 150;

        /// <summary>Spacing of linear dunes, in blocks.</summary>
        public const double LinearSpacing = 260;

        /// <summary>Side of the squares that each hold at most one barchan, in blocks.</summary>
        public const double BarchanCell = 110;

        /// <summary>Sand supply below which dunes are lone barchans, and above which they join into ridges.</summary>
        public const double RidgeSupply = 0.45;

        /// <summary>Supply below which no sand lies at all.</summary>
        public const double SheetSupply = 0.08;

        /// <summary>Length scale, in blocks, over which the wind's direction bends.</summary>
        public const double WindBendWavelength = 3200;

        /// <summary>Length scale, in blocks, of how settled the wind is (one direction or two).</summary>
        public const double RegimeWavelength = 22000;

        private readonly int seed;
        private readonly double scale;
        private readonly double windX;
        private readonly double windZ;

        /// <summary>What dunes do to a column.</summary>
        public struct Column
        {
            /// <summary>Sand piled on the ground, in world blocks.</summary>
            public double Raise;

            /// <summary>Whether the column's top is sand (a dune or the sheet between them).</summary>
            public bool Sand;
        }

        /// <param name="seed">World seed: sets the prevailing wind.</param>
        /// <param name="verticalScale">World height / 256: dunes are taller in taller worlds, as the land is.</param>
        public Dunes(int seed, double verticalScale)
        {
            this.seed = seed;
            scale = verticalScale <= 0 ? 1 : verticalScale;
            (windX, windZ) = PrevailingWind(seed);
        }

        /// <summary>
        /// Direction the world's prevailing wind blows towards, as a unit vector (x, z): the wind that piles the dunes and
        /// brings the rain (see <see cref="Rainfall"/>).
        /// </summary>
        public static (double X, double Z) PrevailingWind(int seed)
        {
            double angle = 2 * Math.PI * ValueNoise.Hash(seed + 1501, 3, 5);
            return (Math.Cos(angle), Math.Sin(angle));
        }

        /// <summary>Direction the prevailing wind blows towards, as a unit vector (x, z).</summary>
        public (double X, double Z) Wind => (windX, windZ);

        /// <summary>
        /// The dunes at a column.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="supply">How much sand there is, 0 (none) to 1 (a full sand sea); the caller sets it from the land.</param>
        public Column At(double x, double z, double supply)
        {
            if (supply < SheetSupply)
            {
                return default;
            }

            // Along-wind (u, downwind positive) and across-wind (v) coordinates, bent by smooth noise so crests curve and
            // the wind's direction changes slowly over the land without folding the pattern.
            double bendU = 2 * (ValueNoise.Sample(seed + 1503, x, z, WindBendWavelength) - 0.5) * 360;
            double bendV = 2 * (ValueNoise.Sample(seed + 1505, x, z, WindBendWavelength) - 0.5) * 360;
            double u = x * windX + z * windZ + bendU;
            double v = -x * windZ + z * windX + bendV;

            double height = scale * MaxHeight * (0.55 + 0.45 * ValueNoise.Sample(seed + 1507, x, z, 7000)) * Math.Min(1, supply / 0.8);
            double regime = Smooth((ValueNoise.Sample(seed + 1509, x, z, RegimeWavelength) - 0.55) / 0.15);
            double raise = 0;
            if (regime < 1)
            {
                double ridges = supply >= RidgeSupply - 0.15 ? Transverse(u, v, height, supply) : 0;
                double barchans = supply <= RidgeSupply + 0.15 ? Barchans(u, v, height) : 0;
                double join = Smooth((supply - (RidgeSupply - 0.15)) / 0.3);
                raise += (1 - regime) * (join * ridges + (1 - join) * barchans);
            }

            if (regime > 0)
            {
                raise += regime * Linear(u, v, height * 1.25, supply);
            }

            return new Column { Raise = Math.Min(raise, scale * MaxHeight), Sand = true };
        }

        /// <summary>Ridges across the wind: a long gentle windward slope up to a crest, then the slip face down.</summary>
        private double Transverse(double u, double v, double height, double supply)
        {
            // One spacing everywhere: the phase is read along the whole world's width, so a spacing that changed from
            // place to place would crowd the ridges together far from the world's origin.
            double spacing = RidgeSpacing;

            // Crests wave along their length, and break into crescents (barchanoid ridges) where sand is thinner.
            double wave = 0.35 * spacing * 2 * (ValueNoise.Sample(seed + 1511, v, u * 0.05, spacing * 1.3) - 0.5);
            double s = (u + wave) / spacing;
            double phase = s - Math.Floor(s);
            double crest = height * Crest(phase, height, spacing);
            double along = ValueNoise.Sample(seed + 1513, v, Math.Floor(s) * 97, spacing * 1.8);
            double gaps = Smooth((along - (0.75 - 0.6 * supply)) / 0.25);
            return crest * (0.35 + 0.65 * gaps);
        }

        /// <summary>A dune's profile along the wind at a phase within its spacing (0 at the windward foot, the crest near 1).</summary>
        private static double Crest(double phase, double height, double spacing)
        {
            double lee = Math.Clamp(height / SlipSlope / spacing, 0.04, 0.4);
            double top = 1 - lee;
            if (phase < top)
            {
                double w = phase / top;
                return w * w * (3 - 2 * w) * (0.3 + 0.7 * w);
            }

            double l = (phase - top) / lee;
            return Math.Max(0, 1 - l);
        }

        /// <summary>Lone crescents, horns downwind, one or none in each square of <see cref="BarchanCell"/> (in wind coordinates).</summary>
        private double Barchans(double u, double v, double height)
        {
            int cu = (int)Math.Floor(u / BarchanCell);
            int cv = (int)Math.Floor(v / BarchanCell);
            double best = 0;
            for (int du = -1; du <= 1; du++)
            {
                for (int dv = -1; dv <= 1; dv++)
                {
                    int iu = cu + du;
                    int iv = cv + dv;
                    if (ValueNoise.Hash(seed + 1515, iu, iv) > 0.55)
                    {
                        continue;
                    }

                    double centreU = (iu + 0.25 + 0.5 * ValueNoise.Hash(seed + 1517, iu, iv)) * BarchanCell;
                    double centreV = (iv + 0.25 + 0.5 * ValueNoise.Hash(seed + 1519, iu, iv)) * BarchanCell;
                    double size = 0.45 + 0.55 * ValueNoise.Hash(seed + 1521, iu, iv);
                    best = Math.Max(best, Barchan(u - centreU, v - centreV, height * size, 34 * size + 10));
                }
            }

            return best;
        }

        /// <summary>One barchan: crest bowed downwind into two horns, windward slope behind it, slip face in front.</summary>
        /// <param name="du">Downwind offset from the dune's centre, in blocks.</param>
        /// <param name="dv">Across-wind offset, in blocks.</param>
        /// <param name="height">Crest height.</param>
        /// <param name="halfWidth">Half the dune's width across the wind, horn tip to horn tip.</param>
        public static double Barchan(double du, double dv, double height, double halfWidth)
        {
            double q = dv / halfWidth;
            if (Math.Abs(q) >= 1)
            {
                return 0;
            }

            double across = 1 - q * q;
            double crestHeight = height * Math.Pow(across, 0.8);
            double crestU = 0.75 * halfWidth * q * q;
            double rel = du - crestU;
            double windward = 1.3 * halfWidth * (0.4 + 0.6 * across);
            if (rel < 0)
            {
                double w = Math.Clamp(1 + rel / windward, 0, 1);
                return crestHeight * w * w * (3 - 2 * w);
            }

            return Math.Max(0, crestHeight - rel * SlipSlope);
        }

        /// <summary>Linear dunes along the wind: sharp-crested ridges, evenly spaced across it, now and then forking.</summary>
        private double Linear(double u, double v, double height, double supply)
        {
            double wander = 0.25 * LinearSpacing * 2 * (ValueNoise.Sample(seed + 1523, u * 0.15, v, LinearSpacing * 1.5) - 0.5);
            double s = (v + wander) / LinearSpacing;
            double phase = s - Math.Floor(s);
            double ridge = 1 - Math.Abs(2 * phase - 1);
            double profile = Math.Pow(ridge, 1.8);

            // Each ridge fades in and out along its length, so some end and others fork from their neighbours.
            double along = ValueNoise.Sample(seed + 1525, u, Math.Floor(s) * 131, LinearSpacing * 6);
            double keep = Smooth((along - (0.5 - 0.4 * supply)) / 0.3);
            return height * profile * (0.3 + 0.7 * keep);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
