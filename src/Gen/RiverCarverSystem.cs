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
        private int saltWaterBlockId;
        private RiverWater water;
        private RiverBed bed;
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
            Block stillWater = sapi.World.GetBlock(new AssetLocation("game:water-still-7"));
            waterBlockId = stillWater?.BlockId ?? 0;
            saltWaterBlockId = sapi.World.GetBlock(new AssetLocation("game:saltwater-still-7"))?.BlockId ?? 0;
            planner ??= sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            water = new RiverWater(sapi.World, planner?.Config.RiverCurrent ?? true);
            bed = new RiverBed(sapi);
            if (waterBlockId == 0)
            {
                sapi.Logger.Error("[realisticrivers] The water block game:water-still-7 was not found; rivers will not be carved.");
            }
            else if (!water.Found)
            {
                sapi.Logger.Error("[realisticrivers] The river water blocks were not found; rivers are filled with vanilla still water.");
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
            bool debugTint = planner.Tint?.Debug ?? false;
            int vanillaStill = planner.Vanilla?.On == true ? planner.Vanilla.StillId : 0;
            int[] climateCorners = RiverBed.ClimateCorners(mapChunk, request.ChunkX, request.ChunkZ, sapi.WorldManager.RegionSize);
            int seed = planner.Settings.Seed;
            bool pondBanks = planner.World.PondBanks;
            bool fillPonds = planner.World.FillPonds && !planner.World.WholePonds;
            bool waterfalls = planner.World.WholePonds;
            bool feathered = planner.World.FillRaisedPonds;
            bool marshFlow = planner.World.MarshFlow;
            bool bankedLakes = planner.World.OwnTerrain && planner.World.BankedLakes;
            bool openSeaMouths = planner.World.OpenSeaMouths && saltWaterBlockId != 0;

            for (int localZ = 0; localZ < ChunkSize; localZ++)
            {
                for (int localX = 0; localX < ChunkSize; localX++)
                {
                    int column = localZ * ChunkSize + localX;
                    int groundY = terrainHeight[column];
                    if (openSeaMouths && groundY < seaLevel - 1 && IsSea(chunks, localX, localZ, seaLevel - 1))
                    {
                        // The sea: the river has reached it, and nothing of the river (water, bed or banks) goes into it.
                        continue;
                    }

                    bool fillHere = fillPonds && groundY < seaLevel - 1 && !PondFill.InKeptLake(tile, seed, baseX + localX, baseZ + localZ, feathered);
                    double fillReach = fillHere ? PondFill.ReachAt(seed, baseX + localX, baseZ + localZ, feathered) : 0;
                    RiverColumn river = tile.Query(baseX + localX, baseZ + localZ, fillHere ? fillReach : ChannelShape.BankReach);
                    if (fillHere && river.Found && river.DistanceFromEdge > fillReach)
                    {
                        fillHere = false;
                    }

                    ColumnCarve carve = ColumnCarve.Decide(river, groundY, seaLevel, pondBanks, fillHere, marshFlow);
                    int lakeTop = rainHeight[column];
                    if (bankedLakes && lakeTop > groundY && groundY >= seaLevel - 1 && river.Found && !river.InChannel && !river.InLake)
                    {
                        // A lake of the mod's own land beside the river, above the sea: the planner does not see it, so
                        // its edge would stand on the river's bank. Ground fills it up to its surface there, a bank that
                        // holds the rest of the lake back from the river.
                        int filledTop = Math.Min(Math.Max(carve.SolidTop, lakeTop), topY);
                        ApplyColumn(chunks, localX, localZ, groundY, filledTop, -1, 0);
                        terrainHeight[column] = (ushort)filledTop;
                        rainHeight[column] = (ushort)filledTop;
                        changed = true;
                        continue;
                    }

                    if (carve.KeepUnderwater)
                    {
                        // Already under a pond: nothing to cut, but the water must survive vanilla's soil pass.
                        int pondTop = Math.Min(carve.WaterTop, topY);
                        bool pondFreezes = RiverBed.Freezes(climateCorners, localX, localZ, pondTop, seaLevel) && bed.IceBlockId != 0;
                        int pondFluid = vanillaStill != 0 ? vanillaStill : water.For(river, carve.StillWater, tile.Slope[river.Point], debugTint);
                        int pondBed = groundY;
                        if (!carve.StillWater && pondTop > groundY)
                        {
                            // A pond on the river's course: cut its floor to the channel and give it the river's own
                            // loose bed, instead of vanilla's bare lake floor.
                            pondBed = Math.Clamp(carve.SolidTop, 1, groundY);
                            ApplyColumn(chunks, localX, localZ, groundY, pondBed, pondTop, pondFluid);
                            Dress(chunks, tile, river, baseX + localX, baseZ + localZ, localX, localZ, pondBed, pondTop, seed, pondFluid);
                            terrainHeight[column] = (ushort)pondBed;
                            changed = true;
                        }

                        sunken ??= new List<SunkenColumn>();
                        sunken.Add(new SunkenColumn
                        {
                            Column = column,
                            BedTop = pondBed,
                            WaterTop = pondTop,
                            Fluid = pondFluid,
                            TopFluid = pondFreezes ? bed.IceBlockId : pondFluid,
                        });
                        continue;
                    }

                    if (!carve.Changes(groundY))
                    {
                        continue;
                    }

                    int solidTop = Math.Clamp(carve.SolidTop, 1, topY);
                    int waterTop = Math.Min(carve.WaterTop, topY);
                    int fluid = vanillaStill != 0 ? vanillaStill : water.For(river, carve.StillWater, tile.Slope[river.Point], debugTint);
                    ApplyColumn(chunks, localX, localZ, groundY, solidTop, waterTop, fluid);
                    int topFluid = fluid;
                    int fallTop = waterTop;
                    if (waterTop > solidTop)
                    {
                        Dress(chunks, tile, river, baseX + localX, baseZ + localZ, localX, localZ, solidTop, waterTop, seed, fluid);
                        topFluid = RiverBed.Freezes(climateCorners, localX, localZ, waterTop, seaLevel) && bed.IceBlockId != 0 ? bed.IceBlockId : fluid;
                        SetTop(chunks, localX, localZ, waterTop, topFluid);
                        if (waterfalls && vanillaStill == 0 && river.InChannel && !river.InLake)
                        {
                            fallTop = Waterfall(chunks, tile, baseX + localX, baseZ + localZ, localX, localZ, waterTop, topY, debugTint);
                        }
                    }

                    if (waterTop > solidTop && solidTop < seaLevel)
                    {
                        sunken ??= new List<SunkenColumn>();
                        sunken.Add(new SunkenColumn { Column = column, BedTop = solidTop, WaterTop = waterTop, Fluid = fluid, TopFluid = topFluid });
                    }

                    terrainHeight[column] = (ushort)solidTop;
                    int rainTop = Math.Max(solidTop, fallTop);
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

        /// <summary>Salt water stands at this height in the column (the sea, as the terrain step left it).</summary>
        private bool IsSea(IServerChunk[] chunks, int localX, int localZ, int y)
        {
            return chunks[y / ChunkSize].Data.GetFluid(ChunkIndex3d(localX, y % ChunkSize, localZ)) == saltWaterBlockId;
        }

        /// <summary>Clears solid blocks above the new top, fills gaps below it with the ground's own block, then adds water.</summary>
        private void ApplyColumn(IServerChunk[] chunks, int localX, int localZ, int groundY, int solidTop, int waterTop, int fluid)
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
                data.SetFluid(index, fluid);
            }
        }

        /// <summary>
        /// Loose bed and boulders for a channel column: the top bed blocks become gravel or sand of their own rock,
        /// chosen by the flow speed, and steep reaches get scattered boulders standing in the water. With hill streams,
        /// a boulder needs water at least two blocks deep, so it never takes the whole of a shallow stream's water.
        /// </summary>
        private void Dress(IServerChunk[] chunks, RiverTile tile, RiverColumn river, int x, int z, int localX, int localZ, int bedTop, int waterTop, int seed, int fluid)
        {
            int rockId = chunks[bedTop / ChunkSize].Data[ChunkIndex3d(localX, bedTop % ChunkSize, localZ)];
            (int gravel, int sand) = bed.LooseFor(rockId);
            int loose = tile.Velocity[river.Point] >= RiverBed.GravelVelocity ? gravel : sand;
            if (loose != 0)
            {
                for (int y = bedTop; y > bedTop - RiverBed.BedLayers && y > 0; y--)
                {
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                    if (data[index] == rockId)
                    {
                        data[index] = loose;
                    }
                }
            }

            if (bed.LooseFor(rockId).Gravel != 0 && bedTop + (planner.World.HillStreams ? 2 : 1) <= waterTop && RiverBed.HasBoulder(seed, x, z, tile.Slope[river.Point]))
            {
                IChunkBlocks data = chunks[(bedTop + 1) / ChunkSize].Data;
                int index = ChunkIndex3d(localX, (bedTop + 1) % ChunkSize, localZ);
                data.SetFluid(index, bedTop + 1 == waterTop ? 0 : fluid);
                data[index] = rockId;
            }
        }

        /// <summary>
        /// Where a neighbouring channel column holds water two or more blocks higher (the lip of a step), hangs falling
        /// water over this column's water up to the lip's level, so the stream pours over the step. Returns the top
        /// of the falling water, or the water top when there is none.
        /// </summary>
        private int Waterfall(IServerChunk[] chunks, RiverTile tile, int x, int z, int localX, int localZ, int waterTop, int topY, bool debugTint)
        {
            int fallingId = water.Falling(debugTint);
            if (fallingId == 0)
            {
                return waterTop;
            }

            int lip = waterTop;
            (int Dx, int Dz)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
            foreach ((int dx, int dz) in sides)
            {
                RiverColumn next = tile.Query(x + dx, z + dz);
                if (next.InChannel && !next.InLake)
                {
                    lip = Math.Max(lip, next.WaterY);
                }
            }

            if (lip - waterTop < 2)
            {
                return waterTop;
            }

            int top = waterTop;
            for (int y = waterTop + 1; y <= Math.Min(lip, topY); y++)
            {
                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                if (data[index] != 0)
                {
                    break;
                }

                data.SetFluid(index, fallingId);
                top = y;
            }

            return top;
        }

        /// <summary>The top of the water: water, or ice on cold rivers.</summary>
        private static void SetTop(IServerChunk[] chunks, int localX, int localZ, int waterTop, int topFluid)
        {
            IChunkBlocks data = chunks[waterTop / ChunkSize].Data;
            int index = ChunkIndex3d(localX, waterTop % ChunkSize, localZ);
            if (data[index] != 0)
            {
                return;
            }

            data.SetFluid(index, topFluid);
        }

        /// <summary>
        /// Puts a sunken channel column back after vanilla's soil layers: bed and water. Plants vanilla
        /// set on top of ground it raised are removed with it.
        /// </summary>
        internal void Refill(IServerChunk[] chunks, SunkenColumn sunken)
        {
            int localX = sunken.Column % ChunkSize;
            int localZ = sunken.Column / ChunkSize;
            for (int y = sunken.BedTop + 1; y <= sunken.WaterTop; y++)
            {
                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                data[index] = 0;
                data.SetFluid(index, y == sunken.WaterTop ? sunken.TopFluid : sunken.Fluid);
            }

            int above = sunken.WaterTop + 1;
            if (above < chunks.Length * ChunkSize)
            {
                IChunkBlocks data = chunks[above / ChunkSize].Data;
                int index = ChunkIndex3d(localX, above % ChunkSize, localZ);
                int blockId = data[index];
                if (blockId != 0 && sapi.World.Blocks[blockId].BlockMaterial == EnumBlockMaterial.Plant)
                {
                    data[index] = 0;
                }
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

        /// <summary>Water below the top block.</summary>
        public int Fluid;

        /// <summary>Top block of the water: water or ice.</summary>
        public int TopFluid;
    }
}
