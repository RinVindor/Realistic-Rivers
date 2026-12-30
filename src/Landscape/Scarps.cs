using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Long one-sided steps in the land, a steep face on one side and a gentle slope away on the other:
    /// <list type="bullet">
    /// <item>Fault scarps, where the crust has broken and one side has risen: along both sides of rifts, facing the
    /// rift's axis, and along the feet of ranges, with the range on the risen side. Nearly straight, highest in the
    /// middle and dying out towards both ends, as a fault's slip does.</item>
    /// <item>Cuestas, where gently tilted layers of hard and soft rock wear unevenly: the edge of each hard layer stands
    /// as a winding face, and its back slopes gently down with the layer. One to three stand in a row, on the flat-lying
    /// rock of coastal plains (facing inland, their layers dip to the sea) and of old continental interiors.</item>
    /// <item>Escarpments, the high edges of inland plateaus facing the coast some kilometres away.</item>
    /// </list>
    /// Where each stands and how high is a pure function of position and seed, so every tile and thread agrees. The land
    /// is changed in two places: <see cref="Raise"/> lifts the risen side on a tile's corners, before its streams settle,
    /// so rivers cut their gaps and gorges through; and <see cref="Shift"/> draws the ground across each face together
    /// when a block column is read, because a tile's 64-block cells alone can only make a ramp.
    /// </summary>
    /// <remarks>
    /// Fault slip largest mid-trace and falling to the tips, and tilted fault blocks with a steep front and a gentle back:
    /// Burbank and Anderson, "Tectonic Geomorphology", 2nd ed., 2012, ch. 4 and 10; Cowie and Scholz (1992), Journal of
    /// Structural Geology 14(10), 1149-1156. Fault scarps wearing from a free face to a debris slope: Wallace (1977), GSA
    /// Bulletin 88(9), 1267-1281. Escarpments at the inland edge of passive margins: Gilchrist and Summerfield (1990),
    /// Nature 346, 739-742. Lengths and heights are scaled down to game distances and tuned on previews, not taken from
    /// the sources.
    /// </remarks>
    public sealed class Scarps
    {
        /// <summary>One scarp (or row of cuestas) is placed, or none, in each square of this side, in blocks.</summary>
        public const double SiteSpacing = 7000;

        /// <summary>Distance from a face's middle, in blocks, within which <see cref="Shift"/> moves the ground it reads.</summary>
        public const double ShiftReach = 640;

        /// <summary>Ground this far from a face's middle on its low side, in blocks, is drawn up to the face's foot.</summary>
        public const double FootReach = 110;

        /// <summary>Ground this far from a face's middle on its high side, in blocks, is drawn up to the face's lip.</summary>
        public const double LipReach = 190;

        /// <summary>Distance either side of a face's middle over which a tile's corners ramp up, in blocks: one cell, so slanting faces are not stepped.</summary>
        public const double RampHalf = 64;

        /// <summary>Drainage area, in km², from which a stream keeps its bed through a rising scarp (see <see cref="Raise"/>).</summary>
        public const double GapAreaKm2 = 1.5;

        /// <summary>Slope of the sides of the gap such a stream keeps, in simulated blocks per block.</summary>
        public const double GapSlope = 0.035;

        /// <summary>Erodibility of the rock behind a scarp's lip, as a share of the rock around: the hard layer or fresh fault block that holds the face up.</summary>
        public const double CapErodibility = 0.35;

        /// <summary>How far behind the lip that hard rock reaches, in blocks.</summary>
        public const double CapReach = 700;

        /// <summary>Least distance, in blocks, between the open sea and any part of a scarp's face.</summary>
        public const double SeaClearance = 1500;

        /// <summary>Side of the squares for which the scarps in reach are looked up together, in blocks.</summary>
        private const int Patch = 512;
        private const int MaxPatches = 200000;

        /// <summary>Half the greatest length of a scarp, in blocks: how far from its middle one may reach.</summary>
        private const double LongestHalf = 7500;

        /// <summary>Greatest distance behind a scarp's face at which it still changes the ground, in blocks.</summary>
        private const double DeepestBack = 6500;

        /// <summary>Distance between the rows of scarps of one cuesta country, in blocks.</summary>
        private const double RowSpacing = 1700;

        private readonly int seed;
        private readonly Plates plates;
        private readonly Continents continents;
        private readonly Bedrock bedrock;
        private readonly bool gentle;
        private readonly ConcurrentDictionary<long, Retried<Scarp[]>> candidates = new ConcurrentDictionary<long, Retried<Scarp[]>>();
        private readonly ConcurrentDictionary<long, Retried<Scarp[]>> placed = new ConcurrentDictionary<long, Retried<Scarp[]>>();
        private readonly ConcurrentDictionary<long, Scarp[]> patches = new ConcurrentDictionary<long, Scarp[]>();

        /// <param name="seed">World seed.</param>
        /// <param name="plates">The world's plates: faults run along their boundaries.</param>
        /// <param name="continents">The world's continents, or null if the plates do not make them (no escarpments then).</param>
        /// <param name="bedrock">The world's rock: says where faults and flat layers are.</param>
        /// <param name="gentle">The land's heights are stretched gently (see <see cref="Relief.Stretch"/>).</param>
        public Scarps(int seed, Plates plates, Continents continents, Bedrock bedrock, bool gentle = false)
        {
            this.gentle = gentle;
            this.seed = seed;
            this.plates = plates ?? throw new ArgumentNullException(nameof(plates));
            this.continents = continents;
            this.bedrock = bedrock ?? throw new ArgumentNullException(nameof(bedrock));
        }

        /// <summary>What made a scarp.</summary>
        public enum Kind : byte
        {
            None,
            Fault,
            Cuesta,
            Escarpment,
        }

        /// <summary>One scarp: a face running along a gently winding line, the high side to one side of it.</summary>
        public sealed class Scarp
        {
            public Kind Kind { get; internal set; }

            /// <summary>Middle of the line, in blocks.</summary>
            public double X { get; internal set; }

            public double Z { get; internal set; }

            /// <summary>Unit vector across the line, towards the high side.</summary>
            public double UpX { get; internal set; }

            public double UpZ { get; internal set; }

            /// <summary>Half the line's length, in blocks.</summary>
            public double HalfLength { get; internal set; }

            /// <summary>Height of the face at its highest, in blocks of a world 256 high.</summary>
            public double Height { get; internal set; }

            /// <summary>Distance behind the face over which the high side slopes back down to the land around, in blocks.</summary>
            public double Back { get; internal set; }

            /// <summary>Half the width of the face, in blocks: the less, the steeper.</summary>
            public double FaceHalf { get; internal set; }

            internal int Seed { get; set; }

            /// <summary>Which of two crossing scarps stands: the rarer kinds before cuestas.</summary>
            internal double Priority { get; set; }

            /// <summary>
            /// Where a position lies: how far along the line from its middle, and how far from the face's middle across the
            /// line (positive on the high side), in blocks.
            /// </summary>
            public (double Along, double Across) Place(double x, double z)
            {
                double dx = x - X;
                double dz = z - Z;
                double along = dz * UpX - dx * UpZ;
                return (along, dx * UpX + dz * UpZ - Wander(along));
            }

            /// <summary>The position at a place along and across the line (see <see cref="Place"/>).</summary>
            public (double X, double Z) At(double along, double across)
            {
                double v = across + Wander(along);
                return (X + v * UpX - along * UpZ, Z + v * UpZ + along * UpX);
            }

            /// <summary>Share of its full height the face has at a distance along the line: 1 in the middle, 0 at both ends.</summary>
            public double Taper(double along)
            {
                double t = Math.Abs(along) / HalfLength;
                return t >= 1 ? 0 : Math.Sqrt(1 - t * t) * Smooth((1 - t) / 0.35);
            }

            /// <summary>
            /// How far the line swings off straight: faults only a little; the edges of layers are cut back into bays and
            /// headlands by their streams.
            /// </summary>
            private double Wander(double along)
            {
                if (Kind == Kind.Fault)
                {
                    return 2 * 130 * (ValueNoise.Sample(Seed, along, 0, 2200) - 0.5);
                }

                return 2 * 420 * (ValueNoise.Sample(Seed, along, 0, 2800) - 0.5) + 2 * 130 * (ValueNoise.Sample(Seed + 1, along, 0, 760) - 0.5);
            }
        }

        /// <summary>
        /// The position the land is read at for a position beside a scarp: across each face the ground from
        /// <see cref="FootReach"/> before it to <see cref="LipReach"/> behind it is drawn together into the face's own
        /// width, and the ground on both sides is stretched to fill in, so a ramp one or two cells wide becomes a steep
        /// face. Whatever crosses the face is drawn together with it, so gaps cut by streams stay open and the spurs
        /// between them end in facets. Every line across a face is kept in order, so the land is never folded.
        /// </summary>
        public (double X, double Z) Shift(double x, double z)
        {
            foreach (Scarp scarp in PatchAt((int)Math.Floor(x / Patch), (int)Math.Floor(z / Patch)))
            {
                (double along, double across) = scarp.Place(x, z);
                if (Math.Abs(across) >= ShiftReach)
                {
                    continue;
                }

                double taper = Smooth(scarp.Taper(along) / 0.35);
                if (taper <= 0)
                {
                    continue;
                }

                double move = taper * (Drawn(across, scarp.FaceHalf, scarp.Kind) - across);
                x += move * scarp.UpX;
                z += move * scarp.UpZ;
            }

            return (x, z);
        }

        /// <summary>The distance from a face's middle that ground is read at, for a distance from it.</summary>
        internal static double Drawn(double across, double faceHalf, Kind kind)
        {
            if (across <= -faceHalf)
            {
                return -FootReach - (-across - faceHalf) * (ShiftReach - FootReach) / (ShiftReach - faceHalf);
            }

            if (across >= faceHalf)
            {
                return LipReach + (across - faceHalf) * (ShiftReach - LipReach) / (ShiftReach - faceHalf);
            }

            // On the face, a debris slope with a cliff in it: low down where a fault last slipped, high up under the lip
            // where a hard layer caps softer ones.
            double t = (across + faceHalf) / (2 * faceHalf);
            double cliff = kind == Kind.Fault ? 0.3 : 0.7;
            double share = kind == Kind.Fault ? 0.3 : 0.45;
            double height = (1 - share) * t + share * Smooth((t - cliff) / 0.16 + 0.5);
            return -FootReach + (FootReach + LipReach) * height;
        }

        /// <summary>
        /// Lifts the high side of every scarp in a tile, in place, and hardens the rock behind the faces. Streams draining
        /// <see cref="GapAreaKm2"/> or more keep their beds, with the land rising away from them, as rivers older than the
        /// scarp (or strong enough to cut down as fast as it grew) do: they leave through gaps and gorges instead of being
        /// dammed. The land's own streams then settle over it.
        /// </summary>
        /// <param name="n">Cells per side.</param>
        /// <param name="originX">Block x of cell 0.</param>
        /// <param name="originZ">Block z of cell 0.</param>
        /// <param name="cellBlocks">Side of a cell, in blocks.</param>
        /// <param name="heights">Heights in simulated blocks above sea level; raised.</param>
        /// <param name="outlet">Cells water leaves by (the sea, fjords, the tile's edges).</param>
        /// <param name="water">Cells never raised: the sea and fjords.</param>
        /// <param name="erodibility">Erodibility of each cell; lowered behind the faces.</param>
        /// <returns>
        /// Cells close enough to a face that the ground read there is moved (see <see cref="Shift"/>), where no lake may
        /// lie, or its water would stand as a wall along the face; null where the tile has no scarp.
        /// </returns>
        public bool[] Raise(int n, double originX, double originZ, int cellBlocks, float[] heights, bool[] outlet, bool[] water, float[] erodibility)
        {
            double size = (n - 1.0) * cellBlocks;
            Scarp[] near = Reaching(originX, originZ, originX + size, originZ + size, DeepestBack);
            if (near.Length == 0)
            {
                return null;
            }

            int count = n * n;
            var lift = new float[count];
            var clear = new bool[count];
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    if (water[i])
                    {
                        continue;
                    }

                    double cap = 0;
                    foreach (Scarp scarp in near)
                    {
                        (double along, double across) = scarp.Place(originX + (double)x * cellBlocks, originZ + (double)z * cellBlocks);
                        double taper = scarp.Taper(along);
                        if (taper <= 0 || across <= -ShiftReach || across >= scarp.Back)
                        {
                            continue;
                        }

                        clear[i] |= across < ShiftReach;
                        if (across > -RampHalf)
                        {
                            double behind = Math.Max(0, across) / scarp.Back;
                            lift[i] += (float)(scarp.Height * taper * Smooth((across + RampHalf) / (2 * RampHalf)) * (1 - Smooth(behind)));
                            cap = Math.Max(cap, taper * (1 - Smooth((across - 0.5 * CapReach) / (0.5 * CapReach))));
                        }
                    }

                    erodibility[i] *= (float)(1 - (1 - CapErodibility) * Math.Min(1, 2 * cap));
                }
            });

            float[] room = GapRoom(n, cellBlocks, heights, outlet);
            for (int i = 0; i < count; i++)
            {
                if (lift[i] > 0)
                {
                    // The lift is in the world's blocks: high ground is stretched taller there, so it takes less.
                    double raised = Relief.Unstretch(Relief.Stretch(heights[i], gentle) + lift[i], gentle) - heights[i];
                    heights[i] += (float)Math.Min(raised, room[i]);
                }
            }

            return clear;
        }

        /// <summary>How far each cell may rise without closing the gap of a stream that keeps its bed, in simulated blocks.</summary>
        private static float[] GapRoom(int n, int cellBlocks, float[] heights, bool[] outlet)
        {
            int count = n * n;
            FlowRouting.Route(n, n, heights, outlet, false, null, out _, out int[] receivers, out int[] order);
            var own = new double[count];
            Array.Fill(own, (double)cellBlocks * cellBlocks / 1e6);
            double[] area = FlowRouting.Accumulate(receivers, order, own);
            var room = new float[count];
            for (int i = 0; i < count; i++)
            {
                room[i] = area[i] >= GapAreaKm2 && !outlet[i] ? 0 : float.MaxValue;
            }

            float step = (float)(GapSlope * cellBlocks);
            float diagonal = step * MathF.Sqrt(2);
            void Ease(int i, int x, int z, int side)
            {
                if (x - side >= 0 && x - side < n)
                {
                    room[i] = Math.Min(room[i], room[i - side] + step);
                }

                if (z - side < 0 || z - side >= n)
                {
                    return;
                }

                int row = i - side * n;
                room[i] = Math.Min(room[i], room[row] + step);
                room[i] = Math.Min(room[i], (x > 0 ? room[row - 1] : float.MaxValue) + diagonal);
                room[i] = Math.Min(room[i], (x < n - 1 ? room[row + 1] : float.MaxValue) + diagonal);
            }

            for (int i = 0; i < count; i++)
            {
                Ease(i, i % n, i / n, 1);
            }

            for (int i = count - 1; i >= 0; i--)
            {
                Ease(i, i % n, i / n, -1);
            }

            return room;
        }

        /// <summary>
        /// The scarp whose face a position is nearest, how far it is from the face's middle (positive on the high side) and
        /// the face's full height there, in blocks of a world 256 high; no scarp where none is within
        /// <see cref="ShiftReach"/>.
        /// </summary>
        public (Scarp Scarp, double Across, double Height) At(double x, double z)
        {
            (Scarp Scarp, double Across, double Height) best = (null, double.MaxValue, 0);
            foreach (Scarp scarp in PatchAt((int)Math.Floor(x / Patch), (int)Math.Floor(z / Patch)))
            {
                (double along, double across) = scarp.Place(x, z);
                double taper = scarp.Taper(along);
                if (taper > 0 && Math.Abs(across) < ShiftReach && Math.Abs(across) < Math.Abs(best.Across))
                {
                    best = (scarp, across, scarp.Height * taper);
                }
            }

            return best;
        }

        /// <summary>The scarps whose middles lie within a distance of a position, nearest first.</summary>
        public List<Scarp> Near(double x, double z, double radius)
        {
            double Distance(Scarp s) => (s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z);
            var found = new List<Scarp>();
            for (int cz = Cell(z - radius); cz <= Cell(z + radius); cz++)
            {
                for (int cx = Cell(x - radius); cx <= Cell(x + radius); cx++)
                {
                    found.AddRange(PlacedIn(cx, cz));
                }
            }

            found.RemoveAll(s => Distance(s) > radius * radius);
            found.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
            return found;
        }

        /// <summary>The scarps whose faces move the ground read anywhere in a patch.</summary>
        private Scarp[] PatchAt(int px, int pz)
        {
            long key = Key(px, pz);
            if (patches.TryGetValue(key, out Scarp[] list))
            {
                return list;
            }

            double x = (double)px * Patch;
            double z = (double)pz * Patch;
            list = Reaching(x, z, x + Patch, z + Patch, ShiftReach);
            if (patches.Count > MaxPatches)
            {
                patches.Clear();
            }

            patches[key] = list;
            return list;
        }

        /// <summary>The scarps with any of the ground from their faces' feet to a distance behind them in a block rectangle, always in the same order.</summary>
        private Scarp[] Reaching(double minX, double minZ, double maxX, double maxZ, double behind)
        {
            double reach = LongestHalf + behind + 2 * RowSpacing;
            double middleX = (minX + maxX) / 2;
            double middleZ = (minZ + maxZ) / 2;
            double radius = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxZ - minZ) * (maxZ - minZ)) / 2;
            List<Scarp> found = null;
            for (int cz = Cell(minZ - reach); cz <= Cell(maxZ + reach); cz++)
            {
                for (int cx = Cell(minX - reach); cx <= Cell(maxX + reach); cx++)
                {
                    foreach (Scarp scarp in PlacedIn(cx, cz))
                    {
                        // The rectangle's circle against the scarp's own box, with room for the line's wander.
                        double dx = middleX - scarp.X;
                        double dz = middleZ - scarp.Z;
                        double along = Math.Abs(dz * scarp.UpX - dx * scarp.UpZ);
                        double across = dx * scarp.UpX + dz * scarp.UpZ;
                        const double Wander = 560;
                        if (along < scarp.HalfLength + radius && across > -ShiftReach - Wander - radius && across < Math.Min(behind, Math.Max(ShiftReach, scarp.Back)) + Wander + radius)
                        {
                            (found ??= new List<Scarp>()).Add(scarp);
                        }
                    }
                }
            }

            return found == null ? Array.Empty<Scarp>() : found.ToArray();
        }

        /// <summary>A square's scarps to build when first asked for; apart from the look-ups, which make nothing when they are there.</summary>
        private static Retried<Scarp[]> Later(Func<int, int, Scarp[]> build, int cx, int cz)
        {
            return new Retried<Scarp[]>(() => build(cx, cz));
        }

        private Scarp[] PlacedIn(int cx, int cz)
        {
            return placed.GetOrAdd(Key(cx, cz), static (_, at) => Later(at.Self.Thin, at.X, at.Z), (Self: this, X: cx, Z: cz)).Value;
        }

        private Scarp[] CandidatesIn(int cx, int cz)
        {
            return candidates.GetOrAdd(Key(cx, cz), static (_, at) => Later(at.Self.Propose, at.X, at.Z), (Self: this, X: cx, Z: cz)).Value;
        }

        /// <summary>
        /// A square's candidates, unless one of higher priority near by crosses them: scarps never cross, and the same
        /// ones are left out whichever square is asked for first.
        /// </summary>
        private Scarp[] Thin(int cx, int cz)
        {
            Scarp[] own = CandidatesIn(cx, cz);
            if (own.Length == 0)
            {
                return own;
            }

            int cells = (int)Math.Ceiling((2 * LongestHalf + 4 * RowSpacing) / SiteSpacing) + 1;
            for (int dz = -cells; dz <= cells; dz++)
            {
                for (int dx = -cells; dx <= cells; dx++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }

                    foreach (Scarp other in CandidatesIn(cx + dx, cz + dz))
                    {
                        foreach (Scarp scarp in own)
                        {
                            if (other.Priority > scarp.Priority && (Crosses(scarp, other) || Crosses(other, scarp)))
                            {
                                return Array.Empty<Scarp>();
                            }
                        }
                    }
                }
            }

            return own;
        }

        /// <summary>Whether any of a scarp's line comes too near the face of another.</summary>
        private static bool Crosses(Scarp line, Scarp other)
        {
            for (int k = -8; k <= 8; k++)
            {
                (double x, double z) = line.At(k / 8.0 * line.HalfLength, 0);
                (double along, double across) = other.Place(x, z);
                if (Math.Abs(along) < other.HalfLength + 400 && Math.Abs(across) < 2 * ShiftReach)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The scarps one square would hold: what the rock and the plates there make, if anything.</summary>
        private Scarp[] Propose(int cx, int cz)
        {
            double Pick(int salt) => ValueNoise.Hash(seed + 2100 + salt, cx, cz);
            double x = (cx + 0.1 + 0.8 * Pick(0)) * SiteSpacing;
            double z = (cz + 0.1 + 0.8 * Pick(1)) * SiteSpacing;
            Bedrock.Setting setting = bedrock.SettingAt(x, z);
            double inland = continents?.InlandDistanceAt(x, z) ?? Continents.InlandCap;
            double chance = Pick(2);
            double size = Pick(3);
            double turn = 0.5 * (Pick(4) - 0.5);
            var scarp = new Scarp { X = x, Z = z, Seed = seed + 2131 + (int)(Pick(5) * 1e6), Priority = Pick(6) };
            int row = 1;
            if (setting.Oceanic > 0.4)
            {
                return Array.Empty<Scarp>();
            }

            if (setting.Rift > 0.3 || setting.Flank > 0.35)
            {
                // The risen side is away from a rift's axis, but towards a range's core.
                bool rift = setting.Rift > setting.Flank;
                if (chance > (rift ? 0.9 : 0.55))
                {
                    return Array.Empty<Scarp>();
                }

                (double gx, double gz) = Slope(BoundaryDistance, x, z);
                scarp.Kind = Kind.Fault;
                scarp.Priority += 0.5;
                Face(scarp, rift ? gx : -gx, rift ? gz : -gz, turn);
                scarp.HalfLength = 2200 + 2600 * size;
                scarp.Height = 18 + 24 * size;
                scarp.Back = 2200 + 1600 * Pick(7);
                scarp.FaceHalf = 14 + 18 * Pick(8);
            }
            else if (continents != null && inland > 4500 && inland < 15000 && chance < 0.45 && LowSeaward(x, z))
            {
                (double gx, double gz) = Slope(continents.InlandDistanceAt, x, z);
                scarp.Kind = Kind.Escarpment;
                scarp.Priority += 1;
                Face(scarp, gx, gz, turn);
                scarp.HalfLength = 4500 + 3000 * size;
                scarp.Height = 38 + 26 * size;
                scarp.Back = 5000 + 1500 * Pick(7);
                scarp.FaceHalf = 24 + 14 * Pick(8);
            }
            else if (bedrock.FlatLayersAt(x, z) > 0.3 && chance > 0.5)
            {
                // Coastal layers dip to the sea, so their edges face inland; elsewhere the dip turns slowly over the land.
                bool coastal = setting.Coastal > 0.3;
                (double gx, double gz) = coastal ? Slope(continents.InlandDistanceAt, x, z) : Slope((px, pz) => ValueNoise.Sample(seed + 2129, px, pz, 40000), x, z);
                scarp.Kind = Kind.Cuesta;
                Face(scarp, coastal ? -gx : gx, coastal ? -gz : gz, turn);
                scarp.HalfLength = 2600 + 2800 * size;
                scarp.Height = 15 + 13 * size;
                scarp.Back = 1500 + 900 * Pick(7);
                scarp.FaceHalf = 14 + 14 * Pick(8);
                row = 1 + (int)(3 * Pick(9));
            }
            else
            {
                return Array.Empty<Scarp>();
            }

            var found = new List<Scarp>();
            for (int k = 0; k < row; k++)
            {
                double offset = (k - (row - 1) / 2.0) * RowSpacing;
                var member = new Scarp
                {
                    Kind = scarp.Kind,
                    X = x + offset * scarp.UpX,
                    Z = z + offset * scarp.UpZ,
                    UpX = scarp.UpX,
                    UpZ = scarp.UpZ,
                    HalfLength = scarp.HalfLength * (k == 0 ? 1 : 0.7 + 0.3 * Pick(10 + k)),
                    Height = scarp.Height * (k == 0 ? 1 : 0.65 + 0.5 * Pick(20 + k)),
                    Back = scarp.Back,
                    FaceHalf = scarp.FaceHalf,
                    // A row shares its line's large swings, so its faces keep their distance.
                    Seed = scarp.Seed,
                    Priority = scarp.Priority,
                };
                if (OnLand(member))
                {
                    found.Add(member);
                }
            }

            return found.ToArray();
        }

        /// <summary>Whether a scarp's face keeps clear of the sea and of oceanic crust all along.</summary>
        private bool OnLand(Scarp scarp)
        {
            if (continents == null)
            {
                return true;
            }

            for (int k = -8; k <= 8; k++)
            {
                for (int side = -1; side <= 1; side++)
                {
                    (double x, double z) = scarp.At(k / 8.0 * scarp.HalfLength, side * ShiftReach);
                    if (continents.SeaValueAt(x, z) > 0 || continents.InlandDistanceAt(x, z) < SeaClearance)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Whether the land towards the sea from a position rises slowly: an escarpment looks out over low country, not a range.</summary>
        private bool LowSeaward(double x, double z)
        {
            (double gx, double gz) = Slope(continents.InlandDistanceAt, x, z);
            double length = Math.Max(1e-6, Math.Sqrt(gx * gx + gz * gz));
            for (int k = 1; k <= 3; k++)
            {
                if (plates.UpliftAt(x - 1200 * k * gx / length, z - 1200 * k * gz / length) > 0.6)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Turns a scarp's high side towards a direction, swung by an angle in radians.</summary>
        private static void Face(Scarp scarp, double towardX, double towardZ, double turn)
        {
            double angle = Math.Atan2(towardZ, towardX) + turn;
            scarp.UpX = Math.Cos(angle);
            scarp.UpZ = Math.Sin(angle);
        }

        /// <summary>Direction in which a value grows fastest at a position (not of unit length).</summary>
        private static (double X, double Z) Slope(Func<double, double, double> value, double x, double z)
        {
            const double Step = 400;
            return (value(x + Step, z) - value(x - Step, z), value(x, z + Step) - value(x, z - Step));
        }

        /// <summary>Distance from a position to the nearest plate boundary, in blocks.</summary>
        private double BoundaryDistance(double x, double z)
        {
            Span<double> distances = stackalloc double[Plates.Neighbours];
            plates.Around(x, z, distances, out _, out _, out double best);
            double second = double.MaxValue;
            for (int k = 0; k < distances.Length; k++)
            {
                if (distances[k] > best && distances[k] < second)
                {
                    second = distances[k];
                }
            }

            return (second - best) / 2;
        }

        private static int Cell(double value)
        {
            return (int)Math.Floor(value / SiteSpacing);
        }

        private static long Key(int x, int z)
        {
            return CellKey.Of(x, z);
        }

        /// <summary>Smoothstep of a value clamped to 0..1.</summary>
        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
