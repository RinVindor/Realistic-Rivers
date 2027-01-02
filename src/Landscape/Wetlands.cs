using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Wetlands: ground that stays waterlogged because it is flat, low or fed by more rain than it can shed.
    /// <list type="bullet">
    /// <item>Along rivers, on the flat floors of valleys away from the channel: swamps (wooded) and marshes (open, with
    /// reeds) where it is mild or warm, fens where it is cold. Most of them near the coast, where valleys are lowest.</item>
    /// <item>Between rivers, on flat ground in cool wet climates: bogs, fed by rain alone, growing on their own peat. Most of
    /// them where the ice-age ice lay.</item>
    /// <item>On coasts the waves do not reach (bays, estuaries, the land behind barriers): salt marshes level with
    /// the sea, cut by winding tidal creeks, and mangroves instead where it is warm all year.</item>
    /// </list>
    /// Inland wetlands do not change the land's shape: their pools stand in its top block. Salt marshes and mangroves
    /// raise the shallow sea floor and lower the shore to the level of the sea. A pure function of position and seed, so
    /// every chunk and thread agrees.
    /// </summary>
    /// <remarks>
    /// Swamps, marshes, fens and bogs told apart by their water and plants, and where each lies in the landscape:
    /// Mitsch and Gosselink (2015), "Wetlands", 5th ed., ch. 2. Bogs need more rain than evaporates, and spread most widely
    /// over flat, once glaciated land in cool climates: Rydin and Jeglum (2013), "The Biology of Peatlands", 2nd ed., ch. 1
    /// and 11. Salt marshes on sheltered shores near the top of the tides, drained by winding creeks: Allen (2000),
    /// Quaternary Science Reviews 19, 1155-1231. Mangroves replace them where the coldest month stays above about 20 °C at
    /// sea level: Tomlinson (2016), "The Botany of Mangroves", 2nd ed., ch. 3. Extents and thresholds are mapped onto the
    /// game's climate and tuned on previews, not taken from the sources.
    /// </remarks>
    public sealed class Wetlands
    {
        /// <summary>Spacing of the points flatness, streams and climate are read at, in blocks.</summary>
        public const int Cell = 64;

        /// <summary>Spacing of the points the climate is read at, in blocks.</summary>
        public const int ClimateCell = 512;

        /// <summary>Share from which a column is part of a wetland.</summary>
        public const double Edge = 0.35;

        /// <summary>Temperature, in °C at the ground's own height, below which river wetlands are fens and above which they are swamps or marshes.</summary>
        public const double FenTemperature = 5;

        /// <summary>Warmest a bog grows, in °C at the ground's own height.</summary>
        public const double WarmestBog = 10;

        /// <summary>Coldest an inland wetland is, in °C at the ground's own height: colder ground stays frozen.</summary>
        public const double Coldest = -7;

        /// <summary>Temperature at sea level, in °C, from which sheltered coasts grow mangroves instead of salt marsh.</summary>
        public const double MangroveTemperature = 20;

        /// <summary>Smallest basin, in km², of a stream with wetlands on its valley floor.</summary>
        public const double SmallestStream = 1;

        /// <summary>Height, relative to sea level, of a salt marsh's top: level with the sea's top water block.</summary>
        public const double MarshTop = Shores.Water;

        /// <summary>Farthest a salt marsh reaches inland from the land's own water line, in blocks.</summary>
        public const double MarshInland = 170;

        /// <summary>Farthest a salt marsh reaches out over the shallow sea floor from there, in blocks.</summary>
        public const double MarshSeaward = 67;

        private const int MaxPoints = 400000;

        private readonly int seed;
        private readonly double scale;
        private readonly IWetlandGround ground;
        private readonly ConcurrentDictionary<long, Spot> spots = new ConcurrentDictionary<long, Spot>();
        private readonly ConcurrentDictionary<long, Field> fields = new ConcurrentDictionary<long, Field>();
        private readonly ConcurrentDictionary<long, Weather> climate = new ConcurrentDictionary<long, Weather>();

        /// <param name="seed">World seed.</param>
        /// <param name="verticalScale">World height / 256.</param>
        /// <param name="ground">The land the wetlands lie on.</param>
        public Wetlands(int seed, double verticalScale, IWetlandGround ground)
        {
            this.seed = seed;
            scale = verticalScale <= 0 ? 1 : verticalScale;
            this.ground = ground ?? throw new ArgumentNullException(nameof(ground));
        }

        /// <summary>What the wetlands need to know of the land. Every member may be called from any thread.</summary>
        public interface IWetlandGround
        {
            /// <summary>
            /// The land's height at a block position, in world blocks above sea level (below it under the sea), and
            /// whether something else holds the ground there (a lake, fjord, closed basin, volcano or scarp).
            /// </summary>
            (double Height, bool Taken) Look(double x, double z);

            /// <summary>Height of a block position above the floor of the valley it lies in, in simulated blocks.</summary>
            double Relief(double x, double z);

            /// <summary>Distance to the nearest stream in blocks and its basin in km² (0 where none is near).</summary>
            (double Distance, double AreaKm2) Stream(double x, double z);

            /// <summary>The region's rain (0 to 255) and mean temperature at sea level (°C).</summary>
            (double Rain, double Temperature) Climate(double x, double z);

            /// <summary>Blocks of height that do not cool the air on land of a height in blocks above the sea (see <see cref="PlainsClimate"/>).</summary>
            double ClimateLift(double height)
            {
                return 0;
            }

            /// <summary>Thickness of the ice-age ice over a block position, in simulated blocks (0 where there was none).</summary>
            double Ice(double x, double z);
        }

        /// <summary>The kinds of wetland.</summary>
        public enum Kind : byte
        {
            None,

            /// <summary>Wooded: trees standing in shallow water on a warm or mild river floor.</summary>
            Swamp,

            /// <summary>Open: reeds and sedge in shallow water on a warm or mild river floor.</summary>
            Marsh,

            /// <summary>Open cold river floor on thin peat: sedge, few pools.</summary>
            Fen,

            /// <summary>Open cool upland or plain on deep peat, with small dark pools.</summary>
            Bog,

            /// <summary>Grass level with the sea on a sheltered coast, cut by tidal creeks.</summary>
            SaltMarsh,

            /// <summary>Trees standing in the shallow sea on a warm sheltered coast.</summary>
            Mangrove,
        }

        /// <summary>What lies at a wetland column.</summary>
        public enum Surface : byte
        {
            /// <summary>Wet ground.</summary>
            Ground,

            /// <summary>Water one block deep.</summary>
            Pool,

            /// <summary>Water two blocks deep.</summary>
            DeepPool,
        }

        /// <summary>The wetland at a block column.</summary>
        public struct Column
        {
            public Kind Kind;

            /// <summary>How far inside the wetland the column is, 0 at its edge to 1.</summary>
            public double Share;

            public Surface Surface;

            /// <summary>Blocks of peat from the ground down (0 for none).</summary>
            public int Peat;

            /// <summary>Mean temperature at the ground, in °C.</summary>
            public double Temperature;

            /// <summary>On coasts, the column's new height in world blocks relative to sea level.</summary>
            public double Height;

            /// <summary>On coasts, how far inland of the sea's edge the column is, in blocks; below 0 out over the sea.</summary>
            public float Inland;
        }

        private readonly struct Spot
        {
            public Spot(float height, bool taken)
            {
                Height = height;
                Taken = taken;
            }

            public float Height { get; }

            public bool Taken { get; }
        }

        private readonly struct Field
        {
            public Field(float river, float rain, float temperature)
            {
                River = river;
                Rain = rain;
                Temperature = temperature;
            }

            /// <summary>How well the ground suits river wetlands, 0 to 1.</summary>
            public float River { get; }

            /// <summary>How well it suits wetlands fed by rain, 0 to 1.</summary>
            public float Rain { get; }

            /// <summary>Mean temperature at the ground, in °C.</summary>
            public float Temperature { get; }
        }

        private readonly struct Weather
        {
            public Weather(float rain, float temperature)
            {
                Rain = rain;
                Temperature = temperature;
            }

            public float Rain { get; }

            public float Temperature { get; }
        }

        /// <summary>
        /// How much rain is left over after what the warmth evaporates, 0 (none) to 1 (plenty), for a rain (0 to 255)
        /// and temperature (°C). Land that is dry at all (see <see cref="Aridity.Dryness"/>) has none.
        /// </summary>
        public static double Surplus(double rain, double temperature)
        {
            double need = Aridity.WetRain + Aridity.RainPerDegree * (Math.Clamp(temperature, -20, 35) - 15);
            return Smooth((rain / 255.0 - need + 0.03) / 0.18);
        }

        /// <summary>Whether any inland wetland may lie within a square of blocks: a quick look before every column is read.</summary>
        public bool MayTouch(int minX, int minZ, int size)
        {
            for (int cz = Floor(minZ, Cell); cz <= Floor(minZ + size, Cell) + 1; cz++)
            {
                for (int cx = Floor(minX, Cell); cx <= Floor(minX + size, Cell) + 1; cx++)
                {
                    Field field = FieldAt(cx, cz);
                    if (field.River > 0.02 || field.Rain > 0.02)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The inland wetland at a block column, if any.</summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        public Column At(double x, double z)
        {
            (double river, double rain, double temperature) = Read(x, z);
            if (river <= 0.02 && rain <= 0.02)
            {
                return default;
            }

            double ragged = Ragged(x, z) - 0.5;
            (double distance, double area) = ground.Stream(x, z);
            if (area > 0)
            {
                // The channel builds its own banks a little higher and drier than the floor behind them.
                double bank = 5 + 2.5 * Math.Sqrt(area);
                double off = Smooth((distance - bank + 14 * ragged) / 10);
                river *= off;
                rain *= off;
            }

            // The simulated floor's edge runs straight for long stretches, so it is read a little to the side, by noise.
            double besideX = x + 44 * (ValueNoise.Sample(seed + 1745, x, z, 45) - 0.5) + 20 * (ValueNoise.Sample(seed + 1746, x, z, 14) - 0.5);
            double besideZ = z + 44 * (ValueNoise.Sample(seed + 1747, x, z, 45) - 0.5) + 20 * (ValueNoise.Sample(seed + 1748, x, z, 14) - 0.5);
            double relief = river > 0.02 ? ground.Relief(besideX, besideZ) : 0;

            // Its floor ends where the valley sides start to rise, raggedly rather than along a level line.
            river *= 1 - Smooth((relief - 0.7 + 3 * ragged) / 1.1);
            bool fed = river >= rain;
            double share = Math.Max(river, rain) + 0.45 * ragged;
            if (share <= Edge)
            {
                return default;
            }

            var result = new Column { Temperature = temperature, Share = Smooth((share - Edge) / 0.25) };
            if (!fed && temperature < WarmestBog)
            {
                result.Kind = Kind.Bog;
            }
            else if (temperature < FenTemperature + 2.5 * (2 * ValueNoise.Sample(seed + 1709, x, z, 300) - 1))
            {
                result.Kind = Kind.Fen;
            }
            else
            {
                // Woods and open water in stretches of a few hundred blocks.
                result.Kind = ValueNoise.Sample(seed + 1711, x, z, 420) + 0.2 * (Mix(x, z, 1743, 50, 12) - 0.5) < 0.5 ? Kind.Swamp : Kind.Marsh;
            }

            double wet = Mix(x, z, 1713, result.Kind == Kind.Bog ? 17 : 27, 8);
            double from = result.Kind switch
            {
                Kind.Swamp => 0.47,
                Kind.Marsh => 0.48,
                Kind.Fen => 0.6,
                _ => 0.64,
            };
            from += 0.25 * (1 - result.Share);
            result.Surface = wet > from + 0.13 ? Surface.DeepPool : wet > from ? Surface.Pool : Surface.Ground;
            double peat = ValueNoise.Sample(seed + 1717, x, z, 45);
            result.Peat = result.Kind switch
            {
                Kind.Bog => (int)Math.Round(1 + result.Share * (2 + 3 * peat)),
                Kind.Fen => (int)Math.Round(result.Share * (1 + 2 * peat)),
                Kind.Swamp => peat > 0.62 ? 1 : 0,
                _ => 0,
            };
            return result;
        }

        /// <summary>
        /// The salt marsh or mangrove at a column of a sheltered coast, if any, with the height it gives the column.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="height">The column's height with its shore, in world blocks relative to sea level.</param>
        /// <param name="setting">The coast there (see <see cref="Shores.SettingAt"/>).</param>
        public Column Coast(double x, double z, double height, Shores.Setting setting)
        {
            if (!setting.Near || height > MarshTop + 3.5 || height < MarshTop - 4 || setting.Inland > MarshInland)
            {
                return default;
            }

            double calm = Math.Max(1 - Smooth((setting.Exposure - 0.08) / 0.17), setting.BehindBarrier) * (1 - Smooth((setting.Cliff - 0.15) / 0.3));
            if (calm <= 0.02)
            {
                return default;
            }

            Weather weather = WeatherAt(x, z);

            // On the frozen shores of the far cold, ice scours the mud bare; on desert coasts salt does.
            double grows = Smooth((weather.Temperature + 6) / 4) * Smooth((weather.Rain / 255.0 - 0.12) / 0.12);
            double patch = Smooth((ValueNoise.Sample(seed + 1721, x, z, 650) - 0.3) / 0.16);
            double share = calm * grows * patch;
            if (share <= 0.02)
            {
                return default;
            }

            // It spreads inland over ground the highest tides reach, and out over the mud in front of the shore.
            share *= 1 - Smooth((height - MarshTop - 0.9) / 1.8);
            share *= 1 - Smooth((setting.Inland - MarshInland + 50) / 50);
            double beyond = -setting.Inland - (MarshSeaward - 22) * ValueNoise.Sample(seed + 1723, x, z, 130) - 8;
            share *= 1 - Smooth(beyond / 14);
            share *= 1 - Smooth((MarshTop - height - 2.2) / 1.6);

            // A river keeps its mouth open through it.
            (double distance, double area) = ground.Stream(x, z);
            if (area > 0.2)
            {
                share *= Smooth((distance - 4 - 3.5 * Math.Sqrt(area)) / 8);
            }

            share += 0.25 * share * (2 * ValueNoise.Sample(seed + 1727, x, z, 18) - 1);
            if (share <= Edge)
            {
                return default;
            }

            var result = new Column { Temperature = weather.Temperature, Share = Smooth((share - Edge) / 0.3) };
            bool warm = weather.Temperature > MangroveTemperature + 2 * (ValueNoise.Sample(seed + 1729, x, z, 400) - 0.5);
            result.Kind = warm ? Kind.Mangrove : Kind.SaltMarsh;
            result.Inland = (float)setting.Inland;

            // Creeks follow the level lines of noise, which wind and join as tidal creeks do; the largest reach farthest in.
            double narrowing = 1 - 0.6 * Math.Clamp(setting.Inland / MarshInland, 0, 1);
            double main = Math.Abs(ValueNoise.Sample(seed + 1731, x, z, 110) - 0.5) / (0.034 * narrowing);
            double side = Math.Abs(ValueNoise.Sample(seed + 1733, x, z, 46) - 0.5) / (0.05 * narrowing * narrowing);
            double top = MarshTop;
            if (main < 1)
            {
                top = MarshTop - 2;
                result.Surface = Surface.DeepPool;
            }
            else if (side < 1 || (warm && Mix(x, z, 1737, 16, 6) > 0.4))
            {
                top = MarshTop - 1;
                result.Surface = Surface.Pool;
            }

            // Below its edge the ground eases back to what it was, but never dams the sea off.
            double into = Smooth(result.Share / 0.7);
            result.Height = height + into * (top - height);
            if (height < MarshTop && result.Surface == Surface.Ground && into > 0.35)
            {
                result.Height = MarshTop;
            }

            result.Surface = result.Height < MarshTop - 1.5 ? Surface.DeepPool : result.Height < MarshTop - 0.5 ? Surface.Pool : Surface.Ground;
            return result;
        }

        /// <summary>
        /// The nearest wetland of an inland kind to a block position, searching outwards to a distance, or null. Builds
        /// the land it looks at.
        /// </summary>
        public (double X, double Z)? Nearest(Kind kind, double x, double z, double within)
        {
            int cx = Floor(x, Cell);
            int cz = Floor(z, Cell);
            int reach = (int)Math.Ceiling(within / Cell);
            for (int ring = 0; ring <= reach; ring++)
            {
                for (int dz = -ring; dz <= ring; dz++)
                {
                    int step = Math.Abs(dz) == ring ? 1 : Math.Max(1, 2 * ring);
                    for (int dx = -ring; dx <= ring; dx += step)
                    {
                        Field field = FieldAt(cx + dx, cz + dz);
                        if (Math.Max(field.River, field.Rain) < 0.4)
                        {
                            continue;
                        }

                        for (int k = 0; k < 16; k++)
                        {
                            double px = (cx + dx + (k % 4 - 1.5) / 4) * Cell;
                            double pz = (cz + dz + (k / 4 - 1.5) / 4) * Cell;
                            (_, bool taken) = ground.Look(px, pz);
                            if (taken)
                            {
                                continue;
                            }

                            Column column = At(px, pz);
                            if (column.Kind == kind && column.Share > 0.8)
                            {
                                return (px, pz);
                            }
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>Noise of three sizes mixed, for a wetland's edge: bays and tongues, tussocks along them, and single columns.</summary>
        private double Ragged(double x, double z)
        {
            return 0.5 * ValueNoise.Sample(seed + 1701, x, z, 80) + 0.28 * ValueNoise.Sample(seed + 1702, x, z, 25)
                + 0.15 * ValueNoise.Sample(seed + 1703, x, z, 8) + 0.07 * ValueNoise.Hash(seed + 1705, (int)Math.Floor(x), (int)Math.Floor(z));
        }

        /// <summary>Noise of two sizes mixed: mostly the larger.</summary>
        private double Mix(double x, double z, int salt, double large, double small)
        {
            return 0.7 * ValueNoise.Sample(seed + salt, x, z, large) + 0.3 * ValueNoise.Sample(seed + salt + 1, x, z, small);
        }

        private (double River, double Rain, double Temperature) Read(double x, double z)
        {
            int x0 = Floor(x, Cell);
            int z0 = Floor(z, Cell);
            double tx = x / Cell - x0;
            double tz = z / Cell - z0;
            Field a = FieldAt(x0, z0);
            Field b = FieldAt(x0 + 1, z0);
            Field c = FieldAt(x0, z0 + 1);
            Field d = FieldAt(x0 + 1, z0 + 1);
            double Between(float va, float vb, float vc, float vd)
            {
                return (va * (1 - tx) + vb * tx) * (1 - tz) + (vc * (1 - tx) + vd * tx) * tz;
            }

            return (Between(a.River, b.River, c.River, d.River), Between(a.Rain, b.Rain, c.Rain, d.Rain), Between(a.Temperature, b.Temperature, c.Temperature, d.Temperature));
        }

        private Field FieldAt(int cx, int cz)
        {
            long key = Key(cx, cz);
            if (fields.TryGetValue(key, out Field field))
            {
                return field;
            }

            if (fields.Count > MaxPoints)
            {
                fields.Clear();
            }

            return fields.GetOrAdd(key, WorkOut(cx, cz));
        }

        private Field WorkOut(int cx, int cz)
        {
            double x = (double)cx * Cell;
            double z = (double)cz * Cell;
            Weather weather = WeatherAt(x, z);
            double surplus = Surplus(weather.Rain, weather.Temperature);
            (_, double area) = ground.Stream(x, z);

            // A big river brings the water its floodplain needs from elsewhere, unless the land around it is near desert.
            // Any river does where the climate is not dry.
            double brought = Math.Max(
                1 - 2 * Aridity.Dryness(weather.Rain, weather.Temperature),
                Smooth((area - 5) / 15) * Smooth((weather.Rain / 255.0 - 0.2) / 0.12));
            if (surplus <= 0 && brought <= 0)
            {
                return default;
            }

            Spot here = SpotAt(cx, cz);
            double temperature = weather.Temperature - (Math.Max(0, here.Height) - ground.ClimateLift(here.Height)) * Glaciers.LapseRate;
            if (here.Taken || here.Height < 0.5 || temperature < Coldest)
            {
                return default;
            }

            // Slopes to the points around: the steepest, near and a little farther off, and the gentlest, which on a
            // valley's floor runs along the valley.
            double near = 0;
            double far = 0;
            double along = double.MaxValue;
            for (int k = 0; k < 4; k++)
            {
                int dx = k == 0 ? 1 : k == 1 ? -1 : 0;
                int dz = k == 2 ? 1 : k == 3 ? -1 : 0;
                double slopeThere = Math.Abs(SpotAt(cx + dx, cz + dz).Height - here.Height) / Cell;
                near = Math.Max(near, slopeThere);
                along = Math.Min(along, slopeThere);
                far = Math.Max(far, Math.Abs(SpotAt(cx + 2 * dx, cz + 2 * dz).Height - here.Height) / (2 * Cell));
            }

            // The plain slope across the point: small on a level valley floor between even sides, large on a hillside or fan.
            double tiltX = (SpotAt(cx + 1, cz).Height - SpotAt(cx - 1, cz).Height) / (2 * Cell);
            double tiltZ = (SpotAt(cx, cz + 1).Height - SpotAt(cx, cz - 1).Height) / (2 * Cell);
            double tilt = Math.Sqrt(tiltX * tiltX + tiltZ * tiltZ);
            double cold = Smooth((temperature - Coldest) / 3);
            double patch = ValueNoise.Sample(seed + 1741, x, z, 1100);

            // River wetlands: the low floors of real valleys, most of them where the valley nears the sea.
            double river = 0;
            if (area > SmallestStream)
            {
                double low = Smooth((18 * scale - here.Height) / (14 * scale));
                double flat = (1 - Smooth((along - 0.02) / 0.04)) * (1 - Smooth((tilt - 0.1) / 0.08));
                river = Math.Max(0, brought) * cold * flat * Smooth((area - SmallestStream) / 3) * Smooth((patch + 0.25 * low - 0.33) / 0.14);
            }

            // Bogs and flat wet lowland: water that has nowhere to run.
            double slope = Math.Max(0.7 * near, far);
            double rain = 0;
            double level = 1 - Smooth((slope - 0.03 * Math.Sqrt(scale)) / 0.035);
            if (level > 0)
            {
                double iced = temperature < WarmestBog ? Smooth(ground.Ice(x, z) / 3) : 0;
                double lowland = temperature < WarmestBog ? 1 : Smooth((14 * scale - here.Height) / (6 * scale));
                double soaked = Smooth((surplus - 0.15) / 0.4);
                rain = soaked * cold * level * lowland * Smooth((patch + 0.1 * iced - 0.53) / 0.12);
            }

            return new Field((float)river, (float)rain, (float)temperature);
        }

        private Spot SpotAt(int cx, int cz)
        {
            long key = Key(cx, cz);
            if (spots.TryGetValue(key, out Spot spot))
            {
                return spot;
            }

            if (spots.Count > MaxPoints)
            {
                spots.Clear();
            }

            (double height, bool taken) = ground.Look((double)cx * Cell, (double)cz * Cell);
            return spots.GetOrAdd(key, new Spot((float)height, taken));
        }

        private Weather WeatherAt(double x, double z)
        {
            int x0 = Floor(x, ClimateCell);
            int z0 = Floor(z, ClimateCell);
            double tx = x / ClimateCell - x0;
            double tz = z / ClimateCell - z0;
            Weather a = WeatherPoint(x0, z0);
            Weather b = WeatherPoint(x0 + 1, z0);
            Weather c = WeatherPoint(x0, z0 + 1);
            Weather d = WeatherPoint(x0 + 1, z0 + 1);
            double rain = (a.Rain * (1 - tx) + b.Rain * tx) * (1 - tz) + (c.Rain * (1 - tx) + d.Rain * tx) * tz;
            double temperature = (a.Temperature * (1 - tx) + b.Temperature * tx) * (1 - tz) + (c.Temperature * (1 - tx) + d.Temperature * tx) * tz;
            return new Weather((float)rain, (float)temperature);
        }

        private Weather WeatherPoint(int cx, int cz)
        {
            long key = Key(cx, cz);
            if (climate.TryGetValue(key, out Weather known))
            {
                return known;
            }

            (double rain, double temperature) = ground.Climate((double)cx * ClimateCell, (double)cz * ClimateCell);
            return climate.GetOrAdd(key, new Weather((float)rain, (float)temperature));
        }

        private static int Floor(double value, int cell)
        {
            return (int)Math.Floor(value / cell);
        }

        private static long Key(int cx, int cz)
        {
            return CellKey.Of(cx, cz);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
