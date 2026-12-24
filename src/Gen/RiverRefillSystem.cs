using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Restores river channels whose bed is below sea level after vanilla's soil layer pass, which raises such ground
    /// in dry climates (meant for dry sea shores) and would otherwise fill whole river reaches near sea level with rock. It also lays
    /// the bare gravel of braided reaches' bars over the soil that pass put there.
    /// </summary>
    public class RiverRefillSystem : ModSystem
    {
        private ICoreServerAPI sapi;
        private RiverCarverSystem carver;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>Right after vanilla's soil and plant layers (0.4) in the terrain pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.41;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            carver ??= sapi.ModLoader.GetModSystem<RiverCarverSystem>();
            if (carver != null && carver.GravelBars.TryRemove(RiverCarverSystem.ChunkKey(request.ChunkX, request.ChunkZ), out List<BarColumn> bars))
            {
                foreach (BarColumn bar in bars)
                {
                    carver.LayBar(request.Chunks, bar);
                }
            }

            if (carver == null || !carver.SunkenBeds.TryRemove(RiverCarverSystem.ChunkKey(request.ChunkX, request.ChunkZ), out List<SunkenColumn> sunken))
            {
                return;
            }

            foreach (SunkenColumn column in sunken)
            {
                carver.Refill(request.Chunks, column);
            }
        }
    }
}
