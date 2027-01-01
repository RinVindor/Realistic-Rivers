using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// A lower sea than the game's in worlds on the mod's own land (see <see cref="WorldRiverSettings.LowSea"/>). The game
    /// puts the sea at 43% of the world's height each time a world starts, and keeps it nowhere, so this sets it each time
    /// too. Clients are told it as they join.
    /// </summary>
    public static class LowSea
    {
        /// <summary>Sets the running world's sea level, before its generators start: they read it as they do.</summary>
        public static void Apply(ICoreServerAPI api, WorldRiverSettings world)
        {
            int level = world.SeaLevelFrom(TerraGenConfig.seaLevel);
            if (level == TerraGenConfig.seaLevel)
            {
                return;
            }

            // The same three places the game's terrain step (GenTerra.AssetsFinalize) sets.
            TerraGenConfig.seaLevel = level;
            api.WorldManager.SetSeaLevel(level);
            Climate.Sealevel = level;
        }
    }
}
