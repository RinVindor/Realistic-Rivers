using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using RealisticRivers.Commands;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using RealisticRivers.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Profiling
{
    /// <summary>
    /// Server side of the gameplay profiler: while recording, times every server tick with the game's breakdown of the
    /// slow ones, follows chunk generation (columns loaded and generated, the generation queue, and with
    /// <see cref="RiversConfig.ProfileGameplay"/> each world generation step), and tells players to record their render
    /// frames too. The report and a timeline go to RealisticRivers/profile in the game's data folder.
    /// </summary>
    public sealed class GameplayProfilerSystem : ModSystem
    {
        public const string SubFolder = "profile";

        /// <summary>Server ticks at least this long count as slow. Not from a source: a step a player notices as a hitch.</summary>
        private const double SlowTickMs = 50;

        /// <summary>How often the report is saved while recording, so a crash keeps most of it.</summary>
        private const int AutosaveMs = 5 * 60 * 1000;

        private ICoreServerAPI sapi;
        private IServerNetworkChannel channel;
        private MainThreadWatch watch;
        private long tickListener;
        private long autosaveListener;
        private string name;
        private Dictionary<string, WorldGenTimings.StepTotals> stepsAtStart;
        private long columnsGeneratedAtStart;
        private int tilesPlannedAtStart;
        private double planSecondsAtStart;

        private long columnsLoaded;
        private long columnsLoadedInBucket;
        private long columnsGeneratedLastBucket;
        private int generatingPeak;
        private long landBuildsLastBucket;
        private long landBuildMsLastBucket;
        private (long Calls, double Seconds) ownSlowLastBucket;

        public bool Recording => watch != null;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            channel = api.Network.RegisterChannel(ProfilerControl.ChannelName).RegisterMessageType<ProfilerControl>();
            api.Event.ChunkColumnLoaded += OnChunkColumnLoaded;
            api.Event.ServerSuspend += OnSuspend;
            api.Event.ServerResume += OnResume;
            api.Event.PlayerNowPlaying += OnPlayerNowPlaying;
            api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, () => Stop(out _));

            bool fromStart = false;
            try
            {
                fromStart = api.LoadModConfig<RiversConfig>(RiversConfig.FileName)?.ProfileGameplay == true;
            }
            catch (Exception e)
            {
                api.Logger.Warning("[realisticrivers] {0} could not be read for the profiler setting: {1}", RiversConfig.FileName, e.Message);
            }

            if (fromStart)
            {
                Start();
            }
        }

        /// <summary>Starts recording; false when already recording.</summary>
        public bool Start()
        {
            if (watch != null)
            {
                return false;
            }

            name = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            stepsAtStart = WorldGenTimings.Snapshot();
            columnsGeneratedAtStart = columnsGeneratedLastBucket = WorldGenTimings.ColumnsGenerated;
            TileCache tiles = sapi.ModLoader.GetModSystem<RiverPlannerSystem>()?.Tiles;
            tilesPlannedAtStart = tiles?.TilesBuilt ?? 0;
            planSecondsAtStart = tiles?.TotalBuildSeconds ?? 0;
            Interlocked.Exchange(ref columnsLoaded, 0);
            Interlocked.Exchange(ref columnsLoadedInBucket, 0);
            generatingPeak = 0;
            Landscape.LandscapeWorld land = sapi.ModLoader.GetModSystem<OwnTerrainSystem>()?.Land?.World;
            landBuildsLastBucket = land == null ? 0 : land.WindowsBuilt + land.TilesBuilt;
            landBuildMsLastBucket = land?.BuildMilliseconds ?? 0;
            ownSlowLastBucket = WorldGenTimings.OwnSlowCalls();

            var recorder = new TickRecorder("tick", SlowTickMs, "generating_chunks,columns_loaded,columns_generated,land_builds,land_build_s,own_gen_waits,own_gen_wait_s", TimelineColumns);
            watch = new MainThreadWatch(() => sapi.World.FrameProfiler, recorder);
            watch.Start();

            // Every tick: an interval of 1 ms is due again at the next tick, whatever the server's tick rate.
            tickListener = sapi.Event.RegisterGameTickListener(OnTick, 1);
            autosaveListener = sapi.Event.RegisterGameTickListener(_ => Save(), AutosaveMs);
            channel.BroadcastPacket(new ProfilerControl { Recording = true, Name = name });
            sapi.Logger.Notification("[realisticrivers] Gameplay profiler recording ({0}).", name);
            return true;
        }

        /// <summary>Stops recording and saves the report; false when nothing was recording.</summary>
        public bool Stop(out string reportPath)
        {
            reportPath = null;
            if (watch == null)
            {
                return false;
            }

            sapi.Event.UnregisterGameTickListener(tickListener);
            sapi.Event.UnregisterGameTickListener(autosaveListener);
            reportPath = Save();
            watch.Stop();
            watch = null;
            try
            {
                channel.BroadcastPacket(new ProfilerControl { Recording = false, Name = name });
            }
            catch (Exception e)
            {
                // Players who are leaving as the server shuts down save their own report when they leave the world.
                sapi.Logger.Warning("[realisticrivers] Players could not be told to stop profiling: {0}", e.Message);
            }

            sapi.Logger.Notification("[realisticrivers] Gameplay profiler stopped; report saved to {0}.", reportPath);
            return true;
        }

        /// <summary>A one-paragraph summary of the recording so far, for chat.</summary>
        public string Status()
        {
            if (watch == null)
            {
                return "The gameplay profiler is not recording. '/realisticrivers profile start' starts it; the ProfileGameplay setting starts it with every world.";
            }

            TickRecorder recorder = watch.Recorder;
            double minutes = (DateTime.Now - recorder.StartedAt).TotalMinutes;
            return $"The gameplay profiler has been recording for {minutes:0.0} min: {recorder.Count} server ticks, {recorder.SlowCount} slow (at least {recorder.SlowMs:0} ms), the worst {recorder.WorstMs:0} ms; {columnsLoaded} chunk columns loaded. 'save' writes the report now, 'stop' stops and saves it.";
        }

        private void OnTick(float deltaSeconds)
        {
            watch?.OnStep();
            generatingPeak = Math.Max(generatingPeak, sapi.WorldManager.CurrentGeneratingChunkCount);
        }

        private EnumSuspendState OnSuspend()
        {
            watch?.SkipNext();
            return EnumSuspendState.Ready;
        }

        private void OnResume()
        {
            watch?.SkipNext();
        }

        private void OnChunkColumnLoaded(Vec2i chunkCoord, IWorldChunk[] chunks)
        {
            if (watch != null)
            {
                Interlocked.Increment(ref columnsLoaded);
                Interlocked.Increment(ref columnsLoadedInBucket);
            }
        }

        private void OnPlayerNowPlaying(IServerPlayer player)
        {
            if (watch != null)
            {
                channel.SendPacket(new ProfilerControl { Recording = true, Name = name }, player);
            }
        }

        private string TimelineColumns()
        {
            long generated = WorldGenTimings.ColumnsGenerated;
            string row = string.Join(",",
                sapi.WorldManager.CurrentGeneratingChunkCount.ToString(CultureInfo.InvariantCulture),
                Interlocked.Exchange(ref columnsLoadedInBucket, 0).ToString(CultureInfo.InvariantCulture),
                WorldGenTimings.Active ? (generated - columnsGeneratedLastBucket).ToString(CultureInfo.InvariantCulture) : "");
            columnsGeneratedLastBucket = generated;

            // Land builds finished in the period (wide windows and tiles) and the seconds they took, summed over threads;
            // and calls of the mod's own world generation steps of 100 ms or more: chunk columns that waited for them.
            Landscape.LandscapeWorld land = sapi.ModLoader.GetModSystem<OwnTerrainSystem>()?.Land?.World;
            string builds = "", buildSeconds = "";
            if (land != null)
            {
                long built = land.WindowsBuilt + land.TilesBuilt;
                long ms = land.BuildMilliseconds;
                builds = (built - landBuildsLastBucket).ToString(CultureInfo.InvariantCulture);
                buildSeconds = ((ms - landBuildMsLastBucket) / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);
                landBuildsLastBucket = built;
                landBuildMsLastBucket = ms;
            }

            string waits = "", waitSeconds = "";
            if (WorldGenTimings.Active)
            {
                (long calls, double seconds) = WorldGenTimings.OwnSlowCalls();
                waits = (calls - ownSlowLastBucket.Calls).ToString(CultureInfo.InvariantCulture);
                waitSeconds = (seconds - ownSlowLastBucket.Seconds).ToString("0.0", CultureInfo.InvariantCulture);
                ownSlowLastBucket = (calls, seconds);
            }

            return string.Join(",", row, builds, buildSeconds, waits, waitSeconds);
        }

        /// <summary>Writes the report and the timeline as they stand; returns the report's path.</summary>
        public string Save()
        {
            if (watch == null)
            {
                return null;
            }

            try
            {
                string folder = Path.Combine(sapi.GetOrCreateDataPath(RiversCommands.DataFolder), SubFolder);
                Directory.CreateDirectory(folder);
                string report = Path.Combine(folder, name + "_server.txt");
                File.WriteAllText(report, Report());
                File.WriteAllText(Path.Combine(folder, name + "_server.csv"), watch.Recorder.TimelineCsv());
                return report;
            }
            catch (Exception e)
            {
                sapi.Logger.Error("[realisticrivers] The gameplay profile could not be saved: {0}", e.Message);
                return null;
            }
        }

        private string Report()
        {
            TickRecorder recorder = watch.Recorder;
            RiverPlannerSystem planner = sapi.ModLoader.GetModSystem<RiverPlannerSystem>();
            var report = new StringBuilder();
            report.AppendLine($"Realistic Rivers {Mod.Info.Version} gameplay profile, server side. Game {GameVersion.ShortGameVersion}, {Environment.ProcessorCount} logical processors.");
            report.AppendLine($"Recording {name}, started {recorder.StartedAt:yyyy-MM-dd HH:mm:ss}, saved {DateTime.Now:HH:mm:ss}. World seed {Vanilla.VanillaSeed.WorldgenSeed(sapi)}; river settings: {planner?.World?.ToString() ?? "planner off"}.");
            report.AppendLine("Each player's render frames are in the matching _client.txt in the same folder (on that player's computer).");
            report.AppendLine();

            report.AppendLine("== Lag: the server's main thread ==");
            report.AppendLine("Slow server ticks show as blocks that take long to break or appear, creatures and other players jumping, and delayed chat.");
            report.Append(recorder.Report());
            report.AppendLine();

            report.AppendLine("== Generation speed ==");
            report.AppendLine($"Chunk columns loaded while recording: {columnsLoaded} (generated or read back from the save). Most columns waiting to be generated at once: {generatingPeak}.");
            if (WorldGenTimings.Active)
            {
                report.AppendLine($"Chunk columns generated while recording: {WorldGenTimings.ColumnsGenerated - columnsGeneratedAtStart}.");
                report.AppendLine("World generation runs on its own thread, so slow steps delay new land appearing rather than stall the game; the times are what each step took summed over the recording.");
                report.Append(WorldGenTimings.Report(stepsAtStart));
            }
            else
            {
                report.AppendLine("Each world generation step is timed only when the ProfileGameplay setting is on as the world loads.");
            }

            TileCache tiles = planner?.Tiles;
            if (tiles != null)
            {
                int planned = tiles.TilesBuilt - tilesPlannedAtStart;
                double seconds = tiles.TotalBuildSeconds - planSecondsAtStart;
                string mean = planned > 0 ? $", {seconds / planned:0.0} s each on average (land builds included)" : "";
                report.AppendLine($"River planner: {planned} tiles of {planner.World.TileSize} blocks planned while recording{mean}; {tiles.TilesBuilt} this session.");
            }

            OwnTerrainSystem own = sapi.ModLoader.GetModSystem<OwnTerrainSystem>();
            if (own?.Land != null)
            {
                Landscape.LandscapeWorld land = own.Land.World;
                report.AppendLine($"Own land this session: {land.WindowsBuilt} wide windows built (mean {land.MeanWindowMilliseconds / 1000.0:0.0} s), {land.TilesBuilt} tiles built (mean {land.MeanTileMilliseconds / 1000.0:0.0} s), {land.GridsLoaded} read back from the land cache.");
            }

            report.AppendLine($"Background work (land builds, river planning): up to {Core.BackgroundWork.Threads} threads a job, below normal priority.");

            report.AppendLine();
            report.AppendLine($"The timeline, every {TickRecorder.TimelineSeconds} s, is in {name}_server.csv.");
            return report.ToString();
        }

        public override void Dispose()
        {
            if (watch != null && sapi != null)
            {
                Save();
                watch.Stop();
                watch = null;
            }
        }
    }
}
