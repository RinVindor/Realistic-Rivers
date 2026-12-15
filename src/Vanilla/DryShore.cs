using System;
using Vintagestory.API.Common;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// Vanilla's soil layer pass (GenBlockLayers, 1.22.7 and 1.23.0-pre4) raises ground that lies below sea level in dry
    /// climates, by up to (0.5 - rainfall) x 40 blocks and never above the sea, which turns shallow coastal water and
    /// small ponds there into land. The planner's ground prediction comes before that pass, so it uses this to tell
    /// water that stays from water that vanilla fills in.
    /// </summary>
    public static class DryShore
    {
        /// <summary>How many blocks vanilla raises ground that GenTerra left at <paramref name="groundY"/>, below sea level.</summary>
        public static int Raise(int groundY, int rain, int seaLevel)
        {
            if (groundY >= seaLevel)
            {
                return 0;
            }

            // Vanilla reads rainfall at the column's rain height, the water surface one block under sea level.
            float rainfall = Climate.GetRainFall(rain, seaLevel - 1) / 255f;
            return (int)Math.Min(Math.Max(0f, (0.5f - rainfall) * 40f), seaLevel - groundY);
        }

        /// <summary>Whether a column keeps open water at sea level after vanilla's soil layer pass.</summary>
        public static bool StaysWet(int groundY, int rain, int seaLevel)
        {
            return groundY + Raise(groundY, rain, seaLevel) < seaLevel - 1;
        }
    }
}
