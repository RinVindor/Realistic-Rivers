using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// In test data folders only (when <see cref="AutoTestConfig"/> is enabled): times every world generation step of
    /// standard worlds, the game's and the mod's, so a test report can say where generation time goes. Each step is
    /// wrapped in a timer once the world generator is set up; in ordinary worlds nothing is wrapped.
    /// </summary>
    public sealed class WorldGenTimings : ModSystem
    {
        private static readonly ConcurrentDictionary<string, Step> Steps = new ConcurrentDictionary<string, Step>();

        private ICoreServerAPI sapi;

        /// <summary>Whether the steps are being timed in this world.</summary>
        public static bool Active { get; private set; }

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After the mod's own terrain (1.01), which swaps the game's terrain step for its own when the world generator is set up.</summary>
        public override double ExecuteOrder()
        {
            return 1.02;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            Active = false;
            Steps.Clear();
            api.Event.InitWorldGenerator(OnInitWorldGen, "standard");
        }

        private void OnInitWorldGen()
        {
            AutoTestConfig autoTest = null;
            try
            {
                autoTest = sapi.LoadModConfig<AutoTestConfig>(AutoTestConfig.FileName);
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[realisticrivers] World generation steps are not timed: {0} could not be read: {1}", AutoTestConfig.FileName, e.Message);
            }

            IWorldGenHandler handlers = sapi.Event.GetRegisteredWorldGenHandlers("standard");
            if (autoTest == null || !autoTest.Enabled || handlers == null)
            {
                return;
            }

            List<MapRegionGeneratorDelegate> regions = handlers.OnMapRegionGen;
            for (int k = 0; k < regions.Count; k++)
            {
                MapRegionGeneratorDelegate inner = regions[k];
                Step step = StepFor("map region", inner);
                regions[k] = (IMapRegion region, int regionX, int regionZ, ITreeAttribute generatorArgs) =>
                {
                    long start = Stopwatch.GetTimestamp();
                    inner(region, regionX, regionZ, generatorArgs);
                    step.Add(start);
                };
            }

            List<MapChunkGeneratorDelegate> mapChunks = handlers.OnMapChunkGen;
            for (int k = 0; k < mapChunks.Count; k++)
            {
                MapChunkGeneratorDelegate inner = mapChunks[k];
                Step step = StepFor("map chunk", inner);
                mapChunks[k] = (IMapChunk mapChunk, int chunkX, int chunkZ) =>
                {
                    long start = Stopwatch.GetTimestamp();
                    inner(mapChunk, chunkX, chunkZ);
                    step.Add(start);
                };
            }

            for (int pass = 0; pass < handlers.OnChunkColumnGen.Length; pass++)
            {
                List<ChunkColumnGenerationDelegate> columns = handlers.OnChunkColumnGen[pass];
                if (columns == null)
                {
                    continue;
                }

                string passName = ((EnumWorldGenPass)pass).ToString();
                for (int k = 0; k < columns.Count; k++)
                {
                    ChunkColumnGenerationDelegate inner = columns[k];
                    Step step = StepFor(passName, inner);
                    columns[k] = request =>
                    {
                        long start = Stopwatch.GetTimestamp();
                        inner(request);
                        step.Add(start);
                    };
                }
            }

            Active = true;
            sapi.Logger.Notification("[realisticrivers] Timing every world generation step for the test report.");
        }

        /// <summary>The timer for one step, named by its pass and the class whose method it calls.</summary>
        private static Step StepFor(string pass, Delegate handler)
        {
            string owner = handler.Target?.GetType().Name ?? handler.Method.DeclaringType?.Name ?? "?";
            return Steps.GetOrAdd($"{pass}: {owner}", name => new Step(name));
        }

        /// <summary>The time and calls of every step so far, by step name.</summary>
        public static Dictionary<string, (double Seconds, long Calls)> Snapshot()
        {
            return Steps.Values.ToDictionary(step => step.Name, step => (step.Seconds, step.Calls));
        }

        /// <summary>
        /// The steps' time since <paramref name="since"/> (a <see cref="Snapshot"/>), most first, one per line; empty when
        /// nothing was timed.
        /// </summary>
        public static string Report(Dictionary<string, (double Seconds, long Calls)> since)
        {
            if (!Active)
            {
                return string.Empty;
            }

            var lines = new List<(string Name, double Seconds, long Calls)>();
            foreach (Step step in Steps.Values)
            {
                (double seconds, long calls) = since != null && since.TryGetValue(step.Name, out var before) ? before : (0, 0);
                if (step.Calls > calls)
                {
                    lines.Add((step.Name, step.Seconds - seconds, step.Calls - calls));
                }
            }

            var summary = new StringBuilder();
            double total = lines.Sum(line => line.Seconds);
            summary.AppendLine($"World generation steps: {total:0.0} s in all, summed over every thread.");
            foreach ((string name, double seconds, long calls) in lines.OrderByDescending(line => line.Seconds))
            {
                summary.AppendLine($"  {name}: {seconds:0.00} s over {calls} calls ({1000 * seconds / calls:0.0} ms each).");
            }

            return summary.ToString();
        }

        public override void Dispose()
        {
            Active = false;
            Steps.Clear();
        }

        /// <summary>Time spent in one step, safe to add to from several threads.</summary>
        private sealed class Step
        {
            private long ticks;
            private long calls;

            public Step(string name)
            {
                Name = name;
            }

            public string Name { get; }

            public double Seconds => Interlocked.Read(ref ticks) / (double)Stopwatch.Frequency;

            public long Calls => Interlocked.Read(ref calls);

            public void Add(long start)
            {
                Interlocked.Add(ref ticks, Stopwatch.GetTimestamp() - start);
                Interlocked.Increment(ref calls);
            }
        }
    }
}
