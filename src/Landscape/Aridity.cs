using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// How dry the land is, from the climate (the game's temperature, and its rain or the rain that follows the land, see
    /// <see cref="Rainfall"/>), and how much of the rock lies in
    /// flat layers (from <see cref="Landscape.Bedrock"/>): where both are high, the land wears into the landforms of dry
    /// country (<see cref="Mesas"/>, <see cref="Dunes"/>, <see cref="Basins"/>). Dryness rises as rain falls and, for the
    /// same rain, as the air warms (more of it evaporates), so cold places with little rain are dry too but need less
    /// rain to stay moist. The same rain map decides the game's own sand, grass and trees, so the dry landforms line up
    /// with the game's desert ground.
    /// </summary>
    /// <remarks>
    /// Aridity as rain against the evaporation that warmth drives follows the aridity index of the UNEP World Atlas of
    /// Desertification (1992) and the Köppen-Geiger dry climates, whose rain threshold rises with mean temperature (Kottek
    /// et al. 2006, Meteorologische Zeitschrift 15(3), 259-263). Flat-lying sedimentary layers over old continental
    /// interiors and in basins, which dry climates wear into mesas, buttes and stepped canyons: Howard and Selby (2009),
    /// "Rock slopes", in Parsons and Abrahams (eds.), Geomorphology of Desert Environments, 2nd ed., ch. 8. The thresholds
    /// are mapped onto the game's 0 to 255 rain and tuned for game use, not taken from the sources.
    /// </remarks>
    public sealed class Aridity
    {
        /// <summary>Spacing of the points the climate and rock are read at, in blocks; both change slowly, so they are interpolated between them.</summary>
        public const int ClimateCell = 1024;

        /// <summary>Rain share (rain / 255) at 15 °C from which land is moist: dryness 0.</summary>
        public const double WetRain = 0.40;

        /// <summary>Rain share at 15 °C below which land is fully dry: dryness 1.</summary>
        public const double DryRain = 0.16;

        /// <summary>How much more rain a degree warmer needs to stay as moist, as a share of the 0 to 255 range.</summary>
        public const double RainPerDegree = 0.004;

        /// <summary>
        /// Share of the rain that no longer reaches the streams on fully dry land (see <see cref="RunoffAt"/>): little falls,
        /// much of it evaporates or soaks into dry ground before it gathers, so streams there carry less water and wear the
        /// land more slowly.
        /// </summary>
        public const double RunoffLoss = 0.5;

        private readonly Func<double, double, (double Rain, double Temperature)> climate;
        private readonly Bedrock bedrock;
        private readonly int seed;
        private readonly ConcurrentDictionary<long, Point> lattice = new ConcurrentDictionary<long, Point>();

        /// <param name="climate">
        /// The game's rain (0 to 255) and mean temperature at sea level (°C) at a block position; must be safe to call from
        /// several threads.
        /// </param>
        /// <param name="bedrock">The rock from the plates, or null, where the rock's layering comes from noise alone.</param>
        /// <param name="seed">World seed.</param>
        public Aridity(Func<double, double, (double Rain, double Temperature)> climate, Bedrock bedrock, int seed)
        {
            this.climate = climate ?? throw new ArgumentNullException(nameof(climate));
            this.bedrock = bedrock;
            this.seed = seed;
        }

        /// <summary>The rock the layering is read from, or null.</summary>
        public Bedrock Bedrock => bedrock;

        /// <summary>How dry the land is for a rain (0 to 255) and temperature (°C): 0 moist to 1 fully dry.</summary>
        public static double Dryness(double rain, double temperature)
        {
            double share = rain / 255.0;
            double shift = RainPerDegree * (Math.Clamp(temperature, -20, 35) - 15);
            return Smooth((WetRain + shift - share) / (WetRain - DryRain));
        }

        /// <summary>Share of rain that reaches the streams for a dryness: 1 on moist land, 1 - <see cref="RunoffLoss"/> on fully dry land.</summary>
        public static float RunoffShare(double dryness)
        {
            return (float)(1 - RunoffLoss * Math.Clamp(dryness, 0, 1));
        }

        /// <summary>How dry the land is at a block position, 0 to 1 (see <see cref="Dryness"/>).</summary>
        public double DrynessAt(double x, double z)
        {
            return Read(x, z, p => p.Dryness);
        }

        /// <summary>Share of rain that reaches the streams at a block position (see <see cref="RunoffShare"/>).</summary>
        public float RunoffAt(double x, double z)
        {
            return RunoffShare(DrynessAt(x, z));
        }

        /// <summary>Mean temperature at sea level at a block position, in °C.</summary>
        public double TemperatureAt(double x, double z)
        {
            return Read(x, z, p => p.Temperature);
        }

        /// <summary>
        /// How much of the rock at a block position lies in flat layers, 0 to 1: the sedimentary cover of old continental
        /// interiors, rift basins and coastal plains; little in folded belts, cores of ranges, bare shield rock and
        /// volcanic islands.
        /// </summary>
        public double LayeringAt(double x, double z)
        {
            return Read(x, z, p => p.Layering);
        }

        /// <summary>
        /// How strongly the land at a block position wears into mesas, buttes and stepped canyon walls, 0 to 1: dry land
        /// on flat-lying layers.
        /// </summary>
        public double MesaShareAt(double x, double z)
        {
            return Read(x, z, p => p.Mesa);
        }

        private double Read(double x, double z, Func<Point, double> value)
        {
            double fx = x / ClimateCell;
            double fz = z / ClimateCell;
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            double top = value(At(x0, z0)) * (1 - tx) + value(At(x0 + 1, z0)) * tx;
            double bottom = value(At(x0, z0 + 1)) * (1 - tx) + value(At(x0 + 1, z0 + 1)) * tx;
            return top * (1 - tz) + bottom * tz;
        }

        private Point At(int cx, int cz)
        {
            long key = CellKey.Of(cx, cz);
            if (lattice.TryGetValue(key, out Point point))
            {
                return point;
            }

            double bx = (double)cx * ClimateCell;
            double bz = (double)cz * ClimateCell;
            (double rain, double temperature) = climate(bx, bz);
            double dryness = Dryness(rain, temperature);
            double layering = bedrock != null
                ? bedrock.FlatLayersAt(bx, bz)
                : 0.3 + 0.5 * Core.ValueNoise.Sample(seed + 1401, bx, bz, 12000);
            double mesa = Smooth((dryness - 0.35) / 0.4) * Smooth((layering - 0.15) / 0.45);
            point = new Point((float)dryness, (float)temperature, (float)layering, (float)mesa);
            return lattice.GetOrAdd(key, point);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private readonly struct Point
        {
            public Point(float dryness, float temperature, float layering, float mesa)
            {
                Dryness = dryness;
                Temperature = temperature;
                Layering = layering;
                Mesa = mesa;
            }

            public float Dryness { get; }

            public float Temperature { get; }

            public float Layering { get; }

            public float Mesa { get; }
        }
    }
}
