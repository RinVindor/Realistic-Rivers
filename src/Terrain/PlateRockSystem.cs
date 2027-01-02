using System;
using System.Buffers;
using System.Collections.Generic;
using HarmonyLib;
using RealisticRivers.Gen;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land with <see cref="WorldRiverSettings.PlateStrata"/>, lays the rock the plates call for
    /// (<see cref="RockLayers"/>) in place of the game's rock strata, which are left out there: before caves, ores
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

        /// <summary>The game's rock step where it is left out on the plates' rock, else null (see <see cref="TakeGameStrata"/>).</summary>
        private ChunkColumnGenerationDelegate gameStrata;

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
            api.Event.InitWorldGenerator(TakeGameStrata, "standard");
        }

        /// <summary>
        /// Puts the game's own rock step behind a check: on the plates' rock every block it lays is laid over right after,
        /// so it is left out there. It runs as before in other worlds, and where another mod adds a rock to its layers
        /// that the plates do not know and so leave in place.
        /// </summary>
        private void TakeGameStrata()
        {
            gameStrata = null;
            List<ChunkColumnGenerationDelegate> steps = sapi.Event.GetRegisteredWorldGenHandlers("standard")?.OnChunkColumnGen[(int)EnumWorldGenPass.Terrain];
            int index = steps?.FindIndex(step => step.Target is GenRockStrataNew) ?? -1;
            if (index < 0)
            {
                return;
            }

            ChunkColumnGenerationDelegate inner = steps[index];
            bool[] turned = Resolve().Turned;
            RockStrataConfig strata = sapi.Assets.Get(new AssetLocation("game", "worldgen/rockstrata.json")).ToObject<RockStrataConfig>();
            if (!Array.TrueForAll(strata.Variants, stratum => sapi.World.GetBlock(stratum.BlockCode) is not { } block || turned[block.BlockId]))
            {
                return;
            }

            gameStrata = inner;
            steps[index] = request =>
            {
                if (Layers == null)
                {
                    inner(request);
                }
            };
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
                gameStrata?.Invoke(request);
                sapi.ModLoader.GetModSystem<RiverPlannerSystem>()?.Failures?.Report("Laying the plates' rock failed, so the game's rock layers stay here", request.ChunkX, request.ChunkZ, e);
            }
        }

        private void Lay(RockLayers layers, IServerChunk[] chunks, int chunkX, int chunkZ)
        {
            Blocks known = Resolve();
            ushort[] heights = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            int seaLevel = sapi.World.SeaLevel;
            int columnHeight = chunks.Length * ChunkSize;
            RockLayers.Square square = layers.SquareAt(chunkX * ChunkSize, chunkZ * ChunkSize);
            RockLayers.Rock[] rocks = ArrayPool<RockLayers.Rock>.Shared.Rent(ChunkSize * ChunkSize * columnHeight);
            try
            {
                // Each column's rock is worked out on its own, so the rows are done side by side; only the chunks' own
                // data has to be written by one thread.
                ColumnRows.For(row =>
                {
                    for (int i = row * ChunkSize, end = i + ChunkSize; i < end; i++)
                    {
                        layers.Fill(square, chunkX * ChunkSize + i % ChunkSize, chunkZ * ChunkSize + row, seaLevel, rocks.AsSpan(i * columnHeight, heights[i] + 1));
                    }
                });

                bool bare = gameStrata != null;
                for (int y = 1; y < columnHeight; y++)
                {
                    IChunkBlocks data = chunks[y / ChunkSize].Data;
                    bool any = false;
                    for (int row = 0; row < ChunkSize; row++)
                    {
                        any |= LayRow(data, known, bare, heights, rocks, columnHeight, y, row);
                    }

                    if (!any)
                    {
                        break;
                    }
                }
            }
            finally
            {
                ArrayPool<RockLayers.Rock>.Shared.Return(rocks);
            }
        }

        /// <summary>
        /// Lays one row of 32 blocks at a height; false where all of it is above the ground. Most rows are of one rock, which
        /// the chunk takes in one go.
        /// </summary>
        /// <param name="data">The chunk's blocks.</param>
        /// <param name="known">The blocks of the rocks.</param>
        /// <param name="bare">Whether the ground is still the one rock of the terrain step, so nothing in it has to be kept.</param>
        /// <param name="heights">Ground height by column.</param>
        /// <param name="rocks">Rock by column, then by height.</param>
        /// <param name="columnHeight">Rocks kept for each column.</param>
        /// <param name="y">Height of the row.</param>
        /// <param name="row">Z of the row in the chunk.</param>
        private static bool LayRow(IChunkBlocks data, Blocks known, bool bare, ushort[] heights, RockLayers.Rock[] rocks, int columnHeight, int y, int row)
        {
            int first = row * ChunkSize;
            int end = first + ChunkSize;
            int index = y % ChunkSize * ChunkSize * ChunkSize + first;
            bool any = false;
            bool same = bare;
            RockLayers.Rock rock = rocks[first * columnHeight + y];
            for (int i = first; i < end; i++)
            {
                bool ground = y <= heights[i];
                any |= ground;
                same &= ground && rocks[i * columnHeight + y] == rock;
            }

            if (same && known.Ids[(int)rock] > 0)
            {
                data.SetBlockBulk(index, ChunkSize, 1, known.Ids[(int)rock]);
                return true;
            }

            for (int i = first; any && i < end; i++)
            {
                if (y > heights[i])
                {
                    continue;
                }

                int before = data.GetBlockIdUnsafe(index + i - first);
                int after = known.Ids[(int)rocks[i * columnHeight + y]];
                if (before != after && after > 0 && known.Turned[before])
                {
                    data.SetBlockUnsafe(index + i - first, after);
                }
            }

            return any;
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
                    if (!land.Limestone && ground.Land.StepsOnBeds && !RockLayers.IsBedded(rocks[y]))
                    {
                        continue;
                    }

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
