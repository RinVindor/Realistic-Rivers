using System;

namespace RealisticRivers.Core
{
    /// <summary>River size from drainage area, 1 block = 1 metre.</summary>
    public static class RiverHydraulics
    {
        /// <summary>
        /// Mean discharge in m³/s from drainage area in km².
        /// Source: Génevaux, Galin, Guérin, Peytavie and Beneš (2013), "Terrain Generation Using Procedural Models
        /// Based on Hydrology", ACM Transactions on Graphics 32(4): Q = 0.42 A^0.69.
        /// </summary>
        public static double Discharge(double drainageAreaKm2)
        {
            return drainageAreaKm2 <= 0 ? 0 : 0.42 * Math.Pow(drainageAreaKm2, 0.69);
        }

        /// <summary>
        /// Bankfull width in metres from discharge.
        /// Source: exponent 0.5 from Leopold and Maddock (1953), USGS Professional Paper 252. The coefficient 7 is not
        /// in the source; it was fitted so a Thames-sized basin gives about 55 m and a Rhine-sized basin about 300 m.
        /// </summary>
        public static double Width(double discharge)
        {
            return 7.0 * Math.Sqrt(Math.Max(0, discharge));
        }

        /// <summary>
        /// Mean depth in metres from discharge.
        /// Source: exponent 0.4 from Leopold and Maddock (1953), USGS Professional Paper 252. The coefficient 0.27 is
        /// not in the source; it was fitted to the lower Rhine (about 6 m deep at about 2,300 m³/s).
        /// </summary>
        public static double Depth(double discharge)
        {
            return 0.27 * Math.Pow(Math.Max(0, discharge), 0.4);
        }
    }
}
