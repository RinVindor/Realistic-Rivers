using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Volcanoes on the mod's own land, placed by the plates (<see cref="Continents.VolcanismAt"/>) and shaped at block
    /// scale on top of the simulated land, the way the waves shape the coasts: steep stratovolcanoes with summit craters
    /// along island and continental arcs, broad shield volcanoes over ocean hotspots, calderas (a ring of cliffs around a
    /// sunken floor, often with a lake) in arcs and over plumes under continents, and fields of small cinder cones in
    /// arcs and rifts. Each volcano is young (smooth and sharp), worn (gullies down its sides) or old (cut up by deep
    /// gullies, lower, its crater gone, sometimes only its rocky core left standing). A pure function of position and
    /// seed, like the plates; the land under a volcano is read only to keep it off big streams and to set crater lakes.
    /// </summary>
    /// <remarks>
    /// Shapes and settings: Schmincke, "Volcanism", 2004, ch. 7 to 9 (stratovolcanoes, shields, calderas, scoria cones);
    /// Francis and Oppenheimer, "Volcanoes", 2nd ed., 2004, ch. 6 to 10. Concave stratovolcano flanks steepening to
    /// about 30° near the summit and straight scoria cones at about 30° with crater widths about 0.4 of the base: Wood
    /// (1980), "Morphometric evolution of cinder cones", Journal of Volcanology and Geothermal Research 7, 387-413.
    /// Radial gullies deepening with age: Ollier, "Volcanoes", 1988. Sizes are scaled down to game distances and, like
    /// how often each kind appears, tuned on offline previews, not taken from the sources.
    /// </remarks>
    public sealed class Volcanoes
    {
        /// <summary>Kinds of volcano.</summary>
        public enum Kind
        {
            /// <summary>A steep cone of layered lava and ash with a summit crater.</summary>
            Stratovolcano,

            /// <summary>A broad, gentle dome of runny lava, often with a pit crater on top.</summary>
            Shield,

            /// <summary>A ring of cliffs around a sunken floor, left where a volcano emptied and collapsed.</summary>
            Caldera,

            /// <summary>A group of small, steep cinder cones, each with a crater.</summary>
            CinderField,
        }

        /// <summary>How long a volcano has stood since it last erupted, and so how worn it is.</summary>
        public enum Age
        {
            /// <summary>Smooth and sharp, its crater whole.</summary>
            Young,

            /// <summary>Gullies run down its sides.</summary>
            Worn,

            /// <summary>Lower, cut up by deep gullies, its crater gone; sometimes only its rocky core stands.</summary>
            Old,
        }

        /// <summary>The rock a volcano is built of.</summary>
        public enum Rock
        {
            /// <summary>Not volcanic.</summary>
            None,

            /// <summary>Andesite, of arc volcanoes and calderas.</summary>
            Andesite,

            /// <summary>Basalt, of shields, hotspots, rifts and cinder cones.</summary>
            Basalt,
        }

        /// <summary>Side of the cells arc and rift volcanoes are placed on, in blocks: at most one volcano each.</summary>
        public const int SmallCell = 1600;

        /// <summary>Side of the cells hotspot volcanoes are placed on, in blocks.</summary>
        public const int BigCell = 8000;

        /// <summary>Side of the squares the volcanoes reaching each are listed for, in blocks.</summary>
        public const int Patch = 512;

        /// <summary>Farthest an arc or rift volcano reaches from its centre, in blocks.</summary>
        public const double SmallReach = 2600;

        /// <summary>Farthest a hotspot volcano reaches from its centre, in blocks.</summary>
        public const double BigReach = 6000;

        /// <summary>Steepness of a stratovolcano's flank profile: the summit slope is about this many times height over radius.</summary>
        public const double StratoCurve = 5;

        /// <summary>Most volcanoes asked for, as a multiple of the default (the config's amount times the world's geologic activity).</summary>
        public const double MaxAmount = 6;

        /// <summary>The game's geologic activity world setting at its default, "Rare", for which volcanoes are as many as the config's amount says.</summary>
        public const double DefaultGeologicActivity = 0.05;

        /// <summary>How far a volcano's heat reaches, as a multiple of its radius (see <see cref="HeatAt"/>).</summary>
        public const double HeatReach = 1.3;

        /// <summary>Least depth, in blocks, of the volcanic rock under a volcano's surface.</summary>
        public const int MinRockDepth = 4;

        /// <summary>Possible sites along each side of a big cell.</summary>
        private const int SitesPerBigCell = 5;
        private const int MaxPatches = 400000;

        private readonly int seed;
        private readonly Continents continents;
        private readonly double verticalScale;
        private readonly double amount;
        private readonly Func<Volcano, bool> siteAllowed;
        private readonly ConcurrentDictionary<long, Retried<Volcano>> rawSmall = new ConcurrentDictionary<long, Retried<Volcano>>();
        private readonly ConcurrentDictionary<long, Retried<Volcano>> rawBig = new ConcurrentDictionary<long, Retried<Volcano>>();
        private readonly ConcurrentDictionary<long, Retried<Volcano>> placedSmall = new ConcurrentDictionary<long, Retried<Volcano>>();
        private readonly ConcurrentDictionary<long, Retried<Volcano>> placedBig = new ConcurrentDictionary<long, Retried<Volcano>>();
        private readonly ConcurrentDictionary<long, Volcano[]> patches = new ConcurrentDictionary<long, Volcano[]>();

        /// <param name="seed">World seed.</param>
        /// <param name="continents">The plates' continents, which say where volcanoes are fed.</param>
        /// <param name="verticalScale">World height over 256: volcanoes stand taller in taller worlds.</param>
        /// <param name="amount">How many volcanoes, 1 by default, 0 for none, up to <see cref="MaxAmount"/>.</param>
        /// <param name="siteAllowed">
        /// Says whether a volcano may stand where it was placed (for instance, not on a big stream, which it would dam),
        /// or null to allow every site. Called once per volcano, from any thread.
        /// </param>
        public Volcanoes(int seed, Continents continents, double verticalScale, double amount = 1, Func<Volcano, bool> siteAllowed = null)
        {
            this.seed = seed;
            this.continents = continents;
            this.verticalScale = verticalScale;
            this.amount = Math.Clamp(amount, 0, MaxAmount);
            this.siteAllowed = siteAllowed;
        }

        /// <summary>A single cinder cone of a field.</summary>
        public readonly struct Cone
        {
            public Cone(double x, double z, double radius, double height, Age age)
            {
                X = x;
                Z = z;
                Radius = radius;
                Height = height;
                Age = age;
            }

            public double X { get; }
            public double Z { get; }
            public double Radius { get; }
            public double Height { get; }
            public Age Age { get; }
        }

        /// <summary>One volcano: where it stands, what it is and its size.</summary>
        public sealed class Volcano
        {
            /// <summary>Stable number of the volcano, from its cell.</summary>
            public long Id { get; internal set; }

            public Kind Kind { get; internal set; }
            public Age Age { get; internal set; }
            public Continents.VolcanicSetting Setting { get; internal set; }
            public Rock Rock { get; internal set; }

            /// <summary>Centre, in blocks.</summary>
            public double X { get; internal set; }

            public double Z { get; internal set; }

            /// <summary>Farthest the volcano raises the land from its centre, in blocks.</summary>
            public double Radius { get; internal set; }

            /// <summary>Height of the summit (or a caldera's rim) above the land around it, in blocks.</summary>
            public double Height { get; internal set; }

            /// <summary>Radius of the summit crater, or a caldera's rim, in blocks; 0 for none.</summary>
            public double CraterRadius { get; internal set; }

            /// <summary>Depth of the summit crater below its rim, or of a caldera's floor below the land around it, in blocks.</summary>
            public double CraterDepth { get; internal set; }

            /// <summary>Whether water stands in the crater or caldera.</summary>
            public bool CraterLake { get; internal set; }

            /// <summary>How far up from the crater floor to its lowest rim the lake fills, 0 to 1.</summary>
            public double LakeFill { get; internal set; }

            /// <summary>Radius of the rocky core left standing on an old volcano, in blocks, or 0.</summary>
            public double NeckRadius { get; internal set; }

            /// <summary>Height of that core above the land around it, in blocks.</summary>
            public double NeckHeight { get; internal set; }

            /// <summary>The cones of a cinder field.</summary>
            public Cone[] Cones { get; internal set; } = Array.Empty<Cone>();

            internal double Priority { get; set; }
            internal int Seed { get; set; }

            /// <summary>Plain name of the kind, for messages.</summary>
            public string Name => Kind switch
            {
                Kind.Stratovolcano => "stratovolcano",
                Kind.Shield => "shield volcano",
                Kind.Caldera => "caldera",
                _ => "cinder cone field",
            };
        }

        /// <summary>What the volcanoes do to one column.</summary>
        public readonly struct Column
        {
            public Column(double raise, Volcano volcano, Rock rock, int rockDepth, bool scoria, bool inCrater, double flatten = 0)
            {
                Flatten = flatten;
                Raise = raise;
                Volcano = volcano;
                Rock = rock;
                RockDepth = rockDepth;
                Scoria = scoria;
                InCrater = inCrater;
            }

            /// <summary>
            /// Share, 0 to 1, by which the land under the column is levelled to the volcano's own floor before
            /// <see cref="Raise"/> is added: 1 on a caldera's floor, so it lies flat whatever hills it swallowed.
            /// </summary>
            public double Flatten { get; }

            /// <summary>Blocks the ground is raised by (lowered, where negative: a caldera's floor).</summary>
            public double Raise { get; }

            /// <summary>The volcano that shapes the column most, or null.</summary>
            public Volcano Volcano { get; }

            /// <summary>Rock of the column's top <see cref="RockDepth"/> blocks.</summary>
            public Rock Rock { get; }

            public int RockDepth { get; }

            /// <summary>Whether the surface is loose cinder (scoria) of a young cone.</summary>
            public bool Scoria { get; }

            /// <summary>Whether the column lies inside the crater or caldera of <see cref="Volcano"/>, where its lake may stand.</summary>
            public bool InCrater { get; }
        }

        /// <summary>What the volcanoes do to a column at a block position.</summary>
        public Column At(double x, double z)
        {
            if (amount <= 0)
            {
                return default;
            }

            Volcano[] near = PatchAt((int)Math.Floor(x / Patch), (int)Math.Floor(z / Patch));
            if (near.Length == 0)
            {
                return default;
            }

            double best = 0;
            Volcano top = null;
            bool scoria = false;
            bool inCrater = false;
            bool core = false;
            double flatten = 0;
            foreach (Volcano v in near)
            {
                double dx = x - v.X;
                double dz = z - v.Z;
                double r = Math.Sqrt(dx * dx + dz * dz);
                if (r >= v.Radius)
                {
                    continue;
                }

                (double raise, bool loose, bool crater, double level) = Shape(v, x, z, r);
                core |= (r < 0.85 * v.Radius && v.Kind != Kind.CinderField) || raise > 0.5;
                if (top == null || raise > best)
                {
                    best = raise;
                    top = v;
                    scoria = loose;
                    inCrater = crater;
                    flatten = level;
                }
            }

            if (top == null)
            {
                return default;
            }

            if (!core && best < 0.5)
            {
                return new Column(best, null, Rock.None, 0, false, false);
            }

            int depth = (int)Math.Ceiling(Math.Max(best, 0) + MinRockDepth);
            return new Column(best, top, top.Rock, depth, scoria, inCrater, flatten);
        }

        /// <summary>
        /// How many volcanoes a world gets, as a multiple of the default: the config's amount, scaled by the game's
        /// geologic activity world setting around its default ("Rare" keeps the config's amount; "Uncommon" gives about
        /// 1.4 times as many, "Common" 2 times, "Very common" 2.8 times; "None" gives none), as the square root of the
        /// setting over its default.
        /// </summary>
        public static double AmountFor(double configAmount, double geologicActivity)
        {
            if (geologicActivity <= 0 || configAmount <= 0)
            {
                return 0;
            }

            return Math.Min(MaxAmount, configAmount * Math.Sqrt(geologicActivity / DefaultGeologicActivity));
        }

        /// <summary>
        /// How hot the ground is under a block position, 0 to 1, from the volcanoes around: 1 on and near a young
        /// volcano, less on worn and old ones, falling to 0 a little past its foot. The game's hot springs and the lava
        /// and hot water trickling in its caves gather where this is high (see <c>Vanilla.VolcanicHeatLayer</c>).
        /// </summary>
        public double HeatAt(double x, double z)
        {
            if (amount <= 0)
            {
                return 0;
            }

            double heat = 0;
            foreach (Volcano v in PatchAt((int)Math.Floor(x / Patch), (int)Math.Floor(z / Patch)))
            {
                double r = Math.Sqrt((x - v.X) * (x - v.X) + (z - v.Z) * (z - v.Z));
                double strength = v.Age == Age.Young ? 1 : v.Age == Age.Worn ? 0.8 : 0.55;
                double near = 1 - Smooth((r - 0.7 * v.Radius) / ((HeatReach - 0.7) * v.Radius));
                heat = Math.Max(heat, strength * near);
            }

            return heat;
        }

        /// <summary>Share of a volcano's radius out to which its middle is fully hot (see <see cref="CoreHeatAt"/>).</summary>
        public const double CoreFull = 0.3;

        /// <summary>Share of a volcano's radius at which its middle's heat has fallen to 0.</summary>
        public const double CoreEdge = 0.6;

        /// <summary>
        /// How hot the middle of a volcano is under a block position, 0 to 1: like <see cref="HeatAt"/> (and as strong for
        /// young, worn and old volcanoes) out to <see cref="CoreFull"/> of the radius, falling to 0 at <see cref="CoreEdge"/>.
        /// Where the game's cave lava and hot springs belong: under the volcano itself, not the whole country around it.
        /// </summary>
        public double CoreHeatAt(double x, double z)
        {
            return CoreHeatAt(x, z, double.PositiveInfinity, double.PositiveInfinity);
        }

        /// <summary>Most blocks from a volcano's centre at which its vent is fully hot (see <see cref="VentHeatAt"/>).</summary>
        public const double VentFull = 96;

        /// <summary>Blocks from a volcano's centre at which its vent's heat has fallen to 0 (see <see cref="VentHeatAt"/>).</summary>
        public const double VentEdge = 224;

        /// <summary>
        /// As <see cref="CoreHeatAt"/>, but fully hot only out to <see cref="VentFull"/> blocks and gone by
        /// <see cref="VentEdge"/>, however wide the volcano: the vent itself. A large shield's middle (half its radius) is
        /// kilometres across, and the game's cave lava over all of it took seconds of lighting per chunk column.
        /// </summary>
        public double VentHeatAt(double x, double z)
        {
            return CoreHeatAt(x, z, VentFull, VentEdge);
        }

        private double CoreHeatAt(double x, double z, double fullCap, double edgeCap)
        {
            if (amount <= 0)
            {
                return 0;
            }

            double heat = 0;
            foreach (Volcano v in PatchAt((int)Math.Floor(x / Patch), (int)Math.Floor(z / Patch)))
            {
                double r = Math.Sqrt((x - v.X) * (x - v.X) + (z - v.Z) * (z - v.Z));
                double strength = v.Age == Age.Young ? 1 : v.Age == Age.Worn ? 0.8 : 0.55;
                double full = Math.Min(CoreFull * v.Radius, fullCap);
                double edge = Math.Min(CoreEdge * v.Radius, edgeCap);
                double near = 1 - Smooth((r - full) / (edge - full));
                heat = Math.Max(heat, strength * near);
            }

            return heat;
        }

        /// <summary>Every volcano whose centre lies within a distance of a block position, nearest first.</summary>
        public List<Volcano> Near(double x, double z, double radius)
        {
            var found = new List<Volcano>();
            if (amount <= 0)
            {
                return found;
            }

            Collect(x - radius, z - radius, x + radius, z + radius, 0, found);
            found.RemoveAll(v => (v.X - x) * (v.X - x) + (v.Z - z) * (v.Z - z) > radius * radius);
            found.Sort((a, b) => ((a.X - x) * (a.X - x) + (a.Z - z) * (a.Z - z)).CompareTo((b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z)));
            return found;
        }

        private Volcano[] PatchAt(int px, int pz)
        {
            long key = Key(px, pz);
            if (patches.TryGetValue(key, out Volcano[] list))
            {
                return list;
            }

            var found = new List<Volcano>();
            Collect((double)px * Patch, (double)pz * Patch, (double)(px + 1) * Patch, (double)(pz + 1) * Patch, 1, found);
            list = found.Count == 0 ? Array.Empty<Volcano>() : found.ToArray();
            if (patches.Count > MaxPatches)
            {
                patches.Clear();
            }

            patches[key] = list;
            return list;
        }

        /// <summary>Adds the placed volcanoes that reach a block rectangle (by their radius, plus a margin).</summary>
        private void Collect(double minX, double minZ, double maxX, double maxZ, double margin, List<Volcano> found)
        {
            CollectGrid(minX, minZ, maxX, maxZ, margin, SmallCell, SmallReach, RawSmall, PlacedSmall, found);
            CollectGrid(minX, minZ, maxX, maxZ, margin, BigCell, BigReach, RawBig, PlacedBig, found);
        }

        /// <remarks>
        /// Candidates are checked against the rectangle before they are placed, so the land is asked about (and built
        /// for) only the volcanoes that can reach it.
        /// </remarks>
        private static void CollectGrid(double minX, double minZ, double maxX, double maxZ, double margin, int cell, double reach, Func<int, int, Volcano> raw, Func<int, int, Volcano> placed, List<Volcano> found)
        {
            // Listed out to the reach of their heat (see HeatAt), a little past their foot.
            reach *= HeatReach;
            int x0 = (int)Math.Floor((minX - reach) / cell);
            int x1 = (int)Math.Floor((maxX + reach) / cell);
            int z0 = (int)Math.Floor((minZ - reach) / cell);
            int z1 = (int)Math.Floor((maxZ + reach) / cell);
            for (int cz = z0; cz <= z1; cz++)
            {
                for (int cx = x0; cx <= x1; cx++)
                {
                    Volcano v = raw(cx, cz);
                    if (v == null)
                    {
                        continue;
                    }

                    double dx = Math.Max(0, Math.Max(minX - v.X, v.X - maxX));
                    double dz = Math.Max(0, Math.Max(minZ - v.Z, v.Z - maxZ));
                    if ((margin == 0 || dx * dx + dz * dz < (HeatReach * v.Radius + margin) * (HeatReach * v.Radius + margin)) && placed(cx, cz) != null)
                    {
                        found.Add(v);
                    }
                }
            }
        }

        /// <summary>A square's volcano to build when first asked for; apart from the look-ups, which make nothing when it is there.</summary>
        private static Retried<Volcano> Later(Func<int, int, Volcano> build, int cx, int cz)
        {
            return new Retried<Volcano>(() => build(cx, cz));
        }

        private Volcano PlacedSmall(int cx, int cz)
        {
            return placedSmall.GetOrAdd(Key(cx, cz), static (_, at) => Later(at.Self.PlaceSmall, at.X, at.Z), (Self: this, X: cx, Z: cz)).Value;
        }

        private Volcano PlacedBig(int cx, int cz)
        {
            return placedBig.GetOrAdd(Key(cx, cz), static (_, at) => Later(at.Self.PlaceBig, at.X, at.Z), (Self: this, X: cx, Z: cz)).Value;
        }

        private Volcano RawSmall(int cx, int cz)
        {
            return rawSmall.GetOrAdd(Key(cx, cz), static (_, at) => Later(at.Self.CandidateSmall, at.X, at.Z), (Self: this, X: cx, Z: cz)).Value;
        }

        private Volcano RawBig(int cx, int cz)
        {
            return rawBig.GetOrAdd(Key(cx, cz), static (_, at) => Later(at.Self.CandidateBig, at.X, at.Z), (Self: this, X: cx, Z: cz)).Value;
        }

        /// <summary>
        /// A small cell's volcano, if its candidate is not crowded out: a neighbouring candidate of higher priority too
        /// close, or a hotspot volcano it would stand on. Then the land is asked whether the site will do.
        /// </summary>
        private Volcano PlaceSmall(int cx, int cz)
        {
            Volcano v = RawSmall(cx, cz);
            if (v == null)
            {
                return null;
            }

            int span = (int)Math.Ceiling(2 * SmallReach / SmallCell);
            for (int dz = -span; dz <= span; dz++)
            {
                for (int dx = -span; dx <= span; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    Volcano other = RawSmall(cx + dx, cz + dz);
                    if (other != null && other.Priority > v.Priority && Crowded(v, other))
                    {
                        return null;
                    }
                }
            }

            int bx = (int)Math.Floor(v.X / BigCell);
            int bz = (int)Math.Floor(v.Z / BigCell);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Volcano big = RawBig(bx + dx, bz + dz);
                    if (big != null && Crowded(v, big))
                    {
                        return null;
                    }
                }
            }

            return siteAllowed == null || siteAllowed(v) ? v : null;
        }

        private Volcano PlaceBig(int cx, int cz)
        {
            Volcano v = RawBig(cx, cz);
            if (v == null)
            {
                return null;
            }

            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Volcano other = (dx == 0 && dz == 0) ? null : RawBig(cx + dx, cz + dz);
                    if (other != null && other.Priority > v.Priority && Crowded(v, other))
                    {
                        return null;
                    }
                }
            }

            return siteAllowed == null || siteAllowed(v) ? v : null;
        }

        /// <summary>Whether two volcanoes stand too close: their flanks may overlap a little, not their cores.</summary>
        private static bool Crowded(Volcano a, Volcano b)
        {
            double dx = a.X - b.X;
            double dz = a.Z - b.Z;
            double gap = 0.6 * (a.Radius + b.Radius);
            return dx * dx + dz * dz < gap * gap;
        }

        /// <summary>The volcano a small cell would hold, before crowding: arcs and rifts.</summary>
        private Volcano CandidateSmall(int cx, int cz)
        {
            double x = (cx + 0.15 + 0.7 * ValueNoise.Hash(seed + 7101, cx, cz)) * SmallCell;
            double z = (cz + 0.15 + 0.7 * ValueNoise.Hash(seed + 7103, cx, cz)) * SmallCell;
            (Continents.VolcanicSetting setting, double strength) = continents.VolcanismAt(x, z);
            double chance = setting switch
            {
                Continents.VolcanicSetting.IslandArc => 0.6 * Math.Min(1, 1.5 * strength),
                Continents.VolcanicSetting.ContinentalArc => 0.5 * Math.Min(1, 1.6 * strength),
                Continents.VolcanicSetting.Rift => 0.35 * Math.Min(1, 2 * strength),
                _ => 0,
            };

            if (chance * amount <= ValueNoise.Hash(seed + 7105, cx, cz) || setting != Continents.VolcanicSetting.IslandArc && continents.ElevationAt(x, z) < 0.05)
            {
                return null;
            }

            var rng = new Picker(seed + 7107, cx, cz);
            var v = new Volcano { Id = Key(cx, cz) * 2, X = x, Z = z, Setting = setting, Priority = strength + 0.3 * rng.Next(), Seed = (int)(Key(cx, cz) % int.MaxValue) ^ seed };
            double pick = rng.Next();
            switch (setting)
            {
                case Continents.VolcanicSetting.IslandArc:
                    v.Kind = pick < 0.72 ? Kind.Stratovolcano : pick < 0.85 ? Kind.Caldera : Kind.CinderField;
                    v.Rock = Rock.Andesite;
                    break;
                case Continents.VolcanicSetting.ContinentalArc:
                    v.Kind = pick < 0.62 ? Kind.Stratovolcano : pick < 0.72 ? Kind.Caldera : Kind.CinderField;
                    v.Rock = Rock.Andesite;
                    break;
                default:
                    v.Kind = pick < 0.6 ? Kind.CinderField : pick < 0.8 ? Kind.Shield : Kind.Stratovolcano;
                    v.Rock = Rock.Basalt;
                    break;
            }

            Size(v, rng, small: true);
            return v;
        }

        /// <summary>The volcano a big cell would hold, before crowding: hotspots, at the strongest of a few points.</summary>
        private Volcano CandidateBig(int cx, int cz)
        {
            double bestStrength = 0;
            double bx = 0;
            double bz = 0;
            Continents.VolcanicSetting bestSetting = Continents.VolcanicSetting.None;
            for (int i = 0; i < SitesPerBigCell * SitesPerBigCell; i++)
            {
                double x = (cx + (i % SitesPerBigCell + 0.2 + 0.6 * ValueNoise.Hash(seed + 7201 + i, cx, cz)) / SitesPerBigCell) * BigCell;
                double z = (cz + (i / SitesPerBigCell + 0.2 + 0.6 * ValueNoise.Hash(seed + 7301 + i, cx, cz)) / SitesPerBigCell) * BigCell;
                (Continents.VolcanicSetting setting, double strength) = continents.VolcanismAt(x, z);
                if ((setting == Continents.VolcanicSetting.OceanHotspot || setting == Continents.VolcanicSetting.LandHotspot) && strength > bestStrength)
                {
                    bestStrength = strength;
                    bestSetting = setting;
                    bx = x;
                    bz = z;
                }
            }

            double chance = bestSetting == Continents.VolcanicSetting.OceanHotspot ? 0.6 * Math.Min(1, 3 * bestStrength) : 0.8 * Math.Min(1, 3 * bestStrength);
            if (bestSetting == Continents.VolcanicSetting.None || chance * amount <= ValueNoise.Hash(seed + 7205, cx, cz))
            {
                return null;
            }

            if (bestSetting == Continents.VolcanicSetting.LandHotspot && continents.ElevationAt(bx, bz) < 0.05)
            {
                return null;
            }

            var rng = new Picker(seed + 7207, cx, cz);
            var v = new Volcano
            {
                Id = Key(cx, cz) * 2 + 1,
                X = bx,
                Z = bz,
                Setting = bestSetting,
                Priority = bestStrength + 0.3 * rng.Next(),
                Seed = (int)(Key(cx, cz) % int.MaxValue) ^ (seed * 31),
                Kind = bestSetting == Continents.VolcanicSetting.OceanHotspot ? Kind.Shield : Kind.Caldera,
                Rock = bestSetting == Continents.VolcanicSetting.OceanHotspot ? Rock.Basalt : Rock.Andesite,
            };

            Size(v, rng, small: false);
            return v;
        }

        /// <summary>Picks a volcano's age and size, in blocks (heights for a world 256 high, scaled to this one).</summary>
        private void Size(Volcano v, Picker rng, bool small)
        {
            double a = rng.Next();
            v.Age = a < 0.35 ? Age.Young : a < 0.75 ? Age.Worn : Age.Old;
            double h = verticalScale;
            switch (v.Kind)
            {
                case Kind.Stratovolcano:
                    v.Radius = 1100 + 1100 * rng.Next();
                    v.Height = (70 + 50 * rng.Next()) * h;
                    v.CraterRadius = 80 + 0.07 * v.Radius * rng.Next();
                    v.CraterDepth = (10 + 14 * rng.Next()) * h;
                    v.CraterLake = v.Age == Age.Young && rng.Next() < 0.3;
                    break;
                case Kind.Shield:
                    v.Radius = small ? 1800 + 1200 * rng.Next() : 3800 + 2000 * rng.Next();
                    v.Height = small ? (25 + 20 * rng.Next()) * h : (55 + 35 * rng.Next()) * h;
                    v.CraterRadius = v.Age == Age.Old ? 0 : (small ? 120 : 250) + 250 * rng.Next();
                    v.CraterDepth = (8 + 12 * rng.Next()) * h;
                    v.CraterLake = false;
                    break;
                case Kind.Caldera:
                    v.CraterRadius = small ? 700 + 600 * rng.Next() : 2000 + 1600 * rng.Next();
                    v.Radius = v.CraterRadius * (small ? 1.9 : 1.5);
                    v.Height = (small ? 30 + 25 * rng.Next() : 22 + 20 * rng.Next()) * h;
                    v.CraterDepth = (2 + 10 * rng.Next()) * h;
                    v.CraterLake = rng.Next() < 0.7;
                    break;
                default:
                    double fieldRadius = 700 + 800 * rng.Next();
                    int count = 4 + (int)(7 * rng.Next());
                    var cones = new List<Cone>();
                    double reach = 0;
                    for (int i = 0; i < count * 3 && cones.Count < count; i++)
                    {
                        double angle = rng.Next() * 2 * Math.PI;
                        double distance = fieldRadius * Math.Sqrt(rng.Next());
                        double radius = 70 + 100 * rng.Next();
                        double x = v.X + Math.Cos(angle) * distance;
                        double z = v.Z + Math.Sin(angle) * distance;
                        bool apart = true;
                        foreach (Cone c in cones)
                        {
                            double gap = 0.8 * (c.Radius + radius);
                            if ((c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z) < gap * gap)
                            {
                                apart = false;
                                break;
                            }
                        }

                        if (!apart)
                        {
                            continue;
                        }

                        // Cinder cones keep their real steepness, so their height goes with their width, not the world's height.
                        double age = rng.Next();
                        Age coneAge = age < 0.5 ? Age.Young : age < 0.85 ? Age.Worn : Age.Old;
                        cones.Add(new Cone(x, z, radius, radius * (0.42 + 0.12 * rng.Next()), coneAge));
                        reach = Math.Max(reach, distance + radius);
                    }

                    v.Cones = cones.ToArray();
                    v.Radius = reach + 1;
                    v.Height = 0;
                    foreach (Cone c in cones)
                    {
                        v.Height = Math.Max(v.Height, c.Height);
                    }

                    v.Age = Age.Young;
                    break;
            }

            v.LakeFill = v.CraterLake ? 0.45 + 0.45 * rng.Next() : 0;
            if (v.Age == Age.Old && v.Kind == Kind.Stratovolcano && rng.Next() < 0.5)
            {
                v.NeckRadius = 45 + 45 * rng.Next();
                v.NeckHeight = 0.62 * v.Height;
            }
        }

        /// <summary>
        /// Lowers a volcano to fit in the room above the land it stands on, in blocks, keeping its shape; false where
        /// less than half of it would fit, so it is better left out. Cinder cones keep their height (their steepness is
        /// fixed); a field whose tallest cone does not fit is left out.
        /// </summary>
        public static bool FitUnder(Volcano volcano, double room)
        {
            if (volcano.Height <= room)
            {
                return true;
            }

            if (volcano.Kind == Kind.CinderField || room < 0.5 * volcano.Height)
            {
                return false;
            }

            double share = room / volcano.Height;
            volcano.Height *= share;
            volcano.CraterDepth *= share;
            volcano.NeckHeight *= share;
            return true;
        }

        /// <summary>
        /// A volcano's raise at a column r blocks from its centre, whether it is loose cinder, whether it is in the
        /// crater, and how much the land under it is levelled (see <see cref="Column.Flatten"/>).
        /// </summary>
        private (double Raise, bool Scoria, bool Crater, double Flatten) Shape(Volcano v, double x, double z, double r)
        {
            switch (v.Kind)
            {
                case Kind.Stratovolcano:
                    return (Strato(v, x, z, r), false, v.CraterLake && r < v.CraterRadius, 0);
                case Kind.Shield:
                    return (ShieldShape(v, x, z, r), false, false, 0);
                case Kind.Caldera:
                    double rim = v.CraterRadius * RimWobble(v, x, z);
                    (double raise, double flatten) = CalderaShape(v, x, z, r, rim);
                    return (raise, false, v.CraterLake && r < rim, flatten);
                default:
                    double best = 0;
                    bool loose = false;
                    foreach (Cone c in v.Cones)
                    {
                        double dx = x - c.X;
                        double dz = z - c.Z;
                        double d = Math.Sqrt(dx * dx + dz * dz);
                        if (d >= c.Radius)
                        {
                            continue;
                        }

                        double h = CinderCone(c, d);
                        if (h > best)
                        {
                            best = h;
                            loose = c.Age == Age.Young;
                        }
                    }

                    return (best, loose, false, 0);
            }
        }

        /// <summary>Share of height lost and gully depth, by age.</summary>
        private static (double Keep, double Gullies) Wear(Age age)
        {
            return age switch
            {
                Age.Young => (1, 0.02),
                Age.Worn => (0.88, 0.07),
                _ => (0.58, 0.15),
            };
        }

        private double Strato(Volcano v, double x, double z, double r)
        {
            (double keep, double gullies) = Wear(v.Age);
            double height = v.Height * keep;
            double u = r / (v.Radius * Wobble(v, x, z, 0.12));
            double cone = height * Concave(u);
            double raise = cone;
            if (v.Age != Age.Old && v.CraterRadius > 0)
            {
                // The summit is cut off at the crater's rim and hollowed into a bowl inside it.
                double rimHeight = height * Concave(v.CraterRadius / v.Radius);
                if (r < v.CraterRadius)
                {
                    double t = r / v.CraterRadius;
                    double depth = v.Age == Age.Worn ? 0.6 * v.CraterDepth : v.CraterDepth;
                    raise = rimHeight - depth * (1 - t * t);
                }
                else
                {
                    raise = v.Age == Age.Worn ? SmoothMin(cone, rimHeight, 6) : Math.Min(cone, rimHeight);
                }
            }
            else if (v.Age == Age.Old)
            {
                // Old cones lose their summit: the top is rounded off.
                raise = SmoothMin(cone, 0.82 * height, 0.08 * height);
            }

            raise -= Gully(v, x, z, u, gullies * v.Height, 18);
            if (v.NeckRadius > 0)
            {
                double wobble = 1 + 0.25 * (ValueNoise.Sample(v.Seed + 11, x, z, 40) - 0.5);
                double neck = v.NeckHeight * (1 - Smooth((r / (v.NeckRadius * wobble) - 0.75) / 0.25));
                raise = Math.Max(raise, neck);
            }

            return Math.Max(0, raise);
        }

        private double ShieldShape(Volcano v, double x, double z, double r)
        {
            (double keep, double gullies) = Wear(v.Age);
            double u = Math.Min(1, r / (v.Radius * Wobble(v, x, z, 0.18)));
            double w = 1 - u * u;
            double raise = v.Height * keep * w * Math.Sqrt(w);
            if (v.CraterRadius > 0 && r < v.CraterRadius + 30)
            {
                // A pit crater: steep walls around a flat floor.
                double pit = 1 - Smooth((r - (v.CraterRadius - 30)) / 60);
                raise -= pit * (v.Age == Age.Worn ? 0.6 : 1) * v.CraterDepth;
            }

            // Lava flows leave low lobes running down a shield, worn into shallow gullies on older ones.
            raise -= Gully(v, x, z, u, 0.6 * gullies * v.Height + 0.02 * v.Height, 26);
            return Math.Max(0, raise);
        }

        private (double Raise, double Flatten) CalderaShape(Volcano v, double x, double z, double r, double rim)
        {
            (double keep, double gullies) = Wear(v.Age);
            double height = v.Height * (0.5 + 0.5 * keep);
            if (r >= rim)
            {
                double t = Math.Min(1, (r - rim) / Math.Max(1, v.Radius - rim));
                double flank = height * (1 - t) * (1 - t);
                flank -= Gully(v, x, z, 0.1 + 0.85 * t, gullies * height * 1.5, 30) * (1 - t);
                return (Math.Max(0, flank), 0);
            }

            // A steep wall falls from the rim to the floor, which lies level below the land around (see Column.Flatten).
            double wall = Math.Max(60, 0.08 * v.CraterRadius) * (v.Age == Age.Old ? 2 : 1);
            double s = Smooth((r - (rim - wall)) / wall);
            double floor = -v.CraterDepth + 3 * (ValueNoise.Sample(v.Seed + 23, x, z, 160) - 0.5) * verticalScale;
            return (floor + (height - floor) * s, 1 - s);
        }

        /// <summary>A cinder cone: straight sides at about 25 to 30°, a crater a little under half its width.</summary>
        private static double CinderCone(Cone c, double d)
        {
            double u = d / c.Radius;
            switch (c.Age)
            {
                case Age.Old:
                    return 0.6 * c.Height * Math.Pow(1 - u, 1.6);
                default:
                    double cone = c.Height * (1 - u) * (1 - 0.15 * u);
                    double craterRadius = 0.36 * c.Radius;
                    double rimHeight = c.Height * (1 - 0.36) * (1 - 0.15 * 0.36);
                    double depth = (c.Age == Age.Young ? 0.32 : 0.16) * c.Height;
                    if (d < craterRadius)
                    {
                        double t = d / craterRadius;
                        return rimHeight - depth * (1 - t * t);
                    }

                    return c.Age == Age.Young ? Math.Min(cone, rimHeight) : SmoothMin(cone, rimHeight, 2);
            }
        }

        /// <summary>
        /// Depth of the radial gullies at a column: valleys running straight down the flanks, a little bent, more of them
        /// lower down, deepest on the middle flanks and none at the summit or the foot.
        /// </summary>
        private static double Gully(Volcano v, double x, double z, double u, double depth, int count)
        {
            if (depth <= 0 || u <= 0.06 || u >= 1)
            {
                return 0;
            }

            double angle = Math.Atan2(z - v.Z, x - v.X) + 0.35 * (ValueNoise.Sample(v.Seed + 3, u * 6, 0, 1) - 0.5);
            const double wavelength = 100;
            double ring = count * wavelength / (2 * Math.PI);
            double value = ValueNoise.Sample(v.Seed + 5, Math.Cos(angle) * ring, Math.Sin(angle) * ring, wavelength);
            double fine = ValueNoise.Sample(v.Seed + 7, Math.Cos(angle) * ring * 2, Math.Sin(angle) * ring * 2, wavelength);
            double sharp = 4 + 4 * (1 - u);
            double main = Math.Max(0, 1 - Math.Abs(2 * value - 1) * sharp);
            double side = Math.Max(0, 1 - Math.Abs(2 * fine - 1) * sharp * 1.5) * Smooth((u - 0.35) / 0.3);
            double along = Math.Sin(Math.PI * Math.Clamp((u - 0.06) / 0.94, 0, 1));
            double varied = 0.35 + 0.65 * ValueNoise.Sample(v.Seed + 9, Math.Cos(angle) * ring * 0.5, Math.Sin(angle) * ring * 0.5, wavelength);
            return depth * along * varied * Math.Max(main * main, 0.6 * side * side);
        }

        /// <summary>A caldera's rim radius bent a little around its ring, as a share of its mean.</summary>
        private static double RimWobble(Volcano v, double x, double z)
        {
            double angle = Math.Atan2(z - v.Z, x - v.X);
            const double wavelength = 100;
            double ring = 5 * wavelength / (2 * Math.PI);
            return 1 + 0.16 * (ValueNoise.Sample(v.Seed + 13, Math.Cos(angle) * ring, Math.Sin(angle) * ring, wavelength) - 0.5);
        }

        /// <summary>A volcano's radius bent a little around it, as a share of its mean, so cones are not perfectly round.</summary>
        private static double Wobble(Volcano v, double x, double z, double amount)
        {
            double angle = Math.Atan2(z - v.Z, x - v.X);
            const double wavelength = 100;
            double ring = 4 * wavelength / (2 * Math.PI);
            return 1 + amount * (ValueNoise.Sample(v.Seed + 17, Math.Cos(angle) * ring, Math.Sin(angle) * ring, wavelength) - 0.5);
        }

        /// <summary>The concave flank of a stratovolcano, 1 at the centre to 0 at its foot, steepest at the top.</summary>
        internal static double Concave(double u)
        {
            if (u >= 1)
            {
                return 0;
            }

            double e = Math.Exp(-StratoCurve);
            double f = (Math.Exp(-StratoCurve * u) - e) / (1 - e);

            // Eased into the land at the foot instead of meeting it at an angle.
            return f * (1 - Smooth((u - 0.8) / 0.2) * 0.5);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static double SmoothMin(double a, double b, double k)
        {
            double h = Math.Clamp(0.5 + 0.5 * (b - a) / k, 0, 1);
            return b + (a - b) * h - k * h * (1 - h);
        }

        private static long Key(int x, int z)
        {
            return CellKey.Of(x, z);
        }

        /// <summary>A short run of hashed numbers for one cell, 0 to 1.</summary>
        private struct Picker
        {
            private readonly int seed;
            private readonly int x;
            private readonly int z;
            private int n;

            public Picker(int seed, int x, int z)
            {
                this.seed = seed;
                this.x = x;
                this.z = z;
                n = 0;
            }

            public double Next()
            {
                return ValueNoise.Hash(seed + 97 * n++, x, z);
            }
        }
    }
}
