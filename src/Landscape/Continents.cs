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

        /// <summary>
        /// With a deep shelf (see the constructor), how far below the coast's level a place must lie, as a share of
        /// <see cref="ShelfFall"/>, for the sea to reach the shelf's own depth.
        /// </summary>
        public const double ShelfReach = 0.2;

        /// <summary>With a deep shelf, the sea's depth over the outer shelf, as a share of <see cref="DeepestOcean"/> (about 21 blocks).</summary>
        public const double ShelfDepthShare = 0.25;

        /// <summary>Distance, in blocks, over which forced land (spawn, story locations) eases back into the sea around it.</summary>
        public const double ForcedLandReach = 512;

        /// <summary>Share of the plates' uplift rate that the land keeps deep inside a continent (see <see cref="UpliftAt"/>).</summary>
        public const double InteriorUpliftShare = 0.3;

        /// <summary>The same share for the ranges where plates push together, with bold ranges (see <see cref="RangeShareAt"/>).</summary>
        public const double InlandRangeShare = 0.85;

        /// <summary>Distance from the open sea, in blocks, from which the land rises more slowly.</summary>
        public const double InlandFrom = 3000;

        /// <summary>Distance from the open sea, in blocks, from which the land rises at <see cref="InteriorUpliftShare"/> of the plates' rate.</summary>
        public const double InlandTo = 18000;

        /// <summary>Farthest distance from the sea that is measured, in blocks.</summary>
        public const double InlandCap = 24000;

        /// <summary>Side of the cells distance from the sea is measured between, in blocks.</summary>
        public const int InlandCell = 1024;

        /// <summary>Ocean map value above which a place is open sea (about 6 blocks deep on a world 256 blocks high).</summary>
        public const int OpenSeaValue = 18;

        /// <summary>Uplift rate added in the middle of an upland deep inland, where the plains around it rise at about 0.05 to 0.15.</summary>
        public const double UplandRate = 0.17;

        /// <summary>Distance from one upland to the next, in blocks, about; and of the spurs and basins along their edges.</summary>
        private const double UplandSpacing = 13000;

        /// <summary>Distance from one spur or basin to the next along the edges of an upland, in blocks, about.</summary>
        private const double UplandSpurs = 5000;

        /// <summary>Noise from which land is upland, and the span to the upland's full rate.</summary>
        private const double UplandFrom = 0.45;

        /// <summary>Rise of the noise from the edge of an upland to its full rate.</summary>
        private const double UplandSpan = 0.18;

        /// <summary>Side, in cells, of the pieces in which distances from the sea are worked out and kept.</summary>
        private const int InlandChunk = 32;

        /// <summary>Samples along each side of the area measured to find the level that gives the wanted share of land.</summary>
        private const int CalibrationSide = 96;
        private const int ForcedBucket = 256;

        private readonly Plates plates;
        private readonly int seed;
        private readonly bool allLand;
        private readonly bool deepShelf;
        private readonly bool uplands;
        private readonly double groupScale;
        private readonly double plateThreshold;
        private readonly double coastThreshold;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Retried<float[]>> inland = new System.Collections.Concurrent.ConcurrentDictionary<long, Retried<float[]>>();
        private readonly Dictionary<long, List<(double X, double Z)>> forced = new Dictionary<long, List<(double X, double Z)>>();

        /// <param name="plates">The world's plates.</param>
        /// <param name="seed">World seed.</param>
        /// <param name="landcover">Share of the world that is land, 0 to 1 (the game's landcover world setting).</param>
        /// <param name="oceanScale">How large oceans and continents are, 1 by default (the game's ocean scale world setting).</param>
        /// <param name="forcedLand">
        /// Game ocean map cells (<see cref="OceanCell"/> blocks) that must be land: spawn and story locations, as the game
        /// lists them; the land eases into the sea around them.
        /// </param>
        /// <param name="deepShelf">
        /// The sea deepens quickly off the coast to a shelf about 20 blocks deep (see <see cref="OceanValueAt"/>) instead of
        /// staying a few blocks deep for a kilometre or more. Where the land and the open sea are (<see cref="SeaValueAt"/>)
        /// does not change.
        /// </param>
        /// <param name="uplands">Hill country stands between the plains far inland (see <see cref="UplandRateAt"/>).</param>
        public Continents(Plates plates, int seed, double landcover, double oceanScale, IEnumerable<(int X, int Z)> forcedLand, bool deepShelf = false, bool uplands = false)
        {
            this.uplands = uplands;
            this.plates = plates;
            this.deepShelf = deepShelf;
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
        /// The game's ocean map value at a position, 0 (land) to <see cref="DeepestOcean"/>, which sets the sea's depth:
        /// a shelf along the coast, deepening to the open ocean. Without a deep shelf the shelf is wide and only a few
        /// blocks deep; with one the floor falls away quickly from the shore to a shelf about 20 blocks deep, then down the
        /// continental slope.
        /// </summary>
        public int OceanValueAt(double x, double z)
        {
            double elevation = ElevationAt(x, z);
            if (elevation >= 0)
            {
                return 0;
            }

            double t = Math.Min(1, -elevation / ShelfFall);
            int wide = (int)Math.Round(DeepestOcean * WideShelfDepth(t));

            // The water line stays where it was: only where the wide shelf has water does the deep one deepen it.
            return deepShelf && wide > 0 ? (int)Math.Round(DeepestOcean * DeepShelfDepth(t)) : wide;
        }

        /// <summary>
        /// The ocean map value a position has without a deep shelf (equal to <see cref="OceanValueAt"/> on worlds without
        /// one): what decides where the open sea is, for the land simulation's sea, the distance inland and how open a
        /// coast is to the waves, so a deep shelf deepens the water without moving the land or the coasts.
        /// </summary>
        public int SeaValueAt(double x, double z)
        {
            double elevation = ElevationAt(x, z);
            if (elevation >= 0)
            {
                return 0;
            }

            return (int)Math.Round(DeepestOcean * WideShelfDepth(Math.Min(1, -elevation / ShelfFall)));
        }

        /// <summary>Depth, as a share of the deepest, at a share of the way down to the open ocean: slow at first (a wide, shallow shelf), then steeper down the continental slope.</summary>
        private static double WideShelfDepth(double t)
        {
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// Depth, as a share of the deepest, at a share of the way down to the open ocean, with a deep shelf: falling
        /// fastest right off the shore and levelling out at <see cref="ShelfDepthShare"/> by <see cref="ShelfReach"/>,
        /// then the continental slope down to the open ocean.
        /// </summary>
        /// <remarks>
        /// Real shelves deepen fastest near the shore (the shoreface) and lie about 100 to 150 m deep at their edge before
        /// the slope (e.g. Kearey, Klepeis and Vine, "Global Tectonics", 3rd ed., 2009, ch. 7). Game distances are far
        /// shorter, so the shelf here is narrow; its depth and width are tuned on offline counts, not taken from the source.
        /// </remarks>
        private static double DeepShelfDepth(double t)
        {
            double u = Math.Min(1, t / ShelfReach);
            double shelf = ShelfDepthShare * (1 - (1 - u) * (1 - u));
            double s = Math.Clamp((t - 0.8 * ShelfReach) / (1 - 0.8 * ShelfReach), 0, 1);
            return shelf + (1 - ShelfDepthShare) * s * s * (3 - 2 * s);
        }

        /// <summary>
        /// Share of the plates' uplift rate (<see cref="Plates.UpliftAt"/>) the land keeps at a position: all of it near
        /// the sea, falling to <see cref="InteriorUpliftShare"/> deep inside a continent. Far from any coast, water has
        /// tens of kilometres to run to the sea, and the simulation cannot wear such land down: at the plates' full rate
        /// it rose to the top of the world as a flat, frozen plateau. The old interiors of real continents (cratons)
        /// barely rise at all; ranges where plates collide inside a continent stand lower too, but still above the plains
        /// around them.
        /// </summary>
        public double UpliftShareAt(double x, double z)
        {
            return 1 - (1 - InteriorUpliftShare) * InteriorAt(x, z);
        }

        /// <summary>
        /// Share of their rate at which the belts between plates rise with bold ranges (see <see cref="Plates.BoldRatesAt"/>):
        /// nearly all of it deep inside a continent too, while the plains between them rise slowly. A belt is a few
        /// kilometres wide, so water soon runs off it onto the low plains beside it and can cut it into valleys.
        /// </summary>
        /// <remarks>
        /// The highest ranges on Earth stand inside a continent, where two collided (e.g. Kearey, Klepeis and Vine,
        /// "Global Tectonics", 3rd ed., 2009); the number is tuned on previews.
        /// </remarks>
        public double RangeShareAt(double x, double z)
        {
            return 1 - (1 - InlandRangeShare) * InteriorAt(x, z);
        }

        /// <summary>
        /// Uplift rate added to the plates' own share (<see cref="UpliftShareAt"/>) by the old uplands of a continent's
        /// interior, 0 to <see cref="UplandRate"/>, and 0 near the coasts. Real interiors are plains broken by broad
        /// hill country far from any plate boundary (the Ozarks, the Massif Central, the Deccan's edges); without it
        /// worlds on a large continent were plains for tens of kilometres.
        /// </summary>
        public double UplandRateAt(double x, double z)
        {
            if (!uplands)
            {
                return 0;
            }

            double interior = InteriorAt(x, z);
            if (interior <= 0)
            {
                return 0;
            }

            double noise = 0.7 * ValueNoise.Sample(seed + 1311, x, z, UplandSpacing) + 0.3 * ValueNoise.Sample(seed + 1312, x, z, UplandSpurs);
            double t = Math.Clamp((noise - UplandFrom) / UplandSpan, 0, 1);
            return UplandRate * interior * t * t * (3 - 2 * t);
        }

        /// <summary>0 near the coasts to 1 deep inside a continent.</summary>
        private double InteriorAt(double x, double z)
        {
            double t = Math.Clamp((InlandDistanceAt(x, z) - InlandFrom) / (InlandTo - InlandFrom), 0, 1);
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// Distance from a position to the nearest open sea, in blocks, up to <see cref="InlandCap"/>: measured between
        /// the centres of <see cref="InlandCell"/>-block cells and read smoothly between them.
        /// </summary>
        public double InlandDistanceAt(double x, double z)
        {
            double fx = x / InlandCell - 0.5;
            double fz = z / InlandCell - 0.5;
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            double top = Lerp(InlandCellDistance(x0, z0), InlandCellDistance(x0 + 1, z0), tx);
            double bottom = Lerp(InlandCellDistance(x0, z0 + 1), InlandCellDistance(x0 + 1, z0 + 1), tx);
            return Lerp(top, bottom, tz);
        }

        private float InlandCellDistance(int cellX, int cellZ)
        {
            int chunkX = (int)Math.Floor((double)cellX / InlandChunk);
            int chunkZ = (int)Math.Floor((double)cellZ / InlandChunk);
            Retried<float[]> entry = inland.GetOrAdd(BucketKey(chunkX, chunkZ), static (_, at) => at.Self.InlandEntry(at.X, at.Z), (Self: this, X: chunkX, Z: chunkZ));
            return entry.Value[(cellZ - chunkZ * InlandChunk) * InlandChunk + (cellX - chunkX * InlandChunk)];
        }

        /// <summary>A square of distances to build when first read; apart from the look-up, which makes nothing when the square is there.</summary>
        private Retried<float[]> InlandEntry(int chunkX, int chunkZ)
        {
            return new Retried<float[]>(() => BuildInland(chunkX, chunkZ));
        }

        /// <summary>
        /// Distances for one square of cells, from the sea in it and in a margin as wide as the cap around it, so every
        /// square gives the same distances whichever is built first.
        /// </summary>
        private float[] BuildInland(int chunkX, int chunkZ)
        {
            int margin = (int)Math.Ceiling(InlandCap / InlandCell);
            int side = InlandChunk + 2 * margin;
            int startX = chunkX * InlandChunk - margin;
            int startZ = chunkZ * InlandChunk - margin;
            var sea = new List<(int X, int Z)>();
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    if (!allLand && SeaValueAt((startX + x + 0.5) * InlandCell, (startZ + z + 0.5) * InlandCell) > OpenSeaValue)
                    {
                        sea.Add((startX + x, startZ + z));
                    }
                }
            }

            var result = new float[InlandChunk * InlandChunk];
            double capCells = InlandCap / InlandCell;
            for (int z = 0; z < InlandChunk; z++)
            {
                for (int x = 0; x < InlandChunk; x++)
                {
                    int cx = chunkX * InlandChunk + x;
                    int cz = chunkZ * InlandChunk + z;
                    double best = capCells * capCells;
                    foreach ((int sx, int sz) in sea)
                    {
                        double d = (double)(sx - cx) * (sx - cx) + (double)(sz - cz) * (sz - cz);
                        if (d < best)
                        {
                            best = d;
                        }
                    }

                    result[z * InlandChunk + x] = (float)(Math.Sqrt(best) * InlandCell);
                }
            }

            return result;
        }

        private static double Lerp(double a, double b, double t)
        {
            return a + (b - a) * t;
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

        /// <summary>The plate setting that feeds volcanoes at a position (see <see cref="VolcanismAt"/>).</summary>
        public enum VolcanicSetting
        {
            /// <summary>No volcanoes.</summary>
            None,

            /// <summary>A chain of volcanic islands where two oceanic plates push into each other.</summary>
            IslandArc,

            /// <summary>A line of volcanoes on a continent, inland of the range where an oceanic plate sinks under it.</summary>
            ContinentalArc,

            /// <summary>A plume under the ocean floor, building broad shield volcanoes.</summary>
            OceanHotspot,

            /// <summary>A plume under a continent, building huge calderas.</summary>
            LandHotspot,

            /// <summary>A continent pulled apart, with fields of small cones and a few larger volcanoes on its floor and shoulders.</summary>
            Rift,
        }

        /// <summary>
        /// Distance inland of the boundary, as a share of the plates' belt half-width, at which a continental arc's
        /// volcanoes stand: the volcanic front lies where the sinking plate is about 100 km deep, behind the coastal range.
        /// </summary>
        public const double ArcOffset = 2.2;

        /// <summary>Half-width of the band a continental arc's volcanoes stand in, as a share of the belt half-width.</summary>
        public const double ArcSpread = 0.55;

        /// <summary>
        /// Which plate setting feeds volcanoes at a position, and how strongly, 0 to about 1: island arcs where the
        /// island uplift of <see cref="Raw"/> stands, continental arcs a few km inland of the range where an oceanic plate
        /// pushes into a continent, plumes under the ocean (the hotspot islands of <see cref="Raw"/>) and, more rarely,
        /// under continents, and rifts where continents pull apart. Where several overlap, the strongest is given. Uses
        /// the same plates, crust and noise as the coasts, so arcs and hotspots line up with the islands they raise.
        /// </summary>
        /// <remarks>
        /// Volcanic arcs on the overriding plate above subduction zones, island arcs at ocean-ocean convergence,
        /// intraplate hotspots and rift volcanism: Kearey, Klepeis and Vine, "Global Tectonics", 3rd ed., 2009, ch. 6,
        /// 7 and 9; Schmincke, "Volcanism", 2004, ch. 2 to 5. The distances and strengths are tuned on map previews.
        /// </remarks>
        public (VolcanicSetting Setting, double Strength) VolcanismAt(double x, double z)
        {
            if (allLand)
            {
                return (VolcanicSetting.None, 0);
            }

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

                crust[i] = Crust(cellX + (i % 5) - 2, cellZ + (i / 5) - 2);
                double weight = Math.Exp(-near / reach);
                weights += weight;
                level += weight * crust[i];
            }

            level /= weights;

            // The second nearest plate: a continental arc lies inside the nearest plate, a few km from its boundary with it.
            double second = double.MaxValue;
            for (int i = 0; i < Plates.Neighbours; i++)
            {
                if (distances[i] > best && distances[i] < second)
                {
                    second = distances[i];
                }
            }

            VolcanicSetting setting = VolcanicSetting.None;
            double strength = 0;
            void Offer(VolcanicSetting kind, double value)
            {
                if (value > strength)
                {
                    strength = value;
                    setting = kind;
                }
            }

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
                    if (closing > 0.2)
                    {
                        if (oceanic > 0)
                        {
                            // The island arc's own belt and island noise, as Raw raises it.
                            double width = 0.3 * plates.BeltWidth;
                            double belt = Math.Exp(-(toBoundary / width) * (toBoundary / width)) * pair;
                            double islands = Math.Max(0, ValueNoise.Sample(seed + 41, x, z, 0.2 * plates.Spacing) - 0.5) * 4;
                            Offer(VolcanicSetting.IslandArc, oceanic * Math.Min(1, closing - 0.2) * belt * Math.Min(1, islands));
                        }

                        // A continental plate meeting an oceanic one: the arc stands on the continent's side.
                        int land = crust[i] >= crust[j] ? i : j;
                        int sea = land == i ? j : i;
                        double mixed = (1 + crust[land]) * (1 - crust[sea]) / 4;
                        if (mixed > 0 && distances[land] <= distances[sea])
                        {
                            // Weighted by how surely the point lies in the continental plate and the oceanic one is its
                            // neighbour across the nearest boundary (the arc stands too far inland for the pair weight).
                            double off = (toBoundary - ArcOffset * plates.BeltWidth) / (ArcSpread * plates.BeltWidth);
                            double across = Math.Exp(-(distances[land] - best) / reach) * Math.Exp(-(distances[sea] - second) / reach);
                            Offer(VolcanicSetting.ContinentalArc, mixed * Math.Min(1, 1.5 * (closing - 0.2)) * Math.Exp(-off * off) * across);
                        }
                    }
                    else if (closing < -0.8 && continental > 0)
                    {
                        // A rift, a little wider than the sag Raw cuts, so cones stand on its shoulders too.
                        double width = 0.5 * plates.BeltWidth;
                        double belt = Math.Exp(-(toBoundary / width) * (toBoundary / width)) * pair;
                        Offer(VolcanicSetting.Rift, continental * Math.Min(1, 1.5 * (-closing - 0.8)) * belt * 0.7);
                    }
                }
            }

            // The ocean's plumes are Raw's hotspot islands; plumes under continents are rarer and broader.
            double plume = Math.Max(0, ValueNoise.Sample(seed + 43, x, z, 0.15 * plates.Spacing) - 0.8) * 9;
            Offer(VolcanicSetting.OceanHotspot, Math.Min(1, plume * Math.Max(0, -level)));
            double landPlume = Math.Max(0, ValueNoise.Sample(seed + 47, x, z, 0.4 * plates.Spacing) - 0.88) * 14;
            Offer(VolcanicSetting.LandHotspot, Math.Min(1, landPlume * Math.Max(0, level)));
            return (setting, strength);
        }

        /// <summary>
        /// A plate's crust, as <see cref="Raw"/> weighs it: 1 for continental, -1 for oceanic, with a short smooth step
        /// between for plates near the threshold.
        /// </summary>
        internal double Crust(int cellX, int cellZ)
        {
            return allLand ? 1 : Math.Tanh(6 * (Score(cellX, cellZ) - plateThreshold));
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
            return CellKey.Of(bx, bz);
        }
    }
}
