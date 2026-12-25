using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// The small hills the ice-age ice left on the ground it flowed over, laid on top of the land block by block:
    /// <list type="bullet">
    /// <item>Drumlins: smooth, egg-shaped hills of till, streamlined by the ice flowing over them, a few hundred blocks
    /// long and a third as wide, with the blunt end facing the way the ice came from. They come in swarms (drumlin
    /// fields) on fairly level ground that lay under thick ice.</item>
    /// <item>Eskers: long, narrow, winding ridges of sand and gravel, laid by meltwater rivers running in tunnels under
    /// the ice, so they run roughly the way the ice flowed, downhill on its surface, and end where the ice ended. Their
    /// crests rise and fall in beads.</item>
    /// </list>
    /// Both are read from where the ice lay and how thick it was (<see cref="LandscapeWorld.IceAt"/>): the ice flowed
    /// down its own surface (the ground plus the ice), which sets the drumlins' direction and the eskers' course.
    /// </summary>
    /// <remarks>
    /// Drumlin sizes (typically 250-1000 m long, elongation 2-4, 5-50 m high) and their field setting: Clark et al.
    /// (2009), "Size and shape characteristics of drumlins", Quaternary Science Reviews 28, 677-692. Eskers following the
    /// ice's surface slope (subglacial water flows down the hydraulic potential, set mostly by the ice surface) and their
    /// beaded crests: Shreve (1985), GSA Bulletin 96(5), 639-646; Storrar et al. (2014), Quaternary Science Reviews 105,
    /// 1-25. Sizes are shrunk to the game's scale and tuned on previews.
    /// </remarks>
    public sealed class GlacialDeposits
    {
        /// <summary>What a column's deposit is part of.</summary>
        public enum Kind
        {
            None,
            Drumlin,
            Esker,
        }

        /// <summary>A column's deposit: how much it raises the ground, in blocks of a world 256 high, and what it is.</summary>
        public struct Column
        {
            public double Raise;
            public Kind Kind;
        }

        /// <summary>The ice's thickness and the ground's height at a block position, both in simulated blocks.</summary>
        public delegate (double Ice, double Ground) Sampler(double x, double z);

        /// <summary>Side of the squares drumlins are placed in, in blocks.</summary>
        public const int DrumlinPatch = 1024;

        /// <summary>Spacing of drumlins along and across the ice's flow, in blocks.</summary>
        public const double DrumlinSpacingAlong = 520;

        /// <summary>Distance from one drumlin to the next across the ice's flow, in blocks, before each is moved a little.</summary>
        public const double DrumlinSpacingAcross = 210;

        /// <summary>Least ice thickness, in simulated blocks, over a drumlin.</summary>
        public const double DrumlinIce = 4;

        /// <summary>Steepest ground, in simulated blocks per block, a drumlin stands on.</summary>
        public const double DrumlinSlope = 0.035;

        /// <summary>Wavelength, in blocks, of the noise that gathers drumlins into fields.</summary>
        public const double FieldWavelength = 5000;

        /// <summary>Side of the squares eskers start in, in blocks; at most one each.</summary>
        public const int EskerPatch = 2048;

        /// <summary>Least ice thickness, in simulated blocks, where an esker starts.</summary>
        public const double EskerIce = 3;

        /// <summary>Chance that a square under the ice has an esker.</summary>
        public const double EskerChance = 0.55;

        /// <summary>Length of one step of an esker's course, in blocks.</summary>
        public const double EskerStep = 24;

        /// <summary>Longest and shortest esker, in blocks (shorter ones are left out).</summary>
        public const double EskerLongest = 1950;

        /// <summary>Least length of an esker, in blocks; shorter ones are left out.</summary>
        public const double EskerShortest = 360;

        /// <summary>Spots tried for an esker's start in each square.</summary>
        private const int EskerTries = 10;

        private const int CacheLimit = 6000;

        private readonly int seed;
        private readonly Sampler sample;
        private readonly double verticalScale;
        private readonly ConcurrentDictionary<long, Drumlin[]> drumlins = new ConcurrentDictionary<long, Drumlin[]>();
        private readonly ConcurrentDictionary<long, Esker> eskers = new ConcurrentDictionary<long, Esker>();

        /// <param name="seed">World seed.</param>
        /// <param name="sample">The ice and the ground at a block position; must be safe to call from several threads.</param>
        /// <param name="verticalScale">World height / 256: deposits stand this many times taller than on a world 256 high.</param>
        public GlacialDeposits(int seed, Sampler sample, double verticalScale = 1)
        {
            this.seed = seed;
            this.sample = sample ?? throw new ArgumentNullException(nameof(sample));
            this.verticalScale = verticalScale <= 0 ? 1 : verticalScale;
        }

        /// <summary>The drumlin or esker at a block position, if any, and how many world blocks it raises the ground.</summary>
        public Column At(double x, double z)
        {
            var result = new Column();
            int px = (int)Math.Floor(x / DrumlinPatch);
            int pz = (int)Math.Floor(z / DrumlinPatch);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    foreach (Drumlin d in DrumlinsIn(px + dx, pz + dz))
                    {
                        double h = d.HeightAt(x, z);
                        if (h > result.Raise)
                        {
                            result.Raise = h;
                            result.Kind = Kind.Drumlin;
                        }
                    }
                }
            }

            px = (int)Math.Floor(x / EskerPatch);
            pz = (int)Math.Floor(z / EskerPatch);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Esker e = EskerIn(px + dx, pz + dz);
                    if (e == null)
                    {
                        continue;
                    }

                    double h = e.HeightAt(x, z);
                    if (h > result.Raise)
                    {
                        result.Raise = h;
                        result.Kind = Kind.Esker;
                    }
                }
            }

            result.Raise *= verticalScale;
            return result;
        }

        /// <summary>The direction the ice flowed at a block position (a unit vector down its surface), or null where its surface is flat or there was none.</summary>
        public (double X, double Z)? FlowAt(double x, double z, double reach = 128)
        {
            (double ice, double ground) = sample(x, z);
            if (ice <= 0)
            {
                return null;
            }

            double Surface(double sx, double sz)
            {
                (double i, double g) = sample(sx, sz);
                return i + Math.Max(0, g);
            }

            double gx = Surface(x + reach, z) - Surface(x - reach, z);
            double gz = Surface(x, z + reach) - Surface(x, z - reach);
            double length = Math.Sqrt(gx * gx + gz * gz);
            if (length < 1e-3)
            {
                return null;
            }

            return (-gx / length, -gz / length);
        }

        private static long Key(int px, int pz)
        {
            return CellKey.Of(px, pz);
        }

        private Drumlin[] DrumlinsIn(int px, int pz)
        {
            long key = Key(px, pz);
            if (drumlins.TryGetValue(key, out Drumlin[] found))
            {
                return found;
            }

            if (drumlins.Count > CacheLimit)
            {
                drumlins.Clear();
            }

            return drumlins.GetOrAdd(key, PlaceDrumlins(px, pz));
        }

        private Esker EskerIn(int px, int pz)
        {
            long key = Key(px, pz);
            if (eskers.TryGetValue(key, out Esker found))
            {
                return found;
            }

            if (eskers.Count > CacheLimit)
            {
                eskers.Clear();
            }

            return eskers.GetOrAdd(key, TraceEsker(px, pz));
        }

        /// <summary>
        /// The drumlins whose middles lie in one square: on a lattice turned to the ice's flow at the square's middle, each
        /// spot jittered and kept where the ice was thick over fairly level ground inside a field.
        /// </summary>
        private Drumlin[] PlaceDrumlins(int px, int pz)
        {
            double x0 = (double)px * DrumlinPatch;
            double z0 = (double)pz * DrumlinPatch;
            double cx = x0 + DrumlinPatch / 2.0;
            double cz = z0 + DrumlinPatch / 2.0;

            // Fields: drumlins come in swarms, with wide stretches of ice-worn ground between them.
            double field = ValueNoise.Sample(seed + 1501, cx, cz, FieldWavelength);
            if (field < 0.42)
            {
                return Array.Empty<Drumlin>();
            }

            (double ice, _) = sample(cx, cz);
            if (ice < DrumlinIce * 0.5)
            {
                return Array.Empty<Drumlin>();
            }

            (double X, double Z)? flow = FlowAt(cx, cz, 256);
            if (flow == null)
            {
                return Array.Empty<Drumlin>();
            }

            (double ux, double uz) = flow.Value;
            double vx = -uz;
            double vz = ux;
            var list = new List<Drumlin>();
            double reach = DrumlinPatch * 0.75;
            int alongCount = (int)Math.Ceiling(reach / DrumlinSpacingAlong);
            int acrossCount = (int)Math.Ceiling(reach / DrumlinSpacingAcross);
            for (int a = -alongCount; a <= alongCount; a++)
            {
                for (int b = -acrossCount; b <= acrossCount; b++)
                {
                    // Rows are staggered, as drumlins in a field are.
                    double along = (a + 0.5 * (b & 1)) * DrumlinSpacingAlong;
                    double across = b * DrumlinSpacingAcross;
                    int hx = px * 64 + a * 8 + 1000;
                    int hz = pz * 64 + b + 1000;
                    along += (ValueNoise.Hash(seed + 1502, hx, hz) - 0.5) * 0.5 * DrumlinSpacingAlong;
                    across += (ValueNoise.Hash(seed + 1503, hx, hz) - 0.5) * 0.6 * DrumlinSpacingAcross;
                    double dx = cx + ux * along + vx * across;
                    double dz = cz + uz * along + vz * across;
                    if (dx < x0 || dz < z0 || dx >= x0 + DrumlinPatch || dz >= z0 + DrumlinPatch)
                    {
                        continue;
                    }

                    if (ValueNoise.Hash(seed + 1504, hx, hz) > 0.3 + 0.9 * (field - 0.42) / 0.3)
                    {
                        continue;
                    }

                    (double i, double g) = sample(dx, dz);
                    if (i < DrumlinIce || g < 1.5)
                    {
                        continue;
                    }

                    (_, double ge) = sample(dx + 96, dz);
                    (_, double gs) = sample(dx, dz + 96);
                    double slope = Math.Sqrt((ge - g) * (ge - g) + (gs - g) * (gs - g)) / 96;
                    if (slope > DrumlinSlope)
                    {
                        continue;
                    }

                    double size = ValueNoise.Hash(seed + 1505, hx, hz);
                    double length = 260 + 380 * size;
                    double width = length / (2.2 + 1.4 * ValueNoise.Hash(seed + 1506, hx, hz));
                    double height = (2 + 2.5 * size) * Math.Min(1, (i - DrumlinIce + 2) / 4);

                    // A slight turn of each drumlin from the field's direction.
                    double turn = (ValueNoise.Hash(seed + 1507, hx, hz) - 0.5) * 0.25;
                    double cos = Math.Cos(turn);
                    double sin = Math.Sin(turn);
                    list.Add(new Drumlin(dx, dz, ux * cos - uz * sin, ux * sin + uz * cos, length, width, height));
                }
            }

            return list.ToArray();
        }

        /// <summary>
        /// The esker starting in one square, if any: from a spot under thick ice, followed down the ice's surface,
        /// winding, until the ice ends (or the ground meets the sea) or it reaches its longest.
        /// </summary>
        private Esker TraceEsker(int px, int pz)
        {
            if (ValueNoise.Hash(seed + 1511, px, pz) > EskerChance)
            {
                return null;
            }

            // The start: the spot under the thickest ice of a few tried across the square (meltwater gathers under thick ice).
            double x = 0;
            double z = 0;
            double ice = 0;
            double ground = 0;
            for (int k = 0; k < EskerTries; k++)
            {
                double tx = (px + 0.15 + 0.7 * ValueNoise.Hash(seed + 1512 + 2 * k, px, pz)) * EskerPatch;
                double tz = (pz + 0.15 + 0.7 * ValueNoise.Hash(seed + 1513 + 2 * k, px, pz)) * EskerPatch;
                (double ti, double tg) = sample(tx, tz);
                if (tg >= 1 && ti > ice)
                {
                    (x, z, ice, ground) = (tx, tz, ti, tg);
                }
            }

            if (ice < EskerIce)
            {
                return null;
            }

            double wavelength = 450 + 450 * ValueNoise.Hash(seed + 1514, px, pz);
            double phase = 2 * Math.PI * ValueNoise.Hash(seed + 1515, px, pz);
            var points = new List<(double X, double Z)> { (x, z) };
            double travelled = 0;
            (double X, double Z)? heading = null;
            while (travelled < EskerLongest)
            {
                (double X, double Z)? flow = FlowAt(x, z);
                if (flow == null)
                {
                    break;
                }

                // Follow the flow, smoothed with the last heading, swinging from side to side.
                (double fx, double fz) = flow.Value;
                if (heading != null)
                {
                    fx = 0.6 * fx + 0.4 * heading.Value.X;
                    fz = 0.6 * fz + 0.4 * heading.Value.Z;
                    double l = Math.Sqrt(fx * fx + fz * fz);
                    if (l < 1e-6)
                    {
                        break;
                    }

                    fx /= l;
                    fz /= l;
                }

                heading = (fx, fz);
                double swing = 0.5 * Math.Sin(2 * Math.PI * travelled / wavelength + phase);
                double sx = fx * Math.Cos(swing) - fz * Math.Sin(swing);
                double sz = fx * Math.Sin(swing) + fz * Math.Cos(swing);
                x += sx * EskerStep;
                z += sz * EskerStep;
                travelled += EskerStep;
                points.Add((x, z));
                (ice, ground) = sample(x, z);
                if (ice < 0.5 || ground < 0.5)
                {
                    break;
                }
            }

            if (travelled < EskerShortest)
            {
                return null;
            }

            double halfWidth = 9 + 6 * ValueNoise.Hash(seed + 1516, px, pz);
            double height = 2.2 + 1.8 * ValueNoise.Hash(seed + 1517, px, pz);
            double beads = 150 + 120 * ValueNoise.Hash(seed + 1518, px, pz);
            return new Esker(points.ToArray(), halfWidth, height, beads);
        }

        /// <summary>One drumlin: an egg shape along the ice's flow, blunt end up-ice.</summary>
        private sealed class Drumlin
        {
            private readonly double x;
            private readonly double z;
            private readonly double ux;
            private readonly double uz;
            private readonly double halfLength;
            private readonly double halfWidth;
            private readonly double height;
            private readonly double reach2;

            public Drumlin(double x, double z, double ux, double uz, double length, double width, double height)
            {
                this.x = x;
                this.z = z;
                this.ux = ux;
                this.uz = uz;
                halfLength = length / 2;
                halfWidth = width / 2;
                this.height = height;
                reach2 = halfLength * halfLength * 1.3 * 1.3;
            }

            public double HeightAt(double px, double pz)
            {
                double dx = px - x;
                double dz = pz - z;
                if (dx * dx + dz * dz > reach2)
                {
                    return 0;
                }

                double along = dx * ux + dz * uz;
                double across = -dx * uz + dz * ux;

                // Up-ice (along < 0) the end is blunt and short; down-ice it tapers longer.
                double a = along < 0 ? along / (0.8 * halfLength) : along / (1.25 * halfLength);
                double b = across / (halfWidth * (along < 0 ? 1 : 1 - 0.35 * Math.Min(1, a)));
                double r2 = a * a + b * b;
                if (r2 >= 1)
                {
                    return 0;
                }

                double t = 1 - r2;
                return height * t * Math.Sqrt(t);
            }
        }

        /// <summary>One esker: a winding ridge along a line of points, its crest rising and falling in beads, tapering at both ends.</summary>
        private sealed class Esker
        {
            private readonly (double X, double Z)[] points;
            private readonly double halfWidth;
            private readonly double height;
            private readonly double beads;
            private readonly double minX;
            private readonly double minZ;
            private readonly double maxX;
            private readonly double maxZ;
            private readonly double length;

            public Esker((double X, double Z)[] points, double halfWidth, double height, double beads)
            {
                this.points = points;
                this.halfWidth = halfWidth;
                this.height = height;
                this.beads = beads;
                minX = minZ = double.MaxValue;
                maxX = maxZ = double.MinValue;
                foreach ((double px, double pz) in points)
                {
                    minX = Math.Min(minX, px - halfWidth);
                    minZ = Math.Min(minZ, pz - halfWidth);
                    maxX = Math.Max(maxX, px + halfWidth);
                    maxZ = Math.Max(maxZ, pz + halfWidth);
                }

                length = (points.Length - 1) * EskerStep;
            }

            public double HeightAt(double px, double pz)
            {
                if (px < minX || pz < minZ || px > maxX || pz > maxZ)
                {
                    return 0;
                }

                double best = halfWidth * halfWidth;
                double at = -1;
                for (int k = 0; k + 1 < points.Length; k++)
                {
                    (double ax, double az) = points[k];
                    (double bx, double bz) = points[k + 1];
                    double sx = bx - ax;
                    double sz = bz - az;
                    double l2 = sx * sx + sz * sz;
                    double t = l2 > 0 ? Math.Clamp(((px - ax) * sx + (pz - az) * sz) / l2, 0, 1) : 0;
                    double dx = ax + t * sx - px;
                    double dz = az + t * sz - pz;
                    double d2 = dx * dx + dz * dz;
                    if (d2 < best)
                    {
                        best = d2;
                        at = (k + t) * EskerStep;
                    }
                }

                if (at < 0)
                {
                    return 0;
                }

                double ends = Math.Min(1, Math.Min(at, length - at) / 120);
                double crest = height * (0.75 + 0.25 * Math.Sin(2 * Math.PI * at / beads)) * (ends * ends * (3 - 2 * ends));
                double across = 1 - best / (halfWidth * halfWidth);
                return crest * Math.Pow(across, 1.2);
            }
        }
    }
}
