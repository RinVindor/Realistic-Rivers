namespace RealisticRivers.Core
{
    /// <summary>Fills in for block columns of a square whose land could not be read, from the ones that could.</summary>
    public static class MissingColumns
    {
        /// <summary>
        /// For each column of a square (indexed z * size + x), the column to copy: itself when it was read, otherwise the
        /// nearest one that was, or -1 when none of the square was read.
        /// </summary>
        /// <param name="missing">Which columns could not be read.</param>
        /// <param name="size">Side of the square, in columns.</param>
        public static int[] Sources(bool[] missing, int size)
        {
            var sources = new int[missing.Length];
            for (int i = 0; i < missing.Length; i++)
            {
                sources[i] = missing[i] ? Nearest(missing, size, i % size, i / size) : i;
            }

            return sources;
        }

        private static int Nearest(bool[] missing, int size, int x, int z)
        {
            int best = -1;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < missing.Length; i++)
            {
                if (missing[i])
                {
                    continue;
                }

                int dx = i % size - x;
                int dz = i / size - z;
                int distance = dx * dx + dz * dz;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
        }
    }
}
