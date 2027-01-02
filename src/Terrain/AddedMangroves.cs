using RealisticRivers.Landscape;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// Mangroves brought by another mod, such as Realistic Tree Heights. On the mod's own land this mod picks where
    /// mangroves stand and grows the other mod's trees there; the other mod plants its own everywhere else.
    /// </summary>
    public static class AddedMangroves
    {
        /// <summary>
        /// Mod data on a map chunk, one byte of 1, set in the terrain pass where this mod picks the places of all
        /// mangroves, also where it picks none. Other mods read it by this text, so it never changes.
        /// </summary>
        public const string ClaimKey = "realisticrivers:mangroves";

        /// <summary>Whether another mod brings both kinds. Asked anew each time: the game can rebuild its list of trees.</summary>
        public static bool Available(ICoreServerAPI api)
        {
            return Generator(api, WetlandPlants.RedMangroveCode) != null && Generator(api, WetlandPlants.BlackMangroveCode) != null;
        }

        /// <summary>Marks a chunk column as one where this mod picks the places of all mangroves.</summary>
        public static void Claim(IMapChunk mapChunk)
        {
            mapChunk.SetModdata(ClaimKey, new byte[] { 1 });
        }

        /// <summary>Grows one over a ground block, in or out of the water; false where no mod brings them.</summary>
        public static bool Grow(ICoreServerAPI api, IBlockAccessor accessor, BlockPos groundPos, Wetlands.Column column, IRandom random)
        {
            if (!Available(api))
            {
                return false;
            }

            // No forest floor: the tides wash the mud under mangroves clean.
            (string code, float size) = WetlandPlants.MangroveAt(api.WorldManager.Seed, groundPos.X, groundPos.Z, column);
            Generator(api, code).GrowTree(accessor, groundPos.Copy(), new TreeGenParams { size = size, skipForestFloor = true }, random);
            return true;
        }

        private static ITreeGenerator Generator(ICoreServerAPI api, string code)
        {
            return api.World.TreeGenerators.TryGetValue(new AssetLocation("game", code), out ITreeGenerator generator) ? generator : null;
        }
    }
}
