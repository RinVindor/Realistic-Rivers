using System.Threading;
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
    /// Plants the coasts the waves shape (see <see cref="CoastPlants"/>), in worlds locked with
    /// <see cref="WorldRiverSettings.CoastPlants"/>: dune grass on beaches, dunes and barrier islands, and heath and low
    /// shrubs behind them and on cliff tops. Runs before the game's own plants in the vegetation pass, which leave
    /// alone the blocks taken here.
    /// </summary>
    public class CoastPlantSystem : ModSystem
    {
        private const int ChunkSize = 32;

        /// <summary>Highest ground above the sea, in blocks, coast plants are looked for on.</summary>
        private const int HighestCoast = 70;

        /// <summary>Warmest mean temperature, in °C, heath grows at; warmer coasts have shrubs alone.</summary>
        private const double WarmestHeath = 19;

        private ICoreServerAPI sapi;
        private RiverPlannerSystem planner;
        private OwnTerrainSystem terrain;
        private ModSystemWorldGenStructures structures;
        private IWorldGenBlockAccessor blockAccessor;
        private int shortGrassId;
        private int tallGrassId;
        private int heatherId;
        private int gorseId;
        private long grassPlanted;
        private long heathPlanted;
        private long shrubsGrown;

        /// <summary>Tufts of dune grass planted since the server started.</summary>
        public long GrassPlanted => Interlocked.Read(ref grassPlanted);

        /// <summary>Heather and gorse planted on coasts since the server started.</summary>
        public long HeathPlanted => Interlocked.Read(ref heathPlanted);

        /// <summary>Coast shrubs grown since the server started.</summary>
        public long ShrubsGrown => Interlocked.Read(ref shrubsGrown);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>Before the game's trees, shrubs and patches (0.5) in the vegetation pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.44;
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
            planner = sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            terrain = sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            structures = sapi.ModLoader.GetModSystem<ModSystemWorldGenStructures>();
            shortGrassId = IdOf("realisticrivers", "dunegrass-short-free");
            tallGrassId = IdOf("realisticrivers", "dunegrass-tall-free");
            heatherId = IdOf("game", "flower-heather-free");
            gorseId = IdOf("game", "flower-westerngorse-free");
        }

        private int IdOf(string domain, string code)
        {
            return sapi.World.GetBlock(new AssetLocation(domain, code))?.BlockId ?? 0;
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            Shores shores = terrain?.Land?.Shores;
            if (shores == null || blockAccessor == null || !TerraGenConfig.GenerateVegetation || planner?.World?.CoastPlants != true)
            {
                return;
            }

            int baseX = request.ChunkX * ChunkSize;
            int baseZ = request.ChunkZ * ChunkSize;
            if (!shores.StrandAt(baseX + ChunkSize / 2, baseZ + ChunkSize / 2).Found)
            {
                return;
            }

            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            ChunkClimate climate = ChunkClimate.Read(sapi, mapChunk, request.ChunkX, request.ChunkZ, terrain?.Land);
            if (!climate.Found)
            {
                return;
            }

            blockAccessor.BeginColumn();
            int seed = planner.Settings.Seed;
            int seaLevel = sapi.World.SeaLevel;
            var random = new LCGRandom(seed + 1760);
            random.InitPositionSeed(request.ChunkX, request.ChunkZ);
            var pos = new BlockPos(0);
            for (int localZ = 0; localZ < ChunkSize; localZ++)
            {
                for (int localX = 0; localX < ChunkSize; localX++)
                {
                    int y = mapChunk.RainHeightMap[localZ * ChunkSize + localX];
                    if (y < seaLevel || y > seaLevel + HighestCoast || y >= blockAccessor.MapSizeY - 15)
                    {
                        continue;
                    }

                    int x = baseX + localX;
                    int z = baseZ + localZ;
                    Shores.Strand strand = shores.StrandAt(x, z);
                    pos.Set(x, y, z);
                    Block ground = blockAccessor.GetBlock(pos);
                    ChunkClimate.Spot spot = climate.At(localX, localZ, y);
                    CoastPlants.Plant plant = PlantFor(shores, seed, x, z, y - (seaLevel - 1), strand, ground, spot);
                    if (plant != CoastPlants.Plant.None)
                    {
                        Set(pos, plant, ground, spot, random);
                    }
                }
            }
        }

        private static CoastPlants.Plant PlantFor(Shores shores, int seed, int x, int z, int aboveWater, Shores.Strand strand, Block ground, ChunkClimate.Spot climate)
        {
            if (ground.BlockMaterial == EnumBlockMaterial.Sand)
            {
                double duneWidth = Shores.DuneWidth(strand.Exposure);
                double beachWidth = Shores.BeachWidth(strand.Exposure);

                // Sand with the smoothed coast seaward of it is a barrier's; sand far inland is a desert's.
                bool barrier = strand.Inland < 0;
                if (strand.Inland > beachWidth + duneWidth + 30)
                {
                    return CoastPlants.Plant.None;
                }

                return CoastPlants.OnSand(seed, x, z, new CoastPlants.Spot
                {
                    Inland = strand.Inland,
                    AboveWater = aboveWater,
                    BeachWidth = beachWidth,
                    DuneWidth = duneWidth,
                    Barrier = barrier,
                    Temperature = climate.Temperature,
                    Dryness = climate.Dryness,
                });
            }

            if (ground.BlockMaterial == EnumBlockMaterial.Soil && strand.Cliff > 0.5 && aboveWater >= 5)
            {
                // The face itself rises over a few blocks from the foot.
                double fromEdge = strand.InlandOfCliff - aboveWater / Shores.CliffSlope;
                return CoastPlants.OnCliffTop(seed, x, z, fromEdge, climate.Temperature, climate.Dryness);
            }

            return CoastPlants.Plant.None;
        }

        /// <summary>Puts a plant on a column's ground, where nothing but grass stands on it.</summary>
        private void Set(BlockPos ground, CoastPlants.Plant plant, Block soil, ChunkClimate.Spot climate, LCGRandom random)
        {
            int category = plant == CoastPlants.Plant.Scrub ? ModStdWorldGen.ShrubsHashCode : ModStdWorldGen.PatchesHashCode;
            if (soil.Fertility <= 0 || structures?.GetIntersectingStructure(ground.X, ground.Z, category) != null)
            {
                return;
            }

            BlockPos above = ground.UpCopy();
            Block standing = blockAccessor.GetBlock(above, BlockLayersAccess.MostSolid);
            if (standing.BlockId != 0 && standing.BlockMaterial != EnumBlockMaterial.Plant)
            {
                return;
            }

            if (plant == CoastPlants.Plant.Scrub || (plant == CoastPlants.Plant.Heath && climate.Temperature > WarmestHeath))
            {
                // Warm coasts have a shrub in place of a whole patch of heath, so far fewer of them.
                if (plant == CoastPlants.Plant.Scrub || random.NextInt(12) == 0)
                {
                    GrowShrub(ground, climate, random);
                }

                return;
            }

            int id = plant switch
            {
                CoastPlants.Plant.ShortGrass => shortGrassId,
                CoastPlants.Plant.TallGrass => tallGrassId,
                _ => climate.Temperature > 7 && Core.ValueNoise.Sample(planner.Settings.Seed + 1761, ground.X, ground.Z, 40) > 0.5 ? gorseId : heatherId,
            };
            if (id == 0)
            {
                return;
            }

            blockAccessor.SetBlock(id, above);
            Interlocked.Increment(ref plant == CoastPlants.Plant.Heath ? ref heathPlanted : ref grassPlanted);
        }

        private void GrowShrub(BlockPos ground, ChunkClimate.Spot climate, LCGRandom random)
        {
            RiversideTrees.Kind kind = RiversideTrees.Pick(climate.Temperature, climate.Rain, random.NextDouble(), true);
            if (kind == null || !sapi.World.TreeGenerators.TryGetValue(new AssetLocation("game", kind.Code), out ITreeGenerator generator))
            {
                return;
            }

            // The wind keeps them low.
            var growth = new TreeGenParams { size = 0.3f + 0.25f * random.NextFloat(), skipForestFloor = true, hemisphere = sapi.World.Calendar.GetHemisphere(ground) };
            generator.GrowTree(blockAccessor, ground.Copy(), growth, random);
            Interlocked.Increment(ref shrubsGrown);
        }
    }
}
