using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// What grows on a sandy coast, in belts from the water inland: nothing where the waves run up, a few pioneer tufts of
    /// dune grass at the top of the beach, thick dune grass on the dunes that it holds in place, and behind them grass
    /// mixed with low heath and wind-bent scrub. Cliff tops facing the sea carry the same heath. The belts start later and
    /// stay thinner in dry country, and none grow where it is too cold.
    /// </summary>
    /// <remarks>
    /// Coastal belts from pioneer grass to dune grass to scrub, repeated on coasts around the world with different
    /// species: Doing (1985), "Coastal fore-dune zonation and succession in various parts of the world", Vegetatio 61,
    /// 65-75; grass building and holding the first dunes: Hesp (2002), "Foredunes and blowouts: initiation, geomorphology
    /// and dynamics", Geomorphology 48, 245-268. Densities are chosen for the game, not taken from the sources.
    /// </remarks>
    public static class CoastPlants
    {
        /// <summary>Coldest mean temperature, in °C, dune grass grows at.</summary>
        public const double ColdestGrass = -6;

        /// <summary>Height above the water's top, in blocks, below which the waves keep sand bare.</summary>
        public const double WaveReach = 1.6;

        /// <summary>The same on a barrier island, which stands lower altogether: its whole crest can lie a block above the water.</summary>
        public const double BarrierWaveReach = 0.6;

        /// <summary>How far inland of a cliff's edge its heath reaches, in blocks.</summary>
        public const double CliffTopReach = 45;

        /// <summary>What a coast column carries.</summary>
        public enum Plant : byte
        {
            None,

            /// <summary>A low tuft of dune grass.</summary>
            ShortGrass,

            /// <summary>A full-grown tuft of dune grass.</summary>
            TallGrass,

            /// <summary>Low heath: heather or gorse in cool country.</summary>
            Heath,

            /// <summary>A place for a low, wind-bent shrub.</summary>
            Scrub,
        }

        /// <summary>Where a column stands on its coast.</summary>
        public struct Spot
        {
            /// <summary>Blocks inland of the wave-smoothed water line.</summary>
            public double Inland;

            /// <summary>Height above the water's top, in blocks.</summary>
            public double AboveWater;

            /// <summary>Width of the bare beach, in blocks (see <see cref="Shores.BeachWidth"/>).</summary>
            public double BeachWidth;

            /// <summary>Width of the belt of dunes behind it, in blocks (see <see cref="Shores.DuneWidth"/>).</summary>
            public double DuneWidth;

            /// <summary>Whether the column is part of a barrier island or bar, which has the sea on both sides.</summary>
            public bool Barrier;

            /// <summary>Mean temperature at the ground, in °C.</summary>
            public double Temperature;

            /// <summary>How dry the country is, 0 to 1 (see <see cref="Aridity.Dryness"/>).</summary>
            public double Dryness;
        }

        /// <summary>The plant on a sandy coast column.</summary>
        public static Plant OnSand(int seed, int x, int z, Spot spot)
        {
            if (spot.Temperature < ColdestGrass || spot.AboveWater < (spot.Barrier ? BarrierWaveReach : WaveReach))
            {
                return Plant.None;
            }

            // Tufts gather in clumps, with bare hollows between them where the wind blows the sand out.
            double clumps = Smooth((0.65 * ValueNoise.Sample(seed + 1721, x, z, 9) + 0.35 * ValueNoise.Sample(seed + 1722, x, z, 34) - 0.3) / 0.35);
            double grass;
            double woody = 0;
            if (spot.Barrier)
            {
                // Low and narrow: grass holds the crest, nothing woody stands the salt.
                grass = 0.5 * Smooth((spot.AboveWater - BarrierWaveReach) / 1.2);
            }
            else
            {
                double beach = 0.75 * spot.BeachWidth;
                double belt = Math.Max(8, spot.DuneWidth);
                double pioneer = 0.12 * Smooth((spot.Inland - beach) / (0.25 * spot.BeachWidth));
                double dune = 0.7 * Smooth((spot.Inland - spot.BeachWidth) / (0.3 * belt));
                double behind = Smooth((spot.Inland - spot.BeachWidth - 0.6 * belt) / (0.5 * belt));
                grass = Math.Max(pioneer, dune) * (1 - 0.35 * behind);
                woody = 0.16 * behind;
            }

            double thinned = (1 - 0.65 * spot.Dryness) * Smooth((spot.Temperature - ColdestGrass) / 5);
            double roll = ValueNoise.Hash(seed + 1723, x, z);
            double chance = grass * clumps * thinned;
            if (roll < chance)
            {
                // Tufts stand highest in the middle of a clump, where the most sand gathers.
                return ValueNoise.Hash(seed + 1724, x, z) < 0.25 + 0.6 * clumps * Math.Min(1, 1.4 * grass) ? Plant.TallGrass : Plant.ShortGrass;
            }

            return Woody(seed, x, z, woody * thinned, 1 - roll);
        }

        /// <summary>The plant on the soil of a cliff top, by its distance in blocks from the cliff's edge.</summary>
        public static Plant OnCliffTop(int seed, int x, int z, double fromEdge, double temperature, double dryness)
        {
            if (fromEdge < 0 || fromEdge > CliffTopReach || temperature < ColdestGrass)
            {
                return Plant.None;
            }

            double patches = Smooth((ValueNoise.Sample(seed + 1731, x, z, 16) - 0.42) / 0.25);
            double inland = 1 - Smooth((fromEdge - 0.4 * CliffTopReach) / (0.6 * CliffTopReach));
            return Woody(seed, x, z, 0.4 * patches * inland * (1 - 0.8 * dryness), 1 - ValueNoise.Hash(seed + 1723, x, z));
        }

        /// <summary>Heath for most of a chance, a shrub now and then.</summary>
        private static Plant Woody(int seed, int x, int z, double chance, double roll)
        {
            if (roll >= chance)
            {
                return Plant.None;
            }

            return ValueNoise.Hash(seed + 1725, x, z) < 0.08 ? Plant.Scrub : Plant.Heath;
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
