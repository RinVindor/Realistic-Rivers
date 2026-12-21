using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Parallel loops for the mod's background work (land builds, river planning, spawn search). Each loop runs on at
    /// most <see cref="Threads"/> threads, and every thread taking part, the caller's included, runs below normal
    /// priority for the loop's length. So a build still uses the computer's free cores, but the game's own threads
    /// (chunk generation, the server's ticks, and the render thread of a client on the same computer) come first
    /// whenever they need a core. The result is the same as the plain loop.
    /// </summary>
    public static class BackgroundWork
    {
        private static int threads = DefaultThreads();

        /// <summary>
        /// Most threads one loop runs on; set from the mod's settings (<c>PlannerThreads</c>, or half the logical
        /// processors). Loops inside loops each have this cap, and their extra threads are below normal priority too.
        /// </summary>
        public static int Threads
        {
            get => Volatile.Read(ref threads);
            set => Volatile.Write(ref threads, Math.Max(1, value));
        }

        /// <summary>Half the logical processors, at least 1.</summary>
        public static int DefaultThreads()
        {
            return Math.Max(1, Environment.ProcessorCount / 2);
        }

        /// <summary>Runs <paramref name="body"/> for every index from <paramref name="fromInclusive"/> up to <paramref name="toExclusive"/>.</summary>
        public static void For(int fromInclusive, int toExclusive, Action<int> body)
        {
            For(fromInclusive, toExclusive, int.MaxValue, CancellationToken.None, body);
        }

        /// <summary>
        /// As the other overload, on at most <paramref name="maxThreads"/> threads (and never more than
        /// <see cref="Threads"/>), stopping with <see cref="OperationCanceledException"/> when <paramref name="cancel"/> is set.
        /// </summary>
        public static void For(int fromInclusive, int toExclusive, int maxThreads, CancellationToken cancel, Action<int> body)
        {
            Parallel.For(fromInclusive, toExclusive, Options(maxThreads, cancel), Lower, (index, _, saved) =>
            {
                body(index);
                return saved;
            }, Restore);
        }

        /// <summary>Runs <paramref name="body"/> for every item, on at most <paramref name="maxThreads"/> threads (and never more than <see cref="Threads"/>).</summary>
        public static void ForEach<T>(IEnumerable<T> items, int maxThreads, Action<T> body)
        {
            Parallel.ForEach(items, Options(maxThreads, CancellationToken.None), Lower, (item, _, saved) =>
            {
                body(item);
                return saved;
            }, Restore);
        }

        /// <summary>Runs <paramref name="work"/> on the calling thread below normal priority, then gives the thread its priority back.</summary>
        public static T Low<T>(Func<T> work)
        {
            ThreadPriority saved = Lower();
            try
            {
                return work();
            }
            finally
            {
                Restore(saved);
            }
        }

        private static ParallelOptions Options(int maxThreads, CancellationToken cancel)
        {
            return new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(maxThreads, Threads)), CancellationToken = cancel };
        }

        private static ThreadPriority Lower()
        {
            Thread thread = Thread.CurrentThread;
            ThreadPriority saved = ThreadPriority.Normal;
            try
            {
                saved = thread.Priority;
                if (saved > ThreadPriority.BelowNormal)
                {
                    thread.Priority = ThreadPriority.BelowNormal;
                }
            }
            catch (Exception e) when (e is ThreadStateException || e is PlatformNotSupportedException || e is UnauthorizedAccessException)
            {
                // Some systems do not let a program change its threads' priority; the work runs as it is.
            }

            return saved;
        }

        private static void Restore(ThreadPriority saved)
        {
            try
            {
                if (Thread.CurrentThread.Priority != saved)
                {
                    Thread.CurrentThread.Priority = saved;
                }
            }
            catch (Exception e) when (e is ThreadStateException || e is PlatformNotSupportedException || e is UnauthorizedAccessException)
            {
                // As above.
            }
        }
    }
}
