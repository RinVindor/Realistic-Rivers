using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Permafrost: ground on cold lowlands that stays frozen all year, under a layer that thaws in summer.
    /// <list type="bullet">
    /// <item>Frozen soil below the thawed layer, in patches where the mean temperature is just below freezing and
    /// everywhere where it is far below, with lenses of ice in it.</item>
    /// <item>Patterned ground on the surface: polygons 15 to 30 blocks across. Where it is moist their borders are muddy
    /// troughs over wedges of ice, where it is drier they are lines of stones the frost pushed out, and inside them lie
    /// bare round boils of frozen mud.</item>
    /// <item>Pingos: round hills pushed up by a core of ice, some with a hollow top where the core has begun to melt.</item>
    /// </list>
    /// A pure function of position and seed.
    /// </summary>
    /// <remarks>
    /// Discontinuous permafrost from a mean air temperature of about -1 °C and continuous from about -6 to -8 °C, the
    /// thaw layer, ice-wedge polygons of 15 to 40 m, and pingos 3 to 70 m high and 30 to 1000 m across: French (2018),
    /// "The Periglacial Environment", 4th ed., ch. 5 to 8. Sorted nets of stones and frost boils: Washburn (1980),
    /// "Geocryology", ch. 5. Depths, spacings and shares are tuned for the game, not taken from the sources.
    /// </remarks>
    public sealed class FrozenGround
    {
        /// <summary>Mean temperature at the ground, in °C, below which frozen ground lies in patches.</summary>
        public const double PatchyBelow = -1;

        /// <summary>Mean temperature at the ground, in °C, below which the ground is frozen everywhere.</summary>
        public const double WholeBelow = -7;

        /// <summary>Slope, as rise over run, up to which the ground is as frozen as its climate allows, and from which it is not taken as lowland.</summary>
        public const double GentleSlope = 0.07;

        /// <summary>Slope from which ground is too steep for permafrost to show.</summary>
        public const double SteepSlope = 0.14;

        /// <summary>Share from which a column is frozen.</summary>
        public const double Edge = 0.35;

        /// <summary>Spacing of the middles of the polygons, in blocks.</summary>
        public const int PolygonSpacing = 21;

        /// <summary>Rain (0 to 255) from which polygons have muddy troughs over ice; drier ones have borders of stones.</summary>
        public const double MoistRain = 95;

        /// <summary>Pingos are placed one or none in each square of this side, in blocks.</summary>
        public const int PingoSpacing = 900;

        /// <summary>Share of those squares that hold a pingo, where the ground suits one.</summary>
        public const double PingoShare = 0.6;

        /// <summary>Warmest mean temperature at the ground, in °C, a pingo stands at.</summary>
        public const double PingoTemperature = -3;

        /// <summary>Warmest mean temperature at sea level, in °C, of country with pingos: they belong to cold lowlands, not to cold heights.</summary>
        public const double PingoCountry = 0;

        /// <summary>Smallest radius of a pingo, in blocks.</summary>
        public const double SmallestPingo = 22;

        /// <summary>Largest radius of a pingo, in blocks.</summary>
        public const double LargestPingo = 52;

        /// <summary>Farthest to the side a column is read, in blocks.</summary>
        private const double Beside = 30;

        private const int MaxPoints = 400000;

        private readonly int seed;
        private readonly double scale;
        private readonly LowlandMap map;
        private readonly Func<double, double, (double Distance, double AreaKm2)> stream;
        private readonly ConcurrentDictionary<long, Pingo> pingos = new ConcurrentDictionary<long, Pingo>();

        /// <param name="seed">World seed.</param>
        /// <param name="verticalScale">World height / 256.</param>
        /// <param name="map">The land's height, slope and climate.</param>
        /// <param name="stream">Distance to the nearest stream in blocks and its basin in km² (0 where none is near).</param>
        public FrozenGround(int seed, double verticalScale, LowlandMap map, Func<double, double, (double Distance, double AreaKm2)> stream)
        {
            this.seed = seed;
            scale = verticalScale <= 0 ? 1 : verticalScale;
            this.map = map ?? throw new ArgumentNullException(nameof(map));
            this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
        }

        /// <summary>What the frost made of a column's surface.</summary>
        public enum Surface : byte
        {
            /// <summary>The land's own.</summary>
            Plain,

            /// <summary>Muddy trough over a wedge of ice.</summary>
            Trough,

            /// <summary>Stones pushed to a polygon's border.</summary>
            Stones,

            /// <summary>Bare frozen mud.</summary>
            Boil,
        }

        /// <summary>The frozen ground at a block column.</summary>
        public struct Column
        {
            /// <summary>Blocks of frozen ground (0 where the ground is not frozen).</summary>
            public int Frozen;

            /// <summary>Blocks over it that thaw in summer.</summary>
            public int Thaw;

            /// <summary>Blocks of ice in the frozen ground.</summary>
            public int Ice;

            /// <summary>Blocks of frozen soil over that ice.</summary>
            public int OverIce;

            public Surface Surface;

            /// <summary>Whether the column is part of a pingo.</summary>
            public bool Pingo;
        }

        /// <summary>A hill with a core of ice.</summary>
        public sealed class Pingo
        {
            public double X { get; init; }

            public double Z { get; init; }

            public double Radius { get; init; }

            public double Height { get; init; }

            /// <summary>Whether its top has sunk in.</summary>
            public bool Sunken { get; init; }
        }

        /// <summary>Whether any frozen ground may lie within a square of blocks: a quick look before every column is read.</summary>
        public bool MayTouch(int minX, int minZ, int size)
        {
            for (int cz = Floor(minZ - Beside, LowlandMap.Cell); cz <= Floor(minZ + size + Beside, LowlandMap.Cell) + 1; cz++)
            {
                for (int cx = Floor(minX - Beside, LowlandMap.Cell); cx <= Floor(minX + size + Beside, LowlandMap.Cell) + 1; cx++)
                {
                    if (Suits(map.PointAt(cx, cz)) > 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The frozen ground at a block column, if any.</summary>
        public Column At(int x, int z)
        {
            // Read a little to the side, by noise, so no edge follows the grid's lines.
            double besideX = x + 2 * Beside * (ValueNoise.Sample(seed + 2215, x, z, 50) - 0.5);
            double besideZ = z + 2 * Beside * (ValueNoise.Sample(seed + 2216, x, z, 50) - 0.5);
            int x0 = Floor(besideX, LowlandMap.Cell);
            int z0 = Floor(besideZ, LowlandMap.Cell);
            double tx = besideX / LowlandMap.Cell - x0;
            double tz = besideZ / LowlandMap.Cell - z0;
            LowlandMap.Point a = map.PointAt(x0, z0);
            LowlandMap.Point b = map.PointAt(x0 + 1, z0);
            LowlandMap.Point c = map.PointAt(x0, z0 + 1);
            LowlandMap.Point d = map.PointAt(x0 + 1, z0 + 1);
            double Between(double va, double vb, double vc, double vd)
            {
                return (va * (1 - tx) + vb * tx) * (1 - tz) + (vc * (1 - tx) + vd * tx) * tz;
            }

            double suits = Between(Suits(a), Suits(b), Suits(c), Suits(d));
            if (suits <= 0)
            {
                return default;
            }

            // Just below freezing it lies in patches of a few hundred blocks, which grow together as it gets colder.
            double patch = 0.8 * ValueNoise.Sample(seed + 2201, x, z, 340) + 0.2 * ValueNoise.Sample(seed + 2202, x, z, 40);
            double share = Smooth((suits - 1 + 1.05 * patch) / 0.3);
            (double raise, double hill) = PingoAt(x, z);
            bool pingo = raise > 0.5;
            if (share <= Edge && !pingo)
            {
                return default;
            }

            double cold = Smooth((PatchyBelow - Between(a.Temperature, b.Temperature, c.Temperature, d.Temperature)) / 9);
            double depth = ValueNoise.Sample(seed + 2203, x, z, 50);
            var column = new Column
            {
                Thaw = cold > 0.75 ? 1 : cold > 0.3 || depth > 0.55 ? 2 : 3,
                Frozen = 2 + (int)Math.Round(Math.Min(1, 1.5 * share) * (1 + 5 * cold + 2 * depth)),
                Pingo = pingo,
            };
            if (pingo)
            {
                // Soil and frozen soil over the ice, which reaches down to the level of the land around.
                column.Thaw = 1;
                column.Frozen = 4 + (int)Math.Round(raise);
                column.OverIce = 2;
                column.Ice = hill < 0.75 ? (int)Math.Round(raise) : 0;
                return column;
            }

            if (ValueNoise.Sample(seed + 2205, x, z, 9) > 0.62)
            {
                // A lens of ice.
                column.OverIce = 1 + (int)(2 * depth);
                column.Ice = 1;
            }

            double level = Between(a.Tilt, b.Tilt, c.Tilt, d.Tilt);

            // In stretches of a few hundred blocks, on ground that is nearly level.
            double stretch = 0.85 * ValueNoise.Sample(seed + 2207, x, z, 330) + 0.15 * ValueNoise.Sample(seed + 2208, x, z, 30);
            if (cold < 0.12 || stretch + 0.15 * (cold - 0.5) - 0.3 * Smooth((level / GentleSlope - 0.4) / 0.4) < 0.5)
            {
                return column;
            }

            (double border, double middle, double roll) = PolygonAt(x, z);
            bool moist = Between(a.Rain, b.Rain, c.Rain, d.Rain) + 30 * (ValueNoise.Sample(seed + 2209, x, z, 500) - 0.5) > MoistRain;
            if (border < (moist ? 0.95 : 0.75))
            {
                column.Surface = moist ? Surface.Trough : Surface.Stones;
                column.OverIce = 0;
                column.Ice = moist ? 3 + (int)(2 * depth) : 0;
                column.Frozen = Math.Max(column.Frozen, column.Ice + 1);
            }
            else if (roll < 0.45 && middle < 1.6 + 4 * roll)
            {
                column.Surface = Surface.Boil;
            }

            return column;
        }

        /// <summary>
        /// The pingo at a column: how much it raises the ground, in world blocks, and how far from its middle the column
        /// lies, 0 to 1 at its foot (1 where there is none).
        /// </summary>
        public (double Raise, double Away) PingoAt(double x, double z)
        {
            int cellX = Floor(x, PingoSpacing);
            int cellZ = Floor(z, PingoSpacing);

            // Kept inside its square, so no neighbouring square needs a look.
            Pingo pingo = PingoIn(cellX, cellZ);
            if (pingo == null)
            {
                return (0, 1);
            }

            double dx = x - pingo.X;
            double dz = z - pingo.Z;
            double distance = Math.Sqrt(dx * dx + dz * dz);
            if (distance > pingo.Radius * 1.2)
            {
                return (0, 1);
            }

            double away = distance / pingo.Radius * (1 + 0.3 * (ValueNoise.Sample(seed + 2211, x, z, 30) - 0.5));
            if (away >= 1)
            {
                return (0, 1);
            }

            double dome = 1 - away * away;
            double raise = pingo.Height * Math.Pow(dome, 1.3);
            if (pingo.Sunken && away < 0.4)
            {
                double inward = 1 - away / 0.4;
                raise -= 0.45 * pingo.Height * inward * inward * (3 - 2 * inward);
            }

            return (raise, away);
        }

        /// <summary>The pingo in a square of <see cref="PingoSpacing"/>, or null.</summary>
        public Pingo PingoIn(int cellX, int cellZ)
        {
            long key = CellKey.Of(cellX, cellZ);
            if (pingos.TryGetValue(key, out Pingo known))
            {
                return known;
            }

            if (pingos.Count > MaxPoints)
            {
                pingos.Clear();
            }

            return pingos.GetOrAdd(key, Place(cellX, cellZ));
        }

        /// <summary>The nearest pingo to a block position within a distance, or null. Builds the land it looks at.</summary>
        public Pingo NearestPingo(double x, double z, double within)
        {
            int reach = (int)Math.Ceiling(within / PingoSpacing);
            Pingo best = null;
            double nearest = within;
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    Pingo pingo = PingoIn(Floor(x, PingoSpacing) + dx, Floor(z, PingoSpacing) + dz);
                    double distance = pingo == null ? double.MaxValue : Math.Sqrt((pingo.X - x) * (pingo.X - x) + (pingo.Z - z) * (pingo.Z - z));
                    if (distance < nearest)
                    {
                        (best, nearest) = (pingo, distance);
                    }
                }
            }

            return best;
        }

        private Pingo Place(int cellX, int cellZ)
        {
            if (ValueNoise.Hash(seed + 2221, cellX, cellZ) >= PingoShare)
            {
                return null;
            }

            double x = (cellX + 0.15 + 0.7 * ValueNoise.Hash(seed + 2222, cellX, cellZ)) * PingoSpacing;
            double z = (cellZ + 0.15 + 0.7 * ValueNoise.Hash(seed + 2223, cellX, cellZ)) * PingoSpacing;
            if (map.SeaLevelTemperature(x, z) > PingoCountry)
            {
                return null;
            }

            double size = ValueNoise.Hash(seed + 2224, cellX, cellZ);
            double radius = SmallestPingo + (LargestPingo - SmallestPingo) * size * size;
            int cx = Floor(x + LowlandMap.Cell / 2.0, LowlandMap.Cell);
            int cz = Floor(z + LowlandMap.Cell / 2.0, LowlandMap.Cell);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    LowlandMap.Point point = map.PointAt(cx + dx, cz + dz);
                    if (point.Taken || point.Height < 2 || point.Tilt > 0.045 || point.Temperature > PingoTemperature)
                    {
                        return null;
                    }
                }
            }

            // Not on a stream or its floor, which the hill would dam.
            (double distance, double area) = stream(x, z);
            if (area > 0 && distance < 1.3 * radius + 20 + 6 * Math.Sqrt(area))
            {
                return null;
            }

            return new Pingo
            {
                X = x,
                Z = z,
                Radius = radius,
                Height = scale * radius * (0.17 + 0.09 * ValueNoise.Hash(seed + 2225, cellX, cellZ)),
                Sunken = ValueNoise.Hash(seed + 2226, cellX, cellZ) < 0.35,
            };
        }

        /// <summary>Distance, in blocks, to the nearest border between polygons and to the polygon's middle, and a number of its own.</summary>
        private (double Border, double Middle, double Roll) PolygonAt(int x, int z)
        {
            double px = x + 5 * (ValueNoise.Sample(seed + 2231, x, z, 13) - 0.5);
            double pz = z + 5 * (ValueNoise.Sample(seed + 2232, x, z, 13) - 0.5);
            int cellX = Floor(px, PolygonSpacing);
            int cellZ = Floor(pz, PolygonSpacing);
            (double X, double Z) Middle(int cx, int cz)
            {
                return ((cx + 0.15 + 0.7 * ValueNoise.Hash(seed + 2233, cx, cz)) * PolygonSpacing, (cz + 0.15 + 0.7 * ValueNoise.Hash(seed + 2234, cx, cz)) * PolygonSpacing);
            }

            double nearest = double.MaxValue;
            (int X, int Z) own = default;
            for (int dz = -2; dz <= 2; dz++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    (double mx, double mz) = Middle(cellX + dx, cellZ + dz);
                    double distance = (mx - px) * (mx - px) + (mz - pz) * (mz - pz);
                    if (distance < nearest)
                    {
                        nearest = distance;
                        own = (cellX + dx, cellZ + dz);
                    }
                }
            }

            (double ownX, double ownZ) = Middle(own.X, own.Z);
            double border = double.MaxValue;
            for (int dz = -2; dz <= 2; dz++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    // The line halfway between two middles.
                    (double mx, double mz) = Middle(own.X + dx, own.Z + dz);
                    double length = Math.Sqrt((mx - ownX) * (mx - ownX) + (mz - ownZ) * (mz - ownZ));
                    double beyond = ((mx + ownX) / 2 - px) * (mx - ownX) + ((mz + ownZ) / 2 - pz) * (mz - ownZ);
                    border = Math.Min(border, beyond / length);
                }
            }

            return (border, Math.Sqrt(nearest), ValueNoise.Hash(seed + 2235, own.X, own.Z));
        }

        /// <summary>How well a point suits frozen ground, 0 to 1: its climate, on gentle ground nothing else holds.</summary>
        private static double Suits(LowlandMap.Point point)
        {
            if (point.Taken || point.Height < 0.5 || point.Temperature >= PatchyBelow)
            {
                return 0;
            }

            double cold = 0.25 + 0.75 * Math.Clamp((PatchyBelow - point.Temperature) / (PatchyBelow - WholeBelow), 0, 1);
            return 1.3 * cold * (1 - Smooth((point.Tilt - GentleSlope) / (SteepSlope - GentleSlope)));
        }

        private static int Floor(double value, int cell)
        {
            return (int)Math.Floor(value / cell);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
