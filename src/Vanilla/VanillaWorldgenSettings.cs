using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// Everything vanilla world generation is configured with, read once after vanilla's own
    /// <c>GenMaps.initWorldGen</c> has run, so the planner can rebuild the same generators on its own threads.
    /// </summary>
    public sealed class VanillaWorldgenSettings
    {
        public int Seed { get; private set; }
        public int MapSizeX { get; private set; }
        public int MapSizeY { get; private set; }
        public int MapSizeZ { get; private set; }
        public int RegionSize { get; private set; }
        public int SeaLevel { get; private set; }

        public string WorldClimate { get; private set; }
        public string StartingClimate { get; private set; }
        public float TemperatureMul { get; private set; }
        public float RainMul { get; private set; }
        public int PolarEquatorDistance { get; private set; }
        public float GeologicActivity { get; private set; }
        public float Landcover { get; private set; }
        public float OceanScaleMul { get; private set; }
        public float LandformScale { get; private set; }

        /// <summary>Worlds created before 1.20.0-pre.14 keep land at the old spawn point instead of a random land area.</summary>
        public bool IsPre120World { get; private set; }

        /// <summary>A copy of vanilla's forced-land cells (around spawn) at the time the settings were read.</summary>
        public List<XZ> RequireLandAt { get; private set; }

        /// <summary>
        /// The sea from the plates, on own-terrain worlds that use it (see <see cref="Planner.WorldRiverSettings.PlateCoasts"/>),
        /// or null for the game's ocean map. Set before any <see cref="WorldgenNoiseSet"/> is made from these settings.
        /// </summary>
        public Landscape.Continents PlateOceans { get; set; }

        /// <summary>
        /// The rain that follows the land, on own-terrain worlds that use it (see <see cref="Planner.WorldRiverSettings.LandRain"/>),
        /// or null for the game's rain. Set before any <see cref="WorldgenNoiseSet"/> is made from these settings.
        /// </summary>
        public Landscape.Rainfall LandRain { get; set; }

        public LandformsWorldProperty Landforms { get; private set; }
        public GeologicProvinces Provinces { get; private set; }
        public RockStrataConfig Strata { get; private set; }
        public int DefaultRockId { get; private set; }

        public ICoreServerAPI Api { get; private set; }

        public static VanillaWorldgenSettings Read(ICoreServerAPI api)
        {
            ITreeAttribute worldConfig = api.WorldManager.SaveGame.WorldConfiguration;
            var settings = new VanillaWorldgenSettings
            {
                Api = api,
                Seed = VanillaSeed.WorldgenSeed(api),
                MapSizeX = api.WorldManager.MapSizeX,
                MapSizeY = api.WorldManager.MapSizeY,
                MapSizeZ = api.WorldManager.MapSizeZ,
                RegionSize = api.WorldManager.RegionSize,
                SeaLevel = TerraGenConfig.seaLevel,
                WorldClimate = worldConfig.GetString("worldClimate", "realistic"),
                StartingClimate = worldConfig.GetString("startingClimate", null),
                TemperatureMul = StringUtil.ToFloat(worldConfig.GetString("globalTemperature", "1"), 1f),
                RainMul = StringUtil.ToFloat(worldConfig.GetString("globalPrecipitation", "1"), 1f),
                PolarEquatorDistance = StringUtil.ToInt(worldConfig.GetString("polarEquatorDistance", "50000"), 50000),
                GeologicActivity = StringUtil.ToFloat(worldConfig.GetString("geologicActivity", null), 0.05f),
                Landcover = StringUtil.ToFloat(worldConfig.GetString("landcover", "1"), 1f),
                OceanScaleMul = StringUtil.ToFloat(worldConfig.GetString("oceanscale", "1"), 1f),
                LandformScale = StringUtil.ToFloat(worldConfig.GetString("landformScale", "1.0"), 1f),
                IsPre120World = GameVersion.IsLowerVersionThan(api.WorldManager.SaveGame.CreatedGameVersion, "1.20.0-pre.14"),
                Landforms = NoiseLandforms.landforms,
                Provinces = NoiseGeoProvince.provinces,
                DefaultRockId = GlobalConfig.GetInstance(api).defaultRockId,
            };

            GenMaps genMaps = api.ModLoader.GetModSystem<GenMaps>();
            settings.RequireLandAt = genMaps?.requireLandAt != null ? new List<XZ>(genMaps.requireLandAt) : new List<XZ>();
            if (settings.RequireLandAt.Count == 0)
            {
                // The ocean generator needs at least one forced-land cell; vanilla always has one by now.
                settings.RequireLandAt.Add(new XZ(settings.MapSizeX / TerraGenConfig.oceanMapScale / 2, settings.MapSizeZ / TerraGenConfig.oceanMapScale / 2));
            }

            settings.Strata = api.Assets.Get("worldgen/rockstrata.json").ToObject<RockStrataConfig>();
            foreach (RockStratum stratum in settings.Strata.Variants)
            {
                stratum.Init(api.World);
            }

            return settings;
        }

        /// <summary>Same horizontal noise scale vanilla GenTerra derives from the world height.</summary>
        /// <summary>The sea stands lower than the game puts it (see <see cref="Planner.WorldRiverSettings.LowSea"/>). Set before any land is made from these settings.</summary>
        public bool LowSea { get; set; }

        /// <summary>
        /// Depth of the sea, in blocks, to one unit of the ocean map. The game deepens the sea with every full 256 blocks
        /// of world height (an integer division); a low sea has the same room below it in every world, so there it
        /// keeps the depth of a 256-high one.
        /// </summary>
        public float OceanBlocksPerUnit => (LowSea ? 1 : MapSizeY / 256) * 0.33333f;

        public float NoiseScale => System.Math.Max(1f, MapSizeY / 256f);

        public bool HasVanillaData => Landforms != null && Provinces != null;
    }
}
