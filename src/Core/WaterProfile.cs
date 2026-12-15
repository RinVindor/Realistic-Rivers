using System;

namespace RealisticRivers.Core
{
    /// <summary>Water surface and bed heights along a river, from upstream to downstream.</summary>
    public static class WaterProfile
    {
        /// <summary>
        /// Works out whole-block water levels that never rise downstream and never sit above the ground on the centre
        /// line: the bed follows the lowest ground met so far (so a river cuts through a ridge instead of pooling
        /// behind it), and the water sits one channel depth above the bed. The result is still reaches separated by
        /// one-block steps.
        /// </summary>
        /// <param name="groundY">Predicted ground height at each point.</param>
        /// <param name="depths">Channel depth at each point, in whole blocks (at least 1).</param>
        /// <param name="minWaterY">Lowest allowed water level: the level of the water body the river flows into.</param>
        /// <param name="waterY">Water surface y at each point (the top water block).</param>
        /// <param name="bedY">Top solid block of the bed at each point (centre of the channel).</param>
        public static void Compute(int[] groundY, int[] depths, int minWaterY, out int[] waterY, out int[] bedY)
        {
            int count = groundY.Length;
            waterY = new int[count];
            bedY = new int[count];
            int lowestBed = int.MaxValue;
            for (int i = 0; i < count; i++)
            {
                // The water surface is one block below the ground so the river sits inside its banks.
                int bedHere = groundY[i] - 1 - depths[i];
                lowestBed = Math.Min(lowestBed, bedHere);
                int water = Math.Max(lowestBed + depths[i], minWaterY);
                if (i > 0)
                {
                    water = Math.Min(water, waterY[i - 1]);
                }

                waterY[i] = water;
                bedY[i] = water - depths[i];
            }
        }
    }
}
