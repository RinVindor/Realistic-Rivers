using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// What a world's own land is made of: every choice that changes the shape of the land, by name. A world's locked
    /// settings turn into one of these (see <see cref="Planner.WorldRiverSettings.LandOptions"/>), and the land simulation,
    /// the columns built from it and the name of its files on disk all read the same one. Everything is off by default,
    /// which gives the land of the oldest worlds.
    /// </summary>
    public sealed record LandOptions
    {
        /// <summary>
        /// Simulated time per tile step, as a multiple of the original step: tiles run this many times fewer steps, each
        /// this many times longer. The implicit stream power update is stable at any step length and has the same balance
        /// of rising and wearing, and tiles only add detail finer than about 1 km to the wide layer, so the land stays
        /// within a few blocks of the step-by-step result. The wide layer has its own pace (<see cref="WidePace"/>): its
        /// larger valleys are still growing when it stops, so longer steps there leave them a little shallower. 1 gives the
        /// land of worlds made before 0.9.8. See <see cref="Planner.WorldRiverSettings.LandPace"/>.
        /// </summary>
        public int Pace { get; init; } = 1;

        /// <summary>
        /// As <see cref="Pace"/>, for the wide windows: they run this many times fewer, longer steps. Their ranges, valleys
        /// and rivers stay where they were, and the land stays within a few blocks of the step-by-step result (offline
        /// previews over 60 km: 1.5 to 2.5 blocks apart on average, the middle of the land and the peaks a block or two
        /// higher, as the larger valleys are still a little shallower when the run stops); a window builds in about a
        /// quarter of the time at 6. 1 gives the land of worlds made before 0.9.28. See
        /// <see cref="Planner.WorldRiverSettings.WidePace"/>.
        /// </summary>
        public int WidePace { get; init; } = 1;

        /// <summary>
        /// Tiles keep land the tile's own (finer) sea map calls land at least <see cref="LandscapeWorld.DryLandFloor"/>
        /// above sea level, where the wide layer's coarser sea map put sea there: without this, such places stay below sea
        /// level and come out as shallow water with straight edges. False gives the land of worlds made before 0.9.8. See
        /// <see cref="Planner.WorldRiverSettings.OceanCoasts"/>.
        /// </summary>
        public bool OceanCoasts { get; init; }

        /// <summary>
        /// Tile land gets valley floors and side slopes shaped by distance to its streams (see
        /// <see cref="ValleyNetwork"/>). False gives the land of worlds made before 0.9.14. See
        /// <see cref="Planner.WorldRiverSettings.ValleyFloors"/>.
        /// </summary>
        public bool ValleyFloors { get; init; }

        /// <summary>Rock hardness from the plates (see <see cref="Planner.WorldRiverSettings.PlateRock"/>).</summary>
        public bool PlateRock { get; init; }

        /// <summary>Ice-age glaciers and fjords (see <see cref="Planner.WorldRiverSettings.Fjords"/>).</summary>
        public bool Fjords { get; init; }

        /// <summary>
        /// With <see cref="Fjords"/>, glaciers leave cold lowland standing (see
        /// <see cref="Planner.WorldRiverSettings.SpareLowland"/>).
        /// </summary>
        public bool SpareLowland { get; init; }

        /// <summary>
        /// With <see cref="Fjords"/>, tiles get the smaller landforms the glaciers left (see
        /// <see cref="GlacialLandforms"/>): cirques with tarns, hanging valleys and moraines; and they keep the ice's
        /// thickness (<see cref="LandscapeWorld.IceAt"/>) for the drumlins and eskers laid on top (see
        /// <see cref="GlacialDeposits"/>). False gives the land of worlds made before 0.9.35. See
        /// <see cref="Planner.WorldRiverSettings.GlacialLandforms"/>.
        /// </summary>
        public bool GlacialForms { get; init; }

        /// <summary>
        /// With <see cref="GlacialForms"/>, hanging valleys stay inside the ridges around them (see
        /// <see cref="GlacialLandforms.Shape"/>). False gives the land of worlds made before 0.9.49. See
        /// <see cref="Planner.WorldRiverSettings.ConfinedHangs"/>.
        /// </summary>
        public bool ConfinedHangs { get; init; }

        /// <summary>Higher ground stretched taller (see <see cref="Planner.WorldRiverSettings.TallLand"/>).</summary>
        public bool TallLand { get; init; }

        /// <summary>
        /// High ranges keep their peaks' shapes under the top of the world (see
        /// <see cref="Planner.WorldRiverSettings.KeenPeaks"/>).
        /// </summary>
        public bool KeenPeaks { get; init; }

        /// <summary>
        /// With <see cref="TallLand"/>, inland ground stays low and summits keep more of their shape (see
        /// <see cref="Planner.WorldRiverSettings.GentleHeights"/>).
        /// </summary>
        public bool GentleHeights { get; init; }

        /// <summary>
        /// Mountain ranges stand wherever plates push together, deep inside a continent too (see
        /// <see cref="Planner.WorldRiverSettings.BoldRanges"/>).
        /// </summary>
        public bool BoldRanges { get; init; }

        /// <summary>
        /// Plains keep the climate at sea level (see <see cref="Planner.WorldRiverSettings.PlainsClimate"/>). Changes the
        /// climate over the land, not the simulated grids, so it has no letter in <see cref="Signature"/>.
        /// </summary>
        public bool PlainsClimate { get; init; }

        /// <summary>
        /// Gullies run on without steps (see <see cref="Planner.WorldRiverSettings.SeamlessGullies"/>). Only the columns
        /// differ, not the simulated grids, so it has no letter in <see cref="Signature"/>.
        /// </summary>
        public bool SeamlessGullies { get; init; }

        /// <summary>
        /// Gullies end at the level of the water below them (see <see cref="Planner.WorldRiverSettings.GulliesEndAtWater"/>). No letter in
        /// <see cref="Signature"/> either.
        /// </summary>
        public bool GulliesEndAtWater { get; init; }

        /// <summary>
        /// Rock steps and dunes fade towards valleys without a break (see <see cref="Planner.WorldRiverSettings.SeamlessDryLand"/>). No
        /// letter in <see cref="Letters"/>: they stand on the built land, not on the simulated grids.
        /// </summary>
        public bool SeamlessDryLand { get; init; }

        /// <summary>
        /// Rock steps form on beds only, not on granite (see <see cref="Planner.WorldRiverSettings.StepsOnBeds"/>). No letter in
        /// <see cref="Letters"/> either.
        /// </summary>
        public bool StepsOnBeds { get; init; }

        /// <summary>
        /// Rivers lay down the sediment they carry out of the mountains (see <see cref="Landscape.Sediment"/>): alluvial
        /// fans where streams leave their ranges, valley floors filled flat with alluvium in the lowlands, and terraces
        /// where rivers have cut back down into their fill. False gives the land of worlds made before 0.9.25. See
        /// <see cref="Planner.WorldRiverSettings.Sediment"/>.
        /// </summary>
        public bool Sediment { get; init; }

        /// <summary>
        /// Tiles keep lakes above sea level (see <see cref="Landscape.Lakes"/>): basins behind sills in the valleys, many
        /// and deep where the ice-age glaciers were, a few in lake districts elsewhere, and a lake's surface is level to
        /// its shores. False gives the land of worlds made before 0.9.27: every hollow silted up. See
        /// <see cref="Planner.WorldRiverSettings.RaisedLakes"/>.
        /// </summary>
        public bool Lakes { get; init; }

        /// <summary>
        /// With <see cref="Lakes"/>, basins are dug deeper (see <see cref="Landscape.Lakes.DeepGain"/>), so lakes stand
        /// deep in their middles instead of a few blocks. See <see cref="Planner.WorldRiverSettings.DeepWater"/>; the sea's
        /// depth comes from <see cref="Continents"/>.
        /// </summary>
        public bool DeepWater { get; init; }

        /// <summary>
        /// With <see cref="Lakes"/>, basins too deep for the room above the sea keep a sloping bed (see
        /// <see cref="Landscape.Lakes.BowlKnee"/>) instead of a flat floor just above sea level. See
        /// <see cref="Planner.WorldRiverSettings.LakeBowls"/>.
        /// </summary>
        public bool LakeBowls { get; init; }

        /// <summary>
        /// With <see cref="Lakes"/>, lakes and closed basins shallow out towards the edge of the land that drains into them
        /// (see <see cref="Landscape.Lakes.Edge"/>). False gives the land of worlds made before 0.9.62. See
        /// <see cref="Planner.WorldRiverSettings.RoundLakes"/>.
        /// </summary>
        public bool RoundLakes { get; init; }

        /// <summary>
        /// Lakes are levelled on the ground the sea leaves (see <see cref="CoastalRims"/>). See
        /// <see cref="Planner.WorldRiverSettings.CoastalRims"/>.
        /// </summary>
        public bool CoastalRims { get; init; }

        /// <summary>
        /// With <see cref="Lakes"/>, land beside a lake stands no lower than its water (see
        /// <see cref="Landscape.Lakes.FillFlats"/>), so shores follow the ground instead of the land grid's lines. False
        /// gives the land of worlds made before 0.9.68. See <see cref="Planner.WorldRiverSettings.LevelShores"/>.
        /// </summary>
        public bool LevelShores { get; init; }

        /// <summary>
        /// Dry land wears into its own landforms (see <see cref="Planner.WorldRiverSettings.AridLandforms"/>): the land
        /// simulation's streams carry less water there (see <see cref="LandscapeWorld"/>'s aridity), flat-lying rock is
        /// stepped into mesas, buttes and cliff-and-bench canyon walls (<see cref="Landscape.Mesas"/>), sand seas carry
        /// dunes (<see cref="Landscape.Dunes"/>), and with <see cref="Lakes"/> basins close around salt lakes and playas
        /// (<see cref="Basins"/>).
        /// </summary>
        public bool AridForms { get; init; }

        /// <summary>
        /// With <see cref="PlateRock"/>, fault scarps, cuestas and escarpments stand in the land (see
        /// <see cref="Planner.WorldRiverSettings.Escarpments"/>).
        /// </summary>
        public bool Scarps { get; init; }

        /// <summary>
        /// With <see cref="PlateRock"/>, limestone country has sinkholes, towers and streams that vanish underground (see
        /// <see cref="Planner.WorldRiverSettings.KarstLandforms"/>).
        /// </summary>
        public bool Limestone { get; init; }

        /// <summary>
        /// With <see cref="PlateRock"/>, the plates lay the rock and place the ores (see
        /// <see cref="Planner.WorldRiverSettings.PlateStrata"/>). Does not change the land's shape.
        /// </summary>
        public bool PlateStrata { get; init; }

        /// <summary>Rivers leave gravel, soil and clay on the land they built (see <see cref="Planner.WorldRiverSettings.RiverSoils"/>). Does not change the land's shape.</summary>
        public bool RiverSoils { get; init; }

        /// <summary>Cold lowlands are frozen (see <see cref="Planner.WorldRiverSettings.Permafrost"/>); pingos stand on the built land, not on the simulated grids.</summary>
        public bool Permafrost { get; init; }

        /// <summary>
        /// Swamps, marshes, fens and bogs lie on flat wet land and salt marshes or mangroves on sheltered coasts (see
        /// <see cref="Planner.WorldRiverSettings.WetGround"/>). Only with <see cref="ValleyFloors"/>.
        /// </summary>
        public bool Wetlands { get; init; }

        /// <summary>Flat ground carries no ridge detail (see <see cref="Planner.WorldRiverSettings.CalmFlats"/>).</summary>
        public bool RidgelessFlats { get; init; }

        /// <summary>
        /// Wide windows start from, and stand at their edges on, a coarse layer simulated over hundreds of kilometres, and
        /// the plates' boundaries bend at several sizes (see <see cref="Plates"/>). False gives the land of worlds made
        /// before 0.9.66, whose windows each started from nothing, so rivers and ridges did not match across their joins.
        /// See <see cref="Planner.WorldRiverSettings.RegionalLand"/>.
        /// </summary>
        public bool Regional { get; init; }

        /// <summary>
        /// Coasts shaped by the waves (see <see cref="Planner.WorldRiverSettings.WaveCoasts"/>); only on worlds whose sea
        /// comes from the plates.
        /// </summary>
        public bool WaveCoasts { get; init; }

        /// <summary>
        /// The ocean map is read through <see cref="Terrain.SimulatedLand.OceanWarp"/> (see
        /// <see cref="Planner.WorldRiverSettings.WavyCoasts"/>).
        /// </summary>
        public bool WavyCoasts { get; init; }

        /// <summary>
        /// How many volcanoes stand on the land (see <see cref="Planner.WorldRiverSettings.Volcanoes"/>), 1 by default; 0
        /// for none. Only on worlds whose sea comes from the plates.
        /// </summary>
        public double VolcanoAmount { get; init; }

        /// <summary>The sea comes from the plates (see <see cref="Continents"/>).</summary>
        public bool PlateSea { get; init; }

        /// <summary>With <see cref="PlateSea"/>, hill country stands inland (see <see cref="Continents.UplandRateAt"/>).</summary>
        public bool Uplands { get; init; }

        /// <summary>Rain follows the land (see <see cref="Rainfall"/>); it shapes the land only with <see cref="AridForms"/>.</summary>
        public bool LandRain { get; init; }

        /// <summary>
        /// Short text that differs between any two choices whose simulated grids differ, to keep them apart on disk.
        /// Options that only change how columns are built from the grids are left out. A letter once given must never
        /// change its meaning: worlds would read back each other's land.
        /// </summary>
        public string Signature()
        {
            var signature = new StringBuilder();
            signature.Append(Pace.ToString(CultureInfo.InvariantCulture));
            foreach ((bool on, char letter) in Letters())
            {
                if (on)
                {
                    signature.Append(letter);
                }
            }

            if (WidePace > 1)
            {
                signature.Append('w').Append(WidePace.ToString(CultureInfo.InvariantCulture));
            }

            return signature.ToString();
        }

        private IEnumerable<(bool On, char Letter)> Letters()
        {
            return new[]
            {
                (OceanCoasts, 'd'),
                (PlateSea, 'c'),
                (PlateRock, 'r'),
                (Fjords, 'g'),
                (Fjords && TallLand, 't'),
                (Sediment, 's'),
                (Lakes, 'l'),
                (Lakes && DeepWater, 'e'),
                (Lakes && LakeBowls, 'b'),
                (GlacialForms, 'm'),
                (AridForms, 'a'),
                (Scarps, 'f'),
                (ConfinedHangs, 'h'),
                (SpareLowland, 'i'),
                (AridForms && LandRain, 'o'),
                (Lakes && RoundLakes, 'u'),
                (PlateSea && Uplands, 'p'),
                (Regional, 'j'),
                (Lakes && PlateSea && CoastalRims, 'v'),
                (Lakes && LevelShores, 'k'),
                (TallLand && GentleHeights, 'q'),
                (BoldRanges, 'n'),
            };
        }
    }
}
