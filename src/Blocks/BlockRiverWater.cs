using System;
using RealisticRivers.Effects;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RealisticRivers.Blocks
{
    /// <summary>
    /// Flowing river water. It behaves like vanilla's flowing water, but flows in 24 directions, 15 degrees apart,
    /// instead of eight, so the current and the moving water surface follow a bend smoothly. Every direction pushes
    /// as hard as vanilla's water pushes along a compass point, and its surface moves at the same speed. Specks of foam
    /// drift on its surface; the game would also make them all the way down, where nobody sees them.
    /// </summary>
    public class BlockRiverWater : BlockWaterflowing
    {
        /// <summary>Largest component of the whole-number flow vector the game draws the moving surface with.</summary>
        private const int MaxDrawComponent = 8;

        private float flowRate = 1;
        private WaterEffectsSystem effects;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            effects = api.Side == EnumAppSide.Client ? api.ModLoader.GetModSystem<WaterEffectsSystem>() : null;
            double? degrees = RiverWaterCodes.Degrees(Variant[RiverWaterCodes.FlowGroup]);
            if (degrees == null)
            {
                return;
            }

            float push = Attributes?[RiverWaterCodes.PushAttribute].AsFloat(0.0015f) ?? 0.0015f;
            // "flowSpeed" is vanilla rapid water's attribute (survival blocktypes/liquid/rapidwater.json).
            int flowSpeed = Attributes?["flowSpeed"].AsInt(1) ?? 1;
            double radians = degrees.Value * Math.PI / 180;
            double dx = Math.Sin(radians);
            double dz = -Math.Cos(radians);
            PushVector = new Vec3d(dx * push, 0, dz * push);

            // The game draws the moving surface from a whole-number vector, at a speed of its length / 2 x the block's
            // push speed (vanilla LiquidTesselator, 1.22.7 and 1.23.0-pre4). Use the whole-number direction closest to
            // the flow and scale the push speed so every direction moves as fast as vanilla's water along a compass
            // point, whose vector has length flowSpeed and whose push speed is its push.
            Vec3i drawn = DrawVector(dx, dz);
            FlowNormali = drawn;
            PushSpeed = (float)(flowSpeed * push / drawn.Length());
            flowRate = flowSpeed;
        }

        public override float FlowRate(BlockPos pos)
        {
            return flowRate;
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer player, BlockPos pos, out bool isWindAffected)
        {
            return base.ShouldReceiveClientParticleTicks(world, player, pos, out isWindAffected)
                && !world.BlockAccessor.GetBlockAbove(pos, 1, BlockLayersAccess.Fluid).IsLiquid();
        }

        public override void OnAsyncClientParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking)
        {
            if (effects?.RoomForSpecks(manager) == true)
            {
                base.OnAsyncClientParticleTick(manager, pos, windAffectednessAtPos, secondsTicking);
            }
        }

        /// <summary>The whole-number vector closest in angle to a direction, the shortest one on a tie.</summary>
        private static Vec3i DrawVector(double dx, double dz)
        {
            Vec3i best = new Vec3i(Math.Sign(Math.Round(dx)), 0, Math.Sign(Math.Round(dz)));
            double bestError = double.MaxValue;
            double bestLength = double.MaxValue;
            for (int x = -MaxDrawComponent; x <= MaxDrawComponent; x++)
            {
                for (int z = -MaxDrawComponent; z <= MaxDrawComponent; z++)
                {
                    if (x == 0 && z == 0)
                    {
                        continue;
                    }

                    double length = Math.Sqrt(x * x + z * z);
                    double error = Math.Acos(Math.Clamp((x * dx + z * dz) / length, -1, 1));
                    if (error < bestError - 1e-9 || (error < bestError + 1e-9 && length < bestLength))
                    {
                        best = new Vec3i(x, 0, z);
                        bestError = error;
                        bestLength = length;
                    }
                }
            }

            return best;
        }
    }
}
