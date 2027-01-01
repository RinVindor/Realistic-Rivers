using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// On the mod's own land, snow builds up and melts by the temperature at each height (<see cref="SnowByHeight"/>)
    /// instead of by a blend of sea level and the top of the world. Weather only: no land changes, so it works in every
    /// world on the mod's own land, and what the game saves keeps its shape.
    /// </summary>
    public sealed class SnowByHeightSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.snow";

        /// <summary>Most blocks between the heights the weather is read at; between them temperature and rain are blended.</summary>
        private const int SampleHeight = 48;

        /// <summary>Heights the snow itself is worked out for in each of those steps: at most 16 blocks, or 2.5 °C, apart.</summary>
        private const int LayersPerSample = 3;

        /// <summary>The corners of a region the game works snow out for, along each side.</summary>
        private const int Corners = 2;

        private const int Floor = Corners * Corners;

        private static SnowByHeightSystem active;

        private ICoreServerAPI sapi;
        private OwnTerrainSystem terrain;
        private Harmony harmony;
        private WeatherSystemServer weather;
        private bool failed;

        /// <summary>The weather already read for the hours the game keeps; each goes when the game drops its hour.</summary>
        private readonly ConditionalWeakTable<SnowAccumSnapshot, Sky[]> skies = new ConditionalWeakTable<SnowAccumSnapshot, Sky[]>();

        private readonly record struct Sky(float Temperature, float Rain);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;

            // Q14: the game offers no hook between its weather and its snow. Q4: WeatherSimulationSnowAccum.GetSnowUpdate is
            // private; it and SnowAccumSnapshot checked on 1.22.7 and 1.23.0-pre5. Looked up once; missing = the game's snow.
            MethodInfo update = AccessTools.DeclaredMethod(typeof(WeatherSimulationSnowAccum), "GetSnowUpdate", new[] { typeof(WeatherSimulationRegion), typeof(IServerMapChunk), typeof(Vec2i), typeof(IWorldChunk[]) });
            MethodInfo read = AccessTools.DeclaredMethod(typeof(SnowAccumSnapshot), nameof(SnowAccumSnapshot.GetAvgSnowAccumByRegionCorner));
            if (update == null || update.ReturnType != typeof(UpdateSnowLayerChunk) || read == null)
            {
                api.Logger.Notification("[realisticrivers] Snow is left to the game: its snow update was not found in this game version.");
                return;
            }

            active = this;
            harmony = new Harmony(HarmonyId);
            harmony.Patch(read, prefix: new HarmonyMethod(typeof(SnowByHeightSystem), nameof(ReadPrefix)));
            harmony.Patch(update, prefix: new HarmonyMethod(typeof(SnowByHeightSystem), nameof(UpdatePrefix)));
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

        /// <summary>The game reads snow at a share of the height, which is the layer's number only when there are two.</summary>
        public static void ReadPrefix(SnowAccumSnapshot __instance, ref float y)
        {
            int layers = __instance.SnowAccumulationByRegionCorner.Height;
            if (layers > Corners)
            {
                y *= layers - 1;
            }
        }

        /// <summary>Takes the place of the game's method on the mod's own land.</summary>
        public static bool UpdatePrefix(WeatherSimulationSnowAccum __instance, WeatherSimulationRegion simregion, IServerMapChunk mc, Vec2i chunkPos, IWorldChunk[] chunksCol, ref UpdateSnowLayerChunk __result)
        {
            SnowByHeightSystem system = active;
            if (system == null || system.failed || !system.OnOwnLand)
            {
                return true;
            }

            try
            {
                __result = system.Update(__instance, simregion, mc, chunkPos, chunksCol);
                return false;
            }
            catch (Exception e)
            {
                system.failed = true;
                system.sapi.Logger.Warning("[realisticrivers] Snow is left to the game from now on: working it out by height failed. {0}", e);
                return true;
            }
        }

        private bool OnOwnLand
        {
            get
            {
                terrain ??= sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
                return terrain?.Land != null;
            }
        }

        /// <summary>The game's GetSnowUpdate, with the snow summed at many heights instead of two. Runs on the game's snow and chunk threads.</summary>
        private UpdateSnowLayerChunk Update(WeatherSimulationSnowAccum game, WeatherSimulationRegion region, IServerMapChunk mapChunk, Vec2i chunkPos, IWorldChunk[] chunks)
        {
            double before = mapChunk.GetModdata("lastSnowAccumUpdateTotalHours", 0.0);
            SnowAccumSnapshot sum = Sum(region, before, out double until);
            if (sum == null)
            {
                return null;
            }

            IGameCalendar calendar = sapi.World.Calendar;
            UpdateSnowLayerChunk update = game.UpdateSnowLayer(sum, until - before >= calendar.DaysPerYear * calendar.HoursPerDay, mapChunk, chunkPos, chunks);
            if (update != null)
            {
                update.LastSnowAccumUpdateTotalHours = until;
                update.Coords = chunkPos.Copy();
            }

            return update;
        }

        /// <summary>The snow of every hour the game has kept since a time, or null if there is none.</summary>
        private SnowAccumSnapshot Sum(WeatherSimulationRegion region, double since, out double until)
        {
            until = since;
            var hours = new List<SnowAccumSnapshot>();
            lock (WeatherSimulationRegion.snowAccumSnapshotLock)
            {
                // Oldest first.
                foreach (SnowAccumSnapshot hour in region.SnowAccumSnapshots)
                {
                    if (hour != null && until < hour.TotalHours)
                    {
                        hours.Add(hour);
                        until = hour.TotalHours;
                    }
                }
            }

            if (hours.Count == 0)
            {
                return null;
            }

            int room = sapi.WorldManager.MapSizeY - sapi.World.SeaLevel;
            int spans = Math.Max(1, (room + SampleHeight - 1) / SampleHeight);
            float deepest = (weather ??= sapi.ModLoader.GetModSystem<WeatherSystemServer>()).GeneralConfig.SnowLayerBlocks.Count + 0.6f;
            var map = new FloatDataMap3D(Corners, spans * LayersPerSample + 1, Corners);
            foreach (SnowAccumSnapshot hour in hours)
            {
                if (!skies.TryGetValue(hour, out Sky[] sky))
                {
                    sky = Read(region, hour.TotalHours, room, spans);
                    if (sky == null)
                    {
                        return null;
                    }

                    skies.AddOrUpdate(hour, sky);
                }

                Add(sky, map.Data, spans, deepest);
            }

            return new SnowAccumSnapshot { SnowAccumulationByRegionCorner = map };
        }

        /// <summary>The weather of an hour at each corner of a region, from sea level to the top of the world; null while the region is not loaded.</summary>
        private Sky[] Read(WeatherSimulationRegion region, double hour, int room, int spans)
        {
            // As the game reads it: in the middle of the hour, at the region's outermost blocks.
            int size = sapi.WorldManager.RegionSize;
            int top = sapi.WorldManager.MapSizeY - 1;
            double days = (hour + 0.5) / sapi.World.Calendar.HoursPerDay;
            var sky = new Sky[(spans + 1) * Floor];
            var pos = new BlockPos(0);
            for (int i = 0; i < sky.Length; i++)
            {
                int corner = i % Floor;
                int y = Math.Min(top, sapi.World.SeaLevel + i / Floor * room / spans);
                pos.Set(region.regionX * size + corner % Corners * (size - 1), y, region.regionZ * size + corner / Corners * (size - 1));
                ClimateCondition climate = sapi.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDate_TemperatureRainfallOnly, days);
                if (climate == null)
                {
                    return null;
                }

                sky[i] = new Sky(climate.Temperature, climate.Rainfall);
            }

            return sky;
        }

        private static void Add(Sky[] sky, float[] sum, int spans, float deepest)
        {
            for (int at = 0; at < sum.Length; at++)
            {
                int layer = at / Floor;
                int span = Math.Min(layer / LayersPerSample, spans - 1);
                float up = (float)(layer - span * LayersPerSample) / LayersPerSample;
                Sky below = sky[span * Floor + at % Floor];
                Sky above = sky[(span + 1) * Floor + at % Floor];
                float fallen = SnowByHeight.Fallen(GameMath.Lerp(below.Temperature, above.Temperature, up), GameMath.Lerp(below.Rain, above.Rain, up));
                sum[at] = Math.Clamp(sum[at] + fallen, -deepest, deepest);
            }
        }
    }
}
