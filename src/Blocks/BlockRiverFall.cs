using System;
using RealisticRivers.Effects;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RealisticRivers.Blocks
{
    /// <summary>
    /// Falling river water. It sprays from its open sides and roars like the game's waterfalls, and where it lands on
    /// water it also throws up droplets and mist, more the higher the fall, and leaves foam that floats off downstream.
    /// </summary>
    public sealed class BlockRiverFall : BlockWaterfall
    {
        /// <summary>Height from which a fall is as misty as it gets, in blocks.</summary>
        private const int FullHeight = 12;

        /// <summary>Lowest fall with mist, in blocks; lower steps only splash.</summary>
        private const int MistHeight = 3;

        /// <summary>Chance of a droplet at the foot of the highest falls, each of the game's 30 particle ticks a second.</summary>
        private const double DropletChance = 0.9;

        /// <summary>The same for mist.</summary>
        private const double MistChance = 0.4;

        /// <summary>The same for foam below any fall.</summary>
        private const double FoamChance = 0.4;

        private readonly SprayParticles spray = new SprayParticles();
        private WaterEffectsSystem effects;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            effects = api.Side == EnumAppSide.Client ? api.ModLoader.GetModSystem<WaterEffectsSystem>() : null;
        }

        public override void OnAsyncClientParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking)
        {
            if (effects == null || !effects.RoomForSpray(manager))
            {
                return;
            }

            base.OnAsyncClientParticleTick(manager, pos, windAffectednessAtPos, secondsTicking);

            Random random = Random.Shared;
            double chance = random.NextDouble();
            if (chance >= effects.Strength * DropletChance)
            {
                return;
            }

            BlockPos at = pos.DownCopy();
            Block below = manager.BlockAccess.GetBlock(at, BlockLayersAccess.Fluid);
            if (!below.IsLiquid() || below is BlockWaterfall)
            {
                return;
            }

            if (below is BlockRiverWater river && random.NextDouble() < effects.Strength * FoamChance)
            {
                river.FloatFoam(manager, spray, at);
            }

            int height = 1;
            at.Y = pos.Y + 1;
            while (height < FullHeight && manager.BlockAccess.GetBlock(at, BlockLayersAccess.Fluid) is BlockWaterfall)
            {
                height++;
                at.Y++;
            }

            double power = effects.Strength * height / FullHeight;
            at.Y = pos.Y - 1;
            (int outX, int outZ) = OpenSide(manager.BlockAccess, pos);
            if (chance < power * DropletChance && (outX != 0 || outZ != 0))
            {
                // Beside the fall: inside its water the droplets would float instead of fly.
                at.X += outX;
                at.Z += outZ;
                spray.Droplet(manager, at, 2 + (height * 0.35), outX, outZ);
                at.X -= outX;
                at.Z -= outZ;
            }

            if (height >= MistHeight && random.NextDouble() < power * MistChance)
            {
                spray.Mist(manager, at, outX * 0.6, outZ * 0.6);
            }
        }

        /// <summary>The way out from under the fall: the sum of its sides without ground or falling water.</summary>
        private static (int X, int Z) OpenSide(IBlockAccessor blocks, BlockPos pos)
        {
            int x = 0;
            int z = 0;
            foreach (BlockFacing side in BlockFacing.HORIZONTALS)
            {
                BlockPos beside = pos.AddCopy(side);
                if (blocks.GetBlock(beside, BlockLayersAccess.Solid).SideSolid[side.Opposite.Index] || blocks.GetBlock(beside, BlockLayersAccess.Fluid).IsLiquid())
                {
                    continue;
                }

                x += side.Normali.X;
                z += side.Normali.Z;
            }

            return (x, z);
        }
    }
}
