using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// What rivers leave on the land they built (see <see cref="Sediment"/>), from the ground down:
    /// <list type="bullet">
    /// <item>Alluvial fans, where streams leave their ranges: gravel of the rock upstream, bare along the courses floods
    /// take and under a thin soil between them, thinning and turning muddy towards the foot.</item>
    /// <item>Floodplains, the flat floors of river valleys: deep soil the floods laid, richest beside the river, on beds
    /// of clay that settled in still water behind the banks, over the muddy gravel of old channels.</item>
    /// <item>The wide plains of older fill between them: the land's own soil over gravel.</item>
    /// </list>
    /// Only the material changes, never the land's shape. A pure function of position and seed.
    /// </summary>
    /// <remarks>
    /// Fans as gravelly cones, coarsest at the apex, with sheets of gravel along active channels: Blair and McPherson
    /// (1994), Journal of Sedimentary Research A64(3), 450-489. Floodplains fine upwards, from channel gravel to overbank
    /// silt, with the sand and silt beside the channel and clay in the basins behind the levees: Nanson and Croke (1992),
    /// Geomorphology 4, 459-486. Thicknesses, shares and spacings are tuned for the game, not taken from the sources.
    /// </remarks>
    public sealed class Alluvium
    {
        /// <summary>Least share of a kind of ground from which a column is part of it.</summary>
        public const double Edge = 0.35;

        /// <summary>Slope of the wide land, as rise over run, from which its fill is a fan.</summary>
        public const double FanSlope = 0.004;

        /// <summary>Slope at which it is fully one.</summary>
        public const double FullFanSlope = 0.011;

        /// <summary>Height, in simulated blocks, high ground within <see cref="FrontReach"/> must rise over its fill to send fans out onto it.</summary>
        public const double LeastFront = 7;

        /// <summary>Height, in simulated blocks, of that high ground from which its fans reach fully out.</summary>
        public const double FullFront = 20;

        /// <summary>Farthest a fan reaches from the front of its range, in blocks.</summary>
        public const double FrontReach = 1100;

        /// <summary>Fill, in simulated blocks, from which ground counts as built by rivers.</summary>
        public const double LeastFill = 0.3;

        /// <summary>Fill, in simulated blocks, from which ground fully counts as built by rivers.</summary>
        public const double FullFill = 1.3;

        /// <summary>Smallest basin, in km², of a stream with a floodplain.</summary>
        public const double SmallestStream = 1;

        /// <summary>Thickest gravel under a fan, in blocks.</summary>
        public const int DeepestFan = 10;

        /// <summary>Spacing of the clay beds of floodplains, in blocks: one or none in each square of this side.</summary>
        public const int BedSpacing = 80;

        /// <summary>Share of those squares that hold a bed.</summary>
        public const double BedShare = 0.5;

        /// <summary>Smallest mean radius of a clay bed, in blocks.</summary>
        public const double SmallestBed = 8;

        /// <summary>Largest mean radius of a clay bed, in blocks.</summary>
        public const double LargestBed = 19;

        /// <summary>Blocks under the ground a clay bed usually reaches down to: there a clay's own limits of height are read.</summary>
        public const int BedReach = 5;

        /// <summary>Spacing, in blocks, of the steps the source of a place's gravel is followed up the land in.</summary>
        private const int SourceStep = 320;

        /// <summary>Most steps the source of a place's gravel is followed up the land in.</summary>
        private const int MostSourceSteps = 14;

        /// <summary>Spacing of the points a source is looked up at, in cells of the map.</summary>
        private const int SourceCells = 9;

        /// <summary>Farthest to the side a column is read, in blocks.</summary>
        private const double Beside = 30;

        private const int MaxPoints = 400000;

        private readonly int seed;
        private readonly LowlandMap map;
        private readonly IAlluvialGround ground;
        private readonly ConcurrentDictionary<long, Field> fields = new ConcurrentDictionary<long, Field>();
        private readonly ConcurrentDictionary<long, RockLayers.Rock> sources = new ConcurrentDictionary<long, RockLayers.Rock>();

        /// <param name="seed">World seed.</param>
        /// <param name="map">The land's height, slope and climate.</param>
        /// <param name="ground">The land the rivers built.</param>
        public Alluvium(int seed, LowlandMap map, IAlluvialGround ground)
        {
            this.seed = seed;
            this.map = map ?? throw new ArgumentNullException(nameof(map));
            this.ground = ground ?? throw new ArgumentNullException(nameof(ground));
        }

        /// <summary>What the alluvium needs to know of the land beyond <see cref="LowlandMap"/>. Every member may be called from any thread.</summary>
        public interface IAlluvialGround
        {
            /// <summary>Thickness of the sediment rivers laid, in simulated blocks.</summary>
            double Sediment(double x, double z);

            /// <summary>Height of the wide land, without its small hills, in simulated blocks.</summary>
            double Wide(double x, double z);

            /// <summary>Height above the floor of the valley, in simulated blocks.</summary>
            double Relief(double x, double z);

            /// <summary>Distance to the nearest stream in blocks and its basin in km² (0 where none is near).</summary>
            (double Distance, double AreaKm2) Stream(double x, double z);

            /// <summary>The rock at the top of the land, or none where the plates do not lay it.</summary>
            RockLayers.Rock Rock(double x, double z);
        }

        /// <summary>The kinds of ground rivers build.</summary>
        public enum Kind : byte
        {
            None,

            /// <summary>An alluvial fan.</summary>
            Fan,

            /// <summary>The flat floor of a river's valley.</summary>
            Floodplain,

            /// <summary>A plain of older fill.</summary>
            Plain,
        }

        /// <summary>What lies on top of a column.</summary>
        public enum Cover : byte
        {
            /// <summary>The soil the land has there.</summary>
            Soil,

            /// <summary>The richest soil rivers leave.</summary>
            RichSoil,

            /// <summary>Bare gravel.</summary>
            Gravel,

            /// <summary>Muddy gravel of a channel the river left.</summary>
            MuddyGravel,
        }

        /// <summary>A clay bed of a floodplain.</summary>
        public struct Bed
        {
            /// <summary>Its middle, by which every column of the bed agrees on its clay.</summary>
            public int X;

            /// <inheritdoc cref="X"/>
            public int Z;

            /// <summary>Blocks of clay at the column (0 where there is no bed).</summary>
            public int Thickness;

            /// <summary>Blocks of soil over it.</summary>
            public int Depth;

            /// <summary>0 to 1: picks the bed's clay among those that occur there.</summary>
            public double Pick;
        }

        /// <summary>The river-laid ground at a block column.</summary>
        public struct Column
        {
            public Kind Kind;

            /// <summary>How far inside the landform the column is, 0 at its edge to 1.</summary>
            public double Share;

            public Cover Cover;

            /// <summary>Blocks of soil, the top block included (0 under bare gravel).</summary>
            public int Soil;

            /// <summary>Blocks of gravel under the soil, or from the top down where it is bare.</summary>
            public int Gravel;

            /// <summary>Whether that gravel is muddy.</summary>
            public bool Muddy;

            /// <summary>The rock the gravel came from, or none where it is not known.</summary>
            public RockLayers.Rock Rock;

            public Bed Clay;
        }

        private readonly struct Field
        {
            public Field(float fan, float plain, float floor, float dry, float fill)
            {
                Fan = fan;
                Plain = plain;
                Floor = floor;
                Dry = dry;
                Fill = fill;
            }

            public float Fan { get; }

            public float Plain { get; }

            /// <summary>How well the ground suits a floodplain, where a river's floor lies there.</summary>
            public float Floor { get; }

            public float Dry { get; }

            /// <summary>Thickness of the fill, in simulated blocks.</summary>
            public float Fill { get; }
        }

        /// <summary>Whether any river-laid ground may lie within a square of blocks: a quick look before every column is read.</summary>
        public bool MayTouch(int minX, int minZ, int size)
        {
            for (int cz = Floor(minZ - Beside); cz <= Floor(minZ + size + Beside) + 1; cz++)
            {
                for (int cx = Floor(minX - Beside); cx <= Floor(minX + size + Beside) + 1; cx++)
                {
                    Field field = FieldAt(cx, cz);
                    if (field.Fan > 0.02 || field.Plain > 0.02 || field.Floor > 0.02)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The river-laid ground at a block column, if any.</summary>
        public Column At(int x, int z)
        {
            // Read a little to the side, by noise, so no edge follows the grid's lines.
            double besideX = x + 2 * Beside * (ValueNoise.Sample(seed + 2305, x, z, 50) - 0.5);
            double besideZ = z + 2 * Beside * (ValueNoise.Sample(seed + 2306, x, z, 50) - 0.5);
            int x0 = Floor(besideX);
            int z0 = Floor(besideZ);
            double tx = besideX / LowlandMap.Cell - x0;
            double tz = besideZ / LowlandMap.Cell - z0;
            Field a = FieldAt(x0, z0);
            Field b = FieldAt(x0 + 1, z0);
            Field c = FieldAt(x0, z0 + 1);
            Field d = FieldAt(x0 + 1, z0 + 1);
            double Between(float va, float vb, float vc, float vd)
            {
                return (va * (1 - tx) + vb * tx) * (1 - tz) + (vc * (1 - tx) + vd * tx) * tz;
            }

            double fan = Between(a.Fan, b.Fan, c.Fan, d.Fan);
            double plain = Between(a.Plain, b.Plain, c.Plain, d.Plain);
            double floor = Between(a.Floor, b.Floor, c.Floor, d.Floor);
            if (fan <= 0.02 && plain <= 0.02 && floor <= 0.02)
            {
                return default;
            }

            double ragged = Ragged(x, z) - 0.5;
            double dry = Between(a.Dry, b.Dry, c.Dry, d.Dry);
            if (floor > 0.02 && fan < 0.6)
            {
                Column flood = Floodplain(x, z, floor, ragged);
                if (flood.Kind != Kind.None)
                {
                    return flood;
                }
            }

            double fill = Between(a.Fill, b.Fill, c.Fill, d.Fill);
            if (fan + 0.35 * ragged > Edge)
            {
                return Fan(x, z, fan, fill, dry);
            }

            if (plain + 0.35 * ragged > Edge)
            {
                var older = new Column { Kind = Kind.Plain, Share = plain, Soil = 2 + (int)(2 * ValueNoise.Sample(seed + 2311, x, z, 60)), Gravel = (int)Math.Clamp(Math.Round(fill), 1, 3) };
                older.Rock = SourceAt(x, z);
                return older;
            }

            return default;
        }

        private Column Floodplain(int x, int z, double floor, double ragged)
        {
            (double distance, double area) = ground.Stream(x, z);
            if (area < SmallestStream)
            {
                return default;
            }

            // The simulated floor's edge runs straight for long stretches, so it is read a little to the side, by noise.
            double besideX = x + 40 * (ValueNoise.Sample(seed + 2313, x, z, 45) - 0.5);
            double besideZ = z + 40 * (ValueNoise.Sample(seed + 2314, x, z, 45) - 0.5);
            double share = floor * (1 - Smooth((ground.Relief(besideX, besideZ) - 0.7 + 2 * ragged) / 1.1));
            if (share <= Edge)
            {
                return default;
            }

            var column = new Column { Kind = Kind.Floodplain, Share = share, Muddy = true, Rock = RockLayers.Rock.None };
            column.Soil = 3 + (int)(2.99 * ValueNoise.Sample(seed + 2315, x, z, 70) * Math.Min(1, 1.3 * share));
            column.Gravel = 2;

            // Floods drop most beside the channel.
            double bank = 4 + 3 * Math.Sqrt(area);
            double near = 1 - Smooth((distance - bank) / (3 * bank));
            bool rich = ValueNoise.Sample(seed + 2317, x, z, 55) + 0.35 * near + 0.3 * ragged > 0.76;
            column.Cover = rich ? Cover.RichSoil : Cover.Soil;

            // Courses the river left behind, as winding lines of mud and pebbles.
            double windX = x + 50 * (ValueNoise.Sample(seed + 2320, x, z, 65) - 0.5);
            double windZ = z + 50 * (ValueNoise.Sample(seed + 2322, x, z, 65) - 0.5);
            if (Math.Abs(ValueNoise.Sample(seed + 2319, windX, windZ, 120) - 0.5) < 0.008)
            {
                column.Cover = Cover.MuddyGravel;
                column.Soil = 0;
                column.Gravel = 3;
            }
            else
            {
                column.Clay = BedAt(x, z);
                if (column.Clay.Thickness > 0)
                {
                    column.Soil = Math.Max(column.Soil, column.Clay.Depth + column.Clay.Thickness);
                }
            }

            return column;
        }

        private Column Fan(int x, int z, double fan, double fill, double dry)
        {
            var column = new Column { Kind = Kind.Fan, Share = fan, Rock = SourceAt(x, z) };
            column.Gravel = (int)Math.Clamp(Math.Round(3 + fill * (0.6 + fan)), 3, DeepestFan);

            // Bare along the courses floods take and on the fresh sheets they spread, most of it near the apex and in dry
            // country, where little grows over it.
            double bare = Math.Clamp(0.3 + 0.3 * fan + 0.4 * dry, 0, 0.95);
            double course = Math.Abs(ValueNoise.Sample(seed + 2321, x, z, 85) - 0.5);
            double sheet = 0.75 * ValueNoise.Sample(seed + 2323, x, z, 38) + 0.25 * ValueNoise.Sample(seed + 2324, x, z, 9);
            if (course < 0.07 * bare || sheet < 0.27 + 0.45 * (bare - 0.2))
            {
                column.Cover = Cover.Gravel;
                return column;
            }

            column.Soil = fan > 0.75 || dry > 0.5 ? 1 : 2;
            column.Muddy = fan < 0.55 && dry < 0.3;
            return column;
        }

        /// <summary>The clay bed at a column, as if the whole neighbourhood were floodplain.</summary>
        public Bed BedAt(int x, int z)
        {
            int cellX = (int)Math.Floor((double)x / BedSpacing);
            int cellZ = (int)Math.Floor((double)z / BedSpacing);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = cellX + dx;
                    int cz = cellZ + dz;
                    if (ValueNoise.Hash(seed + 2331, cx, cz) >= BedShare)
                    {
                        continue;
                    }

                    double middleX = (cx + 0.25 + 0.5 * ValueNoise.Hash(seed + 2332, cx, cz)) * BedSpacing;
                    double middleZ = (cz + 0.25 + 0.5 * ValueNoise.Hash(seed + 2333, cx, cz)) * BedSpacing;
                    double radius = SmallestBed + (LargestBed - SmallestBed) * ValueNoise.Hash(seed + 2334, cx, cz);
                    double turn = Math.PI * ValueNoise.Hash(seed + 2335, cx, cz);
                    double along = (x - middleX) * Math.Cos(turn) + (z - middleZ) * Math.Sin(turn);
                    double across = (z - middleZ) * Math.Cos(turn) - (x - middleX) * Math.Sin(turn);
                    double away = Math.Sqrt(along * along / 1.7 + across * across * 1.7) / radius + 0.5 * (ValueNoise.Sample(seed + 2336, x, z, 11) - 0.5);
                    if (away >= 1)
                    {
                        continue;
                    }

                    // Half of them lie open, where the floods still leave mud; the rest under later soil.
                    double buried = ValueNoise.Hash(seed + 2337, cx, cz);
                    return new Bed
                    {
                        X = (int)Math.Floor(middleX),
                        Z = (int)Math.Floor(middleZ),
                        Thickness = (int)Math.Ceiling((1 - away) * (3 + 2.5 * ValueNoise.Hash(seed + 2338, cx, cz))),
                        Depth = buried < 0.5 ? 0 : 1 + (int)(4 * (buried - 0.5)),
                        Pick = ValueNoise.Hash(seed + 2339, cx, cz),
                    };
                }
            }

            return default;
        }

        /// <summary>The rock upstream of a place: up the wide land to where its fill ends.</summary>
        private RockLayers.Rock SourceAt(int x, int z)
        {
            // Looked up on a coarse grid at shifted places, so gravels of two rocks meet raggedly.
            double wx = x + 260 * (ValueNoise.Sample(seed + 2341, x, z, 140) - 0.5) + 16 * (ValueNoise.Hash(seed + 2343, x, z) - 0.5);
            double wz = z + 260 * (ValueNoise.Sample(seed + 2342, x, z, 140) - 0.5) + 16 * (ValueNoise.Hash(seed + 2344, x, z) - 0.5);
            const int Spacing = SourceCells * LowlandMap.Cell;
            int cx = (int)Math.Floor(wx / Spacing);
            int cz = (int)Math.Floor(wz / Spacing);
            long key = CellKey.Of(cx, cz);
            if (sources.TryGetValue(key, out RockLayers.Rock known))
            {
                return known;
            }

            if (sources.Count > MaxPoints)
            {
                sources.Clear();
            }

            return sources.GetOrAdd(key, FindSource((cx + 0.5) * Spacing, (cz + 0.5) * Spacing));
        }

        private RockLayers.Rock FindSource(double x, double z)
        {
            double height = ground.Wide(x, z);
            for (int step = 0; step < MostSourceSteps && ground.Sediment(x, z) > LeastFill / 3; step++)
            {
                double bestX = x;
                double bestZ = z;
                double best = height;
                for (int k = 0; k < 8; k++)
                {
                    double angle = Math.PI * k / 4;
                    double px = x + SourceStep * Math.Cos(angle);
                    double pz = z + SourceStep * Math.Sin(angle);
                    double there = ground.Wide(px, pz);
                    if (there > best)
                    {
                        (best, bestX, bestZ) = (there, px, pz);
                    }
                }

                if (best <= height)
                {
                    break;
                }

                (height, x, z) = (best, bestX, bestZ);
            }

            return ground.Rock(x, z);
        }

        private Field FieldAt(int cx, int cz)
        {
            long key = CellKey.Of(cx, cz);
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
            double x = (double)cx * LowlandMap.Cell;
            double z = (double)cz * LowlandMap.Cell;
            double fill = ground.Sediment(x, z);
            bool river = ground.Stream(x, z).AreaKm2 > SmallestStream;
            if (fill <= LeastFill && !river)
            {
                return default;
            }

            LowlandMap.Point here = map.PointAt(cx, cz);
            if (here.Taken || here.Height < 0.5)
            {
                return default;
            }

            double even = 1 - Smooth((here.Tilt - 0.1) / 0.08);
            double laid = Smooth((fill - LeastFill) / (FullFill - LeastFill)) * even;
            double fan = 0;
            if (laid > 0)
            {
                // The wide land's slope, over a few hundred blocks: small hills do not make a fan, nor break one up.
                const int Reach = LandscapeWorld.WideCell;
                double slopeX = (ground.Wide(x + Reach, z) - ground.Wide(x - Reach, z)) / (2.0 * Reach);
                double slopeZ = (ground.Wide(x, z + Reach) - ground.Wide(x, z - Reach)) / (2.0 * Reach);
                double steep = Smooth((Math.Sqrt(slopeX * slopeX + slopeZ * slopeZ) - FanSlope) / (FullFanSlope - FanSlope));
                fan = laid * Math.Max(steep, Smooth((RiseNear(x, z) - LeastFront) / (FullFront - LeastFront)));
            }

            double dry = Aridity.Dryness(here.Rain, here.Temperature);
            return new Field((float)fan, (float)laid, river ? (float)even : 0, (float)dry, (float)fill);
        }

        /// <summary>How far the wide land rises within <see cref="FrontReach"/> of a place, in simulated blocks.</summary>
        private double RiseNear(double x, double z)
        {
            double highest = double.MinValue;
            for (int k = 0; k < 12; k++)
            {
                double angle = Math.PI * k / 6;
                double reach = k % 2 == 0 ? FrontReach : FrontReach / 2;
                highest = Math.Max(highest, ground.Wide(x + reach * Math.Cos(angle), z + reach * Math.Sin(angle)));
            }

            return highest - ground.Wide(x, z);
        }

        /// <summary>Noise of three sizes mixed, for ragged edges.</summary>
        private double Ragged(int x, int z)
        {
            return 0.55 * ValueNoise.Sample(seed + 2301, x, z, 70) + 0.3 * ValueNoise.Sample(seed + 2302, x, z, 20) + 0.15 * ValueNoise.Sample(seed + 2303, x, z, 6);
        }

        private static int Floor(double value)
        {
            return (int)Math.Floor(value / LowlandMap.Cell);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
