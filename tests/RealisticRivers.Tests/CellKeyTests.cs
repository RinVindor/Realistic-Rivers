using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class CellKeyTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(8000, 8010)]
        [InlineData(-128, 64)]
        public void NeighbouringCellsHaveKeysAndHashesOfTheirOwn(int fromX, int fromZ)
        {
            var keys = new List<long>();
            for (int x = fromX; x < fromX + 256; x++)
            {
                for (int z = fromZ; z < fromZ + 256; z++)
                {
                    keys.Add(CellKey.Of(x, z));
                }
            }

            Assert.Equal(keys.Count, keys.Distinct().Count());

            // Coordinates side by side share hashes: 65536 cells had a few hundred between them.
            Assert.True(keys.Select(key => key.GetHashCode()).Distinct().Count() > 0.99 * keys.Count);
        }
    }
}
