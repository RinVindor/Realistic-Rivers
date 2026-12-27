using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// How hard the rock is under the mod's own land, from the same plates that raise the ranges (<see cref="Plates"/>)
    /// and make the continents (<see cref="Continents"/>), as an erodibility for the land simulation (1 for average
    /// rock, lower is harder). Streams cut deep valleys where the rock is soft and leave ridges and uplands where it is
    /// hard:
    /// <list type="bullet">
    /// <item>Where plates push together, the core of the range is hard crystalline rock (granite and gneiss brought up
    /// from depth), so the highest ground stands on it.</item>
    /// <item>On both flanks of a range lies a fold-and-thrust belt: layers of hard and soft rock folded into bands that
    /// run along the range, so valleys follow the soft bands and long ridges stand on the hard ones.</item>
    /// <item>Where a continent is pulled apart, the rift fills with soft sediment and wears into a broad low basin.</item>
    /// <item>Deep inside a continent lies an old craton: in places its hard shield rock is bare, elsewhere it is covered
    /// by flat layers of somewhat softer sedimentary rock.</item>
    /// <item>Near the coast, away from ranges, a coastal plain of soft young sediment.</item>
    /// <item>Land on oceanic crust (island arcs, hotspot islands) is hard volcanic rock.</item>
    /// <item>Scattered granite bodies (plutons) a few kilometres across stand out as hard knobs in ranges and on
    /// cratons.</item>
    /// </list>
    /// A pure function of position and seed, so every tile and thread agrees.
    /// </summary>
    /// <remarks>
    /// The picture follows the standard account of rock types by tectonic setting (e.g. Burbank and Anderson,
    /// "Tectonic Geomorphology", 2nd ed., 2012, ch. 1; Kearey, Klepeis and Vine, "Global Tectonics", 3rd ed., 2009,
    /// ch. 7, 10 and 11) and of rock strength steering incision: river erodibility falls steeply with rock strength
    /// (Sklar and Dietrich 2001, Geology 29(12), 1087-1090), and folded belts of alternating strong and weak layers wear
    /// into ridge-and-valley country, as in the Appalachian Valley and Ridge. The strengths are relative figures for game
    /// use and the sizes are scaled down to game distances and tuned on previews, not taken from the sources.
    /// </remarks>
    public sealed class Bedrock
    {
        /// <summary>Distance between neighbouring hard (or soft) bands of a fold-and-thrust belt, in blocks.</summary>
        public const double BandPeriod = 2500;

        /// <summary>Lowest erodibility given (the hardest rock).</summary>
        public const float Hardest = 0.35f;

        /// <summary>Highest erodibility given (the softest rock).</summary>
        public const float Softest = 3f;

        /// <summary>Plutons are placed one or none in each square of this side, in blocks.</summary>
        public const double PlutonSpacing = 3000;

        /// <summary>Share of those squares that hold a pluton.</summary>
        public const double PlutonShare = 0.3;

        /// <summary>
        /// Added to the logarithm of every erodibility, so land on average wears as fast as the noise it replaces
        /// (mean 1) and the land keeps about its height. Measured on previews of several seeds.
        /// </summary>
        private const double MeanShift = 0.10;

        /// <summary>Strength of the variety within one kind of rock, as a range of the logarithm of the erodibility. Tuned on previews: valleys on plains bend, and the land keeps its height.</summary>
        private const double Variety = 1.2;

        private readonly Plates plates;
        private readonly Continents continents;
        private readonly int seed;
        private readonly bool varied;

        /// <param name="plates">The world's plates.</param>
        /// <param name="continents">The world's continents, or null if the plates do not make them (all crust counts as continental, with no coast).</param>
        /// <param name="seed">World seed.</param>
        /// <param name="varied">Rock strength also varies within each kind of rock at several sizes (see <see cref="Variety"/>). False gives the rock of worlds made before 0.9.66.</param>
        public Bedrock(Plates plates, Continents continents, int seed, bool varied = false)
        {
            this.varied = varied;
            this.plates = plates;
            this.continents = continents;
            this.seed = seed;
        }

        /// <summary>The shares of each kind of ground at a position, each 0 to 1 (see <see cref="ErodibilityAt"/>).</summary>
        public readonly struct Setting
        {
            public Setting(double core, double flank, double rift, double oceanic, double craton, double coastal, double bands, double boundary)
            {
                Core = core;
                Flank = flank;
                Rift = rift;
                Oceanic = oceanic;
                Craton = craton;
                Coastal = coastal;
                Bands = bands;
                Boundary = boundary;
            }

            /// <summary>Core of a range where plates push together.</summary>
            public double Core { get; }

            /// <summary>Fold-and-thrust belt on a range's flanks.</summary>
            public double Flank { get; }

            /// <summary>Rift basin where a continent is pulled apart.</summary>
            public double Rift { get; }

            /// <summary>Oceanic crust.</summary>
            public double Oceanic { get; }

            /// <summary>Old continental interior.</summary>
            public double Craton { get; }

            /// <summary>Coastal plain.</summary>
            public double Coastal { get; }

            /// <summary>Fold bands, -1 (soft band) to 1 (hard band), before they are weighted by <see cref="Flank"/>.</summary>
            public double Bands { get; }

            /// <summary>
            /// Distance to the boundary the strongest range or folded belt here grew on, bent as its bands are, in blocks:
            /// one band follows another every <see cref="BandPeriod"/> of it. 0 where no plates push together.
            /// </summary>
            public double Boundary { get; }
        }

        /// <summary>
        /// Relative erodibility at a position, <see cref="Hardest"/> to <see cref="Softest"/>, about 1 on average.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="bands">
        /// Whether the fold bands of <see cref="BandPeriod"/> are included: grids too coarse to resolve them leave them
        /// out, which averages them away.
        /// </param>
        public float ErodibilityAt(double x, double z, bool bands)
        {
            Setting s = SettingAt(x, z);
            double log = MeanShift;

            // Hard crystalline cores of ranges.
            log -= 0.35 * s.Core;

            // Folded hard and soft layers on their flanks.
            if (bands)
            {
                log += 1.1 * s.Flank * s.Bands;
            }

            // Soft basin fill in rifts and soft young sediment on coastal plains.
            log += 0.45 * s.Rift;
            log += 0.35 * s.Coastal;

            // Volcanic rock of the ocean's islands.
            log -= 0.35 * s.Oceanic;

            // Cratons: bare shield rock in places, flat sedimentary cover elsewhere.
            double shield = ShieldAt(x, z);
            log += s.Craton * (0.12 - 0.42 * shield);

            // Granite plutons in ranges and on cratons.
            double pluton = PlutonAt(x, z);
            log -= 0.4 * pluton * Math.Min(1, s.Flank + s.Craton + 0.25) * (1 - s.Core);

            // Local variety within each kind of rock.
            log += 0.35 * (ValueNoise.Sample(seed + 509, x, z, 3000) - 0.5);
            if (varied)
            {
                // Harder and softer bodies of several sizes, which valleys and crests bend around.
                log += Variety * ((ValueNoise.Sample(seed + 511, x, z, 5200) - 0.5)
                    + 0.8 * (ValueNoise.Sample(seed + 512, x, z, 2100) - 0.5)
                    + 0.6 * (ValueNoise.Sample(seed + 513, x, z, 900) - 0.5));
            }

            return (float)Math.Clamp(Math.Exp(log), Hardest, Softest);
        }

        /// <summary>
        /// How much of the rock at a position lies in flat, undisturbed layers, 0 to 1 (see <see cref="Aridity.LayeringAt"/>):
        /// the sedimentary cover of cratons (not where their shield rock is bare), the fill of rift basins and the young
        /// layers of coastal plains; the outer edges of folded belts where the folding dies out keep a little.
        /// </summary>
        public double FlatLayersAt(double x, double z)
        {
            Setting s = SettingAt(x, z);
            double shield = ShieldAt(x, z);
            double layered = s.Craton * (1 - shield) + 0.8 * s.Rift + 0.75 * s.Coastal + 0.35 * s.Flank * (1 - Math.Abs(s.Bands));
            return Math.Clamp(layered, 0, 1);
        }

        /// <summary>
        /// How much of the rock at a position was laid down on shallow shelves and platforms, 0 to 1, and so may be
        /// limestone (see <see cref="Karst"/>): the cover of cratons, coastal plains and their shelves, and folded belts,
        /// which are old shelves pushed together; little of a rift's fill, and none of ranges' cores, bare shield rock or
        /// oceanic crust.
        /// </summary>
        public double ShelfRockAt(double x, double z)
        {
            Setting s = SettingAt(x, z);
            double shield = ShieldAt(x, z);
            return Math.Clamp(s.Craton * (1 - shield) + 0.9 * s.Coastal + 0.8 * s.Flank + 0.2 * s.Rift, 0, 1);
        }

        /// <summary>How far the shield rock of an old continent is bare of its cover at a position, 0 to 1 (it matters by <see cref="Setting.Craton"/>).</summary>
        public double ShieldAt(double x, double z)
        {
            return Smooth((ValueNoise.Sample(seed + 503, x, z, 0.7 * plates.Spacing) - 0.45) / 0.2);
        }

        /// <summary>A few words on the rock at a position, for reports: its main kind and its erodibility.</summary>
        public string Describe(double x, double z)
        {
            Setting s = SettingAt(x, z);
            float erodibility = ErodibilityAt(x, z, true);
            string kind = "plain rock";
            double most = 0.25;
            void Consider(double share, string name)
            {
                if (share > most)
                {
                    most = share;
                    kind = name;
                }
            }

            Consider(s.Core, "crystalline core of a range");
            Consider(s.Flank, s.Bands * s.Flank > 0.2 ? "hard band of a folded belt" : s.Bands * s.Flank < -0.2 ? "soft band of a folded belt" : "folded belt");
            Consider(s.Rift, "rift basin sediment");
            Consider(s.Oceanic, "volcanic rock of oceanic crust");
            Consider(s.Craton, "old continental interior");
            Consider(s.Coastal, "coastal plain sediment");
            if (PlutonAt(x, z) > 0.5 && s.Core < 0.5)
            {
                kind = "granite pluton";
            }

            string hardness = erodibility < 0.75f ? "hard" : erodibility > 1.33f ? "soft" : "average";
            return $"{kind}, {hardness} (erodibility {erodibility:0.##}, 1 is average)";
        }

        /// <summary>The kinds of ground at a position (see <see cref="Setting"/>).</summary>
        public Setting SettingAt(double x, double z)
        {
            Span<double> distances = stackalloc double[Plates.Neighbours];
            Span<double> crust = stackalloc double[Plates.Neighbours];
            plates.Around(x, z, distances, out int cellX, out int cellZ, out double best);
            double second = double.MaxValue;
            for (int i = 0; i < Plates.Neighbours; i++)
            {
                if (distances[i] > best && distances[i] < second)
                {
                    second = distances[i];
                }
            }

            double beltWidth = plates.BeltWidth;
            double reach = beltWidth / 2;

            // Crust of the plates here, weighted by closeness as the continents weigh it.
            double weights = 0;
            double level = 0;
            for (int i = 0; i < Plates.Neighbours; i++)
            {
                double near = distances[i] - best;
                if (near > 6 * reach)
                {
                    continue;
                }

                crust[i] = continents?.Crust(cellX + (i % 5) - 2, cellZ + (i / 5) - 2) ?? 1;
                double weight = Math.Exp(-near / reach);
                weights += weight;
                level += weight * crust[i];
            }

            level /= weights;

            double core = 0;
            double flank = 0;
            double rift = 0;
            double bandSum = 0;
            double bandWeight = 0;
            double boundary = 0;
            double strongest = 0;
            double bendShift = 600 * 2 * (ValueNoise.Sample(seed + 511, x, z, 4000) - 0.5);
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
                    // How near the point is to lying between exactly these two plates, leaving out its distance from their
                    // boundary (the belts below set that; the uplift's own weight falls off within about a quarter of a
                    // belt width of the boundary, too narrow for a range's flanks): full for the nearest plate and the
                    // next nearest, falling off for plates farther than those, whose bisector is not a real boundary here.
                    double near = Math.Min(distances[i], distances[j]) - best;
                    double far = Math.Max(distances[i], distances[j]) - second;
                    double pair = Math.Exp(-2 * (near + far) / reach);
                    if (closing > 0)
                    {
                        double push = Math.Min(1, closing / 0.8) * pair;
                        double inner = Gauss(toBoundary, 0.4 * beltWidth);
                        double outer = Gauss(toBoundary, 1.5 * beltWidth);
                        double belt = Math.Max(0, outer - inner) * push;
                        core += inner * push;
                        flank += belt;

                        // Bands run along the boundary (distance to it sets the phase), bent and pinched by noise.
                        double phase = 2 * Math.PI * (toBoundary + bendShift) / BandPeriod;
                        bandSum += belt * Math.Tanh(2.5 * Math.Sin(phase));
                        bandWeight += belt;
                        if (belt + inner * push > strongest)
                        {
                            strongest = belt + inner * push;
                            boundary = toBoundary + bendShift;
                        }
                    }
                    else
                    {
                        double continental = (1 + crust[i]) * (1 + crust[j]) / 4;
                        rift += Gauss(toBoundary, 0.5 * beltWidth) * Math.Min(1, -closing / 0.8) * pair * continental;
                    }
                }
            }

            core = Math.Min(1, core);
            flank = Math.Min(1 - core, flank);
            rift = Math.Min(1 - core - flank, rift);
            double oceanic = Math.Clamp((1 - level) / 2, 0, 1);
            double inland = continents?.InlandDistanceAt(x, z) ?? Continents.InlandCap;
            double free = Math.Max(0, 1 - core - flank - rift) * (1 - oceanic);
            double craton = free * Smooth((inland - Continents.InlandFrom) / (Continents.InlandTo - Continents.InlandFrom));
            double coastal = continents == null ? 0 : free * (1 - Smooth((inland - 1000) / 3000));

            // Some stretches of a belt are folded tightly, others hardly at all.
            double folding = Smooth((ValueNoise.Sample(seed + 513, x, z, 6000) - 0.25) / 0.3);
            double bands = bandWeight > 0 ? folding * bandSum / bandWeight : 0;
            return new Setting(core, flank, rift, oceanic, craton, coastal, bands, boundary);
        }

        /// <summary>How far a position is inside a pluton: 1 well inside, easing to 0 at its rim.</summary>
        public double PlutonAt(double x, double z)
        {
            int cellX = (int)Math.Floor(x / PlutonSpacing);
            int cellZ = (int)Math.Floor(z / PlutonSpacing);

            // Rims wander, so plutons are rounded but not circles.
            double wobble = 1 + 0.5 * (ValueNoise.Sample(seed + 517, x, z, 700) - 0.5);
            double inside = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = cellX + dx;
                    int cz = cellZ + dz;
                    if (ValueNoise.Hash(seed + 519, cx, cz) >= PlutonShare)
                    {
                        continue;
                    }

                    double px = (cx + 0.2 + 0.6 * ValueNoise.Hash(seed + 521, cx, cz)) * PlutonSpacing;
                    double pz = (cz + 0.2 + 0.6 * ValueNoise.Hash(seed + 523, cx, cz)) * PlutonSpacing;
                    double radius = 400 + 800 * ValueNoise.Hash(seed + 525, cx, cz);
                    double distance = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz)) * wobble;
                    inside = Math.Max(inside, Smooth((radius - distance) / (0.35 * radius)));
                }
            }

            return inside;
        }

        private static double Gauss(double distance, double width)
        {
            double t = distance / width;
            return Math.Exp(-t * t);
        }

        /// <summary>Smoothstep of a value clamped to 0..1.</summary>
        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
