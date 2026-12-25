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
    /// Other glowing blocks, and short lists, are left to the game. Turned off by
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

        /// <summary>Lights the large batches of a column's queue and takes them off it; the game does what is left.</summary>
        public static void RunPrefix(object __instance, int chunkx, int chunkz)
        {
            if (failed || sapi == null || __instance is not IBlockAccessor blocks || blocks.GetMapChunk(chunkx, chunkz) is not { } mapChunk)
            {
                return;
            }

            try
            {
                List<Vec4i> queue = scheduled(mapChunk);
                if (queue == null || queue.Count < LeastUpdates)
                {
                    return;
                }

                foreach (IGrouping<int, Vec4i> kind in queue.GroupBy(update => update.W).Where(kind => kind.Count() >= LeastUpdates).ToList())
                {
                    if (kind.Max(update => update.Y) - kind.Min(update => update.Y) <= MostHeight && Light(blocks, kind.Key, kind))
                    {
                        queue.RemoveAll(update => update.W == kind.Key);
                    }
                }
            }
            catch (Exception e)
            {
                failed = true;
                sapi.Logger.Warning("[realisticrivers] Cave lava is lit by the game itself from now on: lighting it in one pass failed. {0}", e);
            }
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

            var chunks = new Dictionary<(int X, int Y, int Z), IWorldChunk>();
            IWorldChunk ChunkAt(int x, int y, int z)
            {
                if (x < 0 || y < 0 || z < 0)
                {
                    return null;
                }

                (int X, int Y, int Z) key = (x / Chunk, y / Chunk, z / Chunk);
                if (!chunks.TryGetValue(key, out IWorldChunk chunk))
                {
                    chunk = blocks.GetChunk(key.X, key.Y, key.Z);
                    chunk?.Unpack();
                    chunks[key] = chunk;
                }

                return chunk;
            }

            // Lava that a later step built over no longer glows.
            var sources = new List<(int X, int Y, int Z)>();
            foreach (Vec4i update in updates)
            {
                IWorldChunk chunk = ChunkAt(update.X, update.Y, update.Z);
                int i = Index(update.X, update.Y, update.Z);
                if (chunk != null && chunk.Data[i] == blockId)
                {
                    chunk.LightPositions.Add(i);
                    sources.Add((update.X, update.Y, update.Z));
                }
            }

            int[] lightOfLevel = Enumerable.Range(0, brightness + 1).Select(level => Packed(hsv, level)).ToArray();
            var at = new BlockPos(0);
            flood ??= new LightFlood();
            flood.Run(
                sources,
                brightness,
                (x, y, z) => ChunkAt(x, y, z)?.GetLightAbsorptionAt(Index(x, y, z), at.Set(x, y, z), sapi.World.Blocks) ?? LightFlood.Nothing,
                (x, y, z, level) =>
                {
                    IWorldChunk chunk = ChunkAt(x, y, z);
                    int i = Index(x, y, z);
                    if (chunk.Lighting.GetBlocklight(i) < level)
                    {
                        chunk.Lighting.SetBlocklight(i, lightOfLevel[level]);
                    }
                });
            return true;
        }

        /// <summary>A light level with the block's colour, as the game stores it: the colour at that brightness, rounded to the game's steps.</summary>
        private static int Packed(byte[] hsv, int level)
        {
            if (level == 0)
            {
                return 0;
            }

            // The game's own sums (ChunkIlluminator.RecalcBlockLightAtPos), for sources of one colour.
            int rgb = ColorUtil.HsvToRgb(hsv[0] * 4, hsv[1] * 32, level * 8);
            int back = ColorUtil.Rgb2Hsv((rgb >> 16) + 0.5f, ((rgb >> 8) & 0xFF) + 0.5f, (rgb & 0xFF) + 0.5f);
            int hue = Math.Min((int)((back & 0xFF) / 4f + 0.5f), ColorUtil.HueQuantities - 1);
            int saturation = Math.Min((int)(((back >> 8) & 0xFF) / 32f + 0.5f), ColorUtil.SatQuantities - 1);
            return (level << 5) | (hue << 10) | (saturation << 16);
        }

        private static int Index(int x, int y, int z)
        {
            return (y % Chunk * Chunk + z % Chunk) * Chunk + x % Chunk;
        }
    }
}
