using RealisticRivers.Core;
using RealisticRivers.Planner;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Where small ponds beside a river are filled in. With feathering, the edge of the filled band wanders with slow
    /// noise, and so does the line between small ponds and the lakes that are kept, so neither leaves a straight cut or
    /// a 64-block grid pattern in a field of ponds. Not in a source; chosen to look like a natural shore. Without it
    /// (worlds locked before feathering existed) the band is a fixed width and the lake line follows the planning grid.
    /// </summary>
    public static class PondFill
    {
        /// <summary>Wavelength of the noise that bends the band edge and the lake line, in blocks.</summary>
        private const double Wavelength = 48;

        /// <summary>How far the lake test position wanders, in blocks either way (one planning cell).</summary>
        private const double LakeWander = 64;

        /// <summary>Reach of the filled band beyond the channel edge at a block column, in blocks.</summary>
        public static double ReachAt(int seed, int x, int z, bool feathered)
        {
            if (!feathered)
            {
                return ChannelShape.PondFillReach;
            }

            double noise = ValueNoise.Sample(seed + 7717, x, z, Wavelength);
            return ChannelShape.PondFillReach * (1 - ChannelShape.PondFillWander + 2 * ChannelShape.PondFillWander * noise);
        }

        /// <summary>True when a block column belongs to a lake that is kept (1 km² or more) or the sea.</summary>
        public static bool InKeptLake(RiverTile tile, int seed, int x, int z, bool feathered)
        {
            if (!feathered)
            {
                return tile.InLargeWater(x, z);
            }

            double dx = (ValueNoise.Sample(seed + 7919, x, z, Wavelength) - 0.5) * 2 * LakeWander;
            double dz = (ValueNoise.Sample(seed + 8111, x, z, Wavelength) - 0.5) * 2 * LakeWander;
            return tile.InLargeWater((int)(x + dx), (int)(z + dz));
        }
    }
}
