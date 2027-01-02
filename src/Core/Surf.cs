using System;

namespace RealisticRivers.Core
{
    /// <summary>What stands at the height of the water in a column near the shore.</summary>
    public enum ShoreCell
    {
        /// <summary>Anything that is neither the same water nor land, such as a river, a gap, or a chunk that is not loaded.</summary>
        Other,

        /// <summary>The sea or the lake the shore belongs to.</summary>
        Water,

        /// <summary>Land level with the water, which waves run up on.</summary>
        Beach,

        /// <summary>Land that stands above the water, which waves break against.</summary>
        Cliff
    }

    /// <summary>The columns around a block of still water, read by their distance from it.</summary>
    public interface IShoreCells
    {
        ShoreCell At(int dx, int dz);
    }

    /// <summary>The shore a block of still water lies at: how many blocks away it is, the way to it, and whether it is a cliff.</summary>
    public readonly struct ShoreSide
    {
        public ShoreSide(int distance, double towardsX, double towardsZ, bool cliff)
        {
            Distance = distance;
            TowardsX = towardsX;
            TowardsZ = towardsZ;
            Cliff = cliff;
        }

        /// <summary>Blocks to the shore, 1 for water that touches it, or 0 if there is none near.</summary>
        public int Distance { get; }

        /// <summary>Unit vector to the shore.</summary>
        public double TowardsX { get; }

        public double TowardsZ { get; }

        public bool Cliff { get; }

        public bool Found => Distance > 0;
    }

    /// <summary>
    /// The waves that reach a shore: where the shore is, how open the water in front of it is, and how strongly a wave
    /// breaks there at a moment. Waves come in one after another, each a little different, and reach neighbouring
    /// stretches of a coast at slightly different times.
    /// </summary>
    public static class Surf
    {
        /// <summary>Farthest from the shore that waves foam, in blocks.</summary>
        public const int Reach = 3;

        /// <summary>Time between two waves of the sea, in seconds.</summary>
        public const double SeaPeriod = 7;

        /// <summary>Time between two waves of a lake, in seconds.</summary>
        public const double LakePeriod = 4;

        /// <summary>Share of the period a wave takes to pass a place.</summary>
        private const double WaveShare = 0.35;

        /// <summary>Share of the period a wave takes to come one block closer to the shore.</summary>
        private const double ShareForBlock = 0.1;

        /// <summary>Length of coast over which waves arrive at about the same time, in blocks.</summary>
        private const double StretchLength = 28;

        /// <summary>Distances out from the shore at which open water is looked for, in blocks.</summary>
        private static readonly int[] OpenWaterAt = { 6, 12, 18, 24 };

        /// <summary>Finds the nearest shore within <see cref="Reach"/> of a block of still water.</summary>
        public static ShoreSide FindShore<T>(T cells)
            where T : IShoreCells
        {
            for (int distance = 1; distance <= Reach; distance++)
            {
                double sumX = 0;
                double sumZ = 0;
                int land = 0;
                int cliffs = 0;
                for (int dx = -distance; dx <= distance; dx += distance)
                {
                    for (int dz = -distance; dz <= distance; dz += distance)
                    {
                        ShoreCell cell = dx == 0 && dz == 0 ? ShoreCell.Water : cells.At(dx, dz);
                        if (cell != ShoreCell.Beach && cell != ShoreCell.Cliff)
                        {
                            continue;
                        }

                        double length = Math.Sqrt((dx * dx) + (dz * dz));
                        sumX += dx / length;
                        sumZ += dz / length;
                        land++;
                        cliffs += cell == ShoreCell.Cliff ? 1 : 0;
                    }
                }

                // Land on opposite sides leaves no way in for a wave.
                double total = Math.Sqrt((sumX * sumX) + (sumZ * sumZ));
                if (total > 0.3)
                {
                    return new ShoreSide(distance, sumX / total, sumZ / total, cliffs * 2 >= land);
                }

                if (land > 0)
                {
                    return default;
                }
            }

            return default;
        }

        /// <summary>How open the water in front of a shore is: 0 for a pool or a narrow inlet, 1 for the open sea or a large lake.</summary>
        public static double Openness<T>(T cells, ShoreSide shore)
            where T : IShoreCells
        {
            int open = 0;
            foreach (int distance in OpenWaterAt)
            {
                int dx = (int)Math.Round(-shore.TowardsX * distance);
                int dz = (int)Math.Round(-shore.TowardsZ * distance);
                if (cells.At(dx, dz) != ShoreCell.Water)
                {
                    break;
                }

                open++;
            }

            return open / (double)OpenWaterAt.Length;
        }

        /// <summary>
        /// Strength of the wave passing a place, 0 between waves and up to 1 at the crest of a large one. It passes water
        /// farther from the shore first.
        /// </summary>
        /// <param name="seconds">The time.</param>
        /// <param name="x">World X of the block of water.</param>
        /// <param name="z">World Z of the block of water.</param>
        /// <param name="distance">Blocks to the shore.</param>
        /// <param name="period">Time between two waves, in seconds.</param>
        public static double Wave(double seconds, int x, int z, int distance, double period)
        {
            double arrival = (seconds / period) + (2 * ValueNoise.Sample(31, x, z, StretchLength)) + ((distance - 1) * ShareForBlock);
            double wave = Math.Floor(arrival);
            double passed = (arrival - wave) / WaveShare;
            if (passed >= 1)
            {
                return 0;
            }

            double size = 0.5 + (0.5 * ValueNoise.Hash(32, (int)wave, 0));
            return size * Math.Sin(Math.PI * passed);
        }

        /// <summary>How much of a wave's strength the wind leaves: some swell in still air, all of it in a strong wind.</summary>
        public static double WindShare(double windSpeed)
        {
            return 0.4 + (0.6 * Math.Clamp(windSpeed, 0, 1));
        }
    }
}
