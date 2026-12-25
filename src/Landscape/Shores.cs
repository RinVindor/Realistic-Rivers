using System;
using System.Collections.Concurrent;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Coasts shaped by the waves, laid over the land where it meets the sea. Waves straighten a low coast into a smooth
    /// sandy beach, with a berm above the water line, an underwater shoreface that deepens away from it, and dunes
    /// behind it where the coast faces open ocean. Where high ground meets the waves they cut it back into sea cliffs,
    /// leaving a rock platform just under the water at their foot, sea stacks standing on it and small pocket beaches of
    /// shingle in the coves. On low coasts with a shallow sea before them, the sand the waves carry builds barrier
    /// islands offshore, with lagoons of calm shallow water behind them, and bars and spits that run across the mouths
    /// of bays from the headlands; tidal inlets break them here and there. Big rivers end in estuaries: their valleys
    /// drowned by the sea for some way inland, widening toward the coast into a funnel.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Works on the ground the column filler would make without it, in world blocks relative to sea level, and only
    /// near the water line. The coast is read on patches of 8-block cells with a wide margin around each, so every
    /// patch gives the same coast whichever chunk asks first: distances to the water line, the coast's outline smoothed
    /// as waves smooth it, how high the land rises behind it, and how open the sea is before it.
    /// </para>
    /// <para>
    /// How open a coast is to the waves is measured, as in wave-exposure indices built from fetch, by how many directions
    /// reach open deep water without meeting land (e.g. Burrows, Harvey and Robb (2008), Marine Ecology Progress Series
    /// 353, 1-12). The underwater beach follows Dean's equilibrium profile, depth growing with distance offshore to the
    /// power 2/3 (Dean (1991), Journal of Coastal Research 7(1), 53-84). Cliffs where relief is high and the waves
    /// strong, beaches and barriers where the coast is low and the shelf shallow, and barriers broken by tidal inlets,
    /// follow Davis and FitzGerald, "Beaches and Coasts" (2004), ch. 6, 12 and 13; estuaries as river valleys drowned by
    /// the sea's rise since the last ice age, funnel shaped where the tide scours them: Dalrymple, Zaitlin and Boyd
    /// (1992), Journal of Sedimentary Petrology 62(6), 1130-1146. All sizes are scaled to the game and tuned on offline
    /// previews, not taken from the sources.
    /// </para>
    /// </remarks>
    public sealed class Shores
    {
        /// <summary>Height, relative to sea level, of the top of the sea's water (the water's top block is one below sea level).</summary>
        public const double Water = -1;

        /// <summary>Side of a patch cell, in blocks.</summary>
        public const int Cell = 8;

        /// <summary>Cells each patch owns along a side.</summary>
        public const int Core = 128;

        /// <summary>Extra cells read around a patch's own area, so its edges do not change the coast it owns.</summary>
        public const int Halo = 64;

        /// <summary>Radius of the smoothing that gives a low coast its wave-straightened outline, in cells (three box passes).</summary>
        public const int BeachSmoothing = 3;

        /// <summary>Radius of the smoothing whose outline barriers and bay-mouth bars follow, in cells (three box passes).</summary>
        public const int BarrierSmoothing = 20;

        /// <summary>Relief, in blocks above the water within <see cref="ReliefReach"/> cells, from which a coast starts to be cliffed.</summary>
        public const double CliffFrom = 8;

        /// <summary>Relief from which a coast is fully cliffed, where the waves are strong.</summary>
        public const double CliffTo = 20;

        /// <summary>Cells around a point in which its relief is measured (the highest ground there).</summary>
        public const int ReliefReach = 8;

        /// <summary>Cells around a point in which the relief that keeps barriers away is measured.</summary>
        public const int WideReliefReach = 25;

        /// <summary>Steepest rise of a cliff face, in blocks per block.</summary>
        public const double CliffSlope = 3.5;

        /// <summary>Deepest water, in blocks, in which barriers are built.</summary>
        public const double BarrierDepth = 6;

        /// <summary>Drainage area, in km², from which a river ends in an estuary.</summary>
        public const double EstuaryAreaKm2 = 12;

        /// <summary>Farthest an estuary reaches inland, in blocks (within a patch's margin).</summary>
        public const double MaxEstuaryLength = 480;

        /// <summary>Spacing of the points exposure is measured at, in blocks.</summary>
        private const int ExposureStep = 128;

        /// <summary>Length of one step of an exposure ray, in blocks.</summary>
        private const int RayStep = 256;

        /// <summary>Steps of an exposure ray.</summary>
        private const int RaySteps = 24;

        /// <summary>Steps at a ray's start over which land does not block it (the point may stand a little inland).</summary>
        private const int RayFreeSteps = 3;

        /// <summary>Directions exposure rays are cast in.</summary>
        private const int RayDirections = 16;

        /// <summary>Open directions out of <see cref="RayDirections"/> for full exposure.</summary>
        private const double FullyOpen = 7;

        /// <summary>Game ocean value from which a ray is over open sea (about 6 blocks deep on a world 256 high).</summary>
        private const int SeaValue = 18;

        /// <summary>Game ocean value from which a ray has reached deep open sea and counts as fully open (about 15 blocks deep).</summary>
        private const int DeepSeaValue = 45;

        /// <summary>Fetch, in blocks, over which a direction counts as fully open.</summary>
        private const double FullFetch = 3000;

        private const int PatchCapacity = 64;

        private readonly int seed;
        private readonly HeightGrid heights;
        private readonly Func<double, double, int> oceanValue;
        private readonly StreamQuery streams;
        private readonly ConcurrentDictionary<long, Retried<Patch>> patches = new ConcurrentDictionary<long, Retried<Patch>>();
        private long patchesBuilt;
        private long patchMilliseconds;

        /// <param name="seed">World seed.</param>
        /// <param name="heights">The ground without shores on a grid (see <see cref="HeightGrid"/>).</param>
        /// <param name="oceanValue">
        /// The game's ocean map value at a block position (0 on land, up to 255 in the deepest sea), from which the
        /// sea's openness is measured; must be safe to call from several threads.
        /// </param>
        /// <param name="streams">The nearest river valley to a position, or null for no estuaries.</param>
        public Shores(int seed, HeightGrid heights, Func<double, double, int> oceanValue, StreamQuery streams)
        {
            this.seed = seed;
            this.heights = heights ?? throw new ArgumentNullException(nameof(heights));
            this.oceanValue = oceanValue ?? throw new ArgumentNullException(nameof(oceanValue));
            this.streams = streams;
        }

        /// <summary>
        /// The ground without shores on a square of sample points, in world blocks relative to sea level (below
        /// <see cref="Water"/> is under the sea): point (x, z) is at block (originX + x * step, originZ + z * step); the
        /// result is indexed z * size + x. Must be safe to call from several threads.
        /// </summary>
        public delegate float[] HeightGrid(double originX, double originZ, int step, int size);

        /// <summary>
        /// The river valley nearest a block position: distance from its line in blocks, and its drainage area in km²
        /// (0 where none is near).
        /// </summary>
        public delegate (double Distance, double AreaKm2) StreamQuery(double x, double z);

        /// <summary>What covers a shore column, laid by the waves.</summary>
        public enum Material : byte
        {
            /// <summary>Nothing of the shore's own: the soil and rock the land would have.</summary>
            None,

            /// <summary>Sand: beaches, dunes and barriers.</summary>
            Sand,

            /// <summary>Shingle: pocket beaches in cliff coves.</summary>
            Gravel,

            /// <summary>The pale crust of a dry basin's floor: playas and the salt flats around salt lakes (see <see cref="Basins"/>).</summary>
            Playa,
        }

        /// <summary>The landform a column is part of (for finding them and for reports).</summary>
        public enum Feature : byte
        {
            None,
            Beach,
            Dunes,
            Cliff,
            Stack,
            Barrier,
            Lagoon,
            Estuary,

            /// <summary>Grass level with the sea on a sheltered coast (see <see cref="Wetlands"/>).</summary>
            SaltMarsh,

            /// <summary>Trees standing in the shallow sea on a warm sheltered coast (see <see cref="Wetlands"/>).</summary>
            Mangrove,
        }

        /// <summary>The coast around a position (see <see cref="SettingAt"/>).</summary>
        public readonly struct Setting
        {
            public Setting(double inland, double exposure, double cliff, double behindBarrier)
            {
                Near = true;
                Inland = inland;
                Exposure = exposure;
                Cliff = cliff;
                BehindBarrier = behindBarrier;
            }

            /// <summary>Whether a coast is near at all.</summary>
            public bool Near { get; }

            /// <summary>Distance to the land's own water line in blocks, inland positive.</summary>
            public double Inland { get; }

            /// <summary>How open the sea is to the waves, 0 to 1 (see <see cref="ExposureAt"/>).</summary>
            public double Exposure { get; }

            /// <summary>How far the coast is a cliff, 0 to 1.</summary>
            public double Cliff { get; }

            /// <summary>How well a barrier in front keeps the waves off, 0 to 1.</summary>
            public double BehindBarrier { get; }
        }

        /// <summary>Patches built so far.</summary>
        public long PatchesBuilt => Interlocked.Read(ref patchesBuilt);

        /// <summary>Mean time to build one patch, in milliseconds, or 0.</summary>
        public long MeanPatchMilliseconds => PatchesBuilt == 0 ? 0 : Interlocked.Read(ref patchMilliseconds) / PatchesBuilt;

        /// <summary>
        /// The ground of a column with its shore, in world blocks relative to sea level, from the ground the column would
        /// have without it; what covers it; whether water over it is the sea's (salt); and the landform it is part of.
        /// </summary>
        public Column At(double x, double z, double ground)
        {
            double span = (double)Cell * Core;
            Patch patch = PatchAt((int)Math.Floor(x / span), (int)Math.Floor(z / span));
            if (patch.Empty)
            {
                return new Column(ground, Material.None, false, Feature.None);
            }

            double fx = (x - patch.OriginX) / Cell;
            double fz = (z - patch.OriginZ) / Cell;
            double rawDistance = patch.Read(patch.RawDistance, fx, fz);
            if (rawDistance > MaxEstuaryLength + 40 || rawDistance < -400)
            {
                return new Column(ground, Material.None, ground < Water, Feature.None);
            }

            double exposure = patch.Read(patch.Exposure, fx, fz);
            double cliff = patch.Read(patch.CliffShare, fx, fz);
            double beach = patch.Read(patch.BeachShare, fx, fz);
            double smoothDistance = patch.Read(patch.SmoothDistance, fx, fz);
            Material material = Material.None;
            Feature feature = Feature.None;

            // Specks of land well out from the wave-smoothed water line, too small for the waves to leave, are worn away.
            if (smoothDistance < -12 && ground > Water - 0.6)
            {
                ground = Math.Min(ground, Water - 0.6 - Math.Min(1.5, (-smoothDistance - 12) / 20));
            }

            double shaped = ground;
            if (beach > 0.01 || cliff > 0.01)
            {
                (double beachGround, bool sandy, bool dunes) = Beach(x, z, smoothDistance, exposure, ground);
                double low = ground + beach * (beachGround - ground);
                (double cliffGround, bool shingle, bool stack) = Cliffed(x, z, rawDistance, exposure, ground);
                shaped = cliff * cliffGround + (1 - cliff) * low;
                if (cliff > 0.5)
                {
                    material = shingle ? Material.Gravel : Material.None;
                    feature = stack ? Feature.Stack : rawDistance > -4 && ground - shaped > 4 && shaped > Water + 3 ? Feature.Cliff : Feature.None;
                }
                else if (beach > 0.5 && sandy)
                {
                    material = Material.Sand;
                    feature = dunes ? Feature.Dunes : Feature.Beach;
                }
            }

            // Barriers and bars stand on the shallow sea floor wherever the wave-smoothed outline crosses it.
            double strength = patch.Read(patch.BarrierShare, fx, fz);
            double toBarrier = patch.Read(patch.BarrierDistance, fx, fz);
            if (strength > 0.01)
            {
                double width = BarrierHalfWidth(x, z, exposure);
                double t = Math.Abs(toBarrier) / width;
                double crest = 1.2 + 2.5 * Math.Clamp((exposure - 0.3) / 0.5, 0, 1) * ValueNoise.Sample(seed + 1307, x, z, 90);
                // Flanks rising gently from the water, so the water's edge is level with it, to a flat crest.
                double barrier = t < 1
                    ? Water - 0.5 + (crest + 0.5) * Smooth((1 - t) / 0.6)
                    : Water - 0.5 - 2.5 * (t - 1);
                barrier -= (1 - strength) * (crest + 4);
                if (barrier > shaped)
                {
                    shaped = barrier;
                    if (barrier > Water - 2)
                    {
                        material = Material.Sand;
                        feature = barrier >= Water ? Feature.Barrier : Feature.None;
                    }
                }
                else if (shaped < Water && toBarrier > width && strength > 0.3 && patch.Read(patch.Ground, fx, fz) < Water)
                {
                    feature = Feature.Lagoon;
                }
            }

            bool sea = shaped < Water && (patch.Read(patch.Ground, fx, fz) < Water + 0.5 || smoothDistance < 0);
            if (streams != null && rawDistance > -40 && rawDistance < MaxEstuaryLength)
            {
                (double estuaryGround, bool drowned) = Estuary(x, z, rawDistance, shaped);
                if (drowned)
                {
                    shaped = estuaryGround;
                    sea = true;
                    material = Material.None;
                    feature = Feature.Estuary;
                }
                else if (estuaryGround < shaped)
                {
                    shaped = estuaryGround;
                }
            }

            return new Column(shaped, material, sea, feature);
        }

        /// <summary>How the coast near a position lies to the waves; not <see cref="Setting.Near"/> where all is inland or open sea.</summary>
        public Setting SettingAt(double x, double z)
        {
            double span = (double)Cell * Core;
            Patch patch = PatchAt((int)Math.Floor(x / span), (int)Math.Floor(z / span));
            if (patch.Empty)
            {
                return default;
            }

            double fx = (x - patch.OriginX) / Cell;
            double fz = (z - patch.OriginZ) / Cell;
            double exposure = patch.Read(patch.Exposure, fx, fz);
            double behind = patch.Read(patch.BarrierDistance, fx, fz) - BarrierHalfWidth(x, z, exposure);
            double sheltered = Smooth((patch.Read(patch.BarrierShare, fx, fz) - 0.2) / 0.3) * Smooth(behind / 20);
            return new Setting(patch.Read(patch.RawDistance, fx, fz), exposure, patch.Read(patch.CliffShare, fx, fz), sheltered);
        }

        /// <summary>Width of a beach, in blocks from the water line to the first dunes, for how open the coast is to the waves (0 to 1).</summary>
        public static double BeachWidth(double exposure)
        {
            return 10 + 25 * exposure;
        }

        /// <summary>Width of the belt of dunes behind a beach, in blocks, for how open the coast is to the waves; 0 on sheltered coasts.</summary>
        public static double DuneWidth(double exposure)
        {
            return exposure > 0.35 ? 12 + 40 * (exposure - 0.35) : 0;
        }

        /// <summary>How far, in blocks, the waves have cut a cliffed coast back, for the noise that makes its coves.</summary>
        private static double CliffRetreat(double coves, double exposure)
        {
            return (8 + 32 * exposure) * (0.6 + 0.8 * coves);
        }

        /// <summary>Where a column stands on its coast, for what grows there (see <see cref="CoastPlants"/>); nothing found away from the coast.</summary>
        public Strand StrandAt(double x, double z)
        {
            double span = (double)Cell * Core;
            Patch patch = PatchAt((int)Math.Floor(x / span), (int)Math.Floor(z / span));
            if (patch.Empty)
            {
                return default;
            }

            double fx = (x - patch.OriginX) / Cell;
            double fz = (z - patch.OriginZ) / Cell;
            double exposure = patch.Read(patch.Exposure, fx, fz);
            double raw = patch.Read(patch.RawDistance, fx, fz);
            return new Strand
            {
                Found = true,
                Inland = patch.Read(patch.SmoothDistance, fx, fz),
                Exposure = exposure,
                Beach = patch.Read(patch.BeachShare, fx, fz),
                Cliff = patch.Read(patch.CliffShare, fx, fz),
                InlandOfCliff = raw - CliffRetreat(ValueNoise.Sample(seed + 1311, x, z, 120), exposure),
            };
        }

        /// <summary>A beach's ground at a signed distance from the wave-smoothed water line (inland positive).</summary>
        private (double Ground, bool Sandy, bool Dunes) Beach(double x, double z, double distance, double exposure, double ground)
        {
            double width = BeachWidth(exposure);
            double crest = Water + 1.5 + 1.5 * exposure;
            double duneWidth = DuneWidth(exposure);
            const double blend = 24;
            if (distance < 0)
            {
                // The shoreface: Dean's profile, depth growing as distance offshore to the power 2/3. Deeper ground stays.
                double off = -distance;
                double dean = Water - 0.4 - (0.3 + 0.2 * exposure) * Math.Pow(off, 2.0 / 3.0);
                double w = Smooth((off - 50) / 60);
                return ((1 - w) * Math.Min(ground, dean) + w * ground, off < 4, false);
            }

            // The first few blocks of the beach lie level with the water's top, so the sea laps onto it instead of
            // meeting a one-block step; then it rises to the berm.
            const double wash = 3;
            double rise = 0.6 * width;
            double profile = distance < rise ? Water + 0.4 + (crest - Water - 0.4) * Smooth((distance - wash) / (rise - wash)) : crest;
            bool dunes = false;
            if (duneWidth > 0 && distance > width && distance < width + duneWidth)
            {
                // Dunes: ridges along the beach, highest in its middle, broken by blowouts.
                double across = Math.Sin(Math.PI * (distance - width) / duneWidth);
                double ridges = 1 - Math.Abs(2 * ValueNoise.Sample(seed + 1301, x, z, 22) - 1);
                double patches = Smooth((ValueNoise.Sample(seed + 1303, x, z, 160) - 0.3) / 0.3);
                double height = (2 + 5 * (exposure - 0.35)) * across * (0.4 + 0.6 * ridges) * patches;
                profile += height;
                dunes = height > 0.8;
            }

            // Seaward of the berm the profile is the ground; behind it the land keeps its own height where higher.
            double forced = 1 - Smooth((distance - rise) / (width - rise));
            double result = forced * profile + (1 - forced) * Math.Max(profile, ground);
            double back = Smooth((distance - width - duneWidth) / blend);
            result = (1 - back) * result + back * ground;
            return (result, distance < width + duneWidth + 4 && result < ground + 8 && back < 0.5, dunes);
        }

        /// <summary>A cliffed coast's ground at a signed distance from the land's own water line (inland positive).</summary>
        private (double Ground, bool Shingle, bool Stack) Cliffed(double x, double z, double distance, double exposure, double ground)
        {
            // The waves have cut the land back by this much; more in coves, where the rock is weaker or more broken.
            double coves = ValueNoise.Sample(seed + 1311, x, z, 120);
            double retreat = CliffRetreat(coves, exposure);
            double platform = Water - 0.6 - 2.5 * Math.Clamp((retreat - distance) / retreat, 0, 1.6);
            bool shingle = coves > 0.62 && distance > retreat - 6 && distance <= retreat + 1;
            if (shingle)
            {
                platform = Water + 0.4;
            }

            if (distance > retreat)
            {
                return (Math.Min(ground, platform + CliffSlope * (distance - retreat)), shingle, false);
            }

            // Stacks: knobs of the old land left standing on the platform.
            bool stack = distance > 3 && ValueNoise.Sample(seed + 1313, x, z, 14) > 0.8 && ValueNoise.Sample(seed + 1317, x, z, 300) > 0.45;
            if (stack && ground > platform + 4)
            {
                return (ground, false, true);
            }

            return (Math.Min(ground, platform), shingle, false);
        }

        /// <summary>An estuary's floor, where a big river's valley meets the sea, or the ground as it is elsewhere.</summary>
        private (double Ground, bool Drowned) Estuary(double x, double z, double inland, double ground)
        {
            (double distance, double area) = streams(x, z);
            if (area < EstuaryAreaKm2)
            {
                return (ground, false);
            }

            double size = Math.Sqrt(area);
            double length = Math.Clamp(150 + 25 * size, 200, MaxEstuaryLength);
            double s = Math.Clamp(inland / length, 0, 1);
            if (s >= 1)
            {
                return (ground, false);
            }

            // A funnel: narrow at the head, widening fast toward the sea, deepest along its middle.
            double half = Math.Min(200, (6 + 2.5 * size) * Math.Exp(1.6 * (1 - s)));
            double depth = 1 + Math.Min(9, 2 + 0.35 * size) * Math.Pow(1 - s, 0.7);
            if (distance < half)
            {
                double u = distance / half;
                double floor = Water - depth * Math.Sqrt(Math.Max(0, 1 - u * u));
                return floor < ground ? (Math.Min(ground, floor), floor < Water) : (ground, false);
            }

            // Low, flat banks of tidal marsh beside it.
            return (Math.Min(ground, Water + 0.6 + 0.25 * (distance - half)), false);
        }

        private double BarrierHalfWidth(double x, double z, double exposure)
        {
            return 14 + 18 * exposure + 10 * ValueNoise.Sample(seed + 1319, x, z, 700);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private Patch PatchAt(int px, int pz)
        {
            long key = CellKey.Of(px, pz);
            if (!patches.TryGetValue(key, out Retried<Patch> entry))
            {
                if (patches.Count >= PatchCapacity)
                {
                    foreach (long old in patches.Keys)
                    {
                        if (patches.Count < PatchCapacity)
                        {
                            break;
                        }

                        if (old != key && patches.TryGetValue(old, out Retried<Patch> stale) && (stale.IsReady || stale.HasFailed))
                        {
                            patches.TryRemove(old, out _);
                        }
                    }
                }

                entry = patches.GetOrAdd(key, NewPatch(px, pz));
            }

            return entry.Value;
        }

        /// <summary>Apart from the look-up, which makes nothing when the patch is there.</summary>
        private Retried<Patch> NewPatch(int px, int pz)
        {
            return new Retried<Patch>(() => Build(px, pz));
        }

        private Patch Build(int px, int pz)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int n = Core + 2 * Halo;
            double gridX = ((double)px * Core - Halo) * Cell;
            double gridZ = ((double)pz * Core - Halo) * Cell;
            int own = Core + 2;
            double ownX = (double)px * Core * Cell;
            double ownZ = (double)pz * Core * Cell;

            // A first look at a coarse grid: most patches are all inland or all open sea and need nothing more.
            const int coarseStep = 4;
            int coarse = n / coarseStep + 1;
            float[] look = heights(gridX, gridZ, Cell * coarseStep, coarse);
            bool wet = false;
            bool dry = false;
            foreach (float h in look)
            {
                wet |= h < Water;
                dry |= h >= Water;
            }

            if (!(wet && dry))
            {
                Count(clock);
                return Patch.None;
            }

            float[] ground = heights(gridX, gridZ, Cell, n);
            var landness = new float[n * n];
            var shallow = new float[n * n];
            for (int i = 0; i < n * n; i++)
            {
                // A step at the water line itself, so smoothing keeps a straight coast where it is however differently
                // the land and the sea floor slope away from it.
                double above = ground[i] - Water;
                landness[i] = (float)(above >= 0 ? Math.Min(1, 0.5 + above / 4) : Math.Max(-1, -0.5 + above / 4));
                shallow[i] = (float)Math.Tanh((ground[i] - Water) / 2);
            }

            float[] raw = SignedDistance(landness, n);
            float[] smooth = SignedDistance(Blur(landness, n, BeachSmoothing), n);
            float[] relief = MaxFilter(ground, n, ReliefReach);
            float[] wideRelief = MaxFilter(ground, n, WideReliefReach);
            float[] outline = Blur(shallow, n, BarrierSmoothing);

            // Exposure on a coarse grid of fixed world positions, so neighbouring patches share their points.
            int ex0 = (int)Math.Floor(ownX / ExposureStep) - 1;
            int ez0 = (int)Math.Floor(ownZ / ExposureStep) - 1;
            int en = Core * Cell / ExposureStep + 4;
            var exposurePoints = new float[en * en];
            for (int i = 0; i < en * en; i++)
            {
                exposurePoints[i] = (float)ExposureAt((ex0 + i % en) * (double)ExposureStep, (ez0 + i / en) * (double)ExposureStep);
            }

            var patch = new Patch(own, ownX, ownZ);
            for (int z = 0; z < own; z++)
            {
                for (int x = 0; x < own; x++)
                {
                    int gi = (z + Halo) * n + x + Halo;
                    int pi = z * own + x;
                    double bx = ownX + x * Cell;
                    double bz = ownZ + z * Cell;
                    double ef = bx / ExposureStep - ex0;
                    double ez = bz / ExposureStep - ez0;
                    int e0x = Math.Clamp((int)Math.Floor(ef), 0, en - 2);
                    int e0z = Math.Clamp((int)Math.Floor(ez), 0, en - 2);
                    double tx = ef - e0x;
                    double tz = ez - e0z;
                    double exposure = (exposurePoints[e0z * en + e0x] * (1 - tx) + exposurePoints[e0z * en + e0x + 1] * tx) * (1 - tz)
                        + (exposurePoints[(e0z + 1) * en + e0x] * (1 - tx) + exposurePoints[(e0z + 1) * en + e0x + 1] * tx) * tz;

                    patch.Ground[pi] = ground[gi];
                    patch.RawDistance[pi] = raw[gi];
                    patch.SmoothDistance[pi] = smooth[gi];
                    patch.Exposure[pi] = (float)exposure;

                    // High ground facing the waves is cut into cliffs; low coasts get beaches where the waves reach them.
                    double cliff = Smooth((relief[gi] - Water - CliffFrom) / (CliffTo - CliffFrom)) * (0.55 + 0.45 * Smooth(exposure / 0.5));
                    patch.CliffShare[pi] = (float)cliff;
                    patch.BeachShare[pi] = (float)Smooth((exposure - 0.08) / 0.22);

                    // Barriers: along the wave-smoothed outline drawn a little out to sea, where the water there is shallow,
                    // the coast low and the waves strong enough; about half of such coasts have them.
                    double offset = -0.15 - 0.3 * ValueNoise.Sample(seed + 1321, bx, bz, 3000);
                    int gxp = Math.Min(n - 1, x + Halo + 1);
                    int gxm = x + Halo - 1;
                    int gzp = Math.Min(n - 1, z + Halo + 1);
                    int gzm = z + Halo - 1;
                    double gx = (outline[(z + Halo) * n + gxp] - outline[(z + Halo) * n + gxm]) / (2.0 * Cell);
                    double gz = (outline[gzp * n + x + Halo] - outline[gzm * n + x + Halo]) / (2.0 * Cell);
                    double gradient = Math.Sqrt(gx * gx + gz * gz);
                    double toBarrier = gradient > 1e-5 ? Math.Clamp((outline[gi] - offset) / gradient, -400, 400) : 400 * Math.Sign(outline[gi] - offset);
                    patch.BarrierDistance[pi] = (float)toBarrier;

                    double depth = Water - ground[gi];
                    // (Specks of land out at sea, which the waves wear away, count as shallow sea.)
                    bool speck = smooth[gi] < -12;
                    double depthOk = ground[gi] > Water + 0.5 && !speck ? 0 : 1 - Smooth((depth - (BarrierDepth - 2)) / 3);
                    double lowCoast = 1 - Smooth((wideRelief[gi] - Water - 6) / 8);
                    double waves = Smooth((exposure - 0.15) / 0.2);
                    double gate = Smooth((ValueNoise.Sample(seed + 1323, bx, bz, 4000) - 0.35) / 0.15);
                    double inlets = (1 - Smooth((ValueNoise.Sample(seed + 1327, bx, bz, 500) - 0.72) / 0.08))
                        * (1 - Smooth((ValueNoise.Sample(seed + 1329, bx, bz, 1700) - 0.8) / 0.06));
                    patch.BarrierShare[pi] = (float)(depthOk * lowCoast * waves * gate * inlets);
                }
            }

            Count(clock);
            return patch;
        }

        private void Count(System.Diagnostics.Stopwatch clock)
        {
            Interlocked.Increment(ref patchesBuilt);
            Interlocked.Add(ref patchMilliseconds, clock.ElapsedMilliseconds);
        }

        /// <summary>
        /// How open the sea before a position is to the waves, 0 (enclosed) to 1 (open ocean), from the fetch: how far
        /// the sea runs from it in each of several directions before meeting land, out to <see cref="FullFetch"/> (or
        /// to deep open sea, which counts as full). Waves grow with the fetch they blow over, so a coast facing a wide sea
        /// gets strong waves even where that sea is shallow, and a bay or a strait gets weak ones.
        /// </summary>
        public double ExposureAt(double x, double z)
        {
            double open = 0;
            for (int d = 0; d < RayDirections; d++)
            {
                double angle = 2 * Math.PI * (d + 0.5) / RayDirections;
                double dx = Math.Cos(angle) * RayStep;
                double dz = Math.Sin(angle) * RayStep;
                int water = 0;
                for (int k = 1; k <= RaySteps; k++)
                {
                    int value = oceanValue(x + k * dx, z + k * dz);
                    if (value >= DeepSeaValue)
                    {
                        water = RaySteps;
                        break;
                    }

                    if (value >= SeaValue)
                    {
                        water++;
                    }
                    else if (k > RayFreeSteps)
                    {
                        break;
                    }
                }

                open += Math.Min(1, water * (double)RayStep / FullFetch);
            }

            return Math.Min(1, open / FullyOpen);
        }

        /// <summary>
        /// Signed distance, in blocks, from each cell to the zero line of a field (positive where the field is positive):
        /// exact distances between cell centres, and near the line, the field's own slope places it between cells.
        /// </summary>
        internal static float[] SignedDistance(float[] field, int n)
        {
            var inside = new double[n * n];
            var outside = new double[n * n];
            const double far = 1e12;
            for (int i = 0; i < n * n; i++)
            {
                inside[i] = field[i] >= 0 ? far : 0;
                outside[i] = field[i] >= 0 ? 0 : far;
            }

            DistanceTransform(inside, n);
            DistanceTransform(outside, n);
            var result = new float[n * n];
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    double d = field[i] >= 0 ? Math.Sqrt(inside[i]) - 0.5 : 0.5 - Math.Sqrt(outside[i]);
                    if (Math.Abs(d) < 1.6)
                    {
                        double gx = (field[z * n + Math.Min(n - 1, x + 1)] - field[z * n + Math.Max(0, x - 1)]) / 2.0;
                        double gz = (field[Math.Min(n - 1, z + 1) * n + x] - field[Math.Max(0, z - 1) * n + x]) / 2.0;
                        double g = Math.Sqrt(gx * gx + gz * gz);
                        if (g > 1e-4)
                        {
                            double near = field[i] / g;
                            double w = Math.Clamp((Math.Abs(d) - 0.6) / 1.0, 0, 1);
                            d = w * d + (1 - w) * Math.Clamp(near, -1.6, 1.6);
                        }
                    }

                    result[i] = (float)(d * Cell);
                }
            }

            return result;
        }

        /// <summary>Squared Euclidean distance transform in place: cells at 0 are sources (Felzenszwalb and Huttenlocher, 2012).</summary>
        private static void DistanceTransform(double[] grid, int n)
        {
            var line = new double[n];
            var output = new double[n];
            var v = new int[n];
            var boundaries = new double[n + 1];
            for (int z = 0; z < n; z++)
            {
                Array.Copy(grid, z * n, line, 0, n);
                Transform1D(line, output, v, boundaries, n);
                Array.Copy(output, 0, grid, z * n, n);
            }

            for (int x = 0; x < n; x++)
            {
                for (int z = 0; z < n; z++)
                {
                    line[z] = grid[z * n + x];
                }

                Transform1D(line, output, v, boundaries, n);
                for (int z = 0; z < n; z++)
                {
                    grid[z * n + x] = output[z];
                }
            }
        }

        private static void Transform1D(double[] f, double[] d, int[] v, double[] b, int n)
        {
            int k = 0;
            v[0] = 0;
            b[0] = double.NegativeInfinity;
            b[1] = double.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                double s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= b[k])
                {
                    k--;
                    s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                }

                k++;
                v[k] = q;
                b[k] = s;
                b[k + 1] = double.PositiveInfinity;
            }

            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (b[k + 1] < q)
                {
                    k++;
                }

                d[q] = (q - v[k]) * (q - v[k]) + f[v[k]];
            }
        }

        /// <summary>Three box blurs of a radius in both directions (close to a Gaussian), edges clamped.</summary>
        internal static float[] Blur(float[] values, int n, int radius)
        {
            float[] a = (float[])values.Clone();
            var b = new float[n * n];
            for (int pass = 0; pass < 3; pass++)
            {
                BoxLine(a, b, n, radius, true);
                BoxLine(b, a, n, radius, false);
            }

            return a;
        }

        private static void BoxLine(float[] from, float[] to, int n, int radius, bool alongX)
        {
            double scale = 1.0 / (2 * radius + 1);
            for (int row = 0; row < n; row++)
            {
                double sum = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    sum += from[Index(row, Math.Clamp(k, 0, n - 1), n, alongX)];
                }

                for (int k = 0; k < n; k++)
                {
                    to[Index(row, k, n, alongX)] = (float)(sum * scale);
                    sum += from[Index(row, Math.Min(n - 1, k + radius + 1), n, alongX)] - from[Index(row, Math.Max(0, k - radius), n, alongX)];
                }
            }
        }

        private static int Index(int row, int k, int n, bool alongX)
        {
            return alongX ? row * n + k : k * n + row;
        }

        /// <summary>Highest value within a square of a radius around each cell.</summary>
        private static float[] MaxFilter(float[] values, int n, int radius)
        {
            var across = new float[n * n];
            var result = new float[n * n];
            MaxLine(values, across, n, radius, true);
            MaxLine(across, result, n, radius, false);
            return result;
        }

        private static void MaxLine(float[] from, float[] to, int n, int radius, bool alongX)
        {
            // Van Herk / Gil-Werman: maxima over blocks from the left and the right.
            int w = 2 * radius + 1;
            var left = new float[n];
            var right = new float[n];
            var line = new float[n];
            for (int row = 0; row < n; row++)
            {
                for (int k = 0; k < n; k++)
                {
                    line[k] = from[Index(row, k, n, alongX)];
                }

                for (int k = 0; k < n; k++)
                {
                    left[k] = k % w == 0 ? line[k] : Math.Max(left[k - 1], line[k]);
                }

                for (int k = n - 1; k >= 0; k--)
                {
                    right[k] = (k % w == w - 1 || k == n - 1) ? line[k] : Math.Max(right[k + 1], line[k]);
                }

                for (int k = 0; k < n; k++)
                {
                    int lo = Math.Max(0, k - radius);
                    int hi = Math.Min(n - 1, k + radius);
                    to[Index(row, k, n, alongX)] = Math.Max(right[lo], left[hi]);
                }
            }
        }

        /// <summary>Where a column stands on its coast (see <see cref="StrandAt"/>).</summary>
        public struct Strand
        {
            /// <summary>False away from the coast.</summary>
            public bool Found;

            /// <summary>Blocks inland of the wave-smoothed water line (negative out at sea).</summary>
            public double Inland;

            /// <summary>How open the coast is to the waves, 0 to 1.</summary>
            public double Exposure;

            /// <summary>How much of a beach the waves make here, 0 to 1.</summary>
            public double Beach;

            /// <summary>How far the coast is cut into cliffs, 0 to 1.</summary>
            public double Cliff;

            /// <summary>Blocks inland of the foot of the cliff the waves have cut, where there is one.</summary>
            public double InlandOfCliff;
        }

        /// <summary>A column with its shore (see <see cref="At"/>).</summary>
        public readonly struct Column
        {
            public Column(double ground, Material material, bool sea, Feature feature)
            {
                Ground = ground;
                Material = material;
                Sea = sea;
                Feature = feature;
            }

            /// <summary>Ground height relative to sea level, in blocks (unrounded).</summary>
            public double Ground { get; }

            public Material Material { get; }

            /// <summary>Whether water over the column is the sea's.</summary>
            public bool Sea { get; }

            public Feature Feature { get; }
        }

        /// <summary>One patch's coast, on its own cells (one more than it owns along each side, for reading between them).</summary>
        private sealed class Patch
        {
            public static readonly Patch None = new Patch();

            private readonly int size;

            private Patch()
            {
                Empty = true;
            }

            public Patch(int size, double originX, double originZ)
            {
                this.size = size;
                OriginX = originX;
                OriginZ = originZ;
                int count = size * size;
                Ground = new float[count];
                RawDistance = new float[count];
                SmoothDistance = new float[count];
                Exposure = new float[count];
                CliffShare = new float[count];
                BeachShare = new float[count];
                BarrierDistance = new float[count];
                BarrierShare = new float[count];
            }

            public bool Empty { get; }

            public double OriginX { get; }

            public double OriginZ { get; }

            /// <summary>The ground without shores.</summary>
            public float[] Ground { get; }

            /// <summary>Signed distance to the land's own water line, inland positive, in blocks.</summary>
            public float[] RawDistance { get; }

            /// <summary>Signed distance to the wave-smoothed water line of low coasts, in blocks.</summary>
            public float[] SmoothDistance { get; }

            public float[] Exposure { get; }

            public float[] CliffShare { get; }

            public float[] BeachShare { get; }

            /// <summary>Signed distance to the line barriers follow, landward positive, in blocks.</summary>
            public float[] BarrierDistance { get; }

            /// <summary>How fully a barrier stands here, 0 to 1 (0 in inlets and where none forms).</summary>
            public float[] BarrierShare { get; }

            public double Read(float[] values, double x, double z)
            {
                x = Math.Clamp(x, 0, size - 1.0001);
                z = Math.Clamp(z, 0, size - 1.0001);
                int x0 = (int)x;
                int z0 = (int)z;
                double fx = x - x0;
                double fz = z - z0;
                double top = values[z0 * size + x0] * (1 - fx) + values[z0 * size + x0 + 1] * fx;
                double bottom = values[(z0 + 1) * size + x0] * (1 - fx) + values[(z0 + 1) * size + x0 + 1] * fx;
                return top * (1 - fz) + bottom * fz;
            }
        }
    }
}
