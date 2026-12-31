using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Where the land was under ice in the last ice age, for the land simulation: the height of the glaciers'
    /// equilibrium line (the snow line, above which more snow falls each year than melts) at each place, from the
    /// game's climate at sea level made colder by the ice age. Above that line snow builds up into glaciers, which flow
    /// down the valleys and melt away below it. Where a cold coast has high mountains the glaciers reach the sea and
    /// carve their valleys below sea level, and the sea floods them as fjords once the ice is gone (see
    /// <see cref="LandscapeSimulation.IceLine"/>).
    /// </summary>
    /// <remarks>
    /// Fjords are left by ice-age glaciers, not today's: Norway, British Columbia, southern Chile and Fiordland lie in
    /// mild climates today, but in the last glacial maximum their snow line came down to about sea level along the coast
    /// (e.g. Benn and Evans, "Glaciers and Glaciation", 2nd ed., 2010, ch. 2 and 11). Global cooling then was about
    /// 5-8 °C (Tierney et al. 2020, Nature 584, 569-573); the summer temperature at the equilibrium line of mid-latitude
    /// glaciers is a little above freezing, a mean yearly temperature of a few degrees below (Ohmura et al. 1992,
    /// Journal of Glaciology 38(130), 397-411). The game's air cools about 1 °C every 6.4 blocks of height (its climate
    /// lowers the temperature value 1 for every 1.5 blocks above sea level, 4.25 values to a degree). The figures are
    /// rounded and tuned on previews.
    /// </remarks>
    public sealed class Glaciers
    {
        /// <summary>How much colder the ice age was than the game's climate, in °C.</summary>
        public const double IceAgeCooling = 7;

        /// <summary>Mean yearly temperature at the equilibrium line, in °C.</summary>
        public const double IceLineTemperature = -3;

        /// <summary>Fall of the game's temperature with height, in °C per block (on a world 256 blocks high).</summary>
        public const double LapseRate = 1 / (1.5 * 4.25);

        /// <summary>Lowest equilibrium line given, in blocks (below sea level: snow builds up even at the shore).</summary>
        public const float LowestIceLine = -40;

        /// <summary>
        /// Lowest equilibrium line given where the lowland is spared (see the constructor), in the simulation's blocks:
        /// about where it lies at 9 °C at sea level on a world 384 blocks high. Ice then gathers on hills and ranges and
        /// flows down from them, however cold it is.
        /// </summary>
        public const float SparedLowlandLine = 14;

        /// <summary>Distance from the open sea, in blocks, up to which glaciers cut as deep below sea level as they can, where the lowland is spared.</summary>
        public const double FjordReach = 3000;

        /// <summary>Distance from the open sea, in blocks, from which glaciers no longer cut below sea level, where the lowland is spared.</summary>
        public const double FjordEnd = 9000;

        /// <summary>Rise of the lowest glacier bed farther inland than <see cref="FjordEnd"/>, in the simulation's blocks per block.</summary>
        public const double InlandBedRise = 1.0 / 1500;

        /// <summary>Equilibrium lines above this height, in blocks, are taken as no ice at all: no land reaches them.</summary>
        public const float NoIce = 400;

        /// <summary>Spacing of the points the climate is read at, in blocks; it changes slowly, so it is interpolated between them.</summary>
        public const int ClimateCell = 1024;

        private readonly Func<double, double, double> seaLevelTemperature;
        private readonly double verticalScale;
        private readonly bool stretched;
        private readonly bool gentle;
        private readonly bool spareLowland;
        private readonly ConcurrentDictionary<long, float> lattice = new ConcurrentDictionary<long, float>();

        /// <param name="seaLevelTemperature">
        /// The game's mean temperature at sea level at a block position, in °C; must be safe to call from several threads.
        /// </param>
        /// <param name="verticalScale">World height / 256: the simulation's heights are blocks of a world 256 high.</param>
        /// <param name="stretched">
        /// The land's heights are stretched before they reach the world (see <see cref="Relief"/>): the line is then
        /// the simulated height that stretches to the snow line's height in the world.
        /// </param>
        /// <param name="spareLowland">
        /// The equilibrium line never falls below <see cref="SparedLowlandLine"/>, and glaciers cut below sea level only near
        /// the open sea (see <see cref="LowestBedAt"/>). Without it, land that is cold at sea level lies wholly under valley
        /// glaciers, which wear it down to a flat, drowned plain any distance from the sea. False gives the land of worlds
        /// made before 0.9.50.
        /// </param>
        /// <param name="gentle">With <paramref name="stretched"/>, the heights are stretched gently (see <see cref="Relief.Stretch"/>).</param>
        public Glaciers(Func<double, double, double> seaLevelTemperature, double verticalScale = 1, bool stretched = false, bool spareLowland = false, bool gentle = false)
        {
            this.gentle = gentle;
            this.spareLowland = spareLowland;
            this.stretched = stretched;
            this.seaLevelTemperature = seaLevelTemperature ?? throw new ArgumentNullException(nameof(seaLevelTemperature));
            this.verticalScale = verticalScale <= 0 ? 1 : verticalScale;
        }

        /// <summary>Whether the land's heights are stretched (see <see cref="Relief"/>), so the line is in unstretched simulated blocks.</summary>
        public bool Stretched => stretched;

        /// <summary>Whether cold lowland is kept from being worn away (see the constructor).</summary>
        public bool SpareLowland => spareLowland;

        /// <summary>
        /// Lowest a glacier may cut its bed at a distance from the open sea, in the simulation's blocks, where the lowland is
        /// spared: the sea floor near the coast, sea level from <see cref="FjordEnd"/>, then slowly rising inland, so ice
        /// leaves valleys that still fall towards the sea.
        /// </summary>
        /// <remarks>
        /// Fjords form where fast ice drains to the sea; plains under ice far from it are worn much less. The distances
        /// and the rise are tuned on offline counts of drowned land, not taken from a source.
        /// </remarks>
        public static float LowestBedAt(double inlandDistance)
        {
            if (inlandDistance >= FjordEnd)
            {
                return (float)((inlandDistance - FjordEnd) * InlandBedRise);
            }

            double t = Math.Clamp((inlandDistance - FjordReach) / (FjordEnd - FjordReach), 0, 1);
            return (float)(LandscapeWorld.SeaFloor * (1 - t));
        }

        /// <summary>Today's temperature at sea level at a block position, in °C, read between the climate points.</summary>
        public double SeaLevelTemperatureAt(double x, double z)
        {
            double fx = x / ClimateCell;
            double fz = z / ClimateCell;
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            double top = Point(x0, z0) * (1 - tx) + Point(x0 + 1, z0) * tx;
            double bottom = Point(x0, z0 + 1) * (1 - tx) + Point(x0 + 1, z0 + 1) * tx;
            return top * (1 - tz) + bottom * tz;
        }

        /// <summary>
        /// The ice-age equilibrium line at a block position, in the simulation's blocks above sea level, or
        /// <see cref="NoIce"/> or more where it was too warm for glaciers.
        /// </summary>
        public float IceLineAt(double x, double z)
        {
            double cold = SeaLevelTemperatureAt(x, z) - IceAgeCooling - IceLineTemperature;
            double line = cold / LapseRate / verticalScale;
            if (stretched && line < NoIce)
            {
                line = Relief.Unstretch(line, gentle);
            }

            return (float)Math.Clamp(line, spareLowland ? SparedLowlandLine : LowestIceLine, NoIce);
        }

        private float Point(int cx, int cz)
        {
            long key = CellKey.Of(cx, cz);
            return lattice.TryGetValue(key, out float known) ? known : lattice.GetOrAdd(key, (float)seaLevelTemperature((double)cx * ClimateCell, (double)cz * ClimateCell));
        }
    }
}
