using System;
using System.Collections.Generic;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// How well the geology of a place (<see cref="RockLayers.Geology"/>) suits each ore, as a factor on how much of it
    /// there is: 1 for as much as the game gives, up to <see cref="Richest"/> where the ore belongs, down to
    /// <see cref="Poorest"/> where it does not, so no ore is ever ruled out. Only for the game's own ores; ores of other
    /// mods keep the game's amounts everywhere.
    /// </summary>
    /// <remarks>
    /// Which ores go with which setting follows Robb, "Introduction to Ore-Forming Processes", 2005, ch. 1 to 6: copper,
    /// silver and mercury over volcanic arcs; tin, bismuth and gold with the granites and shear zones of mountain cores;
    /// lead and zinc in folded limestone at the feet of ranges and in rifts; iron, chromium, nickel and diamonds in old
    /// shields; coal in the basins beside ranges, hardest where folding cooked it; salt, borax and copper in rifts;
    /// phosphate on shelves. The factors are chosen for play, not taken from the source.
    /// </remarks>
    public static class OreGround
    {
        /// <summary>Highest factor given.</summary>
        public const double Richest = 3;

        /// <summary>Lowest factor given.</summary>
        public const double Poorest = 0.3;

        /// <summary>What an ore's place is worth in each setting.</summary>
        private readonly struct Taste
        {
            internal Taste(double core, double flank, double rift, double oceanic, double shield, double cover, double coastal, double arc, double pluton, double plume)
            {
                Core = core;
                Flank = flank;
                Rift = rift;
                Oceanic = oceanic;
                Shield = shield;
                Cover = cover;
                Coastal = coastal;
                Arc = arc;
                Pluton = pluton;
                Plume = plume;
            }

            internal double Core { get; }
            internal double Flank { get; }
            internal double Rift { get; }
            internal double Oceanic { get; }
            internal double Shield { get; }
            internal double Cover { get; }
            internal double Coastal { get; }
            internal double Arc { get; }
            internal double Pluton { get; }
            internal double Plume { get; }
        }

        /// <summary>By the code of the game's ore map (its deposit files).</summary>
        private static readonly Dictionary<string, Taste> Tastes = new Dictionary<string, Taste>(StringComparer.Ordinal)
        {
            // Columns: core, flank, rift, oceanic, shield, cover, coastal; then volcanic arc, pluton, plume.
            ["nativecopper"] = new Taste(0.9, 0.8, 1.8, 1.0, 0.9, 0.8, 0.7, 2.6, 1.2, 1.4),
            ["malachite"] = new Taste(1.0, 1.5, 1.8, 0.8, 0.6, 1.0, 0.7, 2.4, 1.4, 1.0),
            ["gold"] = new Taste(2.6, 1.0, 0.4, 0.6, 1.9, 0.4, 0.4, 1.8, 1.5, 0.6),
            ["silver"] = new Taste(1.4, 1.6, 0.9, 0.6, 0.7, 0.8, 0.5, 2.6, 1.4, 0.8),
            ["cassiterite"] = new Taste(2.5, 1.1, 0.6, 0.5, 1.1, 0.6, 0.5, 1.3, 3.0, 0.5),
            ["bismuthinite"] = new Taste(2.1, 1.1, 0.6, 0.5, 1.0, 0.7, 0.5, 1.6, 2.8, 0.5),
            ["galena"] = new Taste(0.8, 2.2, 1.5, 0.4, 0.6, 1.3, 0.6, 1.2, 1.2, 0.5),
            ["sphalerite"] = new Taste(0.8, 2.2, 1.6, 0.7, 0.7, 1.2, 0.6, 1.3, 1.1, 0.6),
            ["limonite"] = new Taste(0.7, 0.9, 1.2, 0.9, 1.0, 1.0, 1.6, 0.8, 0.8, 1.0),
            ["hematite"] = new Taste(0.8, 1.0, 0.8, 0.7, 2.1, 1.0, 0.8, 0.8, 0.8, 0.8),
            ["magnetite"] = new Taste(1.1, 1.0, 0.8, 1.0, 1.8, 0.8, 0.6, 1.8, 1.4, 1.0),
            ["chromite"] = new Taste(1.3, 0.5, 0.7, 1.7, 2.0, 0.7, 0.4, 0.6, 0.5, 1.2),
            ["ilmenite"] = new Taste(0.9, 0.6, 1.1, 1.3, 2.1, 0.8, 0.8, 0.6, 0.7, 1.3),
            ["pentlandite"] = new Taste(0.9, 0.6, 1.1, 1.5, 2.2, 0.8, 0.4, 0.7, 0.6, 1.5),
            ["rhodochrosite"] = new Taste(0.8, 1.4, 0.9, 0.9, 0.8, 1.2, 1.2, 1.8, 1.0, 0.8),
            ["lignite"] = new Taste(0.3, 0.6, 1.9, 0.4, 0.4, 1.0, 2.0, 0.4, 0.3, 0.3),
            ["bituminouscoal"] = new Taste(0.5, 2.1, 1.2, 0.3, 0.4, 1.4, 0.8, 0.4, 0.4, 0.3),
            ["anthracite"] = new Taste(1.2, 2.6, 0.5, 0.3, 0.4, 0.7, 0.4, 0.4, 1.0, 0.3),
            ["diamond"] = new Taste(0.4, 0.4, 0.4, 0.3, 2.4, 2.0, 0.6, 0.3, 0.5, 0.6),
            ["emerald"] = new Taste(2.2, 1.8, 0.5, 0.5, 1.1, 0.7, 0.4, 0.8, 1.6, 0.6),
            ["peridot"] = new Taste(1.2, 0.5, 1.3, 2.0, 1.1, 0.8, 0.5, 0.7, 0.5, 2.0),
            ["cinnabar"] = new Taste(0.9, 1.2, 1.2, 0.9, 0.5, 0.6, 0.5, 2.4, 0.9, 2.0),
            ["sulfur"] = new Taste(0.4, 0.8, 1.7, 1.0, 0.4, 1.0, 1.3, 2.4, 0.6, 2.2),
            ["borax"] = new Taste(0.3, 0.6, 2.6, 0.4, 0.4, 0.9, 0.9, 1.4, 0.4, 1.0),
            ["kernite"] = new Taste(0.3, 0.6, 2.6, 0.4, 0.4, 0.9, 0.9, 1.4, 0.4, 1.0),
            ["halite"] = new Taste(0.3, 0.8, 2.4, 0.4, 0.4, 1.5, 1.5, 0.4, 0.3, 0.3),
            ["fluorite"] = new Taste(0.9, 1.6, 1.7, 0.4, 0.6, 1.2, 0.6, 1.0, 1.6, 0.8),
            ["graphite"] = new Taste(2.2, 1.4, 0.6, 0.5, 1.5, 0.8, 0.4, 0.7, 0.9, 0.5),
            ["lapis"] = new Taste(2.0, 1.8, 0.6, 0.5, 0.6, 0.7, 0.4, 1.0, 1.8, 0.5),
            ["phosphorite"] = new Taste(0.3, 1.2, 0.7, 1.0, 0.4, 1.4, 2.2, 0.4, 0.4, 0.5),
            ["alum"] = new Taste(0.5, 1.0, 1.3, 0.8, 0.5, 1.0, 1.0, 1.8, 0.7, 1.4),
        };

        /// <summary>The ores this knows, by the code of the game's ore map.</summary>
        public static IReadOnlyCollection<string> Ores => Tastes.Keys;

        /// <summary>The factor on how much of an ore there is, <see cref="Poorest"/> to <see cref="Richest"/>; 1 for ores this does not know.</summary>
        /// <param name="ore">Code of the ore's map.</param>
        /// <param name="g">The geology of the place.</param>
        public static double FactorAt(string ore, in RockLayers.Geology g)
        {
            if (ore == null || !Tastes.TryGetValue(ore, out Taste taste))
            {
                return 1;
            }

            double shield = g.Craton * g.Shield;
            double cover = g.Craton - shield + g.Plain;
            double sum = g.Core + g.Flank + g.Rift + g.Oceanic + shield + cover + g.Coastal;
            double factor = sum <= 0 ? 1 : (g.Core * taste.Core + g.Flank * taste.Flank + g.Rift * taste.Rift + g.Oceanic * taste.Oceanic
                + shield * taste.Shield + cover * taste.Cover + g.Coastal * taste.Coastal) / sum;

            // What volcanoes and granite bring up lies over whatever was there.
            factor += (taste.Plume - factor) * Math.Sqrt(Math.Clamp(Math.Max(g.Plume, g.RiftVolcanism), 0, 1));
            factor += (taste.Arc - factor) * Math.Sqrt(Math.Clamp(g.Arc, 0, 1));
            factor += (taste.Pluton - factor) * Math.Clamp(g.Pluton, 0, 1) * (1 - g.Oceanic);
            return Math.Clamp(factor, Poorest, Richest);
        }

        /// <summary>
        /// An ore map value (0 to 255) changed by a factor. Where an ore does not belong its patches fade; where it does
        /// they are richer, and the patches of a second map join in, since the game's map is empty in most places and
        /// a factor alone would leave it so.
        /// </summary>
        /// <param name="value">The game's value.</param>
        /// <param name="second">The value of a second map of the same ore, laid elsewhere.</param>
        /// <param name="factor">The factor (<see cref="FactorAt"/>).</param>
        public static int Adjust(int value, int second, double factor)
        {
            if (factor <= 1)
            {
                return (int)Math.Round(value * factor);
            }

            double joined = Math.Max(value, second * Math.Min(1, factor - 1));
            return (int)Math.Min(255, Math.Round(joined * (1 + 0.25 * (factor - 1))));
        }
    }
}
