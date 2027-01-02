using System;
using RealisticRivers.Landscape;
using RealisticRivers.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// The game's climate and forest maps over one chunk column, read between the chunk's corners the way the game's
    /// vegetation step (GenVegetationAndPatches) reads them.
    /// </summary>
    public readonly struct ChunkClimate
    {
        private const float ChunkSize = 32f;

        private readonly int[] climate;
        private readonly int[] forest;
        private readonly int seaLevel;
        private readonly double lift;

        private ChunkClimate(int[] climate, int[] forest, int seaLevel, double lift)
        {
            this.lift = lift;
            this.climate = climate;
            this.forest = forest;
            this.seaLevel = seaLevel;
        }

        /// <summary>False where the region has no climate map; nothing is grown there.</summary>
        public bool Found => climate != null;

        /// <param name="land">The mod's own land the chunk stands on, or null on the game's.</param>
        public static ChunkClimate Read(ICoreServerAPI api, IMapChunk mapChunk, int chunkX, int chunkZ, SimulatedLand land)
        {
            int regionSize = api.WorldManager.RegionSize;
            return new ChunkClimate(
                Corners(mapChunk.MapRegion?.ClimateMap, chunkX, chunkZ, regionSize),
                Corners(mapChunk.MapRegion?.ForestMap, chunkX, chunkZ, regionSize),
                api.World.SeaLevel,
                land?.ClimateLift((chunkX + 0.5) * ChunkSize, (chunkZ + 0.5) * ChunkSize) ?? 0);
        }

        /// <summary>A region map's values at a chunk's corners (top left, top right, bottom left, bottom right), or null without the map.</summary>
        public static int[] Corners(IntDataMap2D map, int chunkX, int chunkZ, int regionSize)
        {
            if (map?.Data == null || map.Data.Length == 0)
            {
                return null;
            }

            int chunksPerRegion = regionSize / (int)ChunkSize;
            float step = (float)map.InnerSize / chunksPerRegion;
            int localX = chunkX % chunksPerRegion;
            int localZ = chunkZ % chunksPerRegion;
            return new[]
            {
                map.GetUnpaddedInt((int)(localX * step), (int)(localZ * step)),
                map.GetUnpaddedInt((int)(localX * step + step), (int)(localZ * step)),
                map.GetUnpaddedInt((int)(localX * step), (int)(localZ * step + step)),
                map.GetUnpaddedInt((int)(localX * step + step), (int)(localZ * step + step)),
            };
        }

        /// <summary>The climate at a column of the chunk with its ground at a height.</summary>
        public Spot At(int localX, int localZ, int y)
        {
            int colour = GameMath.BiLerpRgbColor(localX / ChunkSize, localZ / ChunkSize, climate[0], climate[1], climate[2], climate[3]);
            int warmth = (colour >> 16) & 0xFF;
            int rain = (colour >> 8) & 0xFF;
            float trees = forest == null ? 0 : GameMath.BiLerp(forest[0], forest[1], forest[2], forest[3], localX / ChunkSize, localZ / ChunkSize) / 255f;
            return new Spot
            {
                Temperature = Climate.GetScaledAdjustedTemperatureFloat(warmth, y - seaLevel),
                Rain = Climate.GetRainFall(rain, y) / 255.0,
                Warmth = warmth / 255.0,
                Forest = GameMath.Clamp(trees, 0f, 1f),
                Dryness = Aridity.Dryness(rain + lift * PlainsClimate.RainPerBlock, Climate.GetScaledAdjustedTemperatureFloat(warmth, (int)Math.Round(lift))),
            };
        }

        /// <summary>The climate at one column.</summary>
        public struct Spot
        {
            /// <summary>Mean temperature at the ground, in °C.</summary>
            public double Temperature;

            /// <summary>Rain at the ground, 0 to 1.</summary>
            public double Rain;

            /// <summary>The climate map's temperature value at sea level, 0 to 1.</summary>
            public double Warmth;

            /// <summary>The game's forest density, 0 to 1.</summary>
            public double Forest;

            /// <summary>How dry the country is, 0 to 1 (see <see cref="Aridity.Dryness"/>).</summary>
            public double Dryness;
        }
    }
}
