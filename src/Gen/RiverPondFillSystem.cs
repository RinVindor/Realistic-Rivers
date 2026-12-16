using System;
using System.Collections.Concurrent;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Fills in the small still ponds that vanilla scatters in hollows after the terrain is shaped (above sea level,
    /// so the carver never sees them) where they lie beside a flowing river. It runs at the start of the vegetation
    /// pass: by then this chunk and all its neighbours have finished the terrain features pass, so every pond that
    /// reaches into this chunk is already in place, and plants grow on the new ground afterwards.
    /// </summary>
    public class RiverPondFillSystem : ModSystem
    {
        private const int ChunkSize = 32;

        private ICoreServerAPI sapi;
        private RiverPlannerSystem planner;
        private bool[] pondFluid;
        private int defaultSoilId;
        private readonly ConcurrentDictionary<int, int> grassTopFor = new ConcurrentDictionary<int, int>();
        private int failuresLogged;
        private long columnsFilled;

        /// <summary>Pond columns filled in since the server started.</summary>
        public long ColumnsFilled => Interlocked.Read(ref columnsFilled);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>Before vanilla's trees, bushes and patches in the vegetation pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.05;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(OnInitWorldGen, "standard");
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Vegetation, "standard");
        }

        private void OnInitWorldGen()
        {
            planner ??= sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            var blocks = sapi.World.Blocks;
            pondFluid = new bool[blocks.Count];
            for (int id = 0; id < blocks.Count; id++)
            {
                AssetLocation code = blocks[id]?.Code;
                if (code == null || code.Domain != "game")
                {
                    continue;
                }

                // Vanilla's pond water and its ice; never salt water or this mod's own river water.
                pondFluid[id] = code.Path.StartsWith("water-still-", StringComparison.Ordinal) || code.Path.StartsWith("lakeice", StringComparison.Ordinal);
            }

            defaultSoilId = sapi.World.GetBlock(new AssetLocation("game:soil-medium-none"))?.BlockId ?? 0;
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            planner ??= sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            TileCache tiles = planner?.Tiles;
            if (tiles == null || pondFluid == null || !tiles.World.CarveRivers || !tiles.World.FillPonds || !tiles.World.FillRaisedPonds)
            {
                return;
            }

            int baseX = request.ChunkX * ChunkSize;
            int baseZ = request.ChunkZ * ChunkSize;
            RiverTile tile;
            try
            {
                tile = tiles.GetForBlock(baseX, baseZ);
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failuresLogged) <= 3)
                {
                    sapi.Logger.Error("[realisticrivers] Planning the rivers for chunk {0}, {1} failed; its ponds stay: {2}", request.ChunkX, request.ChunkZ, e.GetBaseException());
                }

                return;
            }

            if (tile.HasRiversInChunk(request.ChunkX, request.ChunkZ))
            {
                Fill(request.Chunks, tile, baseX, baseZ);
            }
        }

        private void Fill(IServerChunk[] chunks, RiverTile tile, int baseX, int baseZ)
        {
            IMapChunk mapChunk = chunks[0].MapChunk;
            ushort[] rainHeight = mapChunk.RainHeightMap;
            ushort[] terrainHeight = mapChunk.WorldGenTerrainHeightMap;
            int seed = planner.Settings.Seed;
            int topY = chunks.Length * ChunkSize - 1;
            long filled = 0;

            for (int localZ = 0; localZ < ChunkSize; localZ++)
            {
                for (int localX = 0; localX < ChunkSize; localX++)
                {
                    int column = localZ * ChunkSize + localX;
                    int waterTop = Math.Min((int)rainHeight[column], topY);
                    if (waterTop <= 0 || !IsPond(chunks, localX, waterTop, localZ))
                    {
                        continue;
                    }

                    int x = baseX + localX;
                    int z = baseZ + localZ;
                    double reach = PondFill.ReachAt(seed, x, z, true);
                    RiverColumn river = tile.Query(x, z, reach);
                    if (!river.Found || river.InChannel || river.InLake || river.DistanceFromEdge > reach || PondFill.InKeptLake(tile, seed, x, z, true))
                    {
                        continue;
                    }

                    int floorY = waterTop;
                    while (floorY > 0 && IsPond(chunks, localX, floorY, localZ))
                    {
                        floorY--;
                    }

                    int floorId = chunks[floorY / ChunkSize].Data[Index(localX, floorY % ChunkSize, localZ)];
                    int fillId = FillFor(floorId);
                    if (fillId == 0)
                    {
                        continue;
                    }

                    for (int y = floorY + 1; y <= waterTop; y++)
                    {
                        IChunkBlocks data = chunks[y / ChunkSize].Data;
                        int index = Index(localX, y % ChunkSize, localZ);
                        data.SetFluid(index, 0);
                        data[index] = y == waterTop ? TopFor(fillId) : fillId;
                    }

                    terrainHeight[column] = (ushort)waterTop;
                    rainHeight[column] = (ushort)waterTop;
                    filled++;
                }
            }

            if (filled > 0)
            {
                Interlocked.Add(ref columnsFilled, filled);
            }
        }

        /// <summary>True when the block at this spot is open pond water or pond ice, with nothing solid in it.</summary>
        private bool IsPond(IServerChunk[] chunks, int localX, int y, int localZ)
        {
            IChunkBlocks data = chunks[y / ChunkSize].Data;
            int index = Index(localX, y % ChunkSize, localZ);
            int fluid = data.GetFluid(index);
            int solid = data[index];
            return fluid > 0 && fluid < pondFluid.Length && pondFluid[fluid] && (solid == 0 || IsPond(solid));
        }

        private bool IsPond(int blockId)
        {
            return blockId < pondFluid.Length && pondFluid[blockId];
        }

        /// <summary>The pond floor's own loose ground, or plain soil where the floor is rock or something else.</summary>
        private int FillFor(int floorId)
        {
            Block floor = floorId > 0 ? sapi.World.Blocks[floorId] : null;
            if (floor != null && (floor.BlockMaterial == EnumBlockMaterial.Soil || floor.BlockMaterial == EnumBlockMaterial.Sand || floor.BlockMaterial == EnumBlockMaterial.Gravel))
            {
                return floorId;
            }

            return defaultSoilId;
        }

        /// <summary>The top of the fill: grassed soil where the fill is soil, else the fill itself.</summary>
        private int TopFor(int fillId)
        {
            return grassTopFor.GetOrAdd(fillId, id =>
            {
                Block fill = sapi.World.Blocks[id];
                if (fill.Code == null || !fill.Code.Path.StartsWith("soil-", StringComparison.Ordinal) || fill.Variant?["grasscoverage"] == null)
                {
                    return id;
                }

                return sapi.World.GetBlock(fill.CodeWithVariant("grasscoverage", "normal"))?.BlockId ?? id;
            });
        }

        private static int Index(int x, int y, int z)
        {
            return (y * ChunkSize + z) * ChunkSize + x;
        }
    }
}
