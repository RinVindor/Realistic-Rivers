using System;
using System.Collections.Generic;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Picks a new world's spawn on the mod's own land. The game always puts a new world's spawn at the middle of the
    /// map, at whatever height the land there has, and its climate drops about 1 °C for every 6 blocks above sea level
    /// (<see cref="LapseRate"/>). On the mod's land the middle of the map is as likely to be a coastal range as a plain,
    /// so a spawn meant to be temperate could land 80 to 150 blocks up, 13 to 25 °C colder, in snow. This finds the
    /// nearest low, level, dry ground near the middle whose temperature is closest to what the game meant at sea level
    /// there, so the game's starting climate setting still holds.
    /// </summary>
    public static class SpawnFinder
    {
        /// <summary>Farthest the spawn is moved from the map's middle, in blocks.</summary>
        public const int SearchRadius = 4000;

        /// <summary>Spacing of the points tried, in blocks.</summary>
        public const int Step = 48;

        /// <summary>Lowest ground for a spawn, in blocks above sea level: above the wet shore line.</summary>
        public const int MinHeight = 3;

        /// <summary>Distance, in blocks, at which the ground around a spawn is compared with it for steepness.</summary>
        public const int SlopeReach = 6;

        /// <summary>Most the ground may rise or fall over <see cref="SlopeReach"/> around a spawn, in blocks.</summary>
        public const int MaxRise = 2;

        /// <summary>Least distance, in blocks, from the line of a stream or river valley (it may be carved there).</summary>
        public const double StreamClearance = 24;

        /// <summary>Drainage area, in km², from which a valley's stream counts for <see cref="StreamClearance"/>.</summary>
        public const double StreamAreaKm2 = 0.5;

        /// <summary>
        /// How much a kilometre of distance from the map's middle weighs against a degree of temperature away from the
        /// one meant: nearer spots win among equally warm ones, but a spot a few kilometres off at the right temperature
        /// beats one right at the middle high up in the cold.
        /// </summary>
        public const double DegreesPerKm = 0.75;

        /// <summary>
        /// How much colder the game makes a place per block above sea level, in °C: it takes height / 1.5 off its
        /// unscaled temperature, which is 4.25 units per °C (Vintage Story's Climate.GetScaledAdjustedTemperatureFloat).
        /// </summary>
        public const double LapseRate = 1 / (1.5 * 4.25);

        /// <summary>A spawn spot: its block position (ground height, the top solid block) and how it scored.</summary>
        public readonly struct Spot
        {
            public Spot(int x, int z, int ground, double temperature, double score)
            {
                X = x;
                Z = z;
                Ground = ground;
                Temperature = temperature;
                Score = score;
            }

            public int X { get; }

            public int Z { get; }

            /// <summary>Top solid block; the player stands on the block above.</summary>
            public int Ground { get; }

            /// <summary>Mean temperature there, in °C.</summary>
            public double Temperature { get; }

            /// <summary>Degrees away from the temperature meant, plus <see cref="DegreesPerKm"/> per km from the middle; lower is better.</summary>
            public double Score { get; }
        }

        /// <summary>
        /// The best spawn within <paramref name="radius"/> of a centre, or null where no point there is low dry level
        /// ground. The temperature meant is the centre's at sea level.
        /// </summary>
        /// <param name="ground">The world's ground.</param>
        /// <param name="centreX">The game's spawn x (the map's middle).</param>
        /// <param name="centreZ">The game's spawn z.</param>
        /// <param name="seaLevelTemperature">Mean temperature at sea level at a block position, in °C.</param>
        /// <param name="streams">The nearest stream valley to a position (distance in blocks, drainage in km²), or null.</param>
        /// <param name="threads">Threads that try points side by side.</param>
        /// <param name="climateLift">Blocks of height that do not cool the air at a block position (see <see cref="Landscape.PlainsClimate"/>), or null for none.</param>
        public static Spot? Find(IGround ground, int centreX, int centreZ, Func<double, double, double> seaLevelTemperature, Func<double, double, (double Distance, double AreaKm2)> streams, int threads, int radius = SearchRadius, int step = Step, Func<double, double, double> climateLift = null)
        {
            double meant = seaLevelTemperature(centreX, centreZ);
            int reach = radius / step;
            int side = 2 * reach + 1;
            var candidates = new List<Spot>[side];
            BackgroundWork.For(0, side, threads, CancellationToken.None, row =>
            {
                var found = new List<Spot>();
                int dz = (row - reach) * step;
                for (int column = 0; column < side; column++)
                {
                    int dx = (column - reach) * step;
                    double distance = Math.Sqrt((double)dx * dx + (double)dz * dz);
                    if (distance > radius)
                    {
                        continue;
                    }

                    int x = centreX + dx;
                    int z = centreZ + dz;
                    if (x < 0 || z < 0 || x >= ground.MapSizeX || z >= ground.MapSizeZ)
                    {
                        continue;
                    }

                    GroundColumn here = ground.At(x, z);
                    int height = here.Height - ground.SeaLevel;
                    if (height < MinHeight || here.SaltWater || here.InLake)
                    {
                        continue;
                    }

                    double temperature = seaLevelTemperature(x, z) - (height - (climateLift?.Invoke(x, z) ?? 0)) * LapseRate;
                    found.Add(new Spot(x, z, here.Height, temperature, Math.Abs(temperature - meant) + DegreesPerKm * distance / 1000));
                }

                candidates[row] = found;
            });

            var all = new List<Spot>();
            foreach (List<Spot> row in candidates)
            {
                all.AddRange(row);
            }

            all.Sort((a, b) => a.Score.CompareTo(b.Score));
            foreach (Spot spot in all)
            {
                if (IsLevelAndDry(ground, spot) && !NearStream(streams, spot))
                {
                    return spot;
                }
            }

            return null;
        }

        /// <summary>Whether the ground a little way around a spot stays within <see cref="MaxRise"/> of it and is dry land.</summary>
        private static bool IsLevelAndDry(IGround ground, Spot spot)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    int x = Math.Clamp(spot.X + dx * SlopeReach, 0, ground.MapSizeX - 1);
                    int z = Math.Clamp(spot.Z + dz * SlopeReach, 0, ground.MapSizeZ - 1);
                    GroundColumn near = ground.At(x, z);
                    if (Math.Abs(near.Height - spot.Ground) > MaxRise || near.SaltWater || near.InLake || near.Height - ground.SeaLevel < MinHeight - 1)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool NearStream(Func<double, double, (double Distance, double AreaKm2)> streams, Spot spot)
        {
            if (streams == null)
            {
                return false;
            }

            (double distance, double area) = streams(spot.X, spot.Z);
            return area >= StreamAreaKm2 && distance < StreamClearance;
        }
    }
}
