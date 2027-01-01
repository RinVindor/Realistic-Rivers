using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land, lays what rivers and frost made of the ground (see <see cref="Alluvium"/> and
    /// <see cref="FrozenGround"/>) after the game has laid its soil: gravel on fans, rich soil, clay and muddy gravel on
    /// floodplains, and frozen soil and ice under cold lowlands. Layers are counted from the land as it was before rivers
    /// cut into it, so a cut bank shows them. Only the game's natural ground is changed, never water or the height maps.
    /// </summary>
    public class GroundLayerSystem : ModSystem
    {
        /// <summary>Code of the mod's block of permafrost.</summary>
        public const string FrozenSoilCode = "frozensoil";

        private const int ChunkSize = 32;

        /// <summary>Blocks of the richest soil where a floodplain has it.</summary>
        private const int RichDepth = 2;

        private ICoreServerAPI sapi;
        private OwnTerrainSystem terrain;
        private volatile Blocks blocks;

        private sealed class Blocks
        {
            public int Soil;
            public int Subsoil;
            public int RichSoil;
            public int Mud;
            public int FrozenSoil;
            public int Ice;
            public int[] Gravel;
            public Dictionary<int, int> RichBySoil;
            public FloodplainClays Clays;
        }

        /// <summary>The clays of floodplains, or null on worlds without river soils and before the first chunk is laid.</summary>
        public FloodplainClays Clays => Resolve()?.Clays;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After the game's soil (0.4), the rivers' beds and bars (0.41) and the beaches (0.42) in the terrain pass.</summary>
        public override double ExecuteOrder()
        {
            return 0.43;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        private void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            SimulatedLand.Layers[] layers = terrain?.TakeGroundLayers(request.ChunkX, request.ChunkZ);
            if (layers == null)
            {
                return;
            }

            try
            {
                Lay(request, layers);
            }
            catch (Exception e)
            {
                sapi.ModLoader.GetModSystem<RiverPlannerSystem>()?.Failures?.Report("Laying the ground of rivers and frost failed, so the game's soil stays here", request.ChunkX, request.ChunkZ, e);
            }
        }

        private void Lay(IChunkColumnGenerateRequest request, SimulatedLand.Layers[] layers)
        {
            Blocks known = Resolve();
            if (known == null)
            {
                return;
            }

            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            for (int i = 0; i < layers.Length; i++)
            {
                int top = mapChunk.WorldGenTerrainHeightMap[i];
                if ((layers[i].River.Kind == Alluvium.Kind.None && layers[i].Frost.Frozen == 0) || top < 2 || top >= sapi.WorldManager.MapSizeY - 1)
                {
                    continue;
                }

                // Nothing under water: the river's bed is its own.
                EnumBlockMaterial surface = BlockAt(chunks, i, top).BlockMaterial;
                if (chunks[(top + 1) / ChunkSize].Data.GetFluid(Index3d(i, top + 1)) != 0 || chunks[top / ChunkSize].Data.GetFluid(Index3d(i, top)) != 0
                    || (surface != EnumBlockMaterial.Soil && surface != EnumBlockMaterial.Gravel && surface != EnumBlockMaterial.Sand))
                {
                    continue;
                }

                int localGravel = GravelOf(mapChunk.TopRockIdMap?[i] ?? 0);
                bool bare = LayColumn(known, chunks, i, top, layers[i], surface, localGravel);
                if (bare && BlockAt(chunks, i, top + 1).BlockMaterial == EnumBlockMaterial.Plant)
                {
                    chunks[(top + 1) / ChunkSize].Data.SetBlockUnsafe(Index3d(i, top + 1), 0);
                }
            }
        }

        /// <summary>Lays one column from its top down; returns whether its top is bare of soil now.</summary>
        private bool LayColumn(Blocks known, IServerChunk[] chunks, int i, int top, in SimulatedLand.Layers layers, EnumBlockMaterial surface, int localGravel)
        {
            // Floodplains and plains of soil only where the climate lets the game lay any.
            Alluvium.Column river = layers.River;
            if (river.Kind != Alluvium.Kind.Fan && surface != EnumBlockMaterial.Soil)
            {
                river = default;
            }

            FrozenGround.Column frost = layers.Frost;
            FloodplainClays.Clay clay = river.Clay.Thickness > 0 ? known.Clays?.For(river.Clay) : null;
            int gravel = known.Gravel[(int)river.Rock];
            gravel = gravel > 0 ? gravel : localGravel;
            int riverDepth = river.Kind == Alluvium.Kind.None ? 0 : river.Soil + river.Gravel;
            int deepest = Math.Max(riverDepth, frost.Frozen > 0 ? frost.Thaw + frost.Frozen : 0);
            int first = Math.Max(0, layers.Ground - top);
            bool bare = false;
            for (int depth = first, y = top; depth < deepest && y > 1; depth++, y--)
            {
                int index = Index3d(i, y);
                IChunkBlocks data = chunks[y / ChunkSize].Data;
                int before = data.GetBlockIdUnsafe(index);
                EnumBlockMaterial material = sapi.World.Blocks[before].BlockMaterial;
                bool stone = material == EnumBlockMaterial.Stone;
                if (!stone && material != EnumBlockMaterial.Soil && material != EnumBlockMaterial.Gravel && material != EnumBlockMaterial.Sand)
                {
                    // A cave, or something built.
                    break;
                }

                int after = before;
                bool isClay = false;
                if (depth < riverDepth)
                {
                    if (depth >= river.Soil)
                    {
                        // Muddy gravel turns up in spots among the clean on a fan, and alone on floodplains.
                        after = river.Muddy && (river.Kind == Alluvium.Kind.Floodplain || (i * 7 + y * 13) % 3 == 0) ? known.Mud : gravel;
                    }
                    else if (clay != null && depth >= river.Clay.Depth && depth < river.Clay.Depth + river.Clay.Thickness)
                    {
                        isClay = true;
                        after = y == top && clay.BySoil.TryGetValue(before, out int grassy) ? grassy : clay.Buried.BlockId;
                    }
                    else if (river.Cover == Alluvium.Cover.RichSoil && depth < RichDepth)
                    {
                        after = known.RichBySoil.TryGetValue(before, out int rich) ? rich : stone ? known.RichSoil : before;
                    }
                    else if (stone)
                    {
                        after = river.Kind == Alluvium.Kind.Floodplain ? known.Subsoil : known.Soil;
                    }
                }

                if (frost.Frozen > 0)
                {
                    int frozen = depth - frost.Thaw;
                    if (depth == 0 && frost.Surface != FrozenGround.Surface.Plain)
                    {
                        isClay = false;
                        after = frost.Surface switch
                        {
                            FrozenGround.Surface.Trough => known.Mud,
                            FrozenGround.Surface.Stones => localGravel,
                            _ => known.FrozenSoil,
                        };
                    }
                    else if (frozen >= 0 && frozen < frost.Frozen && !isClay)
                    {
                        after = frozen >= frost.OverIce && frozen < frost.OverIce + frost.Ice ? known.Ice : known.FrozenSoil;
                    }
                    else if (stone && after == before && depth < frost.Thaw)
                    {
                        after = known.Soil;
                    }
                }

                if (after > 0 && after != before)
                {
                    data.SetBlockUnsafe(index, after);
                }

                bare |= y == top && after > 0 && sapi.World.Blocks[after].Fertility <= 0;
            }

            return bare;
        }

        private int GravelOf(int rockId)
        {
            string rock = rockId <= 0 ? null : sapi.World.Blocks[rockId].Variant?["rock"];
            return rock == null ? 0 : IdOf("game", "gravel-" + rock);
        }

        private Block BlockAt(IServerChunk[] chunks, int i, int y)
        {
            return sapi.World.Blocks[chunks[y / ChunkSize].Data.GetBlockIdUnsafe(Index3d(i, y))];
        }

        private static int Index3d(int column, int y)
        {
            return (y % ChunkSize * ChunkSize + column / ChunkSize) * ChunkSize + column % ChunkSize;
        }

        private int IdOf(string domain, string path)
        {
            return sapi.World.GetBlock(new AssetLocation(domain, path))?.BlockId ?? 0;
        }

        private Blocks Resolve()
        {
            if (blocks != null)
            {
                return blocks;
            }

            terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            SimulatedLand land = terrain?.Land;
            if (land == null)
            {
                return null;
            }

            lock (this)
            {
                if (blocks != null)
                {
                    return blocks;
                }

                var found = new Blocks
                {
                    Soil = IdOf("game", "soil-low-none"),
                    Subsoil = IdOf("game", "soil-medium-none"),
                    RichSoil = IdOf("game", "soil-compost-none"),
                    Mud = IdOf("game", "muddygravel"),
                    Ice = IdOf("game", "packedglacierice"),
                    FrozenSoil = IdOf("realisticrivers", FrozenSoilCode),
                    Gravel = Enum.GetValues<RockLayers.Rock>().Select(rock => rock == RockLayers.Rock.None ? 0 : IdOf("game", "gravel-" + rock.ToString().ToLowerInvariant())).ToArray(),
                    RichBySoil = new Dictionary<int, int>(),
                    Clays = land.Alluvium == null ? null : new FloodplainClays(sapi, land),
                };
                foreach (string cover in new[] { "none", "verysparse", "sparse", "normal" })
                {
                    int rich = IdOf("game", "soil-compost-" + cover);
                    foreach (string poorer in new[] { "verylow", "low", "medium" })
                    {
                        int soil = IdOf("game", $"soil-{poorer}-{cover}");
                        if (soil > 0 && rich > 0)
                        {
                            found.RichBySoil[soil] = rich;
                        }
                    }
                }

                if (found.Clays != null)
                {
                    string names = string.Join(", ", found.Clays.Found.Select(clay => $"{clay.Buried.Code} ({clay.Source})"));
                    sapi.Logger.Notification("[realisticrivers] Clays for the beds on floodplains, from the deposits loaded: {0}.", names.Length == 0 ? "none" : names);
                }

                blocks = found;
                return found;
            }
        }
    }
}
