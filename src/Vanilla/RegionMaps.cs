using Vintagestory.API.Datastructures;
using Vintagestory.ServerMods;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// The per-region maps vanilla terrain reads (landform, ocean, upheaval, climate, geologic province and rock
    /// strata), built for one map region with the same windows and padding as vanilla <c>GenMaps.OnMapRegionGen</c>
    /// and <c>GenRockStrataNew.OnMapRegionGen</c>. Read-only once built, so one instance can be shared by threads.
    /// </summary>
    public sealed class RegionMaps
    {
        public int RegionX { get; }
        public int RegionZ { get; }

        public IntDataMap2D OceanMap { get; }
        public IntDataMap2D UpheavalMap { get; }
        public IntDataMap2D ClimateMap { get; }
        public IntDataMap2D LandformMap { get; }
        public LerpedWeightedIndex2DMap LandformLerp { get; }

        private readonly object rockLock = new object();
        private LerpedWeightedIndex2DMap provinceLerp;
        private IntDataMap2D[] strataMaps;

        public RegionMaps(WorldgenNoiseSet noise, int regionX, int regionZ)
        {
            RegionX = regionX;
            RegionZ = regionZ;
            int regionSize = noise.Settings.RegionSize;

            int oceanCells = regionSize / TerraGenConfig.oceanMapScale;
            const int oceanPadding = 5;
            OceanMap = Build(noise.OceanGen.GenLayer(regionX * oceanCells - oceanPadding, regionZ * oceanCells - oceanPadding, oceanCells + 2 * oceanPadding, oceanCells + 2 * oceanPadding), oceanCells, oceanPadding);

            // Vanilla sizes the upheaval map by the climate map scale.
            int upheavalCells = regionSize / TerraGenConfig.climateMapScale;
            const int upheavalPadding = 3;
            UpheavalMap = Build(noise.UpheavalGen.GenLayer(regionX * upheavalCells - upheavalPadding, regionZ * upheavalCells - upheavalPadding, upheavalCells + 2 * upheavalPadding, upheavalCells + 2 * upheavalPadding), upheavalCells, upheavalPadding);

            int climateCells = regionSize / TerraGenConfig.climateMapScale;
            const int climatePadding = 2;
            ClimateMap = Build(noise.ClimateGen.GenLayer(regionX * climateCells - climatePadding, regionZ * climateCells - climatePadding, climateCells + 2 * climatePadding, climateCells + 2 * climatePadding), climateCells, climatePadding);

            int landformCells = regionSize / TerraGenConfig.landformMapScale;
            int landformPadding = TerraGenConfig.landformMapPadding;
            LandformMap = Build(noise.Landforms.GenLayer(regionX * landformCells - landformPadding, regionZ * landformCells - landformPadding, landformCells + 2 * landformPadding, landformCells + 2 * landformPadding), landformCells, landformPadding);
            LandformLerp = new LerpedWeightedIndex2DMap(LandformMap.Data, LandformMap.Size, TerraGenConfig.landFormSmoothingRadius, LandformMap.TopLeftPadding, LandformMap.BottomRightPadding);
        }

        /// <summary>Geologic province weights map, built on first use.</summary>
        public LerpedWeightedIndex2DMap ProvinceLerp(WorldgenNoiseSet noise)
        {
            EnsureRockMaps(noise);
            return provinceLerp;
        }

        /// <summary>Rock strata thickness maps, one per stratum in rockstrata.json, built on first use.</summary>
        public IntDataMap2D[] StrataMaps(WorldgenNoiseSet noise)
        {
            EnsureRockMaps(noise);
            return strataMaps;
        }

        private void EnsureRockMaps(WorldgenNoiseSet noise)
        {
            lock (rockLock)
            {
                if (strataMaps != null)
                {
                    return;
                }

                int regionSize = noise.Settings.RegionSize;
                int provinceCells = regionSize / TerraGenConfig.geoProvMapScale;
                int provincePadding = TerraGenConfig.geoProvMapPadding;
                IntDataMap2D provinceMap = Build(noise.Provinces.GenLayer(RegionX * provinceCells - provincePadding, RegionZ * provinceCells - provincePadding, provinceCells + 2 * provincePadding, provinceCells + 2 * provincePadding), provinceCells, provincePadding);
                provinceLerp = new LerpedWeightedIndex2DMap(provinceMap.Data, provinceMap.Size, TerraGenConfig.geoProvSmoothingRadius, provinceMap.TopLeftPadding, provinceMap.BottomRightPadding);

                int strataCells = regionSize / TerraGenConfig.rockStrataScale;
                const int strataPadding = 2;
                var maps = new IntDataMap2D[noise.StrataNoises.Length];
                for (int i = 0; i < maps.Length; i++)
                {
                    maps[i] = Build(noise.StrataNoises[i].GenLayer(RegionX * strataCells - strataPadding, RegionZ * strataCells - strataPadding, strataCells + 2 * strataPadding, strataCells + 2 * strataPadding), strataCells, strataPadding);
                }

                strataMaps = maps;
            }
        }

        private static IntDataMap2D Build(int[] data, int innerSize, int padding)
        {
            return new IntDataMap2D
            {
                Data = data,
                Size = innerSize + 2 * padding,
                TopLeftPadding = padding,
                BottomRightPadding = padding,
            };
        }
    }
}
