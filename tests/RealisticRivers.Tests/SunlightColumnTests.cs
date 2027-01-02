using System;
using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class SunlightColumnTests
    {
        private const int Sun = 22;
        private const int Chunks = 3;
        private const int Size = SunlightColumn.Size;
        private const int Layer = SunlightColumn.ChunkRows;
        private const int ChunkBlocks = Layer * Size;

        /// <summary>A column kept in plain arrays, which counts the rows read.</summary>
        private sealed class Blocks : SunlightColumn.IRows
        {
            public byte[] Light { get; } = new byte[Chunks * ChunkBlocks];

            public byte[] Absorption { get; } = new byte[Chunks * ChunkBlocks];

            public int RowsRead { get; private set; }

            public void ReadLight(int firstRow, Span<byte> into)
            {
                Light.AsSpan(firstRow * Size, into.Length).CopyTo(into);
            }

            public void ReadAbsorption(int firstRow, Span<byte> into)
            {
                Absorption.AsSpan(firstRow * Size, into.Length).CopyTo(into);
                RowsRead += into.Length / Size;
            }
        }

        /// <summary>Land with caves and overhangs up to about half the column, trees and ponds on it, and air above.</summary>
        private static Blocks Land(int seed)
        {
            var random = new Random(seed);
            var blocks = new Blocks();
            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int ground = 50 + (int)(8 * Math.Sin((x + seed) / 5.0) * Math.Cos(z / 7.0));
                    bool pond = (x / 8) + (z / 8) == 3;
                    for (int y = 0; y < ground + 12; y++)
                    {
                        bool cave = Math.Sin(x / 3.0) + Math.Sin((y + seed) / 4.0) + Math.Sin(z / 3.5) > 0.9;
                        byte absorbed = y < ground ? (byte)(cave ? 0 : SunlightColumn.Opaque) : pond && y < ground + 5 ? (byte)2 : (byte)(random.Next(5) == 0 ? 1 : 0);
                        blocks.Absorption[(((y * Size) + z) * Size) + x] = random.Next(300) == 0 ? (byte)7 : absorbed;
                    }
                }
            }

            return blocks;
        }

        /// <summary>The plain way: light falls, and then every block lights its neighbours again and again until nothing changes.</summary>
        private static byte[] Expected(Blocks blocks, byte[] start)
        {
            byte[] light = (byte[])start.Clone();
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int block = 0; block < light.Length; block++)
                {
                    int passedOn = light[block] - 1 - blocks.Absorption[block];
                    if (passedOn <= 0)
                    {
                        continue;
                    }

                    int x = block % Size;
                    int z = block / Size % Size;
                    foreach ((int next, bool inside) in new[]
                    {
                        (block - 1, x > 0), (block + 1, x < Size - 1), (block - Size, z > 0), (block + Size, z < Size - 1),
                        (block - Layer, block >= Layer), (block + Layer, block < light.Length - Layer),
                    })
                    {
                        if (inside && light[next] < passedOn)
                        {
                            light[next] = (byte)passedOn;
                            changed = true;
                        }
                    }
                }
            }

            return light;
        }

        private static byte[] Fallen(Blocks blocks)
        {
            var light = new byte[blocks.Light.Length];
            for (int top = light.Length - Layer; top < light.Length; top++)
            {
                int level = Sun;
                for (int block = top; block >= 0 && level > 0; block -= Layer)
                {
                    light[block] = (byte)level;
                    level -= blocks.Absorption[block];
                }
            }

            return light;
        }

        private static byte[] Filled(SunlightColumn column, Blocks blocks)
        {
            var lit = new bool[Chunks];
            column.Start(blocks, Chunks);
            column.Fill(Sun, lit);
            byte[] light = new byte[Chunks * ChunkBlocks];
            for (int chunk = 0; chunk < Chunks; chunk++)
            {
                if (lit[chunk])
                {
                    column.LightOf(chunk).CopyTo(light.AsSpan(chunk * ChunkBlocks));
                }
            }

            return light;
        }

        [Fact]
        public void EveryBlockGetsTheStrongestLightThatReachesIt()
        {
            // One instance for all, as in the game: nothing may be left over from the column before.
            var column = new SunlightColumn();
            for (int seed = 1; seed <= 6; seed++)
            {
                Blocks blocks = Land(seed);
                byte[] expected = Expected(blocks, Fallen(blocks));
                Assert.Contains(expected, level => level is > 0 and < Sun);
                Assert.Equal(expected, Filled(column, blocks));
            }
        }

        [Fact]
        public void LightFromOutsideSpreadsThroughTheColumn()
        {
            var column = new SunlightColumn();
            Blocks blocks = Land(3);
            Filled(column, blocks).CopyTo(blocks.Light, 0);

            byte[] start = (byte[])blocks.Light.Clone();
            column.Start(blocks, Chunks);
            var random = new Random(8);
            for (int i = 0; i < 200; i++)
            {
                // On the side where x is 0.
                int block = random.Next(Chunks * Layer) * Size;
                int level = random.Next(1, Sun);
                column.Receive(block, level);
                start[block] = (byte)Math.Max(start[block], level);
            }

            column.Spread();
            byte[] light = (byte[])blocks.Light.Clone();
            foreach (int block in column.Raised)
            {
                light[block] = (byte)column.LightAt(block);
            }

            Assert.NotEqual(blocks.Light, light);
            Assert.Equal(Expected(blocks, start), light);
        }

        [Fact]
        public void LightReceivedAgainReachesWhatOpenedUpSince()
        {
            var blocks = new Blocks();
            int lit = ((40 * Size) + 10) * Size;
            blocks.Light[lit] = 9;
            var column = new SunlightColumn();
            column.Start(blocks, Chunks);
            column.Receive(lit, 9);
            column.Spread();
            Assert.Equal(8, column.LightAt(lit + 1));
            Assert.DoesNotContain(lit, column.Raised.ToArray());
        }

        [Fact]
        public void SolidLandBelowTheSurfaceIsNotRead()
        {
            var blocks = new Blocks();
            blocks.Absorption.AsSpan(0, (2 * ChunkBlocks) + Layer).Fill(SunlightColumn.Opaque);
            byte[] light = Filled(new SunlightColumn(), blocks);
            Assert.Equal(Layer, blocks.RowsRead);
            Assert.All(light.Take(2 * ChunkBlocks), level => Assert.Equal(0, level));
            Assert.All(light.Skip(2 * ChunkBlocks), level => Assert.Equal(Sun, level));
        }
    }
}
