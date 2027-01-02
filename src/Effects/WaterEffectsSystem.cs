using System;
using RealisticRivers.Blocks;
using RealisticRivers.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RealisticRivers.Effects
{
    /// <summary>
    /// How much mist, spray and foam this player's game shows, from the <see cref="RiversConfig.WaterEffects"/> setting
    /// and the game's own particle setting, and how full the game's particle pool is. The particles themselves come from
    /// the blocks: <see cref="BlockRiverFall"/>, <see cref="BlockRiverWater"/>, <see cref="BlockBehaviorSurf"/> and <see cref="BlockBehaviorOpenWater"/>.
    /// The weather is looked at once a second.
    /// </summary>
    public sealed class WaterEffectsSystem : ModSystem
    {
        /// <summary>Share of the particle pool the specks on rivers may fill, so that falls, surf and rain keep room.</summary>
        private const double RiverShare = 0.4;

        /// <summary>Share of the particle pool falls and surf may fill.</summary>
        private const double SprayShare = 0.7;

        /// <summary>Side of the square of water one block makes mist for.</summary>
        public const int MistSquare = 3;

        /// <summary>Chance of a wisp for each such square in the thickest mist, each of the game's 30 particle ticks a second.</summary>
        private const double WispChance = 0.035;

        /// <summary>Least wind, in the game's measure, for whitecaps (see <see cref="WaterWeather.Whitecap"/>).</summary>
        private const double WhitecapWind = 0.45;

        private ICoreClientAPI capi;
        private double amount = 1;
        private volatile float mist;
        private volatile bool whitecaps;

        /// <summary>
        /// Chance multiplier for the mod's own mist, spray and foam: 0 for none, 1 by default.
        /// </summary>
        public double Strength => capi == null ? 0 : amount * ParticleLevel;

        /// <summary>How much mist rises from fresh water now, 0 to 1.</summary>
        public double Mist => mist;

        /// <summary>Whether the wind is strong enough for whitecaps now.</summary>
        public bool Whitecaps => whitecaps;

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
            api.Event.RegisterGameTickListener(OnSecond, 1000);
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

        /// <summary>Lets mist rise from a block of fresh water, if it is its turn and the morning is right.</summary>
        public void RaiseMist(IAsyncParticleManager manager, SprayParticles spray, BlockPos pos)
        {
            if (mist > 0 && Random.Shared.NextDouble() < mist * Strength * WispChance
                && WaterWeather.StandsForSquare(pos.X, pos.Z, MistSquare) && RoomForSpray(manager))
            {
                spray.Wisp(manager, pos, MistSquare);
            }
        }

        private void OnSecond(float seconds)
        {
            ClimateCondition climate = capi.World.Player?.Entity?.selfClimateCond;
            if (climate == null || amount <= 0)
            {
                mist = 0;
                whitecaps = false;
                return;
            }

            double wind = SprayParticles.WindSpeed();
            double days = capi.World.Calendar.TotalDays;
            double day = Math.Floor(days);
            mist = (float)WaterWeather.MorningMist((int)day, days - day, climate.Temperature, wind, climate.Rainfall, capi.Ambient.BlendedFogDensity);
            whitecaps = wind > WhitecapWind;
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
