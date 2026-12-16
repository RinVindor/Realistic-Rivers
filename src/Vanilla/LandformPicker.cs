using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// Picks the landform of a landform-map cell the same way vanilla <c>MapLayerLandforms.GenLayer</c> and
    /// <c>NoiseLandforms.GetLandformIndexAt</c> do (1.22.7 and 1.23.0-pre4). Vanilla writes scratch weights into the
    /// shared landform definitions while picking, so calling it from another thread could disturb vanilla's own
    /// terrain; this copy keeps its scratch weights to itself.
    /// </summary>
    public sealed class LandformPicker
    {
        private readonly LandformsWorldProperty landforms;
        private readonly NoiseClimate climateNoise;
        private readonly VanillaPositionRandom random;
        private readonly NormalizedSimplexNoise wobbleX;
        private readonly NormalizedSimplexNoise wobbleZ;
        private readonly float wobbleIntensity;
        private readonly float scale;
        private readonly double[] weightScratch;

        /// <param name="layerSeed">The seed vanilla gives MapLayerLandforms (world seed + 16).</param>
        public LandformPicker(long layerSeed, NoiseClimate climateNoise, VanillaWorldgenSettings settings)
        {
            landforms = settings.Landforms;
            this.climateNoise = climateNoise;
            random = new VanillaPositionRandom(layerSeed);

            float noiseScale = TerraGenConfig.landformMapScale * settings.LandformScale;
            noiseScale *= System.Math.Max(1f, settings.MapSizeY / 256f);
            scale = noiseScale;

            const int wobbleOctaves = 2;
            float wobbleScale = 2f * TerraGenConfig.landformMapScale;
            const float wobblePersistence = 0.9f;
            wobbleIntensity = TerraGenConfig.landformMapScale * 1.5f;
            wobbleX = NormalizedSimplexNoise.FromDefaultOctaves(wobbleOctaves, 1f / wobbleScale, wobblePersistence, layerSeed + 2);
            wobbleZ = NormalizedSimplexNoise.FromDefaultOctaves(wobbleOctaves, 1f / wobbleScale, wobblePersistence, layerSeed + 1231296);
            weightScratch = new double[landforms.Variants.Length];
        }

        /// <summary>Landform indices for a window of landform-map cells, laid out like vanilla's region map data.</summary>
        public int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            int[] indices = new int[sizeX * sizeZ];
            for (int dx = 0; dx < sizeX; dx++)
            {
                for (int dz = 0; dz < sizeZ; dz++)
                {
                    indices[dz * sizeX + dx] = PickAt(xCoord + dx, zCoord + dz);
                }
            }

            return indices;
        }

        /// <summary>Landform index of one landform-map cell (one cell per 16 blocks).</summary>
        public int PickAt(int cellX, int cellZ)
        {
            int offsetX = (int)(wobbleIntensity * wobbleX.Noise(cellX, cellZ) * 1.2000000476837158);
            int offsetZ = (int)(wobbleIntensity * wobbleZ.Noise(cellX, cellZ) * 1.2000000476837158);
            int wobbledX = cellX + offsetX;
            int wobbledZ = cellZ + offsetZ;
            int climate = climateNoise.GetLerpedClimateAt(wobbledX / TerraGenConfig.climateMapScale, wobbledZ / TerraGenConfig.climateMapScale);
            int rain = (climate >> 8) & 0xFF;
            int temperature = Climate.GetScaledAdjustedTemperature((climate >> 16) & 0xFF, 0);
            return LandformIndexAt(wobbledX, wobbledZ, temperature, rain);
        }

        private int LandformIndexAt(int unscaledX, int unscaledZ, int temperature, int rain)
        {
            int parentX = (int)(unscaledX / scale);
            int parentZ = (int)(unscaledZ / scale);
            int parentIndex = ParentLandformIndexAt(parentX, parentZ, temperature, rain);
            LandformVariant[] mutations = landforms.Variants[parentIndex].Mutations;
            if (mutations == null || mutations.Length == 0)
            {
                return parentIndex;
            }

            random.InitPositionSeed(unscaledX / 2, unscaledZ / 2);
            float roll = random.NextInt(101) / 100f;
            foreach (LandformVariant mutation in mutations)
            {
                if (mutation.UseClimateMap && !ClimateFits(mutation, temperature, rain))
                {
                    continue;
                }

                roll -= mutation.Chance;
                if (roll <= 0f)
                {
                    return mutation.index;
                }
            }

            return parentIndex;
        }

        private int ParentLandformIndexAt(int parentX, int parentZ, int temperature, int rain)
        {
            random.InitPositionSeed(parentX, parentZ);
            LandformVariant[] variants = landforms.Variants;
            double weightSum = 0.0;
            for (int i = 0; i < variants.Length; i++)
            {
                double weight = variants[i].Weight;
                if (variants[i].UseClimateMap && !ClimateFits(variants[i], temperature, rain))
                {
                    weight = 0.0;
                }

                weightScratch[i] = weight;
                weightSum += weight;
            }

            double pick = weightSum * random.NextInt(10000) / 10000.0;
            for (int i = 0; i < variants.Length; i++)
            {
                pick -= weightScratch[i];
                if (pick <= 0.0)
                {
                    return variants[i].index;
                }
            }

            return variants[variants.Length - 1].index;
        }

        private static bool ClimateFits(LandformVariant variant, int temperature, int rain)
        {
            int rainOutside = rain - GameMath.Clamp(rain, variant.MinRain, variant.MaxRain);
            double temperatureOutside = temperature - GameMath.Clamp(temperature, variant.MinTemp, variant.MaxTemp);
            return rainOutside == 0 && temperatureOutside == 0.0;
        }
    }
}
