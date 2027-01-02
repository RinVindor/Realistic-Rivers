using RealisticRivers.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RealisticRivers.Effects
{
    /// <summary>The columns around a block of still water, read from the game: more of the same water, land or something else.</summary>
    internal readonly struct ShoreCells : IShoreCells
    {
        private readonly IBlockAccessor blocks;
        private readonly BlockPos centre;
        private readonly BlockPos at;
        private readonly string liquidCode;

        public ShoreCells(IBlockAccessor blocks, BlockPos centre, string liquidCode)
        {
            this.blocks = blocks;
            this.centre = centre;
            this.liquidCode = liquidCode;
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

            return blocks.GetBlock(at, BlockLayersAccess.Fluid) is BlockWater water && water.LiquidCode == liquidCode ? ShoreCell.Water : ShoreCell.Other;
        }

        private static bool IsGround(Block found)
        {
            return found.SideSolid[BlockFacing.UP.Index];
        }
    }
}
