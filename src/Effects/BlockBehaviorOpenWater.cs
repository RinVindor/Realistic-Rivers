using System;
using RealisticRivers.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RealisticRivers.Effects
{
    /// <summary>
    /// What happens on still water away from its shores, next to <see cref="BlockBehaviorSurf"/>: whitecaps on the sea
    /// and large lakes in a strong wind, and mist over fresh water on cool, calm mornings. One block in a small square
    /// does it for the whole square, and only while the weather is right.
    /// </summary>
    public sealed class BlockBehaviorOpenWater : BlockBehavior
    {
        public const string Code = "RealisticRivers.OpenWater";

        /// <summary>Side of the square of water one block makes whitecaps for.</summary>
        private const int CapSquare = 5;

        /// <summary>Length of a whitecap across the wind, in blocks.</summary>
        private const double CapLength = 2.6;

        /// <summary>Distance at which there must be more open water on every side of a whitecap, in blocks.</summary>
        private const int CapRoom = 10;

        private readonly SprayParticles spray = new SprayParticles();
        private WaterEffectsSystem effects;
        private bool surface;
        private bool fresh;

        public BlockBehaviorOpenWater(Block block)
            : base(block)
        {
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            effects = api.Side == EnumAppSide.Client ? api.ModLoader.GetModSystem<WaterEffectsSystem>() : null;
            surface = block.Variant["flow"] == "still" && block.Variant["height"] == "7";
            fresh = block.LiquidCode == "water";
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer byPlayer, BlockPos pos, ref EnumHandling handling)
        {
            handling = EnumHandling.PassThrough;
            if (!surface || effects == null)
            {
                return false;
            }

            bool mist = fresh && effects.Mist > 0 && WaterWeather.StandsForSquare(pos.X, pos.Z, WaterEffectsSystem.MistSquare);
            bool caps = effects.Whitecaps && WaterWeather.StandsForSquare(pos.X, pos.Z, CapSquare);
            if ((!mist && !caps) || world.BlockAccessor.GetRainMapHeightAt(pos) > pos.Y)
            {
                return false;
            }

            if (!mist && !HasRoom(world.BlockAccessor, pos))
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

            if (fresh)
            {
                effects.RaiseMist(manager, spray, pos);
            }

            if (!effects.Whitecaps || !WaterWeather.StandsForSquare(pos.X, pos.Z, CapSquare))
            {
                return;
            }

            double wind = SprayParticles.WindSpeed();
            double cap = WaterWeather.Whitecap(effects.Seconds, pos.X, pos.Z, wind);
            if (Random.Shared.NextDouble() < cap * effects.Strength && effects.RoomForSpray(manager) && HasRoom(manager.BlockAccess, pos))
            {
                spray.Whitecap(manager, pos, CapLength);
            }
        }

        /// <summary>Whether there is open water all around: the sea, or a lake large enough for whitecaps.</summary>
        private bool HasRoom(IBlockAccessor blocks, BlockPos pos)
        {
            ShoreCells cells = new ShoreCells(blocks, pos, block.LiquidCode);
            return cells.At(CapRoom, 0) == ShoreCell.Water && cells.At(-CapRoom, 0) == ShoreCell.Water
                && cells.At(0, CapRoom) == ShoreCell.Water && cells.At(0, -CapRoom) == ShoreCell.Water
                && !Surf.FindShore(cells).Found;
        }
    }
}
