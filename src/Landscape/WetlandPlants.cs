using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Which plant grows on each column of a wetland (<see cref="Wetlands"/>), and where its trees stand. A pure function
    /// of position and seed.
    /// </summary>
    /// <remarks>
    /// Which plants belong to which wetland follows Mitsch and Gosselink (2015), "Wetlands", 5th ed.: reeds and bulrushes in
    /// the shallow water of marshes with water lilies where it is deeper, sedges in fens, heath and low berry bushes on
    /// bogs, grass on salt marshes. How much of each is chosen by eye.
    /// </remarks>
    public static class WetlandPlants
    {
        /// <summary>Temperature, in °C, from which swamps grow bald cypress; colder ones grow river birch.</summary>
        public const double CypressTemperature = 13;

        /// <summary>Temperature, in °C, from which papyrus takes over from the reeds of milder climates.</summary>
        public const double PapyrusTemperature = 23;

        /// <summary>Share of a swamp's trees that are black willow, in games that have it.</summary>
        public const double WillowShare = 0.35;

        /// <summary>Spacing of the points a swamp's trees may stand at, in blocks.</summary>
        public const int SwampSpacing = 7;

        /// <summary>Spacing of the points a mangrove's trees may stand at, in blocks.</summary>
        public const int MangroveSpacing = 6;

        /// <summary>The same for the mangroves of another mod, which are about twice the size of this mod's own.</summary>
        public const int AddedMangroveSpacing = 8;

        /// <summary>Code of the red mangrove in mods that bring one (Realistic Tree Heights does).</summary>
        public const string RedMangroveCode = "redmangrove";

        /// <summary>Code of the black mangrove in mods that bring one.</summary>
        public const string BlackMangroveCode = "blackmangrove";

        /// <summary>Distance inland of the sea's edge, in blocks, up to which mangroves are nearly all red.</summary>
        public const double RedMangroveOnly = 0;

        /// <summary>Distance inland, in blocks, from which mangroves on ground out of the water are mostly black.</summary>
        public const double BlackMangroveMostly = 40;

        /// <summary>Smallest size a mangrove of another mod is grown at; 1 is its typical size.</summary>
        public const double SmallestMangrove = 0.55;

        /// <summary>Largest size a mangrove of another mod is grown at.</summary>
        public const double LargestMangrove = 1.4;

        /// <summary>Temperature at sea level, in °C, from which such mangroves reach their full size.</summary>
        public const double TallMangroveTemperature = 25;

        /// <summary>Spacing of the points a bog's few stunted trees may stand at, in blocks.</summary>
        public const int BogSpacing = 13;

        /// <summary>The plants of a wetland.</summary>
        public enum Plant : byte
        {
            None,

            /// <summary>Reeds of mild climates, in shallow water or at its edge.</summary>
            Reed,

            /// <summary>Bulrushes, in shallow water or at its edge.</summary>
            Bulrush,

            /// <summary>Papyrus, in shallow water or at its edge.</summary>
            Papyrus,

            /// <summary>Sedge on wet ground.</summary>
            Sedge,

            ShortGrass,

            Grass,

            TallGrass,

            Fern,

            TallFern,

            /// <summary>Water lilies on open water.</summary>
            Lily,

            Heather,

            Horsetail,

            Cranberry,

            Cloudberry,
        }

        /// <summary>The plant on a wetland's column, if any.</summary>
        public static Plant At(int seed, int x, int z, Wetlands.Column column)
        {
            double chance = ValueNoise.Hash(seed + 1751, x, z);
            double patch = ValueNoise.Sample(seed + 1753, x, z, 13);
            bool ground = column.Surface == Wetlands.Surface.Ground;
            switch (column.Kind)
            {
                case Wetlands.Kind.Marsh:
                    if (ground)
                    {
                        return chance < 0.7 * patch ? Plant.Sedge : chance < 0.8 ? Plant.TallGrass : chance < 0.88 ? ReedAt(seed, x, z, column.Temperature) : Plant.None;
                    }

                    return InWater(seed, x, z, column, chance, 1.7 * patch - 0.35, 0.05);

                case Wetlands.Kind.Swamp:
                    if (ground)
                    {
                        return chance < 0.22 * patch ? Plant.TallFern : chance < 0.16 ? Plant.Fern : chance < 0.5 ? Plant.Grass : chance < 0.6 ? Plant.Sedge : Plant.None;
                    }

                    return InWater(seed, x, z, column, chance, 0.9 * patch - 0.4, 0.09);

                case Wetlands.Kind.Fen:
                    if (ground)
                    {
                        return chance < 0.9 * patch ? Plant.Sedge : chance < 0.75 ? Plant.Grass : chance < 0.79 ? Plant.Horsetail : Plant.None;
                    }

                    return InWater(seed, x, z, column, chance, 1.2 * patch - 0.4, 0.02);

                case Wetlands.Kind.Bog:
                    if (!ground)
                    {
                        return Plant.None;
                    }

                    if (chance > 0.996)
                    {
                        return patch > 0.5 ? Plant.Cranberry : Plant.Cloudberry;
                    }

                    return chance < 1.6 * (patch - 0.45) ? Plant.Heather : chance < 0.4 ? Plant.ShortGrass : chance < 0.46 ? Plant.Sedge : Plant.None;

                case Wetlands.Kind.SaltMarsh:
                    if (!ground)
                    {
                        return Plant.None;
                    }

                    // Tall grass along the creeks and low cover farther from them, with bare salt pans between.
                    return patch < 0.2 ? Plant.None : chance < 0.8 ? (patch > 0.55 ? Plant.TallGrass : Plant.Grass) : chance < 0.88 ? Plant.Sedge : Plant.None;

                default:
                    return Plant.None;
            }
        }

        /// <summary>
        /// Whether a tree of the column's wetland stands there. At most one in each square of the wetland's spacing, so
        /// trees never crowd into each other.
        /// </summary>
        /// <param name="seed">The world's seed.</param>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="column">The wetland there.</param>
        /// <param name="addedMangroves">Whether mangroves are those of another mod: they stand farther apart, and off the
        /// tidal creeks, which their wide roots would close.</param>
        public static bool TreeAt(int seed, int x, int z, Wetlands.Column column, bool addedMangroves = false)
        {
            int spacing;
            double share;
            switch (column.Kind)
            {
                case Wetlands.Kind.Swamp:
                    spacing = SwampSpacing;
                    share = 0.35 + 0.5 * column.Share;
                    break;

                case Wetlands.Kind.Mangrove:
                    if (addedMangroves && column.Surface == Wetlands.Surface.DeepPool)
                    {
                        return false;
                    }

                    spacing = addedMangroves ? AddedMangroveSpacing : MangroveSpacing;
                    share = 0.4 + 0.5 * column.Share;
                    break;

                case Wetlands.Kind.Bog:
                    spacing = BogSpacing;
                    share = 0.25 - 0.18 * column.Share;
                    break;

                default:
                    return false;
            }

            int cellX = Floor(x, spacing);
            int cellZ = Floor(z, spacing);

            // One block of each square is left free, so trees of neighbouring squares never touch.
            int atX = cellX * spacing + (int)(ValueNoise.Hash(seed + 1757, cellX, cellZ) * (spacing - 1));
            int atZ = cellZ * spacing + (int)(ValueNoise.Hash(seed + 1759, cellX, cellZ) * (spacing - 1));
            return x == atX && z == atZ && ValueNoise.Hash(seed + 1761, cellX, cellZ) < share;
        }

        /// <summary>
        /// Whether a tree standing in a swamp is a black willow, where the game has it. Willows need full light and come up
        /// together, so they stand in groups between the river birch and cypress.
        /// </summary>
        public static bool WillowAt(int seed, int x, int z, double temperature)
        {
            if (temperature <= RiversideTrees.WillowColdest || temperature >= RiversideTrees.WillowWarmest)
            {
                return false;
            }

            double group = ValueNoise.Sample(seed + 1771, x, z, 45) - 0.5;
            return ValueNoise.Hash(seed + 1773, x, z) < WillowShare + 1.5 * group;
        }

        /// <summary>
        /// The kind and size of a mangrove standing at a column, for worlds with a mod that brings mangroves of its own.
        /// </summary>
        /// <remarks>
        /// Red mangroves stand on their stilt roots in the water and along the sea's edge, black mangroves on the wet
        /// ground behind them: Tomlinson (2016), "The Botany of Mangroves", 2nd ed., ch. 3. They grow smaller towards the
        /// cool edge of their range. The distances and sizes are chosen by eye.
        /// </remarks>
        /// <returns>The code of its tree generator, in the game's domain, and the size to grow it at (1 is typical).</returns>
        public static (string Code, float Size) MangroveAt(int seed, int x, int z, Wetlands.Column column)
        {
            double behind = Math.Clamp((column.Inland - RedMangroveOnly) / (BlackMangroveMostly - RedMangroveOnly), 0, 1);
            bool black = column.Surface == Wetlands.Surface.Ground && ValueNoise.Hash(seed + 1775, x, z) < 0.1 + 0.8 * behind;
            double warmth = Math.Clamp((column.Temperature - Wetlands.MangroveTemperature) / (TallMangroveTemperature - Wetlands.MangroveTemperature), 0, 1);
            double size = (SmallestMangrove + (LargestMangrove - SmallestMangrove) * ValueNoise.Hash(seed + 1777, x, z)) * (0.6 + 0.4 * warmth);
            return (black ? BlackMangroveCode : RedMangroveCode, (float)Math.Max(SmallestMangrove, size));
        }

        private static Plant InWater(int seed, int x, int z, Wetlands.Column column, double chance, double reeds, double lilies)
        {
            if (column.Surface == Wetlands.Surface.Pool && chance < reeds)
            {
                return ReedAt(seed, x, z, column.Temperature);
            }

            return column.Temperature > 4 && chance > 1 - lilies ? Plant.Lily : Plant.None;
        }

        private static Plant ReedAt(int seed, int x, int z, double temperature)
        {
            double stand = ValueNoise.Sample(seed + 1763, x, z, 40);
            if (temperature > PapyrusTemperature + 4 * (stand - 0.5))
            {
                return Plant.Papyrus;
            }

            return stand < 0.55 ? Plant.Reed : Plant.Bulrush;
        }

        private static int Floor(int value, int size)
        {
            return value >= 0 ? value / size : -((size - 1 - value) / size);
        }
    }
}
