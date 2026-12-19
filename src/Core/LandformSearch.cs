using System;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Finds the nearest mountain summit, plateau or valley floor on a square grid of ground heights around a point.
    /// The tests are simple shape rules on the grid, not the game's landform names: a summit is the highest point
    /// around and stands well above sea level and its surroundings; a plateau is high ground that is flat on top and
    /// falls away to lower land nearby; a valley floor is the lowest dry point across a valley whose sides rise well
    /// above it.
    /// </summary>
    public static class LandformSearch
    {
        /// <summary>The kinds of place that can be searched for.</summary>
        public enum Kind
        {
            Mountain,
            Plateau,
            Valley,
        }

        /// <summary>Kind names as typed in the command.</summary>
        public static readonly string[] Names = { "mountain", "plateau", "valley" };

        /// <summary>Lowest share of the room between sea level and the top of the world that a summit must reach.</summary>
        public const double MountainShare = 0.4;

        /// <summary>Blocks a summit must stand above the lowest ground within <see cref="MountainReach"/> cells.</summary>
        public const int MountainProminence = 40;

        /// <summary>Cells around a summit that must all be lower (it is the top of its area).</summary>
        public const int MountainTop = 4;

        /// <summary>Cells around a summit its prominence is measured over.</summary>
        public const int MountainReach = 8;

        /// <summary>Lowest share of the room between sea level and the top of the world that a plateau must reach.</summary>
        public const double PlateauShare = 0.25;

        /// <summary>Cells around a plateau's centre that must lie within <see cref="PlateauFlatness"/> blocks of it.</summary>
        public const int PlateauTop = 3;

        /// <summary>Most blocks the top of a plateau may rise or fall around its centre.</summary>
        public const int PlateauFlatness = 6;

        /// <summary>Blocks the land must fall below a plateau's top within <see cref="PlateauReach"/> cells.</summary>
        public const int PlateauDrop = 25;

        /// <summary>Cells around a plateau searched for the land it stands above.</summary>
        public const int PlateauReach = 10;

        /// <summary>Blocks both sides of a valley must rise above its floor.</summary>
        public const int ValleyDepth = 30;

        /// <summary>Cells from a valley floor its sides are measured at.</summary>
        public const int ValleyReach = 6;

        /// <summary>Cells at the grid's edge that are never chosen: the widest reach any test looks around a cell.</summary>
        public const int Margin = PlateauReach;

        /// <summary>
        /// The grid cell of the nearest place of a kind, or null if there is none. The grid is size by size cells,
        /// indexed z * size + x, centred on the start point (cell size / 2); heights are blocks above sea level and wet
        /// marks salt water or open water, where no place is chosen.
        /// </summary>
        /// <param name="heights">Ground height of each cell, in blocks above sea level.</param>
        /// <param name="wet">Salt water at each cell.</param>
        /// <param name="size">Cells along a side.</param>
        /// <param name="room">Blocks between sea level and the top of the world.</param>
        /// <param name="kind">What to look for.</param>
        public static (int X, int Z)? Nearest(float[] heights, bool[] wet, int size, int room, Kind kind)
        {
            int centre = size / 2;
            (int X, int Z)? best = null;
            double bestDistance = double.MaxValue;
            for (int z = 0; z < size; z++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Near the grid's edge the land around a cell is only partly known.
                    if (x < Margin || z < Margin || x >= size - Margin || z >= size - Margin)
                    {
                        continue;
                    }

                    double distance = (x - centre) * (x - centre) + (z - centre) * (z - centre);
                    if (distance >= bestDistance || !Matches(heights, wet, size, room, kind, x, z))
                    {
                        continue;
                    }

                    best = (x, z);
                    bestDistance = distance;
                }
            }

            return best;
        }

        /// <summary>Whether one cell is a place of a kind (see <see cref="Nearest"/>).</summary>
        public static bool Matches(float[] heights, bool[] wet, int size, int room, Kind kind, int x, int z)
        {
            int i = z * size + x;
            if (wet[i])
            {
                return false;
            }

            float h = heights[i];
            switch (kind)
            {
                case Kind.Mountain:
                {
                    if (h < MountainShare * room)
                    {
                        return false;
                    }

                    (_, float highTop, _) = Around(heights, wet, size, x, z, MountainTop);
                    if (highTop > h)
                    {
                        return false;
                    }

                    (float low, _, _) = Around(heights, wet, size, x, z, MountainReach);
                    return h - low >= MountainProminence;
                }

                case Kind.Plateau:
                {
                    if (h < PlateauShare * room)
                    {
                        return false;
                    }

                    (float low, float high, bool anyWet) = Around(heights, wet, size, x, z, PlateauTop);
                    if (anyWet || high - h > PlateauFlatness || h - low > PlateauFlatness)
                    {
                        return false;
                    }

                    (float lowest, _, _) = Around(heights, wet, size, x, z, PlateauReach);
                    return h - lowest >= PlateauDrop;
                }

                case Kind.Valley:
                {
                    if (h < 1)
                    {
                        return false;
                    }

                    // Both sides rise: on at least one of the four axes through the floor, the cell is the lowest across
                    // the valley (its neighbours on that axis are no lower; along the valley the floor may fall) and the
                    // ground at the reach on each side stands the valley's depth above it.
                    int r = ValleyReach;
                    return Rises(heights, size, x, z, r, 0, h) || Rises(heights, size, x, z, 0, r, h)
                        || Rises(heights, size, x, z, r, r, h) || Rises(heights, size, x, z, r, -r, h);
                }

                default:
                    return false;
            }
        }

        private static bool Rises(float[] heights, int size, int x, int z, int dx, int dz, float h)
        {
            int ax = x + dx;
            int az = z + dz;
            int bx = x - dx;
            int bz = z - dz;
            if (ax < 0 || az < 0 || bx < 0 || bz < 0 || ax >= size || az >= size || bx >= size || bz >= size)
            {
                return false;
            }

            int sx = Math.Sign(dx);
            int sz = Math.Sign(dz);
            return heights[(z + sz) * size + x + sx] >= h && heights[(z - sz) * size + x - sx] >= h
                && heights[az * size + ax] - h >= ValleyDepth && heights[bz * size + bx] - h >= ValleyDepth;
        }

        /// <summary>Lowest and highest height, and whether any cell is wet, in the square of a radius around a cell, leaving out the cell itself.</summary>
        private static (float Low, float High, bool AnyWet) Around(float[] heights, bool[] wet, int size, int x, int z, int radius)
        {
            float low = float.MaxValue;
            float high = float.MinValue;
            bool anyWet = false;
            for (int dz = -radius; dz <= radius; dz++)
            {
                int zz = z + dz;
                if (zz < 0 || zz >= size)
                {
                    continue;
                }

                for (int dx = -radius; dx <= radius; dx++)
                {
                    int xx = x + dx;
                    if (xx < 0 || xx >= size || (dx == 0 && dz == 0))
                    {
                        continue;
                    }

                    float v = heights[zz * size + xx];
                    low = Math.Min(low, v);
                    high = Math.Max(high, v);
                    anyWet |= wet[zz * size + xx];
                }
            }

            return (low, high, anyWet);
        }
    }
}
