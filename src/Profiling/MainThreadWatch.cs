using System;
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
    /// The server keeps one profiler per thread (<c>ServerMain.FrameProfiler</c> is thread-static, game 1.23), so the
    /// profiler is looked up on the first step, on the main thread, rather than when recording starts.
    /// </summary>
    public sealed class MainThreadWatch
    {
        /// <summary>Slow-step threshold set on the game's profiler while recording: high enough that the game logs nothing itself.</summary>
        private const int SilentThreshold = int.MaxValue;

        private readonly Func<FrameProfilerUtil> findProfiler;
        private readonly System.Func<ProfileEntryRange, bool> isStep;
        private readonly TickRecorder recorder;
        private FrameProfilerUtil profiler;
        private readonly Stopwatch clock = new Stopwatch();

        private bool savedPrintSlowTicks;
        private int savedThreshold;
        private ProfileEntryRange lastRoot;
        private int stepsToSkip = 1;

        /// <param name="findProfiler">The game's profiler for the main thread, read on the main thread.</param>
        /// <param name="isStep">
        /// Whether a breakdown the game left is one of a whole step; the game also profiles some other work on its own
        /// (the client's mouse clicks), and those are left out. Null takes every breakdown.
        /// </param>
        public MainThreadWatch(Func<FrameProfilerUtil> findProfiler, TickRecorder recorder, System.Func<ProfileEntryRange, bool> isStep = null)
        {
            this.findProfiler = findProfiler;
            this.recorder = recorder;
            this.isStep = isStep;
        }

        public TickRecorder Recorder => recorder;

        public void Start()
        {
            clock.Restart();
            stepsToSkip = 1;
        }

        /// <summary>Call at the start of every step, on the main thread.</summary>
        public void OnStep()
        {
            double intervalMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();

            if (profiler == null)
            {
                profiler = findProfiler();
                if (profiler != null)
                {
                    savedPrintSlowTicks = profiler.PrintSlowTicks;
                    savedThreshold = profiler.PrintSlowTicksThreshold;
                }
            }

            ProfileEntryRange root = null;
            if (profiler != null)
            {
                // The game may switch its own slow-tick logging on and off meanwhile; keep the breakdown running either way.
                if (!profiler.PrintSlowTicks)
                {
                    // Switched on in the middle of a step, the game's profiler has no root to end the step with (its End()
                    // throws), so a new root is begun here, as the game's own "/debug logticks" does.
                    profiler.PrintSlowTicksThreshold = SilentThreshold;
                    profiler.PrintSlowTicks = true;
                    profiler.Begin(null);

                    // This step and the next, whose breakdown is the partial one begun here, are left out.
                    stepsToSkip = 2;
                }

                ProfileEntryRange latest = profiler.PrevRootEntry;
                if (latest != lastRoot)
                {
                    lastRoot = latest;
                    root = isStep == null || isStep(latest) ? latest : null;
                }
            }

            if (stepsToSkip > 0)
            {
                stepsToSkip--;
                return;
            }

            recorder.Record(intervalMs, root);
        }

        /// <summary>Leaves the next step out, after a pause that is not lag (a paused game, a closed menu).</summary>
        public void SkipNext()
        {
            stepsToSkip = System.Math.Max(stepsToSkip, 1);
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
