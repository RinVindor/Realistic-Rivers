using System;
using RealisticRivers.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RealisticRivers.Effects
{
    /// <summary>
    /// Waves at the shore, on the game's sea water (added to it by patches/saltwater.json): lines of foam that come in
    /// and run up beaches, and spray where a wave breaks against a cliff. Only open water under the sky that lies within
    /// <see cref="Surf.Reach"/> blocks of land does anything, so the game keeps no list of the rest of the sea.
    /// </summary>
    public sealed class BlockBehaviorSurf : BlockBehavior
    {
        public const string Code = "RealisticRivers.Surf";

        /// <summary>Chance of a fleck of foam for each block of water, each of the game's 30 particle ticks a second, at a wave's crest.</summary>
        private const double FoamChance = 0.7;

        /// <summary>The same for droplets where a wave hits a cliff.</summary>
        private const double DropletChance = 0.9;

        /// <summary>The same for mist off a cliff.</summary>
        private const double MistChance = 0.15;

        private readonly SprayParticles spray = new SprayParticles();
        private WaterEffectsSystem effects;
        private bool surface;

        public BlockBehaviorSurf(Block block)
            : base(block)
        {
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            effects = api.Side == EnumAppSide.Client ? api.ModLoader.GetModSystem<WaterEffectsSystem>() : null;
            surface = block.Variant["flow"] == "still" && block.Variant["height"] == "7";
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer byPlayer, BlockPos pos, ref EnumHandling handling)
        {
            handling = EnumHandling.PassThrough;
            if (!surface || effects == null || world.BlockAccessor.GetRainMapHeightAt(pos) > pos.Y)
            {
                return false;
            }

            Cells cells = new Cells(world.BlockAccessor, pos);
            ShoreSide shore = Surf.FindShore(cells);
            if (!shore.Found || Surf.Openness(cells, shore) <= 0)
            {
                return false;
            }

            handling = EnumHandling.Handled;
            return true;
        }

        public override void OnAsyncClientParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking)
        {
            if (!surface || effects == null)
            {
                return;
            }

            // The cheap checks come first: the shore is only looked at for a particle that may come.
            Random random = Random.Shared;
            double chance = random.NextDouble();
            double mostly = effects.Strength * Surf.WindShare(SprayParticles.WindSpeed());
            if (chance >= mostly * DropletChance || !effects.RoomForSpray(manager))
            {
                return;
            }

            Cells cells = new Cells(manager.BlockAccess, pos);
            ShoreSide shore = Surf.FindShore(cells);
            if (!shore.Found)
            {
                return;
            }

            double wave = Surf.Wave(effects.Seconds, pos.X, pos.Z, shore.Distance);
            double strength = wave <= 0 ? 0 : wave * mostly * Surf.Openness(cells, shore);
            if (shore.Cliff && shore.Distance == 1)
            {
                // Water thrown back from the rock, higher the stronger the wave.
                if (chance < strength * DropletChance)
                {
                    spray.Droplet(manager, pos, 3 + (5 * wave), -shore.TowardsX * 0.8, -shore.TowardsZ * 0.8);
                }

                if (random.NextDouble() < strength * MistChance)
                {
                    spray.Mist(manager, pos, 0, 0);
                }
            }
            else if (chance < strength * FoamChance)
            {
                bool ontoBeach = shore.Distance == 1 && random.Next(2) == 0;
                spray.Foam(manager, pos, shore.TowardsX * 0.7, shore.TowardsZ * 0.7, ontoBeach);
            }
        }

        /// <summary>The columns around a block of sea water, read from the game.</summary>
        private readonly struct Cells : IShoreCells
        {
            private readonly IBlockAccessor blocks;
            private readonly BlockPos centre;
            private readonly BlockPos at;

            public Cells(IBlockAccessor blocks, BlockPos centre)
            {
                this.blocks = blocks;
                this.centre = centre;
                at = centre.Copy();
            }

            public ShoreCell At(int dx, int dz)
            {
                at.Set(centre.X + dx, centre.Y, centre.Z + dz);
                if (IsGround(blocks.GetBlock(at, BlockLayersAccess.Solid)))
                {
                    at.Y++;
                    return IsGround(blocks.GetBlock(at, BlockLayersAccess.Solid)) ? ShoreCell.Cliff : ShoreCell.Beach;
                }

                return blocks.GetBlock(at, BlockLayersAccess.Fluid) is BlockWater water && water.LiquidCode == "saltwater" ? ShoreCell.Sea : ShoreCell.Other;
            }

            private static bool IsGround(Block found)
            {
                return found.SideSolid[BlockFacing.UP.Index];
            }
        }
    }
}
