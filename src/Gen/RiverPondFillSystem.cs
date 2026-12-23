using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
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

        /// <summary>Blocks searched around the chunk for the rest of a pond (one chunk each way, like vanilla's ponds).</summary>
        private const int SearchMargin = 32;

        private ICoreServerAPI sapi;
        private IWorldGenBlockAccessor blockAccessor;
        private RiverPlannerSystem planner;
        private bool[] pondFluid;
        private bool[] saltFluid;
        private int defaultSoilId;
        private readonly ConcurrentDictionary<int, int> grassTopFor = new ConcurrentDictionary<int, int>();
        private int failuresLogged;
        private long columnsFilled;

        private long pondsSeen;
        private long pondsFilled;
        private long pondsTooFar;
        private long lakesSeen;
        private long lakeShoreColumns;
        private long chunksWithoutAccessor;

        /// <summary>Whole-pond filling counts since the server started, for the test run.</summary>
        public long PondsSeen => Interlocked.Read(ref pondsSeen);

        public long PondsFilled => Interlocked.Read(ref pondsFilled);

        public long PondsTooFar => Interlocked.Read(ref pondsTooFar);

        public long LakesSeen => Interlocked.Read(ref lakesSeen);

        public long LakeShoreColumns => Interlocked.Read(ref lakeShoreColumns);

        public long ChunksWithoutAccessor => Interlocked.Read(ref chunksWithoutAccessor);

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
            api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(true));
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Vegetation, "standard");
        }

        private void OnInitWorldGen()
        {
            planner ??= sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            var blocks = sapi.World.Blocks;
            pondFluid = new bool[blocks.Count];
            saltFluid = new bool[blocks.Count];
            for (int id = 0; id < blocks.Count; id++)
            {
                AssetLocation code = blocks[id]?.Code;
                if (code == null || code.Domain != "game")
                {
                    continue;
                }

                // Vanilla's still water and its ice; never this mod's own river water. Salt water too only with
                // whole-pond filling: vanilla floods coastal lowland hollows with salt water, and those crowd rivers too
                // (the sea itself is kept by the size and lake tests).
                pondFluid[id] = code.Path.StartsWith("water-still-", StringComparison.Ordinal) || code.Path.StartsWith("lakeice", StringComparison.Ordinal);
                saltFluid[id] = code.Path.StartsWith("saltwater-still-", StringComparison.Ordinal);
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

            if (!tile.HasRiversInChunk(request.ChunkX, request.ChunkZ))
            {
                return;
            }

            if (tiles.World.WholePonds)
            {
                if (blockAccessor == null)
                {
                    Interlocked.Increment(ref chunksWithoutAccessor);
                    return;
                }

                FillWholePonds(request.Chunks, tiles, baseX, baseZ);
            }
            else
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

        /// <summary>
        /// Finds each pond whose surface lies in this chunk (searching one chunk further each way for the rest of it)
        /// and fills it whole when any part of it lies within <see cref="ChannelShape.PondTouchReach"/> of a flowing
        /// channel, with the soil of its own shore. Ponds too big or reaching past the search area are lakes and stay.
        /// The neighbouring chunks see the same pond, so they decide the same way.
        /// </summary>
        private void FillWholePonds(IServerChunk[] chunks, TileCache tiles, int baseX, int baseZ)
        {
            ushort[] rainHeight = chunks[0].MapChunk.RainHeightMap;
            var seen = new HashSet<long>();
            var pos = new BlockPos(0, 0, 0);
            long filled = 0;
            for (int column = 0; column < ChunkSize * ChunkSize; column++)
            {
                int x = baseX + column % ChunkSize;
                int z = baseZ + column / ChunkSize;
                int surface = rainHeight[column];
                if (seen.Contains(Key(x, z)) || surface <= 0 || !IsPondAt(pos.Set(x, surface, z)))
                {
                    continue;
                }

                List<(int X, int Z)> pond = FloodPond(x, z, surface, baseX, baseZ, seen, pos, out bool lake);
                Interlocked.Increment(ref pondsSeen);
                if (lake)
                {
                    Interlocked.Increment(ref lakesSeen);
                    if (tiles.World.RiversJoinLakes && !(tiles.World.BankedPonds && surface >= planner.Settings.SeaLevel))
                    {
                        // The river runs into the lake and out at its outlet; the lake keeps its own shore.
                        continue;
                    }

                    // Too big to fill: only its shore along a flowing river is filled, so the river runs between
                    // banks of land with the lake beyond, never straight against still water. With banked ponds this
                    // also goes for lakes above the sea, which the planner does not see and no river joins.
                    List<(int X, int Z)> inChunk = FloodInChunk(x, z, surface, baseX, baseZ, seen, pos);
                    long shoreFilled = FillPond(LakeShore(tiles, inChunk, surface, tiles.World.BankedPonds && surface >= planner.Settings.SeaLevel), surface, pos);
                    Interlocked.Add(ref lakeShoreColumns, shoreFilled);
                    filled += shoreFilled;
                    continue;
                }

                if (!TouchesRiver(tiles, pond, tiles.World.RiversJoinLakes))
                {
                    Interlocked.Increment(ref pondsTooFar);
                    if (tiles.World.BankedPonds && (!tiles.World.OpenIntoWater || surface >= planner.Settings.SeaLevel))
                    {
                        // Too far to fill whole, but its edge may still lie on the river's bank: that strip is filled
                        // into a shore, leaving the rest of the pond beyond it. Where rivers open into water, only ponds
                        // above the sea are, whose water would otherwise stand above the cut bank.
                        long bankFilled = FillPond(LakeShore(tiles, pond, surface, true), surface, pos);
                        Interlocked.Add(ref lakeShoreColumns, bankFilled);
                        filled += bankFilled;
                    }

                    continue;
                }

                Interlocked.Increment(ref pondsFilled);
                filled += FillPond(pond, surface, pos);
            }

            if (filled > 0)
            {
                Interlocked.Add(ref columnsFilled, filled);
            }
        }

        private static long Key(int x, int z)
        {
            return ((long)x << 32) | (uint)z;
        }

        /// <summary>All columns of the pond around a start column, by its surface level; lake if too big or cut off by the search area.</summary>
        private List<(int X, int Z)> FloodPond(int startX, int startZ, int surface, int baseX, int baseZ, HashSet<long> seen, BlockPos pos, out bool lake)
        {
            lake = false;
            var pond = new List<(int X, int Z)>();
            var queue = new Queue<(int X, int Z)>();
            queue.Enqueue((startX, startZ));
            seen.Add(Key(startX, startZ));
            (int Dx, int Dz)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
            while (queue.Count > 0)
            {
                (int x, int z) = queue.Dequeue();
                pond.Add((x, z));
                if (pond.Count > ChannelShape.MaxFilledPondColumns)
                {
                    lake = true;
                    return pond;
                }

                foreach ((int dx, int dz) in sides)
                {
                    int nx = x + dx;
                    int nz = z + dz;
                    if (seen.Contains(Key(nx, nz)) || !IsPondAt(pos.Set(nx, surface, nz)))
                    {
                        continue;
                    }

                    if (nx < baseX - SearchMargin || nz < baseZ - SearchMargin || nx >= baseX + ChunkSize + SearchMargin || nz >= baseZ + ChunkSize + SearchMargin)
                    {
                        lake = true;
                        return pond;
                    }

                    seen.Add(Key(nx, nz));
                    queue.Enqueue((nx, nz));
                }
            }

            return pond;
        }

        /// <summary>The columns of a lake inside this chunk connected to a start column (all marked seen).</summary>
        private List<(int X, int Z)> FloodInChunk(int startX, int startZ, int surface, int baseX, int baseZ, HashSet<long> seen, BlockPos pos)
        {
            var columns = new List<(int X, int Z)>();
            var queue = new Queue<(int X, int Z)>();
            var visited = new HashSet<long> { Key(startX, startZ) };
            queue.Enqueue((startX, startZ));
            (int Dx, int Dz)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
            while (queue.Count > 0)
            {
                (int x, int z) = queue.Dequeue();
                columns.Add((x, z));
                seen.Add(Key(x, z));
                foreach ((int dx, int dz) in sides)
                {
                    int nx = x + dx;
                    int nz = z + dz;
                    if (nx < baseX || nz < baseZ || nx >= baseX + ChunkSize || nz >= baseZ + ChunkSize || !visited.Add(Key(nx, nz)) || !IsPondAt(pos.Set(nx, surface, nz)))
                    {
                        continue;
                    }

                    queue.Enqueue((nx, nz));
                }
            }

            return columns;
        }

        /// <summary>
        /// The columns of a lake that lie within its shore band of a flowing channel: <see cref="ChannelShape.LakeShoreReach"/>
        /// blocks beyond the channel edge, wandering with slow noise so the new shore is not a straight line. With wholeBank,
        /// the band covers the river's whole bank (<see cref="ChannelShape.BankReach"/>, wandering only further out). On
        /// own land whose rivers know its lakes above sea level, a lake the river meets at its own level (it runs into or out
        /// of it) gets no shore filled: the river and the lake are one water there.
        /// </summary>
        private List<(int X, int Z)> LakeShore(TileCache tiles, List<(int X, int Z)> columns, int surface, bool wholeBank = false)
        {
            bool raisedLakes = tiles.World.OwnTerrain && tiles.World.RaisedLakes && surface >= planner.Settings.SeaLevel;
            bool wholeLakes = raisedLakes && tiles.World.WholeLakes;
            var shore = new List<(int X, int Z)>();
            int seed = planner.Settings.Seed;
            RiverTile tile = null;
            foreach ((int x, int z) in columns)
            {
                if (tile == null || !tile.Contains(x, z))
                {
                    tile = tiles.GetForBlock(x, z);
                }

                double wander = ValueNoise.Sample(seed + 7717, x, z, 48);
                double reach = wholeBank
                    ? ChannelShape.BankReach * (1 + ChannelShape.PondFillWander * wander)
                    : ChannelShape.LakeShoreReach * (1 - ChannelShape.PondFillWander + 2 * ChannelShape.PondFillWander * wander);
                RiverColumn river = tile.Query(x, z, reach);
                if (river.Found && !river.InLake && !river.InChannel && river.DistanceFromEdge <= reach && !PondFill.InKeptLake(tile, seed, x, z, true) && !(raisedLakes && Math.Abs(river.WaterY - surface) <= 1) && !(wholeLakes && river.UnderLake))
                {
                    shore.Add((x, z));
                }
            }

            return shore;
        }

        /// <summary>True when any column of the pond lies within reach of a flowing (not lake) channel, outside the channel.</summary>
        /// <param name="keepCrossed">When set, a pond that a river runs through (its course crosses the pond as still
        /// water) is never filled, so the river joins it and leaves at its outlet.</param>
        private static bool TouchesRiver(TileCache tiles, List<(int X, int Z)> pond, bool keepCrossed)
        {
            RiverTile tile = null;
            bool touches = false;
            foreach ((int x, int z) in pond)
            {
                if (tile == null || !tile.Contains(x, z))
                {
                    tile = tiles.GetForBlock(x, z);
                }

                RiverColumn river = tile.Query(x, z, ChannelShape.PondTouchReach);
                if (!river.Found || river.DistanceFromEdge > ChannelShape.PondTouchReach)
                {
                    continue;
                }

                if (river.InLake)
                {
                    if (keepCrossed)
                    {
                        return false;
                    }

                    continue;
                }

                touches = true;
                if (!keepCrossed)
                {
                    return true;
                }
            }

            return touches;
        }

        /// <summary>
        /// Fills every column of a pond from its floor to its surface with the ground of the nearest shore columns (their
        /// top block on top, the block under it below), mixing between them where the shore changes. Stones and
        /// plants standing in the water go too. Returns the columns filled.
        /// </summary>
        private long FillPond(List<(int X, int Z)> pond, int surface, BlockPos pos)
        {
            var inPond = new HashSet<long>();
            foreach ((int x, int z) in pond)
            {
                inPond.Add(Key(x, z));
            }

            List<(int X, int Z, int Top, int Under)> shore = ShoreSamples(pond, inPond, pos);
            long filled = 0;
            foreach ((int x, int z) in pond)
            {
                (int top, int under) = NearestShore(shore, x, z);
                int floorY = surface;
                while (floorY > 1 && IsPondAt(pos.Set(x, floorY, z)))
                {
                    floorY--;
                }

                for (int y = floorY + 1; y <= surface; y++)
                {
                    pos.Set(x, y, z);
                    blockAccessor.SetBlock(0, pos, BlockLayersAccess.Fluid);
                    blockAccessor.SetBlock(y == surface ? top : under, pos, BlockLayersAccess.Solid);
                }

                pos.Set(x, surface + 1, z);
                Block above = blockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
                if (above != null && above.BlockId != 0 && above.BlockMaterial == EnumBlockMaterial.Plant)
                {
                    blockAccessor.SetBlock(0, pos, BlockLayersAccess.Solid);
                }

                IMapChunk mapChunk = blockAccessor.GetMapChunk(x / ChunkSize, z / ChunkSize);
                if (mapChunk != null)
                {
                    int index = (z % ChunkSize) * ChunkSize + x % ChunkSize;
                    mapChunk.RainHeightMap[index] = (ushort)surface;
                    mapChunk.WorldGenTerrainHeightMap[index] = (ushort)surface;
                }

                filled++;
            }

            return filled;
        }

        /// <summary>The top two blocks of each dry column next to the pond whose top is soil, sand, gravel or peat.</summary>
        private List<(int X, int Z, int Top, int Under)> ShoreSamples(List<(int X, int Z)> pond, HashSet<long> inPond, BlockPos pos)
        {
            var samples = new List<(int X, int Z, int Top, int Under)>();
            var done = new HashSet<long>();
            (int Dx, int Dz)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
            foreach ((int x, int z) in pond)
            {
                foreach ((int dx, int dz) in sides)
                {
                    int nx = x + dx;
                    int nz = z + dz;
                    long key = Key(nx, nz);
                    if (inPond.Contains(key) || !done.Add(key))
                    {
                        continue;
                    }

                    IMapChunk mapChunk = blockAccessor.GetMapChunk(nx / ChunkSize, nz / ChunkSize);
                    if (mapChunk == null)
                    {
                        continue;
                    }

                    int y = mapChunk.RainHeightMap[(nz % ChunkSize) * ChunkSize + nx % ChunkSize];
                    if (IsPondAt(pos.Set(nx, y, nz)))
                    {
                        // More of the same water (a lake beyond a filled shore): its floor is no shore.
                        continue;
                    }

                    for (int depth = 0; depth < 3 && y > 1; depth++, y--)
                    {
                        Block top = blockAccessor.GetBlock(pos.Set(nx, y, nz), BlockLayersAccess.Solid);
                        if (IsGround(top))
                        {
                            Block under = blockAccessor.GetBlock(pos.Set(nx, y - 1, nz), BlockLayersAccess.Solid);
                            samples.Add((nx, nz, top.BlockId, IsGround(under) ? under.BlockId : UnderFor(top.BlockId)));
                            break;
                        }

                        if (top != null && top.BlockId != 0 && top.BlockMaterial != EnumBlockMaterial.Plant && top.BlockMaterial != EnumBlockMaterial.Leaves)
                        {
                            break;
                        }
                    }
                }
            }

            return samples;
        }

        private static bool IsGround(Block block)
        {
            return block != null && block.BlockId != 0 && (block.BlockMaterial == EnumBlockMaterial.Soil || block.BlockMaterial == EnumBlockMaterial.Sand || block.BlockMaterial == EnumBlockMaterial.Gravel);
        }

        /// <summary>The block under a top block: the same soil without grass, or the block itself.</summary>
        private int UnderFor(int topId)
        {
            Block top = sapi.World.Blocks[topId];
            if (top.Variant?["grasscoverage"] != null)
            {
                return sapi.World.GetBlock(top.CodeWithVariant("grasscoverage", "none"))?.BlockId ?? topId;
            }

            return topId;
        }

        /// <summary>
        /// The shore ground for a pond column: one of the three nearest shore samples, picked by position, so where
        /// the shore changes the fill mixes between its kinds. Plain soil when the pond has no soil shore.
        /// </summary>
        private (int Top, int Under) NearestShore(List<(int X, int Z, int Top, int Under)> shore, int x, int z)
        {
            if (shore.Count == 0)
            {
                return (TopFor(defaultSoilId), defaultSoilId);
            }

            int a = -1;
            int b = -1;
            int c = -1;
            long da = long.MaxValue;
            long db = long.MaxValue;
            long dc = long.MaxValue;
            for (int i = 0; i < shore.Count; i++)
            {
                long dx = shore[i].X - x;
                long dz = shore[i].Z - z;
                long d = dx * dx + dz * dz;
                if (d < da)
                {
                    (c, dc) = (b, db);
                    (b, db) = (a, da);
                    (a, da) = (i, d);
                }
                else if (d < db)
                {
                    (c, dc) = (b, db);
                    (b, db) = (i, d);
                }
                else if (d < dc)
                {
                    (c, dc) = (i, d);
                }
            }

            double pick = ValueNoise.Hash(planner.Settings.Seed + 4243, x, z);
            int chosen = pick < 0.6 || b < 0 ? a : pick < 0.85 || c < 0 ? b : c;
            return (shore[chosen].Top, shore[chosen].Under);
        }

        /// <summary>True when the fluid at a position is vanilla pond water or pond ice (whatever stands in it).</summary>
        private bool IsPondAt(BlockPos pos)
        {
            Block fluid = blockAccessor.GetBlock(pos, BlockLayersAccess.Fluid);
            return fluid != null && fluid.BlockId > 0 && fluid.BlockId < pondFluid.Length && (pondFluid[fluid.BlockId] || saltFluid[fluid.BlockId]);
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
