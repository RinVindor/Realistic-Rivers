using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;

namespace RealisticRivers.Profiling
{
    /// <summary>
    /// Records how long each server tick or render frame took while gameplay is profiled: the spread of times, the slow
    /// ones and what the game's frame profiler says they spent their time on, garbage collection pauses that fell in
    /// them, and a timeline every <see cref="TimelineSeconds"/> seconds. Used on the main thread of one side only.
    /// </summary>
    public sealed class TickRecorder
    {
        public const int TimelineSeconds = 10;

        /// <summary>Slowest ticks kept with their full breakdown.</summary>
        private const int WorstKept = 12;

        /// <summary>Highest time, in ms, the spread of times tells apart; slower ticks are counted together.</summary>
        private const int HistogramMs = 2000;

        /// <summary>Thresholds, in ms, the report counts slow ticks at. Not from a source; chosen as steps a player notices.</summary>
        private static readonly int[] Tiers = { 100, 250, 1000 };

        private readonly string unit;
        private readonly double slowMs;
        private readonly int[] histogram = new int[HistogramMs + 1];
        private readonly long[] tierCounts = new long[Tiers.Length];
        private readonly ProfileTree everyTick = new ProfileTree("all");
        private readonly ProfileTree slowTicks = new ProfileTree("all");
        private readonly List<Worst> worst = new List<Worst>();
        private readonly Stopwatch sinceStart = Stopwatch.StartNew();
        private readonly List<string> timeline = new List<string>();
        private readonly string extraHeader;
        private readonly Func<string> extraColumns;

        private long count;
        private double sumMs;
        private long slowCount;
        private long withBreakdown;
        private double slowSumMs;
        private double slowOutsideMs;
        private long slowWithFullCollection;
        private double slowGcPauseMs;

        private readonly int[] collectionsAtStart = new int[3];
        private readonly int[] collectionsLast = new int[3];
        private readonly TimeSpan pauseAtStart;
        private TimeSpan pauseLast;
        private readonly long allocatedAtStart;

        private Bucket bucket;

        /// <param name="unit">What one recorded step is called in the report: "tick" or "frame".</param>
        /// <param name="slowMs">Steps at least this long count as slow and are broken down.</param>
        /// <param name="extraHeader">Further timeline columns, comma-separated, filled by <paramref name="extraColumns"/>.</param>
        public TickRecorder(string unit, double slowMs, string extraHeader = null, Func<string> extraColumns = null)
        {
            this.unit = unit;
            this.slowMs = slowMs;
            this.extraHeader = extraHeader;
            this.extraColumns = extraColumns;
            StartedAt = DateTime.Now;
            for (int gen = 0; gen < 3; gen++)
            {
                collectionsAtStart[gen] = collectionsLast[gen] = GC.CollectionCount(gen);
            }

            pauseAtStart = pauseLast = GC.GetTotalPauseDuration();
            allocatedAtStart = GC.GetTotalAllocatedBytes();
            bucket = new Bucket(0, allocatedAtStart);
        }

        public DateTime StartedAt { get; }

        public double SlowMs => slowMs;

        public long Count => count;

        public long SlowCount => slowCount;

        public double WorstMs => worst.Count == 0 ? 0 : worst.Max(entry => entry.IntervalMs);

        /// <summary>Whether the game split any recorded tick into sections (its frame profiler ran).</summary>
        public bool HasBreakdown => withBreakdown > 0;

        /// <summary>
        /// Records one step: <paramref name="intervalMs"/> from the start of the previous step to the start of this one,
        /// and the game's breakdown of the previous step (null when the game's frame profiler did not run).
        /// </summary>
        public void Record(double intervalMs, ProfileEntryRange breakdown)
        {
            bool fullCollection = false;
            bool anyCollection = false;
            for (int gen = 0; gen < 3; gen++)
            {
                int now = GC.CollectionCount(gen);
                if (now != collectionsLast[gen])
                {
                    anyCollection = true;
                    fullCollection |= gen == 2;
                    collectionsLast[gen] = now;
                }
            }

            TimeSpan pause = GC.GetTotalPauseDuration();
            double pauseMs = (pause - pauseLast).TotalMilliseconds;
            pauseLast = pause;

            count++;
            sumMs += intervalMs;
            histogram[Math.Clamp((int)intervalMs, 0, HistogramMs)]++;
            if (breakdown != null)
            {
                everyTick.Add(breakdown);
                withBreakdown++;
            }

            bool slow = intervalMs >= slowMs;
            if (slow)
            {
                slowCount++;
                slowSumMs += intervalMs;
                for (int tier = 0; tier < Tiers.Length; tier++)
                {
                    if (intervalMs >= Tiers[tier])
                    {
                        tierCounts[tier]++;
                    }
                }

                double profiledMs = breakdown == null ? 0 : 1000.0 * breakdown.ElapsedTicks / Stopwatch.Frequency;
                if (breakdown != null)
                {
                    slowTicks.Add(breakdown);
                    slowOutsideMs += Math.Max(0, intervalMs - profiledMs);
                }

                if (fullCollection)
                {
                    slowWithFullCollection++;
                }

                slowGcPauseMs += pauseMs;
                Remember(intervalMs, profiledMs, breakdown, anyCollection, fullCollection, pauseMs);
            }

            AddToTimeline(intervalMs, slow, pauseMs, fullCollection);
        }

        private void Remember(double intervalMs, double profiledMs, ProfileEntryRange breakdown, bool anyCollection, bool fullCollection, double pauseMs)
        {
            if (worst.Count >= WorstKept && intervalMs <= worst[^1].IntervalMs)
            {
                return;
            }

            string sections = null;
            if (breakdown != null)
            {
                var single = new ProfileTree("all");
                single.Add(breakdown);
                sections = single.Render(0.03, 6, 1, "      ");
            }

            string collection = !anyCollection ? "no garbage collection" : $"garbage collection{(fullCollection ? " (full, gen 2)" : "")}, {pauseMs:0} ms paused";
            worst.Add(new Worst(DateTime.Now, sinceStart.Elapsed, intervalMs, profiledMs, collection, sections));
            worst.Sort((a, b) => b.IntervalMs.CompareTo(a.IntervalMs));
            if (worst.Count > WorstKept)
            {
                worst.RemoveAt(worst.Count - 1);
            }
        }

        private void AddToTimeline(double intervalMs, bool slow, double pauseMs, bool fullCollection)
        {
            int second = (int)sinceStart.Elapsed.TotalSeconds;
            while (second >= bucket.StartSecond + TimelineSeconds)
            {
                CloseBucket();
            }

            bucket.Count++;
            bucket.SumMs += intervalMs;
            bucket.WorstMs = Math.Max(bucket.WorstMs, intervalMs);
            bucket.Slow += slow ? 1 : 0;
            bucket.PauseMs += pauseMs;
            bucket.FullCollections += fullCollection ? 1 : 0;
        }

        private void CloseBucket()
        {
            long allocated = GC.GetTotalAllocatedBytes();
            string row = BucketRow(allocated);
            if (extraColumns != null)
            {
                row += "," + extraColumns();
            }

            timeline.Add(row);
            bucket = new Bucket(bucket.StartSecond + TimelineSeconds, allocated);
        }

        private string BucketRow(long allocated)
        {
            return string.Join(",",
                bucket.StartSecond.ToString(CultureInfo.InvariantCulture),
                bucket.Count.ToString(CultureInfo.InvariantCulture),
                (bucket.Count == 0 ? 0 : bucket.SumMs / bucket.Count).ToString("0.0", CultureInfo.InvariantCulture),
                bucket.WorstMs.ToString("0.0", CultureInfo.InvariantCulture),
                bucket.Slow.ToString(CultureInfo.InvariantCulture),
                bucket.PauseMs.ToString("0", CultureInfo.InvariantCulture),
                bucket.FullCollections.ToString(CultureInfo.InvariantCulture),
                ((allocated - bucket.AllocatedAtStart) / (1024.0 * 1024.0)).ToString("0", CultureInfo.InvariantCulture));
        }

        /// <summary>The timeline as CSV, one row every <see cref="TimelineSeconds"/> seconds.</summary>
        public string TimelineCsv()
        {
            var csv = new StringBuilder();
            csv.Append($"seconds,{unit}s,mean_ms,worst_ms,slow_{unit}s,gc_pause_ms,full_gcs,allocated_mb");
            csv.AppendLine(extraHeader != null ? "," + extraHeader : "");
            foreach (string row in timeline)
            {
                csv.AppendLine(row);
            }

            // The period still running, without the further columns, which are counted per whole period.
            if (bucket.Count > 0)
            {
                csv.AppendLine(BucketRow(GC.GetTotalAllocatedBytes()));
            }

            return csv.ToString();
        }

        /// <summary>The time below which <paramref name="share"/> of all recorded steps fell, in whole ms.</summary>
        private int Percentile(double share)
        {
            long wanted = (long)Math.Ceiling(count * share);
            long seen = 0;
            for (int ms = 0; ms <= HistogramMs; ms++)
            {
                seen += histogram[ms];
                if (seen >= wanted)
                {
                    return ms;
                }
            }

            return HistogramMs;
        }

        /// <summary>The recording so far, as plain text for the report.</summary>
        public string Report()
        {
            var report = new StringBuilder();
            double minutes = sinceStart.Elapsed.TotalMinutes;
            if (count == 0)
            {
                report.AppendLine($"No {unit}s recorded.");
                return report.ToString();
            }

            string over = HistogramMs.ToString(CultureInfo.InvariantCulture);
            string Ms(int ms) => ms >= HistogramMs ? over + "+ ms" : ms + " ms";
            report.AppendLine($"{count} {unit}s over {minutes:0.0} min: mean {sumMs / count:0.0} ms, median {Ms(Percentile(0.5))}, 99% under {Ms(Percentile(0.99))}, 99.9% under {Ms(Percentile(0.999))}, worst {WorstMs:0} ms.");
            report.Append($"Slow {unit}s (at least {slowMs:0} ms): {slowCount} ({slowCount / Math.Max(minutes, 1.0 / 60):0.0} a minute, {slowSumMs / 1000:0.0} s in all)");
            for (int tier = 0; tier < Tiers.Length; tier++)
            {
                report.Append($"; at least {Tiers[tier]} ms: {tierCounts[tier]}");
            }

            report.AppendLine(".");

            int[] collections = new int[3];
            for (int gen = 0; gen < 3; gen++)
            {
                collections[gen] = GC.CollectionCount(gen) - collectionsAtStart[gen];
            }

            double allocatedMb = (GC.GetTotalAllocatedBytes() - allocatedAtStart) / (1024.0 * 1024.0);
            report.AppendLine($"Garbage collection (whole game process): {collections[0]} gen 0, {collections[1]} gen 1, {collections[2]} full (gen 2) collections, {(GC.GetTotalPauseDuration() - pauseAtStart).TotalMilliseconds:0} ms paused in all; {allocatedMb / Math.Max(minutes, 1.0 / 60):0} MB allocated a minute; {GC.GetTotalMemory(false) / (1024 * 1024)} MB in use now.");
            if (slowCount > 0)
            {
                report.AppendLine($"Garbage collection in slow {unit}s: {slowGcPauseMs:0} ms of the {slowSumMs:0} ms they took; {slowWithFullCollection} of {slowCount} had a full collection.");
            }

            if (!HasBreakdown)
            {
                report.AppendLine($"The game's frame profiler gave no breakdown of the {unit}s, so only their times are known.");
                AppendWorst(report);
                return report.ToString();
            }

            if (slowCount > 0)
            {
                report.AppendLine($"Time in slow {unit}s the game's profiler did not split up (waiting, garbage collection, or work outside its sections): {slowOutsideMs:0} ms.");
                report.AppendLine();
                report.AppendLine($"Where the time in slow {unit}s went, by innermost section (summed over every slow {unit}):");
                foreach ((string path, double ms, long calls) in slowTicks.Leaves(15).Where(leaf => leaf.Milliseconds >= 1))
                {
                    report.AppendLine($"  {ms:0} ms ({100 * ms / Math.Max(slowSumMs, 1):0}%), {calls} calls: {path}");
                }

                report.AppendLine();
                report.AppendLine($"Slow {unit}s by section:");
                report.Append(slowTicks.Render(0.01, 8));
            }

            report.AppendLine();
            report.AppendLine($"Every {unit} by section (where time goes on average):");
            report.Append(everyTick.Render(0.01, 6, withBreakdown));
            AppendWorst(report);
            return report.ToString();
        }

        private void AppendWorst(StringBuilder report)
        {
            if (worst.Count == 0)
            {
                return;
            }

            report.AppendLine();
            report.AppendLine($"Slowest {unit}s:");
            foreach (Worst entry in worst)
            {
                string profiled = entry.Sections == null ? "" : $", {entry.ProfiledMs:0} ms of it in the game's sections";
                report.AppendLine($"  {entry.At:HH:mm:ss} ({entry.IntoRecording:hh\\:mm\\:ss} in): {entry.IntervalMs:0} ms{profiled}; {entry.Collection}.");
                if (entry.Sections != null)
                {
                    report.Append(entry.Sections);
                }
            }
        }

        private sealed class Bucket
        {
            public Bucket(int startSecond, long allocatedAtStart)
            {
                StartSecond = startSecond;
                AllocatedAtStart = allocatedAtStart;
            }

            public int StartSecond { get; }

            public long AllocatedAtStart { get; }

            public long Count;
            public double SumMs;
            public double WorstMs;
            public long Slow;
            public double PauseMs;
            public long FullCollections;
        }

        private sealed record Worst(DateTime At, TimeSpan IntoRecording, double IntervalMs, double ProfiledMs, string Collection, string Sections);
    }
}
