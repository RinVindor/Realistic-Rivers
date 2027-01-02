using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RealisticRivers.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Lights the lava on cave floors in one pass for each chunk column. The game's caves lay lava at the bottom of the
    /// world where its geologic activity is high, and queue a light update for every block of it, again each time the cave
    /// passes over the block. The game then works out all light around every queued block from every lava block in reach,
    /// so a cave floor of a thousand blocks took seconds, during which no chunk was made. Here every block near the lava
    /// gets the strongest light that reaches it, once (<see cref="LightFlood"/>). The game itself counts only the first
    /// 15 sources that reach a block, so in the middle of a lava floor the light can come out a little brighter here.
    /// Other glowing blocks, and short lists, are lit as the game does it, block for block the same, but without the tens
    /// of thousands of objects the game makes and drops for it (<see cref="LightMix"/>). Turned off by
    /// <see cref="RiversConfig.FastLavaLight"/>.
    /// </summary>
    public sealed class CaveLavaLightSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.lavalight";

        /// <summary>Fewest updates for one kind of block that are done here; the game is quick enough with fewer.</summary>
        private const int LeastUpdates = 8;

        /// <summary>Most blocks between the lowest and highest source of a batch, which bounds the space looked at.</summary>
        private const int MostHeight = 24;

        private const int Chunk = 32;

        private static AccessTools.FieldRef<object, List<Vec4i>> scheduled;
        private static ICoreServerAPI sapi;
        private static bool failed;

        /// <summary>Kept between calls; each thread that lights chunks has its own.</summary>
        [ThreadStatic]
        private static LightFlood flood;

        /// <summary>Kept between calls, like <see cref="flood"/>.</summary>
        [ThreadStatic]
        private static LightMix mix;

        private Harmony harmony;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            if (api.LoadModConfig<RiversConfig>(RiversConfig.FileName)?.FastLavaLight == false)
            {
                return;
            }

            // Q14: the game has no way to queue light in batches. Q4: BlockAccessorWorldGen.RunScheduledBlockLightUpdates and
            // ServerMapChunk.ScheduledBlockLightUpdates are not in its API; checked on 1.22.7 and 1.23.0-pre5. Looked up
            // once; missing = the game lights the lava itself.
            MethodInfo run = AccessTools.Method("Vintagestory.Server.BlockAccessorWorldGen:RunScheduledBlockLightUpdates");
            FieldInfo field = AccessTools.Field("Vintagestory.Server.ServerMapChunk:ScheduledBlockLightUpdates");
            if (run == null || field == null || field.FieldType != typeof(List<Vec4i>))
            {
                api.Logger.Notification("[realisticrivers] Cave lava is lit by the game itself: its light queue was not found in this game version.");
                return;
            }

            sapi = api;
            failed = false;
            scheduled = AccessTools.FieldRefAccess<object, List<Vec4i>>(field);
            harmony = new Harmony(HarmonyId);
            harmony.Patch(run, prefix: new HarmonyMethod(typeof(CaveLavaLightSystem), nameof(RunPrefix)));
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            sapi = null;
            scheduled = null;
        }

        /// <summary>Lights a column's queued blocks and takes them off the queue; the game does what is left.</summary>
        public static void RunPrefix(object __instance, int chunkx, int chunkz)
        {
            if (failed || sapi == null || __instance is not IBlockAccessor blocks || blocks.GetMapChunk(chunkx, chunkz) is not { } mapChunk)
            {
                return;
            }

            try
            {
                List<Vec4i> queue = scheduled(mapChunk);
                if (queue == null || queue.Count == 0)
                {
                    return;
                }

                if (queue.Count >= LeastUpdates)
                {
                    foreach (IGrouping<int, Vec4i> kind in queue.GroupBy(update => update.W).Where(kind => kind.Count() >= LeastUpdates).ToList())
                    {
                        if (kind.Max(update => update.Y) - kind.Min(update => update.Y) <= MostHeight && Light(blocks, kind.Key, kind))
                        {
                            queue.RemoveAll(update => update.W == kind.Key);
                        }
                    }
                }

                if (queue.Count > 0 && LightOneByOne(blocks, queue))
                {
                    queue.Clear();
                }
            }
            catch (Exception e)
            {
                failed = true;
                sapi.Logger.Warning("[realisticrivers] New chunks' glowing blocks are lit by the game itself from now on: lighting them here failed. {0}", e);
            }
        }

        /// <summary>The chunks around the blocks being lit, each looked up once.</summary>
        private sealed class Chunks
        {
            private readonly Dictionary<(int X, int Y, int Z), IWorldChunk> known = new Dictionary<(int X, int Y, int Z), IWorldChunk>();
            private readonly BlockPos at = new BlockPos(0);
            private readonly IBlockAccessor blocks;
            private (int X, int Y, int Z) lastKey = (-1, -1, -1);
            private IWorldChunk last;

            public Chunks(IBlockAccessor blocks)
            {
                this.blocks = blocks;
            }

            public IWorldChunk At(int x, int y, int z)
            {
                if (x < 0 || y < 0 || z < 0)
                {
                    return null;
                }

                (int X, int Y, int Z) key = (x / Chunk, y / Chunk, z / Chunk);
                if (key == lastKey)
                {
                    return last;
                }

                if (!known.TryGetValue(key, out IWorldChunk chunk))
                {
                    chunk = blocks.GetChunk(key.X, key.Y, key.Z);
                    chunk?.Unpack();
                    known[key] = chunk;
                }

                lastKey = key;
                last = chunk;
                return chunk;
            }

            public int Absorption(int x, int y, int z)
            {
                return At(x, y, z)?.GetLightAbsorptionAt(Index(x, y, z), at.Set(x, y, z), sapi.World.Blocks) ?? LightFlood.Nothing;
            }

            public bool InWorld(int x, int y, int z)
            {
                return x >= 0 && y >= 0 && z >= 0 && x < blocks.MapSizeX && y < blocks.MapSizeY && z < blocks.MapSizeZ;
            }
        }

        /// <summary>
        /// Lights each queued block in turn with everything that glows near it, as the game does
        /// (ChunkIlluminator.PlaceBlockLight, 1.22.7 and 1.23.0-rc.1); false where one glows brighter than light can be.
        /// </summary>
        private static bool LightOneByOne(IBlockAccessor blocks, List<Vec4i> queue)
        {
            var at = new BlockPos(0);
            foreach (Vec4i update in queue)
            {
                if (sapi.World.Blocks[update.W].GetLightHsv(blocks, at.Set(update.X, update.Y, update.Z))[2] > LightFlood.MaxLevel)
                {
                    return false;
                }
            }

            var chunks = new Chunks(blocks);
            System.Func<int, int, int, bool> inWorld = chunks.InWorld;
            LightFlood.Absorption absorption = chunks.Absorption;
            LightMix.Mixed write = (x, y, z, lights) => chunks.At(x, y, z)?.Lighting.SetBlocklight(Index(x, y, z), Packed(lights));
            mix ??= new LightMix();
            var done = new HashSet<Vec4i>();
            foreach (Vec4i update in queue)
            {
                int range = done.Add(update) ? sapi.World.Blocks[update.W].GetLightHsv(blocks, at.Set(update.X, update.Y, update.Z))[2] : 0;
                if (range == 0 || chunks.At(update.X, update.Y, update.Z) is not { } own)
                {
                    continue;
                }

                own.LightPositions.Add(Index(update.X, update.Y, update.Z));
                mix.Start(update.X, update.Y, update.Z, range);

                // In the game's order: where more sources reach a block than count, the first ones do.
                for (int side = 0; side < 27; side++)
                {
                    int originX = (update.X / Chunk + side / 9 - 1) * Chunk;
                    int originY = (update.Y / Chunk + side / 3 % 3 - 1) * Chunk;
                    int originZ = (update.Z / Chunk + side % 3 - 1) * Chunk;
                    if (chunks.At(originX, originY, originZ) is not { } chunk)
                    {
                        continue;
                    }

                    foreach (int i in chunk.LightPositions)
                    {
                        int x = originX + i % Chunk;
                        int y = originY + i / (Chunk * Chunk);
                        int z = originZ + i / Chunk % Chunk;
                        byte[] hsv = sapi.World.Blocks[chunk.Data[i]].GetLightHsv(blocks, at.Set(x, y, z));
                        if (hsv[2] <= LightFlood.MaxLevel && hsv[2] + range > Math.Abs(update.X - x) + Math.Abs(update.Y - y) + Math.Abs(update.Z - z))
                        {
                            mix.Add(x, y, z, hsv, inWorld, absorption);
                        }
                    }
                }

                mix.Finish(write);
            }

            return true;
        }

        /// <summary>Lights the queued blocks of one kind; false where that is better left to the game.</summary>
        private static bool Light(IBlockAccessor blocks, int blockId, IEnumerable<Vec4i> updates)
        {
            Block block = sapi.World.Blocks[blockId];
            byte[] hsv = block.LightHsv;
            int brightness = hsv[2];
            if (brightness == 0 || brightness > LightFlood.MaxLevel)
            {
                return false;
            }

            var chunks = new Chunks(blocks);

            // Lava that a later step built over no longer glows.
            var sources = new List<(int X, int Y, int Z)>();
            foreach (Vec4i update in updates)
            {
                IWorldChunk chunk = chunks.At(update.X, update.Y, update.Z);
                int i = Index(update.X, update.Y, update.Z);
                if (chunk != null && chunk.Data[i] == blockId)
                {
                    chunk.LightPositions.Add(i);
                    sources.Add((update.X, update.Y, update.Z));
                }
            }

            int[] lightOfLevel = Enumerable.Range(0, brightness + 1).Select(level => Packed(stackalloc byte[] { hsv[0], hsv[1], (byte)level })).ToArray();
            flood ??= new LightFlood();
            flood.Run(
                sources,
                brightness,
                chunks.Absorption,
                (x, y, z, level) =>
                {
                    IWorldChunk chunk = chunks.At(x, y, z);
                    int i = Index(x, y, z);
                    if (chunk.Lighting.GetBlocklight(i) < level)
                    {
                        chunk.Lighting.SetBlocklight(i, lightOfLevel[level]);
                    }
                });
            return true;
        }

        /// <summary>
        /// The light of a block that some lights reach, as the game stores it: the strongest one's level, and the colours
        /// mixed by level and rounded to the game's steps.
        /// </summary>
        /// <param name="lights">Hue, saturation and level of each light.</param>
        private static int Packed(ReadOnlySpan<byte> lights)
        {
            int strongest = 0;
            float total = 0;
            for (int i = 2; i < lights.Length; i += LightMix.BytesPerSource)
            {
                strongest = Math.Max(strongest, lights[i]);
                total += lights[i];
            }

            if (strongest == 0)
            {
                return 0;
            }

            // The game's own sums (ChunkIlluminator.RecalcBlockLightAtPos).
            float red = 0.5f;
            float green = 0.5f;
            float blue = 0.5f;
            for (int i = 0; i < lights.Length; i += LightMix.BytesPerSource)
            {
                int level = lights[i + 2];
                int rgb = ColorUtil.HsvToRgb(lights[i] * 4, lights[i + 1] * 32, level * 8);
                float share = level / total;
                red += (rgb >> 16) * share;
                green += ((rgb >> 8) & 0xFF) * share;
                blue += (rgb & 0xFF) * share;
            }

            int mixed = ColorUtil.Rgb2Hsv(red, green, blue);
            int hue = Math.Min((int)((mixed & 0xFF) / 4f + 0.5f), ColorUtil.HueQuantities - 1);
            int saturation = Math.Min((int)(((mixed >> 8) & 0xFF) / 32f + 0.5f), ColorUtil.SatQuantities - 1);
            return (strongest << 5) | (hue << 10) | (saturation << 16);
        }

        private static int Index(int x, int y, int z)
        {
            return (y % Chunk * Chunk + z % Chunk) * Chunk + x % Chunk;
        }
    }
}
