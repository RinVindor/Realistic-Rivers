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

        /// <summary>Bare gravel bars of the chunks between the carving and <see cref="RiverRefillSystem"/>, which lays their gravel.</summary>
        internal ConcurrentDictionary<long, List<BarColumn>> GravelBars { get; } = new ConcurrentDictionary<long, List<BarColumn>>();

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

        /// <summary>
        /// Writes the rivers into a chunk column: for each block column, reads what is there, asks the column outcome
        /// what the river does to it, and sets the blocks and height maps to match.
        /// </summary>
        private bool Carve(IChunkColumnGenerateRequest request, RiverTile tile)
        {
            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            ushort[] terrainHeight = mapChunk.WorldGenTerrainHeightMap;
            ushort[] rainHeight = mapChunk.RainHeightMap;
            int seaLevel = sapi.World.SeaLevel;
            int baseX = request.ChunkX * ChunkSize;
            int baseZ = request.ChunkZ * ChunkSize;
            bool changed = false;
            List<SunkenColumn> sunken = null;
            List<BarColumn> bars = null;
            int highestRain = mapChunk.YMax;
            bool debugTint = planner.Tint?.Debug ?? false;
            int vanillaStill = planner.Vanilla?.On == true ? planner.Vanilla.StillId : 0;
            int[] climateCorners = RiverBed.ClimateCorners(mapChunk, request.ChunkX, request.ChunkZ, sapi.WorldManager.RegionSize);
            var rules = new ColumnRules
            {
                SeaLevel = seaLevel,
                TopY = chunks.Length * ChunkSize - 2,
                Seed = planner.Settings.Seed,
                PondBanks = planner.World.PondBanks,
                FillPonds = planner.World.FillPonds && !planner.World.WholePonds,
                FeatheredFill = planner.World.FillRaisedPonds,
                Waterfalls = planner.World.WholePonds,
                MarshFlow = planner.World.MarshFlow,
                BankedLakes = planner.World.OwnTerrain && planner.World.BankedLakes,
                RaisedLakes = planner.World.OwnTerrain && planner.World.RaisedLakes,
                WholeLakes = planner.World.OwnTerrain && planner.World.RaisedLakes && planner.World.WholeLakes,
                OpenSeaMouths = planner.World.OpenSeaMouths && saltWaterBlockId != 0,
                OpenIntoWater = planner.World.OpenIntoWater,
                OpenLakeMouths = planner.World.OpenLakeMouths,
                VanillaWater = vanillaStill != 0,
                HillStreams = planner.World.HillStreams,
                HeldLips = planner.World.RiverLandforms,
            };

            // The column being read: the freezing test reads the climate at its place in the chunk.
            int localX = 0;
            int localZ = 0;
            System.Func<int, bool> freezesAt = y => bed.IceBlockId != 0 && RiverBed.Freezes(climateCorners, localX, localZ, y, seaLevel);
            for (localZ = 0; localZ < ChunkSize; localZ++)
            {
                for (localX = 0; localX < ChunkSize; localX++)
                {
                    int column = localZ * ChunkSize + localX;
                    var read = new ColumnRead
                    {
                        X = baseX + localX,
                        Z = baseZ + localZ,
                        GroundY = terrainHeight[column],
                        RainY = rainHeight[column],
                        FreezesAt = freezesAt,
                    };
                    read.SaltAtSeaLevel = ColumnOutcome.NeedsSeaCheck(read.GroundY, rules) && IsSea(chunks, localX, localZ, seaLevel - 1);
                    ColumnOutcome outcome = ColumnOutcome.At(tile, read, rules);
                    if (outcome.Change == ColumnChange.None)
                    {
                        continue;
                    }

                    int fluid = outcome.Water switch
                    {
                        WaterKind.None => 0,
                        WaterKind.VanillaStill => vanillaStill,
                        _ => water.For(outcome.Water, outcome.River, debugTint),
                    };
                    int topFluid = outcome.IceOnTop ? bed.IceBlockId : fluid;
                    if (outcome.Reshape)
                    {
                        ApplyColumn(chunks, localX, localZ, read.GroundY, outcome.SolidTop, outcome.WaterTop, fluid);
                        ClearFluid(chunks, localX, localZ, Math.Max(outcome.SolidTop, outcome.WaterTop) + 1, outcome.ClearTo);
                        terrainHeight[column] = (ushort)outcome.SolidTop;
                        changed = true;
                    }

                    if (outcome.DressBed)
                    {
                        Dress(chunks, tile, outcome, localX, localZ, fluid);
                    }

                    if (outcome.LayTop)
                    {
                        SetTop(chunks, localX, localZ, outcome.WaterTop, topFluid);
                    }

                    if (outcome.GravelBar)
                    {
                        int rock = chunks[outcome.SolidTop / ChunkSize].Data[ChunkIndex3d(localX, outcome.SolidTop % ChunkSize, localZ)];
                        (int gravel, _) = bed.LooseFor(rock);
                        if (gravel != 0)
                        {
                            bars ??= new List<BarColumn>();
                            bars.Add(new BarColumn { Column = column, Top = outcome.SolidTop, Gravel = gravel });
                        }
                    }

                    int fallTop = outcome.WaterTop;
                    if (outcome.FallTo > outcome.WaterTop)
                    {
                        fallTop = Waterfall(chunks, localX, localZ, outcome.WaterTop, outcome.FallTo, debugTint);
                    }

                    if (outcome.Sunken)
                    {
                        sunken ??= new List<SunkenColumn>();
                        sunken.Add(new SunkenColumn { Column = column, BedTop = outcome.SolidTop, WaterTop = outcome.WaterTop, Fluid = fluid, TopFluid = topFluid });
                    }

                    if (outcome.Change == ColumnChange.LakeBank)
                    {
                        rainHeight[column] = (ushort)outcome.SolidTop;
                    }
                    else if (outcome.Change == ColumnChange.Carve)
                    {
                        int rainTop = Math.Max(outcome.SolidTop, fallTop);
                        rainHeight[column] = (ushort)rainTop;
                        highestRain = Math.Max(highestRain, rainTop);
                    }
                }
            }

            mapChunk.YMax = (ushort)highestRain;
            if (sunken != null)
            {
                SunkenBeds[ChunkKey(request.ChunkX, request.ChunkZ)] = sunken;
            }

            if (bars != null)
            {
                GravelBars[ChunkKey(request.ChunkX, request.ChunkZ)] = bars;
            }

            return changed;
        }

        /// <summary>Lays the gravel of a braided reach's bar over the soil the game put there, and takes off the plants on it.</summary>
        internal void LayBar(IServerChunk[] chunks, BarColumn bar)
        {
            int localX = bar.Column % ChunkSize;
            int localZ = bar.Column / ChunkSize;
            for (int y = bar.Top; y > bar.Top - RiverBed.BedLayers && y > 0; y--)
            {
                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
                EnumBlockMaterial material = sapi.World.Blocks[data[index]].BlockMaterial;
                if (material is not (EnumBlockMaterial.Soil or EnumBlockMaterial.Stone or EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel))
                {
                    return;
                }

                data[index] = bar.Gravel;
            }

            ClearPlant(chunks, localX, localZ, bar.Top + 1);
        }

        /// <summary>Takes away a plant standing at a height.</summary>
        private void ClearPlant(IServerChunk[] chunks, int localX, int localZ, int y)
        {
            if (y >= chunks.Length * ChunkSize)
            {
                return;
            }

            IChunkBlocks data = chunks[y / ChunkSize].Data;
            int index = ChunkIndex3d(localX, y % ChunkSize, localZ);
            int blockId = data[index];
            if (blockId != 0 && sapi.World.Blocks[blockId].BlockMaterial == EnumBlockMaterial.Plant)
            {
                data[index] = 0;
            }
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

        /// <summary>Takes away the water between two heights (inclusive): a lake's, left hanging over a channel cut under it.</summary>
        private static void ClearFluid(IServerChunk[] chunks, int localX, int localZ, int fromY, int toY)
        {
            for (int y = fromY; y <= toY; y++)
            {
                chunks[y / ChunkSize].Data.SetFluid(ChunkIndex3d(localX, y % ChunkSize, localZ), 0);
            }
        }

        /// <summary>
        /// Loose bed and boulders for a channel column: the top bed blocks become gravel or sand of their own rock,
        /// chosen by the flow speed, and a boulder of that rock stands on the bed where the outcome puts one.
        /// </summary>
        private void Dress(IServerChunk[] chunks, RiverTile tile, ColumnOutcome outcome, int localX, int localZ, int fluid)
        {
            int bedTop = outcome.SolidTop;
            int rockId = chunks[bedTop / ChunkSize].Data[ChunkIndex3d(localX, bedTop % ChunkSize, localZ)];
            (int gravel, int sand) = bed.LooseFor(rockId);
            int loose = tile.Velocity[outcome.River.Point] >= RiverBed.GravelVelocity ? gravel : sand;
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

            if (outcome.BoulderSpot && gravel != 0)
            {
                IChunkBlocks data = chunks[(bedTop + 1) / ChunkSize].Data;
                int index = ChunkIndex3d(localX, (bedTop + 1) % ChunkSize, localZ);
                data.SetFluid(index, bedTop + 1 == outcome.WaterTop ? 0 : fluid);
                data[index] = rockId;
            }
        }

        /// <summary>
        /// Hangs falling water over a column's water, up to the height the outcome gives or the first block in the way.
        /// Returns the top of the falling water, or the water top when there is none.
        /// </summary>
        private int Waterfall(IServerChunk[] chunks, int localX, int localZ, int waterTop, int fallTo, bool debugTint)
        {
            int fallingId = water.Falling(debugTint);
            if (fallingId == 0)
            {
                return waterTop;
            }

            int top = waterTop;
            for (int y = waterTop + 1; y <= fallTo; y++)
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

            ClearPlant(chunks, localX, localZ, sunken.WaterTop + 1);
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
