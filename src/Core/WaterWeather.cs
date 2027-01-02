using System;

namespace RealisticRivers.Core
{
    /// <summary>What the weather and the hour do to open water: mist on cool, calm mornings, and whitecaps in a strong wind.</summary>
    public static class WaterWeather
    {
        /// <summary>Time a whitecap lasts, in seconds.</summary>
        public const double CapSeconds = 2.5;

        /// <summary>Share of the places for whitecaps that have one at any moment in the strongest wind.</summary>
        private const double MostCaps = 0.3;

        /// <summary>
        /// How much mist rises from fresh water, 0 to 1. Mornings differ: some have hardly any.
        /// </summary>
        /// <param name="day">The day, as a whole number.</param>
        /// <param name="dayShare">The time of day, from 0 at midnight to 1.</param>
        /// <param name="temperature">Temperature now, in °C.</param>
        /// <param name="windSpeed">Speed of the wind in the game's measure, about 1 in a strong wind.</param>
        /// <param name="rain">Rain falling now, 0 to 1.</param>
        /// <param name="fogDensity">Density of the fog the weather already has; haze begins at about 0.01.</param>
        public static double MorningMist(int day, double dayShare, double temperature, double windSpeed, double rain, double fogDensity)
        {
            double hour = dayShare * 24;
            double morning = Math.Min(Ramp(hour, 3.5, 5.5), 1 - Ramp(hour, 8, 10));
            double cool = Math.Min(Ramp(temperature, -4, 0), 1 - Ramp(temperature, 12, 18));
            double calm = 1 - Ramp(windSpeed, 0.2, 0.5);
            double dry = 1 - Ramp(rain, 0.02, 0.15);
            double clear = 1 - Ramp(fogDensity, 0.006, 0.02);
            double thisMorning = Ramp(ValueNoise.Hash(41, day, 0), 0.15, 0.6);
            return morning * cool * calm * dry * clear * thisMorning;
        }

        /// <summary>
        /// Strength of the whitecap at a place at a moment, 0 where there is none: a crest that breaks and fades again,
        /// in more places the stronger the wind. Below about half a strong wind there are none.
        /// </summary>
        public static double Whitecap(double seconds, int x, int z, double windSpeed)
        {
            double share = MostCaps * Ramp(windSpeed, 0.45, 1);
            if (share <= 0)
            {
                return 0;
            }

            // Places take their turns at different times, so the sea does not flicker in step.
            double turn = (seconds / CapSeconds) + ValueNoise.Hash(42, x, z);
            int number = (int)Math.Floor(turn);
            return ValueNoise.Hash(43 + number, x, z) < share ? Math.Sin(Math.PI * (turn - number)) : 0;
        }

        /// <summary>
        /// Picks one column of each square of the given size, at a different spot in each, to stand for the whole square,
        /// so that wide water needs few blocks that make particles.
        /// </summary>
        public static bool StandsForSquare(int x, int z, int size)
        {
            int squareX = (int)Math.Floor(x / (double)size);
            int squareZ = (int)Math.Floor(z / (double)size);
            int chosen = (int)(ValueNoise.Hash(44, squareX, squareZ) * size * size);
            return x - (squareX * size) == chosen % size && z - (squareZ * size) == chosen / size;
        }

        /// <summary>0 up to one value, 1 from another, and evenly in between.</summary>
        private static double Ramp(double value, double from, double to)
        {
            return Math.Clamp((value - from) / (to - from), 0, 1);
        }
    }
}
