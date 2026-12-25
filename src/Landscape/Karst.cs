using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Limestone country, where rain dissolves the rock and the water drains underground:
    /// <list type="bullet">
    /// <item>Sinkholes: round bowls and funnels from a few blocks to a few hundred across, scattered over the ground
    /// between streams. Some have run together or grown into wide hollows; some hold a pond, where clay has plugged the
    /// floor or it reaches the ground water.</item>
    /// <item>Sinking streams (see <see cref="SinkingStreams"/>): a stream falls into a swallow hole on its own bed, leaves
    /// the valley below dry, and comes back up at a spring farther down.</item>
    /// <item>In warm wet climates, towers and cones: steep-sided limestone hills standing close together, on the plains
    /// and out of shallow sea.</item>
    /// </list>
    /// The rock itself is laid as limestone (see <see cref="Column.RockDepth"/>), because the game's rock layers do not
    /// follow the plates. Laid over the land as a column is read, so built tiles are not changed. A pure function of
    /// position and seed, so every chunk and thread agrees.
    /// </summary>
    /// <remarks>
    /// Limestone laid down on shallow shelves and platforms, now found in the flat cover of old continents, on coastal
    /// plains and in folded belts, at the surface of roughly a seventh of the ice-free land; sinkhole shapes and sizes;
    /// tower karst (fenglin) and cone karst (fengcong) of the humid tropics; little karst in dry climates: Ford and
    /// Williams (2007), "Karst Hydrogeology and Geomorphology", 2nd ed., ch. 1, 9 and 10. Sinkhole depth to width: Waltham,
    /// Bell and Culshaw (2005), "Sinkholes and Subsidence". Sizes are scaled to game distances and tuned on previews, not
    /// taken from the sources.
    /// </remarks>
    public sealed class Karst
    {
        /// <summary>Side of the squares that hold at most one small sinkhole or tower each, in blocks.</summary>
        public const int SmallCell = 96;

        /// <summary>Side of the squares that hold at most one wide hollow each, in blocks.</summary>
        public const int WideCell = 384;

        /// <summary>Spacing of the points the rock and climate are read at, in blocks; both change slowly.</summary>
        public const int RockCell = 512;

        /// <summary>Limestone share from which the ground's rock is laid as limestone.</summary>
        public const double RockShare = 0.25;

        /// <summary>Deepest that limestone is laid, in blocks.</summary>
        public const int RockReach = 48;

        /// <summary>Mean temperature at sea level, in °C, at which towers begin to stand; full from <see cref="TowerWarmth"/> warmer.</summary>
        public const double TowerTemperature = 15;

        /// <summary>See <see cref="TowerTemperature"/>.</summary>
        public const double TowerWarmth = 5;

        /// <summary>Deepest sea, in blocks, towers stand in.</summary>
        public const double TowerSeaDepth = 14;

        /// <summary>No pond in a sinkhole.</summary>
        public const int NoPond = int.MinValue;

        /// <summary>How far a swallow hole reaches up its stream's bed, as a multiple of its radius: the stream has cut its bed down towards it.</summary>
        public const double UpstreamStretch = 1.9;

        /// <summary>Radius of the smallest swallow holes, in blocks.</summary>
        public const double NarrowestSwallow = 44;

        /// <summary>Radius of the largest swallow holes, in blocks.</summary>
        public const double WidestSwallow = 62;

        private const int MaxSites = 200000;
        private const int BucketBlocks = 256;

        /// <summary>Share by which a sinkhole's outline swings in and out of its circle.</summary>
        private const double RimWobble = 0.3;

        private readonly int seed;
        private readonly double scale;
        private readonly Bedrock bedrock;
        private readonly Aridity aridity;
        private readonly Func<double, double, double> temperature;
        private readonly IKarstGround ground;
        private readonly ConcurrentDictionary<long, Rock> rocks = new ConcurrentDictionary<long, Rock>();
        private readonly ConcurrentDictionary<long, Site> small = new ConcurrentDictionary<long, Site>();
        private readonly ConcurrentDictionary<long, Site> wide = new ConcurrentDictionary<long, Site>();
        private readonly ConcurrentDictionary<long, Retried<TileStreams>> streams = new ConcurrentDictionary<long, Retried<TileStreams>>();

        /// <param name="seed">World seed.</param>
        /// <param name="bedrock">The world's rock: says where limestone lies.</param>
        /// <param name="aridity">How dry the land is, or null for moist everywhere.</param>
        /// <param name="temperature">Mean temperature at sea level at a block position, in °C.</param>
        /// <param name="verticalScale">World height / 256: towers are taller in taller worlds, as the land is.</param>
        /// <param name="ground">The land the karst is laid on.</param>
        public Karst(int seed, Bedrock bedrock, Aridity aridity, Func<double, double, double> temperature, double verticalScale, IKarstGround ground)
        {
            this.seed = seed;
            this.bedrock = bedrock ?? throw new ArgumentNullException(nameof(bedrock));
            this.aridity = aridity;
            this.temperature = temperature ?? throw new ArgumentNullException(nameof(temperature));
            this.ground = ground ?? throw new ArgumentNullException(nameof(ground));
            scale = verticalScale <= 0 ? 1 : verticalScale;
        }

        /// <summary>What the karst needs to know of the land it is laid on. Every member may be called from any thread.</summary>
        public interface IKarstGround
        {
            /// <summary>
            /// The land's height at a block position, in world blocks above the sea's surface (below it under the sea), and
            /// whether a lake, fjord or closed basin lies there.
            /// </summary>
            (double Height, bool Wet) Look(double x, double z);

            /// <summary>
            /// Distance to the nearest stream in blocks and its basin in km², whether something else shapes the land there
            /// (a volcano, or a scarp's face within <paramref name="reach"/> blocks), and the thickness of the ice-age ice.
            /// </summary>
            (double StreamDistance, double StreamAreaKm2, bool Taken, double Ice) Survey(double x, double z, double reach);

            /// <summary>The streams that vanish in a tile of the land (see <see cref="SinkingStreams"/>).</summary>
            List<Swallow> SwallowsIn(int tileX, int tileZ, Karst karst);
        }

        /// <summary>The karst landform a column is part of.</summary>
        public enum Kind : byte
        {
            None,
            Sinkhole,

            /// <summary>A wide shallow hollow of many sinkholes run together.</summary>
            Hollow,
            Tower,
            SwallowHole,
        }

        /// <summary>What the karst does to a column.</summary>
        public struct Column
        {
            /// <summary>Blocks the ground is raised by (a tower), or lowered where negative (a sinkhole).</summary>
            public double Raise;

            /// <summary>Top water block of a sinkhole's pond, in blocks above the sea's surface, or <see cref="NoPond"/>.</summary>
            public int Pond;

            /// <summary>The landform the column is part of.</summary>
            public Kind Kind;

            /// <summary>How deep, in blocks from the land's own surface, the rock is limestone (0 where it is not).</summary>
            public int RockDepth;
        }

        /// <summary>A stream that falls into a swallow hole and comes back up at a spring, in block positions.</summary>
        public sealed class Swallow
        {
            /// <summary>Middle of the swallow hole, on the stream's bed.</summary>
            public double X { get; init; }

            public double Z { get; init; }

            /// <summary>Unit vector down the valley.</summary>
            public double DownX { get; init; }

            public double DownZ { get; init; }

            /// <summary>Radius of the hole, in blocks (farther up the stream's bed, see <see cref="UpstreamStretch"/>).</summary>
            public double Radius { get; init; }

            /// <summary>Depth of the hole below the valley's floor, in blocks.</summary>
            public double Depth { get; init; }

            /// <summary>Where the water comes back up.</summary>
            public double SpringX { get; init; }

            public double SpringZ { get; init; }

            /// <summary>Basin of the stream at the hole, in km².</summary>
            public double AreaKm2 { get; init; }

            /// <summary>The stream's valley as points in order, from its upper end down through the hole to the spring.</summary>
            public IReadOnlyList<(double X, double Z)> Valley { get; init; }

            /// <summary>
            /// How deep the hole is at a block position, in blocks: a bowl whose wall is steep across the end of the
            /// stream's valley and slopes gently on the side the stream comes from.
            /// </summary>
            public double DepthAt(double x, double z)
            {
                double dx = x - X;
                double dz = z - Z;
                double along = dx * DownX + dz * DownZ;
                double across = dz * DownX - dx * DownZ;
                if (along < 0)
                {
                    along /= UpstreamStretch;
                }

                double from = Math.Sqrt(along * along + across * across);
                double q = from / Radius;
                if (q >= 1)
                {
                    return 0;
                }

                double facing = from < 1e-6 ? 0.5 : 0.5 + 0.5 * along / from;
                double wall = 1 - Smooth((q - 0.4) / 0.55);
                double slope = 1 - Smooth(q);
                return Depth * (slope + (wall - slope) * facing);
            }
        }

        /// <summary>One sinkhole, hollow or tower.</summary>
        private sealed class Site
        {
            /// <summary>Stands for squares with none.</summary>
            public static readonly Site None = new Site();

            public Kind Kind;
            public double X;
            public double Z;
            public double Radius;

            /// <summary>Height of a tower, or depth of a sinkhole, in blocks.</summary>
            public double Size;

            /// <summary>How sheer the sides are: the power of a tower's profile, or 1 for a sinkhole with a rocky rim.</summary>
            public double Sheer;
            public int Pond = NoPond;

            /// <summary>Direction of the long axis, as a unit vector, and the short axis as a share of the long one.</summary>
            public double LongX = 1;
            public double LongZ;
            public double Narrow = 1;
        }

        private readonly struct Rock
        {
            public Rock(float limestone, float warmth)
            {
                Limestone = limestone;
                Warmth = warmth;
            }

            public float Limestone { get; }

            public float Warmth { get; }
        }

        /// <summary>A tile's sinking streams, and those reaching into each <see cref="BucketBlocks"/> square, by square.</summary>
        private sealed class TileStreams
        {
            public List<Swallow> All;
            public Dictionary<long, List<Swallow>> Near;
        }

        /// <summary>
        /// How much of the ground at a block position is limestone that rain has worked on, 0 to 1: where the rock is
        /// limestone and the climate is not dry.
        /// </summary>
        public double LimestoneAt(double x, double z)
        {
            return Read(x, z).Limestone;
        }

        /// <summary>What the karst does to a block column.</summary>
        /// <param name="scattered">
        /// Whether sinkholes and towers are included. Rivers are planned without them, as without the waves' shores: they
        /// keep off streams, and would only make the coarse planning grid stumble. Swallow holes, where rivers end, are
        /// always included.
        /// </param>
        public Column At(double x, double z, bool scattered)
        {
            var result = new Column { Pond = NoPond };
            Rock rock = Read(x, z);
            if (rock.Limestone <= 0.02)
            {
                return result;
            }

            if (rock.Limestone > RockShare)
            {
                result.RockDepth = (int)Math.Ceiling(RockReach * Smooth((rock.Limestone - RockShare) / 0.25));
            }

            double depth = 0;
            foreach (Swallow swallow in SwallowsNear(x, z))
            {
                double here = swallow.DepthAt(x, z);
                if (here > depth)
                {
                    depth = here;
                    result.Kind = Kind.SwallowHole;
                }
            }

            if (!scattered || depth > 0)
            {
                result.Raise = -depth;
                return result;
            }

            double raise = 0;
            Around(x, z, WideCell, wide, true, ref depth, ref raise, ref result);
            Around(x, z, SmallCell, small, false, ref depth, ref raise, ref result);
            result.Raise = raise - depth;
            if (raise > 0)
            {
                result.Pond = NoPond;
            }

            return result;
        }

        /// <summary>The streams that vanish underground with their swallow hole in a block rectangle.</summary>
        public List<Swallow> SwallowsWithin(double minX, double minZ, double maxX, double maxZ)
        {
            const int Span = LandscapeWorld.TileCell * LandscapeWorld.TileCore;
            var found = new List<Swallow>();
            for (int tz = (int)Math.Floor(minZ / Span); tz <= (int)Math.Floor(maxZ / Span); tz++)
            {
                for (int tx = (int)Math.Floor(minX / Span); tx <= (int)Math.Floor(maxX / Span); tx++)
                {
                    foreach (Swallow swallow in TileAt(tx, tz).All)
                    {
                        if (swallow.X >= minX && swallow.X <= maxX && swallow.Z >= minZ && swallow.Z <= maxZ)
                        {
                            found.Add(swallow);
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// The nearest sinkhole (hollows count) or tower to a block position, by its middle, within a distance, or null.
        /// </summary>
        public (double X, double Z, double Radius, double Size)? Nearest(Kind kind, double x, double z, double within)
        {
            Site best = null;
            double bestDistance = within;
            void Search(int cell, ConcurrentDictionary<long, Site> sites, bool isWide)
            {
                int reach = (int)Math.Ceiling(within / cell);
                int cx = (int)Math.Floor(x / cell);
                int cz = (int)Math.Floor(z / cell);
                for (int ring = 0; ring <= reach && (ring - 1) * cell < bestDistance; ring++)
                {
                    for (int dz = -ring; dz <= ring; dz++)
                    {
                        int step = Math.Abs(dz) == ring ? 1 : 2 * ring;
                        for (int dx = -ring; dx <= ring; dx += Math.Max(1, step))
                        {
                            Site site = SiteAt(cx + dx, cz + dz, cell, sites, isWide);
                            bool fits = site.Kind == kind || (kind == Kind.Sinkhole && site.Kind == Kind.Hollow);
                            double distance = Math.Sqrt((site.X - x) * (site.X - x) + (site.Z - z) * (site.Z - z));
                            if (fits && distance < bestDistance)
                            {
                                best = site;
                                bestDistance = distance;
                            }
                        }
                    }
                }
            }

            Search(SmallCell, small, false);
            if (kind != Kind.Tower)
            {
                Search(WideCell, wide, true);
            }

            return best == null ? null : (best.X, best.Z, best.Radius, best.Size);
        }

        private void Around(double x, double z, int cell, ConcurrentDictionary<long, Site> sites, bool isWide, ref double depth, ref double raise, ref Column result)
        {
            int cx = (int)Math.Floor(x / cell);
            int cz = (int)Math.Floor(z / cell);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Site site = SiteAt(cx + dx, cz + dz, cell, sites, isWide);
                    if (site.Kind == Kind.None)
                    {
                        continue;
                    }

                    double ox = x - site.X;
                    double oz = z - site.Z;
                    double reach = site.Radius * (1 + RimWobble);
                    double square = ox * ox + oz * oz;
                    if (square >= reach * reach)
                    {
                        continue;
                    }

                    // Outlines are drawn out along one axis and wander, so none is a true circle.
                    double along = ox * site.LongX + oz * site.LongZ;
                    double across = (oz * site.LongX - ox * site.LongZ) / site.Narrow;
                    double q = Math.Sqrt(along * along + across * across) / (site.Radius * (1 + 2 * RimWobble * (ValueNoise.Sample(seed + 1621, x, z, 1.1 * site.Radius) - 0.5)));
                    if (q >= 1)
                    {
                        continue;
                    }

                    if (site.Kind == Kind.Tower)
                    {
                        double height = site.Size * Math.Pow(1 - Math.Pow(q, site.Sheer), 0.75);
                        height += Math.Min(1, height / 8) * 4 * (ValueNoise.Sample(seed + 1623, x, z, 9) - 0.5);
                        if (height > raise)
                        {
                            raise = height;
                            result.Kind = Kind.Tower;
                        }

                        continue;
                    }

                    double share = site.Sheer > 0 ? 1 - Smooth((q - 0.4) / 0.55) : 1 - Smooth(q);
                    double here = site.Size * share;
                    if (here > depth)
                    {
                        depth = here;
                        if (result.Kind != Kind.Tower)
                        {
                            result.Kind = site.Kind;
                        }
                    }

                    if (site.Pond != NoPond)
                    {
                        result.Pond = Math.Max(result.Pond, site.Pond);
                    }
                }
            }
        }

        private Site SiteAt(int cx, int cz, int cell, ConcurrentDictionary<long, Site> sites, bool isWide)
        {
            long key = CellKey.Of(cx, cz);
            if (sites.TryGetValue(key, out Site site))
            {
                return site;
            }

            if (sites.Count > MaxSites)
            {
                sites.Clear();
            }

            Site placed = Place(cx, cz, cell, isWide);
            if (placed.Kind != Kind.None)
            {
                double angle = Math.PI * ValueNoise.Hash(seed + 1607, cx, cz);
                placed.LongX = Math.Cos(angle);
                placed.LongZ = Math.Sin(angle);
                placed.Narrow = 0.6 + 0.4 * ValueNoise.Hash(seed + 1609, cx, cz);
            }

            return sites.GetOrAdd(key, placed);
        }

        /// <summary>The sinkhole, hollow or tower of one square, or <see cref="Site.None"/>.</summary>
        private Site Place(int cx, int cz, int cell, bool isWide)
        {
            int salt = seed + (isWide ? 1650 : 1630);
            double x = (cx + 0.2 + 0.6 * ValueNoise.Hash(salt, cx, cz)) * cell;
            double z = (cz + 0.2 + 0.6 * ValueNoise.Hash(salt + 1, cx, cz)) * cell;
            Rock rock = Read(x, z);
            if (rock.Limestone < 0.1)
            {
                return Site.None;
            }

            // Towers crowd together in some stretches of warm country; elsewhere there, and in cooler climates, sinkholes.
            double towers = rock.Warmth <= 0 ? 0 : rock.Limestone * rock.Warmth * Smooth((ValueNoise.Sample(seed + 1603, x, z, 3500) - 0.42) / 0.12);
            double pick = ValueNoise.Hash(salt + 2, cx, cz);
            double size = ValueNoise.Hash(salt + 3, cx, cz);
            double form = ValueNoise.Hash(salt + 4, cx, cz);
            if (!isWide && pick < 0.8 * towers)
            {
                return PlaceTower(x, z, size, form);
            }

            double holes = isWide
                ? 0.25 * rock.Limestone
                : 0.65 * rock.Limestone * (1 - 0.7 * towers) * Smooth((ValueNoise.Sample(seed + 1605, x, z, 800) - 0.4) / 0.25);
            if (1 - pick >= holes)
            {
                return Site.None;
            }

            double radius = isWide ? 65 + 65 * size : 11 + 32 * size * size;
            double depth = isWide ? 7 + 13 * form : Math.Clamp(radius * (0.3 + 0.25 * form), 4, 16);
            return PlaceSinkhole(x, z, radius, depth, isWide, ValueNoise.Hash(salt + 5, cx, cz), ValueNoise.Hash(salt + 6, cx, cz));
        }

        private Site PlaceTower(double x, double z, double size, double form)
        {
            double radius = 14 + 25 * size;
            if (!Clear(x, z, radius, out double middle, out double low, out double high, out double ice) || low < -TowerSeaDepth || high - low > radius || ice > 0)
            {
                return Site.None;
            }

            // Steep towers on low plains and in the sea; on higher ground they stand as rounder cones.
            double upland = Smooth((middle / scale - 25) / 30);
            double height = scale * (13 + 27 * form) * (0.6 + 0.4 * size) * (1 - 0.35 * upland) + Math.Max(0, -middle);
            return new Site { Kind = Kind.Tower, X = x, Z = z, Radius = radius, Size = height, Sheer = 5 - 2.8 * upland };
        }

        private Site PlaceSinkhole(double x, double z, double radius, double depth, bool isWide, double sheer, double wet)
        {
            if (!Clear(x, z, radius, out double middle, out double low, out double high, out _) || low < 3 || high - low > (isWide ? 0.9 : 1.2) * depth)
            {
                return Site.None;
            }

            // Floors may reach the ground water at the sea's level, but not far below it.
            depth = Math.Min(depth, middle + 6);
            var site = new Site { Kind = isWide ? Kind.Hollow : Kind.Sinkhole, X = x, Z = z, Radius = radius, Size = depth, Sheer = !isWide && sheer < 0.2 ? 1 : 0 };
            if (wet < 0.3 && depth >= 6)
            {
                // The water stays well under the lowest part of the rim.
                double level = Math.Floor(Math.Min(low - 3, middle - 0.6 * depth));
                if (level > middle - depth + 1.5 && level > 0)
                {
                    site.Pond = (int)level;
                }
            }

            return site;
        }

        /// <summary>Whether nothing else shapes the land in and around a circle, and the land's height in its middle and at its lowest and highest.</summary>
        private bool Clear(double x, double z, double radius, out double middle, out double low, out double high, out double ice)
        {
            (middle, bool wet) = ground.Look(x, z);
            low = middle;
            high = middle;
            ice = 0;
            if (wet)
            {
                return false;
            }

            for (int k = 0; k < 8; k++)
            {
                double angle = k * Math.PI / 4;
                double reach = radius * (1 + RimWobble);
                (double height, bool water) = ground.Look(x + reach * Math.Cos(angle), z + reach * Math.Sin(angle));
                if (water)
                {
                    return false;
                }

                low = Math.Min(low, height);
                high = Math.Max(high, height);
            }

            (double streamDistance, double streamArea, bool taken, double thickness) = ground.Survey(x, z, radius + 24);
            ice = thickness;
            return !taken && (streamArea <= 0 || streamDistance > radius * (1 + RimWobble) + 16 + 6 * Math.Sqrt(streamArea));
        }

        private List<Swallow> SwallowsNear(double x, double z)
        {
            const int Span = LandscapeWorld.TileCell * LandscapeWorld.TileCore;
            TileStreams tile = TileAt((int)Math.Floor(x / Span), (int)Math.Floor(z / Span));
            return tile.Near.TryGetValue(Bucket(x, z), out List<Swallow> near) ? near : NoSwallows;
        }

        private static readonly List<Swallow> NoSwallows = new List<Swallow>();

        private static long Bucket(double x, double z)
        {
            return CellKey.Of((int)Math.Floor(x / BucketBlocks), (int)Math.Floor(z / BucketBlocks));
        }

        private TileStreams TileAt(int tileX, int tileZ)
        {
            long key = CellKey.Of(tileX, tileZ);
            if (streams.TryGetValue(key, out Retried<TileStreams> entry))
            {
                return entry.Value;
            }

            return streams.GetOrAdd(key, NewStreams(tileX, tileZ)).Value;
        }

        /// <summary>Apart from the look-up, which makes nothing when the tile is there.</summary>
        private Retried<TileStreams> NewStreams(int tileX, int tileZ)
        {
            return new Retried<TileStreams>(() =>
            {
                var tile = new TileStreams { All = ground.SwallowsIn(tileX, tileZ, this), Near = new Dictionary<long, List<Swallow>>() };
                foreach (Swallow swallow in tile.All)
                {
                    double reach = swallow.Radius * UpstreamStretch;
                    for (double bz = Math.Floor((swallow.Z - reach) / BucketBlocks); bz <= Math.Floor((swallow.Z + reach) / BucketBlocks); bz++)
                    {
                        for (double bx = Math.Floor((swallow.X - reach) / BucketBlocks); bx <= Math.Floor((swallow.X + reach) / BucketBlocks); bx++)
                        {
                            long bucket = Bucket(bx * BucketBlocks, bz * BucketBlocks);
                            if (!tile.Near.TryGetValue(bucket, out List<Swallow> list))
                            {
                                tile.Near[bucket] = list = new List<Swallow>();
                            }

                            list.Add(swallow);
                        }
                    }
                }

                return tile;
            });
        }

        private Rock Read(double x, double z)
        {
            double fx = x / RockCell;
            double fz = z / RockCell;
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            Rock a = RockAt(x0, z0);
            Rock b = RockAt(x0 + 1, z0);
            Rock c = RockAt(x0, z0 + 1);
            Rock d = RockAt(x0 + 1, z0 + 1);
            double Mix(float va, float vb, float vc, float vd)
            {
                return (va * (1 - tx) + vb * tx) * (1 - tz) + (vc * (1 - tx) + vd * tx) * tz;
            }

            return new Rock((float)Mix(a.Limestone, b.Limestone, c.Limestone, d.Limestone), (float)Mix(a.Warmth, b.Warmth, c.Warmth, d.Warmth));
        }

        private Rock RockAt(int cx, int cz)
        {
            long key = CellKey.Of(cx, cz);
            if (rocks.TryGetValue(key, out Rock rock))
            {
                return rock;
            }

            double x = (double)cx * RockCell;
            double z = (double)cz * RockCell;

            // Old shelves and platforms: large patches of the layered rock are limestone, the rest sandstone and shale.
            double patch = Smooth((ValueNoise.Sample(seed + 1601, x, z, 9000) - 0.53) / 0.12);
            double limestone = patch <= 0 ? 0 : Smooth((patch * bedrock.ShelfRockAt(x, z) - 0.15) / 0.35);
            double warmth = 0;
            if (limestone > 0)
            {
                limestone *= 1 - Smooth(((aridity?.DrynessAt(x, z) ?? 0) - 0.25) / 0.35);
                warmth = Smooth((temperature(x, z) - TowerTemperature) / TowerWarmth);
            }

            return rocks.GetOrAdd(key, new Rock((float)limestone, (float)warmth));
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
