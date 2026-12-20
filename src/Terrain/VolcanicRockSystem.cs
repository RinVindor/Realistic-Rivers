using System;
using RealisticRivers.Landscape;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land with volcanoes (<see cref="Volcanoes"/>), turns the rock a volcano is built of into the
    /// game's volcanic rock after the game has laid its rock strata and before its soil: andesite in arc volcanoes and
    /// calderas, basalt in shields, hotspot islands, rifts and cinder cones. Only stone is turned, from the column's top
    /// down to the depth the terrain filler marked (the volcano's own height and a few blocks more), so the soil, ores
    /// and plants the game lays afterwards belong to that rock.
    /// </summary>
    public class VolcanicRockSystem : ModSystem
    {
        private const int ChunkSize = 32;

        private ICoreServerAPI sapi;
        private OwnTerrainSystem terrain;
        private int andesiteId = -1;
        private int basaltId = -1;
        private bool resolved;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After the game's rock strata (0.1), before its soil (0.4), in the terrain pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.35;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            ushort[] rock = terrain?.TakeVolcanicRock(request.ChunkX, request.ChunkZ);
            if (rock == null)
            {
                return;
            }

            if (!resolved)
            {
                andesiteId = sapi.World.GetBlock(new AssetLocation("game", "rock-andesite"))?.BlockId ?? -1;
                basaltId = sapi.World.GetBlock(new AssetLocation("game", "rock-basalt"))?.BlockId ?? -1;
                resolved = true;
                if (andesiteId <= 0 || basaltId <= 0)
                {
                    sapi.Logger.Warning("[realisticrivers] The game's andesite or basalt rock was not found; volcanoes keep the rock strata under them.");
                }
            }

            IServerChunk[] chunks = request.Chunks;
            ushort[] terrainHeight = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            for (int i = 0; i < rock.Length; i++)
            {
                if (rock[i] == 0)
                {
                    continue;
                }

                var kind = (Volcanoes.Rock)(rock[i] >> 12);
                int id = kind == Volcanoes.Rock.Andesite ? andesiteId : kind == Volcanoes.Rock.Basalt ? basaltId : -1;
                if (id <= 0)
                {
                    continue;
                }

                int top = terrainHeight[i];
                int bottom = Math.Max(1, top - (rock[i] & 0xFFF) + 1);
                for (int y = top; y >= bottom; y--)
                {
                    int index = (y % ChunkSize * ChunkSize + i / ChunkSize) * ChunkSize + i % ChunkSize;
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    Block block = sapi.World.Blocks[data.GetBlockIdUnsafe(index)];
                    if (block.BlockMaterial == EnumBlockMaterial.Stone)
                    {
                        data.SetBlockUnsafe(index, id);
                    }
                }
            }
        }
    }
}
