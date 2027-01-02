using System;
using System.Collections.Generic;
using RealisticRivers.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// How much light every kind of block absorbs, by block id, so that it need not be asked block by block. A few kinds
    /// answer for each place on their own (chiselled blocks, for one); they are marked <see cref="AskEach"/>.
    /// </summary>
    internal sealed class LightAbsorption
    {
        /// <summary>Stands for a block that has to be asked at its own place.</summary>
        public const byte AskEach = byte.MaxValue;

        private LightAbsorption(byte[] solid, byte[] fluid)
        {
            Solid = solid;
            Fluid = fluid;
        }

        /// <summary>What a block absorbs in the layer of solid blocks, or <see cref="AskEach"/>.</summary>
        public byte[] Solid { get; }

        /// <summary>What a block absorbs in the layer of fluids, where the game never asks it for its place.</summary>
        public byte[] Fluid { get; }

        /// <summary>Reads all blocks; null if one adds light or air absorbs some, which <see cref="SunlightColumn"/> does not know.</summary>
        public static LightAbsorption Of(IList<Block> blocks)
        {
            var solid = new byte[blocks.Count];
            var fluid = new byte[blocks.Count];
            var asksEach = new Dictionary<Type, bool>();
            for (int id = 0; id < solid.Length; id++)
            {
                Block block = blocks[id];
                if (block == null)
                {
                    continue;
                }

                if (block.LightAbsorption < 0 || (id == 0 && block.LightAbsorption != 0))
                {
                    return null;
                }

                if (!asksEach.TryGetValue(block.GetType(), out bool asks))
                {
                    asks = block.GetType().GetMethod(nameof(Block.GetLightAbsorption), [typeof(IWorldChunk), typeof(BlockPos)])?.DeclaringType != typeof(Block);
                    asksEach[block.GetType()] = asks;
                }

                fluid[id] = Limited(block.LightAbsorption);
                solid[id] = asks && id != 0 ? AskEach : fluid[id];
            }

            return new LightAbsorption(solid, fluid);
        }

        /// <summary>An absorption as <see cref="SunlightColumn"/> takes it: nothing gets through more than <see cref="SunlightColumn.Opaque"/>.</summary>
        public static byte Limited(int absorption)
        {
            return (byte)Math.Clamp(absorption, 0, SunlightColumn.Opaque);
        }
    }
}
