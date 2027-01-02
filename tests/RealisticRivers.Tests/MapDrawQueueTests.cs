using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class MapDrawQueueTests
    {
        [Fact]
        public void ColumnIsDrawnOnceHoweverManyOfItsChunksArrive()
        {
            MapDrawQueue queue = new MapDrawQueue();
            for (int i = 0; i < 12; i++)
            {
                queue.Arrived(5, 6, 100);
            }

            Assert.Equal(new[] { (5, 6) }, Take(queue, 100));
            Assert.Empty(Take(queue, 1000));
        }

        [Fact]
        public void NeighbourDrawnWithoutThisColumnIsDrawnAgain()
        {
            MapDrawQueue queue = new MapDrawQueue();
            queue.Finished(6, 6, false);
            queue.Finished(5, 7, true);
            queue.Arrived(5, 6, 0);
            Assert.Equal(new[] { (5, 6), (6, 6) }, Take(queue, 0).Order());
        }

        [Fact]
        public void ChangesWaitAndSpreadToTheColumnsThatShowThem()
        {
            MapDrawQueue queue = new MapDrawQueue();
            queue.Changed(5, 6, 300);
            Assert.Empty(Take(queue, 299));
            Assert.True(queue.TryTake(300, out _, out _, out bool changed));
            Assert.True(changed);

            queue.Spread(5, 6, 300);
            Assert.Equal(new[] { (4, 6), (5, 5), (5, 7), (6, 6), (6, 7) }, Take(queue, 300).Order());
        }

        [Fact]
        public void EarlierTimeWinsAndTheChangeIsRemembered()
        {
            MapDrawQueue queue = new MapDrawQueue();
            queue.Changed(1, 1, 500);
            queue.Arrived(1, 1, 10);
            Assert.True(queue.TryTake(10, out _, out _, out bool changed));
            Assert.True(changed);
            Assert.Empty(Take(queue, 1000));
            Assert.Equal(0, queue.Count);
        }

        private static List<(int X, int Z)> Take(MapDrawQueue queue, long now)
        {
            List<(int X, int Z)> taken = new List<(int X, int Z)>();
            while (queue.TryTake(now, out int x, out int z, out _))
            {
                taken.Add((x, z));
            }

            return taken;
        }
    }
}
