using System;
using RealisticRivers.Core;
using Vintagestory.API.Datastructures;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// The game's ocean value at a block, read from a region's ocean map at a position shifted by smooth noise, so
    /// coasts made from it wander in bays and headlands instead of tracing the map's long, smooth outlines (on the mod's
    /// own land, which is nearly level beside the sea, those outlines would otherwise show as long straight shores).
    /// Unshifted, it equals the game's own reading (straight lines between the map's cells). The shift stays within
    /// the region map's padding, so neighbouring regions agree.
    /// </summary>
    public static class OceanWarp
    {
        /// <summary>Largest shift, in blocks; the region ocean map has 5 padding cells (160 blocks) on each side.</summary>
        public const double MaxShift = 96;

        /// <summary>The ocean value (game units) at block x, z, from the ocean map of the region whose corner is at block regionX, regionZ.</summary>
        public static float At(IntDataMap2D map, int regionX, int regionZ, int regionSize, int x, int z, int seed)
        {
            if (map?.Data == null || map.Data.Length == 0)
            {
                return 0;
            }

            double shiftX = Shift(seed + 631, x, z);
            double shiftZ = Shift(seed + 637, x, z);
            double cell = (double)regionSize / map.InnerSize;
            double fx = (x + shiftX - regionX) / cell;
            double fz = (z + shiftZ - regionZ) / cell;
            int pad = map.TopLeftPadding;
            fx = Math.Clamp(fx, -pad, map.InnerSize + map.BottomRightPadding - 1.001);
            fz = Math.Clamp(fz, -pad, map.InnerSize + map.BottomRightPadding - 1.001);
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            double top = map.GetUnpaddedInt(x0, z0) * (1 - tx) + map.GetUnpaddedInt(x0 + 1, z0) * tx;
            double bottom = map.GetUnpaddedInt(x0, z0 + 1) * (1 - tx) + map.GetUnpaddedInt(x0 + 1, z0 + 1) * tx;
            return (float)(top * (1 - tz) + bottom * tz);
        }

        /// <summary>The position block x, z reads the ocean map at, in blocks.</summary>
        public static (double X, double Z) Shifted(double x, double z, int seed)
        {
            return (x + Shift(seed + 631, x, z), z + Shift(seed + 637, x, z));
        }

        private static double Shift(int seed, double x, double z)
        {
            double broad = ValueNoise.Sample(seed, x, z, 420) - 0.5;
            double fine = ValueNoise.Sample(seed + 3, x, z, 110) - 0.5;
            return Math.Clamp((broad * 1.4 + fine * 0.6) * 2 * MaxShift, -MaxShift, MaxShift);
        }
    }
}
