using System;
using RealisticRivers.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RealisticRivers.Effects
{
    /// <summary>
    /// Waves at the shore, on the game's sea water (added to it by patches/water.json): lines of foam that come in
    /// and run up beaches, and spray where a wave breaks against a cliff. Large lakes have them too, small and quick and
    /// without mist. Only open water under the sky that lies within
    /// <see cref="Surf.Reach"/> blocks of land does anything, so the game keeps no list of the rest of the water.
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

        /// <summary>Strength of a lake's waves beside the sea's.</summary>
        private const double LakeStrength = 0.4;

        private readonly SprayParticles spray = new SprayParticles();
        private WaterEffectsSystem effects;
        private bool surface;
        private bool lake;

        public BlockBehaviorSurf(Block block)
            : base(block)
        {
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            effects = api.Side == EnumAppSide.Client ? api.ModLoader.GetModSystem<WaterEffectsSystem>() : null;
            surface = block.Variant["flow"] == "still" && block.Variant["height"] == "7";
            lake = block.LiquidCode == "water";
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer byPlayer, BlockPos pos, ref EnumHandling handling)
        {
            handling = EnumHandling.PassThrough;
            if (!surface || effects == null || world.BlockAccessor.GetRainMapHeightAt(pos) > pos.Y)
            {
                return false;
            }

            ShoreCells cells = new ShoreCells(world.BlockAccessor, pos, block.LiquidCode);
            ShoreSide shore = Surf.FindShore(cells);
            if (!shore.Found || Openness(cells, shore) <= 0)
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
            double mostly = effects.Strength * Surf.WindShare(SprayParticles.WindSpeed()) * (lake ? LakeStrength : 1);
            if (chance >= mostly * DropletChance || !effects.RoomForSpray(manager))
            {
                return;
            }

            ShoreCells cells = new ShoreCells(manager.BlockAccess, pos, block.LiquidCode);
            ShoreSide shore = Surf.FindShore(cells);
            if (!shore.Found)
            {
                return;
            }

            double wave = Surf.Wave(effects.Seconds, pos.X, pos.Z, shore.Distance, lake ? Surf.LakePeriod : Surf.SeaPeriod);
            double strength = wave <= 0 ? 0 : wave * mostly * Openness(cells, shore);
            if (shore.Cliff && shore.Distance == 1)
            {
                // Water thrown back from the rock, higher the stronger the wave.
                if (chance < strength * DropletChance)
                {
                    spray.Droplet(manager, pos, lake ? 2 + wave : 3 + (5 * wave), -shore.TowardsX * 0.8, -shore.TowardsZ * 0.8);
                }

                if (!lake && random.NextDouble() < strength * MistChance)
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

        /// <summary>How open the water is, and 0 for lakes that are not open all the way out: ponds stay still.</summary>
        private double Openness(ShoreCells cells, ShoreSide shore)
        {
            double open = Surf.Openness(cells, shore);
            return lake && open < 1 ? 0 : open;
        }
    }
}
