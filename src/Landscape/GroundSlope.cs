using System;
using System.Threading;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// How steep the land is over some tens of blocks, for detail that only suits slopes. Measured on a lattice of points
    /// and read smoothly between them, so a chunk column costs a few extra ground reads instead of several for every
    /// block column. The value depends on the position alone, whatever is read before it and on whichever thread.
    /// </summary>
    public sealed class GroundSlope : IDisposable
    {
        /// <summary>Distance between lattice points, in blocks; it divides the planning grid's cells, whose corners then need one point each.</summary>
        public const int Spacing = 16;

        /// <summary>Distance on each side of a lattice point over which its slope is measured, in blocks.</summary>
        public const int Reach = 24;

        /// <summary>Lattice points each thread remembers; a power of two.</summary>
        private const int Remembered = 1024;

        private readonly Func<double, double, double> height;
        private readonly ThreadLocal<Memory> memories = new ThreadLocal<Memory>(() => new Memory());

        /// <param name="height">Smooth ground height at a block position, in blocks; must be safe to call from several threads.</param>
        public GroundSlope(Func<double, double, double> height)
        {
            this.height = height ?? throw new ArgumentNullException(nameof(height));
        }

        /// <summary>Steepness at a block position, as rise over run.</summary>
        public double At(int x, int z)
        {
            int latticeX = Math.DivRem(x, Spacing, out int offX);
            int latticeZ = Math.DivRem(z, Spacing, out int offZ);
            if (offX < 0)
            {
                latticeX--;
                offX += Spacing;
            }

            if (offZ < 0)
            {
                latticeZ--;
                offZ += Spacing;
            }

            double fx = offX / (double)Spacing;
            double fz = offZ / (double)Spacing;
            double near = Between(latticeX, latticeZ, fx);
            return offZ == 0 ? near : near + (Between(latticeX, latticeZ + 1, fx) - near) * fz;
        }

        private double Between(int latticeX, int latticeZ, double fx)
        {
            double left = Point(latticeX, latticeZ);
            return fx == 0 ? left : left + (Point(latticeX + 1, latticeZ) - left) * fx;
        }

        private double Point(int latticeX, int latticeZ)
        {
            Memory memory = memories.Value;
            long key = ((long)latticeX << 32) | (uint)latticeZ;
            int slot = (latticeX * 31 + latticeZ) & (Remembered - 1);
            if (memory.Filled[slot] && memory.Keys[slot] == key)
            {
                return memory.Slopes[slot];
            }

            double x = (double)latticeX * Spacing;
            double z = (double)latticeZ * Spacing;
            double alongX = (height(x + Reach, z) - height(x - Reach, z)) / (2 * Reach);
            double alongZ = (height(x, z + Reach) - height(x, z - Reach)) / (2 * Reach);
            double slope = Math.Sqrt(alongX * alongX + alongZ * alongZ);
            memory.Filled[slot] = true;
            memory.Keys[slot] = key;
            memory.Slopes[slot] = slope;
            return slope;
        }

        public void Dispose()
        {
            memories.Dispose();
        }

        private sealed class Memory
        {
            public readonly bool[] Filled = new bool[Remembered];
            public readonly long[] Keys = new long[Remembered];
            public readonly double[] Slopes = new double[Remembered];
        }
    }
}
