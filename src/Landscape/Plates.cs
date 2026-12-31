using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Where the land rises, from seeded crustal plates: the world is split into plates (Voronoi cells around jittered
    /// points on a coarse grid), each drifting its own way. Where two plates push into each other a belt of fast
    /// uplift builds a mountain range along their boundary; where they pull apart the boundary sags into a basin. Each
    /// plate also has its own slow background rise, so some interiors stand as uplands and others stay low. A pure
    /// function of position and seed, so every tile and thread agrees.
    /// </summary>
    /// <remarks>
    /// The plate picture follows the standard account of mountain belts at convergent plate boundaries and basins at
    /// divergent ones (e.g. Burbank and Anderson, "Tectonic Geomorphology", 2nd ed., 2012, ch. 1). Plate size and belt
    /// width are scaled down from Earth's (plates thousands of km across) to game distances; those numbers are not from
    /// the source.
    /// </remarks>
    public sealed class Plates
    {
        /// <summary>Spacing of plate centres, in blocks, at landform scale 1. Not in a source; gives a range every few days' walk.</summary>
        public const double PlateSpacing = 24000;

        /// <summary>Half-width of a mountain belt, in blocks, at landform scale 1. Not in a source.</summary>
        public const double BeltHalfWidth = 3500;

        /// <summary>How far plate boundaries wander from straight lines, in blocks, at landform scale 1.</summary>
        public const double BoundaryWander = 4000;

        /// <summary>Size of the middle bends on plate boundaries, as a share of <see cref="BoundaryWander"/>. Tuned on previews.</summary>
        private const double SpurWander = 0.35;

        /// <summary>The same for the smallest bends.</summary>
        private const double NotchWander = 0.14;

        /// <summary>Highest relative uplift rate, reached where belts meet. Not in a source.</summary>
        public const double MaxRate = 1.4;

        /// <summary>Uplift rate of the belt between two plates that push together fast, with bold ranges (see <see cref="BoldRatesAt"/>).</summary>
        public const double BoldBelt = 1.25;

        /// <summary>Closing speed at which such a belt rises at about two thirds of that rate; plates close at up to about 2.</summary>
        public const double BoldClosing = 0.5;

        private readonly int seed;
        private readonly double spacing;
        private readonly double beltWidth;
        private readonly double wander;
        private readonly bool rugged;

        /// <param name="seed">World seed.</param>
        /// <param name="landformScale">The world's landform scale: plates, belts and bends grow with it.</param>
        /// <param name="rugged">
        /// Boundaries also bend at smaller sizes (see <see cref="SpurWander"/>). False gives the plates of worlds made
        /// before 0.9.66, whose ranges run nearly straight for ten kilometres and more.
        /// </param>
        public Plates(int seed, double landformScale, bool rugged = false)
        {
            this.rugged = rugged;
            this.seed = seed;
            double scale = Math.Clamp(landformScale, 0.2, 5);
            spacing = PlateSpacing * scale;
            beltWidth = BeltHalfWidth * scale;
            wander = BoundaryWander * scale;
        }

        /// <summary>
        /// Relative uplift rate at a position: 0.15 to 0.6 on plate interiors, up to about 1.3 in the middle of a belt
        /// where plates meet head on, near 0 in rift basins.
        /// </summary>
        public double UpliftAt(double x, double z)
        {
            (double interior, double belts) = RatesAt(x, z, false);

            // Belts that add up where plates meet level off instead of growing without limit.
            return MaxRate * Math.Tanh(Math.Max(0, interior + belts) / MaxRate);
        }

        /// <summary>
        /// The two parts of the uplift rate with bold ranges: the plates' own slow rise, and the belts between plates
        /// (negative in rifts). Any two plates that push together at more than a crawl then build a full range; at the
        /// plain rate only the few that meet head on do, and most boundaries leave no more than a swell. Together they
        /// stay under <see cref="MaxRate"/>.
        /// </summary>
        public (double Interior, double Belts) BoldRatesAt(double x, double z)
        {
            (double interior, double belts) = RatesAt(x, z, true);
            double room = MaxRate - interior;
            return (interior, belts <= 0 ? belts : room * Math.Tanh(belts / room));
        }

        /// <summary>Rate of a belt where two plates push together at a speed, with bold ranges.</summary>
        private static double BoldRate(double closing)
        {
            return BoldBelt * (1 - Math.Exp(-closing / BoldClosing));
        }

        private (double Interior, double Belts) RatesAt(double x, double z, bool bold)
        {
            Span<double> distances = stackalloc double[Neighbours];
            Around(x, z, distances, out int cellX, out int cellZ, out double best);

            // Every pair of nearby plates adds the belt of their shared boundary, weighted by how close the point is to
            // being between exactly those two, and the background rates blend by closeness. All terms change smoothly
            // with the distances, so the rate has no steps where the nearest plate changes (a step leaves a straight
            // cliff across the land); where three plates meet, their belts add into a knot of high ground.
            double reach = beltWidth / 2;
            double rate = 0;
            double weights = 0;
            for (int i = 0; i < 25; i++)
            {
                double near = distances[i] - best;
                if (near > 6 * reach)
                {
                    continue;
                }

                int ix = cellX + (i % 5) - 2;
                int iz = cellZ + (i / 5) - 2;
                double weight = Math.Exp(-near / reach);
                weights += weight;
                rate += weight * Background(ix, iz);
            }

            rate /= weights;
            // Without bold ranges both parts are summed in one go, to the last bit as in worlds made before.
            double belts = bold ? 0 : rate;
            for (int i = 0; i < 25; i++)
            {
                if (distances[i] - best > 6 * reach)
                {
                    continue;
                }

                int ix = cellX + (i % 5) - 2;
                int iz = cellZ + (i / 5) - 2;
                (double ax, double az) = Centre(ix, iz);
                (double vax, double vaz) = Drift(ix, iz);
                for (int j = i + 1; j < 25; j++)
                {
                    double pairNear = distances[i] + distances[j] - 2 * best;
                    if (pairNear > 6 * reach)
                    {
                        continue;
                    }

                    int jx = cellX + (j % 5) - 2;
                    int jz = cellZ + (j / 5) - 2;
                    (double bx, double bz) = Centre(jx, jz);
                    double nx = bx - ax;
                    double nz = bz - az;
                    double length = Math.Sqrt(nx * nx + nz * nz);
                    (double vbx, double vbz) = Drift(jx, jz);

                    // Closing speed across the boundary: positive where the plates push together.
                    double closing = ((vax - vbx) * nx + (vaz - vbz) * nz) / length;
                    double toBoundary = Math.Abs(distances[j] - distances[i]) / 2;
                    double belt = Math.Exp(-(toBoundary / beltWidth) * (toBoundary / beltWidth)) * Math.Exp(-pairNear / reach);
                    belts += (closing > 0 ? bold ? BoldRate(closing) : 0.65 * closing : 0.4 * closing) * belt;
                }
            }

            return (bold ? rate : 0, belts);
        }

        /// <summary>Plate cells looked at around a position: the 5 by 5 block of cells around the one it falls in.</summary>
        internal const int Neighbours = 25;

        /// <summary>Spacing of plate centres at this world's landform scale, in blocks.</summary>
        internal double Spacing => spacing;

        /// <summary>Half-width of a mountain belt at this world's landform scale, in blocks.</summary>
        internal double BeltWidth => beltWidth;

        /// <summary>
        /// The plates around a position: the boundaries are bent first (so ranges and coasts curve), then the distance
        /// from the bent position to each of the <see cref="Neighbours"/> plate centres around it is written, cell
        /// (cellX + k % 5 - 2, cellZ + k / 5 - 2) at index k, with the smallest distance.
        /// </summary>
        internal void Around(double x, double z, Span<double> distances, out int cellX, out int cellZ, out double best)
        {
            // Bend the boundaries so ranges curve and branch instead of running dead straight.
            double wx = x + (ValueNoise.Sample(seed + 11, x, z, wander * 2.5) - 0.5) * 2 * wander;
            double wz = z + (ValueNoise.Sample(seed + 13, x, z, wander * 2.5) - 0.5) * 2 * wander;
            if (rugged)
            {
                // Smaller bends on the large ones, so ranges have spurs and embayments at several sizes, as coasts do.
                double bend = 2 * SpurWander * wander;
                double notch = 2 * NotchWander * wander;
                wx += bend * (ValueNoise.Sample(seed + 111, x, z, wander * 1.1) - 0.5) + notch * (ValueNoise.Sample(seed + 112, x, z, wander * 0.45) - 0.5);
                wz += bend * (ValueNoise.Sample(seed + 113, x, z, wander * 1.1) - 0.5) + notch * (ValueNoise.Sample(seed + 114, x, z, wander * 0.45) - 0.5);
            }

            cellX = (int)Math.Floor(wx / spacing);
            cellZ = (int)Math.Floor(wz / spacing);
            best = double.MaxValue;
            for (int k = 0; k < Neighbours; k++)
            {
                (double px, double pz) = Centre(cellX + (k % 5) - 2, cellZ + (k / 5) - 2);
                distances[k] = Math.Sqrt((px - wx) * (px - wx) + (pz - wz) * (pz - wz));
                if (distances[k] < best)
                {
                    best = distances[k];
                }
            }
        }

        /// <summary>
        /// How fast two plates push into each other across their shared boundary: positive where they converge, negative
        /// where they pull apart, at most about 2 either way.
        /// </summary>
        internal double Closing(int ax, int az, int bx, int bz)
        {
            (double cax, double caz) = Centre(ax, az);
            (double cbx, double cbz) = Centre(bx, bz);
            double nx = cbx - cax;
            double nz = cbz - caz;
            double length = Math.Sqrt(nx * nx + nz * nz);
            (double vax, double vaz) = Drift(ax, az);
            (double vbx, double vbz) = Drift(bx, bz);
            return ((vax - vbx) * nx + (vaz - vbz) * nz) / length;
        }

        private double Background(int cellX, int cellZ)
        {
            return 0.15 + 0.45 * Math.Pow(ValueNoise.Hash(seed + 17, cellX, cellZ), 2);
        }

        internal (double X, double Z) Centre(int cellX, int cellZ)
        {
            double jx = 0.15 + 0.7 * ValueNoise.Hash(seed + 3, cellX, cellZ);
            double jz = 0.15 + 0.7 * ValueNoise.Hash(seed + 5, cellX, cellZ);
            return ((cellX + jx) * spacing, (cellZ + jz) * spacing);
        }

        /// <summary>A plate's drift, a vector of length up to 1.</summary>
        private (double X, double Z) Drift(int cellX, int cellZ)
        {
            double angle = ValueNoise.Hash(seed + 7, cellX, cellZ) * 2 * Math.PI;
            double speed = 0.4 + 0.6 * ValueNoise.Hash(seed + 9, cellX, cellZ);
            return (Math.Cos(angle) * speed, Math.Sin(angle) * speed);
        }
    }
}
