using System;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Cuts gullies with sharp spurs between them into the flanks of high ranges, and saddles into their crests. The
    /// simulated land is made on 64-block cells, on which a mountainside is a smooth ramp and a summit a dome. Each gully
    /// runs down the slope of the simulated land and smaller ones branch into it, so water finds its way down them, and
    /// the crest between two flanks is left as a narrow ridge.
    /// </summary>
    /// <remarks>
    /// The method is directional noise: patches of waves whose crests run down the slope, each finer set turned by the
    /// slopes of the one before it. It follows Clay John's "Eroded Terrain Noise" (2018) and Rune Skovbo Johansen's
    /// writing on it, and phasor noise (Tricard et al. 2019, "Procedural Phasor Noise", ACM Transactions on Graphics 38(4));
    /// written anew here from the idea. Sizes are tuned for game heights on previews.
    /// </remarks>
    public sealed class Gullies
    {
        /// <summary>Distance between neighbouring large gullies, in blocks.</summary>
        public const double Spacing = 260;

        /// <summary>Depth of the largest gullies, as a share of the room above sea level.</summary>
        public const double DepthShare = 0.22;

        /// <summary>Sets of gullies, each smaller than the one before it.</summary>
        private const int Sets = 3;

        /// <summary>Depth of each set as a share of the one before it.</summary>
        private const double SetDepth = 0.42;

        /// <summary>Spacing of each set as a share of the one before it.</summary>
        private const double SetSpacing = 0.45;

        /// <summary>Share of its height above the valley floor that one set of gullies takes from ground near the floor: all sets together take less than the whole, so gullies end above the valley they run into.</summary>
        private const double MostCut = 0.6;

        /// <summary>Slope of the simulated land, as rise over run, up to which ground is crest or flat and has no gullies.</summary>
        private const double CrestSlope = 0.01;

        /// <summary>Slope from which gullies are cut to their full depth.</summary>
        private const double FlankSlope = 0.06;

        /// <summary>Depth of the saddles in crests, as a share of the largest gullies' depth.</summary>
        private const double SaddleDepth = 0.45;

        /// <summary>The same with <see cref="LandOptions.BoldRanges"/>, whose ranges have broader tops.</summary>
        private const double BoldSaddleDepth = 0.8;

        /// <summary>Distance over which crests rise and fall between peaks and saddles, in blocks.</summary>
        private const double SaddleSpacing = 170;

        /// <summary>Distance from its middle at which a patch of waves has faded out, as a share of the spacing: where the weight in <see cref="Waves"/> reaches 0.</summary>
        private const double PatchReach = 1.5;

        /// <summary>Distance between the points whose heights give the land's slope, in blocks; the planning grid's cells are a multiple of it.</summary>
        private const int Lattice = 16;

        /// <summary>Points each thread remembers; a power of two, enough for several rows of a planning grid, so its corners are read once.</summary>
        private const int Remembered = 16384;

        private readonly int seed;
        private readonly double room;
        private readonly double steepness;
        private readonly Func<double, double, double> ground;
        private readonly Func<double, double> fit;
        private readonly double foot;
        private readonly double saddleDepth;
        private readonly bool allPatches;

        /// <summary>Not disposed by hand: a world map export may still read land while the server stops, and it is freed with this object.</summary>
        private readonly ThreadLocal<Memory> memories = new ThreadLocal<Memory>(() => new Memory());

        /// <param name="seed">World seed.</param>
        /// <param name="room">Blocks between the sea level and the highest peak there can be.</param>
        /// <param name="ground">Simulated ground height at a block position; must be safe to call from several threads.</param>
        /// <param name="fit">World blocks above sea level of a simulated height (see <see cref="Relief.Fit"/>).</param>
        /// <param name="boldRanges">Whether the land has <see cref="LandOptions.BoldRanges"/>.</param>
        /// <param name="seamless">Whether the land has <see cref="LandOptions.SeamlessGullies"/>.</param>
        public Gullies(int seed, double room, Func<double, double, double> ground, Func<double, double> fit, bool boldRanges = false, bool seamless = true)
        {
            this.seed = seed;
            this.room = room;
            this.ground = ground ?? throw new ArgumentNullException(nameof(ground));
            this.fit = fit ?? throw new ArgumentNullException(nameof(fit));
            allPatches = seamless;
            saddleDepth = boldRanges ? BoldSaddleDepth : SaddleDepth;
            foot = fit(Relief.GentleFull);
            steepness = (fit(Relief.RangeHeight) - foot) / (Relief.RangeHeight - Relief.GentleFull);
        }

        /// <summary>How much lower the ground stands at a position than its height without gullies, in blocks.</summary>
        /// <param name="x">Block position.</param>
        /// <param name="z">Block position.</param>
        /// <param name="height">Simulated ground height there.</param>
        /// <param name="fitted">The same in world blocks above sea level.</param>
        /// <param name="relief">The ground's height above the valley floor, in simulated blocks.</param>
        public double CutAt(double x, double z, double height, double fitted, double relief)
        {
            // Only ground above the hills is cut, and least near the valley floor.
            double free = Math.Min(fitted - foot, relief >= height ? fitted : fitted - fit(height - relief));
            if (height <= Relief.GentleFull || free <= 0)
            {
                return 0;
            }

            double depth = DepthShare * room;
            return depth * (1 - Math.Exp(-MostCut * free / depth)) * ShareAt(x, z, depth);
        }

        /// <summary>Depth of the cut as a share of the largest gullies' depth: 0 on spurs and the peaks of crests.</summary>
        private double ShareAt(double x, double z, double depth)
        {
            (double slopeX, double slopeZ) = SlopeAt(x, z);
            double steep = Math.Sqrt(slopeX * slopeX + slopeZ * slopeZ) + 1e-9;
            double flank = Ramp(steep, CrestSlope, FlankSlope);
            double saddle = saddleDepth * Ramp(ValueNoise.Sample(seed + 1901, x, z, SaddleSpacing), 0.3, 0.8);
            double alongX = slopeX;
            double alongZ = slopeZ;
            double spacing = Spacing;
            double size = 1;
            double cut = 0;
            for (int set = 0; set < Sets; set++)
            {
                double along = Math.Sqrt(alongX * alongX + alongZ * alongZ) + 1e-9;
                (double wave, double side) = Waves(seed + 1910 + 3 * set, x, z, alongX / along, alongZ / along, spacing, allPatches);
                cut += size * (flank * (1 - wave) / 2 + (1 - flank) * saddle);

                // The sides of these gullies turn the next, finer ones into them.
                double turn = Math.PI / spacing * size * depth / steepness * flank * side;
                alongX += turn * alongZ / along;
                alongZ -= turn * slopeX / steep;
                size *= SetDepth;
                spacing *= SetSpacing;
            }

            return cut;
        }

        /// <summary>
        /// Waves whose crests run along a direction, -1 in the gullies to 1 on the spurs, and how they lean sideways. Waves
        /// from randomly placed patches are blended, so gullies join and split where the slope turns.
        /// </summary>
        private static (double Wave, double Side) Waves(int seed, double x, double z, double alongX, double alongZ, double spacing, bool allPatches)
        {
            double u = x / spacing;
            double v = z / spacing;

            // A patch lies anywhere in its cell, so those within reach can be up to two cells away. Older worlds read the
            // nearest cells only, which leaves straight steps in the ground where a patch is dropped at a cell's edge.
            int firstX = allPatches ? (int)Math.Ceiling(u - PatchReach - 1) : (int)Math.Floor(u) - 1;
            int firstZ = allPatches ? (int)Math.Ceiling(v - PatchReach - 1) : (int)Math.Floor(v) - 1;
            int lastX = (int)Math.Floor(allPatches ? u + PatchReach : u + 1);
            int lastZ = (int)Math.Floor(allPatches ? v + PatchReach : v + 1);
            double cosine = 0;
            double sine = 0;
            double weights = 0;
            for (int j = firstZ; j <= lastZ; j++)
            {
                for (int i = firstX; i <= lastX; i++)
                {
                    double dx = u - i - ValueNoise.Hash(seed, i, j);
                    double dz = v - j - ValueNoise.Hash(seed + 1, i, j);
                    double weight = Math.Exp(-2 * (dx * dx + dz * dz)) - 0.0111;
                    if (weight <= 0)
                    {
                        continue;
                    }

                    (double s, double c) = Math.SinCos(2 * Math.PI * (dz * alongX - dx * alongZ));
                    cosine += weight * c;
                    sine += weight * s;
                    weights += weight;
                }
            }

            if (weights <= 0)
            {
                return (1, 0);
            }

            // Where patches cancel out the waves are strengthened, or gullies would fade out part way down.
            double strength = Math.Sqrt(cosine * cosine + sine * sine) / weights;
            double gain = Math.Min(1, 2 * strength) / (strength * weights + 1e-9);
            return (cosine * gain, sine * gain);
        }

        /// <summary>Slope of the simulated land, smooth between lattice points; the same whatever was read before.</summary>
        private (double X, double Z) SlopeAt(double x, double z)
        {
            double u = x / Lattice;
            double v = z / Lattice;
            int latticeX = (int)Math.Floor(u);
            int latticeZ = (int)Math.Floor(v);
            double fx = u - latticeX;
            double fz = v - latticeZ;
            Memory memory = memories.Value;
            (double ax, double az) = Point(memory, latticeX, latticeZ);
            (double bx, double bz) = Point(memory, latticeX + 1, latticeZ);
            (double cx, double cz) = Point(memory, latticeX, latticeZ + 1);
            (double dx, double dz) = Point(memory, latticeX + 1, latticeZ + 1);
            return (Mix(ax, bx, cx, dx, fx, fz), Mix(az, bz, cz, dz, fx, fz));
        }

        private static double Mix(double a, double b, double c, double d, double fx, double fz)
        {
            return (a * (1 - fx) + b * fx) * (1 - fz) + (c * (1 - fx) + d * fx) * fz;
        }

        private (double X, double Z) Point(Memory memory, int latticeX, int latticeZ)
        {
            return (
                (HeightAt(memory, latticeX + 1, latticeZ) - HeightAt(memory, latticeX - 1, latticeZ)) / (2 * Lattice),
                (HeightAt(memory, latticeX, latticeZ + 1) - HeightAt(memory, latticeX, latticeZ - 1)) / (2 * Lattice));
        }

        private double HeightAt(Memory memory, int latticeX, int latticeZ)
        {
            long key = ((long)latticeX << 32) | (uint)latticeZ;
            int slot = (latticeX + latticeZ * 2053) & (Remembered - 1);
            if (!memory.Filled[slot] || memory.Keys[slot] != key)
            {
                memory.Heights[slot] = ground((double)latticeX * Lattice, (double)latticeZ * Lattice);
                memory.Filled[slot] = true;
                memory.Keys[slot] = key;
            }

            return memory.Heights[slot];
        }

        private static double Ramp(double value, double from, double full)
        {
            double t = Math.Clamp((value - from) / (full - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        private sealed class Memory
        {
            public readonly bool[] Filled = new bool[Remembered];
            public readonly long[] Keys = new long[Remembered];
            public readonly double[] Heights = new double[Remembered];
        }
    }
}
