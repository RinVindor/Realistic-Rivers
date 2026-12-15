using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

        /// <summary>
        /// Channel columns whose bed lies below sea level, by chunk, waiting for <see cref="RiverRefillSystem"/>:
        /// vanilla's soil layer pass raises such ground in dry climates, which would fill the river in.
        /// </summary>
        internal ConcurrentDictionary<long, List<SunkenColumn>> SunkenBeds { get; } = new ConcurrentDictionary<long, List<SunkenColumn>>();

        internal static long ChunkKey(int chunkX, int chunkZ)
        {
            return ((long)chunkX << 32) | (uint)chunkZ;
        }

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
            List<SunkenColumn> sunken = null;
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

                    if (waterTop > solidTop && solidTop < seaLevel)
                    {
                        sunken ??= new List<SunkenColumn>();
                        sunken.Add(new SunkenColumn { Column = column, BedTop = solidTop, WaterTop = waterTop, Marked = markRivers });
                    }

                    terrainHeight[column] = (ushort)solidTop;
                    int rainTop = Math.Max(solidTop, waterTop);
                    rainHeight[column] = (ushort)rainTop;
                    highestRain = Math.Max(highestRain, rainTop);
                    changed = true;
                }
            }

            mapChunk.YMax = (ushort)highestRain;
            if (sunken != null)
            {
                SunkenBeds[ChunkKey(request.ChunkX, request.ChunkZ)] = sunken;
            }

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

        /// <summary>Puts a sunken channel column back after vanilla's soil layers: bed, water, and the marker if on.</summary>
        internal void Refill(IServerChunk[] chunks, SunkenColumn sunken)
        {
            int localX = sunken.Column % ChunkSize;
            int localZ = sunken.Column / ChunkSize;
            for (int y = sunken.BedTop + 1; y <= sunken.WaterTop; y++)
            {
                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                bool marker = sunken.Marked && y == sunken.WaterTop;
                data[index] = marker ? markerBlockId : 0;
                data.SetFluid(index, marker ? 0 : waterBlockId);
            }

            IMapChunk mapChunk = chunks[0].MapChunk;
            mapChunk.WorldGenTerrainHeightMap[sunken.Column] = (ushort)sunken.BedTop;
            mapChunk.RainHeightMap[sunken.Column] = (ushort)sunken.WaterTop;
        }

        private static int ChunkIndex3d(int x, int y, int z)
        {
            return (y * ChunkSize + z) * ChunkSize + x;
        }
    }

    /// <summary>A carved channel column whose bed is below sea level.</summary>
    internal struct SunkenColumn
    {
        public int Column;
        public int BedTop;
        public int WaterTop;
        public bool Marked;
    }
}
