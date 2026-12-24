namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Which of the game's trees and shrubs stand along rivers, by the temperature and rain at the ground. The river waters
    /// them, so most need no rain of their own; the rain only tells apart the hot riversides of dry savanna and of
    /// rainforest.
    /// </summary>
    /// <remarks>
    /// The game has no willows, poplars or cottonwoods, the usual riverside trees, so its nearest kinds stand in for them:
    /// birches in cool country, river birch, oak and walnut (floodplain trees in life) in mild country, cypress and acacia
    /// in warm dry country, kapok in the wet tropics. Weights are chosen for the game.
    /// </remarks>
    public static class RiversideTrees
    {
        private static readonly Kind[] Kinds =
        {
            new Kind("larch", 40, -14, 2),
            new Kind("silverbirch", 100, -5, 12),
            new Kind("riverbirch", 100, 5, 24),
            new Kind("englishoak", 35, 4, 21),
            new Kind("walnut", 10, 8, 24),
            new Kind("greenspirecypress", 40, 13, 27, 0, 0.45),
            new Kind("acacia", 100, 20, 42, 0, 0.75),
            new Kind("kapok", 70, 24, 42, 0.62, 1),
            new Kind("dwarfbirch", 60, -14, 9, 0, 1, true),
            new Kind("pricklymoses", 45, 20, 42, 0, 0.65, true),
        };

        /// <summary>One tree or shrub that grows beside rivers.</summary>
        public sealed class Kind
        {
            public Kind(string code, double weight, double coldest, double warmest, double driest = 0, double wettest = 1, bool shrub = false)
            {
                Code = code;
                Weight = weight;
                Coldest = coldest;
                Warmest = warmest;
                Driest = driest;
                Wettest = wettest;
                Shrub = shrub;
            }

            /// <summary>The game's tree generator (worldgen/treegen).</summary>
            public string Code { get; }

            public double Weight { get; }

            /// <summary>Lowest mean temperature it grows at, in °C.</summary>
            public double Coldest { get; }

            /// <summary>Highest mean temperature it grows at, in °C.</summary>
            public double Warmest { get; }

            /// <summary>Least rain it is found at, 0 to 1.</summary>
            public double Driest { get; }

            /// <summary>Most rain it is found at, 0 to 1.</summary>
            public double Wettest { get; }

            public bool Shrub { get; }

            /// <summary>How well a place suits it: its weight at its middle temperature, falling to 0 at its limits.</summary>
            public double Suits(double temperature, double rain)
            {
                if (rain < Driest || rain > Wettest)
                {
                    return 0;
                }

                double off = (temperature - (Coldest + Warmest) / 2) / ((Warmest - Coldest) / 2);
                return off * off >= 1 ? 0 : Weight * (1 - off * off);
            }
        }

        /// <summary>
        /// The tree for a place, or null where none grows (too cold).
        /// </summary>
        /// <param name="temperature">Mean temperature at the ground, in °C.</param>
        /// <param name="rain">Rain at the ground, 0 to 1.</param>
        /// <param name="roll">A random number from 0 up to 1.</param>
        /// <param name="shrubsOnly">Pick among the shrubs alone.</param>
        public static Kind Pick(double temperature, double rain, double roll, bool shrubsOnly = false)
        {
            double total = 0;
            foreach (Kind kind in Kinds)
            {
                total += shrubsOnly && !kind.Shrub ? 0 : kind.Suits(temperature, rain);
            }

            double left = roll * total;
            foreach (Kind kind in Kinds)
            {
                double suits = shrubsOnly && !kind.Shrub ? 0 : kind.Suits(temperature, rain);
                if (suits > 0 && left < suits)
                {
                    return kind;
                }

                left -= suits;
            }

            return null;
        }
    }
}
