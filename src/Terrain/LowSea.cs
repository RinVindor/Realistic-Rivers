using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// A lower sea than the game's in worlds on the mod's own land (see <see cref="WorldRiverSettings.LowSea"/>). The game
    /// puts the sea at 43% of the world's height each time a world starts, and keeps it nowhere, so this sets it each time
    /// too. Clients are told it as they join. The game's rules for ground cover and trees move with it
    /// (<see cref="HeightShares"/>); its plants, animals and ores already count their heights from the sea.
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

            double top = api.WorldManager.MapSizeY;
            MoveHeights(api, "worldgen/blocklayers.json", TerraGenConfig.seaLevel / top, level / top, "minY", "maxY");
            MoveHeights(api, "worldgen/treengenproperties.json", TerraGenConfig.seaLevel / top, level / top, "minHeight", "maxHeight");

            // The same three places the game's terrain step (GenTerra.AssetsFinalize) sets.
            TerraGenConfig.seaLevel = level;
            api.WorldManager.SetSeaLevel(level);
            Climate.Sealevel = level;
        }

        /// <summary>
        /// Moves the heights in one of the game's files, with other mods' changes in it, before the generators read it. Each
        /// start of a world loads the files anew.
        /// </summary>
        private static void MoveHeights(ICoreServerAPI api, string path, double gameSea, double sea, params string[] names)
        {
            try
            {
                IAsset asset = api.Assets.Get(path);
                JToken file = JToken.Parse(asset.ToText());
                if (HeightShares.Move(file, gameSea, sea, names) == 0)
                {
                    api.Logger.Warning("[realisticrivers] No heights were found in {0}, so they do not follow the lower sea.", path);
                    return;
                }

                asset.Data = Encoding.UTF8.GetBytes(file.ToString(Formatting.None));

                // Kept as it is now: the game drops and rereads files that no mod changed.
                asset.IsPatched = true;
            }
            catch (JsonException e)
            {
                api.Logger.Warning("[realisticrivers] {0} could not be read, so its heights do not follow the lower sea. {1}", path, e.Message);
            }
        }
    }
}
