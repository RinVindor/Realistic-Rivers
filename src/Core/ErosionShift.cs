using System;

namespace RealisticRivers.Core
{
    /// <summary>How the planned erosion cut changes one column's ground height.</summary>
    public static class ErosionShift
    {
        /// <summary>
        /// New top solid block of a column after erosion: lowered by the cut, rounded to whole blocks, but never below
        /// sea level, and ground already below sea level is left alone.
        /// </summary>
        public static int NewSurface(int surfaceY, double cut, int seaLevel)
        {
            if (surfaceY < seaLevel || cut <= 0)
            {
                return surfaceY;
            }

            int lower = (int)Math.Round(cut);
            return Math.Max(surfaceY - lower, seaLevel);
        }
    }
}
