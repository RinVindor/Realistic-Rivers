using System;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Smooth deterministic 2D noise from integer lattice hashes. The same seed and position always give the same
    /// value on every machine and thread, so neighbouring tiles planned at different times agree.
    /// </summary>
    public static class ValueNoise
    {
        /// <summary>Two octaves of value noise at the given wavelength; result 0 to 1.</summary>
        public static float Sample(int seed, double x, double z, double wavelength)
        {
            double first = Octave(seed, x / wavelength, z / wavelength);
            double second = Octave(seed + 7919, x * 2 / wavelength, z * 2 / wavelength);
            return (float)((first * 2 + second) / 3);
        }

        /// <summary>A hash of three integers, 0 to 1.</summary>
        public static double Hash(int seed, int x, int z)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u;
                h ^= (uint)x * 0x85EBCA77u;
                h = (h << 13) | (h >> 19);
                h ^= (uint)z * 0xC2B2AE3Du;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h / 4294967296.0;
            }
        }

        private static double Octave(int seed, double x, double z)
        {
            int x0 = (int)Math.Floor(x);
            int z0 = (int)Math.Floor(z);
            double fx = Fade(x - x0);
            double fz = Fade(z - z0);
            double top = Lerp(Hash(seed, x0, z0), Hash(seed, x0 + 1, z0), fx);
            double bottom = Lerp(Hash(seed, x0, z0 + 1), Hash(seed, x0 + 1, z0 + 1), fx);
            return Lerp(top, bottom, fz);
        }

        private static double Fade(double t)
        {
            return t * t * (3 - 2 * t);
        }

        private static double Lerp(double a, double b, double t)
        {
            return a + (b - a) * t;
        }
    }
}
