using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Keeps the game's own trees and shrubs off open beaches and barrier islands, in worlds locked with
    /// <see cref="WorldRiverSettings.BareBeaches"/>. The game picks spots for them by the rain height map and passes over
    /// spots where it is 0, so its tree and shrub steps are given a copy with the beaches at 0. Shells, driftwood and other
    /// small plants come from another step and stay.
    /// </summary>
    /// <remarks>
    /// The game's own hook for this (IBlockPatchModifier) is no use here: trees ask it only in chunks marked for it, and
    /// 1.22.7 then plants the small plants of such a chunk only where they are forbidden.
    /// </remarks>
    public class BeachTreeSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.beachtrees";

        private const int ChunkSize = 32;

        /// <summary>The column the game reads the whole chunk's rain at, from its height; it keeps its height.</summary>
        private const int RainColumn = 528;

        /// <summary>Highest beach or barrier crest looked for, in blocks above the sea.</summary>
        private const int HighestBeach = 12;

        private static BeachTreeSystem active;

        private ICoreServerAPI sapi;
        private RiverPlannerSystem planner;
        private Harmony harmony;
        private Beaches latest;
        private int failuresLogged;
        private long columnsKeptClear;

        /// <summary>Beach columns kept clear of trees and shrubs since the server started, for the test run.</summary>
        public long ColumnsKeptClear => Interlocked.Read(ref columnsKeptClear);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            planner = api.ModLoader.GetModSystem<RiverPlannerSystem>();

            // GenVegetationAndPatches.genTrees(int, int), genShrubs(int, int) and heightmap (all private), 1.22.7 + 1.23.0-pre4.
            Type vegetation = typeof(GenVegetationAndPatches);
            MethodInfo trees = AccessTools.Method(vegetation, "genTrees", new[] { typeof(int), typeof(int) });
            MethodInfo shrubs = AccessTools.Method(vegetation, "genShrubs", new[] { typeof(int), typeof(int) });
            if (trees == null || shrubs == null || AccessTools.Field(vegetation, "heightmap")?.FieldType != typeof(ushort[]))
            {
                api.Logger.Warning("[realisticrivers] The game's tree step was not found in this game version; trees may grow on beaches.");
                return;
            }

            active = this;
            harmony = new Harmony(HarmonyId);
            var before = new HarmonyMethod(typeof(BeachTreeSystem), nameof(HideBeaches));
            var after = new HarmonyMethod(typeof(BeachTreeSystem), nameof(PutBack));
            harmony.Patch(trees, prefix: before, finalizer: after);
            harmony.Patch(shrubs, prefix: before, finalizer: after);
        }

        /// <summary>Before the game's tree or shrub step: swaps in heights without the beaches.</summary>
        public static void HideBeaches(int chunkX, int chunkZ, ref ushort[] ___heightmap, out ushort[] __state)
        {
            __state = ___heightmap;
            ushort[] masked = active?.WithoutBeaches(___heightmap, chunkX, chunkZ);
            if (masked != null)
            {
                ___heightmap = masked;
            }
        }

        /// <summary>After it, whether or not it failed: the chunk's own heights again.</summary>
        public static void PutBack(ref ushort[] ___heightmap, ushort[] __state)
        {
            ___heightmap = __state;
        }

        /// <summary>A copy of a chunk column's heights with its beach columns at 0, or null where it has none.</summary>
        private ushort[] WithoutBeaches(ushort[] heights, int chunkX, int chunkZ)
        {
            try
            {
                if (heights == null || planner?.World?.BareBeaches != true || planner.Ground is not OwnLandGround ground || ground.Land.Shores == null)
                {
                    return null;
                }

                // The shrub step and the tree step right after it ask for the same chunk; heights may have changed between them.
                Beaches beaches = latest;
                if (beaches == null || beaches.ChunkX != chunkX || beaches.ChunkZ != chunkZ)
                {
                    beaches = FindBeaches(ground, heights, chunkX, chunkZ);
                    latest = beaches;
                    Interlocked.Add(ref columnsKeptClear, beaches.Columns.Count);
                }

                if (beaches.Columns.Count == 0)
                {
                    return null;
                }

                var masked = (ushort[])heights.Clone();
                foreach (int column in beaches.Columns)
                {
                    masked[column] = 0;
                }

                return masked;
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failuresLogged) <= 3)
                {
                    sapi.Logger.Error("[realisticrivers] Keeping trees off the beaches of chunk {0}, {1} failed; the game's trees may grow there: {2}", chunkX, chunkZ, e.GetBaseException());
                }

                return null;
            }
        }

        private Beaches FindBeaches(OwnLandGround ground, ushort[] heights, int chunkX, int chunkZ)
        {
            var found = new Beaches(chunkX, chunkZ);
            int baseX = chunkX * ChunkSize;
            int baseZ = chunkZ * ChunkSize;
            if (!ground.Land.Shores.StrandAt(baseX + ChunkSize / 2, baseZ + ChunkSize / 2).Found)
            {
                return found;
            }

            int seaLevel = sapi.World.SeaLevel;
            for (int i = 0; i < heights.Length; i++)
            {
                if (i == RainColumn || heights[i] < seaLevel - 1 || heights[i] > seaLevel + HighestBeach)
                {
                    continue;
                }

                Shores.Feature feature = ground.ShoreAt(baseX + i % ChunkSize, baseZ + i / ChunkSize).Feature;
                if (feature == Shores.Feature.Beach || feature == Shores.Feature.Barrier)
                {
                    found.Columns.Add(i);
                }
            }

            return found;
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (active == this)
            {
                active = null;
            }
        }

        /// <summary>The beach and barrier columns of one chunk column, as z * 32 + x.</summary>
        private sealed class Beaches
        {
            public Beaches(int chunkX, int chunkZ)
            {
                ChunkX = chunkX;
                ChunkZ = chunkZ;
            }

            public int ChunkX { get; }

            public int ChunkZ { get; }

            public List<int> Columns { get; } = new List<int>();
        }
    }
}
