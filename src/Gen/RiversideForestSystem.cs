using System;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Grows woodland along rivers and on the floors of valleys with streams (see <see cref="Riverside"/>), in worlds
    /// locked with <see cref="WorldRiverSettings.RiversideForest"/>. In dry country the watered ground first turns to
    /// grassy soil with reeds at the water's edge, after the game has laid its soil in the terrain pass. In the vegetation
    /// pass trees and shrubs are added ahead of the game's own, only as many as the game's forest there is short of.
    /// </summary>
    public class RiversideForestSystem : ModSystem
    {
        private const int ChunkSize = 32;

        /// <summary>Spots tried for a tree in each chunk column, about as many as the game tries.</summary>
        private const int TreeTries = 70;

        /// <summary>Spots tried for a shrub in each chunk column.</summary>
        private const int ShrubTries = 24;

        /// <summary>Coldest mean temperature, in °C, trees grow at by the water; in colder places only shrubs do.</summary>
        private const double ColdestTrees = -7;

        /// <summary>Coldest mean temperature, in °C, dry ground turns to grass at.</summary>
        private const double ColdestGrass = -4;

        /// <summary>Dryness from which the ground beside the water is changed; moister land has grass already.</summary>
        private const double DryGround = 0.15;

        /// <summary>Share of a riverside from which its ground is soil.</summary>
        private const double SoilShare = 0.3;

        /// <summary>Blocks of soil laid under the grass.</summary>
        private const int SoilDepth = 3;

        private ICoreServerAPI sapi;
        private RiverPlannerSystem planner;
        private OwnTerrainSystem terrain;
        private ModSystemWorldGenStructures structures;
        private IWorldGenBlockAccessor blockAccessor;
        private int richGrassId;
        private int poorGrassId;
        private int richSoilId;
        private int poorSoilId;
        private int[] tallGrass;
        private int warmReedId;
        private int coolReedId;
        private int failuresLogged;
        private long treesGrown;
        private long shrubsGrown;
        private long groundTurned;

        /// <summary>Riverside trees grown since the server started.</summary>
        public long TreesGrown => Interlocked.Read(ref treesGrown);

        /// <summary>Riverside shrubs grown since the server started.</summary>
        public long ShrubsGrown => Interlocked.Read(ref shrubsGrown);

        /// <summary>Columns of dry ground turned to grassy soil since the server started.</summary>
        public long GroundTurned => Interlocked.Read(ref groundTurned);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>
        /// In the terrain pass after the game's soil (0.4), the river refill (0.41) and the shores' sand (0.42); in the
        /// vegetation pass before the game's own plants (0.5), which then leave room for these.
        /// </summary>
        public override double ExecuteOrder()
        {
            return 0.43;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(OnInitWorldGen, "standard");
            api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(true));
            api.Event.ChunkColumnGeneration(OnTerrain, EnumWorldGenPass.Terrain, "standard");
            api.Event.ChunkColumnGeneration(OnVegetation, EnumWorldGenPass.Vegetation, "standard");
        }

        private void OnInitWorldGen()
        {
            planner = sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            terrain = sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            structures = sapi.ModLoader.GetModSystem<ModSystemWorldGenStructures>();
            richGrassId = IdOf("soil-medium-normal");
            poorGrassId = IdOf("soil-low-normal");
            richSoilId = IdOf("soil-medium-none");
            poorSoilId = IdOf("soil-low-none");
            tallGrass = new[] { IdOf("tallgrass-short-free"), IdOf("tallgrass-mediumshort-free"), IdOf("tallgrass-medium-free"), IdOf("tallgrass-tall-free") };
            warmReedId = IdOf("tallplant-papyrus-land-normal-free");
            coolReedId = IdOf("tallplant-coopersreed-land-normal-free");
        }

        private int IdOf(string code)
        {
            return sapi.World.GetBlock(new AssetLocation("game", code))?.BlockId ?? 0;
        }

        /// <summary>The river plan of a chunk's tile where riversides are grown, or null.</summary>
        private RiverTile TileFor(IChunkColumnGenerateRequest request, bool terrainPass)
        {
            TileCache tiles = planner?.Tiles;
            if (tiles == null || !tiles.World.RiversideForest || !tiles.World.CarveRivers || !TerraGenConfig.GenerateVegetation)
            {
                return null;
            }

            try
            {
                return tiles.GetForBlock(request.ChunkX * ChunkSize, request.ChunkZ * ChunkSize);
            }
            catch (Exception e)
            {
                // Cut short in the terrain pass by the game closing: the column is made again next time.
                bool madeAgain = terrainPass && planner.Failures.Stopping;
                if (!madeAgain && Interlocked.Increment(ref failuresLogged) <= 3)
                {
                    sapi.Logger.Error("[realisticrivers] Planning the rivers for chunk {0}, {1} failed; it gets no riverside plants: {2}", request.ChunkX, request.ChunkZ, e.GetBaseException());
                }

                return null;
            }
        }

        /// <summary>What waters a chunk's ground: its rivers, and on the mod's own land its valleys' streams.</summary>
        private Water WaterFor(IChunkColumnGenerateRequest request, RiverTile tile)
        {
            SimulatedLand land = terrain?.Land;
            bool valleys = false;
            if (land != null && land.World.Valleys)
            {
                // A valley's floor is at most this wide each side of its stream; most chunks lie clear of any.
                (double distance, double areaKm2) = land.World.StreamAt((request.ChunkX + 0.5) * ChunkSize, (request.ChunkZ + 0.5) * ChunkSize);
                valleys = areaKm2 > Riverside.LeastValleyKm2 / 2 && distance < 120;
            }

            return new Water(tile, valleys ? land : null, land?.Shores, planner.Settings.Seed, sapi.World.SeaLevel, tile.HasRiversideInChunk(request.ChunkX, request.ChunkZ));
        }

        private void OnTerrain(IChunkColumnGenerateRequest request)
        {
            RiverTile tile = TileFor(request, true);
            if (tile == null || richGrassId == 0 || poorGrassId == 0)
            {
                return;
            }

            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            ChunkClimate climate = ChunkClimate.Read(sapi, mapChunk, request.ChunkX, request.ChunkZ, terrain?.Land);
            if (!climate.Found || climate.At(ChunkSize / 2, ChunkSize / 2, sapi.World.SeaLevel).Dryness < DryGround / 2)
            {
                return;
            }

            Water water = WaterFor(request, tile);
            if (!water.Any)
            {
                return;
            }

            ushort[] rainHeight = mapChunk.RainHeightMap;
            int seed = planner.Settings.Seed;
            int topY = chunks.Length * ChunkSize - 2;
            long turned = 0;
            for (int i = 0; i < ChunkSize * ChunkSize; i++)
            {
                int localX = i % ChunkSize;
                int localZ = i / ChunkSize;
                int y = rainHeight[i];
                if (y <= SoilDepth || y >= topY)
                {
                    continue;
                }

                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int index = Index3d(i, y);
                EnumBlockMaterial material = sapi.World.Blocks[data.GetBlockIdUnsafe(index)].BlockMaterial;
                if (data.GetFluid(index) != 0 || !Loose(material))
                {
                    continue;
                }

                ChunkClimate.Spot spot = climate.At(localX, localZ, y);
                if (spot.Dryness < DryGround || spot.Temperature < ColdestGrass)
                {
                    continue;
                }

                int x = request.ChunkX * ChunkSize + localX;
                int z = request.ChunkZ * ChunkSize + localZ;
                double share = water.At(x, z, y, out double fromEdge, out _);

                // The edge of the grass is ragged, not a line.
                if (share < SoilShare + 0.4 * (ValueNoise.Sample(seed + 1741, x, z, 6) - 0.5) || water.OnBeach(x, z, y))
                {
                    continue;
                }

                bool rich = share > 0.7;
                data.SetBlockUnsafe(index, rich ? richGrassId : poorGrassId);
                for (int below = y - 1; below > y - SoilDepth; below--)
                {
                    IChunkBlocks lower = chunks[below / ChunkSize].Data;
                    int lowerIndex = Index3d(i, below);
                    if (!Loose(sapi.World.Blocks[lower.GetBlockIdUnsafe(lowerIndex)].BlockMaterial))
                    {
                        break;
                    }

                    lower.SetBlockUnsafe(lowerIndex, rich ? richSoilId : poorSoilId);
                }

                turned++;
                PlantGround(chunks, i, y + 1, x, z, share, fromEdge, spot.Temperature);
            }

            if (turned > 0)
            {
                Interlocked.Add(ref groundTurned, turned);
            }
        }

        /// <summary>Reeds at the water's edge and tall grass behind them, on ground just turned to grass.</summary>
        private void PlantGround(IServerChunk[] chunks, int column, int y, int x, int z, double share, double fromEdge, double temperature)
        {
            IChunkBlocks data = chunks[y / ChunkSize].Data;
            int index = Index3d(column, y);
            int seed = planner.Settings.Seed;
            int standing = data.GetBlockIdUnsafe(index);
            if (standing != 0 && sapi.World.Blocks[standing].BlockMaterial != EnumBlockMaterial.Plant)
            {
                return;
            }

            double roll = ValueNoise.Hash(seed + 1742, x, z);
            if (fromEdge < 3 && temperature > 3 && ValueNoise.Sample(seed + 1743, x, z, 14) > 0.52)
            {
                int reed = temperature >= 22 ? warmReedId : coolReedId;
                if (reed != 0 && roll < 0.7)
                {
                    data.SetBlockUnsafe(index, reed);
                    return;
                }
            }

            double height = ValueNoise.Sample(seed + 1744, x, z, 12);
            if (roll < 0.25 + 0.6 * share * height)
            {
                int grass = tallGrass[Math.Clamp((int)((0.55 * share + 0.6 * height) * tallGrass.Length), 0, tallGrass.Length - 1)];
                if (grass != 0)
                {
                    data.SetBlockUnsafe(index, grass);
                }
            }
        }

        private void OnVegetation(IChunkColumnGenerateRequest request)
        {
            RiverTile tile = TileFor(request, false);
            if (tile == null || blockAccessor == null)
            {
                return;
            }

            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            ChunkClimate climate = ChunkClimate.Read(sapi, mapChunk, request.ChunkX, request.ChunkZ, terrain?.Land);
            Water water = WaterFor(request, tile);
            if (!climate.Found || !water.Any)
            {
                return;
            }

            blockAccessor.BeginColumn();
            var random = new LCGRandom(planner.Settings.Seed + 1750);
            random.InitPositionSeed(request.ChunkX, request.ChunkZ);
            for (int k = 0; k < TreeTries + ShrubTries; k++)
            {
                TryGrow(request, mapChunk, climate, water, random, k >= TreeTries);
            }
        }

        /// <summary>Tries one spot of a chunk for a riverside tree or shrub.</summary>
        private void TryGrow(IChunkColumnGenerateRequest request, IMapChunk mapChunk, ChunkClimate climate, Water water, LCGRandom random, bool shrub)
        {
            int localX = random.NextInt(ChunkSize);
            int localZ = random.NextInt(ChunkSize);
            double chance = random.NextDouble();
            double kindRoll = random.NextDouble();
            double sizeRoll = random.NextDouble();
            int column = localZ * ChunkSize + localX;
            int y = mapChunk.RainHeightMap[column];
            if (y <= 0 || y >= blockAccessor.MapSizeY - 15)
            {
                return;
            }

            // Only on open ground: under a crown the rain height is that of the leaves.
            var pos = new BlockPos(request.ChunkX * ChunkSize + localX, y, request.ChunkZ * ChunkSize + localZ, 0);
            Block ground = blockAccessor.GetBlock(pos);
            if (ground.Fertility <= 0 || !Loose(ground.BlockMaterial) || blockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).BlockId != 0)
            {
                return;
            }

            double share = water.At(pos.X, pos.Z, y, out double fromEdge, out double waterside);
            if (share <= 0 || fromEdge < Riverside.ClearBank || water.OnBeach(pos.X, pos.Z, y))
            {
                return;
            }

            ChunkClimate.Spot spot = climate.At(localX, localZ, y);
            double extra = Riverside.ExtraTrees(share, spot.Forest, Riverside.GameTries(spot.Rain, spot.Warmth));
            bool cold = spot.Temperature < ColdestTrees;
            if (chance >= extra || (cold && !shrub))
            {
                return;
            }

            RiversideTrees.Kind kind = shrub || !planner.World.TreesByWater
                ? RiversideTrees.Pick(spot.Temperature, spot.Rain, kindRoll, shrub)
                : RiversideTrees.PickByWater(spot.Temperature, spot.Rain, kindRoll, waterside, HasWillow(sapi));
            if (kind == null || !sapi.World.TreeGenerators.TryGetValue(new AssetLocation("game", kind.Code), out ITreeGenerator generator))
            {
                return;
            }

            int category = kind.Shrub ? ModStdWorldGen.ShrubsHashCode : ModStdWorldGen.TreesHashCode;
            if (structures?.GetIntersectingStructure(pos.X, pos.Z, category) != null)
            {
                return;
            }

            // The tallest trees stand where the water is closest.
            var growth = new TreeGenParams
            {
                size = (float)(kind.Shrub ? 0.4 + 0.5 * sizeRoll : 0.45 + 0.3 * share + 0.35 * sizeRoll),
                mossGrowthChance = (float)Math.Clamp(0.6 * (spot.Rain - 0.35), 0, 0.4),
                skipForestFloor = kind.Shrub || spot.Dryness > 0.5,
                hemisphere = sapi.World.Calendar.GetHemisphere(pos),
            };
            generator.GrowTree(blockAccessor, pos, growth, random);
            Interlocked.Increment(ref kind.Shrub ? ref shrubsGrown : ref treesGrown);
        }

        /// <summary>Whether this version of the game has black willow.</summary>
        internal static bool HasWillow(ICoreServerAPI api)
        {
            // Q14: black willow came with 1.23.
            return api.World.TreeGenerators.ContainsKey(new AssetLocation("game", RiversideTrees.WillowCode));
        }

        private static bool Loose(EnumBlockMaterial material)
        {
            return material == EnumBlockMaterial.Soil || material == EnumBlockMaterial.Sand || material == EnumBlockMaterial.Gravel;
        }

        private static int Index3d(int column, int y)
        {
            return (y % ChunkSize * ChunkSize + column / ChunkSize) * ChunkSize + column % ChunkSize;
        }

        /// <summary>The water that reaches a chunk's ground.</summary>
        private readonly struct Water
        {
            private readonly RiverTile tile;
            private readonly SimulatedLand valleyLand;
            private readonly Shores shores;
            private readonly int seed;
            private readonly int seaLevel;
            private readonly bool rivers;

            public Water(RiverTile tile, SimulatedLand valleyLand, Shores shores, int seed, int seaLevel, bool rivers)
            {
                this.tile = tile;
                this.valleyLand = valleyLand;
                this.shores = shores;
                this.seed = seed;
                this.seaLevel = seaLevel;
                this.rivers = rivers;
            }

            public bool Any => rivers || valleyLand != null;

            /// <summary>
            /// How watered a column is, 0 to 1, by the nearest river or by its own valley, whichever waters it more; and its
            /// distance from the nearest channel's edge (very far without one) and how close to that river's water it
            /// stands (see <see cref="Riverside.Waterside"/>).
            /// </summary>
            public double At(int x, int z, int groundY, out double fromEdge, out double waterside)
            {
                double share = 0;
                waterside = 0;
                fromEdge = double.MaxValue;
                if (rivers)
                {
                    RiverColumn river = tile.QueryRiverside(x, z);
                    if (river.Found && !river.InLake)
                    {
                        fromEdge = river.DistanceFromEdge;
                        share = Riverside.RiverShare(seed, x, z, fromEdge, groundY - river.WaterY, river.HalfWidth);
                        waterside = Riverside.Waterside(fromEdge, groundY - river.WaterY, river.HalfWidth);
                    }
                }

                if (valleyLand != null && share < 0.75 && groundY >= seaLevel)
                {
                    (double distance, double areaKm2) = valleyLand.World.StreamAt(x, z);
                    if (areaKm2 > Riverside.LeastValleyKm2)
                    {
                        double aboveFloor = valleyLand.World.Shaped(x, z).Relief;
                        share = Math.Max(share, Riverside.ValleyShare(distance, areaKm2, aboveFloor));
                    }
                }

                return share;
            }

            /// <summary>Whether a column is part of a beach or its dunes, which salt and moving sand keep clear of trees.</summary>
            public bool OnBeach(int x, int z, int groundY)
            {
                if (shores == null || groundY > seaLevel + 16)
                {
                    return false;
                }

                Shores.Strand strand = shores.StrandAt(x, z);
                return strand.Found && strand.Beach > 0.5 && strand.Cliff < 0.5
                    && strand.Inland < Shores.BeachWidth(strand.Exposure) + Shores.DuneWidth(strand.Exposure);
            }
        }
    }
}
