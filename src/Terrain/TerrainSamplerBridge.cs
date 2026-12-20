using System;
using System.Reflection;
using HarmonyLib;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// Makes Algernon's Terrain Sampler (a library mod) answer with the mod's own land. The sampler predicts a column's
    /// height from the game's terrain formula, which the mod's own land replaces; mods that draw far terrain from it,
    /// such as Farseer's horizon, would show hills and seas that are not there. In worlds whose chunks are filled by
    /// <see cref="OwnTerrainSystem"/>, the sampler's height calls return the height of the own land's surface instead
    /// (the water level over a lake above sea level). Worlds on the game's terrain, and worlds without the sampler, are
    /// left alone.
    /// </summary>
    public class TerrainSamplerBridge : ModSystem
    {
        public const string HarmonyId = "realisticrivers.terrainsampler";
        private const string SamplerTypeName = "AlgernonsTerrainSampler.TerrainSamplerMod";
        private const string MethodName = "GetBlockColumnHeight";

        // Read by the patched methods on the sampler's callers' threads.
        private static volatile OwnLandGround ground;
        private static ILogger logger;
        private static int failures;
        private static PropertyInfo coordinateX;
        private static PropertyInfo coordinateZ;

        private ICoreServerAPI sapi;
        private Harmony harmony;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After <see cref="OwnTerrainSystem"/> (1.01), which decides at world start whether the own land is used.</summary>
        public override double ExecuteOrder()
        {
            return 1.03;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(OnInitWorldGen, "standard");
        }

        private void OnInitWorldGen()
        {
            OwnTerrainSystem terrain = sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            RiverPlannerSystem planner = sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            if (terrain == null || !terrain.Active || planner?.Ground is not OwnLandGround own)
            {
                return;
            }

            // Q14: Algernon's Terrain Sampler is optional and not referenced; it is found by name, as Farseer finds it.
            // Q4: AlgernonsTerrainSampler.TerrainSamplerMod (public), GetBlockColumnHeight(int, int) and
            // GetBlockColumnHeight(WorldMapCoordinate), WorldMapCoordinate.X/Z; checked on sampler 1.3.0 with game 1.23.0-pre4.
            // Looked up once per world start; if any is missing, the sampler is left alone (with a log line).
            Type samplerType = AccessTools.TypeByName(SamplerTypeName);
            if (samplerType == null)
            {
                return;
            }

            MethodInfo byInts = AccessTools.Method(samplerType, MethodName, new[] { typeof(int), typeof(int) });
            MethodInfo byCoordinate = null;
            foreach (MethodInfo method in samplerType.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                ParameterInfo[] parameters = method.GetParameters();
                if (method.Name == MethodName && method.ReturnType == typeof(int) && parameters.Length == 1)
                {
                    byCoordinate = method;
                }
            }

            if (byInts == null || byInts.ReturnType != typeof(int))
            {
                sapi.Logger.Warning("[realisticrivers] Algernon's Terrain Sampler is installed but its {0}(int, int) was not found; mods that read far terrain through it will show the game's terrain, not this world's.", MethodName);
                return;
            }

            if (byCoordinate != null)
            {
                Type coordinateType = byCoordinate.GetParameters()[0].ParameterType;
                coordinateX = coordinateType.GetProperty("X");
                coordinateZ = coordinateType.GetProperty("Z");
                if (coordinateX?.PropertyType != typeof(int) || coordinateZ?.PropertyType != typeof(int))
                {
                    byCoordinate = null;
                }
            }

            logger = sapi.Logger;
            failures = 0;
            ground = own;
            try
            {
                harmony = new Harmony(HarmonyId);
                harmony.Patch(byInts, prefix: new HarmonyMethod(typeof(TerrainSamplerBridge), nameof(HeightByIntsPrefix)));
                if (byCoordinate != null)
                {
                    harmony.Patch(byCoordinate, prefix: new HarmonyMethod(typeof(TerrainSamplerBridge), nameof(HeightByCoordinatePrefix)));
                }

                sapi.Logger.Notification("[realisticrivers] Algernon's Terrain Sampler found: its column heights now come from this world's own land (for far terrain such as Farseer's).");
            }
            catch (Exception exception)
            {
                ground = null;
                sapi.Logger.Warning("[realisticrivers] Could not hook Algernon's Terrain Sampler; mods that read far terrain through it will show the game's terrain. {0}", exception);
            }
        }

        /// <summary>Prefix for the sampler's <c>GetBlockColumnHeight(int worldX, int worldZ)</c>.</summary>
        public static bool HeightByIntsPrefix(int worldX, int worldZ, ref int __result)
        {
            return !TryHeight(worldX, worldZ, ref __result);
        }

        /// <summary>Prefix for the sampler's <c>GetBlockColumnHeight(WorldMapCoordinate)</c>, which its own chat command uses.</summary>
        public static bool HeightByCoordinatePrefix(object[] __args, ref int __result)
        {
            PropertyInfo readX = coordinateX;
            PropertyInfo readZ = coordinateZ;
            if (readX == null || readZ == null || __args == null || __args.Length != 1 || __args[0] == null)
            {
                return true;
            }

            return !TryHeight((int)readX.GetValue(__args[0]), (int)readZ.GetValue(__args[0]), ref __result);
        }

        /// <summary>The surface height of the own land at a column (a lake's water level where there is one); false to let the sampler answer.</summary>
        private static bool TryHeight(int x, int z, ref int height)
        {
            OwnLandGround own = ground;
            if (own == null || x < 0 || z < 0 || x >= own.MapSizeX || z >= own.MapSizeZ)
            {
                return false;
            }

            try
            {
                height = own.At(x, z).LakeTop;
                return true;
            }
            catch (Exception exception)
            {
                // The ground is disposed when the server stops, possibly while a far-terrain thread is still sampling.
                if (System.Threading.Interlocked.Increment(ref failures) == 1)
                {
                    logger?.Warning("[realisticrivers] Reading this world's land for Algernon's Terrain Sampler failed; it answers with the game's terrain for now. {0}", exception.Message);
                }

                return false;
            }
        }

        /// <summary>
        /// For the terrain test: compares what the sampler answers (through its public method, as Farseer calls it)
        /// with the ground that was generated, at every 16th column of a square. Null when the sampler is not installed.
        /// </summary>
        /// <param name="ground">Generated ground height per column, row by row (z then x), or -1 where none was made.</param>
        public static string CompareWithGenerated(int[] ground, int side, int originX, int originZ)
        {
            // Q4: the same members Farseer 1.4.0 calls on sampler 1.3.0 (TerrainSamplerMod.Instance, GetBlockColumnHeight(int, int)).
            Type samplerType = AccessTools.TypeByName(SamplerTypeName);
            object instance = samplerType == null ? null : AccessTools.Property(samplerType, "Instance")?.GetValue(null);
            MethodInfo byInts = samplerType == null ? null : AccessTools.Method(samplerType, MethodName, new[] { typeof(int), typeof(int) });
            if (instance == null || byInts == null)
            {
                return null;
            }

            int compared = 0;
            int within2 = 0;
            long totalDifference = 0;
            for (int dz = 0; dz < side; dz += 16)
            {
                for (int dx = 0; dx < side; dx += 16)
                {
                    int made = ground[dz * side + dx];
                    if (made < 0)
                    {
                        continue;
                    }

                    int sampled = (int)byInts.Invoke(instance, new object[] { originX + dx, originZ + dz });
                    int difference = Math.Abs(sampled - made);
                    compared++;
                    totalDifference += difference;
                    if (difference <= 2)
                    {
                        within2++;
                    }
                }
            }

            string answers = TerrainSamplerBridge.ground == null ? "the game's terrain formula" : "this world's own land";
            return compared == 0
                ? $"Algernon's Terrain Sampler: answers from {answers}; no generated columns to compare."
                : $"Algernon's Terrain Sampler: answers from {answers}; at {compared} columns its height was within 2 blocks of the generated ground at {100.0 * within2 / compared:0.0}%, {totalDifference / (double)compared:0.0} blocks apart on average (rivers and shores are carved after it).";
        }

        public override void Dispose()
        {
            ground = null;
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            logger = null;
            coordinateX = null;
            coordinateZ = null;
        }
    }
}
