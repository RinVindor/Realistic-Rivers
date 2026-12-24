using System;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class RetriedTests
    {
        private static readonly long Pause = (long)Retried<int>.FirstPause.TotalMilliseconds;

        [Fact]
        public void AOneOffFailureIsNotSeen()
        {
            int builds = 0;
            var value = new Retried<int>(() => ++builds == 1 ? throw new InvalidOperationException("once") : 7);
            Assert.Equal(7, value.Value);
            Assert.Equal(7, value.Value);
            Assert.Equal(2, builds);
            Assert.True(value.IsReady);
            Assert.False(value.HasFailed);
        }

        [Fact]
        public void ALastingFailureIsHandedOnWithoutBuildingAgainUntilThePauseIsOver()
        {
            long now = 0;
            int builds = 0;
            bool broken = true;
            var value = new Retried<int>(() =>
            {
                builds++;
                return broken ? throw new InvalidOperationException("broken") : 7;
            }, () => now);

            Assert.Throws<InvalidOperationException>(() => value.Value);
            Assert.Equal(Retried<int>.AttemptsAtOnce, builds);
            now = Pause - 1;
            Assert.Equal("broken", Assert.Throws<InvalidOperationException>(() => value.Value).GetBaseException().Message);
            Assert.Equal(Retried<int>.AttemptsAtOnce, builds);
            Assert.True(value.HasFailed);

            // One try after the pause, then a pause twice as long.
            now = Pause;
            Assert.Throws<InvalidOperationException>(() => value.Value);
            Assert.Equal(Retried<int>.AttemptsAtOnce + 1, builds);
            broken = false;
            now = 3 * Pause - 1;
            Assert.Throws<InvalidOperationException>(() => value.Value);
            now = 3 * Pause;
            Assert.Equal(7, value.Value);
            Assert.False(value.HasFailed);
        }

        [Fact]
        public void ACancelledBuildIsNeitherRepeatedNorCounted()
        {
            int builds = 0;
            var value = new Retried<int>(() => ++builds == 1 ? throw new OperationCanceledException() : 7);
            Assert.Throws<OperationCanceledException>(() => value.Value);
            Assert.Equal(1, builds);
            Assert.False(value.HasFailed);
            Assert.Equal(7, value.Value);
        }

        [Fact]
        public async Task ThreadsThatNeedItTogetherShareOneBuild()
        {
            int builds = 0;
            using var release = new ManualResetEventSlim();
            var value = new Retried<object>(() =>
            {
                Interlocked.Increment(ref builds);
                release.Wait(TimeSpan.FromSeconds(10));
                return new object();
            });
            var readers = new Task<object>[4];
            for (int i = 0; i < readers.Length; i++)
            {
                readers[i] = Task.Run(() => value.Value);
            }

            release.Set();
            object[] results = await Task.WhenAll(readers);
            Assert.Equal(1, builds);
            Assert.All(results, result => Assert.Same(value.Value, result));
        }
    }
}
