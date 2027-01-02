using System;
using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// The light around one glowing block, mixed from every glowing block in reach the way the game mixes it: each source's
    /// light spreads on its own, and a block keeps the colour and level of the first <see cref="MostSources"/> that reach
    /// it. The game makes several objects for every block lit, which it drops again right after; here the space they take
    /// is kept and used again. One thread at a time.
    /// </summary>
    public sealed class LightMix
    {
        /// <summary>Sources that count at one block.</summary>
        public const int MostSources = 15;

        /// <summary>Bytes of one source's light: hue, saturation, level.</summary>
        public const int BytesPerSource = 3;

        private const int Reach = LightFlood.MaxLevel;
        private const int Width = 2 * Reach + 1;
        private const int BytesPerBlock = MostSources * BytesPerSource;

        private static readonly (int X, int Y, int Z)[] Sides = { (0, 0, -1), (1, 0, 0), (0, 0, 1), (-1, 0, 0), (0, 1, 0), (0, -1, 0) };

        /// <summary>The number of the source that last came by, around that source.</summary>
        private readonly int[] passed = new int[Width * Width * Width];
        private readonly Queue<(int X, int Y, int Z, int Level)> spreading = new Queue<(int X, int Y, int Z, int Level)>();

        /// <summary>Where each block lit so far stands in the lists below, by its place around the block started on.</summary>
        private readonly Dictionary<int, int> entries = new Dictionary<int, int>();
        private readonly List<(int X, int Y, int Z)> positions = new List<(int X, int Y, int Z)>();
        private byte[] counts = new byte[1024];
        private byte[] lights = new byte[1024 * BytesPerBlock];
        private int pass;
        private int centreX;
        private int centreY;
        private int centreZ;
        private int centreRange;

        /// <summary>Takes the lights that reach a block, <see cref="BytesPerSource"/> bytes each.</summary>
        public delegate void Mixed(int x, int y, int z, ReadOnlySpan<byte> lights);

        /// <summary>Starts on the light around a block that glows as far as <paramref name="range"/>.</summary>
        public void Start(int x, int y, int z, int range)
        {
            entries.Clear();
            positions.Clear();
            (centreX, centreY, centreZ, centreRange) = (x, y, z, range);
        }

        /// <summary>Spreads the light of a source, as far as it can matter to the block started on.</summary>
        /// <param name="x">Block x of the source.</param>
        /// <param name="y">Block y of the source.</param>
        /// <param name="z">Block z of the source.</param>
        /// <param name="hsv">Hue, saturation and level, at most <see cref="LightFlood.MaxLevel"/>.</param>
        /// <param name="inWorld">Whether a position lies in the world.</param>
        /// <param name="absorption">What the block at a position absorbs, or <see cref="LightFlood.Nothing"/> where there is none.</param>
        public void Add(int x, int y, int z, ReadOnlySpan<byte> hsv, Func<int, int, int, bool> inWorld, LightFlood.Absorption absorption)
        {
            pass++;
            Keep(x, y, z, hsv[0], hsv[1], hsv[2]);
            passed[Around(0, 0, 0)] = pass;
            spreading.Enqueue((x, y, z, hsv[2]));
            while (spreading.TryDequeue(out (int X, int Y, int Z, int Level) from))
            {
                int absorbed = absorption(from.X, from.Y, from.Z);
                int level = from.Level - absorbed - 1;
                if (absorbed == LightFlood.Nothing || level <= 0)
                {
                    continue;
                }

                foreach ((int sideX, int sideY, int sideZ) in Sides)
                {
                    (int toX, int toY, int toZ) = (from.X + sideX, from.Y + sideY, from.Z + sideZ);
                    ref int seen = ref passed[Around(toX - x, toY - y, toZ - z)];
                    if (seen == pass)
                    {
                        continue;
                    }

                    seen = pass;
                    int away = Math.Abs(toX - centreX) + Math.Abs(toY - centreY) + Math.Abs(toZ - centreZ);
                    if (away < centreRange + level && inWorld(toX, toY, toZ))
                    {
                        spreading.Enqueue((toX, toY, toZ, level));
                        Keep(toX, toY, toZ, hsv[0], hsv[1], (byte)level);
                    }
                }
            }
        }

        /// <summary>Gives every block lit since <see cref="Start"/> with the lights that reach it, in the order they were added.</summary>
        public void Finish(Mixed mixed)
        {
            for (int entry = 0; entry < positions.Count; entry++)
            {
                (int x, int y, int z) = positions[entry];
                mixed(x, y, z, lights.AsSpan(entry * BytesPerBlock, counts[entry] * BytesPerSource));
            }
        }

        private static int Around(int x, int y, int z)
        {
            return ((y + Reach) * Width + z + Reach) * Width + x + Reach;
        }

        private void Keep(int x, int y, int z, byte hue, byte saturation, byte level)
        {
            // Two reaches at most from the block started on, so 7 bits hold each offset.
            int place = ((y - centreY + 64) << 14) | ((z - centreZ + 64) << 7) | (x - centreX + 64);
            if (!entries.TryGetValue(place, out int entry))
            {
                entry = positions.Count;
                entries.Add(place, entry);
                positions.Add((x, y, z));
                if (entry == counts.Length)
                {
                    Array.Resize(ref counts, 2 * entry);
                    Array.Resize(ref lights, 2 * entry * BytesPerBlock);
                }

                counts[entry] = 0;
            }

            if (counts[entry] < MostSources)
            {
                int at = entry * BytesPerBlock + counts[entry]++ * BytesPerSource;
                lights[at] = hue;
                lights[at + 1] = saturation;
                lights[at + 2] = level;
            }
        }
    }
}
