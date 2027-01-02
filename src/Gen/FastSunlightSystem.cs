using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Intrinsics;
using System.Threading;
using HarmonyLib;
using RealisticRivers.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Works out the sunlight of new chunks in place of the game, with the same result, in the two steps the game does it
    /// in: first inside each chunk column, later across its borders with the four columns around it. The game asks for
    /// every block and every light level one at a time, each through a lock; here they are read and written 32 at a time
    /// (<see cref="ChunkLayerRows"/>), and light spreads on plain arrays (<see cref="SunlightColumn"/>). Turned off by
    /// <see cref="RiversConfig.FastSunlight"/>.
    /// </summary>
    public sealed class FastSunlightSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.sunlight";

        /// <summary>After this many failures the light is left to the game for the rest of the session.</summary>
        private const int MostFailures = 5;

        private const int Size = SunlightColumn.Size;

        private static ICoreServerAPI sapi;
        private static IBlockAccessor generating;
        private static LightAbsorption absorption;
        private static int failures;

        /// <summary>Counts up with each world, so that no thread keeps what it worked out for another one.</summary>
        private static int world;

        /// <summary>Kept between calls; each thread that lights chunks has its own.</summary>
        [ThreadStatic]
        private static Work work;

        private Harmony harmony;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            if (api.LoadModConfig<RiversConfig>(RiversConfig.FileName)?.FastSunlight == false)
            {
                return;
            }

            // Q14: the game has no way to replace its light. Q4: the class that holds the two steps, WorldAPI, is not public;
            // its methods are those of IWorldManagerAPI. Checked on 1.22.7 and 1.23.0-rc.1. Looked up once; missing = the
            // game works out the light itself.
            MethodInfo inside = AccessTools.Method("Vintagestory.Server.WorldAPI:" + nameof(IWorldManagerAPI.SunFloodChunkColumnForWorldGen));
            MethodInfo across = AccessTools.Method("Vintagestory.Server.WorldAPI:" + nameof(IWorldManagerAPI.SunFloodChunkColumnNeighboursForWorldGen));
            if (inside == null || across == null)
            {
                api.Logger.Notification("[realisticrivers] Sunlight is worked out by the game itself: its steps were not found in this game version.");
                return;
            }

            sapi = api;
            absorption = null;
            failures = 0;
            Interlocked.Increment(ref world);
            api.Event.GetWorldgenBlockAccessor(provider => generating = provider.GetBlockAccessor(false));
            api.Event.InitWorldGenerator(ReadBlocks, "standard");

            // Last, so that patches which time the step still see it start.
            harmony = new Harmony(HarmonyId);
            harmony.Patch(inside, prefix: new HarmonyMethod(typeof(FastSunlightSystem), nameof(InsidePrefix)) { priority = Priority.Last });
            harmony.Patch(across, prefix: new HarmonyMethod(typeof(FastSunlightSystem), nameof(AcrossPrefix)) { priority = Priority.Last });
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            sapi = null;
            generating = null;
            absorption = null;
        }

        /// <summary>Lights a new column from above; returns false, which skips the game's own step, when that is done.</summary>
        public static bool InsidePrefix(IWorldChunk[] chunks, int chunkX, int chunkZ)
        {
            if (!Ready(chunks))
            {
                return true;
            }

            try
            {
                int brightness = sapi.World.SunBrightness;
                int count = Math.Min((chunks[0].MapChunk.YMax / Size) + 1, chunks.Length);
                if (brightness is < 1 or > SunlightColumn.MaxLevel)
                {
                    return true;
                }

                GameLightColumn column = OwnWork().Column;
                column.Start(chunks, count, chunkX, chunkZ);
                if (!column.Fill(count, brightness))
                {
                    return true;
                }

                for (int y = count; y < chunks.Length; y++)
                {
                    chunks[y].Unpack();
                    chunks[y].Lighting.FillWithSunlight((ushort)brightness);
                }

                return false;
            }
            catch (Exception e)
            {
                Failed(e);
                return true;
            }
        }

        /// <summary>Lets light across the borders of a column, both ways; returns false, which skips the game's own step, when that is done.</summary>
        public static bool AcrossPrefix(IWorldChunk[] chunks, int chunkX, int chunkZ)
        {
            if (!Ready(chunks) || generating == null)
            {
                return true;
            }

            try
            {
                Work own = OwnWork();
                int top = chunks[0].MapChunk.YMax;
                foreach (BlockFacing side in BlockFacing.HORIZONTALS)
                {
                    IWorldChunk[] beside = own.Beside[side.Index] = ColumnAt(chunkX + side.Normali.X, chunkZ + side.Normali.Z, own.Beside[side.Index], chunks.Length, out bool whole);
                    if (!whole)
                    {
                        return true;
                    }

                    top = Math.Max(top, beside[0]?.MapChunk.YMax ?? 0);
                }

                // Every chunk above the land is in full light, on both sides of the border.
                int count = Math.Min((top / Size) + 1, chunks.Length);
                own.Column.Start(chunks, chunks.Length, chunkX, chunkZ);
                foreach (BlockFacing side in BlockFacing.HORIZONTALS)
                {
                    IWorldChunk[] beside = own.Beside[side.Index];
                    if (beside[0] == null)
                    {
                        continue;
                    }

                    own.Neighbour.Start(beside, chunks.Length, chunkX + side.Normali.X, chunkZ + side.Normali.Z);
                    for (int y = count - 1; y >= 0; y--)
                    {
                        Exchange(own, y, side);
                    }

                    if (own.Neighbour.SpreadReceived())
                    {
                        foreach (IWorldChunk chunk in beside)
                        {
                            chunk.MarkModified();
                        }
                    }

                    own.Column.SpreadReceived();
                }

                return false;
            }
            catch (Exception e)
            {
                Failed(e);
                return true;
            }
            finally
            {
                work?.Forget();
            }
        }

        /// <summary>Passes light between the two chunks that share a border, from the brighter side to the other where it is at least as bright as that after what is lost on the way.</summary>
        private static void Exchange(Work own, int chunk, BlockFacing side)
        {
            own.Column.ReadSideLight(chunk, side, own.Light);
            own.Neighbour.ReadSideLight(chunk, side.Opposite, own.LightBeside);
            for (int y = 0; y < Size; y++)
            {
                Vector256<byte> light = Vector256.Create<byte>(own.Light.AsSpan(y * Size, Size));
                Vector256<byte> beside = Vector256.Create<byte>(own.LightBeside.AsSpan(y * Size, Size));
                uint apart = ~Vector256.Equals(light, beside).ExtractMostSignificantBits();
                while (apart != 0)
                {
                    int along = System.Numerics.BitOperations.TrailingZeroCount(apart);
                    apart &= apart - 1;
                    int levelHere = light[along];
                    int levelBeside = beside[along];
                    int here = GameLightColumn.SideBlock(chunk, side, y, along);
                    int there = GameLightColumn.SideBlock(chunk, side.Opposite, y, along);
                    if (levelHere > levelBeside)
                    {
                        PassOn(own.Column, here, levelHere, own.Neighbour, there, levelBeside);
                    }
                    else
                    {
                        PassOn(own.Neighbour, there, levelBeside, own.Column, here, levelHere);
                    }
                }
            }
        }

        private static void PassOn(GameLightColumn from, int source, int level, GameLightColumn to, int target, int levelThere)
        {
            int passedOn = level - 1 - from.SideAbsorption(source);
            if (passedOn > 0 && passedOn >= levelThere)
            {
                to.Receive(target, passedOn);
            }
        }

        /// <summary>The chunks of a column that is being made; all null if it is not. <paramref name="whole"/> is false if only part of it is there.</summary>
        private static IWorldChunk[] ColumnAt(int chunkX, int chunkZ, IWorldChunk[] column, int count, out bool whole)
        {
            if (column?.Length != count)
            {
                column = new IWorldChunk[count];
            }

            int found = 0;
            for (int y = 0; y < count; y++)
            {
                column[y] = generating.GetChunk(chunkX, y, chunkZ);
                if (column[y] == null && y == 0)
                {
                    whole = true;
                    return column;
                }

                found += column[y] == null ? 0 : 1;
            }

            whole = found == count;
            return column;
        }

        private void ReadBlocks()
        {
            absorption = sapi == null ? null : LightAbsorption.Of(sapi.World.Blocks);
            if (absorption == null)
            {
                sapi?.Logger.Notification("[realisticrivers] Sunlight is worked out by the game itself: a block adds light as it passes, or air absorbs it.");
            }
        }

        private static bool Ready(IWorldChunk[] chunks)
        {
            return sapi != null && absorption != null && failures < MostFailures && chunks?.Length > 0;
        }

        private static Work OwnWork()
        {
            if (work == null || work.World != world)
            {
                work = new Work(world, sapi.World.Blocks, absorption);
            }

            return work;
        }

        private static void Failed(Exception e)
        {
            int count = Interlocked.Increment(ref failures);
            sapi?.Logger.Warning("[realisticrivers] The sunlight of a chunk column is left to the game{0}: {1}", count >= MostFailures ? ", and that of all others from now on" : "", e);
        }

        /// <summary>What one thread works with.</summary>
        private sealed class Work
        {
            public Work(int world, IList<Block> blocks, LightAbsorption absorption)
            {
                World = world;
                Column = new GameLightColumn(blocks, absorption);
                Neighbour = new GameLightColumn(blocks, absorption);
            }

            public int World { get; }

            public GameLightColumn Column { get; }

            public GameLightColumn Neighbour { get; }

            public IWorldChunk[][] Beside { get; } = new IWorldChunk[BlockFacing.HORIZONTALS.Length][];

            public byte[] Light { get; } = new byte[SunlightColumn.ChunkRows];

            public byte[] LightBeside { get; } = new byte[SunlightColumn.ChunkRows];

            /// <summary>Lets go of the chunks of the columns around, which may be unloaded before the next call.</summary>
            public void Forget()
            {
                foreach (IWorldChunk[] column in Beside)
                {
                    if (column != null)
                    {
                        Array.Clear(column);
                    }
                }
            }
        }
    }
}
