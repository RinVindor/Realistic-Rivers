using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics;
using RealisticRivers.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace RealisticRivers.Gen
{
    /// <summary>The blocks and the light of a chunk column of the game, as <see cref="SunlightColumn"/> reads them, and the way its light gets back.</summary>
    internal sealed class GameLightColumn : SunlightColumn.IRows
    {
        private const int SunlightBits = SunlightColumn.MaxLevel;
        private const int ChunkBlocks = SunlightColumn.ChunkRows * SunlightColumn.Size;

        private static readonly System.Func<int, byte> SunlightOf = light => (byte)(light & SunlightBits);

        private readonly List<Layers> layers = new List<Layers>();
        private readonly BlockPos at = new BlockPos(0);
        private readonly SunlightColumn sunlight = new SunlightColumn();
        private readonly IList<Block> blocks;
        private readonly System.Func<int, byte> solidAbsorption;
        private readonly System.Func<int, byte> fluidAbsorption;
        private bool[] lit = Array.Empty<bool>();
        private IWorldChunk[] chunks;
        private int chunkX;
        private int chunkZ;

        public GameLightColumn(IList<Block> blocks, LightAbsorption absorption)
        {
            this.blocks = blocks;
            solidAbsorption = id => absorption.Solid[id];
            fluidAbsorption = id => absorption.Fluid[id];
        }

        /// <summary>Starts on a column, unpacking its chunks.</summary>
        /// <param name="count">Chunks from the bottom up that light may change.</param>
        public void Start(IWorldChunk[] column, int count, int x, int z)
        {
            chunks = column;
            chunkX = x;
            chunkZ = z;
            for (int y = 0; y < count; y++)
            {
                if (layers.Count == y)
                {
                    layers.Add(new Layers());
                }

                column[y].Unpack();
                var data = (ChunkData)column[y].Data;
                layers[y].Solid.Start(data.blocksLayer, solidAbsorption);
                layers[y].Fluid.Start(data.fluidsLayer, fluidAbsorption);
                layers[y].Light.Start(data.lightLayer, SunlightOf);
            }

            sunlight.Start(this, count);
        }

        /// <summary>
        /// Lets sunlight into the lowest <paramref name="count"/> chunks of a new column. False, with nothing changed, if
        /// there is sunlight in them already.
        /// </summary>
        public bool Fill(int count, int brightness)
        {
            for (int y = 0; y < count; y++)
            {
                if (HasSunlight(((ChunkData)chunks[y].Data).lightLayer))
                {
                    return false;
                }
            }

            if (lit.Length < count)
            {
                lit = new bool[count];
            }

            sunlight.Fill(brightness, lit);
            for (int y = 0; y < count; y++)
            {
                if (lit[y])
                {
                    Write((ChunkData)chunks[y].Data, sunlight.LightOf(y));
                }
            }

            return true;
        }

        /// <summary>Reads the sunlight of the blocks on one side of a chunk: 32 along the side for each y.</summary>
        public void ReadSideLight(int chunk, BlockFacing side, Span<byte> into)
        {
            ChunkLayerRows light = layers[chunk].Light;
            if (side.Axis == EnumAxis.X)
            {
                light.ReadAcross(Edge(side.Normali.X), into);
            }
            else
            {
                light.Read(Edge(side.Normali.Z), SunlightColumn.Size, into);
            }
        }

        /// <summary>What a block on one side of a chunk absorbs; <paramref name="along"/> is its z or x, whichever runs along the side.</summary>
        public int SideAbsorption(int block)
        {
            int chunk = block / ChunkBlocks;
            int index = block % ChunkBlocks;
            IChunkBlocks data = chunks[chunk].Data;
            Block solid = blocks[data.GetBlockId(index, BlockLayersAccess.SolidBlocks)];
            byte absorbed = solidAbsorption(solid.BlockId);
            if (absorbed == LightAbsorption.AskEach)
            {
                absorbed = Ask(solid, block);
            }

            return Math.Max(absorbed, fluidAbsorption(data.GetBlockId(index, BlockLayersAccess.Fluid)));
        }

        /// <summary>The number in the column of a block on one side of it.</summary>
        public static int SideBlock(int chunk, BlockFacing side, int y, int along)
        {
            int row = (((chunk * SunlightColumn.Size) + y) * SunlightColumn.Size) + (side.Axis == EnumAxis.X ? along : Edge(side.Normali.Z));
            return (row * SunlightColumn.Size) + (side.Axis == EnumAxis.X ? Edge(side.Normali.X) : along);
        }

        /// <summary>Gives a block the light that comes across the border; <see cref="SpreadReceived"/> passes it on and puts it into the game.</summary>
        public void Receive(int block, int level)
        {
            sunlight.Receive(block, level);
        }

        /// <summary>Spreads the light that came across the border through the column and puts it into the game's chunks. False if nothing got brighter.</summary>
        public bool SpreadReceived()
        {
            sunlight.Spread();
            if (sunlight.Raised.IsEmpty)
            {
                return false;
            }

            foreach (int block in sunlight.Raised)
            {
                int chunk = block / ChunkBlocks;
                var data = (ChunkData)chunks[chunk].Data;
                data.SetSunlight(block % ChunkBlocks, sunlight.LightAt(block));

                // A chunk without any light had no layer for it until now.
                if (layers[chunk].Light.Layer != data.lightLayer)
                {
                    layers[chunk].Light.Start(data.lightLayer, SunlightOf);
                }
            }

            sunlight.ClearRaised();
            return true;
        }

        void SunlightColumn.IRows.ReadLight(int firstRow, Span<byte> into)
        {
            layers[firstRow / SunlightColumn.ChunkRows].Light.Read(firstRow % SunlightColumn.ChunkRows, 1, into);
        }

        void SunlightColumn.IRows.ReadAbsorption(int firstRow, Span<byte> into)
        {
            Layers chunk = layers[firstRow / SunlightColumn.ChunkRows];
            int row = firstRow % SunlightColumn.ChunkRows;
            chunk.Solid.Read(row, 1, into);
            if (!chunk.Solid.Empty && chunk.Solid.Holds(LightAbsorption.AskEach))
            {
                AskEach(firstRow, into);
            }

            if (chunk.Fluid.Empty)
            {
                return;
            }

            Span<byte> fluids = stackalloc byte[SunlightColumn.Size];
            for (int start = 0; start < into.Length; start += SunlightColumn.Size, row++)
            {
                chunk.Fluid.Read(row, 1, fluids);
                Span<byte> both = into.Slice(start, SunlightColumn.Size);
                Vector256.Max(Vector256.Create<byte>(fluids), Vector256.Create<byte>(both)).CopyTo(both);
            }
        }

        /// <summary>Asks the blocks that answer for their own place.</summary>
        private void AskEach(int firstRow, Span<byte> into)
        {
            for (int i = into.IndexOf(LightAbsorption.AskEach); i >= 0; i = into.IndexOf(LightAbsorption.AskEach))
            {
                int block = (firstRow * SunlightColumn.Size) + i;
                into[i] = Ask(blocks[chunks[block / ChunkBlocks].Data.GetBlockId(block % ChunkBlocks, BlockLayersAccess.SolidBlocks)], block);
            }
        }

        private byte Ask(Block solid, int block)
        {
            int row = block / SunlightColumn.Size;
            at.Set((chunkX * SunlightColumn.Size) + (block % SunlightColumn.Size), row / SunlightColumn.Size, (chunkZ * SunlightColumn.Size) + (row % SunlightColumn.Size));
            return LightAbsorption.Limited(solid.GetLightAbsorption(chunks[block / ChunkBlocks], at));
        }

        private static int Edge(int direction)
        {
            return direction > 0 ? SunlightColumn.Size - 1 : 0;
        }

        private static bool HasSunlight(ChunkDataLayer light)
        {
            int[] palette = light?.palette;
            return palette != null && Array.Exists(palette, value => (value & SunlightBits) != 0);
        }

        /// <summary>Puts the sunlight of a whole chunk, dark before, into the game's chunk.</summary>
        private static void Write(ChunkData data, ReadOnlySpan<byte> light)
        {
            if (data.lightLayer?.palette != null)
            {
                // Glowing blocks across the border have lit it already, and their light shares the numbers.
                for (int block = light.IndexOfAnyExcept((byte)0); block < light.Length; block++)
                {
                    if (light[block] > 0)
                    {
                        data.SetSunlight(block, light[block]);
                    }
                }

                return;
            }

            // The game makes the layer and its palette, one block for each level, and then all blocks are filled in at once.
            uint seen = 1;
            for (int block = 0; block < light.Length; block += SunlightColumn.Size)
            {
                ReadOnlySpan<byte> row = light.Slice(block, SunlightColumn.Size);
                while (row.Length > 0)
                {
                    byte level = row[0];
                    if ((seen & (1u << level)) == 0)
                    {
                        if (seen == 1)
                        {
                            data.FillWithSunlight(level);
                        }
                        else
                        {
                            data.SetSunlight(block, level);
                        }

                        seen |= 1u << level;
                    }

                    int next = row.IndexOfAnyExcept(level);
                    row = next < 0 ? default : row.Slice(next);
                }
            }

            ChunkLayerRows.WriteSunlight(data.lightLayer, light);
        }

        private sealed class Layers
        {
            public ChunkLayerRows Solid { get; } = new ChunkLayerRows();

            public ChunkLayerRows Fluid { get; } = new ChunkLayerRows();

            public ChunkLayerRows Light { get; } = new ChunkLayerRows();
        }
    }
}
