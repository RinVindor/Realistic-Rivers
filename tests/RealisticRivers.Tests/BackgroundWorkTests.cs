using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The mod's capped, below-normal-priority parallel loops.</summary>
    public class BackgroundWorkTests
    {
        [Fact]
        public void LoopsInsideLoopsVisitEveryIndexOnceAndFinish()
        {
            var counts = new int[64 * 64];
            BackgroundWork.For(0, 64, outer =>
            {
                BackgroundWork.For(0, 64, inner => Interlocked.Increment(ref counts[outer * 64 + inner]));
            });

            Assert.All(counts, count => Assert.Equal(1, count));
        }

        [Fact]
        public void NeverRunsMoreThanTheCapSideBySide()
        {
            int running = 0;
            int most = 0;
            BackgroundWork.For(0, 200, 3, CancellationToken.None, _ =>
            {
                int now = Interlocked.Increment(ref running);
                InterlockedMax(ref most, now);
                Thread.SpinWait(20000);
                Interlocked.Decrement(ref running);
            });

            Assert.InRange(most, 1, 3);
        }

        [Fact]
        public void ForEachVisitsEveryItemAndTheCallerKeepsItsPriority()
        {
            ThreadPriority before = Thread.CurrentThread.Priority;
            var seen = new System.Collections.Concurrent.ConcurrentBag<int>();
            BackgroundWork.ForEach(Enumerable.Range(0, 100), 4, item => seen.Add(item));
            int result = BackgroundWork.Low(() => 7);

            Assert.Equal(Enumerable.Range(0, 100), seen.OrderBy(item => item));
            Assert.Equal(7, result);
            Assert.Equal(before, Thread.CurrentThread.Priority);
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int seen = Volatile.Read(ref target);
            while (value > seen)
            {
                int was = Interlocked.CompareExchange(ref target, value, seen);
                if (was == seen)
                {
                    return;
                }

                seen = was;
            }
        }
    }
}
