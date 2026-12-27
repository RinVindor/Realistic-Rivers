using System;
using HarmonyLib;
using RealisticRivers.Gen;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land with <see cref="WorldRiverSettings.PlateStrata"/>, lays the rock the plates call for
    /// (<see cref="RockLayers"/>) in place of the game's rock strata: after the game has laid them and before caves, ores
    /// and soil, so all of those belong to the new rock. Only the game's own strata are turned; rock another mod adds to
    /// them stays where it lies. The volcanoes', stepped land's and limestone country's rock follows
    /// (<see cref="VolcanicRockSystem"/>, <see cref="LayeredRockSystem"/>). The prospecting pick works out the rock under
    /// a place from the game's strata, not from the blocks, so its column is turned the same way.
    /// </summary>
    public class PlateRockSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.platerock";
        private const int ChunkSize = 32;

        private static PlateRockSystem active;

        private ICoreServerAPI sapi;
        private OwnTerrainSystem terrain;
        private Harmony harmony;
        private readonly object resolving = new object();
        private volatile Blocks blocks;

        /// <summary>The block of each kind of rock, and which blocks are the game's strata.</summary>
        private sealed class Blocks
        {
            internal int[] Ids;
            internal bool[] Turned;
        }

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After the game's rock strata (0.1), before the river carver (0.2), whose beds take the rock they lie on.</summary>
        public override double ExecuteOrder()
        {
            return 0.12;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            active = this;
            harmony = new Harmony(HarmonyId);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ProPickWorkSpace), nameof(ProPickWorkSpace.GetRockColumn)), postfix: new HarmonyMethod(typeof(PlateRockSystem), nameof(ReadPlateRock)));
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (active == this)
            {
                active = null;
            }
        }

        /// <summary>The rock layers of this world, or null where the game's stay.</summary>
        public RockLayers Layers
        {
            get
            {
                terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
                return terrain?.Land?.RockLayers;
            }
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            RockLayers layers = Layers;
            if (layers == null)
            {
                return;
            }

            try
            {
                Lay(layers, request.Chunks, request.ChunkX, request.ChunkZ);
            }
            catch (Exception e)
            {
                sapi.ModLoader.GetModSystem<RiverPlannerSystem>()?.Failures?.Report("Laying the plates' rock failed, so the game's rock layers stay here", request.ChunkX, request.ChunkZ, e);
            }
        }

        private void Lay(RockLayers layers, IServerChunk[] chunks, int chunkX, int chunkZ)
        {
            Blocks known = Resolve();
            ushort[] heights = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            int seaLevel = sapi.World.SeaLevel;
            Span<RockLayers.Rock> column = stackalloc RockLayers.Rock[chunks.Length * ChunkSize];
            RockLayers.Square square = layers.SquareAt(chunkX * ChunkSize, chunkZ * ChunkSize);
            for (int i = 0; i < ChunkSize * ChunkSize; i++)
            {
                Span<RockLayers.Rock> rocks = column.Slice(0, heights[i] + 1);
                layers.Fill(square, chunkX * ChunkSize + i % ChunkSize, chunkZ * ChunkSize + i / ChunkSize, seaLevel, rocks);
                for (int y = 1; y < rocks.Length; y++)
                {
                    int index = (y % ChunkSize * ChunkSize + i / ChunkSize) * ChunkSize + i % ChunkSize;
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    int before = data.GetBlockIdUnsafe(index);
                    int after = known.Ids[(int)rocks[y]];
                    if (before != after && after > 0 && known.Turned[before])
                    {
                        data.SetBlockUnsafe(index, after);
                    }
                }
            }
        }

        /// <summary>Postfix for the prospecting pick's rock column (index: y): the plates' rock where the game's strata were assumed.</summary>
        public static void ReadPlateRock(int posX, int posZ, int[] __result)
        {
            // The pick leaves out the ground's top block; the land counts from it.
            active?.Turn(posX, posZ, __result, __result?.Length ?? 0);
        }

        /// <summary>Turns the game's strata in a column of block ids, bottom up, into what the land lays there; a world without the plates' rock keeps them.</summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="column">Block id at every y from 0.</param>
        /// <param name="top">Y of the ground's top block, from which the land counts its rock.</param>
        public void Turn(int x, int z, int[] column, int top)
        {
            RockLayers layers = Layers;
            if (layers == null || column == null || column.Length == 0)
            {
                return;
            }

            Blocks known = Resolve();
            var rocks = new RockLayers.Rock[top + 1];
            layers.Fill(layers.SquareAt(x, z), x, z, sapi.World.SeaLevel, rocks);
            LayOver(rocks, x, z);
            for (int y = 1; y < Math.Min(column.Length, rocks.Length); y++)
            {
                int after = known.Ids[(int)rocks[y]];
                if (after > 0 && known.Turned[column[y]])
                {
                    column[y] = after;
                }
            }
        }

        /// <summary>The rock of volcanoes, stepped land and limestone country, as their own steps lay it over a chunk column.</summary>
        private void LayOver(RockLayers.Rock[] rocks, int x, int z)
        {
            if (sapi.ModLoader.GetModSystem<RiverPlannerSystem>()?.Ground is not OwnLandGround ground)
            {
                return;
            }

            SimulatedLand.Built land = ground.ReadWhole(x, z);
            int top = rocks.Length - 1;
            if (land.Rock != Volcanoes.Rock.None)
            {
                RockLayers.Rock lava = land.Rock == Volcanoes.Rock.Basalt ? RockLayers.Rock.Basalt : RockLayers.Rock.Andesite;
                Array.Fill(rocks, lava, Math.Max(0, rocks.Length - land.RockDepth), Math.Min(rocks.Length, land.RockDepth));
            }
            else if (land.StrataDepth > 0)
            {
                int seaLevel = sapi.World.SeaLevel;
                Mesas mesas = ground.Land.Mesas;
                for (int y = top; y >= Math.Max(land.Limestone ? 1 : Math.Max(1, seaLevel - 2), top - land.StrataDepth + 1); y--)
                {
                    rocks[y] = land.Limestone ? RockLayers.Rock.Limestone : mesas == null ? rocks[y] : mesas.RockAt(y - seaLevel + 0.5, x, z) switch
                    {
                        Mesas.Rock.Sandstone => RockLayers.Rock.Sandstone,
                        Mesas.Rock.Claystone => RockLayers.Rock.Claystone,
                        Mesas.Rock.Shale => RockLayers.Rock.Shale,
                        Mesas.Rock.Conglomerate => RockLayers.Rock.Conglomerate,
                        Mesas.Rock.Limestone => RockLayers.Rock.Limestone,
                        _ => rocks[y],
                    };
                }
            }
        }

        private Blocks Resolve()
        {
            if (blocks != null)
            {
                return blocks;
            }

            lock (resolving)
            {
                if (blocks != null)
                {
                    return blocks;
                }

                var kinds = (RockLayers.Rock[])Enum.GetValues(typeof(RockLayers.Rock));
                var found = new Blocks { Ids = new int[kinds.Length], Turned = new bool[sapi.World.Blocks.Count] };
                foreach (RockLayers.Rock kind in kinds)
                {
                    if (kind == RockLayers.Rock.None)
                    {
                        continue;
                    }

                    string name = kind.ToString().ToLowerInvariant();
                    int id = sapi.World.GetBlock(new AssetLocation("game", "rock-" + name))?.BlockId ?? 0;
                    found.Ids[(int)kind] = id;
                    if (id > 0)
                    {
                        found.Turned[id] = true;
                    }
                    else
                    {
                        sapi.Logger.Warning("[realisticrivers] The game's rock-{0} was not found; the game's rock layers stay where it would lie.", name);
                    }
                }

                blocks = found;
                return found;
            }
        }
    }
}
