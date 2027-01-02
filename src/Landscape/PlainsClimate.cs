using System;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// The climate the world's settings ask for, on the plains people live on. The game cools the air and adds rain with
    /// every block above the sea, as if plains stood at sea level, but the mod's inland plains stand some 50 to 80 blocks
    /// above it: they came out about 10 °C colder and a good deal wetter than the climate map says, so a hot dry world grew
    /// maples, on dunes. Here the height of ordinary plains is taken back out of the climate map (the lift), so their ground
    /// has the map's own climate. Ranges get none: on the way up to them the lift fades out, so foothills cool quickly and
    /// high mountains are as cold as before.
    /// </summary>
    /// <remarks>
    /// In life a plain 300 m up is only 2 °C cooler than the coast (6.5 °C per 1000 m, the ICAO standard atmosphere); the
    /// game cools that much in 13 blocks. The heights below are chosen for the mod's land, not taken from a source.
    /// The climate map holds no more than 40 °C at sea level, so 30 °C can be made up for over 64 blocks and no higher.
    /// </remarks>
    public static class PlainsClimate
    {
        /// <summary>Height above the sea, in blocks of a world 384 high or more, up to which land counts as plains and its whole height is lifted.</summary>
        public const double PlainsTop = 90;

        /// <summary>Height above the sea, in the same blocks, from which land counts as mountains and gets no lift.</summary>
        public const double MountainFoot = 190;

        /// <summary>Units of the game's climate map's temperature (4.25 to a °C) the air cools per block.</summary>
        public const double WarmthPerBlock = 1 / 1.5;

        /// <summary>Units of the climate map's rain (0 to 255) the game adds per block above the sea.</summary>
        public const double RainPerBlock = 0.5;

        /// <summary>Blocks of height the climate map makes up for over broad land of a height.</summary>
        /// <param name="height">Height of the broad land in blocks above the sea.</param>
        /// <param name="scale">How tall plains are against those of a world 384 high (1 there).</param>
        public static double Lift(double height, double scale)
        {
            double h = height / scale;
            if (h <= 0 || h >= MountainFoot)
            {
                return 0;
            }

            return height * (1 - Smooth((h - PlainsTop) / (MountainFoot - PlainsTop)));
        }

        /// <summary>A value of the climate map (temperature in bits 16 to 23, rain in 8 to 15) with a lift put in.</summary>
        public static int Lifted(int climate, double lift)
        {
            int warmth = Math.Clamp((int)Math.Round(((climate >> 16) & 0xFF) + lift * WarmthPerBlock), 0, 255);
            int rain = Math.Clamp((int)Math.Round(((climate >> 8) & 0xFF) - lift * RainPerBlock), 0, 255);
            return (climate & ~0xFFFF00) | (warmth << 16) | (rain << 8);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
