using System;
using System.Runtime.Intrinsics;
using HarmonyLib;
using RealisticRivers.Core;
using Vintagestory.Common;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Reads one layer of a chunk (its solid blocks, its fluids or its light) 32 blocks at a time, as bytes looked up from
    /// the layer's values. The game keeps a layer as a palette of values and, for each block, the number of its value in
    /// the palette; bit k of the numbers of 32 blocks in a row is one integer of bit plane k. Reading block by block
    /// through the game takes a lock and a call for each.
    /// </summary>
    internal sealed class ChunkLayerRows
    {
        /// <summary>Most bit planes read here; a palette of more than 256 values is read through the game.</summary>
        private const int MostPlanes = 8;

        /// <summary>With more bit planes than this, the game may move values to another place in the palette.</summary>
        private const int SteadyPlanes = 6;

        // Q4: ChunkDataLayer.dataBits and bitsize (protected) have no public counterpart that reads more than one block at
        // a time; checked on 1.22.7 and 1.23.0-rc.1. FastSunlightSystem leaves the light to the game where they are missing.
        private static readonly AccessTools.FieldRef<ChunkDataLayer, int[][]> PlanesOf = AccessTools.FieldRefAccess<ChunkDataLayer, int[][]>("dataBits");
        private static readonly AccessTools.FieldRef<ChunkDataLayer, int> PlaneCountOf = AccessTools.FieldRefAccess<ChunkDataLayer, int>("bitsize");

        /// <summary>For each of 32 bytes, the bit of a bit plane that belongs to it.</summary>
        private static readonly Vector256<byte> OwnBit = Vector256.Create(0x8040201008040201UL).AsByte();

        private static readonly Vector256<byte> OwnByte = Vector256.Create(
            (byte)0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1,
            18, 18, 18, 18, 18, 18, 18, 18, 19, 19, 19, 19, 19, 19, 19, 19);

        private readonly byte[] results = new byte[1 << MostPlanes];
        private readonly uint[] bits = new uint[MostPlanes];
        private Func<int, byte> lookUp;
        private int[] palette;
        private int looked;

        /// <summary>Starts on a layer, which may be null (empty).</summary>
        /// <param name="lookUp">The byte to read for a value of the layer.</param>
        public void Start(ChunkDataLayer layer, Func<int, byte> lookUp)
        {
            Layer = layer;
            this.lookUp = lookUp;
            palette = null;
            looked = 0;
        }

        /// <summary>The layer that is read, or null.</summary>
        public ChunkDataLayer Layer { get; private set; }

        /// <summary>Whether the layer holds nothing but zeros, for which 0 is read.</summary>
        public bool Empty => Layer == null || PlaneCountOf(Layer) == 0;

        /// <summary>Reads rows, the first at <paramref name="firstRow"/> and each next one <paramref name="step"/> further.</summary>
        public void Read(int firstRow, int step, Span<byte> into)
        {
            if (Empty)
            {
                into.Clear();
                return;
            }

            Layer.readWriteLock.AcquireReadLock();
            try
            {
                int planeCount = PlaneCountOf(Layer);
                int[][] planes = PlanesOf(Layer);
                if (planeCount <= MostPlanes)
                {
                    LookUpPalette(planeCount);
                    for (int at = 0, row = firstRow; at < into.Length; at += SunlightColumn.Size, row += step)
                    {
                        for (int plane = 0; plane < planeCount; plane++)
                        {
                            bits[plane] = (uint)planes[plane][row];
                        }

                        Combine(planeCount).CopyTo(into.Slice(at, SunlightColumn.Size));
                    }

                    return;
                }
            }
            finally
            {
                Layer.readWriteLock.ReleaseReadLock();
            }

            for (int at = 0; at < into.Length; at++)
            {
                int row = firstRow + (at / SunlightColumn.Size * step);
                into[at] = lookUp(Layer.Get((row * SunlightColumn.Size) + (at % SunlightColumn.Size)));
            }
        }

        /// <summary>Reads the blocks at one x of a whole chunk: 32 along z for each y.</summary>
        public void ReadAcross(int x, Span<byte> into)
        {
            if (Empty)
            {
                into.Clear();
                return;
            }

            Layer.readWriteLock.AcquireReadLock();
            try
            {
                int planeCount = PlaneCountOf(Layer);
                int[][] planes = PlanesOf(Layer);
                if (planeCount <= MostPlanes)
                {
                    LookUpPalette(planeCount);
                    for (int row = 0; row < SunlightColumn.ChunkRows; row += SunlightColumn.Size)
                    {
                        for (int plane = 0; plane < planeCount; plane++)
                        {
                            ReadOnlySpan<int> along = planes[plane].AsSpan(row, SunlightColumn.Size);
                            uint gathered = 0;
                            for (int z = 0; z < along.Length; z++)
                            {
                                gathered |= (((uint)along[z] >> x) & 1) << z;
                            }

                            bits[plane] = gathered;
                        }

                        Combine(planeCount).CopyTo(into.Slice(row, SunlightColumn.Size));
                    }

                    return;
                }
            }
            finally
            {
                Layer.readWriteLock.ReleaseReadLock();
            }

            for (int at = 0; at < into.Length; at++)
            {
                into[at] = lookUp(Layer.Get((at * SunlightColumn.Size) + x));
            }
        }

        /// <summary>Whether a value of the palette is looked up as <paramref name="result"/>, as far as the layer was read.</summary>
        public bool Holds(byte result)
        {
            return results.AsSpan(0, looked).Contains(result);
        }

        /// <summary>
        /// Puts the sunlight of a whole chunk into a light layer the game just filled with one level. Every level in
        /// <paramref name="light"/> must be in the layer's palette already.
        /// </summary>
        public static void WriteSunlight(ChunkDataLayer layer, ReadOnlySpan<byte> light)
        {
            Span<int> placeOf = stackalloc int[SunlightColumn.MaxLevel + 1];
            for (int place = layer.paletteCount - 1; place >= 0; place--)
            {
                placeOf[layer.palette[place]] = place;
            }

            layer.readWriteLock.AcquireWriteLock();
            try
            {
                int planeCount = PlaneCountOf(layer);
                int[][] planes = PlanesOf(layer);
                for (int row = 0; row < SunlightColumn.ChunkRows; row++)
                {
                    Vector256<byte> levels = Vector256.Create<byte>(light.Slice(row * SunlightColumn.Size, SunlightColumn.Size));
                    for (int plane = 0; plane < planeCount; plane++)
                    {
                        planes[plane][row] = 0;
                    }

                    uint left = uint.MaxValue;
                    while (left != 0)
                    {
                        byte level = levels[System.Numerics.BitOperations.TrailingZeroCount(left)];
                        uint same = Vector256.Equals(levels, Vector256.Create(level)).ExtractMostSignificantBits();
                        left &= ~same;
                        for (int plane = 0; plane < planeCount; plane++)
                        {
                            if (((placeOf[level] >> plane) & 1) != 0)
                            {
                                planes[plane][row] |= (int)same;
                            }
                        }
                    }
                }
            }
            finally
            {
                layer.readWriteLock.ReleaseWriteLock();
            }
        }

        /// <summary>Looks up the values that came into the palette since the last read.</summary>
        private void LookUpPalette(int planeCount)
        {
            if (planeCount > SteadyPlanes)
            {
                looked = 0;
            }

            int count = Math.Min(Layer.paletteCount, results.Length);
            if (looked < count)
            {
                palette = Layer.palette;
                for (; looked < count; looked++)
                {
                    results[looked] = lookUp(palette[looked]);
                }
            }
        }

        /// <summary>The 32 bytes looked up for the palette places that <see cref="bits"/> holds.</summary>
        private Vector256<byte> Combine(int planeCount)
        {
            int place = 0;
            bool same = true;
            for (int plane = 0; plane < planeCount && same; plane++)
            {
                same = bits[plane] is 0 or uint.MaxValue;
                place |= (int)(bits[plane] & 1) << plane;
            }

            if (same)
            {
                return Vector256.Create(results[place]);
            }

            if (planeCount == 1)
            {
                return Vector256.ConditionalSelect(Spread(bits[0]), Vector256.Create(results[1]), Vector256.Create(results[0]));
            }

            Vector256<byte> places = Vector256<byte>.Zero;
            for (int plane = 0; plane < planeCount; plane++)
            {
                places |= Spread(bits[plane]) & Vector256.Create((byte)(1 << plane));
            }

            Span<byte> values = stackalloc byte[SunlightColumn.Size];
            places.CopyTo(values);
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = results[values[i]];
            }

            return Vector256.Create<byte>(values);
        }

        /// <summary>A byte of ones for each bit that is set.</summary>
        private static Vector256<byte> Spread(uint row)
        {
            return Vector256.Equals(Vector256.Shuffle(Vector256.Create(row).AsByte(), OwnByte) & OwnBit, OwnBit);
        }
    }
}
