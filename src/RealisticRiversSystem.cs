using HarmonyLib;
using RealisticRivers.Blocks;
using RealisticRivers.Effects;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers
{
    /// <summary>Entry point of Realistic World: sets up Harmony and the per-side systems.</summary>
    public class RealisticRiversSystem : ModSystem
    {
        public const string ModId = "realisticrivers";
        public const string HarmonyId = "realisticrivers.core";

        private Harmony harmony;

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass(RiverWaterCodes.BlockClass, typeof(BlockRiverWater));
            api.RegisterBlockClass(RiverWaterCodes.FallClass, typeof(BlockRiverFall));
            api.RegisterBlockBehaviorClass(BlockBehaviorSurf.Code, typeof(BlockBehaviorSurf));
            api.RegisterBlockBehaviorClass(BlockBehaviorOpenWater.Code, typeof(BlockBehaviorOpenWater));
            harmony = new Harmony(HarmonyId);
            harmony.PatchAll(typeof(RealisticRiversSystem).Assembly);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            api.Logger.Notification("[realisticrivers] Server side started.");
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            api.Logger.Notification("[realisticrivers] Client side started.");
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
        }
    }
}
