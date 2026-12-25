using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// Splits the game's lighting step (GenLightSurvival in the vegetation pass) into its two parts while world
    /// generation steps are timed (see <see cref="WorldGenTimings"/>): filling and flooding sunlight
    /// (<c>SunFloodChunkColumnForWorldGen</c>), and the light of glowing blocks earlier steps placed, such as the lava
    /// the game's caves lay at the bottom of the world where its geologic activity is high
    /// (<c>RunScheduledBlockLightUpdates</c>). Counts those light updates by block, and keeps the slowest calls with where
    /// they were and the geologic activity there. Only times and counts: the game's code runs unchanged.
    /// </summary>
    internal static class LightingTimings
    {
        public const string HarmonyId = "realisticrivers.profiling.lighting";

        /// <summary>The cave generator lays lava up to this height (and queues its light) where geologic activity is high.</summary>
        private const int LavaLayerTop = 11;

        private const int SlowKept = 12;

        private static readonly object SlowLock = new object();
        private static readonly List<SlowCall> Slowest = new List<SlowCall>();
        private static readonly ConcurrentDictionary<int, long> UpdatesByBlock = new ConcurrentDictionary<int, long>();

        private static Harmony harmony;
        private static ICoreServerAPI sapi;
        private static FieldInfo scheduledField;
        private static WorldGenTimings.Step sunlight;
        private static WorldGenTimings.Step glowing;
        private static long updates;
        private static long lavaLayerUpdates;

        public static bool Active => harmony != null;

        public static void Start(ICoreServerAPI api)
        {
            if (harmony != null)
            {
                return;
            }

            try
            {
                MethodInfo sunFlood = AccessTools.Method("Vintagestory.Server.WorldAPI:SunFloodChunkColumnForWorldGen");
                MethodInfo scheduled = AccessTools.Method("Vintagestory.Server.BlockAccessorWorldGen:RunScheduledBlockLightUpdates");
                scheduledField = AccessTools.Field("Vintagestory.Server.ServerMapChunk:ScheduledBlockLightUpdates");
                if (sunFlood == null || scheduled == null || scheduledField == null)
                {
                    api.Logger.Notification("[realisticrivers] The game's lighting step is timed as a whole: its parts were not found in this game version.");
                    return;
                }

                sapi = api;
                sunlight = WorldGenTimings.PartStep("sunlight (filling and flooding)");
                glowing = WorldGenTimings.PartStep("light of glowing blocks placed earlier (lava, ...)");
                harmony = new Harmony(HarmonyId);
                harmony.Patch(sunFlood, prefix: new HarmonyMethod(typeof(LightingTimings), nameof(SunPrefix)), postfix: new HarmonyMethod(typeof(LightingTimings), nameof(SunPostfix)));
                harmony.Patch(scheduled, prefix: new HarmonyMethod(typeof(LightingTimings), nameof(GlowPrefix)), postfix: new HarmonyMethod(typeof(LightingTimings), nameof(GlowPostfix)));
            }
            catch (Exception e)
            {
                api.Logger.Warning("[realisticrivers] The game's lighting step could not be split for timing: {0}", e.Message);
                Stop();
            }
        }

        public static void Stop()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            sapi = null;
            lock (SlowLock)
            {
                Slowest.Clear();
            }

            UpdatesByBlock.Clear();
            Interlocked.Exchange(ref updates, 0);
            Interlocked.Exchange(ref lavaLayerUpdates, 0);
        }

        public static void SunPrefix(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        public static void SunPostfix(long __state, IWorldChunk[] chunks, int chunkX, int chunkZ)
        {
            try
            {
                sunlight?.Add(__state);
                double ms = Ms(__state);
                if (ms >= WorldGenTimings.SlowCallMs)
                {
                    int yMax = chunks != null && chunks.Length > 0 ? chunks[0].MapChunk?.YMax ?? -1 : -1;
                    Keep(new SlowCall("sunlight", chunkX, chunkZ, ms, 0, 0, GeologicActivity(chunks?[0]?.MapChunk, chunkX, chunkZ), yMax));
                }
            }
            catch (Exception)
            {
                // Timing must never break world generation.
            }
        }

        public static void GlowPrefix(object __instance, int chunkx, int chunkz, out (long Start, int Count, int Lava) __state)
        {
            __state = (Stopwatch.GetTimestamp(), 0, 0);
            try
            {
                IMapChunk mapChunk = (__instance as IBlockAccessor)?.GetMapChunk(chunkx, chunkz);
                if (mapChunk == null || scheduledField?.GetValue(mapChunk) is not List<Vec4i> list || list.Count == 0)
                {
                    return;
                }

                int lava = 0;
                foreach (Vec4i update in list)
                {
                    UpdatesByBlock.AddOrUpdate(update.W, 1, (_, count) => count + 1);
                    if (update.Y <= LavaLayerTop)
                    {
                        lava++;
                    }
                }

                Interlocked.Add(ref updates, list.Count);
                Interlocked.Add(ref lavaLayerUpdates, lava);
                __state = (__state.Start, list.Count, lava);
            }
            catch (Exception)
            {
                // As above.
            }
        }

        public static void GlowPostfix(object __instance, int chunkx, int chunkz, (long Start, int Count, int Lava) __state)
        {
            try
            {
                glowing?.Add(__state.Start);
                double ms = Ms(__state.Start);
                if (ms >= WorldGenTimings.SlowCallMs)
                {
                    IMapChunk mapChunk = (__instance as IBlockAccessor)?.GetMapChunk(chunkx, chunkz);
                    Keep(new SlowCall("glowing blocks", chunkx, chunkz, ms, __state.Count, __state.Lava, GeologicActivity(mapChunk, chunkx, chunkz), mapChunk?.YMax ?? -1));
                }
            }
            catch (Exception)
            {
                // As above.
            }
        }

        /// <summary>The light updates counted and the slowest parts of the lighting step this session, for the report.</summary>
        public static string Summary()
        {
            if (!Active)
            {
                return string.Empty;
            }

            var report = new StringBuilder();
            long total = Interlocked.Read(ref updates);
            long lava = Interlocked.Read(ref lavaLayerUpdates);
            string blocks = string.Join(", ", UpdatesByBlock.OrderByDescending(entry => entry.Value).Take(4).Select(entry => $"{BlockName(entry.Key)} {entry.Value}"));
            report.AppendLine($"  Light updates of glowing blocks this session: {total}, {lava} of them at the cave lava layer (y {LavaLayerTop} and below){(blocks.Length > 0 ? "; most: " + blocks : "")}.");

            List<SlowCall> slowest;
            lock (SlowLock)
            {
                slowest = Slowest.OrderByDescending(call => call.Ms).ToList();
            }

            if (slowest.Count > 0)
            {
                report.AppendLine($"  Slowest parts this session (chunk column, block position, geologic activity there 0-255; the game lays cave lava where it is 88 or more):");
                foreach (SlowCall call in slowest)
                {
                    string count = call.Part == "glowing blocks" ? $", {call.Updates} updates ({call.LavaLayer} at the lava layer)" : "";
                    report.AppendLine($"    {call.Part}: {call.Ms:0} ms at chunk {call.ChunkX}, {call.ChunkZ} (x {call.ChunkX * 32 + 16}, z {call.ChunkZ * 32 + 16}), activity {call.Activity}, top of land y {call.YMax}{count}.");
                }
            }

            return report.ToString();
        }

        private static double Ms(long start)
        {
            return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        }

        private static void Keep(SlowCall call)
        {
            lock (SlowLock)
            {
                Slowest.Add(call);
                if (Slowest.Count > SlowKept)
                {
                    Slowest.Remove(Slowest.OrderBy(kept => kept.Ms).First());
                }
            }
        }

        /// <summary>The game's geologic activity (the climate map's lowest byte) at a chunk, read the way its cave generator reads it.</summary>
        private static int GeologicActivity(IMapChunk mapChunk, int chunkX, int chunkZ)
        {
            IntDataMap2D map = mapChunk?.MapRegion?.ClimateMap;
            if (map?.Data == null || map.Data.Length == 0 || sapi == null)
            {
                return -1;
            }

            int chunksPerRegion = sapi.WorldManager.RegionSize / 32;
            float step = (float)map.InnerSize / chunksPerRegion;
            return map.GetUnpaddedInt((int)(chunkX % chunksPerRegion * step), (int)(chunkZ % chunksPerRegion * step)) & 0xFF;
        }

        private static string BlockName(int id)
        {
            try
            {
                return sapi?.World.GetBlock(id)?.Code?.ToShortString() ?? id.ToString();
            }
            catch (Exception)
            {
                return id.ToString();
            }
        }

        private readonly struct SlowCall
        {
            public SlowCall(string part, int chunkX, int chunkZ, double ms, int updates, int lavaLayer, int activity, int yMax)
            {
                Part = part;
                ChunkX = chunkX;
                ChunkZ = chunkZ;
                Ms = ms;
                Updates = updates;
                LavaLayer = lavaLayer;
                Activity = activity;
                YMax = yMax;
            }

            public string Part { get; }

            public int ChunkX { get; }

            public int ChunkZ { get; }

            public double Ms { get; }

            public int Updates { get; }

            public int LavaLayer { get; }

            public int Activity { get; }

            public int YMax { get; }
        }
    }
}
