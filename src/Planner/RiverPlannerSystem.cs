using System;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Commands;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Owns the river planner on the server: reads vanilla's worldgen settings once vanilla has set them up, then
    /// loads or builds the whole-world basin map in the background.
    /// </summary>
    public class RiverPlannerSystem : ModSystem
    {
        /// <summary>Savegame data key of the stored basin map.</summary>
        public const string BasinMapSaveKey = "realisticrivers:basinmap";

        private ICoreServerAPI sapi;
        private CancellationTokenSource cancel;
        private Task<BasinMap> basinTask;

        public RiversConfig Config { get; private set; }
        public VanillaWorldgenSettings Settings { get; private set; }
        public TerrainSampler Sampler { get; private set; }
        public RockSampler Rocks { get; private set; }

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

            Sampler = new TerrainSampler(Settings);
            Rocks = new RockSampler(Sampler);
            UnavailableReason = null;
            StartBasinMap();
        }

        private void StartBasinMap()
        {
            cancel?.Cancel();
            cancel = new CancellationTokenSource();
            int cellSize = BasinMap.ChooseCellSize(Settings.MapSizeX, Settings.MapSizeZ, Config.BasinMapMaxCells);
            string key = BasinMap.KeyFor(Settings, cellSize);

            BasinMap saved = null;
            try
            {
                saved = BasinMap.Deserialize(sapi.WorldManager.SaveGame.GetData(BasinMapSaveKey), key);
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[realisticrivers] Saved basin map could not be read and will be rebuilt: {0}", e.Message);
            }

            if (saved != null)
            {
                sapi.Logger.Notification("[realisticrivers] Loaded the saved basin map ({0} x {1} cells of {2} blocks).", saved.Grid.Width, saved.Grid.Height, cellSize);
                basinTask = Task.FromResult(saved);
                return;
            }

            int threads = Config.EffectiveThreads();
            CancellationToken token = cancel.Token;
            sapi.Logger.Notification("[realisticrivers] Building the basin map ({0}-block cells, {1} threads).", cellSize, threads);
            basinTask = Task.Run(() => BasinMap.Build(Sampler, cellSize, threads, token), token);
            basinTask.ContinueWith(OnBasinMapBuilt, TaskScheduler.Default);
        }

        private void OnBasinMapBuilt(Task<BasinMap> task)
        {
            if (task.IsCanceled)
            {
                return;
            }

            if (task.IsFaulted)
            {
                sapi.Logger.Error("[realisticrivers] Building the basin map failed: {0}", task.Exception?.GetBaseException());
                return;
            }

            BasinMap map = task.Result;
            sapi.Logger.Notification("[realisticrivers] Basin map built in {0:0.0} s ({1} x {2} cells).", map.BuildSeconds, map.Grid.Width, map.Grid.Height);
            byte[] data = map.Serialize();
            sapi.Event.EnqueueMainThreadTask(() => sapi.WorldManager.SaveGame.StoreData(BasinMapSaveKey, data), "realisticrivers-store-basinmap");
        }

        /// <summary>The basin map once it is ready, otherwise null.</summary>
        public BasinMap BasinMapIfReady => basinTask != null && basinTask.IsCompletedSuccessfully ? basinTask.Result : null;

        /// <summary>Short state of the basin map for the status command.</summary>
        public string BasinMapState()
        {
            if (basinTask == null)
            {
                return "not started";
            }

            if (basinTask.IsFaulted)
            {
                return "failed (see server-main.log)";
            }

            if (!basinTask.IsCompleted)
            {
                return "building";
            }

            BasinMap map = basinTask.Result;
            string source = map.LoadedFromSave ? "loaded from the save" : "built this session";
            return $"ready, {map.Grid.Width} x {map.Grid.Height} cells of {map.Grid.CellSize} blocks, {source}, took {map.BuildSeconds:0.0} s to build";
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
                    message = "Failed: " + e.Message;
                }

                sapi.Event.EnqueueMainThreadTask(() => onDone(message), "realisticrivers-report");
            });
        }

        public override void Dispose()
        {
            cancel?.Cancel();
            cancel = null;
        }
    }
}
