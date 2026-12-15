using System;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Cuts the planned rivers into each chunk column as it generates, in the terrain pass right after vanilla has
    /// shaped the land and laid the rock strata, and before caves, soil and plants.
    /// </summary>
    public class RiverCarverSystem : ModSystem
    {
        private const int ChunkSize = 32;

        private ICoreServerAPI sapi;
        private RiverPlannerSystem planner;
        private int waterBlockId;
        private int markerBlockId;
        private int failuresLogged;
        private long chunksCarved;

        public long ChunksCarved => Interlocked.Read(ref chunksCarved);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>
        /// Vanilla's empty river slot: after the terrain (0.0) and rock strata (0.1) handlers, before caves (0.3) and
        /// soil and plant layers (0.4). Terrain pass handlers run in this order.
        /// </summary>
        public override double ExecuteOrder()
        {
            return 0.2;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(OnInitWorldGen, "standard");
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnInitWorldGen()
        {
            Block water = sapi.World.GetBlock(new AssetLocation("game:water-still-7"));
            waterBlockId = water?.BlockId ?? 0;
            markerBlockId = sapi.World.GetBlock(new AssetLocation("realisticrivers:rivermarker"))?.BlockId ?? 0;
            if (waterBlockId == 0)
            {
                sapi.Logger.Error("[realisticrivers] The water block game:water-still-7 was not found; rivers will not be carved.");
            }
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            planner ??= sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            TileCache tiles = planner?.Tiles;
            if (tiles == null || waterBlockId == 0 || !tiles.World.CarveRivers)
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
                    sapi.Logger.Error("[realisticrivers] Planning the rivers for chunk {0}, {1} failed; it generates without rivers: {2}", request.ChunkX, request.ChunkZ, e.GetBaseException());
                }

                return;
            }

            if (!tile.HasRiversInChunk(request.ChunkX, request.ChunkZ))
            {
                return;
            }

            if (Carve(request, tile))
            {
                Interlocked.Increment(ref chunksCarved);
            }
        }

        private bool Carve(IChunkColumnGenerateRequest request, RiverTile tile)
        {
            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            ushort[] terrainHeight = mapChunk.WorldGenTerrainHeightMap;
            ushort[] rainHeight = mapChunk.RainHeightMap;
            int seaLevel = sapi.World.SeaLevel;
            int topY = chunks.Length * ChunkSize - 2;
            int baseX = request.ChunkX * ChunkSize;
            int baseZ = request.ChunkZ * ChunkSize;
            bool changed = false;
            int highestRain = mapChunk.YMax;
            bool markRivers = planner.Config.DebugMarkRivers && markerBlockId != 0;

            for (int localZ = 0; localZ < ChunkSize; localZ++)
            {
                for (int localX = 0; localX < ChunkSize; localX++)
                {
                    int column = localZ * ChunkSize + localX;
                    int groundY = terrainHeight[column];
                    RiverColumn river = tile.Query(baseX + localX, baseZ + localZ);
                    ColumnCarve carve = ColumnCarve.Decide(river, groundY, seaLevel);
                    if (!carve.Changes(groundY))
                    {
                        continue;
                    }

                    int solidTop = Math.Clamp(carve.SolidTop, 1, topY);
                    int waterTop = Math.Min(carve.WaterTop, topY);
                    ApplyColumn(chunks, localX, localZ, groundY, solidTop, waterTop);
                    if (markRivers && waterTop > solidTop)
                    {
                        IChunkBlocks data = chunks[waterTop / ChunkSize].Data;
                        int index = ChunkIndex3d(localX, waterTop % ChunkSize, localZ);
                        data.SetFluid(index, 0);
                        data[index] = markerBlockId;
                    }

                    terrainHeight[column] = (ushort)solidTop;
                    int rainTop = Math.Max(solidTop, waterTop);
                    rainHeight[column] = (ushort)rainTop;
                    highestRain = Math.Max(highestRain, rainTop);
                    changed = true;
                }
            }

            mapChunk.YMax = (ushort)highestRain;
            return changed;
        }

        /// <summary>Clears solid blocks above the new top, fills gaps below it with the ground's own block, then adds water.</summary>
        private void ApplyColumn(IServerChunk[] chunks, int localX, int localZ, int groundY, int solidTop, int waterTop)
        {
            for (int y = solidTop + 1; y <= groundY; y++)
            {
                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                data[index] = 0;
                data.SetFluid(index, 0);
            }

            if (solidTop > groundY)
            {
                int fillBlock = chunks[groundY / ChunkSize].Data[ChunkIndex3d(localX, groundY % ChunkSize, localZ)];
                if (fillBlock == 0)
                {
                    fillBlock = planner.Settings.DefaultRockId;
                }

                for (int y = groundY + 1; y <= solidTop; y++)
                {
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                    data.SetFluid(index, 0);
                    data[index] = fillBlock;
                }
            }

            for (int y = solidTop + 1; y <= waterTop; y++)
            {
                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                data[index] = 0;
                data.SetFluid(index, waterBlockId);
            }
        }

        private static int ChunkIndex3d(int x, int y, int z)
        {
            return (y * ChunkSize + z) * ChunkSize + x;
        }
    }
}
