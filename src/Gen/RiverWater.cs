using System;
using RealisticRivers.Blocks;
using RealisticRivers.Core;
using Vintagestory.API.Common;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// The water blocks a river is filled with: the mod's river water, full height and pointing downstream in 15 degree
    /// steps, so it pushes swimmers and floating things along the bend. Steep reaches get the rapid kind, which pushes
    /// harder and foams. Lakes and ponds the river passes through stay still. The blocks count as water for buckets,
    /// drinking and every other use, and because they are full height they never drain away. With the debug tint on,
    /// the water carries a light magenta tint so rivers are easy to spot in tests.
    /// </summary>
    public sealed class RiverWater
    {
        /// <summary>Block ids by [debug tint 0/1][rapid 0/1][direction step 0..23].</summary>
        private readonly int[][][] flowing = new int[2][][];

        /// <summary>Still water by [debug tint 0/1].</summary>
        private readonly int[] still = new int[2];

        /// <summary>Falling water by [debug tint 0/1], for the face of a waterfall.</summary>
        private readonly int[] falling = new int[2];

        public RiverWater(IWorldAccessor world, bool current)
        {
            int vanillaStill = world.GetBlock(new AssetLocation("game:water-still-7"))?.BlockId ?? 0;
            for (int tint = 0; tint < 2; tint++)
            {
                bool debug = tint == 1;
                still[tint] = world.GetBlock(RiverWaterCodes.Code(debug, false, RiverWaterCodes.StillFlow))?.BlockId ?? vanillaStill;
                falling[tint] = world.GetBlock(RiverWaterCodes.Code(debug, true, "d"))?.BlockId ?? 0;
                flowing[tint] = new int[2][];
                for (int rapid = 0; rapid < 2; rapid++)
                {
                    flowing[tint][rapid] = new int[RiverWaterCodes.Directions];
                    for (int step = 0; step < RiverWaterCodes.Directions; step++)
                    {
                        int id = world.GetBlock(RiverWaterCodes.Code(debug, rapid == 1, RiverWaterCodes.FlowCode(step)))?.BlockId ?? 0;
                        flowing[tint][rapid][step] = current && id != 0 ? id : still[tint];
                    }
                }
            }

            Found = still[0] != 0 && still[0] != vanillaStill;
        }

        /// <summary>Falling river water for a waterfall's face, or 0 if the block is missing.</summary>
        public int Falling(bool debugTint)
        {
            return falling[debugTint ? 1 : 0];
        }

        /// <summary>Whether the mod's river water blocks loaded; if not, rivers fall back to vanilla still water.</summary>
        public bool Found { get; }

        /// <summary>
        /// The water block for a column of river water of the given kind (<see cref="WaterKind.Calm"/>,
        /// <see cref="WaterKind.Rapid"/> or <see cref="WaterKind.Still"/>), turned to the river's downstream direction.
        /// </summary>
        public int For(WaterKind kind, RiverColumn river, bool debugTint)
        {
            int tint = debugTint ? 1 : 0;
            if (kind == WaterKind.Still)
            {
                return still[tint];
            }

            return flowing[tint][kind == WaterKind.Rapid ? 1 : 0][StepIndex(river.FlowX, river.FlowZ)];
        }

        /// <summary>The nearest of the river water's flow directions to a horizontal direction, in steps clockwise from north (-Z).</summary>
        public static int StepIndex(double dx, double dz)
        {
            double degrees = Math.Atan2(dx, -dz) * 180 / Math.PI;
            int step = (int)Math.Round(degrees / RiverWaterCodes.StepDegrees);
            return ((step % RiverWaterCodes.Directions) + RiverWaterCodes.Directions) % RiverWaterCodes.Directions;
        }
    }
}
