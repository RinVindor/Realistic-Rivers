using System;
using System.Numerics;
using System.Runtime.Intrinsics;

namespace RealisticRivers.Core
{
    /// <summary>
    /// Sunlight in one chunk column, worked out on plain arrays 32 blocks at a time. Light falls straight down, losing
    /// only what each block absorbs, and spreads from there losing 1 more each block. Every block ends up with the
    /// strongest light that reaches it. Spreading goes from the strongest light to the weakest, so each block is given
    /// its light once.
    /// <para>
    /// Blocks are counted in rows of 32 along x: row = y * 32 + z, block = row * 32 + x. Only rows that light touches
    /// are read (see <see cref="IRows"/>). One instance serves one thread and is used again for column after column.
    /// </para>
    /// </summary>
    public sealed class SunlightColumn
    {
        /// <summary>Blocks in a row, and rows in a layer.</summary>
        public const int Size = 32;

        /// <summary>Rows in one chunk of the column.</summary>
        public const int ChunkRows = Size * Size;

        /// <summary>Brightest light there is.</summary>
        public const int MaxLevel = 31;

        /// <summary>The most a block is said to absorb; no light gets through that.</summary>
        public const int Opaque = MaxLevel + 1;

        private const int ChunkBlocks = ChunkRows * Size;

        /// <summary>Spare blocks on both ends of the light, so that a row's neighbours at x - 1 and x + 1 can be read as rows too.</summary>
        private const int Pad = Size;

        /// <summary>More than any light: stands for a neighbour outside the column, which nothing spreads to.</summary>
        private const byte Outside = 127;

        private static readonly Vector256<byte> OutsideLeft = Vector256<byte>.Zero.WithElement(0, Outside);
        private static readonly Vector256<byte> OutsideRight = Vector256<byte>.Zero.WithElement(Size - 1, Outside);

        private readonly int[][] waiting = new int[MaxLevel + 1][];
        private readonly int[] waitingCount = new int[MaxLevel + 1];
        private readonly byte[] falling = new byte[ChunkBlocks / Size];
        private byte[] light = Array.Empty<byte>();
        private byte[] absorption = Array.Empty<byte>();
        private bool[] known = Array.Empty<bool>();
        private int[] raised = new int[1024];
        private int raisedCount;
        private int blocks;
        private IRows rows;

        /// <summary>Where the column's blocks are read from.</summary>
        public interface IRows
        {
            /// <summary>Reads the sunlight of whole rows, as many as fit in <paramref name="into"/>.</summary>
            void ReadLight(int firstRow, Span<byte> into);

            /// <summary>Reads what the blocks of whole rows absorb, 0 to <see cref="Opaque"/>.</summary>
            void ReadAbsorption(int firstRow, Span<byte> into);
        }

        public SunlightColumn()
        {
            for (int level = 0; level <= MaxLevel; level++)
            {
                waiting[level] = new int[256];
            }
        }

        /// <summary>The blocks that got more light in the last <see cref="Spread"/> and in calls of <see cref="Receive"/> since <see cref="ClearRaised"/>; a block may come twice.</summary>
        public ReadOnlySpan<int> Raised => raised.AsSpan(0, raisedCount);

        /// <summary>Starts on a column of a number of chunks; nothing of it is read yet.</summary>
        public void Start(IRows column, int chunks)
        {
            rows = column;
            blocks = chunks * ChunkBlocks;
            if (light.Length < blocks + (2 * Pad))
            {
                light = new byte[blocks + (2 * Pad)];
                absorption = new byte[blocks];
                known = new bool[blocks / Size];
            }

            Array.Clear(known, 0, blocks / Size);
            Array.Clear(waitingCount);
            raisedCount = 0;
        }

        /// <summary>
        /// Lets sunlight fall into the column from above and spread, where there was none before. Returns for each
        /// chunk, in <paramref name="lit"/>, whether any light got there.
        /// </summary>
        public void Fill(int sunlight, bool[] lit)
        {
            int chunks = blocks / ChunkBlocks;
            Array.Fill(falling, (byte)sunlight);
            for (int chunk = chunks - 1; chunk >= 0; chunk--)
            {
                lit[chunk] = falling.AsSpan().ContainsAnyExcept((byte)0);
                if (lit[chunk])
                {
                    FallThrough(chunk);
                    FindSpreading(chunk);
                }
            }

            raisedCount = 0;
            Spread();
            foreach (int block in Raised)
            {
                lit[block / ChunkBlocks] = true;
            }
        }

        /// <summary>
        /// Gives a block the light that reaches it from outside the column. The next <see cref="Spread"/> passes it on, also
        /// where the block had just as much already: what is around it may have changed since it was lit.
        /// </summary>
        public void Receive(int block, int level)
        {
            Know(block / Size);
            int had = light[block + Pad];
            if (had < level)
            {
                Give(block, level);
            }
            else if (had == level && level - 1 - absorption[block] > 0)
            {
                Wait(block, level - 1 - absorption[block]);
            }
        }

        /// <summary>Forgets which blocks were raised so far.</summary>
        public void ClearRaised()
        {
            raisedCount = 0;
        }

        /// <summary>The light of a block that was read or raised.</summary>
        public int LightAt(int block)
        {
            return light[block + Pad];
        }

        /// <summary>The light of a chunk after <see cref="Fill"/>, if any got there.</summary>
        public ReadOnlySpan<byte> LightOf(int chunk)
        {
            // Rows that no light came near were not read, and are still dark.
            for (int row = chunk * ChunkRows; row < (chunk + 1) * ChunkRows; row++)
            {
                if (!known[row])
                {
                    light.AsSpan((row * Size) + Pad, Size).Clear();
                }
            }

            return light.AsSpan((chunk * ChunkBlocks) + Pad, ChunkBlocks);
        }

        /// <summary>Spreads the light that is waiting to, strongest first.</summary>
        public void Spread()
        {
            for (int level = MaxLevel; level > 0; level--)
            {
                // Blocks given this level pass on less, so this list does not grow while it is worked through.
                int[] list = waiting[level];
                int count = waitingCount[level];
                waitingCount[level] = 0;
                for (int k = 0; k < count; k++)
                {
                    int block = list[k];
                    int x = block % Size;
                    int z = block / Size % Size;
                    if (x > 0)
                    {
                        Reach(block - 1, level);
                    }

                    if (x < Size - 1)
                    {
                        Reach(block + 1, level);
                    }

                    if (z > 0)
                    {
                        Reach(block - Size, level);
                    }

                    if (z < Size - 1)
                    {
                        Reach(block + Size, level);
                    }

                    if (block >= ChunkRows)
                    {
                        Reach(block - ChunkRows, level);
                    }

                    if (block < blocks - ChunkRows)
                    {
                        Reach(block + ChunkRows, level);
                    }
                }
            }
        }

        private void Reach(int block, int level)
        {
            if (!known[block / Size])
            {
                Know(block / Size);
            }

            if (light[block + Pad] < level)
            {
                Give(block, level);
            }
        }

        private void Give(int block, int level)
        {
            light[block + Pad] = (byte)level;
            if (raisedCount == raised.Length)
            {
                Array.Resize(ref raised, raised.Length * 2);
            }

            raised[raisedCount++] = block;
            int passedOn = level - 1 - absorption[block];
            if (passedOn > 0)
            {
                Wait(block, passedOn);
            }
        }

        private void Wait(int block, int passedOn)
        {
            int count = waitingCount[passedOn];
            if (count == waiting[passedOn].Length)
            {
                Array.Resize(ref waiting[passedOn], count * 2);
            }

            waiting[passedOn][count] = block;
            waitingCount[passedOn] = count + 1;
        }

        private void Know(int row)
        {
            if (!known[row])
            {
                known[row] = true;
                rows.ReadLight(row, light.AsSpan((row * Size) + Pad, Size));
                rows.ReadAbsorption(row, absorption.AsSpan(row * Size, Size));
            }
        }

        /// <summary>Lets the light that reached the top of a chunk fall through it.</summary>
        private void FallThrough(int chunk)
        {
            int firstRow = chunk * ChunkRows;
            Array.Fill(known, true, firstRow, ChunkRows);
            rows.ReadAbsorption(firstRow, absorption.AsSpan(firstRow * Size, ChunkBlocks));
            for (int z = 0; z < Size; z++)
            {
                Vector256<byte> level = Vector256.Create<byte>(falling.AsSpan(z * Size, Size));
                for (int y = Size - 1; y >= 0; y--)
                {
                    int block = (firstRow + (y * Size) + z) * Size;
                    level.CopyTo(light.AsSpan(block + Pad, Size));
                    level = Vector256.SubtractSaturate(level, Vector256.Create<byte>(absorption.AsSpan(block, Size)));
                }

                level.CopyTo(falling.AsSpan(z * Size, Size));
            }
        }

        /// <summary>
        /// Finds the blocks of a chunk whose light is stronger than what a neighbour beside them has. The block below
        /// never has less than they pass on, and the one above never less than they have.
        /// </summary>
        private void FindSpreading(int chunk)
        {
            int firstRow = chunk * ChunkRows;
            for (int row = firstRow; row < firstRow + ChunkRows; row++)
            {
                int block = row * Size;
                Vector256<byte> own = Light(block);
                Vector256<byte> passedOn = Vector256.SubtractSaturate(own, Vector256.Create<byte>(absorption.AsSpan(block, Size)) + Vector256<byte>.One);
                if (passedOn == Vector256<byte>.Zero)
                {
                    continue;
                }

                Vector256<byte> least = Vector256.Min(Light(block - 1) | OutsideLeft, Light(block + 1) | OutsideRight);
                int z = row % Size;
                if (z > 0)
                {
                    least = Vector256.Min(least, Light(block - Size));
                }

                if (z < Size - 1)
                {
                    least = Vector256.Min(least, Light(block + Size));
                }

                uint spreading = Vector256.GreaterThan(passedOn.AsSByte(), least.AsSByte()).ExtractMostSignificantBits();
                while (spreading != 0)
                {
                    int x = BitOperations.TrailingZeroCount(spreading);
                    spreading &= spreading - 1;
                    Wait(block + x, passedOn[x]);
                }
            }
        }

        private Vector256<byte> Light(int block)
        {
            return Vector256.Create<byte>(light.AsSpan(block + Pad, Size));
        }
    }
}
