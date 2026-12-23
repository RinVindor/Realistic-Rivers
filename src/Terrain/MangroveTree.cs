using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// A mangrove: a short trunk held above the water on arching stilt roots, under a wide low crown. The game has no
    /// such tree, so it is built from kapok wood and leaves (evergreen, and of the same climate).
    /// </summary>
    /// <remarks>
    /// Stilt roots that arch out from the lower trunk into the mud: Tomlinson (2016), "The Botany of Mangroves", 2nd ed.,
    /// ch. 6 (red mangrove, Rhizophora). Sizes are chosen by eye.
    /// </remarks>
    public sealed class MangroveTree
    {
        /// <summary>Deepest a root reaches below the water's top, in blocks.</summary>
        private const int DeepestRoot = 5;

        private static readonly (int Dx, int Dz)[] Around = { (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1) };

        private readonly int trunkId;
        private readonly int leavesId;
        private readonly int branchyId;

        public MangroveTree(ICoreAPI api)
        {
            trunkId = api.World.GetBlock(new AssetLocation("game", "log-grown-kapok-ud"))?.BlockId ?? 0;
            leavesId = api.World.GetBlock(new AssetLocation("game", "leaves-grown-kapok"))?.BlockId ?? 0;
            branchyId = api.World.GetBlock(new AssetLocation("game", "leavesbranchy-grown-kapok"))?.BlockId ?? 0;
        }

        /// <summary>Grows a mangrove over a ground block; false where the game lacks its blocks.</summary>
        /// <param name="accessor">The world generator's block accessor.</param>
        /// <param name="groundPos">The top ground block it stands over.</param>
        /// <param name="waterTop">Height of the sea's top water block.</param>
        /// <param name="random">Seeded for the tree's position.</param>
        public bool Grow(IBlockAccessor accessor, BlockPos groundPos, int waterTop, IRandom random)
        {
            if (trunkId == 0 || leavesId == 0 || branchyId == 0)
            {
                return false;
            }

            int foot = Math.Max(groundPos.Y, waterTop) + 2;
            int crown = foot + 2 + random.NextInt(3);
            var pos = new BlockPos(groundPos.dimension);
            for (int y = foot; y <= crown; y++)
            {
                Put(accessor, pos.Set(groundPos.X, y, groundPos.Z), trunkId);
            }

            // Roots on three to five of the eight sides: out one block just under the foot, then down farther out.
            int roots = 3 + random.NextInt(3);
            int first = random.NextInt(8);
            for (int k = 0; k < roots; k++)
            {
                (int dx, int dz) = Around[(first + k * 8 / roots) % 8];
                Put(accessor, pos.Set(groundPos.X + dx, foot - 1, groundPos.Z + dz), trunkId);
                bool wide = dx * dz == 0 && random.NextInt(3) > 0;
                int spread = wide ? 2 : 1;
                for (int y = foot - 2; y > waterTop - DeepestRoot; y--)
                {
                    pos.Set(groundPos.X + spread * dx, y, groundPos.Z + spread * dz);
                    if (!Put(accessor, pos, trunkId))
                    {
                        break;
                    }
                }
            }

            double reach = 2.6 + 1.2 * random.NextDouble();
            double leanX = random.NextDouble() - 0.5;
            double leanZ = random.NextDouble() - 0.5;
            for (int dy = -1; dy <= 2; dy++)
            {
                double across = reach * (dy == -1 ? 0.75 : dy == 0 ? 1 : dy == 1 ? 0.85 : 0.5);
                for (int dz = -4; dz <= 4; dz++)
                {
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        double from = Math.Sqrt((dx - leanX) * (dx - leanX) + (dz - leanZ) * (dz - leanZ));
                        if (from > across - 0.7 * random.NextDouble())
                        {
                            continue;
                        }

                        pos.Set(groundPos.X + dx, crown + dy, groundPos.Z + dz);
                        Put(accessor, pos, from < 0.55 * across ? branchyId : leavesId);
                    }
                }
            }

            return true;
        }

        /// <summary>Sets a block where there is only air, water, leaves or a plant; false where something solid is in the way.</summary>
        private bool Put(IBlockAccessor accessor, BlockPos pos, int id)
        {
            Block there = accessor.GetBlock(pos, BlockLayersAccess.Solid);
            bool leaves = there.BlockId == leavesId || there.BlockId == branchyId;
            if (there.BlockId != 0 && there.BlockMaterial != EnumBlockMaterial.Plant && !(leaves && id == trunkId))
            {
                return false;
            }

            accessor.SetBlock(id, pos, BlockLayersAccess.Solid);
            return true;
        }
    }
}
