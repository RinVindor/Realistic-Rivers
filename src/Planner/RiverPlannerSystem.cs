using System;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Commands;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Testing;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Owns the river planner on the server: reads vanilla's worldgen settings once vanilla has set them up, locks
    /// the river settings into the world, and plans river tiles on demand, ahead of players where it can.
    /// </summary>
    public class RiverPlannerSystem : ModSystem
    {
        /// <summary>How often tiles around players are checked and planned ahead, in milliseconds.</summary>
        private const int PrefetchIntervalMs = 3000;

        /// <summary>Tiles within this many blocks of a player are planned ahead of chunk generation.</summary>
        private const int PrefetchReach = 2048;

        private ICoreServerAPI sapi;
        private CancellationTokenSource cancel;
        private long prefetchListener;

        public RiversConfig Config { get; private set; }
        public VanillaWorldgenSettings Settings { get; private set; }
        public TerrainSampler Sampler { get; private set; }
        public RockSampler Rocks { get; private set; }

        /// <summary>
        /// Predicted ground of a column after erosion, from vanilla's predicted height. Plans tiles if needed, so call
        /// it off the main thread.
        /// </summary>
        public int ErodedSurface(int vanillaSurfaceY, int blockX, int blockZ)
        {
            return ErosionShift.NewSurface(vanillaSurfaceY, Tiles.CutAt(blockX, blockZ), Settings.SeaLevel);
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
            api.Event.InitWorldGenerator(OnInitWorldGen, "standard");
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

            if (string.Equals(targets[index], TerrainTarget, StringComparison.OrdinalIgnoreCase))
            {
                var terrainRun = new TerrainTestRun(this, sapi, autoTest.RadiusChunks,
                    message => sapi.Logger.Notification("[realisticrivers] {0}", message),
                    () => NextAutoTest(autoTest, targets, index, x, z));
                terrainRun.Start(x, z);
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

        private void OnInitWorldGen()
        {
            TryStart();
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

            if (sapi.WorldManager.SaveGame.WorldType != "standard")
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

            World = WorldRiverSettings.LoadOrLock(sapi, Config, out bool newlyLocked);
            sapi.Logger.Notification("[realisticrivers] {0} river settings for this world: {1}.", newlyLocked ? "Locked in" : "Loaded", World);

            Tint = new RiverTint(sapi, Config.DebugTintRivers);
            Vanilla = new VanillaWater(sapi);
            Sampler = new TerrainSampler(Settings);
            Rocks = new RockSampler(Sampler);
            Compatibility = new CompatibilityCheck(sapi, Sampler);
            cancel = new CancellationTokenSource();
            Tiles = new TileCache(Sampler, World, Config.EffectiveThreads(), Config.TileCacheSize, cancel.Token);
            UnavailableReason = null;
            prefetchListener = sapi.Event.RegisterGameTickListener(OnPrefetchTick, PrefetchIntervalMs);
        }

        /// <summary>Plans the tiles around online players before their chunks are generated, so chunk generation rarely waits.</summary>
        private void OnPrefetchTick(float deltaSeconds)
        {
            if (Tiles == null || !World.CarveRivers || !Config.PlanAheadOfPlayers)
            {
                return;
            }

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
            }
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

            cancel?.Cancel();
            cancel = null;
            Compatibility?.Dispose();
            Compatibility = null;
        }
    }
}
