using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// Predicts the rock layers vanilla <c>GenRockStrataNew.genBlockColumn</c> lays in a column (1.22.7 and
    /// 1.23.0-pre4): igneous and metamorphic strata stacked from the bottom, sedimentary strata from the surface down,
    /// each limited by the blended geologic province and thinned with height above sea level.
    /// </summary>
    public sealed class RockSampler
    {
        private const int ChunkSize = 32;
        private const int RockGroupCount = 4;

        private readonly TerrainSampler terrain;

        public RockSampler(TerrainSampler terrain)
        {
            this.terrain = terrain;
        }

        /// <summary>Block id of the rock at every y from 0 to <paramref name="surfaceY"/> in this column.</summary>
        public int[] RockColumn(WorldgenNoiseSet noise, int worldX, int worldZ, int surfaceY)
        {
            VanillaWorldgenSettings settings = terrain.Settings;
            int defaultRockId = settings.DefaultRockId;
            int[] rockByY = new int[Math.Max(1, surfaceY + 1)];
            Array.Fill(rockByY, defaultRockId);

            int regionChunks = settings.RegionSize / ChunkSize;
            int chunkX = worldX / ChunkSize;
            int chunkZ = worldZ / ChunkSize;
            int localX = worldX - chunkX * ChunkSize;
            int localZ = worldZ - chunkZ * ChunkSize;
            int chunkInRegionX = chunkX % regionChunks;
            int chunkInRegionZ = chunkZ % regionChunks;
            RegionMaps region = terrain.GetRegion(noise, chunkX / regionChunks, chunkZ / regionChunks);
            LerpedWeightedIndex2DMap provinceMap = region.ProvinceLerp(noise);
            IntDataMap2D[] strataMaps = region.StrataMaps(noise);

            GeologicProvinceVariant[] provinces = settings.Provinces.Variants;
            float provinceStep = 1f / TerraGenConfig.geoProvMapScale;
            float provinceBaseX = chunkInRegionX * provinceStep * 32f;
            float provinceBaseZ = chunkInRegionZ * provinceStep * 32f;
            float[] provinceWeights = provinceMap.WeightsAt(provinceBaseX + localX * provinceStep, provinceBaseZ + localZ * provinceStep, new float[provinces.Length]);

            float[] groupMaxThickness = new float[RockGroupCount];
            int[] groupThickness = new int[RockGroupCount];
            for (int i = 0; i < provinceWeights.Length; i++)
            {
                float weight = provinceWeights[i];
                if (weight == 0f)
                {
                    continue;
                }

                GeologicProvinceRockStrata[] groups = provinces[i].RockStrataIndexed;
                for (int groupIndex = 0; groupIndex < RockGroupCount; groupIndex++)
                {
                    groupMaxThickness[groupIndex] += groups[groupIndex].ScaledMaxThickness * weight;
                }
            }

            float distortX = (float)noise.RockDistortX.Noise(worldX, worldZ);
            float distortZ = (float)noise.RockDistortZ.Noise(worldX, worldZ);
            float thicknessMul = GameMath.Clamp((distortX + distortZ) / 30f, 0.9f, 1.1f);

            RockStratum[] strata = settings.Strata.Variants;
            int bottom = 1;
            int top = surfaceY;
            int stratumIndex = -1;
            RockStratum stratum = null;
            int group = 0;
            float remaining = 0f;
            while (bottom <= top)
            {
                if (--remaining <= 0f)
                {
                    stratumIndex++;
                    if (stratumIndex >= strata.Length || stratumIndex >= strataMaps.Length)
                    {
                        break;
                    }

                    stratum = strata[stratumIndex];
                    IntDataMap2D strataMap = strataMaps[stratumIndex];
                    float cellsPerChunk = strataMap.InnerSize / (float)regionChunks;
                    group = (int)stratum.RockGroup;
                    float groupRoom = groupMaxThickness[group] * thicknessMul - groupThickness[group];
                    float mapX = Math.Max(chunkInRegionX * cellsPerChunk + cellsPerChunk * (localX + distortX) / 32f, -1.499f);
                    float mapZ = Math.Max(chunkInRegionZ * cellsPerChunk + cellsPerChunk * (localZ + distortZ) / 32f, -1.499f);
                    remaining = Math.Min(groupRoom, strataMap.GetIntLerpedCorrectly(mapX, mapZ));
                    if (stratum.RockGroup == EnumRockGroup.Sedimentary)
                    {
                        remaining -= Math.Max(0, top - settings.SeaLevel) * 0.5f;
                    }

                    if (remaining < 2f)
                    {
                        remaining = -1f;
                        continue;
                    }

                    if (stratum.BlockId == defaultRockId)
                    {
                        int thickness = (int)remaining;
                        groupThickness[group] += thickness;
                        if (stratum.GenDir == EnumStratumGenDir.BottomUp)
                        {
                            bottom += thickness;
                        }
                        else
                        {
                            top -= thickness;
                        }

                        continue;
                    }
                }

                groupThickness[group]++;
                if (stratum.GenDir == EnumStratumGenDir.BottomUp)
                {
                    if (rockByY[bottom] == defaultRockId)
                    {
                        rockByY[bottom] = stratum.BlockId;
                    }

                    bottom++;
                }
                else
                {
                    if (rockByY[top] == defaultRockId)
                    {
                        rockByY[top] = stratum.BlockId;
                    }

                    top--;
                }
            }

            return rockByY;
        }

        /// <summary>Rock name (for example "granite") of a block id, or "unknown".</summary>
        public static string RockName(IWorldAccessor world, int blockId)
        {
            Block block = world.GetBlock(blockId);
            if (block?.Code == null)
            {
                return "unknown";
            }

            string path = block.Code.Path;
            int dash = path.IndexOf('-');
            return dash >= 0 ? path.Substring(dash + 1) : path;
        }
    }
}
