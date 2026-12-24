using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class MissingColumnsTests
    {
        [Fact]
        public void MissingColumnsCopyTheNearestReadOne()
        {
            var missing = new bool[16];
            missing[5] = missing[6] = missing[7] = true;
            missing[1] = missing[2] = missing[3] = missing[9] = missing[10] = missing[11] = true;
            int[] sources = MissingColumns.Sources(missing, 4);
            Assert.Equal(4, sources[5]);
            Assert.Equal(15, sources[11]);
            Assert.Equal(0, sources[0]);
        }

        [Fact]
        public void NoneIsNamedWhenNoneWasRead()
        {
            Assert.All(MissingColumns.Sources(new[] { true, true, true, true }, 2), source => Assert.Equal(-1, source));
        }
    }
}
