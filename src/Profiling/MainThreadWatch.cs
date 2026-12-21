using System.Diagnostics;
using Vintagestory.API.Common;

namespace RealisticRivers.Profiling
{
    /// <summary>
    /// Times one side's main thread, step by step (server ticks or render frames), and collects the game's own breakdown
    /// of each step. The game's <see cref="FrameProfilerUtil"/> only splits a step into sections while
    /// <see cref="FrameProfilerUtil.PrintSlowTicks"/> or <see cref="FrameProfilerUtil.Enabled"/> is on; this turns on
    /// the first with a threshold no step reaches, so every step is split but the game logs none of them, and puts the
    /// game's settings back afterwards.
    /// </summary>
    public sealed class MainThreadWatch
    {
        /// <summary>Slow-step threshold set on the game's profiler while recording: high enough that the game logs nothing itself.</summary>
        private const int SilentThreshold = int.MaxValue;

        private readonly FrameProfilerUtil profiler;
        private readonly TickRecorder recorder;
        private readonly Stopwatch clock = new Stopwatch();

        private bool savedPrintSlowTicks;
        private int savedThreshold;
        private ProfileEntryRange lastRoot;
        private bool skipNext = true;

        public MainThreadWatch(FrameProfilerUtil profiler, TickRecorder recorder)
        {
            this.profiler = profiler;
            this.recorder = recorder;
        }

        public TickRecorder Recorder => recorder;

        public void Start()
        {
            if (profiler != null)
            {
                savedPrintSlowTicks = profiler.PrintSlowTicks;
                savedThreshold = profiler.PrintSlowTicksThreshold;
            }

            clock.Restart();
            skipNext = true;
        }

        /// <summary>Call at the start of every step, on the main thread.</summary>
        public void OnStep()
        {
            double intervalMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();

            ProfileEntryRange root = null;
            if (profiler != null)
            {
                // The game may switch its own slow-tick logging on and off meanwhile; keep the breakdown running either way.
                if (!profiler.PrintSlowTicks)
                {
                    profiler.PrintSlowTicksThreshold = SilentThreshold;
                    profiler.PrintSlowTicks = true;
                }

                if (profiler.PrevRootEntry != lastRoot)
                {
                    root = lastRoot = profiler.PrevRootEntry;
                }
            }

            if (skipNext)
            {
                skipNext = false;
                return;
            }

            recorder.Record(intervalMs, root);
        }

        /// <summary>Leaves the next step out, after a pause that is not lag (a paused game, a closed menu).</summary>
        public void SkipNext()
        {
            skipNext = true;
        }

        public void Stop()
        {
            if (profiler == null)
            {
                return;
            }

            // Put the game's own settings back unless the game's slow-tick logging was switched on meanwhile.
            if (profiler.PrintSlowTicksThreshold == SilentThreshold)
            {
                profiler.PrintSlowTicks = savedPrintSlowTicks;
                profiler.PrintSlowTicksThreshold = savedThreshold;
            }
        }
    }
}
