using System;
using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// The light around many glowing blocks of one kind, worked out in one pass. Light loses 1 a block, and what the
    /// block it passes through absorbs. Each block gets the strongest light that reaches it from any source, so the
    /// work grows with the space that is lit and not with the number of sources that reach each block of it.
    /// </summary>
    public sealed class LightFlood
    {
        /// <summary>Brightest light there is.</summary>
        public const int MaxLevel = 31;

        /// <summary>What <see cref="Absorption"/> returns where there is no block to light.</summary>
        public const int Nothing = -1;

        private readonly List<(int X, int Y, int Z)>[] byLevel = new List<(int X, int Y, int Z)>[MaxLevel + 1];
        private byte[] levels = Array.Empty<byte>();

        /// <summary>Light the block at a position absorbs on top of the 1 lost each block, or <see cref="Nothing"/>.</summary>
        public delegate int Absorption(int x, int y, int z);

        /// <summary>Takes the light level a block gets, 1 to <see cref="MaxLevel"/>.</summary>
        public delegate void Lit(int x, int y, int z, int level);

        public LightFlood()
        {
            for (int level = 0; level <= MaxLevel; level++)
            {
                byLevel[level] = new List<(int X, int Y, int Z)>();
            }
        }

        /// <summary>Lights everything the sources reach. <paramref name="lit"/> is called once for each block, sources included.</summary>
        /// <param name="sources">Positions of the glowing blocks; a position may come more than once.</param>
        /// <param name="brightness">Light of each source, 1 to <see cref="MaxLevel"/>.</param>
        public void Run(IReadOnlyList<(int X, int Y, int Z)> sources, int brightness, Absorption absorption, Lit lit)
        {
            if (sources.Count == 0 || brightness <= 0)
            {
                return;
            }

            brightness = Math.Min(brightness, MaxLevel);
            (int minX, int minY, int minZ) = sources[0];
            (int maxX, int maxY, int maxZ) = sources[0];
            foreach ((int x, int y, int z) in sources)
            {
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                minZ = Math.Min(minZ, z);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
                maxZ = Math.Max(maxZ, z);
            }

            minX -= brightness;
            minY -= brightness;
            minZ -= brightness;
            int sizeX = maxX + brightness - minX + 1;
            int sizeZ = maxZ + brightness - minZ + 1;
            int size = checked(sizeX * sizeZ * (maxY + brightness - minY + 1));
            if (levels.Length < size)
            {
                levels = new byte[size];
            }
            else
            {
                Array.Clear(levels, 0, size);
            }

            foreach ((int x, int y, int z) in sources)
            {
                int i = ((y - minY) * sizeZ + z - minZ) * sizeX + x - minX;
                if (levels[i] == 0)
                {
                    levels[i] = (byte)brightness;
                    byLevel[brightness].Add((x, y, z));
                }
            }

            // Brightest first, so a block's level is final when its turn comes.
            for (int level = brightness; level > 0; level--)
            {
                List<(int X, int Y, int Z)> blocks = byLevel[level];
                foreach ((int x, int y, int z) in blocks)
                {
                    int i = ((y - minY) * sizeZ + z - minZ) * sizeX + x - minX;
                    int absorbed = levels[i] == level ? absorption(x, y, z) : Nothing;
                    if (absorbed == Nothing)
                    {
                        continue;
                    }

                    lit(x, y, z, level);
                    int next = level - 1 - absorbed;
                    if (next <= 0)
                    {
                        continue;
                    }

                    Spread(x + 1, y, z, i + 1, next);
                    Spread(x - 1, y, z, i - 1, next);
                    Spread(x, y, z + 1, i + sizeX, next);
                    Spread(x, y, z - 1, i - sizeX, next);
                    Spread(x, y + 1, z, i + sizeX * sizeZ, next);
                    Spread(x, y - 1, z, i - sizeX * sizeZ, next);
                }

                blocks.Clear();
            }
        }

        private void Spread(int x, int y, int z, int i, int level)
        {
            if (levels[i] < level)
            {
                levels[i] = (byte)level;
                byLevel[level].Add((x, y, z));
            }
        }
    }
}
