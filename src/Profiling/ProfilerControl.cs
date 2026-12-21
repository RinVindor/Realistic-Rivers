using ProtoBuf;

namespace RealisticRivers.Profiling
{
    /// <summary>Sent by the server to players to start or stop profiling their render frames along with the server's ticks.</summary>
    [ProtoContract(ImplicitFields = ImplicitFields.AllPublic)]
    public sealed class ProfilerControl
    {
        public const string ChannelName = "realisticrivers-profiler";

        /// <summary>True to start recording, false to stop and save.</summary>
        public bool Recording;

        /// <summary>The recording's name, shared by the server's and the players' report files.</summary>
        public string Name;
    }
}
