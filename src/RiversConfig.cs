namespace RealisticRivers
{
    /// <summary>Settings in ModConfig/realisticrivers.json. Every setting is described in README.md.</summary>
    public class RiversConfig
    {
        public const string FileName = "realisticrivers.json";

        /// <summary>Layout version of this file; raise it and migrate when a default changes.</summary>
        public const int CurrentVersion = 1;

        public int ConfigVersion { get; set; } = CurrentVersion;

        /// <summary>Most cells across the world in the whole-world basin map. More is finer but slower to build.</summary>
        public int BasinMapMaxCells { get; set; } = 512;

        /// <summary>Threads the planner may use. 0 picks half the processor cores.</summary>
        public int PlannerThreads { get; set; }

        /// <summary>Smallest drainage area, in km², drawn as a river on the debug maps.</summary>
        public double MapMinRiverKm2 { get; set; } = 0.5;

        /// <summary>Side length, in km, of the detail map drawn by "/realisticrivers map detail".</summary>
        public int DetailMapSizeKm { get; set; } = 8;

        public int EffectiveThreads()
        {
            return PlannerThreads > 0 ? PlannerThreads : System.Math.Max(1, System.Environment.ProcessorCount / 2);
        }

        /// <summary>Brings an older file up to date and clamps values to safe ranges.</summary>
        public void Migrate()
        {
            ConfigVersion = CurrentVersion;
            BasinMapMaxCells = System.Math.Clamp(BasinMapMaxCells, 64, 2048);
            PlannerThreads = System.Math.Clamp(PlannerThreads, 0, 64);
            MapMinRiverKm2 = System.Math.Clamp(MapMinRiverKm2, 0.01, 10000);
            DetailMapSizeKm = System.Math.Clamp(DetailMapSizeKm, 1, 32);
        }
    }
}
