using System;
using System.Collections.Generic;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land with <see cref="WorldRiverSettings.PlateStrata"/>, makes each ore commoner where the geology
    /// suits it and rarer where it does not (<see cref="OreGround"/>), by changing the ore maps the game draws for each
    /// new map region. The game's deposit step and its prospecting pick both read those maps, so readings stay true.
    /// Deposits without a map (surface copper, clay, flint) stay as the game makes them.
    /// </summary>
    public class PlateOreSystem : ModSystem
    {
        /// <summary>How far off, in map regions, the second map of each ore is taken from: a multiple of 3, as the game draws some ores one and a half times as coarse.</summary>
        private const int SecondMapRegions = 6000;

        /// <summary>Ore map cells between two readings of the geology.</summary>
        private const int CellsPerSquare = 2;

        private ICoreServerAPI sapi;
        private PlateRockSystem rock;
        private bool failed;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After the game's deposit step (0.2), which draws the ore maps.</summary>
        public override double ExecuteOrder()
        {
            return 0.21;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.MapRegionGeneration(OnMapRegionGen, "standard");
        }

        private void OnMapRegionGen(IMapRegion mapRegion, int regionX, int regionZ, ITreeAttribute chunkGenParams = null)
        {
            rock ??= sapi.ModLoader.GetModSystem<PlateRockSystem>();
            RockLayers layers = rock?.Layers;
            if (layers == null || mapRegion.OreMaps == null)
            {
                return;
            }

            try
            {
                Change(layers, mapRegion, regionX, regionZ);
            }
            catch (Exception e)
            {
                if (!failed)
                {
                    failed = true;
                    sapi.Logger.Error("[realisticrivers] Fitting the ores to the geology failed; the game's amounts stay in region {0}, {1} and perhaps others. {2}", regionX, regionZ, e);
                }
            }
        }

        private void Change(RockLayers layers, IMapRegion mapRegion, int regionX, int regionZ)
        {
            Dictionary<string, MapLayerBase> generators = Generators();
            int regionSize = sapi.WorldManager.RegionSize;
            int scale = TerraGenConfig.oreMapScale;
            int inner = regionSize / scale;
            RockLayers.Geology[] geology = null;
            int across = inner / CellsPerSquare + 2;
            foreach (KeyValuePair<string, MapLayerBase> ore in generators)
            {
                if (!mapRegion.OreMaps.TryGetValue(ore.Key, out IntDataMap2D map) || map?.Data == null || map.Size > inner + 1)
                {
                    continue;
                }

                geology ??= Read(layers, regionX * regionSize, regionZ * regionSize, across, scale * CellsPerSquare);
                int size = map.Size;
                int[] second = ore.Value.GenLayer((regionX + SecondMapRegions) * inner, (regionZ + SecondMapRegions) * inner, size, size);
                for (int z = 0; z < size; z++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int i = z * size + x;
                        double factor = OreGround.FactorAt(ore.Key, geology[z / CellsPerSquare * across + x / CellsPerSquare]);
                        int value = OreGround.Adjust(map.Data[i] & 0xFF, second[i] & 0xFF, factor);

                        // The upper bytes are the game's own; a cell with no ore is 0 altogether, as the game leaves it.
                        int upper = (map.Data[i] != 0 ? map.Data[i] : second[i]) & ~0xFF;
                        map.Data[i] = value == 0 ? 0 : upper | value;
                    }
                }
            }
        }

        private static RockLayers.Geology[] Read(RockLayers layers, int minX, int minZ, int across, int step)
        {
            var read = new RockLayers.Geology[across * across];
            for (int i = 0; i < read.Length; i++)
            {
                read[i] = layers.GeologyAt(minX + i % across * step, minZ + i / across * step);
            }

            return read;
        }

        /// <summary>The game's generator of each ore map this knows the ore of, by the map's code.</summary>
        private Dictionary<string, MapLayerBase> Generators()
        {
            var found = new Dictionary<string, MapLayerBase>();
            void Add(DepositVariant[] deposits)
            {
                foreach (DepositVariant deposit in deposits ?? Array.Empty<DepositVariant>())
                {
                    if (deposit.OreMapLayer != null && deposit.Code != null && System.Linq.Enumerable.Contains(OreGround.Ores, deposit.Code))
                    {
                        found.TryAdd(deposit.Code, deposit.OreMapLayer);
                    }

                    Add(deposit.ChildDeposits);
                }
            }

            Add(sapi.ModLoader.GetModSystem<GenDeposits>()?.Deposits);
            return found;
        }
    }
}
