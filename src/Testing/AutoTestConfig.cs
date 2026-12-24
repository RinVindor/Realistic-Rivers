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
        /// What to test near the spawn, one or more of river, delta, steep, fall, large, edge, descent, swallow, deltascan, network, terrain, plants and worldmap separated by commas
        /// (run one after another; see RiverTestRun.Start).
        /// </summary>
        public string Target { get; set; } = "river";

        /// <summary>Rings of 16 km tiles the delta, deltascan and swallow targets look through (1 = the spawn tile and the eight around it).</summary>
        public int DeltaSearchTiles { get; set; } = 1;

        /// <summary>Blocks in each direction the worldmap target maps (only chunks already generated, e.g. by the targets before it); 0 maps every area of the world generated so far.</summary>
        public int WorldMapRadius { get; set; } = 1024;

        /// <summary>Stop the server when the test run has written its report.</summary>
        public bool ShutDownWhenDone { get; set; } = true;

        /// <summary>
        /// Block position (world coordinates, as /tp =x =y =z takes them) to start the test near instead of the world's
        /// spawn. Leave both unset to use the spawn. With the target "spot" the test map is centred exactly here.
        /// </summary>
        public int? CentreX { get; set; }

        /// <summary>See <see cref="CentreX"/>.</summary>
        public int? CentreZ { get; set; }
    }
}
