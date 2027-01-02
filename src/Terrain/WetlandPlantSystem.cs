using System;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// Plants the wetlands <see cref="WetlandGroundSystem"/> laid, right after the game's own trees and plants: reeds,
    /// sedge, lilies, ferns, heather and berries (<see cref="WetlandPlants"/>), bald cypress, river birch or
    /// black willow in swamps, stunted trees on bogs and mangroves on warm coasts: those of another mod
    /// where one brings them, else <see cref="MangroveTree"/>.
    /// </summary>
    public class WetlandPlantSystem : ModSystem
    {
        private const int ChunkSize = 32;

        private readonly Dictionary<WetlandPlants.Plant, Block[]> plants = new Dictionary<WetlandPlants.Plant, Block[]>();
        private ICoreServerAPI sapi;
        private IWorldGenBlockAccessor blockAccessor;
        private WetlandGroundSystem ground;
        private RiverPlannerSystem planner;
        private MangroveTree mangrove;
        private LCGRandom random;
        private int failuresLogged;
        private long plantsPlaced;
        private long treesGrown;
        private long addedMangroves;

        /// <summary>Plants placed on wetlands since the server started, for the test run.</summary>
        public long PlantsPlaced => Interlocked.Read(ref plantsPlaced);

        /// <summary>Trees grown on wetlands since the server started, for the test run.</summary>
        public long TreesGrown => Interlocked.Read(ref treesGrown);

        /// <summary>How many of those are mangroves of another mod, for the test run.</summary>
        public long AddedMangrovesGrown => Interlocked.Read(ref addedMangroves);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>Just after the game's trees, bushes and patches (0.5) in the vegetation pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.51;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(Resolve, "standard");
            api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(true));
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Vegetation, "standard");
        }

        private void Resolve()
        {
            ground ??= sapi.ModLoader.GetModSystem<WetlandGroundSystem>();
            planner ??= sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            random = new LCGRandom(sapi.WorldManager.Seed + 1767);
            mangrove = new MangroveTree(sapi);
            plants.Clear();
            var missing = new List<string>();
            void Grow(WetlandPlants.Plant plant, params string[] codes)
            {
                var found = new List<Block>();
                foreach (string code in codes)
                {
                    Block block = sapi.World.GetBlock(new AssetLocation("game", code));
                    if (block == null)
                    {
                        missing.Add(code);
                    }
                    else
                    {
                        found.Add(block);
                    }
                }

                plants[plant] = found.ToArray();
            }

            Grow(WetlandPlants.Plant.Reed, "tallplant-coopersreed-land-normal-free");
            Grow(WetlandPlants.Plant.Bulrush, "tallplant-tule-land-normal-free");
            Grow(WetlandPlants.Plant.Papyrus, "tallplant-papyrus-land-normal-free");
            Grow(WetlandPlants.Plant.Sedge, "tallplant-brownsedge-land-normal-free");
            Grow(WetlandPlants.Plant.ShortGrass, "tallgrass-veryshort-free", "tallgrass-short-free");
            Grow(WetlandPlants.Plant.Grass, "tallgrass-mediumshort-free", "tallgrass-medium-free");
            Grow(WetlandPlants.Plant.TallGrass, "tallgrass-medium-free", "tallgrass-tall-free");
            Grow(WetlandPlants.Plant.Fern, "fern-eaglefern", "fern-cinnamonfern");
            Grow(WetlandPlants.Plant.TallFern, "tallfern");
            Grow(WetlandPlants.Plant.Lily, "waterlily");
            Grow(WetlandPlants.Plant.Heather, "flower-heather-free");
            Grow(WetlandPlants.Plant.Horsetail, "flower-horsetail-free");
            Grow(WetlandPlants.Plant.Cranberry, "fruitingbush-wild-cranberry-free");
            Grow(WetlandPlants.Plant.Cloudberry, "fruitingbush-wild-cloudberry-free");
            if (missing.Count > 0)
            {
                sapi.Logger.Notification("[realisticrivers] Wetlands grow without these plants, which this version of the game does not have: {0}", string.Join(", ", missing));
            }

            if (AddedMangroves.Available(sapi))
            {
                sapi.Logger.Notification("[realisticrivers] Another mod brings mangroves; warm coasts on the mod's own land grow those.");
            }
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            // Taken even when nothing can be planted: this also puts the rain height map back.
            WetlandGroundSystem.Laid here = ground?.Take(request.Chunks[0].MapChunk, request.ChunkX, request.ChunkZ);
            if (here == null || blockAccessor == null)
            {
                return;
            }

            try
            {
                blockAccessor.BeginColumn();
                Plant(here, request.ChunkX * ChunkSize, request.ChunkZ * ChunkSize);
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failuresLogged) <= 3)
                {
                    sapi.Logger.Error("[realisticrivers] Planting the wetlands of chunk {0}, {1} failed; they stay bare in part: {2}", request.ChunkX, request.ChunkZ, e.GetBaseException());
                }
            }
        }

        private void Plant(WetlandGroundSystem.Laid here, int baseX, int baseZ)
        {
            int seed = sapi.WorldManager.Seed;
            var pos = new BlockPos(0);
            long placed = 0;
            bool added = AddedMangroves.Available(sapi);
            for (int i = 0; i < here.Columns.Length; i++)
            {
                Wetlands.Column column = here.Columns[i];
                if (column.Kind == Wetlands.Kind.None)
                {
                    continue;
                }

                int x = baseX + i % ChunkSize;
                int z = baseZ + i / ChunkSize;
                pos.Set(x, here.Ground[i] + 1, z);
                if (blockAccessor.GetBlock(pos, BlockLayersAccess.Solid).BlockId != 0)
                {
                    continue;
                }

                if (WetlandPlants.TreeAt(seed, x, z, column, added))
                {
                    pos.Y = here.Ground[i];
                    if (GrowTree(column, pos))
                    {
                        Interlocked.Increment(ref treesGrown);
                        continue;
                    }

                    pos.Y++;
                }

                if (here.Frozen[i])
                {
                    continue;
                }

                WetlandPlants.Plant plant = WetlandPlants.At(seed, x, z, column);
                if (plant == WetlandPlants.Plant.None || !plants.TryGetValue(plant, out Block[] kinds) || kinds.Length == 0)
                {
                    continue;
                }

                if (plant == WetlandPlants.Plant.Lily)
                {
                    // Lilies float above the pool's top water block.
                    pos.Y += column.Surface == Wetlands.Surface.DeepPool ? 2 : 1;
                    if (blockAccessor.GetBlock(pos, BlockLayersAccess.Solid).BlockId != 0)
                    {
                        continue;
                    }
                }

                Block block = kinds[(int)(ValueNoise.Hash(seed + 1769, x, z) * kinds.Length)];
                if (block.EntityClass != null)
                {
                    // Berry bushes keep their state in a block entity, which only their own placing makes.
                    random.InitPositionSeed(x, z);
                    placed += block.TryPlaceBlockForWorldGen(blockAccessor, pos, BlockFacing.UP, random) ? 1 : 0;
                }
                else
                {
                    blockAccessor.SetBlock(block.BlockId, pos);
                    placed++;
                }
            }

            Interlocked.Add(ref plantsPlaced, placed);
        }

        /// <summary>Grows a tree of the column's wetland on a ground block; false where this game has none for it.</summary>
        private bool GrowTree(Wetlands.Column column, BlockPos groundPos)
        {
            random.InitPositionSeed(groundPos.X, groundPos.Z);
            if (column.Kind == Wetlands.Kind.Mangrove)
            {
                if (AddedMangroves.Grow(sapi, blockAccessor, groundPos, column, random))
                {
                    Interlocked.Increment(ref addedMangroves);
                    return true;
                }

                return mangrove.Grow(blockAccessor, groundPos, sapi.World.SeaLevel - 1, random);
            }

            string kind;
            float size;
            if (column.Kind == Wetlands.Kind.Bog)
            {
                // Trees stay small on a bog's wet, poor peat, and stand only on its drier ground.
                if (column.Surface != Wetlands.Surface.Ground)
                {
                    return false;
                }

                kind = random.NextFloat() < 0.6f ? "dwarfbirch" : "scotspine";
                size = 0.3f + 0.15f * random.NextFloat();
            }
            else if (planner.World.TreesByWater && RiversideForestSystem.HasWillow(sapi)
                && WetlandPlants.WillowAt(sapi.WorldManager.Seed, groundPos.X, groundPos.Z, column.Temperature))
            {
                kind = RiversideTrees.WillowCode;
                size = 0.55f + 0.4f * random.NextFloat();
            }
            else if (column.Temperature >= WetlandPlants.CypressTemperature)
            {
                kind = random.NextFloat() < 0.65f ? "baldcypressswamp" : "baldcypress";
                size = 0.5f + 0.35f * random.NextFloat();
            }
            else
            {
                kind = "riverbirch";
                size = 0.55f + 0.35f * random.NextFloat();
            }

            if (!sapi.World.TreeGenerators.TryGetValue(new AssetLocation("game", kind), out ITreeGenerator generator))
            {
                return false;
            }

            var settings = new TreeGenParams
            {
                size = size,
                skipForestFloor = true,
                mossGrowthChance = 0.5f,
                vinesGrowthChance = column.Temperature > 15 ? 0.15f : 0f,
                hemisphere = sapi.World.Calendar.GetHemisphere(groundPos),
            };
            generator.GrowTree(blockAccessor, groundPos.Copy(), settings, random);
            return true;
        }
    }
}
