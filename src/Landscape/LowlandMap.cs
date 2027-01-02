using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// The height, slope and climate of the land on a coarse grid, for what lies on gentle ground (<see cref="Alluvium"/>,
    /// <see cref="FrozenGround"/>). Each point is worked out once. May be read from any thread.
    /// </summary>
    public sealed class LowlandMap
    {
        /// <summary>Spacing of the points, in blocks.</summary>
        public const int Cell = 64;

        private const int MaxPoints = 400000;

        private readonly Wetlands.IWetlandGround ground;
        private readonly ConcurrentDictionary<long, (float Height, bool Taken)> spots = new ConcurrentDictionary<long, (float Height, bool Taken)>();
        private readonly ConcurrentDictionary<long, Point> points = new ConcurrentDictionary<long, Point>();

        /// <param name="ground">The land.</param>
        public LowlandMap(Wetlands.IWetlandGround ground)
        {
            this.ground = ground ?? throw new ArgumentNullException(nameof(ground));
        }

        /// <summary>The land at a point of the grid.</summary>
        public readonly struct Point
        {
            public Point(float height, float tilt, float rain, float temperature, bool taken)
            {
                Height = height;
                Tilt = tilt;
                Rain = rain;
                Temperature = temperature;
                Taken = taken;
            }

            /// <summary>Height in world blocks above sea level.</summary>
            public float Height { get; }

            /// <summary>Slope across the points around, as rise over run: small on a level floor between even sides.</summary>
            public float Tilt { get; }

            /// <summary>The region's rain, 0 to 255.</summary>
            public float Rain { get; }

            /// <summary>Mean temperature at the ground's own height, in °C.</summary>
            public float Temperature { get; }

            /// <summary>Whether something else holds the ground there (a lake, fjord, closed basin, volcano or scarp).</summary>
            public bool Taken { get; }
        }

        /// <summary>The point of the grid at a cell's corner (block position / <see cref="Cell"/>).</summary>
        public Point PointAt(int cx, int cz)
        {
            long key = CellKey.Of(cx, cz);
            if (points.TryGetValue(key, out Point known))
            {
                return known;
            }

            if (points.Count > MaxPoints)
            {
                points.Clear();
            }

            (float height, bool taken) = SpotAt(cx, cz);
            double tiltX = (SpotAt(cx + 1, cz).Height - SpotAt(cx - 1, cz).Height) / (2.0 * Cell);
            double tiltZ = (SpotAt(cx, cz + 1).Height - SpotAt(cx, cz - 1).Height) / (2.0 * Cell);
            (double rain, double temperature) = ground.Climate((double)cx * Cell, (double)cz * Cell);
            temperature -= (Math.Max(0, height) - ground.ClimateLift((double)cx * Cell, (double)cz * Cell)) * Glaciers.LapseRate;
            return points.GetOrAdd(key, new Point(height, (float)Math.Sqrt(tiltX * tiltX + tiltZ * tiltZ), (float)rain, (float)temperature, taken));
        }

        /// <summary>Mean temperature at sea level at a block position, in °C; does not build the land.</summary>
        public double SeaLevelTemperature(double x, double z)
        {
            return ground.Climate(x, z).Temperature;
        }

        private (float Height, bool Taken) SpotAt(int cx, int cz)
        {
            long key = CellKey.Of(cx, cz);
            if (spots.TryGetValue(key, out (float Height, bool Taken) known))
            {
                return known;
            }

            if (spots.Count > MaxPoints)
            {
                spots.Clear();
            }

            (double height, bool taken) = ground.Look((double)cx * Cell, (double)cz * Cell);
            return spots.GetOrAdd(key, ((float)height, taken));
        }
    }
}
