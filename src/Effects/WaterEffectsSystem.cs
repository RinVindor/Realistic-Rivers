using System;
using RealisticRivers.Blocks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace RealisticRivers.Effects
{
    /// <summary>
    /// How much mist, spray and foam this player's game shows, from the <see cref="RiversConfig.WaterEffects"/> setting
    /// and the game's own particle setting, and how full the game's particle pool is. The particles themselves come from
    /// the blocks: <see cref="BlockRiverFall"/>, <see cref="BlockRiverWater"/> and <see cref="BlockBehaviorSurf"/>.
    /// </summary>
    public sealed class WaterEffectsSystem : ModSystem
    {
        /// <summary>Share of the particle pool the specks on rivers may fill, so that falls, surf and rain keep room.</summary>
        private const double RiverShare = 0.4;

        /// <summary>Share of the particle pool falls and surf may fill.</summary>
        private const double SprayShare = 0.7;

        private ICoreClientAPI capi;
        private double amount = 1;

        /// <summary>
        /// Chance multiplier for the mod's own mist, spray and foam: 0 for none, 1 by default.
        /// </summary>
        public double Strength => capi == null ? 0 : amount * ParticleLevel;

        /// <summary>Time for the waves, in seconds.</summary>
        public double Seconds => capi.ElapsedMilliseconds / 1000.0;

        /// <summary>The game's particle setting, 0 to 1.</summary>
        private double ParticleLevel => capi.Settings.Int.Get("particleLevel", 100) / 100.0;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Client;
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            try
            {
                amount = Math.Clamp(api.LoadModConfig<RiversConfig>(RiversConfig.FileName)?.WaterEffects ?? 1, 0, RiversConfig.MostWaterEffects);
            }
            catch (Exception e)
            {
                api.Logger.Warning("[realisticrivers] {0} could not be read for the water effects setting: {1}", RiversConfig.FileName, e.Message);
            }
        }

        /// <summary>Whether the particle pool has room for more specks on rivers.</summary>
        public bool RoomForSpecks(IAsyncParticleManager manager)
        {
            return HasRoom(manager, RiverShare);
        }

        /// <summary>Whether the particle pool has room for more spray, mist and foam.</summary>
        public bool RoomForSpray(IAsyncParticleManager manager)
        {
            return HasRoom(manager, SprayShare);
        }

        private bool HasRoom(IAsyncParticleManager manager, double share)
        {
            // The game halves its pools when it is set to save the most memory, and fills them up to the particle setting.
            int pool = capi.Settings.Int.Get("maxAsyncQuadParticles", 80000);
            if (capi.Settings.Int.Get("optimizeRamMode", 1) >= 2)
            {
                pool /= 2;
            }

            return manager.ParticlesAlive(EnumParticleModel.Quad) < pool * ParticleLevel * share;
        }
    }
}
