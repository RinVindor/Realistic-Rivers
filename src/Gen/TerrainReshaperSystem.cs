using System;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Lowers each new chunk column by the planned erosion cut, right after vanilla has built the land and before it
    /// lays rock strata, caves and soil, so all of those follow the new valleys. The column's shape above the surface
    /// (overhangs, arches) moves down with it; below, the solid ground is simply shorter.
    /// </summary>
    public class TerrainReshaperSystem : ModSystem
    {
        private const int ChunkSize = 32;

        /// <summary>Blocks below the new surface where the column starts moving, so the seam lies inside solid ground.</summary>
        private const int SeamDepth = 8;

        private ICoreServerAPI sapi;
        private RiverPlannerSystem planner;
        private int failuresLogged;
        private long columnsLowered;

        public long ColumnsLowered => Interlocked.Read(ref columnsLowered);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After vanilla's terrain (0.0), before its rock strata (0.1). Terrain pass handlers run in this order.</summary>
        public override double ExecuteOrder()
        {
            return 0.05;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            planner ??= sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            TileCache tiles = planner?.Tiles;
            if (tiles == null || tiles.World.OwnTerrain)
            {
                // On the mod's own land there is no vanilla terrain to compare with or reshape.
                return;
            }

            try
            {
                // Vanilla's terrain step has just run: compare the chunk's middle column with the prediction.
                const int middle = ChunkSize / 2;
                planner.Compatibility?.Sample(request.ChunkX * ChunkSize + middle, request.ChunkZ * ChunkSize + middle, request.Chunks[0].MapChunk.WorldGenTerrainHeightMap[middle * ChunkSize + middle]);
                if (tiles.World.ErosionStrength > 0)
                {
                    Reshape(request, tiles);
                }
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failuresLogged) <= 3)
                {
                    sapi.Logger.Error("[realisticrivers] Eroding chunk {0}, {1} failed; it keeps vanilla's land: {2}", request.ChunkX, request.ChunkZ, e.GetBaseException());
                }
            }
        }

        private void Reshape(IChunkColumnGenerateRequest request, TileCache tiles)
        {
            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            ushort[] terrainHeight = mapChunk.WorldGenTerrainHeightMap;
            ushort[] rainHeight = mapChunk.RainHeightMap;
            int seaLevel = sapi.World.SeaLevel;
            int chunkTop = chunks.Length * ChunkSize - 1;
            int baseX = request.ChunkX * ChunkSize;
            int baseZ = request.ChunkZ * ChunkSize;
            long lowered = 0;
            for (int localZ = 0; localZ < ChunkSize; localZ++)
            {
                for (int localX = 0; localX < ChunkSize; localX++)
                {
                    int column = localZ * ChunkSize + localX;
                    int surface = terrainHeight[column];
                    if (surface < seaLevel)
                    {
                        continue;
                    }

                    double cut = tiles.CutAt(baseX + localX, baseZ + localZ);
                    int newSurface = ErosionShift.NewSurface(surface, cut, seaLevel);
                    int drop = surface - newSurface;
                    if (drop <= 0)
                    {
                        continue;
                    }

                    // Nothing stands above the map chunk's highest block, so the move can stop there when that is known.
                    int topY = mapChunk.YMax >= surface ? Math.Min(chunkTop, (int)mapChunk.YMax) : chunkTop;
                    ShiftDown(chunks, localX, localZ, Math.Max(1, newSurface - SeamDepth), topY, drop);
                    terrainHeight[column] = (ushort)newSurface;
                    rainHeight[column] = (ushort)Math.Max(newSurface, rainHeight[column] - drop);
                    lowered++;
                }
            }

            if (lowered > 0)
            {
                Interlocked.Add(ref columnsLowered, lowered);
            }
        }

        /// <summary>Moves every block from <paramref name="fromY"/> + drop upward down by drop, leaving air at the top.</summary>
        private static void ShiftDown(IServerChunk[] chunks, int localX, int localZ, int fromY, int topY, int drop)
        {
            for (int y = fromY; y <= topY; y++)
            {
                int sourceY = y + drop;
                IChunkBlocks target = chunks[y / ChunkSize].Data;
                int targetIndex = ChunkIndex3d(localX, y % ChunkSize, localZ);
                if (sourceY > topY)
                {
                    target[targetIndex] = 0;
                    target.SetFluid(targetIndex, 0);
                    continue;
                }

                IChunkBlocks source = chunks[sourceY / ChunkSize].Data;
                int sourceIndex = ChunkIndex3d(localX, sourceY % ChunkSize, localZ);
                target[targetIndex] = source[sourceIndex];
                target.SetFluid(targetIndex, source.GetFluid(sourceIndex));
            }
        }

        private static int ChunkIndex3d(int x, int y, int z)
        {
            return (y * ChunkSize + z) * ChunkSize + x;
        }
    }
}
