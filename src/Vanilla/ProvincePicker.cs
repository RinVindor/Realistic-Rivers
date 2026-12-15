using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// Picks geologic provinces like vanilla <c>MapLayerGeoProvince.GenLayer</c> and
    /// <c>NoiseGeoProvince.GetProvinceIndexAt</c> (1.22.7 and 1.23.0-pre4), with its own random state.
    /// </summary>
    public sealed class ProvincePicker
    {
        private readonly GeologicProvinces provinces;
        private readonly VanillaPositionRandom random;
        private readonly NormalizedSimplexNoise wobbleX;
        private readonly NormalizedSimplexNoise wobbleZ;
        private readonly float wobbleIntensity;
        private readonly int weightSum;

        /// <param name="layerSeed">The seed vanilla gives MapLayerGeoProvince (world seed + 8).</param>
        public ProvincePicker(long layerSeed, VanillaWorldgenSettings settings)
        {
            provinces = settings.Provinces;
            random = new VanillaPositionRandom(layerSeed);
            const int wobbleOctaves = 4;
            float wobbleScale = 1.5f * TerraGenConfig.geoProvMapScale;
            const float wobblePersistence = 0.9f;
            wobbleIntensity = TerraGenConfig.geoProvMapScale * 1.5f;
            wobbleX = NormalizedSimplexNoise.FromDefaultOctaves(wobbleOctaves, 0.4f / wobbleScale, wobblePersistence, layerSeed + 2);
            wobbleZ = NormalizedSimplexNoise.FromDefaultOctaves(wobbleOctaves, 0.4f / wobbleScale, wobblePersistence, layerSeed + 1231296);
            foreach (GeologicProvinceVariant variant in provinces.Variants)
            {
                weightSum += variant.Weight;
            }
        }

        /// <summary>Province indices for a window of province-map cells (one cell per 64 blocks).</summary>
        public int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            int[] indices = new int[sizeX * sizeZ];
            for (int dx = 0; dx < sizeX; dx++)
            {
                for (int dz = 0; dz < sizeZ; dz++)
                {
                    int offsetX = (int)(wobbleIntensity * wobbleX.Noise(xCoord + dx, zCoord + dz));
                    int offsetZ = (int)(wobbleIntensity * wobbleZ.Noise(xCoord + dx, zCoord + dz));
                    int provinceX = (xCoord + dx + offsetX) / TerraGenConfig.geoProvMapScale;
                    int provinceZ = (zCoord + dz + offsetZ) / TerraGenConfig.geoProvMapScale;
                    indices[dz * sizeX + dx] = ProvinceIndexAt(provinceX, provinceZ);
                }
            }

            return indices;
        }

        private int ProvinceIndexAt(int provinceX, int provinceZ)
        {
            random.InitPositionSeed(provinceX, provinceZ);
            int pick = random.NextInt(weightSum);
            GeologicProvinceVariant[] variants = provinces.Variants;
            for (int i = 0; i < variants.Length; i++)
            {
                pick -= variants[i].Weight;
                if (pick <= 0)
                {
                    return variants[i].Index;
                }
            }

            return variants[variants.Length - 1].Index;
        }
    }
}
