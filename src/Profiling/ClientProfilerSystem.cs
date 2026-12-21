using System;
using System.Globalization;
using System.IO;
using System.Text;
using RealisticRivers.Commands;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace RealisticRivers.Profiling
{
    /// <summary>
    /// Client side of the gameplay profiler: while recording, times every render frame with the game's breakdown of the
    /// slow ones (stutter), and saves the report and a timeline to RealisticRivers/profile in this computer's game data
    /// folder. Records when the server says so (<see cref="ProfilerControl"/>), and from the moment a world loads when
    /// this computer's <see cref="RiversConfig.ProfileGameplay"/> is on.
    /// </summary>
    public sealed class ClientProfilerSystem : ModSystem, IRenderer
    {
        /// <summary>
        /// Frames at least this long count as slow. Not from a source: under 20 frames a second, a step a player notices
        /// as a stutter.
        /// </summary>
        private const double SlowFrameMs = 50;

        private const int AutosaveMs = 5 * 60 * 1000;

        private const string RendererName = "realisticrivers-profiler";

        /// <summary>
        /// The mark the game puts first in every render frame's breakdown (<c>ClientPlatformWindows.window_RenderFrame</c>,
        /// game 1.23): the frame-rate cap's wait. Breakdowns without it are of mouse clicks, which the game profiles apart.
        /// </summary>
        private const string FrameMark = "sleep";

        private ICoreClientAPI capi;
        private MainThreadWatch watch;
        private long autosaveListener;
        private string name;
        private bool wasPaused;

        public double RenderOrder => 0;

        public int RenderRange => 0;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Client;
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            api.Network.RegisterChannel(ProfilerControl.ChannelName)
                .RegisterMessageType<ProfilerControl>()
                .SetMessageHandler<ProfilerControl>(OnControl);
            api.Event.LevelFinalize += OnLevelFinalize;
            api.Event.LeaveWorld += () => Stop(false);
        }

        private void OnLevelFinalize()
        {
            bool fromStart = false;
            try
            {
                fromStart = capi.LoadModConfig<RiversConfig>(RiversConfig.FileName)?.ProfileGameplay == true;
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[realisticrivers] {0} could not be read for the profiler setting: {1}", RiversConfig.FileName, e.Message);
            }

            if (fromStart)
            {
                Start(null);
            }
        }

        private void OnControl(ProfilerControl message)
        {
            if (message.Recording)
            {
                Start(message.Name);
            }
            else
            {
                Stop(true);
            }
        }

        private void Start(string recordingName)
        {
            if (watch != null)
            {
                // Already recording from this computer's setting: take the server's name so the two reports pair up.
                if (recordingName != null && recordingName != name)
                {
                    string old = name;
                    name = recordingName;
                    Delete(old);
                }

                return;
            }

            name = recordingName ?? DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            watch = new MainThreadWatch(() => capi.World.FrameProfiler, new TickRecorder("frame", SlowFrameMs), root => root.Marks?.ContainsKey(FrameMark) == true);
            watch.Start();
            capi.Event.RegisterRenderer(this, EnumRenderStage.Before, RendererName);
            autosaveListener = capi.Event.RegisterGameTickListener(_ => Save(), AutosaveMs);
            capi.Logger.Notification("[realisticrivers] Recording render frames for the gameplay profile ({0}).", name);
        }

        private void Stop(bool tellPlayer)
        {
            if (watch == null)
            {
                return;
            }

            capi.Event.UnregisterRenderer(this, EnumRenderStage.Before);
            capi.Event.UnregisterGameTickListener(autosaveListener);
            string path = Save();
            watch.Stop();
            watch = null;
            if (tellPlayer && path != null)
            {
                capi.ShowChatMessage($"Realistic Rivers: frame profile saved to {path}");
            }
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            // A paused game or an open menu is not stutter: leave out the frame that ends the pause.
            bool paused = capi.IsGamePaused;
            if (paused || wasPaused)
            {
                watch?.SkipNext();
            }

            wasPaused = paused;
            watch?.OnStep();
        }

        private string Folder()
        {
            return Path.Combine(capi.GetOrCreateDataPath(RiversCommands.DataFolder), GameplayProfilerSystem.SubFolder);
        }

        private string Save()
        {
            if (watch == null)
            {
                return null;
            }

            try
            {
                string folder = Folder();
                Directory.CreateDirectory(folder);
                string report = Path.Combine(folder, name + "_client.txt");
                File.WriteAllText(report, Report());
                File.WriteAllText(Path.Combine(folder, name + "_client.csv"), watch.Recorder.TimelineCsv());
                return report;
            }
            catch (Exception e)
            {
                capi.Logger.Error("[realisticrivers] The frame profile could not be saved: {0}", e.Message);
                return null;
            }
        }

        /// <summary>Removes the files of a recording that has been renamed.</summary>
        private void Delete(string oldName)
        {
            try
            {
                File.Delete(Path.Combine(Folder(), oldName + "_client.txt"));
                File.Delete(Path.Combine(Folder(), oldName + "_client.csv"));
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[realisticrivers] An earlier frame profile could not be removed: {0}", e.Message);
            }
        }

        private string Report()
        {
            TickRecorder recorder = watch.Recorder;
            var report = new StringBuilder();
            report.AppendLine($"Realistic Rivers {Mod.Info.Version} gameplay profile, client side. Game {GameVersion.ShortGameVersion}, {Environment.ProcessorCount} logical processors.");
            report.AppendLine($"Recording {name}, started {recorder.StartedAt:yyyy-MM-dd HH:mm:ss}, saved {DateTime.Now:HH:mm:ss}. Frames while the game was paused are left out.");
            report.AppendLine("A frame's breakdown starts with \"sleep\", the wait for the frame-rate cap, which is not lag; mouse clicks are handled between frames and show as time outside the game's sections.");
            report.AppendLine("The server's ticks and world generation are in the matching _server.txt (in this folder in single player).");
            report.AppendLine();
            report.AppendLine("== Stutter: render frames ==");
            report.Append(recorder.Report());
            report.AppendLine();
            report.AppendLine($"The timeline, every {TickRecorder.TimelineSeconds} s, is in {name}_client.csv.");
            return report.ToString();
        }

        public override void Dispose()
        {
            if (watch != null && capi != null)
            {
                capi.Event.UnregisterRenderer(this, EnumRenderStage.Before);
                Save();
                watch.Stop();
                watch = null;
            }
        }
    }
}
