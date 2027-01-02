using System;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Which rock lies under the mod's own land, block by block, from the same plates that raise the ranges and set how
    /// hard the ground is (<see cref="Bedrock"/>):
    /// <list type="bullet">
    /// <item>Cores of ranges are granite, with a cloak of slate and phyllite towards their edges, screens of phyllite
    /// inside, and slivers of old sea floor (peridotite, basalt) along the line where the plates met.</item>
    /// <item>Folded belts on their flanks are beds of hard rock (sandstone, limestone, conglomerate, chert) and soft rock
    /// (shale, claystone, slate) that dip towards the range and come to the surface as stripes along it, the same hard and
    /// soft bands the land was worn on. Nearer the core shale and claystone are baked to slate and phyllite.</item>
    /// <item>Old continental interiors are flat beds of limestone, chalk, shale and sandstone over granite; where the
    /// shield is bare the granite itself is at the surface, with belts of old basalt and phyllite and, rarely, a
    /// kimberlite pipe.</item>
    /// <item>Coastal plains are young claystone, sandstone and shale; rifts are filled deep with sandstone,
    /// conglomerate and shale, with sheets of basalt where the rift is volcanic.</item>
    /// <item>Volcanic arcs lie under a pile of andesite and basalt on granite; oceanic crust is basalt on peridotite,
    /// under a little sediment where it is deep and a limestone reef cap in places near the water line.</item>
    /// <item>Granite plutons break through all of it, with a rim of slate.</item>
    /// </list>
    /// A pure function of position, height and seed, so chunks agree whatever order and thread they are made in. The
    /// volcanoes', stepped land's and limestone country's own rock is laid over it.
    /// </summary>
    /// <remarks>
    /// The rocks of each setting follow the standard account (Kearey, Klepeis and Vine, "Global Tectonics", 3rd ed.,
    /// 2009, ch. 2, 7, 9, 10 and 11). Kimberlite in old cratons only: Clifford (1966), Earth and Planetary Science Letters
    /// 1, 421-434. Dry land is stepped only where beds lie: granite wears into domes and boulders along its joints (Twidale
    /// and Vidal Romani, "Landforms and Geology of Granite Terrains", 2005), while beds keep their own levels and thin out
    /// against hills of older rock, as the Tapeats Sandstone does in the Grand Canyon (Middleton and Elliott, "Tonto
    /// Group", in "Grand Canyon Geology", 2nd ed., 2003). Thicknesses and shares are scaled to game heights and tuned on previews, not taken from the sources.
    /// </remarks>
    public sealed class RockLayers
    {
        /// <summary>The kinds of rock laid, by the game's names.</summary>
        public enum Rock : byte
        {
            /// <summary>Nothing laid.</summary>
            None,
            Granite,
            Andesite,
            Basalt,
            Peridotite,
            Kimberlite,
            Slate,
            Phyllite,
            Bauxite,
            Claystone,
            Sandstone,
            Shale,
            Conglomerate,
            Limestone,
            Chalk,
            Chert,
        }

        /// <summary>Spacing of the points the geology is read at, in blocks; between them it is interpolated.</summary>
        public const int Cell = 32;

        /// <summary>Mean thickness of a flat bed, in blocks of a world 256 high.</summary>
        public const double BedThickness = 11;

        /// <summary>Beds in one period of a folded belt (<see cref="Bedrock.BandPeriod"/>): the first half are its hard band, the rest its soft one.</summary>
        public const int FoldedBeds = 12;

        /// <summary>Blocks a folded bed moves towards the range for each block down: about a 20 degree dip.</summary>
        public const double DipRun = 2.7;

        /// <summary>Kimberlite pipes are placed one or none in each square of this side, in blocks.</summary>
        public const int PipeSpacing = 700;

        /// <summary>Thickness of beds over old rock from which land is stepped in full (see <see cref="BedsAt"/>), in blocks of a world 256 high: two of the thicker layers of <see cref="Mesas"/>.</summary>
        public const double StepBeds = 26;

        /// <summary>How far into a granite body (0 outside, 1 inside) steps are gone: a little before its granite starts.</summary>
        private const double GraniteEdge = 0.45;

        /// <summary>Stretch before <see cref="GraniteEdge"/> over which steps fade out.</summary>
        private const double GraniteFade = 0.35;

        /// <summary>Share of those squares that hold a pipe, on an old continental interior.</summary>
        public const double PipeShare = 0.3;

        /// <summary>
        /// What the strength of an arc between two oceanic plates is multiplied by to give how far a place belongs to it.
        /// Strengths run far below 1 on land (maps of four worlds: half of all island arc under 0.12, continental arcs
        /// 0.15 at most, rifts 0.5), where the volcanoes' own chances are raised the same way.
        /// </summary>
        private const double IslandArcReach = 3;

        /// <summary>As <see cref="IslandArcReach"/>, for arcs on a continent.</summary>
        private const double ContinentalArcReach = 6;

        /// <summary>As <see cref="IslandArcReach"/>, for rifts.</summary>
        private const double RiftReach = 2;

        /// <summary>Readings kept, on a side of the square of places they are kept for: 4 km.</summary>
        private const int KeptAcross = 128;

        /// <summary>Flat beds kept, half of them below sea level; more than the tallest world needs.</summary>
        private const int Beds = 128;
        private static readonly int FirstBed = -Beds / 2;

        private readonly int seed;
        private readonly double scale;
        private readonly Bedrock bedrock;
        private readonly Continents continents;
        private readonly double[] bedTops = new double[Beds];
        private readonly Corner[] corners = new Corner[KeptAcross * KeptAcross];

        /// <param name="seed">World seed.</param>
        /// <param name="bedrock">The world's rock hardness and settings.</param>
        /// <param name="continents">The world's continents, or null if the plates do not make them (no volcanic belts then).</param>
        /// <param name="verticalScale">World height / 256: beds are thicker in taller worlds, as the land is.</param>
        public RockLayers(int seed, Bedrock bedrock, Continents continents, double verticalScale)
        {
            this.seed = seed;
            this.bedrock = bedrock ?? throw new ArgumentNullException(nameof(bedrock));
            this.continents = continents;
            scale = verticalScale <= 0 ? 1 : verticalScale;
            double top = FirstBed * BedThickness * scale;
            for (int i = 0; i < Beds; i++)
            {
                top += BedThickness * scale * (0.5 + ValueNoise.Hash(seed + 1901, i, 0));
                bedTops[i] = top;
            }
        }

        /// <summary>The geology at a position: how much of each setting there is, 0 to 1.</summary>
        public readonly struct Geology
        {
            public Geology(Bedrock.Setting setting, double shield, double pluton, Continents.VolcanicSetting volcanic, double volcanism)
            {
                // Ranges between two oceanic plates are volcanic arcs on sea floor, not folded continent.
                double sunken = Math.Clamp((setting.Oceanic - 0.5) / 0.35, 0, 1);
                Core = setting.Core * (1 - sunken);
                Flank = setting.Flank * (1 - sunken);
                Rift = setting.Rift;
                double free = 1 - setting.Core - setting.Flank - setting.Rift;
                Oceanic = Math.Max(0, free) * setting.Oceanic + (setting.Core + setting.Flank) * sunken;
                Craton = setting.Craton;
                Coastal = setting.Coastal;
                Fold = setting.Boundary / Bedrock.BandPeriod;
                Shield = shield;
                Pluton = pluton;
                Arc = volcanic switch
                {
                    Continents.VolcanicSetting.IslandArc => Math.Min(1, IslandArcReach * volcanism),
                    Continents.VolcanicSetting.ContinentalArc => Math.Min(1, ContinentalArcReach * volcanism),
                    _ => 0,
                };
                Plume = volcanic is Continents.VolcanicSetting.LandHotspot or Continents.VolcanicSetting.OceanHotspot ? volcanism : 0;
                RiftVolcanism = volcanic == Continents.VolcanicSetting.Rift ? Math.Min(1, RiftReach * volcanism) : 0;
            }

            private Geology(in Geology a, in Geology b, double t, double fold)
            {
                Core = Mix(a.Core, b.Core, t);
                Flank = Mix(a.Flank, b.Flank, t);
                Rift = Mix(a.Rift, b.Rift, t);
                Oceanic = Mix(a.Oceanic, b.Oceanic, t);
                Craton = Mix(a.Craton, b.Craton, t);
                Coastal = Mix(a.Coastal, b.Coastal, t);
                Shield = Mix(a.Shield, b.Shield, t);
                Pluton = Mix(a.Pluton, b.Pluton, t);
                Arc = Mix(a.Arc, b.Arc, t);
                Plume = Mix(a.Plume, b.Plume, t);
                RiftVolcanism = Mix(a.RiftVolcanism, b.RiftVolcanism, t);
                Fold = fold;
            }

            /// <summary>Core of a range where plates push together.</summary>
            public double Core { get; }

            /// <summary>Folded belt on a range's flank.</summary>
            public double Flank { get; }

            /// <summary>Rift basin.</summary>
            public double Rift { get; }

            /// <summary>Oceanic crust, outside ranges and rifts.</summary>
            public double Oceanic { get; }

            /// <summary>Old continental interior.</summary>
            public double Craton { get; }

            /// <summary>Coastal plain and shelf.</summary>
            public double Coastal { get; }

            /// <summary>Within an old interior, how far its shield is bare.</summary>
            public double Shield { get; }

            /// <summary>Inside a granite pluton.</summary>
            public double Pluton { get; }

            /// <summary>Volcanic arc.</summary>
            public double Arc { get; }

            /// <summary>Hotspot, under the ocean or a continent.</summary>
            public double Plume { get; }

            /// <summary>Volcanism of a rift.</summary>
            public double RiftVolcanism { get; }

            /// <summary>Place across the folded belt, in periods of its bands.</summary>
            public double Fold { get; }

            /// <summary>Land outside all the settings above: continent that is neither old interior nor coastal plain.</summary>
            public double Plain => Math.Max(0, 1 - Core - Flank - Rift - Oceanic - Craton - Coastal);

            /// <summary>
            /// Between two places. Belts of two different boundaries meet at a fault: their bands are not mixed, the nearer
            /// place's go on.
            /// </summary>
            internal static Geology Between(in Geology a, in Geology b, double t)
            {
                double fold = Math.Abs(a.Fold - b.Fold) > 0.12 ? (t < 0.5 ? a.Fold : b.Fold) : Mix(a.Fold, b.Fold, t);
                return new Geology(a, b, t, fold);
            }
        }

        /// <summary>Slow undulations of the rock at a position, each from -1 to 1; wide enough to interpolate as the geology is.</summary>
        internal readonly struct Undulation
        {
            internal Undulation(RockLayers layers, int x, int z)
            {
                Contact = layers.Around(1911, x, z, 420);
                ShiftX = layers.Around(1917, x, z, 500);
                ShiftZ = layers.Around(1918, x, z, 500);
                Level = layers.Around(1913, x, z, 2600);
                Facies = layers.Around(1915, x, z, 5000);
                Fold = layers.Around(1916, x, z, 500);
                Sheet = layers.Around(1920, x, z, 1800);
                Bare = layers.Around(1922, x, z, 7000);
            }

            private Undulation(in Undulation a, in Undulation b, double t)
            {
                Contact = Mix(a.Contact, b.Contact, t);
                ShiftX = Mix(a.ShiftX, b.ShiftX, t);
                ShiftZ = Mix(a.ShiftZ, b.ShiftZ, t);
                Level = Mix(a.Level, b.Level, t);
                Facies = Mix(a.Facies, b.Facies, t);
                Fold = Mix(a.Fold, b.Fold, t);
                Sheet = Mix(a.Sheet, b.Sheet, t);
                Bare = Mix(a.Bare, b.Bare, t);
            }

            /// <summary>Of the height of contacts between rocks.</summary>
            internal double Contact { get; }

            /// <summary>Of where bodies of rock stand, west to east.</summary>
            internal double ShiftX { get; }

            /// <summary>As <see cref="ShiftX"/>, north to south.</summary>
            internal double ShiftZ { get; }

            /// <summary>Of the height of flat beds.</summary>
            internal double Level { get; }

            /// <summary>Of the kind of sea beds were laid in: clear above 0, muddy below.</summary>
            internal double Facies { get; }

            /// <summary>Of folded beds along their belt.</summary>
            internal double Fold { get; }

            /// <summary>Of the height of sheets of molten rock.</summary>
            internal double Sheet { get; }

            /// <summary>Of how bare the shield is, so basins of cover lie scattered over it.</summary>
            internal double Bare { get; }

            internal static Undulation Between(in Undulation a, in Undulation b, double t)
            {
                return new Undulation(a, b, t);
            }
        }

        /// <summary>One reading of the geology and the undulations.</summary>
        private sealed class Corner
        {
            internal Corner(RockLayers layers, int x, int z)
            {
                X = x;
                Z = z;
                Geology = layers.Exact(x, z);
                Wave = new Undulation(layers, x, z);
            }

            internal int X { get; }

            internal int Z { get; }

            internal Geology Geology { get; }

            internal Undulation Wave { get; }
        }

        /// <summary>The four readings around a square of <see cref="Cell"/> blocks, for the columns inside it.</summary>
        public readonly struct Square
        {
            private readonly Corner northWest;
            private readonly Corner northEast;
            private readonly Corner southWest;
            private readonly Corner southEast;
            private readonly int minX;
            private readonly int minZ;

            internal Square(RockLayers layers, int minX, int minZ)
            {
                this.minX = minX;
                this.minZ = minZ;
                northWest = layers.CornerAt(minX, minZ);
                northEast = layers.CornerAt(minX + Cell, minZ);
                southWest = layers.CornerAt(minX, minZ + Cell);
                southEast = layers.CornerAt(minX + Cell, minZ + Cell);
            }

            internal Geology At(int x, int z)
            {
                double tx = (x - minX) / (double)Cell;
                Geology north = Geology.Between(northWest.Geology, northEast.Geology, tx);
                Geology south = Geology.Between(southWest.Geology, southEast.Geology, tx);
                return Geology.Between(north, south, (z - minZ) / (double)Cell);
            }

            internal Undulation WaveAt(int x, int z)
            {
                double tx = (x - minX) / (double)Cell;
                Undulation north = Undulation.Between(northWest.Wave, northEast.Wave, tx);
                Undulation south = Undulation.Between(southWest.Wave, southEast.Wave, tx);
                return Undulation.Between(north, south, (z - minZ) / (double)Cell);
            }
        }

        /// <summary>The square of readings a block position lies in; a chunk column is one square.</summary>
        public Square SquareAt(int x, int z)
        {
            return new Square(this, (int)Math.Floor(x / (double)Cell) * Cell, (int)Math.Floor(z / (double)Cell) * Cell);
        }

        /// <summary>The geology at a block position.</summary>
        public Geology GeologyAt(int x, int z)
        {
            return SquareAt(x, z).At(x, z);
        }

        /// <summary>
        /// The reading at a corner of squares, kept for the up to four squares that share it. Threads that miss at once each
        /// make their own, which are equal; a newer corner simply takes an older one's place.
        /// </summary>
        private Corner CornerAt(int x, int z)
        {
            int slot = ((x / Cell % KeptAcross + KeptAcross) % KeptAcross) + ((z / Cell % KeptAcross + KeptAcross) % KeptAcross) * KeptAcross;
            Corner corner = Volatile.Read(ref corners[slot]);
            if (corner == null || corner.X != x || corner.Z != z)
            {
                corner = new Corner(this, x, z);
                Volatile.Write(ref corners[slot], corner);
            }

            return corner;
        }

        /// <summary>The geology read at a position itself, not interpolated.</summary>
        private Geology Exact(double x, double z)
        {
            (Continents.VolcanicSetting volcanic, double strength) = continents?.VolcanismAt(x, z) ?? default;
            return new Geology(bedrock.SettingAt(x, z), bedrock.ShieldAt(x, z), bedrock.PlutonAt(x, z), volcanic, strength);
        }

        /// <summary>The rock of a column from its bottom up to its ground.</summary>
        /// <param name="square">The square the column lies in (<see cref="SquareAt"/>).</param>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="seaLevel">Y of the sea's surface.</param>
        /// <param name="rocks">Filled with the rock at every y from 0 to its length - 1; the last is the ground's top block.</param>
        public void Fill(in Square square, int x, int z, int seaLevel, Span<Rock> rocks)
        {
            if (rocks.Length == 0)
            {
                return;
            }

            Geology g = square.At(x, z);
            Undulation wave = square.WaveAt(x, z);
            int top = rocks.Length - 1 - seaLevel;

            // Contacts wander: broad undulations, and small steps so no contact is a ruled line.
            double broad = wave.Contact;
            double small = Around(1912, x, z, 70);
            double rough = scale * (30 * broad + 7 * small);

            // Bodies of rock inside a setting are looked up at shifted places, so their outlines wander too.
            double wx = x + 160 * wave.ShiftX + 12 * small;
            double wz = z + 160 * wave.ShiftZ - 12 * small;

            // Where the old rock under the cover starts, in blocks above sea level.
            double basement = OldRockTop(g, wave) + rough;
            if (top < 0 && g.Oceanic < 0.5)
            {
                // Shelves carry what the rivers brought down.
                basement = Math.Min(basement, top - scale * Math.Min(28, -top) * (1 + 0.5 * broad) * Math.Min(1, 3 * (g.Coastal + g.Plain + g.Craton)));
            }

            double pluton = PlutonOf(g) + 0.12 * small;
            bool granite = pluton > 0.5 && g.Core < 0.5 && g.Oceanic < 0.5;
            bool baked = !granite && pluton > 0.25 && g.Oceanic < 0.5;
            if (granite)
            {
                basement = double.MaxValue;
            }

            // Lava piles of arcs and plumes lie on everything else, thickest where the volcanism is strongest.
            double lava = Math.Sqrt(Math.Max(g.Arc, 0.8 * g.Plume * (1 - g.Oceanic)));
            double lavaBase = lava > 0.2 && !granite ? scale * (70 - 150 * lava) + rough : double.MaxValue;

            Rock deep = granite ? Rock.Granite : BasementAt(g, wx, wz, small);
            bool folded = g.Flank > Math.Max(g.Rift, Math.Max(g.Craton, Math.Max(g.Coastal, g.Plain))) + 0.1 * small;
            double warp = scale * (16 * wave.Level + 3 * Around(1914, x, z, 260));
            double facies = 0.5 + 0.5 * wave.Facies;
            double phase = g.Fold + 0.05 * wave.Fold + 0.012 * small;
            double grade = g.Core + 0.1 * small;
            // Sheets of molten rock that spread between the old rocks: basalt sills, and under some old land a layered body
            // of peridotite.
            double sheet = ValueNoise.Sample(seed + 1919, wx, wz, 2400) + 0.01 * small;
            double sheetTop = sheet > 0.6 && g.Oceanic < 0.5 && !granite ? scale * (-75 + 40 * wave.Sheet) + 0.3 * rough : double.MinValue;
            double sheetBase = sheetTop - scale * Math.Min(sheet > 0.72 && g.Craton > 0.3 ? 60 : 16, 200 * (sheet - 0.6));
            Rock sheetRock = sheet > 0.72 && g.Craton > 0.3 ? Rock.Peridotite : Rock.Basalt;

            // From the bottom up in runs of one rock.
            double mantle = deep == Rock.Basalt && g.Oceanic > 0.5 ? scale * (-55 + 25 * broad) : double.MinValue;
            double pebbles = broad > 0 ? basement + scale * 5 * (1 + broad) : basement;
            int y = 0;
            while (y < rocks.Length)
            {
                double height = y - seaLevel;
                double until;
                Rock rock;
                if (height >= lavaBase)
                {
                    // Flows of basalt among the andesite.
                    int flow = BedAt(height - warp);
                    rock = ValueNoise.Hash(seed + 1921, flow, 0) < (g.Plume > g.Arc ? 0.6 : 0.2) ? Rock.Basalt : Rock.Andesite;
                    until = bedTops[flow] + warp;
                }
                else if (height < basement)
                {
                    until = Math.Min(basement, lavaBase);
                    rock = deep;
                    if (height < mantle)
                    {
                        rock = Rock.Peridotite;
                        until = Math.Min(until, mantle);
                    }
                    else if (height < sheetBase)
                    {
                        until = Math.Min(until, sheetBase);
                    }
                    else if (height < sheetTop)
                    {
                        rock = sheetRock;
                        until = Math.Min(until, sheetTop);
                    }
                }
                else if (folded)
                {
                    // Beds dip, so a column crosses them from the later to the earlier.
                    double beds = (phase - height * DipRun / Bedrock.BandPeriod) * FoldedBeds;
                    double index = Math.Ceiling(beds) - 1;
                    rock = FoldedAt((int)index, grade, baked);
                    until = Math.Min(lavaBase, height + (beds - index) * Bedrock.BandPeriod / (FoldedBeds * DipRun));
                }
                else if (height < pebbles)
                {
                    // Gravel of the first rivers and beaches on the old rock.
                    rock = Rock.Conglomerate;
                    until = Math.Min(pebbles, lavaBase);
                }
                else
                {
                    int bed = BedAt(height - warp);
                    rock = FlatAt(g, bed, wx, wz, facies, baked);
                    until = Math.Min(bedTops[bed] + warp, lavaBase);
                }

                int next = until + seaLevel >= rocks.Length ? rocks.Length : Math.Max(y + 1, (int)Math.Ceiling(until + seaLevel));
                rocks.Slice(y, next - y).Fill(rock);
                y = next;
            }

            Cap(g, wx, wz, top, rocks, broad, small);
        }

        /// <summary>Where the old rock under the cover starts, in blocks above sea level, before its surface's own unevenness.</summary>
        private double OldRockTop(in Geology g, in Undulation wave)
        {
            double bare = Math.Clamp((g.Shield + 0.9 * wave.Bare - 0.72) / 0.35, 0, 1);
            return scale * (320 * g.Core
                + g.Craton * (180 * bare - 55 * (1 - bare))
                - 60 * g.Flank
                - 90 * g.Rift
                - 65 * g.Coastal
                - 55 * g.Plain
                + 320 * g.Oceanic);
        }

        /// <summary>How far a place lies inside a granite body that broke through the rock around it: its granite starts about 0.5.</summary>
        private static double PlutonOf(in Geology g)
        {
            return g.Pluton * Math.Min(1, g.Flank + g.Craton + 0.25);
        }

        /// <summary>Whether a rock was laid down in beds, which dry land wears into steps; the others are molten or baked rock.</summary>
        public static bool IsBedded(Rock rock)
        {
            return rock >= Rock.Bauxite;
        }

        /// <summary>
        /// How far the ground at a place is made of beds thick enough to wear into steps, 0 to 1: none inside granite bodies or
        /// where old rock comes up to the ground, all where <see cref="StepBeds"/> of beds or more lie over it. Runs on
        /// without a break, as the land's height may follow it.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="height">The ground's height in world blocks above sea level.</param>
        public double BedsAt(int x, int z, double height)
        {
            Square square = SquareAt(x, z);
            Geology g = square.At(x, z);
            Undulation wave = square.WaveAt(x, z);
            double outside = Fade((GraniteEdge - PlutonOf(g)) / GraniteFade);
            double cover = height - OldRockTop(g, wave) - 30 * scale * wave.Contact;
            return outside * Fade(cover / (StepBeds * scale));
        }

        private static double Fade(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        /// <summary>What lies on top of everything: weathered crust on old land, and sediment and reefs on the sea's rock.</summary>
        private void Cap(in Geology g, double x, double z, int top, Span<Rock> rocks, double broad, double small)
        {
            double thickness = 0;
            Rock rock = Rock.None;
            if (g.Oceanic > 0.5 && g.Arc < 0.6)
            {
                double patch = ValueNoise.Sample(seed + 1931, x, z, 900);
                if (top < -25 * scale)
                {
                    // Ooze and mud of the deep sea, turned to rock.
                    thickness = scale * (8 + 6 * broad);
                    rock = patch < 0.4 ? Rock.Claystone : patch < 0.62 ? Rock.Chalk : Rock.Chert;
                }
                else if (top < 14 * scale && patch > 0.5)
                {
                    // Old reefs around the islands, tapering inland.
                    thickness = scale * Math.Min(16, 90 * (patch - 0.5)) * Math.Min(1, (14 - top / scale) / 8);
                    rock = Rock.Limestone;
                }
                else if (top < 30 * scale && patch < 0.38)
                {
                    // Ash and sand washed down between the volcanoes.
                    thickness = scale * Math.Min(18, 120 * (0.38 - patch)) * Math.Min(1, (30 - top / scale) / 10);
                    rock = patch < 0.3 ? Rock.Sandstone : Rock.Claystone;
                }
            }
            else if (top > 2 && g.Craton + g.Plain + g.Coastal > 0.6)
            {
                // Bauxite: ground leached for ages under a warm sun, on land worn flat long ago.
                double leached = ValueNoise.Sample(seed + 1933, x, z, 1100) - 0.79 + 0.015 * small;
                if (leached > 0)
                {
                    thickness = scale * Math.Min(9, 100 * leached);
                    rock = Rock.Bauxite;
                }
            }

            for (int y = rocks.Length - 1; y > 0 && y > rocks.Length - 1 - thickness; y--)
            {
                rocks[y] = rock;
            }
        }

        /// <summary>The old rock under everything at a column.</summary>
        private Rock BasementAt(in Geology g, double x, double z, double small)
        {
            if (g.Oceanic > 0.5)
            {
                // Arcs grow a granite root of their own.
                return g.Arc > 0.5 + 0.1 * small ? Rock.Granite : Rock.Basalt;
            }

            if (g.Core > 0.3)
            {
                // Slivers of the sea floor that lay between the plates, along the line where they met.
                if (Math.Abs(g.Fold) * Bedrock.BandPeriod < 170 && ValueNoise.Sample(seed + 1941, x, z, 600) > 0.5 + 0.03 * small)
                {
                    return ValueNoise.Sample(seed + 1942, x, z, 300) > 0.45 ? Rock.Peridotite : Rock.Basalt;
                }

                // Cloak of slate and phyllite around the granite, and screens of it inside, both drawn out along the range.
                double screen = ValueNoise.Sample(seed + 1943, g.Fold * 9, (x + z) / 2200.0, 1);
                if (g.Core < 0.42 + 0.04 * small)
                {
                    return Rock.Slate;
                }

                return g.Core < 0.55 + 0.04 * small || screen > 0.68 ? Rock.Phyllite : Rock.Granite;
            }

            if (g.Craton > 0.3 && InPipe(x, z, small))
            {
                return Rock.Kimberlite;
            }

            // Continents are patchworks of older pieces: granite and gneiss domes, belts of old lava and mud squeezed
            // between them, arcs of andesite that ran into the continent long ago, and basins of old slate.
            double belt = Math.Abs(ValueNoise.Sample(seed + 1945, x, z, 3200) - 0.5) + 0.006 * small;
            double width = 0.09 * (ValueNoise.Sample(seed + 1947, x, z, 2700) - 0.42);
            if (belt < width)
            {
                return belt < 0.45 * width ? (ValueNoise.Sample(seed + 1946, x, z, 500) > 0.6 ? Rock.Peridotite : Rock.Basalt) : Rock.Phyllite;
            }

            double piece = ValueNoise.Sample(seed + 1948, x, z, 4200) + 0.01 * small;
            return piece > 0.68 ? Rock.Andesite : piece < 0.3 ? Rock.Slate : Rock.Granite;
        }

        /// <summary>Whether a column stands in a kimberlite pipe.</summary>
        private bool InPipe(double x, double z, double small)
        {
            int cellX = (int)Math.Floor(x / PipeSpacing);
            int cellZ = (int)Math.Floor(z / PipeSpacing);
            if (ValueNoise.Hash(seed + 1951, cellX, cellZ) >= PipeShare)
            {
                return false;
            }

            // Kept inside its square, so no neighbouring square needs a look.
            double px = (cellX + 0.15 + 0.7 * ValueNoise.Hash(seed + 1952, cellX, cellZ)) * PipeSpacing;
            double pz = (cellZ + 0.15 + 0.7 * ValueNoise.Hash(seed + 1953, cellX, cellZ)) * PipeSpacing;
            double radius = 14 + 26 * ValueNoise.Hash(seed + 1954, cellX, cellZ) + 5 * small;
            return (x - px) * (x - px) + (z - pz) * (z - pz) < radius * radius;
        }

        /// <summary>A bed of a folded belt.</summary>
        /// <param name="bed">Its number across the belt, <see cref="FoldedBeds"/> to a period: the hard band's beds, then the soft one's.</param>
        /// <param name="grade">How far the rock was cooked, by its nearness to the range's core.</param>
        /// <param name="baked">Beside a pluton.</param>
        private Rock FoldedAt(int bed, double grade, bool baked)
        {
            int fold = (int)Math.Floor(bed / (double)FoldedBeds);
            int slot = bed - fold * FoldedBeds;
            double pick = ValueNoise.Hash(seed + 1961, fold, slot);
            if (slot < FoldedBeds / 2)
            {
                return pick < 0.36 ? Rock.Sandstone : pick < 0.74 ? Rock.Limestone : pick < 0.87 ? Rock.Conglomerate : Rock.Chert;
            }

            bool clay = pick < 0.35;
            if (grade > 0.22 || baked)
            {
                return clay ? Rock.Phyllite : Rock.Slate;
            }

            return clay ? Rock.Claystone : pick < 0.8 ? Rock.Shale : Rock.Slate;
        }

        /// <summary>A flat bed: which setting laid it falls bed by bed, so settings interfinger where they meet.</summary>
        private Rock FlatAt(in Geology g, int bed, double x, double z, double facies, bool baked)
        {
            double rift = Math.Max(0, g.Rift);
            double coast = Math.Max(0, g.Coastal);
            double inland = Math.Max(0, g.Craton) + g.Plain + 0.5 * Math.Max(0, g.Flank);
            double from = ValueNoise.Hash(seed + 1971, bed, 0) * (rift + coast + inland);

            // One bed changes from sand to mud to lime over kilometres, as the sea it was laid in did.
            double pick = Even(ValueNoise.Sample(seed + 2000 + bed, x, z, 5500));
            Rock rock;
            if (from < rift)
            {
                if (ValueNoise.Hash(seed + 1973, bed, 0) < 0.6 * Math.Min(1, 2 * g.RiftVolcanism))
                {
                    return Rock.Basalt;
                }

                rock = pick < 0.45 ? Rock.Sandstone : pick < 0.65 ? Rock.Conglomerate : pick < 0.88 ? Rock.Shale : Rock.Claystone;
            }
            else if (from < rift + coast)
            {
                rock = pick < 0.34 ? Rock.Claystone : pick < 0.66 ? Rock.Sandstone : pick < 0.82 ? Rock.Shale : pick < 0.92 ? Rock.Chalk : Rock.Conglomerate;
            }
            else if (facies + 0.25 * (ValueNoise.Hash(seed + 1974, bed, 0) - 0.5) > 0.5)
            {
                // Beds of clear shallow seas.
                rock = pick < 0.52 ? Rock.Limestone : pick < 0.72 ? Rock.Chalk : pick < 0.86 ? Rock.Shale : Rock.Chert;
            }
            else
            {
                // Beds of rivers, deltas and muddy seas.
                rock = pick < 0.4 ? Rock.Sandstone : pick < 0.72 ? Rock.Shale : pick < 0.9 ? Rock.Claystone : Rock.Conglomerate;
            }

            return baked && (rock is Rock.Shale or Rock.Claystone) ? Rock.Slate : rock;
        }

        /// <summary>The flat bed at a level, as an index into <see cref="bedTops"/>.</summary>
        private int BedAt(double level)
        {
            int found = Array.BinarySearch(bedTops, level);
            return Math.Min(Beds - 1, found >= 0 ? found + 1 : ~found);
        }

        /// <summary>Spreads noise, which crowds around 0.5, about evenly over 0 to 1.</summary>
        private static double Even(double noise)
        {
            return 1 / (1 + Math.Exp((0.5 - noise) / 0.085));
        }

        /// <summary>Noise from -1 to 1.</summary>
        private double Around(int offset, double x, double z, double wavelength)
        {
            return 2 * ValueNoise.Sample(seed + offset, x, z, wavelength) - 1;
        }

        private static double Mix(double a, double b, double t)
        {
            return a + (b - a) * t;
        }
    }
}
