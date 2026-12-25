using System;
using System.Linq;
using System.Threading.Tasks;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The slope that decides where the land carries its block-scale ridges.</summary>
    public class GroundSlopeTests
    {
        [Fact]
        public void APlaneHasItsSlopeEverywhere()
        {
            using var slope = new GroundSlope((x, z) => 0.03 * x + 0.04 * z);
            Assert.All(new[] { (0, 0), (7, 3), (-5, -21), (512003, 511999), (-16, 32) }, p => Assert.Equal(0.05, slope.At(p.Item1, p.Item2), 9));
        }

        [Fact]
        public void FlatGroundHasNone()
        {
            using var slope = new GroundSlope((_, _) => 43);
            Assert.Equal(0, slope.At(12, 99));
        }

        [Fact]
        public void TheOrderAndThreadItIsReadOnDoNotMatter()
        {
            static double Hills(double x, double z) => 40 * ValueNoise.Sample(5, x, z, 300);
            var points = Enumerable.Range(0, 5000).Select(i => (X: 512000 + i * 397 % 9000, Z: i * 613 % 9000 - 4500)).ToArray();
            using var inOrder = new GroundSlope(Hills);
            double[] expected = points.Select(p => inOrder.At(p.X, p.Z)).ToArray();
            using var shared = new GroundSlope(Hills);
            var actual = new double[points.Length];
            Parallel.For(0, points.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            {
                int i = points.Length - 1 - k;
                actual[i] = shared.At(points[i].X, points[i].Z);
            });

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ItChangesGraduallyBetweenItsPoints()
        {
            using var slope = new GroundSlope((x, z) => 40 * ValueNoise.Sample(5, x, z, 300));
            for (int x = -100; x < 400; x++)
            {
                Assert.True(Math.Abs(slope.At(x + 1, 77) - slope.At(x, 77)) < 0.05, $"a jump at {x}");
            }
        }
    }
}
