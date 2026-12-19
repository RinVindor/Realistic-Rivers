using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Where the land and the sea are, from the same plates that raise the ranges (<see cref="Plates"/>): each plate is
    /// continental or oceanic crust, continents are groups of neighbouring continental plates, and the coast runs near
    /// the boundary between the two kinds, bent by noise into bays and headlands. Along the coast a shelf of shallow sea
    /// lies before the deep ocean. Where two oceanic plates push into each other a chain of islands rises (an island
    /// arc); where two continental plates pull apart a narrow sea can open in the rift; a few hotspot islands stand
    /// alone in the ocean. Where an oceanic plate pushes into a continent, the range <see cref="Plates.UpliftAt"/> builds
    /// on their boundary stands right on the coast. A pure function of position and seed, like the plates.
    /// </summary>
    /// <remarks>
    /// The picture of continental and oceanic plates, island arcs at ocean-ocean convergence, rift seas at continental
    /// divergence, coastal ranges at ocean-continent convergence and wide shelves on passive margins follows the standard
    /// account (e.g. Burbank and Anderson, "Tectonic Geomorphology", 2nd ed., 2012, ch. 1; Kearey, Klepeis and Vine,
    /// "Global Tectonics", 3rd ed., 2009, ch. 7, 9 and 10). The sizes are scaled down to game distances and, like the
    /// shape of the shelf, tuned on map previews, not taken from the sources.
    /// </remarks>
    public sealed class Continents
    {
        /// <summary>Size of the game's ocean map cells, in blocks.</summary>
        public const int OceanCell = 32;

        /// <summary>Highest value of the game's ocean map (deepest sea).</summary>
        public const int DeepestOcean = 255;

        /// <summary>Continents span about this many plate spacings, at ocean scale 1.</summary>
        public const double ContinentPlates = 3.5;

        /// <summary>How far below the coast's level a place must lie, in elevation units, for the ocean map to reach its deepest.</summary>
        public const double ShelfFall = 1.3;

        /// <summary>Distance, in blocks, over which forced land (spawn, story locations) eases back into the sea around it.</summary>
        public const double ForcedLandReach = 512;

        private const int CalibrationSide = 96;
        private const int ForcedBucket = 256;

        private readonly Plates plates;
        private readonly int seed;
        private readonly bool allLand;
        private readonly double groupScale;
        private readonly double plateThreshold;
        private readonly double coastThreshold;
        private readonly Dictionary<long, List<(double X, double Z)>> forced = new Dictionary<long, List<(double X, double Z)>>();

        /// <param name="plates">The world's plates.</param>
        /// <param name="seed">World seed.</param>
        /// <param name="landcover">Share of the world that is land, 0 to 1 (the game's landcover world setting).</param>
        /// <param name="oceanScale">How large oceans and continents are, 1 by default (the game's ocean scale world setting).</param>
        /// <param name="forcedLand">
        /// Game ocean map cells (<see cref="OceanCell"/> blocks) that must be land: spawn and story locations, as the game
        /// lists them; the land eases into the sea around them.
        /// </param>
        public Continents(Plates plates, int seed, double landcover, double oceanScale, IEnumerable<(int X, int Z)> forcedLand)
        {
            this.plates = plates;
            this.seed = seed;
            allLand = landcover >= 0.999;
            groupScale = ContinentPlates * plates.Spacing * Math.Clamp(oceanScale, 0.1, 10);
            if (forcedLand != null)
            {
                foreach ((int cx, int cz) in forcedLand)
                {
                    double bx = (cx + 0.5) * OceanCell;
                    double bz = (cz + 0.5) * OceanCell;
                    long key = BucketKey((int)Math.Floor(bx / ForcedBucket), (int)Math.Floor(bz / ForcedBucket));
                    if (!forced.TryGetValue(key, out List<(double X, double Z)> list))
                    {
                        forced[key] = list = new List<(double X, double Z)>();
                    }

                    list.Add((bx, bz));
                }
            }

            if (allLand)
            {
                return;
            }

            // Plates rank by a score that is smooth across neighbouring plates (so continental ones group into
            // continents and oceanic ones into oceans) with some plate-to-plate variety; the oceanic share of plates
            // is the sea share asked for.
            double share = Math.Clamp(landcover, 0, 1);
            var scores = new double[4096];
            for (int i = 0; i < scores.Length; i++)
            {
                scores[i] = Score(i % 64 - 32, i / 64 - 32);
            }

            Array.Sort(scores);
            plateThreshold = scores[(int)Math.Clamp(Math.Round((1 - share) * (scores.Length - 1)), 0, scores.Length - 1)];

            // Then the coast's level is set so that the share of land over a wide area is the share asked for.
            var levels = new double[CalibrationSide * CalibrationSide];
            double step = plates.Spacing / 4;
            for (int i = 0; i < levels.Length; i++)
            {
                levels[i] = Raw((i % CalibrationSide) * step, (i / CalibrationSide) * step);
            }

            Array.Sort(levels);
            coastThreshold = levels[(int)Math.Clamp(Math.Round((1 - share) * (levels.Length - 1)), 0, levels.Length - 1)];
        }

        /// <summary>
        /// Height of the crust relative to the coast at a position, without units: above 0 is land, below 0 sea, about
        /// -1.5 in the open ocean and 1 or more deep inside a continent.
        /// </summary>
        public double ElevationAt(double x, double z)
        {
            double elevation = allLand ? 1 : Raw(x, z) - coastThreshold;
            if (forced.Count > 0 && elevation < 0.1)
            {
                double nearest = NearestForced(x, z);
                elevation = Math.Max(elevation, 0.1 - nearest / ForcedLandReach);
            }

            return elevation;
        }

        /// <summary>
        /// The game's ocean map value at a position, 0 (land) to <see cref="DeepestOcean"/>: a shelf of shallow sea
        /// along the coast, deepening to the open ocean.
        /// </summary>
        public int OceanValueAt(double x, double z)
        {
            double elevation = ElevationAt(x, z);
            if (elevation >= 0)
            {
                return 0;
            }

            double t = Math.Min(1, -elevation / ShelfFall);

            // Slow at first (a wide, shallow shelf), then steeper down the continental slope.
            double depth = t * t * (3 - 2 * t);
            return (int)Math.Round(DeepestOcean * depth);
        }

        private double Raw(double x, double z)
        {
            Span<double> distances = stackalloc double[Plates.Neighbours];
            plates.Around(x, z, distances, out int cellX, out int cellZ, out double best);
            Span<double> crust = stackalloc double[Plates.Neighbours];
            double reach = plates.BeltWidth / 2;
            double weights = 0;
            double level = 0;
            for (int i = 0; i < Plates.Neighbours; i++)
            {
                double near = distances[i] - best;
                if (near > 6 * reach)
                {
                    continue;
                }

                // 1 for a continental plate, -1 for an oceanic one, with a short smooth step between for plates near
                // the threshold so a slightly different score does not flip a whole plate.
                crust[i] = Math.Tanh(6 * (Score(cellX + (i % 5) - 2, cellZ + (i / 5) - 2) - plateThreshold));
                double weight = Math.Exp(-near / reach);
                weights += weight;
                level += weight * crust[i];
            }

            level /= weights;

            // Boundary features, each confined to a narrow belt along the boundary between two plates.
            double features = 0;
            for (int i = 0; i < Plates.Neighbours; i++)
            {
                if (distances[i] - best > 6 * reach)
                {
                    continue;
                }

                int ix = cellX + (i % 5) - 2;
                int iz = cellZ + (i / 5) - 2;
                for (int j = i + 1; j < Plates.Neighbours; j++)
                {
                    double pairNear = distances[i] + distances[j] - 2 * best;
                    if (pairNear > 6 * reach)
                    {
                        continue;
                    }

                    int jx = cellX + (j % 5) - 2;
                    int jz = cellZ + (j / 5) - 2;
                    double closing = plates.Closing(ix, iz, jx, jz);
                    double toBoundary = Math.Abs(distances[j] - distances[i]) / 2;
                    double pair = Math.Exp(-pairNear / reach);
                    double oceanic = (1 - crust[i]) * (1 - crust[j]) / 4;
                    double continental = (1 + crust[i]) * (1 + crust[j]) / 4;
                    if (closing > 0.2 && oceanic > 0)
                    {
                        // Island arc: the sinking plate melts and volcanoes build a chain of islands behind the trench.
                        double width = 0.3 * plates.BeltWidth;
                        double belt = Math.Exp(-(toBoundary / width) * (toBoundary / width)) * pair;
                        double islands = Math.Max(0, ValueNoise.Sample(seed + 41, x, z, 0.2 * plates.Spacing) - 0.5) * 4;
                        features += oceanic * Math.Min(1, closing - 0.2) * belt * islands * 2.4;
                    }
                    else if (closing < -1.1 && continental > 0)
                    {
                        // Rift: a continent pulled apart sags along the break, and where it pulls hard the sea comes in.
                        double width = 0.3 * plates.BeltWidth;
                        double belt = Math.Exp(-(toBoundary / width) * (toBoundary / width)) * pair;
                        features -= continental * Math.Min(1, 2 * (-closing - 1.1)) * belt * 1.2;
                    }
                }
            }

            // Hotspot islands: rare plumes rise through the ocean floor wherever it lies, not along boundaries.
            double plume = Math.Max(0, ValueNoise.Sample(seed + 43, x, z, 0.15 * plates.Spacing) - 0.8) * 9;
            features += plume * Math.Max(0, -level) * 1.4;

            // Coasts follow the plates only in part: most coasts on Earth lie inside a plate (a passive margin), so broad
            // noise moves them across plate interiors, and finer noise makes bays, headlands and peninsulas.
            double bends = 0.9 * (ValueNoise.Sample(seed + 31, x, z, 1.2 * plates.Spacing) - 0.5)
                + 0.4 * (ValueNoise.Sample(seed + 32, x, z, 0.35 * plates.Spacing) - 0.5)
                + 0.16 * (ValueNoise.Sample(seed + 33, x, z, 0.1 * plates.Spacing) - 0.5)
                + 0.03 * (ValueNoise.Sample(seed + 34, x, z, 0.03 * plates.Spacing) - 0.5);
            return 0.6 * level + features + bends;
        }

        /// <summary>A plate's crust score: above the threshold it is continental.</summary>
        private double Score(int cellX, int cellZ)
        {
            (double cx, double cz) = plates.Centre(cellX, cellZ);
            return 0.85 * ValueNoise.Sample(seed + 21, cx, cz, groupScale) + 0.15 * ValueNoise.Hash(seed + 23, cellX, cellZ);
        }

        private double NearestForced(double x, double z)
        {
            int bx = (int)Math.Floor(x / ForcedBucket);
            int bz = (int)Math.Floor(z / ForcedBucket);
            int span = (int)Math.Ceiling(ForcedLandReach / ForcedBucket);
            double nearest = double.MaxValue;
            for (int dz = -span; dz <= span; dz++)
            {
                for (int dx = -span; dx <= span; dx++)
                {
                    if (!forced.TryGetValue(BucketKey(bx + dx, bz + dz), out List<(double X, double Z)> list))
                    {
                        continue;
                    }

                    foreach ((double fx, double fz) in list)
                    {
                        double d = Math.Sqrt((fx - x) * (fx - x) + (fz - z) * (fz - z));
                        nearest = Math.Min(nearest, d);
                    }
                }
            }

            return nearest;
        }

        private static long BucketKey(int bx, int bz)
        {
            return ((long)bx << 32) | (uint)bz;
        }
    }
}
