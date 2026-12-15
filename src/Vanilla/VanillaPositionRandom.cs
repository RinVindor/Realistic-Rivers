namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// Position-seeded random numbers with the same sequence as vanilla's <c>Vintagestory.ServerMods.NoiseBase</c>
    /// (InitPositionSeed and NextInt, 1.22.7 and 1.23.0-pre4). Vanilla's instances keep this state in shared objects,
    /// so the planner keeps its own copy to stay thread-safe and leave vanilla's state untouched.
    /// </summary>
    public sealed class VanillaPositionRandom
    {
        private const long Multiplier = 6364136223846793005L;
        private const long Increment = 1442695040888963407L;

        private readonly long mapGenSeed;
        private long currentSeed;

        public VanillaPositionRandom(long worldSeed)
        {
            unchecked
            {
                long seed = worldSeed;
                seed *= worldSeed * Multiplier + Increment;
                seed++;
                seed *= worldSeed * Multiplier + Increment;
                seed += 2L;
                seed *= worldSeed * Multiplier + Increment;
                seed += 3L;
                mapGenSeed = seed;
            }
        }

        public void InitPositionSeed(int xPos, int zPos)
        {
            unchecked
            {
                currentSeed = mapGenSeed;
                currentSeed *= currentSeed * Multiplier + Increment;
                currentSeed += xPos;
                currentSeed *= currentSeed * Multiplier + Increment;
                currentSeed += zPos;
                currentSeed *= currentSeed * Multiplier + Increment;
                currentSeed += xPos;
                currentSeed *= currentSeed * Multiplier + Increment;
                currentSeed += zPos;
            }
        }

        public int NextInt(int max)
        {
            unchecked
            {
                int next = (int)((currentSeed >> 24) % max);
                if (next < 0)
                {
                    next += max;
                }

                currentSeed *= currentSeed * Multiplier + Increment;
                currentSeed += mapGenSeed;
                return next;
            }
        }
    }
}
