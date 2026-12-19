using System.Collections.Concurrent;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// What lies in and on a river: the loose bed it leaves behind (gravel where it runs fast, sand where it runs
    /// slowly, both of the local rock), and ice on cold rivers. Where boulders stand and which reaches are rapids is
    /// part of the column outcome (<see cref="ColumnOutcome"/>).
    /// </summary>
    public sealed class RiverBed
    {
        /// <summary>
        /// Flow speed, in m/s, above which sand is carried away and gravel stays. Source: Hjulström (1935), "Studies of
        /// the morphological activity of rivers as illustrated by the River Fyris", Bulletin of the Geological
        /// Institute of Upsala 25: medium sand is eroded from about 0.2 to 0.3 m/s and fine gravel from about 1 m/s.
        /// The value 0.6 between the two is not in the source; it leaves sandy beds only in slow lowland reaches.
        /// </summary>
        public const double GravelVelocity = 0.6;

        /// <summary>Loose bed thickness in blocks.</summary>
        public const int BedLayers = 2;

        private readonly ICoreServerAPI api;
        private readonly ConcurrentDictionary<int, (int Gravel, int Sand)> looseByRock = new ConcurrentDictionary<int, (int, int)>();
        private readonly int iceBlockId;

        public RiverBed(ICoreServerAPI api)
        {
            this.api = api;
            iceBlockId = api.World.GetBlock(new AssetLocation("game:lakeice"))?.BlockId ?? 0;
        }

        /// <summary>Gravel and sand of the same rock, or zeros when the block is not a rock with loose variants.</summary>
        public (int Gravel, int Sand) LooseFor(int rockBlockId)
        {
            return looseByRock.GetOrAdd(rockBlockId, id =>
            {
                Block rock = api.World.GetBlock(id);
                string path = rock?.Code?.Path;
                if (path == null || !path.StartsWith("rock-", System.StringComparison.Ordinal))
                {
                    return (0, 0);
                }

                string rockType = path.Substring("rock-".Length);
                int gravel = api.World.GetBlock(new AssetLocation("game:gravel-" + rockType))?.BlockId ?? 0;
                int sand = api.World.GetBlock(new AssetLocation("game:sand-" + rockType))?.BlockId ?? 0;
                return (gravel, sand);
            });
        }

        public int IceBlockId => iceBlockId;

        /// <summary>
        /// Climate temperatures at a chunk's four corners, read the way vanilla's terrain pass reads them for lake ice.
        /// </summary>
        public static int[] ClimateCorners(IMapChunk mapChunk, int chunkX, int chunkZ, int regionSize)
        {
            IntDataMap2D climate = mapChunk.MapRegion?.ClimateMap;
            if (climate == null)
            {
                return null;
            }

            int chunksPerRegion = regionSize / 32;
            float step = (float)climate.InnerSize / chunksPerRegion;
            int localX = chunkX % chunksPerRegion;
            int localZ = chunkZ % chunksPerRegion;
            return new[]
            {
                climate.GetUnpaddedInt((int)(localX * step), (int)(localZ * step)),
                climate.GetUnpaddedInt((int)(localX * step + step), (int)(localZ * step)),
                climate.GetUnpaddedInt((int)(localX * step), (int)(localZ * step + step)),
                climate.GetUnpaddedInt((int)(localX * step + step), (int)(localZ * step + step)),
            };
        }

        /// <summary>
        /// True when the water surface at this column freezes during generation: vanilla's lake ice rule, with the
        /// temperature taken at the river's own height instead of at sea level.
        /// </summary>
        public static bool Freezes(int[] corners, int localX, int localZ, int waterY, int seaLevel)
        {
            if (corners == null)
            {
                return false;
            }

            int colour = GameMath.BiLerpRgbColor(localX / 32f, localZ / 32f, corners[0], corners[1], corners[2], corners[3]);
            int unscaledTemperature = (colour >> 16) & 0xFF;
            float temperature = Climate.GetScaledAdjustedTemperatureFloat(unscaledTemperature, waterY - seaLevel);
            return temperature < TerraGenConfig.WaterFreezingTempOnGen;
        }
    }
}
