using System;

namespace RealisticRivers.Core
{
    /// <summary>
    /// A value built once, by the first thread that needs it, while others that need it wait. Unlike the runtime's
    /// <see cref="Lazy{T}"/>, a build that fails is not remembered for good: it is tried again at once, up to
    /// <see cref="AttemptsAtOnce"/> times, and if it still fails, once more each time it is needed after a pause that
    /// doubles from <see cref="FirstPause"/>. Between those tries an error naming the last one is thrown straight away, so a
    /// build that cannot succeed does not hold up everything that asks for it.
    /// </summary>
    public sealed class Retried<T>
    {
        /// <summary>Tries before the first failure is handed on: enough for a passing fault, few enough not to stall on a lasting one.</summary>
        public const int AttemptsAtOnce = 3;

        /// <summary>How long after failing the next try may start; doubles with every further failure.</summary>
        public static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(30);

        /// <summary>Most times the pause doubles, which keeps it at or below 16 minutes.</summary>
        private const int MostDoublings = 5;

        private readonly object building = new object();
        private readonly Func<long> clock;
        private Func<T> build;
        private T value;
        private volatile bool ready;
        private volatile Exception failure;
        private int failedRounds;
        private long nextTry;

        /// <param name="build">Makes the value. It must not need the value itself.</param>
        /// <param name="clock">Milliseconds that only go up; the system's own unless a test gives one.</param>
        public Retried(Func<T> build, Func<long> clock = null)
        {
            this.build = build;
            this.clock = clock ?? (() => Environment.TickCount64);
        }

        /// <summary>When this was first asked for, in the system's running milliseconds, so a cache can let go of its oldest entries.</summary>
        public long Since { get; } = Environment.TickCount64;

        /// <summary>Whether the value has been built.</summary>
        public bool IsReady => ready;

        /// <summary>Whether the last try failed (and none has succeeded since).</summary>
        public bool HasFailed => failure != null;

        /// <summary>The value, built first if needed. Throws what the build threw when it keeps failing.</summary>
        public T Value
        {
            get
            {
                if (ready)
                {
                    return value;
                }

                lock (building)
                {
                    return ready ? value : Build();
                }
            }
        }

        private T Build()
        {
            if (failure != null && clock() < nextTry)
            {
                // A new exception each time: throwing the same one again would add to its stack trace on every call, and a
                // chunk column asks for the same land over a thousand times.
                throw new InvalidOperationException("Building this failed a moment ago and is not tried again yet: " + failure.Message, failure);
            }

            int attempts = failure == null ? AttemptsAtOnce : 1;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    value = build();
                    ready = true;
                    failure = null;
                    build = null;
                    return value;
                }
                catch (Exception e) when (!IsCancelled(e))
                {
                    // A cancelled build (the server is stopping) is not a fault, so it is neither counted nor repeated.
                    if (attempt < attempts)
                    {
                        continue;
                    }

                    failure = e;
                    nextTry = clock() + ((long)FirstPause.TotalMilliseconds << Math.Min(failedRounds, MostDoublings));
                    failedRounds++;
                    throw;
                }
            }
        }

        private static bool IsCancelled(Exception e)
        {
            return e is OperationCanceledException || (e is AggregateException several && several.GetBaseException() is OperationCanceledException);
        }
    }
}
