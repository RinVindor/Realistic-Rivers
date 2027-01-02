using System;
using RealisticRivers.Landscape;
using Vintagestory.ServerMods;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// The game's climate map with the height of the mod's plains taken back out (see <see cref="PlainsClimate"/>), so the
    /// game's soil, plants, animals, weather and seasons there follow the climate the world's settings ask for. Wraps the
    /// generator <c>GenMaps</c> uses for the region maps, and only that one: the mod's own land is shaped by the climate at
    /// sea level, and reading the land to make that climate would go round in a circle. Safe to call from several threads
    /// if the wrapped generator is.
    /// </summary>
    public sealed class PlainsClimateLayer : MapLayerBase
    {
        private readonly MapLayerBase inner;
        private readonly Func<double, double, double> lift;

        /// <param name="lift">Blocks of height made up for at a block position.</param>
        public PlainsClimateLayer(long seed, MapLayerBase inner, Func<double, double, double> lift)
            : base(seed)
        {
            this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
            this.lift = lift ?? throw new ArgumentNullException(nameof(lift));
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
                    values[i] = PlainsClimate.Lifted(values[i], lift((double)(xCoord + x) * scale, (double)(zCoord + z) * scale));
                }
            }

            return values;
        }
    }
}
