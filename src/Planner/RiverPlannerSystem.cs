using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Commands;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Landscape;
using RealisticRivers.Terrain;
using RealisticRivers.Testing;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Owns the river planner on the server: reads vanilla's worldgen settings once vanilla has set them up, locks
    /// the river settings into the world, and plans river tiles on demand, ahead of players where it can.
    /// </summary>
    public class RiverPlannerSystem : ModSystem
    {
        /// <summary>The world type rivers are planned in: the game's normal worlds.</summary>
        private const string StandardWorld = "standard";

        /// <summary>How often tiles around players are checked and planned ahead, in milliseconds.</summary>
        private const int PrefetchIntervalMs = 3000;

        /// <summary>Tiles within this many blocks of a player are planned ahead of chunk generation.</summary>
        private const int PrefetchReach = 3072;

        /// <summary>
        /// How far ahead of a moving player, in blocks along the way they have been going, the tile there is planned too.
        /// A tile on the far side of an edge can take 20 s or more to plan (its four neighbours first), so it is started
        /// well before the player's chunks reach it.
        /// </summary>
        private const int PrefetchLead = 6144;

        /// <summary>Blocks a player must move between checks to count as moving; more is a jump (teleport), with no way ahead.</summary>
        private const int MovedBlocks = 16;

        private const int TeleportBlocks = 2000;

        private ICoreServerAPI sapi;
        private CancellationTokenSource cancel;
        private long prefetchListener;
        private Dictionary<string, (double X, double Z)> lastSeen = new Dictionary<string, (double X, double Z)>();

        public RiversConfig Config { get; private set; }
        public VanillaWorldgenSettings Settings { get; private set; }

        /// <summary>
        /// The prediction of the game's own terrain, for diagnostics that compare against what vanilla would build and
        /// for the game's region maps. Rivers are planned on <see cref="Ground"/>, which may be something else.
        /// </summary>
        public TerrainSampler Sampler { get; private set; }

        public RockSampler Rocks { get; private set; }

        /// <summary>
        /// The world's ground (see GLOSSARY.md): the mod's own land in worlds locked with
        /// <see cref="WorldRiverSettings.OwnTerrain"/> where the game's terrain step can be replaced, otherwise the
        /// prediction of the game's terrain. Rivers are planned on it and the own-terrain filler builds from it.
        /// </summary>
        public IGround Ground { get; private set; }

        /// <summary>
        /// Predicted ground of a column after erosion, from the ground's height there. Plans tiles if needed, so call
        /// it off the main thread.
        /// </summary>
        public int ErodedSurface(int groundHeight, int blockX, int blockZ)
        {
            return ErosionShift.NewSurface(groundHeight, Tiles.CutAt(blockX, blockZ), Settings.SeaLevel);
        }
        public WorldRiverSettings World { get; private set; }

        /// <summary>The world's river water debug tint; null while the planner is off.</summary>
        public RiverTint Tint { get; private set; }

        /// <summary>Conversion of this world's river water into the game's own water, for playing on without the mod.</summary>
        public VanillaWater Vanilla { get; private set; }

        /// <summary>Planned river tiles; null while the planner is off.</summary>
        public TileCache Tiles { get; private set; }

        /// <summary>Warnings about other terrain mods and terrain that does not match the prediction.</summary>
        public CompatibilityCheck Compatibility { get; private set; }

        /// <summary>Chunk columns that generated without their planned land or rivers.</summary>
        public GenerationFailures Failures { get; private set; }

        /// <summary>Why planning is unavailable in this world, or null when it is running.</summary>
        public string UnavailableReason { get; private set; } = "the world has not been set up for generation yet";

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        /// <summary>After vanilla's worldgen systems, so their settings are in place when the planner reads them.</summary>
        public override double ExecuteOrder()
        {
            return 1.0;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            Config = LoadConfig(api);
            BackgroundWork.Threads = Config.EffectiveThreads();
            Failures = new GenerationFailures(api);
            api.Event.ServerRunPhase(EnumServerRunPhase.WorldReady, OnWorldReady);
            api.Event.InitWorldGenerator(OnInitWorldGen, StandardWorld);
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, OnRunGame);
            new RiversCommands(this, api).Register();
        }

        private static RiversConfig LoadConfig(ICoreServerAPI api)
        {
            RiversConfig config = null;
            try
            {
                config = api.LoadModConfig<RiversConfig>(RiversConfig.FileName);
            }
            catch (Exception e)
            {
                api.Logger.Error("[realisticrivers] Could not read {0}, using defaults: {1}", RiversConfig.FileName, e.Message);
            }

            config ??= new RiversConfig();
            config.Migrate();
            api.StoreModConfig(config, RiversConfig.FileName);
            return config;
        }

        /// <summary>Runs the automatic test when a test data folder asks for it (see <see cref="AutoTestConfig"/>).</summary>
        private void OnRunGame()
        {
            AutoTestConfig autoTest = null;
            try
            {
                autoTest = sapi.LoadModConfig<AutoTestConfig>(AutoTestConfig.FileName);
            }
            catch (Exception e)
            {
                sapi.Logger.Error("[realisticrivers] Could not read {0}: {1}", AutoTestConfig.FileName, e.Message);
            }

            if (autoTest == null || !autoTest.Enabled)
            {
                return;
            }

            TryStart();
            if (UnavailableReason != null)
            {
                sapi.Logger.Error("[realisticrivers] Automatic test run skipped: {0}.", UnavailableReason);
                return;
            }

            EntityPos spawn = sapi.World.DefaultSpawnPosition;
            int x = autoTest.CentreX ?? (spawn != null ? (int)spawn.X : Settings.MapSizeX / 2);
            int z = autoTest.CentreZ ?? (spawn != null ? (int)spawn.Z : Settings.MapSizeZ / 2);
            sapi.Logger.Notification("[realisticrivers] Automatic test run starting near x {0}, z {1}.", x, z);
            string[] targets = (autoTest.Target ?? "river").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            RunAutoTest(autoTest, targets.Length > 0 ? targets : new[] { "river" }, 0, x, z);
        }

        /// <summary>Runs the automatic test's targets one after another, then shuts the server down if asked.</summary>
        private void RunAutoTest(AutoTestConfig autoTest, string[] targets, int index, int x, int z)
        {
            if (string.Equals(targets[index], VanillaWaterTarget, StringComparison.OrdinalIgnoreCase))
            {
                // Converts the river water left loaded by the earlier targets, then checks none is left.
                sapi.Event.EnqueueMainThreadTask(
                    () =>
                    {
                        int changed = Vanilla.Set(true);
                        int left = Vanilla.CountRiverWater();
                        sapi.Logger.Notification("[realisticrivers] Vanilla water test: {0} river water blocks in loaded chunks turned into the game's water, {1} left.", changed, left);
                        Vanilla.Set(false);
                        NextAutoTest(autoTest, targets, index, x, z);
                    }, "realisticrivers-vanillawater");
                return;
            }

            if (string.Equals(targets[index], WorldMapTarget, StringComparison.OrdinalIgnoreCase))
            {
                EntityPos spawn = sapi.World.DefaultSpawnPosition;
                var export = new WorldMapExport(sapi, autoTest.WorldMapRadius, false,
                    message => sapi.Logger.Notification("[realisticrivers] {0}", message),
                    () => NextAutoTest(autoTest, targets, index, x, z));
                export.Start(x, z, spawn?.XYZ);
                return;
            }

            if (string.Equals(targets[index], TerrainTarget, StringComparison.OrdinalIgnoreCase))
            {
                var terrainRun = new TerrainTestRun(this, sapi, autoTest.RadiusChunks,
                    message => sapi.Logger.Notification("[realisticrivers] {0}", message),
                    () => NextAutoTest(autoTest, targets, index, x, z));
                terrainRun.Start(x, z);
                return;
            }

            if (string.Equals(targets[index], PlantsTarget, StringComparison.OrdinalIgnoreCase))
            {
                var plantRun = new PlantTestRun(this, sapi, autoTest.RadiusChunks,
                    message => sapi.Logger.Notification("[realisticrivers] {0}", message),
                    () => NextAutoTest(autoTest, targets, index, x, z));
                plantRun.Start(x, z);
                return;
            }

            var run = new RiverTestRun(this, sapi, autoTest.RadiusChunks, autoTest.MinRiverWidth,
                message => sapi.Logger.Notification("[realisticrivers] {0}", message),
                () => NextAutoTest(autoTest, targets, index, x, z));
            run.DeltaSearchTiles = autoTest.DeltaSearchTiles;
            run.Start(x, z, targets[index]);
        }

        /// <summary>Automatic test target that checks the land itself (see <see cref="TerrainTestRun"/>).</summary>
        public const string TerrainTarget = "terrain";

        /// <summary>Automatic test target that counts what grows (see <see cref="PlantTestRun"/>).</summary>
        public const string PlantsTarget = "plants";

        /// <summary>Automatic test target that maps the land already generated (see <see cref="WorldMapExport"/>).</summary>
        public const string WorldMapTarget = "worldmap";

        /// <summary>Automatic test target that turns loaded river water into the game's water (see <see cref="VanillaWater"/>).</summary>
        public const string VanillaWaterTarget = "vanillawater";

        private void NextAutoTest(AutoTestConfig autoTest, string[] targets, int index, int x, int z)
        {
            if (index + 1 < targets.Length)
            {
                RunAutoTest(autoTest, targets, index + 1, x, z);
            }
            else if (autoTest.ShutDownWhenDone)
            {
                sapi.Logger.Notification("[realisticrivers] Automatic test run finished; shutting down.");
                sapi.Server.ShutDown();
            }
        }

        /// <summary>
        /// The last moment before any land is made, with the save loaded and every mod started: refuses a world whose new
        /// land would not match the land already there.
        /// </summary>
        private void OnWorldReady()
        {
            if (sapi.WorldManager.SaveGame.WorldType != StandardWorld)
            {
                return;
            }

            string problem = MismatchReason();
            if (problem != null)
            {
                Refuse(problem);
            }

            // The world generators start next, and the game's own read the sea level as they do.
            PrepareWorld();
            LowSea.Apply(sapi, prepared);
        }

        private void OnInitWorldGen()
        {
            // Once more: another mod may have taken the game's terrain step out while the world generators started.
            string problem = Config.OpenMismatchedWorlds ? null : MismatchReason();
            if (problem != null)
            {
                Refuse(problem);
                return;
            }

            TryStart();
        }

        /// <summary>Why land made now would not match the land already in this world, or null when it would.</summary>
        private string MismatchReason()
        {
            WorldRiverSettings stored = Store(sapi).Load(out WorldSettingsStore.State state, out _);
            switch (state)
            {
                case WorldSettingsStore.State.Newer:
                    return $"it was last played with a newer version of Realistic World (world settings version {stored.Version}; this version knows up to {WorldRiverSettings.CurrentVersion}). Install that version or a later one";
                case WorldSettingsStore.State.Unreadable:
                    return "its stored river settings are damaged. Restore a backup of the world";
            }

            if (stored != null && stored.OwnTerrain && OwnTerrainSystem.TerrainStepIndex(sapi, out _) < 0)
            {
                return "its land is made by Realistic World in place of the game's terrain generator, which was not found. Another mod probably replaces it; remove that mod";
            }

            return null;
        }

        /// <summary>
        /// Stops the server before it makes land that does not match the world's, unless the owner chose to open it anyway
        /// (<see cref="RiversConfig.OpenMismatchedWorlds"/>).
        /// </summary>
        private void Refuse(string problem)
        {
            if (Config.OpenMismatchedWorlds)
            {
                sapi.Logger.Warning("[realisticrivers] Opening this world although {0}: {1} is on, so new land may not match the land already there.", problem, nameof(RiversConfig.OpenMismatchedWorlds));
                return;
            }

            // Errors are shown on the single player loading screen, which is all a player sees of a server that stops here.
            UnavailableReason = problem;
            sapi.Logger.Error("[realisticrivers] This world was not opened, to protect its land: {0}. Nothing in it was changed. To open it anyway and accept land that does not match, set {1} to true in ModConfig/{2}.", problem, nameof(RiversConfig.OpenMismatchedWorlds), RiversConfig.FileName);
            sapi.Server.ShutDown();
        }

        private static WorldSettingsStore Store(ICoreServerAPI api)
        {
            ISaveGame save = api.WorldManager.SaveGame;
            return new WorldSettingsStore(save.GetData, save.StoreData);
        }

        /// <summary>
        /// Starts the planner if vanilla's worldgen data is ready. Commands call this again in case another mod made
        /// vanilla set up its data after this system's start-up handler ran.
        /// </summary>
        public void TryStart()
        {
            if (Sampler != null)
            {
                return;
            }

            if (sapi.WorldManager.SaveGame.WorldType != StandardWorld)
            {
                UnavailableReason = "rivers are only planned in standard worlds";
                return;
            }

            Settings = VanillaWorldgenSettings.Read(sapi);
            if (!Settings.HasVanillaData)
            {
                UnavailableReason = "vanilla terrain generation is not loaded (another mod may replace it)";
                sapi.Logger.Warning("[realisticrivers] Vanilla landform or geologic province data is missing; the river planner is off.");
                return;
            }

            if (prepared == null || (prepared.OwnTerrain && !TerrainStepFound))
            {
                // Another mod took the game's terrain step out since the settings were read.
                PrepareWorld();
            }

            World = prepared;
            bool newlyLocked = unlocked;
            if (unlocked)
            {
                Store(sapi).Lock(World);
                unlocked = false;
            }

            Settings.LowSea = World.OwnTerrain && World.LowSea;
            sapi.Logger.Notification("[realisticrivers] {0} river settings for this world: {1}.", newlyLocked ? "Locked in" : "Loaded", World);

            Tint = new RiverTint(sapi, Config.DebugTintRivers);
            Vanilla = new VanillaWater(sapi);
            UsePlateOceans();
            Sampler = new TerrainSampler(Settings);
            Rocks = new RockSampler(Sampler);
            Ground = ChooseGround();
            Compatibility = new CompatibilityCheck(sapi, Ground);
            cancel = new CancellationTokenSource();
            Tiles = new TileCache(Ground, World, Settings.Seed, Config.EffectiveThreads(), Config.TileCacheSize, cancel.Token);
            UnavailableReason = null;
            prefetchListener = sapi.Event.RegisterGameTickListener(OnPrefetchTick, PrefetchIntervalMs);
        }

        /// <summary>The world's settings as read before its generators started, and whether they are not in the save yet.</summary>
        private WorldRiverSettings prepared;

        private bool unlocked;

        private bool TerrainStepFound => OwnTerrainSystem.TerrainStepIndex(sapi, out _) >= 0;

        private void PrepareWorld()
        {
            prepared = LoadOrMakeWorld(sapi, Config, out unlocked);
        }

        /// <summary>The river settings stored in the save, or new ones from the mod config, to be stored once the planner starts, if the save has none.</summary>
        private static WorldRiverSettings LoadOrMakeWorld(ICoreServerAPI api, RiversConfig config, out bool isNew)
        {
            WorldSettingsStore store = Store(api);
            WorldRiverSettings settings = store.Load(out WorldSettingsStore.State state, out bool fromBackup);
            isNew = settings == null;
            if (settings != null)
            {
                if (fromBackup)
                {
                    api.Logger.Warning("[realisticrivers] The world's stored river settings could not be read; its second copy is used and put back in their place.");
                }

                store.Repair();
                WorldRiverSettings.Migrate(settings);
                return settings;
            }

            settings = WorldRiverSettings.FromConfig(config);
            WorldCreationChoices.Apply(settings, code => api.WorldManager.SaveGame.WorldConfiguration.GetString(code));
            settings.Validate();
            if (settings.OwnTerrain && state == WorldSettingsStore.State.None)
            {
                // The world's land is the game's from here on, whatever the mod config says: a world explored before the
                // mod came has the game's terrain already, and one whose terrain step is missing is getting it now.
                bool explored = !api.WorldManager.SaveGame.IsNew;
                if (explored || OwnTerrainSystem.TerrainStepIndex(api, out _) < 0)
                {
                    settings.OwnTerrain = false;
                    api.Logger.Warning("[realisticrivers] The mod's own land was asked for, but {0}, so this world keeps the game's terrain.", explored ? "this world was started without it" : "the game's terrain step was not found (another mod may replace it)");
                }
            }

            return settings;
        }

        /// <summary>Whether this world is built on the mod's own land: locked with it, and the game's terrain step is there to replace.</summary>
        private bool OnOwnLand => World.OwnTerrain && TerrainStepFound;

        /// <summary>
        /// On own-land worlds locked with <see cref="WorldRiverSettings.PlateCoasts"/>, the sea comes from the plates: the
        /// planner's copies of the region maps read it, and it replaces the game's ocean generator, so the regions the
        /// game makes from now on (which the terrain filler and the game's later steps read) have the same sea. This runs
        /// while the world generators start, before any region is made.
        /// </summary>
        private void UsePlateOceans()
        {
            if (!World.PlateCoasts || !OnOwnLand)
            {
                return;
            }

            var forced = new List<(int X, int Z)>();
            foreach (XZ cell in Settings.RequireLandAt)
            {
                forced.Add((cell.X, cell.Z));
            }

            var plates = new Plates(Settings.Seed, Settings.LandformScale, World.RegionalLand);
            Settings.PlateOceans = new Continents(plates, Settings.Seed, Settings.Landcover, Settings.OceanScaleMul, forced, World.DeepWater, World.InlandUplands);
            GenMaps maps = sapi.ModLoader.GetModSystem<GenMaps>();
            if (maps != null)
            {
                maps.oceanGen = new PlateOceanLayer(Settings.Seed + 1873, Settings.PlateOceans);
            }
            else
            {
                sapi.Logger.Warning("[realisticrivers] The game's map generator was not found; the game's own ocean map will not match the coasts of the plates.");
            }

            if (World.LandRain)
            {
                UseLandRain(plates, maps);
            }
        }

        /// <summary>
        /// Makes rain follow the land (see <see cref="WorldRiverSettings.LandRain"/>): the planner's copies of the climate map
        /// read it, and the game's climate generator is wrapped so the regions the game makes from now on carry it too.
        /// </summary>
        private void UseLandRain(Plates plates, GenMaps maps)
        {
            if (maps?.climateGen == null)
            {
                sapi.Logger.Warning("[realisticrivers] The game's climate map generator was not found; rain stays the game's own.");
                return;
            }

            Settings.LandRain = new Rainfall(plates, Settings.PlateOceans, Settings.Seed, Settings.Landcover, Settings.RainMul, World.TallLand && World.GentleHeights && World.BoldRanges);
            maps.climateGen = new LandRainLayer(Settings.Seed + 1, maps.climateGen, Settings.LandRain);
        }

        /// <summary>
        /// The mod's own land for worlds locked with it, if the game's terrain step is there for the filler to replace;
        /// otherwise the prediction of the game's terrain. An own-terrain world that falls back keeps its land unlowered:
        /// the chunk passes there do not apply erosion, so the plan must not assume it.
        /// </summary>
        private IGround ChooseGround()
        {
            if (!OnOwnLand)
            {
                return new VanillaGround(Sampler, erodible: !World.OwnTerrain);
            }

            LandOptions options = World.LandOptions(Settings.PlateOceans != null, Settings.LandRain != null, Settings.GeologicActivity);
            var land = new SimulatedLand(Settings, options);
            land.World.Store = LandCache.For(sapi, Config.LandCacheLimitMB, Settings.Seed, Settings.LandformScale, options);
            UsePlainsClimate(land);
            UseVolcanicHeat(land);
            return new OwnLandGround(Sampler, land, World.WavyCoasts, Config.EffectiveThreads(), World.RaisedLakes && World.WholeLakes);
        }

        /// <summary>
        /// Gives the plains the climate the world is set to (see <see cref="WorldRiverSettings.PlainsClimate"/>) in the
        /// regions the game makes from now on. The planner's own copies of the climate map stay at sea level: rivers are
        /// sized by the region's rain, and the land is shaped by it.
        /// </summary>
        private void UsePlainsClimate(SimulatedLand land)
        {
            if (!World.PlainsClimate)
            {
                return;
            }

            GenMaps maps = sapi.ModLoader.GetModSystem<GenMaps>();
            if (maps?.climateGen == null)
            {
                sapi.Logger.Warning("[realisticrivers] The game's climate map generator was not found; plains above the sea will be colder than the world is set to.");
                return;
            }

            maps.climateGen = new PlainsClimateLayer(Settings.Seed + 2313, maps.climateGen, land.ClimateLift);
        }

        /// <summary>
        /// On land with volcanoes, wraps the game's climate generator so the regions the game makes from now on have
        /// their geologic activity raised around the volcanoes (see <see cref="VolcanicHeatLayer"/>): the game's hot springs
        /// and cave lava gather there. Runs while the world generators start, before any region is made.
        /// </summary>
        private void UseVolcanicHeat(SimulatedLand land)
        {
            if (land.Volcanoes == null)
            {
                return;
            }

            GenMaps maps = sapi.ModLoader.GetModSystem<GenMaps>();
            if (maps?.climateGen == null)
            {
                sapi.Logger.Warning("[realisticrivers] The game's climate map generator was not found; hot springs will not gather at volcanoes.");
                return;
            }

            if (maps.climateGen is not VolcanicHeatLayer)
            {
                maps.climateGen = new VolcanicHeatLayer(Settings.Seed + 2311, maps.climateGen, land.Volcanoes, World.VolcanoLavaCore, World.VolcanoVentLava);
            }
        }

        /// <summary>Plans the tiles around online players before their chunks are generated, so chunk generation rarely waits.</summary>
        private void OnPrefetchTick(float deltaSeconds)
        {
            if (Tiles == null || !World.CarveRivers || !Config.PlanAheadOfPlayers)
            {
                return;
            }

            var seen = new Dictionary<string, (double X, double Z)>();
            foreach (IPlayer player in sapi.World.AllOnlinePlayers)
            {
                EntityPos pos = player.Entity?.Pos;
                if (pos == null)
                {
                    continue;
                }

                int x = (int)pos.X;
                int z = (int)pos.Z;
                Tiles.Prefetch(Tiles.TileXOf(x), Tiles.TileXOf(z));
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int tileX = Tiles.TileXOf(x + dx * PrefetchReach);
                        int tileZ = Tiles.TileXOf(z + dz * PrefetchReach);
                        Tiles.Prefetch(tileX, tileZ);
                    }
                }

                // The tile ahead of the way the player is going, after the ones around them (plans start in this order).
                if (lastSeen.TryGetValue(player.PlayerUID, out (double X, double Z) before))
                {
                    double moveX = pos.X - before.X;
                    double moveZ = pos.Z - before.Z;
                    double moved = Math.Sqrt(moveX * moveX + moveZ * moveZ);
                    if (moved >= MovedBlocks && moved <= TeleportBlocks)
                    {
                        Tiles.Prefetch(Tiles.TileXOf((int)(pos.X + moveX / moved * PrefetchLead)), Tiles.TileXOf((int)(pos.Z + moveZ / moved * PrefetchLead)));
                    }
                }

                seen[player.PlayerUID] = (pos.X, pos.Z);
            }

            lastSeen = seen;
        }

        /// <summary>Runs planner work off the main thread and hands the result back on the main thread.</summary>
        public void RunInBackground(Func<string> work, Action<string> onDone)
        {
            Task.Run(() =>
            {
                string message;
                try
                {
                    message = work();
                }
                catch (Exception e)
                {
                    sapi.Logger.Error("[realisticrivers] Planner task failed: {0}", e);
                    message = "Failed: " + e.GetBaseException().Message;
                }

                sapi.Event.EnqueueMainThreadTask(() => onDone(message), "realisticrivers-report");
            });
        }

        public override void Dispose()
        {
            if (sapi != null && prefetchListener != 0)
            {
                sapi.Event.UnregisterGameTickListener(prefetchListener);
            }

            Failures?.Stop();
            cancel?.Cancel();
            cancel = null;
            Compatibility = null;
            (Ground as IDisposable)?.Dispose();
            Ground = null;
        }
    }
}
