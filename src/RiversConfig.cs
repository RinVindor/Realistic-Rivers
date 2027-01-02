namespace RealisticRivers
{
    /// <summary>Settings in ModConfig/realisticrivers.json. Every setting is described in README.md.</summary>
    public class RiversConfig
    {
        public const string FileName = "realisticrivers.json";

        /// <summary>Layout version of this file; raise it and migrate when a default changes.</summary>
        public const int CurrentVersion = 11;

        /// <summary>Most <see cref="WaterEffects"/> may be set to.</summary>
        public const double MostWaterEffects = 3;

        public int ConfigVersion { get; set; } = CurrentVersion;

        /// <summary>Whether new worlds get rivers. Locked into each world the first time the mod runs in it.</summary>
        public bool CarveRivers { get; set; } = true;

        /// <summary>
        /// Experimental: new worlds get the mod's own land instead of the game's terrain shape (see README). In this
        /// version the land is a simple first draft and rivers are not cut into it yet. Locked into each world.
        /// </summary>
        public bool OwnTerrain { get; set; }

        /// <summary>
        /// For testing: with own terrain, new worlds keep the fixes for the game's ponds and lakes beside rivers (ponds
        /// filled in, banks built against still water). Off leaves those ponds as the game makes them. Locked into each world.
        /// </summary>
        public bool OwnLandPondFixes { get; set; } = true;

        /// <summary>
        /// With own terrain, how many volcanoes new worlds get: 1 by default, 0 for none, up to 3 (see README). Locked
        /// into each world.
        /// </summary>
        public double VolcanoAmount { get; set; } = 1.0;

        /// <summary>Smallest rain-weighted drainage area, in km², that becomes a river. Locked into each world.</summary>
        public double RiverMinDrainageKm2 { get; set; } = 0.5;

        /// <summary>
        /// Multiplies every river's depth (see <c>WorldRiverSettings.FullerRivers</c> for the depths at 1, the default), up to 4. Locked into each new world.
        /// </summary>
        public double RiverDepthScale { get; set; } = 1.0;

        /// <summary>Multiplies every river's width. Locked into each world.</summary>
        public double RiverWidthScale { get; set; } = 1.0;

        /// <summary>
        /// How strongly rivers cut valleys into the land before they are carved: 0 off, 1 default, up to 5. Locked into
        /// each world.
        /// </summary>
        public double ErosionStrength { get; set; } = 1.0;

        /// <summary>Deepest valley erosion may cut, in blocks. Locked into each world.</summary>
        public int ErosionMaxCutDepth { get; set; } = 60;

        /// <summary>Large, slow rivers end in a delta of several channels where they reach the sea or a big lake. Locked into each world.</summary>
        public bool RiverDeltas { get; set; } = true;

        /// <summary>
        /// Rivers carry a current: their water is vanilla's flowing water pointing downstream (rapid water on steep
        /// reaches), which pushes swimmers and boats. Off fills rivers with still water. Affects chunks generated while
        /// it is set; not locked into the world.
        /// </summary>
        public bool RiverCurrent { get; set; } = true;

        /// <summary>
        /// Threads each piece of the mod's background work (land builds, river planning) may use side by side, below
        /// normal priority so the game's own threads come first. 0 picks half the logical processors.
        /// </summary>
        public int PlannerThreads { get; set; }

        /// <summary>
        /// Opens worlds the mod otherwise refuses because their new land would not match the land already there: worlds
        /// last played with a newer version of the mod, whose stored settings cannot be read, or whose land came from
        /// the mod's own terrain where that cannot run. For when the owner accepts the mismatch; not locked into the world.
        /// </summary>
        public bool OpenMismatchedWorlds { get; set; }

        /// <summary>
        /// Most disk space, in megabytes, the simulated land kept for all worlds together may take. When a world is opened,
        /// the land of the worlds not opened for longest is cleared beyond it; it is built again if they are opened.
        /// </summary>
        public int LandCacheLimitMB { get; set; } = 500;

        /// <summary>
        /// Lights the lava on cave floors in one pass for each chunk column, where the game takes up to seconds, and
        /// other glowing blocks in new chunks with less memory (see <see cref="Gen.CaveLavaLightSystem"/>). For worlds with and without the mod's own terrain; not locked into the world.
        /// </summary>
        public bool FastLavaLight { get; set; } = true;

        /// <summary>
        /// Works out the sunlight of new chunks several times faster than the game, with the same result (see
        /// <see cref="Gen.FastSunlightSystem"/>). For worlds with and without the mod's own terrain; not locked into the world.
        /// </summary>
        public bool FastSunlight { get; set; } = true;

        /// <summary>
        /// How much mist and splashing water there is under waterfalls, and foam and spray along the sea's shores: 1 by
        /// default, 0 for none, up to 3. Read by each player's game; not locked into the world.
        /// </summary>
        public double WaterEffects { get; set; } = 1.0;

        /// <summary>
        /// Draws the minimap and the world map with the mod's own map layer: new land shows as soon as its chunks arrive,
        /// and explored land opens from prepared pictures (see <see cref="WorldMap.PagedMapLayer"/>). Read by each player's
        /// game; not locked into the world.
        /// </summary>
        public bool FastWorldMap { get; set; } = true;

        /// <summary>How far the world map zooms out with <see cref="FastWorldMap"/>, in screen pixels a block; the game stops at 0.25.</summary>
        public float WorldMapMinZoom { get; set; } = 0.1f;

        /// <summary>Planned 16 km tiles kept in memory.</summary>
        public int TileCacheSize { get; set; } = 12;

        /// <summary>Plan the tiles around players in the background before their chunks generate.</summary>
        public bool PlanAheadOfPlayers { get; set; } = true;

        /// <summary>
        /// For testing: new worlds start with river water tinted light magenta, so rivers are easy to spot in game and
        /// on the world map. Each world keeps its own setting, switched with "/rw tint".
        /// </summary>
        public bool DebugTintRivers { get; set; }

        /// <summary>Smallest drainage area, in km², drawn as a river on the detail map.</summary>
        public double MapMinRiverKm2 { get; set; } = 0.5;

        /// <summary>Side length, in km, of the detail map drawn by "/rw map detail".</summary>
        public int DetailMapSizeKm { get; set; } = 8;

        /// <summary>
        /// Records where time goes while playing, from the moment a world loads: the server's ticks, every world
        /// generation step and each player's render frames, with the slow ones broken down. Saved to
        /// RealisticRivers/profile in the game's data folder every few minutes and when the world closes. Also started and
        /// stopped with "/rw profile". Not locked into the world.
        /// </summary>
        public bool ProfileGameplay { get; set; }

        public int EffectiveThreads()
        {
            return PlannerThreads > 0 ? PlannerThreads : Core.BackgroundWork.DefaultThreads();
        }

        /// <summary>Brings an older file up to date and clamps values to safe ranges.</summary>
        public void Migrate()
        {
            // Version 1 had a whole-world basin map setting, which is gone; its other settings carry over unchanged.
            // Version 3 added the erosion settings, which start at their defaults.
            // Version 4 added RiverCurrent and RiverDeltas, which start on.
            // Version 5 replaced the river marker blocks (DebugMarkRivers) with tinted river water (DebugTintRivers), off.
            // Version 6 added OwnTerrain, off.
            // Version 7 added OwnLandPondFixes, on.
            // Version 8 added VolcanoAmount, 1.
            // Version 9 added ProfileGameplay, off.
            // Version 10 added RiverDepthScale, 1.
            // Version 11 added WaterEffects, which starts at its default.
            if (ConfigVersion < 8)
            {
                VolcanoAmount = 1.0;
            }

            if (ConfigVersion < 10)
            {
                RiverDepthScale = 1.0;
            }

            ConfigVersion = CurrentVersion;
            VolcanoAmount = System.Math.Clamp(VolcanoAmount, 0, 3);
            RiverMinDrainageKm2 = System.Math.Clamp(RiverMinDrainageKm2, 0.05, 1000);
            RiverWidthScale = System.Math.Clamp(RiverWidthScale, 0.1, 10);
            RiverDepthScale = System.Math.Clamp(RiverDepthScale, 0.5, 4);
            ErosionStrength = System.Math.Clamp(ErosionStrength, 0, 5);
            ErosionMaxCutDepth = System.Math.Clamp(ErosionMaxCutDepth, 0, 200);
            WaterEffects = System.Math.Clamp(WaterEffects, 0, MostWaterEffects);
            PlannerThreads = System.Math.Clamp(PlannerThreads, 0, 64);
            LandCacheLimitMB = System.Math.Clamp(LandCacheLimitMB, 0, 1000000);
            TileCacheSize = System.Math.Clamp(TileCacheSize, 4, 400);
            MapMinRiverKm2 = System.Math.Clamp(MapMinRiverKm2, 0.01, 10000);
            DetailMapSizeKm = System.Math.Clamp(DetailMapSizeKm, 1, 32);
        }
    }
}
