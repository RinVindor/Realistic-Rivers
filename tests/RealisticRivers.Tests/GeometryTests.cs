using System;
using System.Collections.Generic;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Noise and centre-line geometry that tiles planned at different times must agree on.</summary>
    public class GeometryTests
    {
        [Fact]
        public void NoiseIsRepeatableAndInRange()
        {
            for (int i = 0; i < 2000; i++)
            {
                double x = i * 37.3 - 20000;
                double z = i * -11.7 + 5000;
                float value = ValueNoise.Sample(42, x, z, 300);
                Assert.InRange(value, 0f, 1f);
                Assert.Equal(value, ValueNoise.Sample(42, x, z, 300));
            }

            Assert.NotEqual(ValueNoise.Sample(1, 100, 100, 300), ValueNoise.Sample(2, 100, 100, 300));
        }

        [Fact]
        public void NoiseIsSmooth()
        {
            const double wavelength = 300;
            for (int i = 0; i < 500; i++)
            {
                double x = i * 13.1;
                double z = i * 7.9;
                float here = ValueNoise.Sample(7, x, z, wavelength);
                float next = ValueNoise.Sample(7, x + 1, z, wavelength);
                Assert.True(Math.Abs(here - next) < 0.02, $"noise jumps at ({x}, {z})");
            }
        }

        [Fact]
        public void CircumradiusOfPointsOnACircle()
        {
            const double radius = 50;
            var a = new PathPoint(radius, 0, 0);
            var b = new PathPoint(0, radius, 0);
            var c = new PathPoint(-radius, 0, 0);
            Assert.Equal(radius, Polyline.Circumradius(a, b, c), 6);
            Assert.True(double.IsPositiveInfinity(Polyline.Circumradius(a, new PathPoint(0, 0, 0), c)));
        }

        [Fact]
        public void ResampleKeepsEndsAndSpacing()
        {
            var line = new List<PathPoint> { new PathPoint(0, 0, 1), new PathPoint(100, 0, 2), new PathPoint(100, 55, 3) };
            List<PathPoint> points = Polyline.Resample(line, 10);
            Assert.Equal(0, points[0].X);
            Assert.Equal(100, points[^1].X);
            Assert.Equal(55, points[^1].Z);
            for (int i = 1; i < points.Count - 1; i++)
            {
                double step = Math.Sqrt(Math.Pow(points[i].X - points[i - 1].X, 2) + Math.Pow(points[i].Z - points[i - 1].Z, 2));
                Assert.True(step <= 10 + 1e-9, $"gap of {step} at {i}");
            }
        }

        [Fact]
        public void DistanceToSegmentClampsToTheEnds()
        {
            Assert.Equal(5, Polyline.DistanceToSegment(0, 0, 10, 0, 5, 5, out double t), 9);
            Assert.Equal(0.5, t, 9);
            Assert.Equal(5, Polyline.DistanceToSegment(0, 0, 10, 0, 15, 0, out t), 9);
            Assert.Equal(1, t, 9);
        }
    }
}
