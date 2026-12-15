using System;
using System.Reflection;
using Vintagestory.API.Server;

namespace RealisticRivers.Vanilla
{
    /// <summary>The seed vanilla world generation uses on the running game version.</summary>
    public static class VanillaSeed
    {
        private static PropertyInfo seedWorldgenProperty;
        private static bool looked;

        /// <summary>
        /// The worldgen seed as vanilla reads it: <c>IWorldManagerAPI.SeedWorldgen</c> where the game has it,
        /// otherwise <c>IWorldManagerAPI.Seed</c>.
        /// </summary>
        public static int WorldgenSeed(ICoreServerAPI api)
        {
            // Q14: 1.23 seeds worldgen from IWorldManagerAPI.SeedWorldgen, 1.22 from IWorldManagerAPI.Seed; drop the fallback with 1.22 support.
            if (!looked)
            {
                // IWorldManagerAPI.SeedWorldgen (public property), present in 1.23.0-pre4, absent in 1.22.7.
                seedWorldgenProperty = typeof(IWorldManagerAPI).GetProperty("SeedWorldgen");
                looked = true;
                if (seedWorldgenProperty == null)
                {
                    api.Logger.Notification("[realisticrivers] This game version has no separate worldgen seed; using the world seed.");
                }
            }

            if (seedWorldgenProperty != null)
            {
                return Convert.ToInt32(seedWorldgenProperty.GetValue(api.WorldManager));
            }

            return api.WorldManager.Seed;
        }
    }
}
