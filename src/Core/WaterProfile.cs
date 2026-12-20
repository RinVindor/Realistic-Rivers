using System;

namespace RealisticRivers.Core
{
    /// <summary>Water surface and bed heights along a river, from upstream to downstream.</summary>
    public static class WaterProfile
    {
        /// <summary>A point's lake surface where it is not in a lake.</summary>
        public const int NoLake = int.MinValue;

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
            Compute(groundY, depths, minWaterY, null, out waterY, out bedY);
        }

        /// <summary>
        /// As the other overload, on a course that may run through lakes above sea level: <paramref name="lakeY"/> holds
        /// the top water block of the lake at each point, or <see cref="NoLake"/> where the point is on land. Through a
        /// lake the water stays at the lake's surface and the bed is not followed down its floor, so the river leaves the
        /// lake over its outlet at the lake's level instead of cutting the outlet down and draining it; and upstream of a
        /// lake the water never falls below that lake's surface, so a river reaches the lake at its level.
        /// </summary>
        public static void Compute(int[] groundY, int[] depths, int minWaterY, int[] lakeY, out int[] waterY, out int[] bedY)
        {
            int count = groundY.Length;
            waterY = new int[count];
            bedY = new int[count];
            int[] floor = null;
            if (lakeY != null)
            {
                // The highest lake surface at or downstream of each point.
                floor = new int[count];
                int highest = int.MinValue;
                for (int i = count - 1; i >= 0; i--)
                {
                    highest = Math.Max(highest, lakeY[i]);
                    floor[i] = highest;
                }
            }

            int lowestBed = int.MaxValue;
            for (int i = 0; i < count; i++)
            {
                // The water surface is one block below the ground so the river sits inside its banks; in a lake the
                // lake's own surface stands in for the ground.
                int ground = lakeY != null && lakeY[i] != NoLake ? Math.Max(groundY[i], lakeY[i] + 1) : groundY[i];
                int bedHere = ground - 1 - depths[i];
                lowestBed = Math.Min(lowestBed, bedHere);
                int water = Math.Max(lowestBed + depths[i], minWaterY);
                if (floor != null)
                {
                    water = Math.Max(water, floor[i]);
                }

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
