using System;
using System.Collections.Generic;
using RealisticRivers.Landscape;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land with dry landforms (<see cref="Mesas"/>), lays the rock of stepped land in its layers after
    /// the game has laid its rock strata and before its soil: each layer's cliff-forming cap of sandstone (now and then
    /// limestone) over softer claystone and shale beds (now and then conglomerate), by height, so mesas, buttes and
    /// canyon walls show the same bands from column to column. Only stone is turned, from the column's top down to the
    /// depth the terrain filler marked (limestone country's rock, <see cref="Karst"/>, is limestone right through), so the soil, ores and plants the game lays afterwards belong to that rock.
    /// </summary>
    public class LayeredRockSystem : ModSystem
    {
        private const int ChunkSize = 32;

        private ICoreServerAPI sapi;
        private OwnTerrainSystem terrain;
        private int[] rockIds;
        private HashSet<int> bedded;
        private bool warned;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After the game's rock strata (0.1) and the volcanic rock (0.35), before its soil (0.4), in the terrain pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.36;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            ushort[] depths = terrain?.TakeLayeredRock(request.ChunkX, request.ChunkZ);
            Mesas mesas = terrain?.Land?.Mesas;
            if (depths == null)
            {
                return;
            }

            rockIds ??= Resolve();
            bedded ??= Bedded();
            bool onBeds = terrain.Land.StepsOnBeds;
            int seaLevel = sapi.World.SeaLevel;
            IServerChunk[] chunks = request.Chunks;
            ushort[] terrainHeight = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            for (int i = 0; i < depths.Length; i++)
            {
                if (depths[i] == 0)
                {
                    continue;
                }

                int x = request.ChunkX * ChunkSize + i % ChunkSize;
                int z = request.ChunkZ * ChunkSize + i / ChunkSize;
                int top = terrainHeight[i];
                bool limestone = (depths[i] & OwnTerrainSystem.LimestoneFlag) != 0;
                int depth = depths[i] & ~OwnTerrainSystem.LimestoneFlag;
                int bottom = Math.Max(limestone ? 1 : Math.Max(1, seaLevel - 2), top - depth + 1);
                if (!limestone && mesas == null)
                {
                    continue;
                }

                for (int y = top; y >= bottom; y--)
                {
                    int id = rockIds[(int)(limestone ? Mesas.Rock.Limestone : mesas.RockAt(y - seaLevel + 0.5, x, z))];
                    if (id <= 0)
                    {
                        continue;
                    }

                    int index = (y % ChunkSize * ChunkSize + i / ChunkSize) * ChunkSize + i % ChunkSize;
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    Block block = sapi.World.Blocks[data.GetBlockIdUnsafe(index)];
                    if (block.BlockMaterial == EnumBlockMaterial.Stone && (limestone || !onBeds || bedded.Contains(block.BlockId)))
                    {
                        data.SetBlockUnsafe(index, id);
                    }
                }
            }
        }

        /// <summary>The blocks of the plates' rock that lie in beds (see <see cref="RockLayers.IsBedded"/>).</summary>
        private HashSet<int> Bedded()
        {
            var ids = new HashSet<int>();
            foreach (RockLayers.Rock rock in Enum.GetValues<RockLayers.Rock>())
            {
                if (RockLayers.IsBedded(rock) && sapi.World.GetBlock(new AssetLocation("game", "rock-" + rock.ToString().ToLowerInvariant())) is { } block)
                {
                    ids.Add(block.BlockId);
                }
            }

            return ids;
        }

        /// <summary>The block of each <see cref="Mesas.Rock"/>, by its number (0 where the game has none).</summary>
        private int[] Resolve()
        {
            var ids = new int[Enum.GetValues(typeof(Mesas.Rock)).Length];
            void Set(Mesas.Rock rock, string code)
            {
                ids[(int)rock] = sapi.World.GetBlock(new AssetLocation("game", "rock-" + code))?.BlockId ?? 0;
                if (ids[(int)rock] <= 0 && !warned)
                {
                    warned = true;
                    sapi.Logger.Warning("[realisticrivers] The game's rock-{0} was not found; the land's own layered rock keeps the game's rock strata there.", code);
                }
            }

            Set(Mesas.Rock.Sandstone, "sandstone");
            Set(Mesas.Rock.Claystone, "claystone");
            Set(Mesas.Rock.Shale, "shale");
            Set(Mesas.Rock.Conglomerate, "conglomerate");
            Set(Mesas.Rock.Limestone, "limestone");
            return ids;
        }
    }
}
