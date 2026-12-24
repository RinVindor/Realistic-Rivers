using System;
using RealisticRivers.Landscape;
using Vintagestory.ServerMods;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// The game's climate map with its rain made to follow the land (<see cref="Rainfall"/>). The game's own rain is random
    /// for every 512 blocks, whatever the land; here the wind, the ranges and the distance from the sea decide it, with a
    /// share of the game's noise left on top. Everything that reads the climate map (the game's soil, grass, forests,
    /// crops, weather and dry sea shores, and the planner's river sizes) follows. Temperature and geologic activity (the
    /// other bytes) are the game's. Wraps the generator <c>GenMaps</c> uses for the region maps and the planner's copies of
    /// it; safe to call from several threads if the wrapped generator is.
    /// </summary>
    public sealed class LandRainLayer : MapLayerBase
    {
        private readonly MapLayerBase inner;
        private readonly Rainfall rainfall;

        public LandRainLayer(long seed, MapLayerBase inner, Rainfall rainfall)
            : base(seed)
        {
            this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
            this.rainfall = rainfall ?? throw new ArgumentNullException(nameof(rainfall));
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            int[] values = inner.GenLayer(xCoord, zCoord, sizeX, sizeZ);
            int scale = TerraGenConfig.climateMapScale;
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    int i = z * sizeX + x;
                    int rain = rainfall.LocalRain((double)(xCoord + x) * scale, (double)(zCoord + z) * scale, (values[i] >> 8) & 0xFF);
                    values[i] = (values[i] & ~0xFF00) | (rain << 8);
                }
            }

            return values;
        }
    }
}
