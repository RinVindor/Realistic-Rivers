using System;
using System.Buffers;

namespace RealisticRivers.Core
{
    /// <summary>
    /// The map picture of a square of 32 by 32 chunks, one pixel a block, with a copy at a quarter of the size for the
    /// zoomed-out map. Pixels of chunks nobody has seen are 0, which is transparent.
    /// </summary>
    public sealed class MapPage
    {
        /// <summary>Blocks along a chunk.</summary>
        public const int ChunkSize = 32;

        /// <summary>Chunks along a page.</summary>
        public const int Chunks = 32;

        /// <summary>Pixels along the full picture.</summary>
        public const int Size = Chunks * ChunkSize;

        /// <summary>Blocks along one pixel of the small picture.</summary>
        public const int SmallStep = 4;

        /// <summary>Pixels along the small picture.</summary>
        public const int SmallSize = Size / SmallStep;

        /// <summary>The chunks drawn so far: one number for each row of chunks, one bit for each chunk in it.</summary>
        public readonly uint[] Drawn = new uint[Chunks];

        /// <summary>The full picture, or null while it is not kept in memory.</summary>
        public int[] Full { get; private set; }

        /// <summary>The small picture, or null while it is not kept in memory.</summary>
        public int[] Small { get; private set; }

        /// <summary>A page nobody has seen any of.</summary>
        public MapPage()
        {
        }

        /// <summary>A page read from disk; <paramref name="full"/> is null when only the small picture was read.</summary>
        public MapPage(uint[] drawn, int[] small, int[] full)
        {
            Array.Copy(drawn, Drawn, Chunks);
            Small = small;
            Full = full;
        }

        /// <summary>Whether no chunk of the page is drawn.</summary>
        public bool Empty => Array.TrueForAll(Drawn, row => row == 0);

        /// <summary>Whether a chunk can be drawn: its page is in memory, or there is nothing on it yet.</summary>
        public bool Writable => (Full != null && Small != null) || Empty;

        /// <summary>Whether the chunk at this place in the page is drawn.</summary>
        public bool IsDrawn(int chunkX, int chunkZ)
        {
            return (Drawn[chunkZ] & (1u << chunkX)) != 0;
        }

        /// <summary>Draws one chunk; returns false when the page already showed the same.</summary>
        public bool SetTile(int chunkX, int chunkZ, int[] tile)
        {
            if (!Writable)
            {
                throw new InvalidOperationException("The page's pictures are not in memory.");
            }

            if (Full == null)
            {
                Release();
                Full = NewPicture(Size);
                Small = NewPicture(SmallSize);
            }

            bool changed = !IsDrawn(chunkX, chunkZ);
            for (int z = 0; z < ChunkSize; z++)
            {
                Span<int> row = Full.AsSpan((((chunkZ * ChunkSize) + z) * Size) + (chunkX * ChunkSize), ChunkSize);
                ReadOnlySpan<int> drawn = tile.AsSpan(z * ChunkSize, ChunkSize);
                if (changed || !row.SequenceEqual(drawn))
                {
                    drawn.CopyTo(row);
                    changed = true;
                }
            }

            if (changed)
            {
                Drawn[chunkZ] |= 1u << chunkX;
                Shrink(chunkX, chunkZ, tile);
            }

            return changed;
        }

        /// <summary>Frees the full picture.</summary>
        public void ReleaseFull()
        {
            if (Full != null)
            {
                ArrayPool<int>.Shared.Return(Full);
                Full = null;
            }
        }

        /// <summary>Frees both pictures.</summary>
        public void Release()
        {
            ReleaseFull();
            if (Small != null)
            {
                ArrayPool<int>.Shared.Return(Small);
                Small = null;
            }
        }

        /// <summary>
        /// An empty picture. They are megabytes large and come and go as the map moves, so they are used again rather than
        /// left to the memory clean-up, which stops the game. The pool hands out exactly this length, a power of two.
        /// </summary>
        internal static int[] NewPicture(int size)
        {
            int[] pixels = ArrayPool<int>.Shared.Rent(size * size);
            Array.Clear(pixels);
            return pixels;
        }

        private void Shrink(int chunkX, int chunkZ, int[] tile)
        {
            const int perChunk = ChunkSize / SmallStep;
            const int blocks = SmallStep * SmallStep;
            for (int z = 0; z < perChunk; z++)
            {
                for (int x = 0; x < perChunk; x++)
                {
                    int first = 0, second = 0, third = 0;
                    for (int i = 0; i < blocks; i++)
                    {
                        int pixel = tile[(((z * SmallStep) + (i / SmallStep)) * ChunkSize) + (x * SmallStep) + (i % SmallStep)];
                        first += pixel & 255;
                        second += (pixel >> 8) & 255;
                        third += (pixel >> 16) & 255;
                    }

                    int at = (((chunkZ * perChunk) + z) * SmallSize) + (chunkX * perChunk) + x;
                    Small[at] = (255 << 24) | ((third / blocks) << 16) | ((second / blocks) << 8) | (first / blocks);
                }
            }
        }
    }
}
