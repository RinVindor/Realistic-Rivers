using System;
using RealisticRivers.Landscape;
using Vintagestory.ServerMods;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// The game's ocean map made from the plates (<see cref="Continents"/>) instead of the game's ocean noise: it takes
    /// the place of the generator <c>GenMaps.GetOceanMapGen</c> builds, in the game's own region maps and in the
    /// planner's copies of them, so the terrain filler, the planner and the game's later steps that read the ocean map
    /// all see the same sea. Values are the game's (0 land to 255 deep sea, one per <see cref="Continents.OceanCell"/>
    /// blocks); the plates' sea is already smooth, so the game's blur is not applied. Holds no state and is safe to call
    /// from several threads.
    /// </summary>
    public sealed class PlateOceanLayer : MapLayerBase
    {
        private readonly Continents continents;

        public PlateOceanLayer(long seed, Continents continents)
            : base(seed)
        {
            this.continents = continents ?? throw new ArgumentNullException(nameof(continents));
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            var values = new int[sizeX * sizeZ];
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    values[z * sizeX + x] = continents.OceanValueAt((double)(xCoord + x) * Continents.OceanCell, (double)(zCoord + z) * Continents.OceanCell);
                }
            }

            return values;
        }
    }
}
