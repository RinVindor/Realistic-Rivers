using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Landscape;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land with wetlands (<see cref="Wetlands"/>), lays their ground: pools in the top of the land, peat,
    /// mud on the beds, and soil where the waves' sand would lie on a salt marsh. It runs just before the game's own trees
    /// and plants, when this chunk column and all its neighbours have their rivers, ponds and structures, and
    /// keeps off those. The game's trees and plants are held off the wetlands meanwhile, and
    /// <see cref="WetlandPlantSystem"/> plants the wetlands' own right after.
    /// </summary>
    public class WetlandGroundSystem : ModSystem
    {
        private const int ChunkSize = 32;

        private static readonly (int Dx, int Dz)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        private readonly ConcurrentDictionary<long, Laid> laid = new ConcurrentDictionary<long, Laid>();
        private ICoreServerAPI sapi;
        private IWorldGenBlockAccessor blockAccessor;
        private OwnTerrainSystem terrain;
        private int waterId;
        private int iceId;
        private int peatTopId;
        private int peatId;
        private int soilTopId;
        private int soilId;
        private int mudId;
        private bool ready;
        private int failuresLogged;
        private long groundColumns;
        private long poolColumns;
        private long skippedColumns;

        /// <summary>Wetland columns laid as ground since the server started (with all columns of salt marshes and mangroves), for the test run.</summary>
        public long GroundColumns => Interlocked.Read(ref groundColumns);

        /// <summary>Inland wetland columns laid as water since the server started, for the test run.</summary>
        public long PoolColumns => Interlocked.Read(ref poolColumns);

        /// <summary>Wetland columns left alone since the server started because a river, pond or structure holds them, for the test run.</summary>
        public long SkippedColumns => Interlocked.Read(ref skippedColumns);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>Just before the game's trees, bushes and patches (0.5) in the vegetation pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.49;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(Resolve, "standard");
            api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(true));
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Vegetation, "standard");
        }

        /// <summary>
        /// The wetland laid in a chunk column, handed over once, with its rain height map put back as it was
        /// (see <see cref="HideFromGamePlants"/>). Null where there is none.
        /// </summary>
        public Laid Take(IMapChunk mapChunk, int chunkX, int chunkZ)
        {
            if (!laid.TryRemove(Key(chunkX, chunkZ), out Laid here))
            {
                return null;
            }

            ushort[] rainHeight = mapChunk.RainHeightMap;
            for (int i = 0; i < here.RainHeight.Length; i++)
            {
                if (here.Columns[i].Kind != Wetlands.Kind.None)
                {
                    // Trees grown beside the wetland may have reached over it meanwhile.
                    rainHeight[i] = Math.Max(rainHeight[i], here.RainHeight[i]);
                }
            }

            return here;
        }

        private static long Key(int chunkX, int chunkZ)
        {
            return CellKey.Of(chunkX, chunkZ);
        }

        private static int Index3d(int column, int y)
        {
            return (y % ChunkSize * ChunkSize + column / ChunkSize) * ChunkSize + column % ChunkSize;
        }

        /// <summary>Whether a block is loose or solid natural ground, not something built or grown.</summary>
        private static bool IsGround(Block block)
        {
            EnumBlockMaterial material = block.BlockMaterial;
            return material == EnumBlockMaterial.Soil || material == EnumBlockMaterial.Sand || material == EnumBlockMaterial.Gravel || material == EnumBlockMaterial.Stone;
        }

        /// <summary>Whether nothing but a plant stands in a block: no tree of a neighbouring chunk or an earlier step.</summary>
        private static bool IsOpen(Block block)
        {
            return block.BlockId == 0 || block.BlockMaterial == EnumBlockMaterial.Plant || block.IsLiquid();
        }

        private void Resolve()
        {
            terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            waterId = IdOf("water-still-7");
            iceId = IdOf("lakeice");
            peatTopId = IdOf("peat-verysparse");
            peatId = IdOf("peat-none");
            soilTopId = IdOf("soil-low-normal");
            soilId = IdOf("soil-low-none");
            mudId = IdOf("muddygravel");
            ready = waterId > 0 && peatTopId > 0 && peatId > 0 && soilTopId > 0 && soilId > 0 && mudId > 0;
            if (!ready)
            {
                sapi.Logger.Warning("[realisticrivers] The game's water, peat, soil or muddy gravel was not found; wetlands stay plain ground.");
            }
        }

        private int IdOf(string path)
        {
            return sapi.World.GetBlock(new AssetLocation("game", path))?.BlockId ?? 0;
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            if (!ready || blockAccessor == null || terrain == null)
            {
                return;
            }

            try
            {
                SimulatedLand.Built[] columns = terrain.ReadWetlands(request.Chunks[0].MapChunk, request.ChunkX, request.ChunkZ);
                if (columns != null)
                {
                    Lay(request, columns);
                }
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failuresLogged) <= 3)
                {
                    sapi.Logger.Error("[realisticrivers] Laying the wetlands of chunk {0}, {1} failed; they stay plain ground: {2}", request.ChunkX, request.ChunkZ, e.GetBaseException());
                }
            }
        }

        private void Lay(IChunkColumnGenerateRequest request, SimulatedLand.Built[] columns)
        {
            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            ushort[] terrainHeight = mapChunk.WorldGenTerrainHeightMap;
            ushort[] rainHeight = mapChunk.RainHeightMap;
            List<Cuboidi> structures = StructuresIn(mapChunk.MapRegion, request.ChunkX, request.ChunkZ);
            int[] climate = RiverBed.ClimateCorners(mapChunk, request.ChunkX, request.ChunkZ, sapi.WorldManager.RegionSize);
            var here = new Laid(ChunkSize * ChunkSize);
            var pools = new List<int>();
            var pos = new BlockPos(0);
            int any = 0;
            for (int i = 0; i < columns.Length; i++)
            {
                Wetlands.Column wetland = columns[i].Wetland;
                if (wetland.Kind == Wetlands.Kind.None)
                {
                    continue;
                }

                int ground = terrainHeight[i];
                int x = request.ChunkX * ChunkSize + i % ChunkSize;
                int z = request.ChunkZ * ChunkSize + i / ChunkSize;
                if (ground != columns[i].Ground || ground < 4 || ground >= sapi.WorldManager.MapSizeY - 2
                    || !IsGround(BlockAt(chunks, i, ground)) || !IsOpen(BlockAt(chunks, i, ground + 1)) || structures.Any(box => box.ContainsOrTouches(x, ground, z)))
                {
                    Interlocked.Increment(ref skippedColumns);
                    continue;
                }

                bool coastal = wetland.Kind == Wetlands.Kind.SaltMarsh || wetland.Kind == Wetlands.Kind.Mangrove;
                if (!coastal)
                {
                    // Water another step laid over the ground (a pond, a river's edge) is left to it.
                    if (BlockAt(chunks, i, ground + 1).IsLiquid() || FluidAt(chunks, i, ground + 1) != 0)
                    {
                        Interlocked.Increment(ref skippedColumns);
                        continue;
                    }

                    if (wetland.Surface != Wetlands.Surface.Ground)
                    {
                        int depth = wetland.Surface == Wetlands.Surface.DeepPool ? 2 : 1;
                        while (depth > 0 && !Holds(pos, x, ground, z, depth))
                        {
                            depth--;
                        }

                        wetland.Surface = depth == 2 ? Wetlands.Surface.DeepPool : depth == 1 ? Wetlands.Surface.Pool : Wetlands.Surface.Ground;
                    }
                }

                ClearPlant(chunks, i, ground + 1);
                here.Columns[i] = wetland;
                here.Ground[i] = ground;
                any++;
                if (!coastal && wetland.Surface != Wetlands.Surface.Ground)
                {
                    // Dug only once every column's neighbours have been looked at.
                    pools.Add(i);
                    continue;
                }

                LayGround(chunks, i, ground, wetland, coastal, request);
            }

            foreach (int i in pools)
            {
                int depth = here.Columns[i].Surface == Wetlands.Surface.DeepPool ? 2 : 1;
                int top = here.Ground[i];
                bool frozen = iceId > 0 && RiverBed.Freezes(climate, i % ChunkSize, i / ChunkSize, top, sapi.World.SeaLevel);
                for (int y = top; y > top - depth; y--)
                {
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    int index = Index3d(i, y);
                    data.SetBlockUnsafe(index, 0);
                    data.SetFluid(index, frozen && y == top ? iceId : waterId);
                }

                chunks[(top - depth) / ChunkSize].Data.SetBlockUnsafe(Index3d(i, top - depth), here.Columns[i].Peat > depth ? peatId : mudId);
                here.Ground[i] = top - depth;
                here.Frozen[i] = frozen;
                terrainHeight[i] = (ushort)(top - depth);
            }

            if (any == 0)
            {
                return;
            }

            Interlocked.Add(ref poolColumns, pools.Count);
            Interlocked.Add(ref groundColumns, any - pools.Count);
            HideFromGamePlants(rainHeight, here);
            laid[Key(request.ChunkX, request.ChunkZ)] = here;
        }

        /// <summary>
        /// The game's vegetation step looks up where to plant in the rain height map and passes over columns where it is 0,
        /// so setting it to 0 keeps the game's trees, bushes and patches off a wetland. <see cref="Take"/> puts it
        /// back right after that step, before anything else reads it.
        /// </summary>
        private static void HideFromGamePlants(ushort[] rainHeight, Laid here)
        {
            for (int i = 0; i < here.Columns.Length; i++)
            {
                if (here.Columns[i].Kind != Wetlands.Kind.None)
                {
                    here.RainHeight[i] = rainHeight[i];
                    rainHeight[i] = 0;
                }
            }
        }

        private void LayGround(IServerChunk[] chunks, int i, int ground, Wetlands.Column wetland, bool coastal, IChunkColumnGenerateRequest request)
        {
            if (coastal)
            {
                // Mud on the creek beds and on patches between the plants; soil, not the waves' sand, elsewhere.
                bool plants = wetland.Surface == Wetlands.Surface.Ground && WetlandPlants.At(sapi.WorldManager.Seed, request.ChunkX * ChunkSize + i % ChunkSize, request.ChunkZ * ChunkSize + i / ChunkSize, wetland) != WetlandPlants.Plant.None;
                Cover(chunks, i, ground, plants ? soilTopId : mudId);
                Cover(chunks, i, ground - 1, soilId);
                Cover(chunks, i, ground - 2, soilId);
                return;
            }

            if (wetland.Peat > 0)
            {
                Cover(chunks, i, ground, peatTopId);
                for (int y = ground - 1; y > ground - wetland.Peat; y--)
                {
                    Cover(chunks, i, y, peatId);
                }

                return;
            }

            if (BlockAt(chunks, i, ground).BlockMaterial != EnumBlockMaterial.Soil)
            {
                Cover(chunks, i, ground, soilTopId);
                Cover(chunks, i, ground - 1, soilId);
            }
        }

        private void Cover(IServerChunk[] chunks, int i, int y, int id)
        {
            if (y > 0 && IsGround(BlockAt(chunks, i, y)))
            {
                chunks[y / ChunkSize].Data.SetBlockUnsafe(Index3d(i, y), id);
            }
        }

        private void ClearPlant(IServerChunk[] chunks, int i, int y)
        {
            if (BlockAt(chunks, i, y).BlockMaterial == EnumBlockMaterial.Plant)
            {
                chunks[y / ChunkSize].Data.SetBlockUnsafe(Index3d(i, y), 0);
            }
        }

        /// <summary>
        /// Whether water of a depth dug into the ground's top stays there: solid ground under it, and at every water block
        /// ground or still water of the same height on all four sides.
        /// </summary>
        private bool Holds(BlockPos pos, int x, int top, int z, int depth)
        {
            if (!IsGround(blockAccessor.GetBlock(pos.Set(x, top - depth, z), BlockLayersAccess.Solid)))
            {
                return false;
            }

            for (int y = top; y > top - depth; y--)
            {
                foreach ((int dx, int dz) in Sides)
                {
                    if (!IsGround(blockAccessor.GetBlock(pos.Set(x + dx, y, z + dz), BlockLayersAccess.Solid)) && !IsStill(blockAccessor.GetBlock(pos, BlockLayersAccess.Fluid)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private bool IsStill(Block fluid)
        {
            return fluid.BlockId == waterId || (iceId > 0 && fluid.BlockId == iceId);
        }

        private Block BlockAt(IServerChunk[] chunks, int i, int y)
        {
            return sapi.World.Blocks[chunks[y / ChunkSize].Data.GetBlockIdUnsafe(Index3d(i, y))];
        }

        private static int FluidAt(IServerChunk[] chunks, int i, int y)
        {
            return chunks[y / ChunkSize].Data.GetFluid(Index3d(i, y));
        }

        /// <summary>The bounds of the structures the game placed that reach into a chunk column.</summary>
        private static List<Cuboidi> StructuresIn(IMapRegion region, int chunkX, int chunkZ)
        {
            int minX = chunkX * ChunkSize;
            int minZ = chunkZ * ChunkSize;
            var found = new List<Cuboidi>();
            foreach (GeneratedStructure structure in region.GeneratedStructures)
            {
                Cuboidi box = structure.Location;
                if (box != null && box.X2 >= minX && box.X1 <= minX + ChunkSize && box.Z2 >= minZ && box.Z1 <= minZ + ChunkSize)
                {
                    found.Add(box);
                }
            }

            return found;
        }

        /// <summary>The wetland laid in one chunk column, each array indexed z * 32 + x.</summary>
        public sealed class Laid
        {
            public Laid(int size)
            {
                Columns = new Wetlands.Column[size];
                Ground = new int[size];
                Frozen = new bool[size];
                RainHeight = new ushort[size];
            }

            /// <summary>The wetland at each column as laid (pools that would not hold water are ground).</summary>
            public Wetlands.Column[] Columns { get; }

            /// <summary>Height of each column's top ground block, under any water.</summary>
            public int[] Ground { get; }

            /// <summary>Whether a column's pool is frozen over.</summary>
            public bool[] Frozen { get; }

            /// <summary>The rain height map as it was before the wetland was hidden from the game's plants.</summary>
            public ushort[] RainHeight { get; }
        }
    }
}
