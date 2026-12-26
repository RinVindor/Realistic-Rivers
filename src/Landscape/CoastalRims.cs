using System;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Holds lakes back by the land the sea leaves standing. The simulated land reaches out under the ocean map's shallow
    /// water, which lowers it only once columns are built; a lake levelled on the land before that would lie behind a
    /// ridge that ends up under the sea, and its water would stand as a wall along the coast. Here the sea is taken off
    /// first: water runs out wherever the sea lowers the ground, and over the ground beside the sea that waves reshape.
    /// </summary>
    public static class CoastalRims
    {
        /// <summary>
        /// Cells around drowned ground that hold no lake back: at 64-block cells, about as far as beaches, dunes and
        /// cliffs (see <see cref="Shores"/>) change the ground.
        /// </summary>
        public const int ShoreCells = 2;

        /// <summary>
        /// The ground height, in simulated blocks above sea level, that the sea leaves of a simulated height at a position:
        /// the height itself where the ocean map has no sea, below 0 where the ground is drowned.
        /// </summary>
        public delegate float SeaCut(double x, double z, float height);

        /// <summary>
        /// The heights lakes are levelled on, and in <paramref name="outlet"/> the cells their water runs out by: those the
        /// sea lowers, and those within <see cref="ShoreCells"/> of drowned ground, which count as no higher than the sea.
        /// </summary>
        /// <param name="n">Cells per side.</param>
        /// <param name="heights">Simulated heights; left as they are.</param>
        /// <param name="left">What the sea leaves of each of them (see <see cref="SeaCut"/>).</param>
        /// <param name="outlet">Cells water already leaves by; the coast's are added.</param>
        public static float[] Open(int n, float[] heights, float[] left, bool[] outlet)
        {
            var rims = (float[])heights.Clone();
            for (int i = 0; i < rims.Length; i++)
            {
                if (left[i] < heights[i])
                {
                    outlet[i] = true;
                    rims[i] = left[i];
                }
            }

            for (int i = 0; i < rims.Length; i++)
            {
                if (left[i] >= 0)
                {
                    continue;
                }

                int x = i % n;
                int z = i / n;
                for (int nz = Math.Max(0, z - ShoreCells); nz <= Math.Min(n - 1, z + ShoreCells); nz++)
                {
                    for (int nx = Math.Max(0, x - ShoreCells); nx <= Math.Min(n - 1, x + ShoreCells); nx++)
                    {
                        int near = nz * n + nx;
                        outlet[near] = true;
                        rims[near] = Math.Min(rims[near], 0);
                    }
                }
            }

            return rims;
        }
    }
}
