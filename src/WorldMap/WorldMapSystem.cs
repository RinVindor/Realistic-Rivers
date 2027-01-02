using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RealisticRivers.WorldMap
{
    /// <summary>
    /// Has the game draw its maps with <see cref="PagedMapLayer"/> and lets the world map zoom out further. Turned off by
    /// <see cref="RiversConfig.FastWorldMap"/>, and while the Fast Map mod is installed, which replaces the same layer.
    /// </summary>
    public sealed class WorldMapSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.worldmap";

        private const string FastMapModId = "fastmap";
        private const string TerrainLayer = "chunks";

        /// <summary>The furthest the game itself zooms out.</summary>
        private const float GameMinZoom = 0.25f;

        /// <summary>One step of the mouse wheel beyond that.</summary>
        private const float ZoomStep = 1.25f;

        private static float minZoom = GameMinZoom;

        private Harmony harmony;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Client;
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            RiversConfig config = api.LoadModConfig<RiversConfig>(RiversConfig.FileName) ?? new RiversConfig();
            if (!config.FastWorldMap)
            {
                return;
            }

            if (api.ModLoader.IsModEnabled(FastMapModId))
            {
                api.Logger.Notification("[realisticrivers] The Fast Map mod is installed and keeps drawing the map.");
                api.Event.LevelFinalize += () => api.ShowChatMessage(
                    "Realistic World now draws the map itself. Fast Map is still installed and has been left in charge; take it out of the Mods folder to switch. The explored map is kept.");
                return;
            }

            WorldMapManager maps = api.ModLoader.GetModSystem<WorldMapManager>();
            if (maps == null || !maps.MapLayerRegistry.TryGetValue(TerrainLayer, out Type layer) || layer != typeof(ChunkMapLayer))
            {
                api.Logger.Notification("[realisticrivers] The map is left to the game: another mod has changed its terrain layer.");
                return;
            }

            maps.MapLayerRegistry[TerrainLayer] = typeof(PagedMapLayer);
            minZoom = Math.Clamp(config.WorldMapMinZoom, 0.05f, GameMinZoom);
            harmony = new Harmony(HarmonyId);
            harmony.Patch(
                AccessTools.Method(typeof(GuiElementMap), nameof(GuiElementMap.ZoomAdd)),
                prefix: new HarmonyMethod(typeof(WorldMapSystem), nameof(ZoomPrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(GuiElementMap), nameof(GuiElementMap.RenderInteractiveElements)),
                prefix: new HarmonyMethod(typeof(WorldMapSystem), nameof(RenderPrefix)),
                finalizer: new HarmonyMethod(typeof(WorldMapSystem), nameof(RenderFinalizer)));
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
        }

        /// <summary>Zooms past the game's limit; returns false, which skips the game's own step, when it did.</summary>
        public static bool ZoomPrefix(GuiElementMap __instance, float zoomDiff, float px, float pz)
        {
            float zoom = __instance.ZoomLevel;
            bool beyond = zoomDiff < 0 ? zoom <= GameMinZoom : zoom < GameMinZoom;
            if (!beyond || zoomDiff == 0)
            {
                return true;
            }

            float next = Math.Clamp(zoomDiff < 0 ? zoom / ZoomStep : zoom * ZoomStep, minZoom, GameMinZoom);
            Cuboidd shown = __instance.CurrentBlockViewBounds;
            double wider = (shown.Width * zoom / next) - shown.Width;
            double longer = (shown.Length * zoom / next) - shown.Length;

            // The place under the mouse pointer stays where it is.
            shown.X1 -= wider * px;
            shown.X2 += wider * (1 - px);
            shown.Z1 -= longer * pz;
            shown.Z2 += longer * (1 - pz);
            __instance.ZoomLevel = next;
            __instance.EnsureMapFullyLoaded();
            return false;
        }

        /// <summary>
        /// Map icons shrink by the zoom level and would turn inside out beyond the game's limit, so while the map is rendered
        /// they see that limit. Places on the map do not depend on it.
        /// </summary>
        public static void RenderPrefix(GuiElementMap __instance, out float __state)
        {
            __state = __instance.ZoomLevel;
            __instance.ZoomLevel = Math.Max(__state, GameMinZoom);
        }

        public static void RenderFinalizer(GuiElementMap __instance, float __state)
        {
            __instance.ZoomLevel = __state;
        }
    }
}
