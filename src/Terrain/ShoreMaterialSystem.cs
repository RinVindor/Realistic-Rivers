using System.Collections.Generic;
using RealisticRivers.Landscape;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land with coasts shaped by the waves (<see cref="Shores"/>), covers beaches, dunes and barriers
    /// with sand and cove beaches with shingle, of the rock beneath them, after the game has laid its soil: the terrain
    /// filler only knows plain rock, and the game's soil pass would cover a beach with grass. Columns the terrain filler
    /// marked are taken over to a few blocks deep (dunes of dry land's sand seas right through), and grass the game
    /// planted on them is cleared. The floors of dry land's closed basins (<see cref="Basins"/>) get a pale crust of
    /// chalk.
    /// </summary>
    public class ShoreMaterialSystem : ModSystem
    {
        /// <summary>Blocks of sand or shingle laid from the top of a marked column down.</summary>
        public const int Depth = 4;

        private const int ChunkSize = 32;

        private ICoreServerAPI sapi;
        private OwnTerrainSystem terrain;
        private Dictionary<int, int> sandByRock;
        private Dictionary<int, int> gravelByRock;
        private int playaId;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After the game's soil and plant layers (0.4) and the river refill (0.41) in the terrain pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.42;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            Shores.Material[] materials = terrain?.TakeShoreMaterials(request.ChunkX, request.ChunkZ);
            ushort[] sandDepths = terrain?.TakeSandDepths(request.ChunkX, request.ChunkZ);
            if (materials == null)
            {
                return;
            }

            if (sandByRock == null)
            {
                Resolve();
            }

            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            ushort[] terrainHeight = mapChunk.WorldGenTerrainHeightMap;
            int[] topRock = mapChunk.TopRockIdMap;
            int mapSizeY = sapi.WorldManager.MapSizeY;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] == Shores.Material.None)
                {
                    continue;
                }

                int cover;
                int depth = Depth;
                if (materials[i] == Shores.Material.Playa)
                {
                    cover = playaId;
                    depth = 2;
                    if (cover <= 0)
                    {
                        continue;
                    }
                }
                else
                {
                    Dictionary<int, int> byRock = materials[i] == Shores.Material.Gravel ? gravelByRock : sandByRock;
                    if (topRock == null || !byRock.TryGetValue(topRock[i], out cover))
                    {
                        continue;
                    }

                    if (sandDepths != null)
                    {
                        depth = System.Math.Max(depth, sandDepths[i]);
                    }
                }

                int top = terrainHeight[i];
                if (top <= 0 || top >= mapSizeY - 1)
                {
                    continue;
                }

                for (int y = top; y > top - depth && y > 0; y--)
                {
                    int index = Index3d(i, y);
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    Block block = sapi.World.Blocks[data.GetBlockIdUnsafe(index)];
                    if (!Coverable(block.BlockMaterial))
                    {
                        break;
                    }

                    data.SetBlockUnsafe(index, cover);
                }

                // The grass and flowers the soil pass planted on top.
                int above = Index3d(i, top + 1);
                IChunkBlocks aboveData = chunks[(top + 1) / ChunkSize].Data;
                Block plant = sapi.World.Blocks[aboveData.GetBlockIdUnsafe(above)];
                if (plant.BlockMaterial == EnumBlockMaterial.Plant)
                {
                    aboveData.SetBlockUnsafe(above, 0);
                }
            }
        }

        private static bool Coverable(EnumBlockMaterial material)
        {
            return material == EnumBlockMaterial.Stone || material == EnumBlockMaterial.Soil || material == EnumBlockMaterial.Gravel
                || material == EnumBlockMaterial.Sand || material == EnumBlockMaterial.Snow;
        }

        /// <summary>Sand and shingle of each kind of rock, as the game's beach layer maps them.</summary>
        private void Resolve()
        {
            var sand = new Dictionary<int, int>();
            var gravel = new Dictionary<int, int>();
            Dictionary<int, int> beach = BlockLayerConfig.GetInstance(sapi).BeachLayer?.BlockIdMapping;
            if (beach != null)
            {
                foreach (KeyValuePair<int, int> pair in beach)
                {
                    sand[pair.Key] = pair.Value;
                    Block rock = sapi.World.Blocks[pair.Key];
                    string kind = rock?.Variant?["rock"];
                    Block shingle = kind == null ? null : sapi.World.GetBlock(new AssetLocation("game", "gravel-" + kind));
                    if (shingle != null)
                    {
                        gravel[pair.Key] = shingle.BlockId;
                    }
                }
            }

            gravelByRock = gravel;
            sandByRock = sand;
            playaId = sapi.World.GetBlock(new AssetLocation("game", "rock-chalk"))?.BlockId ?? 0;
        }

        private static int Index3d(int columnIndex, int y)
        {
            return (y % ChunkSize * ChunkSize + columnIndex / ChunkSize) * ChunkSize + columnIndex % ChunkSize;
        }
    }
}
