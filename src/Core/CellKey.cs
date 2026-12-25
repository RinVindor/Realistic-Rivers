namespace RealisticRivers.Core
{
    /// <summary>
    /// One number for a pair of cell coordinates, for dictionary keys. Different pairs always give different numbers.
    /// </summary>
    public static class CellKey
    {
        /// <summary>2^64 divided by the golden ratio, made odd: multiplying by it spreads neighbouring numbers far apart.</summary>
        private const ulong Spread = 0x9E3779B97F4A7C15;

        /// <summary>The key of a pair.</summary>
        /// <remarks>
        /// The two coordinates side by side in a long would be a key too, but .NET hashes a long as its upper half XOR its
        /// lower half: neighbouring cells then share a few hashes between them, and every look-up in a well-filled
        /// dictionary searches a long chain. Multiplying by an odd number keeps the numbers different and mixes both
        /// coordinates into the upper half.
        /// </remarks>
        public static long Of(int x, int z)
        {
            return unchecked((long)((((ulong)(uint)x << 32) | (uint)z) * Spread));
        }
    }
}
