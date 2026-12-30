using System;
using System.Linq;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Which of the game's trees and shrubs stand along rivers, by the temperature and rain at the ground. The river waters
    /// them, so most need no rain of their own; the rain only tells apart the hot riversides of dry savanna and of
    /// rainforest. In worlds with <see cref="Planner.WorldRiverSettings.TreesByWater"/> the kinds also stand in order from
    /// the water: willow at its edge, river birch there and behind, oak and walnut on the drier ground above.
    /// </summary>
    /// <remarks>
    /// Game 1.23 has black willow; 1.22 has no willow, and neither has poplars or cottonwoods, so the nearest kinds stand in
    /// for them: birches in cool country, river birch, oak and walnut (floodplain trees in life) in mild country, cypress
    /// and acacia in warm dry country, kapok in the wet tropics. Black willow grows from Manitoba and Maine to Texas and
    /// northern Florida, on banks, bars and in swamps, where the ground never dries (NC State Extension, "Salix nigra").
    /// Willow and river birch stand floods and are the first on point bars, while walnut does best on the terraces above
    /// (Iowa State University Extension, "Management of Floodplain Forests"). Weights are chosen for the game.
    /// </remarks>
    public static class RiversideTrees
    {
        private static readonly Kind[] Kinds =
        {
            new Kind("larch", 40, -14, 2),
            new Kind("silverbirch", 100, -5, 12),
            new Kind("riverbirch", 100, 5, 24),
            new Kind("englishoak", 35, 4, 21, atWater: 0.2),
            new Kind("walnut", 10, 8, 24, atWater: 0.05),
            new Kind("greenspirecypress", 40, 13, 27, 0, 0.45),
            new Kind("acacia", 100, 20, 42, 0, 0.75),
            new Kind("kapok", 70, 24, 42, 0.62, 1),
            new Kind("dwarfbirch", 60, -14, 9, 0, 1, true),
            new Kind("pricklymoses", 45, 20, 42, 0, 0.65, true),
        };

        private static readonly Kind[] KindsWithWillow = Kinds.Append(new Kind(WillowCode, 150, WillowColdest, WillowWarmest, atDry: 0)).ToArray();

        /// <summary>The game's black willow, which only grows by the water; games before 1.23 do not have it.</summary>
        public const string WillowCode = "willow";

        /// <summary>Lowest mean temperature black willow grows at, in °C: about that of Manitoba.</summary>
        public const double WillowColdest = 1;

        /// <summary>Highest mean temperature black willow grows at, in °C: about that of southern Texas.</summary>
        public const double WillowWarmest = 23;

        /// <summary>One tree or shrub that grows beside rivers.</summary>
        public sealed class Kind
        {
            public Kind(string code, double weight, double coldest, double warmest, double driest = 0, double wettest = 1, bool shrub = false, double atWater = 1, double atDry = 1)
            {
                Code = code;
                Weight = weight;
                Coldest = coldest;
                Warmest = warmest;
                Driest = driest;
                Wettest = wettest;
                Shrub = shrub;
                AtWater = atWater;
                AtDry = atDry;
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

            /// <summary>Share of its weight it has at the water's edge, where floods reach it.</summary>
            public double AtWater { get; }

            /// <summary>Share of its weight it has on the riverside's drier ground.</summary>
            public double AtDry { get; }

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
            return Pick(Kinds, kind => shrubsOnly && !kind.Shrub ? 0 : kind.Suits(temperature, rain), roll);
        }

        /// <summary>The tree for a place by how near the water it stands too, or null where none grows (too cold).</summary>
        /// <param name="temperature">Mean temperature at the ground, in °C.</param>
        /// <param name="rain">Rain at the ground, 0 to 1.</param>
        /// <param name="roll">A random number from 0 up to 1.</param>
        /// <param name="waterside">1 at the water's edge to 0 on drier ground (see <see cref="Riverside.Waterside"/>).</param>
        /// <param name="willows">Whether this version of the game has black willow.</param>
        public static Kind PickByWater(double temperature, double rain, double roll, double waterside, bool willows)
        {
            return Pick(willows ? KindsWithWillow : Kinds, kind => kind.Suits(temperature, rain) * (kind.AtDry + (kind.AtWater - kind.AtDry) * waterside), roll);
        }

        private static Kind Pick(Kind[] kinds, Func<Kind, double> suitsHere, double roll)
        {
            double total = 0;
            foreach (Kind kind in kinds)
            {
                total += suitsHere(kind);
            }

            double left = roll * total;
            foreach (Kind kind in kinds)
            {
                double suits = suitsHere(kind);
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
