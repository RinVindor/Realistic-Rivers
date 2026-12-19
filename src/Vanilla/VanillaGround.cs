using System;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using Vintagestory.API.Common;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// The ground of worlds that keep the game's terrain: the height the game's terrain step will build, predicted by
    /// <see cref="TerrainSampler"/>, and the rock vanilla's strata lay under it (<see cref="RockSampler"/>) for erosion.
    /// Each thread reads through its own copy of vanilla's generators.
    /// </summary>
    public sealed class VanillaGround : IGround, IDisposable
    {
        private readonly TerrainSampler sampler;
        private readonly RockSampler rocks;
        private readonly Dictionary<int, float> rockErodibility;
        private readonly ThreadLocal<WorldgenNoiseSet> noiseSets;

        /// <param name="sampler">The prediction of the game's terrain.</param>
        /// <param name="erodible">
        /// Whether the planner cuts valleys into this ground. Off where a world was locked for the mod's own land but the
        /// game's terrain step could not be replaced: the chunk passes there do not lower the land, so neither may the plan.
        /// </param>
        public VanillaGround(TerrainSampler sampler, bool erodible)
        {
            this.sampler = sampler;
            Erodible = erodible;
            noiseSets = new ThreadLocal<WorldgenNoiseSet>(() => new WorldgenNoiseSet(sampler.Settings), false);
            if (erodible)
            {
                rocks = new RockSampler(sampler);
                rockErodibility = ErodibilityByBlock(sampler.Settings);
            }
        }

        public int SeaLevel => sampler.Settings.SeaLevel;

        public int MapSizeX => sampler.Settings.MapSizeX;

        public int MapSizeZ => sampler.Settings.MapSizeZ;

        public bool Erodible { get; }

        public GroundColumn At(int x, int z)
        {
            ColumnEstimate column = sampler.ExactColumn(noiseSets.Value, x, z);
            return new GroundColumn(column.SurfaceY, column.SaltWater, column.Rain);
        }

        public void Prepare(int minX, int minZ, int maxX, int maxZ)
        {
            // Every column is predicted on its own; there is nothing to build ahead.
        }

        public bool StaysWet(int groundY, int rain)
        {
            return DryShore.StaysWet(groundY, rain, SeaLevel);
        }

        public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
        {
            int[] rockByY = rocks.RockColumn(noiseSets.Value, x, z, surfaceY);
            for (int layer = 0; layer < layers.Length; layer++)
            {
                int y = surfaceY - layer * StreamPowerErosion.LayerThickness - StreamPowerErosion.LayerThickness / 2;
                int rock = rockByY[Math.Clamp(y, 0, rockByY.Length - 1)];
                layers[layer] = rockErodibility.TryGetValue(rock, out float value) ? value : RockErodibility.Unknown;
            }
        }

        public void Dispose()
        {
            noiseSets.Dispose();
        }

        /// <summary>Erodibility of every rock block vanilla's strata can place; the filler rock counts as granite.</summary>
        private static Dictionary<int, float> ErodibilityByBlock(VanillaWorldgenSettings settings)
        {
            var result = new Dictionary<int, float> { [settings.DefaultRockId] = RockErodibility.For("granite") };
            foreach (RockStratum stratum in settings.Strata?.Variants ?? Array.Empty<RockStratum>())
            {
                result[stratum.BlockId] = RockErodibility.For(stratum.BlockCode?.Path);
            }

            return result;
        }
    }
}
