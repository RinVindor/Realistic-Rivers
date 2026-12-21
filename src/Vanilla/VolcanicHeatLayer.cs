using System;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Vintagestory.ServerMods;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// The game's climate map with its geologic activity raised on and around the mod's volcanoes. The game keeps a
    /// geologic activity value in the lowest byte of each climate map cell: random noise, made more or less often high
    /// by the world's geologic activity setting. Its cave generator puts a hot spring only where that value is above
    /// half, and its trickles of lava and hot water in caves follow it too. Here each value is the game's own or the
    /// heat of the volcanoes there (<see cref="Volcanoes.HeatAt"/>), whichever is higher, so hot springs and lava gather
    /// at volcanoes and stay as rare elsewhere as the setting makes them; temperature and rain (the upper bytes) are the
    /// game's. Wraps the generator <c>GenMaps</c> uses for the region maps; safe to call from several threads.
    /// </summary>
    public sealed class VolcanicHeatLayer : MapLayerBase
    {
        /// <summary>The geologic activity value at full heat; the game makes hot springs above 128.</summary>
        public const int HotValue = 230;

        /// <summary>
        /// Below this the game's caves get no lava floor (it lays lava up to y = activity x 16 / 128 and lights the layer
        /// at y 11) and no hot spring (above 128).
        /// </summary>
        public const int LavaValue = 88;

        private readonly MapLayerBase inner;
        private readonly Volcanoes volcanoes;
        private readonly int seed;
        private readonly bool lavaCore;
        private readonly bool ventOnly;

        /// <param name="lavaCore">
        /// Keep values from <see cref="LavaValue"/> up to the volcanoes' middles (<see cref="Volcanoes.CoreHeatAt"/>);
        /// around them the heat stays just below (see <see cref="Planner.WorldRiverSettings.VolcanoLavaCore"/>).
        /// </param>
        /// <param name="ventOnly">
        /// With <paramref name="lavaCore"/>, only the vent (<see cref="Volcanoes.VentHeatAt"/>) instead of the whole
        /// middle (see <see cref="Planner.WorldRiverSettings.VolcanoVentLava"/>).
        /// </param>
        public VolcanicHeatLayer(long seed, MapLayerBase inner, Volcanoes volcanoes, bool lavaCore = false, bool ventOnly = false)
            : base(seed)
        {
            this.lavaCore = lavaCore;
            this.ventOnly = ventOnly;
            this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
            this.volcanoes = volcanoes ?? throw new ArgumentNullException(nameof(volcanoes));
            this.seed = (int)seed;
        }

        /// <summary>The game's climate generator this layer wraps.</summary>
        public MapLayerBase Inner => inner;

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            int[] values = inner.GenLayer(xCoord, zCoord, sizeX, sizeZ);
            int scale = TerraGenConfig.climateMapScale;
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    double bx = (xCoord + x + 0.5) * scale;
                    double bz = (zCoord + z + 0.5) * scale;
                    double heat = volcanoes.HeatAt(bx, bz);
                    if (heat <= 0)
                    {
                        continue;
                    }

                    // A little patchy, so not every cell over a volcano is equally hot.
                    double patchy = 0.8 + 0.2 * ValueNoise.Sample(seed + 59, bx, bz, 4 * scale);
                    int hot = (int)Math.Round(HotValue * heat * patchy);
                    if (lavaCore)
                    {
                        // Lava and hot springs only under the volcano's middle; the ground around stays warm.
                        int core = (int)Math.Round(HotValue * (ventOnly ? volcanoes.VentHeatAt(bx, bz) : volcanoes.CoreHeatAt(bx, bz)) * patchy);
                        hot = Math.Max(Math.Min(hot, LavaValue - 1), core >= LavaValue ? core : 0);
                    }
                    int i = z * sizeX + x;
                    if (hot > (values[i] & 0xFF))
                    {
                        values[i] = (values[i] & ~0xFF) | Math.Min(255, hot);
                    }
                }
            }

            return values;
        }
    }
}
