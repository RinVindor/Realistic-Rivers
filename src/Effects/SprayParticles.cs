using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace RealisticRivers.Effects
{
    /// <summary>
    /// The three particles water breaks up into: droplets thrown up, mist that drifts off with the wind, and foam that
    /// floats on the water. Each block that sprays has its own, used on the game's particle thread only.
    /// </summary>
    public sealed class SprayParticles
    {
        /// <summary>Height of a full block of water, as the game draws it, in blocks.</summary>
        private const double WaterTop = 0.9;

        private readonly SimpleParticleProperties droplet = new SimpleParticleProperties
        {
            MinPos = new Vec3d(),
            AddPos = new Vec3d(),
            MinQuantity = 1,
            LifeLength = 0.25f,
            addLifeLength = 0.1f,
            GravityEffect = 1,
            MinSize = 0.2f,
            MaxSize = 0.5f,
            Color = ColorUtil.ToRgba(170, 225, 238, 245),
            ParticleModel = EnumParticleModel.Quad,
            ShouldDieInLiquid = true,
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 0.3f),
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -120)
        };

        private readonly SimpleParticleProperties mist = new SimpleParticleProperties
        {
            MinPos = new Vec3d(),
            AddPos = new Vec3d(),
            MinQuantity = 1,
            LifeLength = 0.5f,
            addLifeLength = 0.4f,
            GravityEffect = 0,
            MinSize = 1.5f,
            MaxSize = 3.5f,
            Color = ColorUtil.ToRgba(44, 232, 240, 245),
            ParticleModel = EnumParticleModel.Quad,
            WithTerrainCollision = false,
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 4f),
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -44)
        };

        private readonly SimpleParticleProperties foam = new SimpleParticleProperties
        {
            MinPos = new Vec3d(),
            AddPos = new Vec3d(),
            MinQuantity = 1,
            LifeLength = 0.2f,
            addLifeLength = 0.15f,
            GravityEffect = 0,
            MinSize = 0.3f,
            MaxSize = 0.9f,
            Color = ColorUtil.ToRgba(150, 240, 246, 248),
            ParticleModel = EnumParticleModel.Quad,
            WithTerrainCollision = false,
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 0.5f),
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -150)
        };

        /// <summary>Throws a droplet up from the water, leaning in a direction by its length in blocks a second.</summary>
        public void Droplet(IAsyncParticleManager manager, BlockPos pos, double speed, double leanX, double leanZ)
        {
            Place(droplet, pos, WaterTop + 0.15);
            droplet.MinVelocity.Set((float)leanX - 0.6f, (float)speed * 0.5f, (float)leanZ - 0.6f);
            droplet.AddVelocity.Set(1.2f, (float)speed * 0.5f, 1.2f);
            manager.Spawn(droplet);
        }

        /// <summary>Lets mist rise from the water and drift off with the wind and in a direction.</summary>
        public void Mist(IAsyncParticleManager manager, BlockPos pos, double leanX, double leanZ)
        {
            Vec3f wind = GlobalConstants.CurrentWindSpeedClient;
            Place(mist, pos, WaterTop + 0.2);
            mist.MinVelocity.Set((float)leanX + wind.X - 0.3f, 0.15f, (float)leanZ + wind.Z - 0.3f);
            mist.AddVelocity.Set(0.6f, 0.5f, 0.6f);
            manager.Spawn(mist);
        }

        /// <summary>
        /// Lets foam drift over the water in a direction, in blocks a second. Foam that runs up a beach lies a little
        /// higher, on the sand, and starts at the water's edge.
        /// </summary>
        public void Foam(IAsyncParticleManager manager, BlockPos pos, double driftX, double driftZ, bool ontoBeach)
        {
            Place(foam, pos, ontoBeach ? 1.04 : WaterTop + 0.03);
            if (ontoBeach)
            {
                foam.MinPos.Add(driftX, 0, driftZ);
            }

            foam.MinVelocity.Set((float)driftX - 0.1f, 0, (float)driftZ - 0.1f);
            foam.AddVelocity.Set(0.2f, 0, 0.2f);
            manager.Spawn(foam);
        }

        /// <summary>Speed of the wind where the player is, in the game's measure: about 1 in a strong wind.</summary>
        public static double WindSpeed()
        {
            Vec3f wind = GlobalConstants.CurrentWindSpeedClient;
            return Math.Sqrt((wind.X * wind.X) + (wind.Z * wind.Z));
        }

        private static void Place(SimpleParticleProperties particle, BlockPos pos, double height)
        {
            particle.MinPos.Set(pos.X, pos.InternalY + height, pos.Z);
            particle.AddPos.Set(1, 0.05, 1);
        }
    }
}
