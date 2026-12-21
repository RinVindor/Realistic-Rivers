using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Dry land on flat-lying rock wears into steps: each layer of rock is a hard cap over softer beds. The cap stands as
    /// a cliff and its top is left as a flat bench (the soft beds above it worn away); below the cliff the soft beds
    /// wear back to a scree slope that runs down to the next cap. Where streams have cut back into a plateau the steps
    /// follow the land's contours, so a plateau ends in a cliff-lined escarpment and, as it is cut up, breaks into mesas
    /// (flat-topped hills wider than they are high), buttes (narrower, about as wide as high) and lone spires, and a
    /// canyon's walls rise in a staircase of cliffs and benches. Worked per block column on the land's height in world
    /// blocks, so cliffs are sharp: the height is put through a stepped curve, flat across the lower part of each layer,
    /// then a concave scree slope, then a near-vertical cliff up to the next layer's bench. The layers are horizontal
    /// but dip gently over tens of kilometres and thicken and thin, so benches are not all at one height. The rock
    /// itself is laid in matching bands (see <see cref="RockAt"/>), so the cliff faces show the layers.
    /// </summary>
    /// <remarks>
    /// Cap rock over weaker beds giving cliffs, benches and debris slopes, retreating into mesas and buttes: Howard and
    /// Selby (2009), "Rock slopes", in Parsons and Abrahams (eds.), Geomorphology of Desert Environments, 2nd ed., ch. 8;
    /// Schmidt (1989), "Valley and slope development in the Colorado Plateau", Geomorphology 2, 25-45 (and the Grand
    /// Canyon's stepped walls of alternating cliffs and slopes). Thicknesses and shares are tuned for game heights, not
    /// taken from the sources.
    /// </remarks>
    public sealed class Mesas
    {
        /// <summary>Thinnest layer, in world blocks of a world 256 high (scaled with the world's height).</summary>
        public const double ThinLayer = 7;

        /// <summary>Thickest layer, in world blocks of a world 256 high.</summary>
        public const double ThickLayer = 13;

        /// <summary>Length scale, in blocks, of how the layers thicken and thin.</summary>
        public const double ThicknessWavelength = 9000;

        /// <summary>How far the layers dip up or down over the land, in layers, either way.</summary>
        public const double Dip = 1.6;

        /// <summary>Length scale, in blocks, of the layers' dip.</summary>
        public const double DipWavelength = 24000;

        /// <summary>Share of a layer, from its base, that wears to a flat bench (the top of the cap below).</summary>
        public const double BenchShare = 0.62;

        /// <summary>How far each bench still rises across its width, as a share of the layer.</summary>
        public const double BenchRise = 0.06;

        /// <summary>Share of a layer's height reached at the top of the scree slope, at the cliff's foot.</summary>
        public const double ScreeTop = 0.42;

        /// <summary>Share of a layer, below its top, over which the cliff rises: the less, the steeper.</summary>
        public const double CliffShare = 0.035;

        /// <summary>Most a remnant stands above the land around it, in layers (see <see cref="RemnantAt"/>).</summary>
        public const double RemnantLayers = 1.7;

        /// <summary>Length scale, in blocks, of mesas: the larger remnants.</summary>
        public const double MesaWavelength = 700;

        /// <summary>Length scale, in blocks, of buttes and spires: the smaller remnants, and the bays in mesas' edges.</summary>
        public const double ButteWavelength = 240;

        /// <summary>The rock of a band (see <see cref="RockAt"/>).</summary>
        public enum Rock
        {
            None = 0,
            Sandstone = 1,
            Claystone = 2,
            Shale = 3,
            Conglomerate = 4,
            Limestone = 5,
        }

        private readonly int seed;
        private readonly double scale;

        /// <param name="seed">World seed.</param>
        /// <param name="verticalScale">World height / 256: layers are thicker in taller worlds, as the land is.</param>
        public Mesas(int seed, double verticalScale)
        {
            this.seed = seed;
            scale = verticalScale <= 0 ? 1 : verticalScale;
        }

        /// <summary>Thickness of the layers at a block position, in world blocks.</summary>
        public double ThicknessAt(double x, double z)
        {
            return scale * (ThinLayer + (ThickLayer - ThinLayer) * ValueNoise.Sample(seed + 1411, x, z, ThicknessWavelength));
        }

        /// <summary>Height, in world blocks above sea level, of the base the layers are counted from at a block position.</summary>
        private double BaseAt(double x, double z, double thickness)
        {
            return thickness * Dip * 2 * (ValueNoise.Sample(seed + 1413, x, z, DipWavelength) - 0.5);
        }

        /// <summary>
        /// The stepped height of a column: its height in world blocks above sea level put through the layers' steps
        /// (never above it by more than a layer's cap, and joining it at every layer's top).
        /// </summary>
        public double Terrace(double height, double x, double z)
        {
            double thickness = ThicknessAt(x, z);
            double origin = BaseAt(x, z, thickness);
            double layers = (height - origin) / thickness;
            double index = Math.Floor(layers);
            double bench = BenchShareOf((long)index);
            return origin + thickness * (index + Step(layers - index, bench));
        }

        /// <summary>
        /// How far the layers that the land around has lost still stand at a block position, in world blocks: remnants
        /// of the layers above, which as the cliffs around them wear back are left as mesas, then buttes, then spires.
        /// Added to the land before it is stepped, so each remnant gets a flat cap and cliffs all round. Some stretches
        /// have many, others few.
        /// </summary>
        public double RemnantAt(double x, double z)
        {
            double field = 0.62 * ValueNoise.Sample(seed + 1431, x, z, MesaWavelength) + 0.38 * ValueNoise.Sample(seed + 1433, x, z, ButteWavelength);
            double threshold = 0.64 - 0.12 * ValueNoise.Sample(seed + 1435, x, z, 6000);
            double t = (field - threshold) / 0.16;
            if (t <= 0)
            {
                return 0;
            }

            t = Math.Min(1, t);
            return ThicknessAt(x, z) * RemnantLayers * t * t * (3 - 2 * t);
        }

        /// <summary>
        /// Where a stepped height lies in its layer, for reports and searches: 0 at the layer's base (a bench) to 1 at its
        /// top (the cliff's lip), and whether the column stands on a bench (the flat top of a cap).
        /// </summary>
        public (double Share, bool OnBench) PlaceOf(double steppedHeight, double x, double z)
        {
            double thickness = ThicknessAt(x, z);
            double layers = (steppedHeight - BaseAt(x, z, thickness)) / thickness;
            double share = layers - Math.Floor(layers);
            return (share, share <= BenchRise + 0.02);
        }

        /// <summary>The bench share of one layer: caps differ, so some benches are wide and some cliffs tall.</summary>
        private double BenchShareOf(long index)
        {
            return BenchShare + 0.16 * (ValueNoise.Hash(seed + 1415, (int)index, 7) - 0.5);
        }

        /// <summary>The step curve within one layer: share of the layer's height in, share out (0 to 1 both).</summary>
        public static double Step(double t, double bench)
        {
            double cliffFoot = 1 - CliffShare;
            if (t < bench)
            {
                return BenchRise * t / bench;
            }

            if (t < cliffFoot)
            {
                double u = (t - bench) / (cliffFoot - bench);
                return BenchRise + (ScreeTop - BenchRise) * Math.Pow(u, 1.6);
            }

            double c = (t - cliffFoot) / CliffShare;
            return ScreeTop + (1 - ScreeTop) * c;
        }

        /// <summary>
        /// The rock at a height in world blocks above sea level at a block position: the cliff-forming cap of each layer
        /// (the part of the layer's height its cliff rises through) is sandstone, now and then limestone; the softer beds
        /// below it are claystone and shale, now and then conglomerate.
        /// </summary>
        public Rock RockAt(double height, double x, double z)
        {
            double thickness = ThicknessAt(x, z);
            double layers = (height - BaseAt(x, z, thickness)) / thickness;
            long index = (long)Math.Floor(layers);
            double share = layers - index;
            double pick = ValueNoise.Hash(seed + 1417, (int)index, 11);
            if (share >= ScreeTop - 0.04)
            {
                return pick < 0.8 ? Rock.Sandstone : Rock.Limestone;
            }

            // Thin beds within the soft part, so a scree slope's face is banded too.
            double bed = Math.Floor(share * 4);
            double soft = ValueNoise.Hash(seed + 1419, (int)index, (int)bed);
            return soft < 0.45 ? Rock.Claystone : soft < 0.9 ? Rock.Shale : Rock.Conglomerate;
        }
    }
}
