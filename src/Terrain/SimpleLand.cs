using System;
using RealisticRivers.Core;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// The first draft of the mod's own land: rolling hills and broad uplands from seeded noise, pushed under the sea
    /// where the game's ocean map says ocean. It only exists to prove that the rest of the game's world generation
    /// (rock strata, soil, climate, caves, ores, structures) works on land the mod shapes; the landscape simulation
    /// replaces it later.
    /// </summary>
    public sealed class SimpleLand
    {
        /// <summary>Wavelength of the broad uplands, in blocks, at landform scale 1.</summary>
        private const double UplandWavelength = 3072;

        /// <summary>Wavelength of the hills, in blocks, at landform scale 1.</summary>
        private const double HillWavelength = 640;

        /// <summary>Wavelength of the small rises on the hills, in blocks, at landform scale 1.</summary>
        private const double RiseWavelength = 128;

        /// <summary>How many blocks of depth one block of the game's ocean value pushes the land down, as in the game.</summary>
        private const double OceanDepthPerUnit = 1.0;

        /// <summary>Deepest sea floor, as a share of the sea level's height above the world's floor.</summary>
        private const double DeepestFloorShare = 0.4;

        private readonly int seed;
        private readonly double horizontalScale;
        private readonly double verticalScale;
        private readonly int seaLevel;
        private readonly int mapSizeY;

        /// <param name="seed">World seed.</param>
        /// <param name="landformScale">The world's landform scale setting; wider land features at higher values.</param>
        /// <param name="seaLevel">Sea level, in blocks.</param>
        /// <param name="mapSizeY">World height, in blocks.</param>
        public SimpleLand(int seed, double landformScale, int seaLevel, int mapSizeY)
        {
            this.seed = seed;
            horizontalScale = Math.Clamp(landformScale, 0.2, 5);
            verticalScale = mapSizeY / 256.0;
            this.seaLevel = seaLevel;
            this.mapSizeY = mapSizeY;
        }

        /// <summary>World seed the land is made from.</summary>
        public int Seed => seed;

        /// <summary>
        /// Ground height of a column (the top solid block), in blocks.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="oceanBlocks">The game's ocean value at the column, scaled to blocks as the game scales it.</param>
        /// <param name="upheaval">The game's upheaval value at the column (geologic activity), 0 or more.</param>
        public int HeightAt(int x, int z, double oceanBlocks, double upheaval)
        {
            double upland = ValueNoise.Sample(seed + 101, x, z, UplandWavelength * horizontalScale);
            double hills = ValueNoise.Sample(seed + 202, x, z, HillWavelength * horizontalScale);
            double rises = ValueNoise.Sample(seed + 303, x, z, RiseWavelength * horizontalScale);
            double lift = ValueNoise.Sample(seed + 404, x, z, HillWavelength * horizontalScale);

            // Uplands rise steeply only where the broad noise is high, so most land stays low and some becomes hill country.
            double above = 3 + 55 * upland * upland * upland + 16 * hills + 4 * rises + 0.25 * upheaval * lift;
            double ground = seaLevel + above * verticalScale - OceanDepthPerUnit * oceanBlocks;
            return (int)Math.Clamp(Math.Round(ground), seaLevel * DeepestFloorShare, mapSizeY - 10);
        }
    }
}
