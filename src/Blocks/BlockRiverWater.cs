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

        /// <summary>Chance of a fleck of foam for each block below a step, each of the game's 30 particle ticks a second.</summary>
        private const double StepFoamChance = 0.3;

        /// <summary>The same where the river is squeezed between walls.</summary>
        private const double NarrowsFoamChance = 0.08;

        /// <summary>Widest river that walls squeeze into white water, in blocks.</summary>
        private const int NarrowsWidth = 6;

        /// <summary>Speed of foam on the river for each unit of its push, in blocks a second.</summary>
        private const double DriftForPush = 800;

        private float flowRate = 1;
        private readonly SprayParticles spray = new SprayParticles();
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
                && world.BlockAccessor.GetBlockAbove(pos, 1, BlockLayersAccess.Fluid).BlockId == 0;
        }

        public override void OnAsyncClientParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking)
        {
            if (effects == null)
            {
                return;
            }

            if (effects.RoomForSpecks(manager))
            {
                base.OnAsyncClientParticleTick(manager, pos, windAffectednessAtPos, secondsTicking);
            }

            effects.RaiseMist(manager, spray, pos);

            double chance = Random.Shared.NextDouble();
            if (PushVector == null || chance >= effects.Strength * StepFoamChance || !effects.RoomForSpray(manager))
            {
                return;
            }

            if (BelowStep(manager.BlockAccess, pos) || (chance < effects.Strength * NarrowsFoamChance && InNarrows(manager.BlockAccess, pos)))
            {
                FloatFoam(manager, spray, pos);
            }
        }

        /// <summary>Lets a fleck of foam float off with the current.</summary>
        public void FloatFoam(IAsyncParticleManager manager, SprayParticles from, BlockPos pos)
        {
            if (PushVector != null)
            {
                from.Trail(manager, pos, PushVector.X * DriftForPush, PushVector.Z * DriftForPush);
            }
        }

        /// <summary>Whether the water just upstream stands higher.</summary>
        private bool BelowStep(IBlockAccessor blocks, BlockPos pos)
        {
            (int alongX, int alongZ) = Along();
            return blocks.GetBlock(new BlockPos(pos.X - alongX, pos.Y + 1, pos.Z - alongZ, pos.dimension), BlockLayersAccess.Fluid).IsLiquid();
        }

        /// <summary>Whether walls higher than the water stand close on both sides.</summary>
        private bool InNarrows(IBlockAccessor blocks, BlockPos pos)
        {
            (int alongX, int alongZ) = Along();
            int room = RoomBeside(blocks, pos, -alongZ, alongX, NarrowsWidth);
            return room < NarrowsWidth && RoomBeside(blocks, pos, alongZ, -alongX, NarrowsWidth - room) < NarrowsWidth - room;
        }

        /// <summary>Blocks between a column and the wall in a direction, or <paramref name="most"/> if it is not closer.</summary>
        private static int RoomBeside(IBlockAccessor blocks, BlockPos pos, int dx, int dz, int most)
        {
            BlockPos at = pos.Copy();
            for (int distance = 1; distance <= most; distance++)
            {
                // Two blocks above the water: a wall, where a bank would be lower.
                at.Set(pos.X + (dx * distance), pos.Y + 2, pos.Z + (dz * distance));
                if (blocks.GetBlock(at, BlockLayersAccess.Solid).SideSolid[BlockFacing.UP.Index])
                {
                    return distance - 1;
                }
            }

            return most;
        }

        /// <summary>The step to the next block downstream.</summary>
        private (int X, int Z) Along()
        {
            double length = Math.Sqrt((PushVector.X * PushVector.X) + (PushVector.Z * PushVector.Z));
            return ((int)Math.Round(PushVector.X / length), (int)Math.Round(PushVector.Z / length));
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
