namespace RealisticRivers.Testing
{
    /// <summary>
    /// ModConfig/realisticrivers-autotest.json: when present and enabled, the server runs one test run near the
    /// world spawn as soon as the world is ready, then shuts down. Meant for a separate test data folder only; the mod
    /// never creates this file.
    /// </summary>
    public class AutoTestConfig
    {
        public const string FileName = "realisticrivers-autotest.json";

        public bool Enabled { get; set; }

        /// <summary>Chunks generated in each direction around the chosen river.</summary>
        public int RadiusChunks { get; set; } = 16;

        /// <summary>Prefer a river at least this many blocks wide near the spawn.</summary>
        public double MinRiverWidth { get; set; } = 6;

        /// <summary>
        /// What to test near the spawn, one or more of river, delta, steep, fall, large and edge separated by commas
        /// (run one after another; see RiverTestRun.Start).
        /// </summary>
        public string Target { get; set; } = "river";

        /// <summary>Stop the server when the test run has written its report.</summary>
        public bool ShutDownWhenDone { get; set; } = true;
    }
}
