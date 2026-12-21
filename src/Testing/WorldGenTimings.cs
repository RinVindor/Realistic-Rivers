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
    /// In test data folders (when <see cref="AutoTestConfig"/> is enabled) and while gameplay is profiled from the start
    /// (<see cref="RiversConfig.ProfileGameplay"/>): times every world generation step of standard worlds, the game's
    /// and the mod's, so a report can say where generation time goes. Each step is wrapped in a timer once the world
    /// generator is set up; in other worlds nothing is wrapped.
    /// </summary>
    public sealed class WorldGenTimings : ModSystem
    {
        private static readonly ConcurrentDictionary<string, Step> Steps = new ConcurrentDictionary<string, Step>();

        private static long columnsGenerated;

        private ICoreServerAPI sapi;

        /// <summary>Whether the steps are being timed in this world.</summary>
        public static bool Active { get; private set; }

        /// <summary>Chunk columns generated since the world started, while <see cref="Active"/>.</summary>
        public static long ColumnsGenerated => Interlocked.Read(ref columnsGenerated);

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
            Interlocked.Exchange(ref columnsGenerated, 0);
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

            bool profiling = false;
            try
            {
                profiling = sapi.LoadModConfig<RiversConfig>(RiversConfig.FileName)?.ProfileGameplay == true;
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[realisticrivers] {0} could not be read for the profiler setting: {1}", RiversConfig.FileName, e.Message);
            }

            IWorldGenHandler handlers = sapi.Event.GetRegisteredWorldGenHandlers("standard");
            if (!(autoTest?.Enabled == true || profiling) || handlers == null)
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

            bool counting = false;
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

                    // The first step of the first pass runs once for every chunk column generated.
                    bool countsColumns = !counting;
                    counting = true;
                    columns[k] = request =>
                    {
                        long start = Stopwatch.GetTimestamp();
                        inner(request);
                        step.Add(start);
                        if (countsColumns)
                        {
                            Interlocked.Increment(ref columnsGenerated);
                        }
                    };
                }
            }

            Active = true;
            LightingTimings.Start(sapi);
            sapi.Logger.Notification("[realisticrivers] Timing every world generation step for the {0}.", profiling ? "gameplay profile" : "test report");
        }

        /// <summary>The timer for one step, named by its pass and the class whose method it calls.</summary>
        private static Step StepFor(string pass, Delegate handler)
        {
            Type ownerType = handler.Target?.GetType() ?? handler.Method.DeclaringType;
            string owner = ownerType?.Name ?? "?";
            bool mine = ownerType?.Assembly == typeof(WorldGenTimings).Assembly;
            return Steps.GetOrAdd($"{pass}: {owner}", name => new Step(name, mine));
        }

        /// <summary>The time and calls of every step so far, by step name.</summary>
        public static Dictionary<string, StepTotals> Snapshot()
        {
            return Steps.Values.ToDictionary(step => step.Name, step => step.Totals());
        }

        /// <summary>
        /// Calls of the mod's own steps that took at least <see cref="SlowCallMs"/> so far, and the seconds they took:
        /// mostly a chunk column waiting for land or a river tile not built yet.
        /// </summary>
        public static (long Calls, double Seconds) OwnSlowCalls()
        {
            long calls = 0;
            double seconds = 0;
            foreach (Step step in Steps.Values)
            {
                if (step.Mine)
                {
                    StepTotals totals = step.Totals();
                    calls += totals.SlowCalls;
                    seconds += totals.SlowSeconds;
                }
            }

            return (calls, seconds);
        }

        /// <summary>
        /// The steps' time since <paramref name="since"/> (a <see cref="Snapshot"/>), most first, one per line; empty when
        /// nothing was timed.
        /// </summary>
        public static string Report(Dictionary<string, StepTotals> since)
        {
            if (!Active)
            {
                return string.Empty;
            }

            var lines = new List<(string Name, double Seconds, long Calls, bool Mine, StepTotals Now, StepTotals Before)>();
            var parts = new List<(string Name, double Seconds, long Calls, bool Mine, StepTotals Now, StepTotals Before)>();
            foreach (Step step in Steps.Values)
            {
                StepTotals now = step.Totals();
                StepTotals before = since != null && since.TryGetValue(step.Name, out StepTotals earlier) ? earlier : default;
                if (now.Calls > before.Calls)
                {
                    (step.Part ? parts : lines).Add((step.Name.Substring(step.Part ? "part: ".Length : 0), now.Seconds - before.Seconds, now.Calls - before.Calls, step.Mine, now, before));
                }
            }

            var summary = new StringBuilder();
            double total = lines.Sum(line => line.Seconds);
            double mine = lines.Where(line => line.Mine).Sum(line => line.Seconds);
            summary.AppendLine($"World generation steps: {total:0.0} s in all, summed over every thread; Realistic Rivers' own steps {mine:0.0} s of it ({100 * mine / Math.Max(total, 1e-9):0}%).");
            foreach ((string name, double seconds, long calls, _, StepTotals now, StepTotals before) in lines.OrderByDescending(line => line.Seconds))
            {
                summary.AppendLine(Line(name, seconds, calls, now, before, since != null));
            }

            summary.AppendLine($"A call of {SlowCallMs} ms or more in the mod's own steps is mostly a chunk column waiting for land or a river tile still being built.");
            if (parts.Count > 0)
            {
                summary.AppendLine("Inside the game's lighting step (Vegetation: GenLightSurvival):");
                foreach ((string name, double seconds, long calls, _, StepTotals now, StepTotals before) in parts.OrderByDescending(line => line.Seconds))
                {
                    summary.AppendLine(Line(name, seconds, calls, now, before, since != null));
                }

                summary.Append(LightingTimings.Summary());
            }

            return summary.ToString();
        }

        public override void Dispose()
        {
            LightingTimings.Stop();
            Active = false;
            Steps.Clear();
        }

        /// <summary>Time spent in one step, safe to add to from several threads.</summary>
        private static string Line(string name, double seconds, long calls, StepTotals now, StepTotals before, bool sinceEarlier)
        {
            long slow = now.SlowCalls - before.SlowCalls;
            string slowText = slow > 0 ? $"; {slow} took {SlowCallMs} ms or more, {now.SlowSeconds - before.SlowSeconds:0.0} s in all" : "";
            string worst = !sinceEarlier || now.WorstSince(before) ? $", worst {now.WorstMs:0} ms" : "";
            return $"  {name}: {seconds:0.00} s over {calls} calls ({1000 * seconds / calls:0.0} ms each{worst}{slowText}).";
        }

        /// <summary>A step's call that takes this long or more is counted as slow, in milliseconds.</summary>
        public const int SlowCallMs = 100;

        /// <summary>
        /// A step's totals at one moment. <see cref="WorstMs"/> is the slowest call so far, and <see cref="WorstAtCall"/>
        /// the number of the call it was, so a report since an earlier moment can tell whether it came after it.
        /// </summary>
        public readonly struct StepTotals
        {
            public StepTotals(double seconds, long calls, long slowCalls, double slowSeconds, double worstMs, long worstAtCall)
            {
                Seconds = seconds;
                Calls = calls;
                SlowCalls = slowCalls;
                SlowSeconds = slowSeconds;
                WorstMs = worstMs;
                WorstAtCall = worstAtCall;
            }

            public double Seconds { get; }

            public long Calls { get; }

            public long SlowCalls { get; }

            public double SlowSeconds { get; }

            public double WorstMs { get; }

            public long WorstAtCall { get; }

            /// <summary>Whether the slowest call came after <paramref name="before"/> was taken.</summary>
            public bool WorstSince(StepTotals before)
            {
                return WorstAtCall > before.Calls;
            }
        }

        /// <summary>
        /// A timed part inside one of the game's steps (see <see cref="LightingTimings"/>): listed on its own under the
        /// steps and left out of their totals, which already hold it.
        /// </summary>
        internal static Step PartStep(string name)
        {
            return Steps.GetOrAdd("part: " + name, key => new Step(key, false, true));
        }

        internal sealed class Step
        {
            private static readonly long SlowTicks = Stopwatch.Frequency * SlowCallMs / 1000;
            private readonly object worstLock = new object();
            private long ticks;
            private long calls;
            private long slowCalls;
            private long slowTicks;
            private long worstTicks;
            private long worstAtCall;

            public Step(string name, bool mine, bool part = false)
            {
                Name = name;
                Mine = mine;
                Part = part;
            }

            /// <summary>Whether this is a part inside another step rather than a step (see <see cref="PartStep"/>).</summary>
            public bool Part { get; }

            public string Name { get; }

            /// <summary>Whether the step is one of this mod's.</summary>
            public bool Mine { get; }

            public double Seconds => Interlocked.Read(ref ticks) / (double)Stopwatch.Frequency;

            public long Calls => Interlocked.Read(ref calls);

            public void Add(long start)
            {
                long took = Stopwatch.GetTimestamp() - start;
                Interlocked.Add(ref ticks, took);
                long call = Interlocked.Increment(ref calls);
                if (took >= SlowTicks)
                {
                    Interlocked.Increment(ref slowCalls);
                    Interlocked.Add(ref slowTicks, took);
                }

                if (took > Interlocked.Read(ref worstTicks))
                {
                    lock (worstLock)
                    {
                        if (took > worstTicks)
                        {
                            worstTicks = took;
                            worstAtCall = call;
                        }
                    }
                }
            }

            public StepTotals Totals()
            {
                double frequency = Stopwatch.Frequency;
                long worst;
                long worstCall;
                lock (worstLock)
                {
                    worst = worstTicks;
                    worstCall = worstAtCall;
                }

                return new StepTotals(Interlocked.Read(ref ticks) / frequency, Interlocked.Read(ref calls), Interlocked.Read(ref slowCalls), Interlocked.Read(ref slowTicks) / frequency, 1000 * worst / frequency, worstCall);
            }
        }
    }
}
