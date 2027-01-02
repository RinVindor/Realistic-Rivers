using System;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// River settings that are locked into a world the first time the mod runs in it. Chunks are carved as they
    /// generate, so changing these later would leave rivers that stop at the edge of already generated land.
    /// </summary>
    public sealed class WorldRiverSettings
    {
        /// <summary>Savegame data key of the stored settings.</summary>
        public const string SaveKey = "realisticrivers:worldsettings";

        /// <summary>Layout version of the stored settings.</summary>
        public const int CurrentVersion = 84;

        public int Version { get; set; } = CurrentVersion;

        /// <summary>
        /// The mod makes the land's shape itself (see <see cref="RealisticRivers.Terrain.OwnTerrainSystem"/>) instead
        /// of the game's terrain step. Worlds whose settings were locked before this existed keep the game's terrain.
        /// </summary>
        public bool OwnTerrain { get; set; }

        /// <summary>Whether rivers are cut into newly generated chunks.</summary>
        public bool CarveRivers { get; set; } = true;

        /// <summary>Smallest rain-weighted drainage area, in km², that becomes a river.</summary>
        public double MinDrainageKm2 { get; set; } = 0.5;

        /// <summary>Multiplies every river's width.</summary>
        public double WidthScale { get; set; } = 1.0;

        /// <summary>Side of one river tile, in blocks. Each tile is planned on its own.</summary>
        public int TileSize { get; set; } = 16384;

        /// <summary>Side of one flow routing cell, in blocks.</summary>
        public int CellSize { get; set; } = 64;

        /// <summary>Land around a tile, in blocks, that is routed with it so rivers crossing the tile edge agree.</summary>
        public int Halo { get; set; } = 4096;

        /// <summary>
        /// Multiplies how long erosion works on the land before rivers are planned: 0 leaves vanilla's land as it is,
        /// 1 is the default, 2 cuts valleys about twice as deep (up to <see cref="MaxCutDepth"/>). Worlds whose
        /// settings were locked before erosion existed keep 0, so their new chunks match the old ones.
        /// </summary>
        public double ErosionStrength { get; set; } = 1.0;

        /// <summary>Deepest cut erosion may make into the land, in blocks.</summary>
        public int MaxCutDepth { get; set; } = 60;

        /// <summary>
        /// Large, slow rivers split into a delta of distributaries where they reach the sea or a big lake. Worlds whose
        /// settings were locked before deltas existed keep this off, so their new chunks match the old ones.
        /// </summary>
        public bool Deltas { get; set; } = true;

        /// <summary>
        /// Smallest rain-weighted drainage area, in km², of a river that builds a delta (see
        /// <see cref="DeltaPlanner.MinAreaKm2"/>). Worlds whose settings were locked before 0.8.1 keep 100, so their
        /// new chunks match the old ones.
        /// </summary>
        public double DeltaMinAreaKm2 { get; set; } = DeltaPlanner.MinAreaKm2;

        /// <summary>
        /// Lakes fill and spill: a river flowing into a lake leaves it again at its lowest shore and carries on to the
        /// sea, instead of ending there. Worlds whose settings were locked before this existed keep rivers ending in
        /// lakes, so their new chunks match the old ones.
        /// </summary>
        public bool LakesDrain { get; set; } = true;

        /// <summary>
        /// Rivers follow the land more closely: where a channel would cut deep into a hillside, it moves sideways onto
        /// lower ground nearby, and river mouths count shallow coastal water that vanilla fills in dry climates as land,
        /// so they carry on to water that stays. Worlds whose settings were locked before this existed keep it off, so
        /// their new chunks match the old ones.
        /// </summary>
        public bool FollowLand { get; set; } = true;

        /// <summary>
        /// Rivers meet across tile edges: every other tile, like the dark squares of a chessboard, takes its
        /// neighbours' rivers along its edges (see <see cref="TileStitcher"/>). Worlds whose settings were locked before
        /// this existed keep it off, so their new chunks match the old ones.
        /// </summary>
        public bool StitchTiles { get; set; } = true;

        /// <summary>
        /// Where a pond touches a flowing river, its edge is built up into a bank so still and moving water do not meet.
        /// Worlds whose settings were locked before this existed keep their ponds open to the river.
        /// </summary>
        public bool PondBanks { get; set; } = true;

        /// <summary>
        /// River bends are eased to a radius of at least two channel widths. Worlds whose settings were locked before
        /// this existed keep their tighter bends, so their new chunks match the old ones.
        /// </summary>
        public bool LimitBends { get; set; } = true;

        /// <summary>
        /// A delta builds where the river first enters a large lake or the sea, with its apex on land, instead of at the
        /// river's last stretch of land (which could put the apex in a lake upstream). Worlds whose settings were locked
        /// before this existed keep the old placement.
        /// </summary>
        public bool DeltasIntoFirstLake { get; set; } = true;

        /// <summary>
        /// Where a stitched tile keeps one of its own rivers near an edge, the river is cut where it comes alongside a
        /// neighbouring tile's river, so no two rivers run side by side in one valley. Worlds whose settings were locked
        /// before this existed keep both.
        /// </summary>
        public bool TrimAlongside { get; set; } = true;

        /// <summary>
        /// Delta branches fan out towards the open water seen from the split and cross coastal ponds, and the split may
        /// lie beyond a pond. Worlds whose settings were locked before this existed keep the earlier deltas.
        /// </summary>
        public bool SeawardDeltas { get; set; } = true;

        /// <summary>
        /// Small ponds (less than 1 km² on the planning grid) within 64 blocks of a flowing river are filled in with
        /// ground, so the river runs through dry land instead of a field of still pools. Large lakes and the sea are
        /// kept. Worlds whose settings were locked before this existed keep their ponds.
        /// </summary>
        public bool FillPonds { get; set; } = true;

        /// <summary>
        /// Ponds above sea level that vanilla places after the terrain (in hollows beside a river) are filled in too,
        /// and the edge of the filled band wanders with noise instead of a fixed 64-block line. Worlds whose settings
        /// were locked before this existed keep the earlier fill.
        /// </summary>
        public bool FillRaisedPonds { get; set; } = true;

        /// <summary>
        /// A river crossing a lake under 1 km² flows through it as a channel cut in the lake bed, with the pond filled
        /// in beside it, instead of losing its banks and current for the crossing (which left straight-edged strips of
        /// fill where the lake crossing met the banked river). Worlds whose settings were locked before this existed
        /// keep still water across small lakes.
        /// </summary>
        public bool SmallLakesFlow { get; set; } = true;

        /// <summary>
        /// Streams also start on steep ground from a small drainage area (drainage times slope squared, see
        /// <see cref="RealisticRivers.Core.ChannelHeads"/>), so hills and mountains get streams running down them instead
        /// of rivers that only begin on the lowland. Worlds whose settings were locked before this existed keep rivers
        /// from <see cref="MinDrainageKm2"/> only.
        /// </summary>
        public bool HillStreams { get; set; } = true;

        /// <summary>
        /// Hill streams start only in hollows where flow from the slopes on either side meets, not on every cell of an
        /// even hillside (which gave combs of identical parallel streams). Worlds whose settings were locked before this
        /// existed keep the earlier heads.
        /// </summary>
        public bool HollowHeads { get; set; } = true;

        /// <summary>
        /// On the mod's own land, lakes above the sea that reach a river's bank are filled with ground up to their
        /// surface along the bank, so their still water does not stand on the bank. Worlds whose settings were locked
        /// before this existed keep the lake water there.
        /// </summary>
        public bool BankedLakes { get; set; } = true;

        /// <summary>
        /// Ponds too far from a river to fill whole, and lakes above the sea (which no river joins), get the part of them
        /// on a river's bank filled into a shore, so their still water does not stand on the bank. Worlds whose settings
        /// were locked before this existed keep that water.
        /// </summary>
        public bool BankedPonds { get; set; } = true;

        /// <summary>
        /// Simulated time per step of the own land's tile simulation (see <see cref="Landscape.LandscapeWorld"/>): 3
        /// builds each 16 km tile in about a third of the steps, with the same land to within a few blocks; 6, the value
        /// for worlds locked from 0.9.28 on, in about a sixth. Worlds whose settings were locked before this existed keep
        /// 1, so their land is unchanged, and worlds locked before 0.9.28 keep the 3 stored with them.
        /// </summary>
        public int LandPace { get; set; } = 6;

        /// <summary>
        /// Simulated time per step of the own land's wide windows (about 98 km each, see
        /// <see cref="Landscape.LandscapeWorld"/>): 6 builds each window in about a quarter of the time, with the same
        /// ranges, valleys and rivers and the land within a few blocks of the step-by-step result. Worlds whose settings
        /// were locked before this existed keep 1, so their land is unchanged.
        /// </summary>
        public int WidePace { get; set; } = 6;

        /// <summary>
        /// On the mod's own land, coasts and sea depth come from the game's ocean map alone (the simulation's land stops
        /// at sea level), and land the fine sea map calls land is never left below sea level by the coarse one. Without
        /// it, coasts followed the simulation's grid (stair steps) and some bays had shallow and deep parts with straight
        /// edges. Worlds whose settings were locked before this existed keep the earlier coasts.
        /// </summary>
        public bool OceanCoasts { get; set; } = true;

        /// <summary>
        /// On the mod's own land, the ocean map is read at positions shifted by smooth noise (up to about 100 blocks), so
        /// coasts wander in small bays and headlands instead of tracing the map's long, smooth outlines as straight
        /// shores. Worlds whose settings were locked before this existed keep the earlier coasts.
        /// </summary>
        public bool WavyCoasts { get; set; } = true;

        /// <summary>
        /// On the mod's own land, the sea comes from the same plates that raise the ranges instead of the game's ocean
        /// map: plates are continental or oceanic, continents group neighbouring continental plates, coasts run near the
        /// boundaries between the two kinds with a shallow shelf before the deep ocean, island arcs rise where oceanic
        /// plates push together and narrow seas open in continental rifts (see <see cref="Landscape.Continents"/>). The
        /// game's landcover and ocean scale settings still set how much is sea and how large oceans are, and the game's
        /// own ocean map is replaced with this one, so everything that reads it agrees. Worlds whose settings were
        /// locked before this existed keep the game's ocean map.
        /// </summary>
        public bool PlateCoasts { get; set; } = true;

        /// <summary>
        /// On the mod's own land, how hard the rock is comes from the plates instead of plain noise: hard crystalline
        /// rock in the cores of ranges, folded bands of hard and soft rock on their flanks, soft sediment in rifts and on
        /// coastal plains, old shield rock and its flat cover inside continents, hard volcanic rock on islands and hard
        /// granite plutons (see <see cref="Landscape.Bedrock"/>). Streams cut deep into soft rock and leave hard rock
        /// standing as ridges and uplands. Worlds whose settings were locked before this existed keep the noise.
        /// </summary>
        public bool PlateRock { get; set; } = true;

        /// <summary>
        /// On the mod's own land, ice-age glaciers shape cold mountains: where the game's climate, made colder by the ice
        /// age, puts the snow line below the peaks, ice flows down the valleys and carves them into broad U-shaped
        /// troughs, and where it reaches the sea it carves them below sea level, so the sea floods them as fjords (see
        /// <see cref="Landscape.Glaciers"/>). Glaciated ranges also stand lower. Worlds whose settings were locked
        /// before this existed have no glaciers.
        /// </summary>
        public bool Fjords { get; set; } = true;

        /// <summary>
        /// On the mod's own land, higher ground is stretched taller before it is fitted to the world (see
        /// <see cref="Landscape.Relief"/>): coasts and valley floors keep about their height while hills and ranges
        /// stand two to four times higher, so mountains reach well up the world instead of a few dozen blocks above the
        /// plains. Worlds whose settings were locked before this existed keep the lower land.
        /// </summary>
        public bool TallLand { get; set; } = true;

        /// <summary>
        /// On the mod's own land, rivers lay down the sediment they carry out of the mountains (see
        /// <see cref="Landscape.Sediment"/>): alluvial fans spread from canyon mouths where streams leave their ranges,
        /// lowland valley floors and basins fill flat with alluvium, floors on that fill are wider, and along some
        /// stretches the river has cut back down into its fill and left terraces along the valley sides. Worlds whose
        /// settings were locked before this existed have none.
        /// </summary>
        public bool Sediment { get; set; } = true;

        /// <summary>
        /// On the mod's own land, lakes above sea level: basins held back by sills in the valleys, many and deep where the
        /// ice-age glaciers scoured them, a few in lake districts elsewhere (see <see cref="Landscape.Lakes"/>), each
        /// level to its shores. Rivers are planned with them: a river reaches a lake at its surface, crosses it as the
        /// lake's own still water and leaves over its outlet at the lake's level, so the lake is never drained or banked
        /// off from the river that feeds it. Worlds whose settings were locked before this existed have no such lakes.
        /// </summary>
        public bool RaisedLakes { get; set; } = true;

        /// <summary>
        /// With <see cref="RaisedLakes"/>, rivers know the whole of every lake above sea level, also where the ocean map
        /// reaches in under high land (see <see cref="GroundColumn.OnOwnLand"/>). Before 0.9.51 such land counted as sea, so
        /// rivers were planned along the lake's floor far below its surface: strips of filled land lined them through the
        /// lake, and a dry gorge led out of it. A river that still ends up under a lake leaves it alone (see
        /// <see cref="RiverColumn.UnderLake"/>). Worlds locked before keep their rivers.
        /// </summary>
        public bool WholeLakes { get; set; } = true;

        /// <summary>
        /// On the mod's own land with <see cref="PlateCoasts"/>, rain follows the land instead of the game's random noise
        /// (see <see cref="Landscape.Rainfall"/>): coasts the prevailing wind blows onto are wet, the windward sides of
        /// ranges wettest, the land behind them dry, and it grows drier inland. The game's climate map carries it, so
        /// soil, plants, weather, dry landforms and river sizes all follow, and a river entering a tile is sized by the
        /// rain over its whole basin instead of the rain where it enters. Worlds whose settings were locked before this
        /// existed keep the game's rain. (Settings version 58 belongs to 0.9.52.)
        /// </summary>
        public bool LandRain { get; set; } = true;

        /// <summary>
        /// Trees stand closer along rivers and on the floors of valleys with streams than the rain alone would let them,
        /// most of all in dry country, where the ground there turns from sand to grassy soil too (see
        /// <see cref="Landscape.Riverside"/>). Worlds locked before keep the game's own forests.
        /// </summary>
        public bool RiversideForest { get; set; } = true;

        /// <summary>
        /// With <see cref="RiversideForest"/>, the kinds of riverside trees stand in order from the water, as floods sort
        /// them (see <see cref="Landscape.RiversideTrees"/>), and black willow grows at the water's edge and in swamps where
        /// the game has it (1.23). Worlds whose settings were locked before this existed keep their mix without willows.
        /// </summary>
        public bool TreesByWater { get; set; } = true;

        /// <summary>
        /// With <see cref="WaveCoasts"/>, dune grass, heath and low scrub grow in belts on sandy coasts, barrier islands and
        /// cliff tops (see <see cref="Landscape.CoastPlants"/>). Worlds locked before keep bare sand.
        /// </summary>
        public bool CoastPlants { get; set; } = true;

        /// <summary>
        /// Deeper water. Rivers are cut as deep as their full (bankfull) channel instead of their mean depth at the mean
        /// flow, about twice as deep (see <see cref="Core.RiverHydraulics.BankfullDepthGain"/>). On the mod's own land,
        /// lake basins are dug deeper for the same shore (see <see cref="Landscape.Lakes.DeepGain"/>), and with the sea
        /// from the plates the sea floor falls away quickly from the shore to a shelf about 20 blocks deep instead of
        /// staying a few blocks deep for a kilometre or more (see <see cref="Landscape.Continents"/>). Worlds whose settings
        /// were locked before this existed keep their shallower water.
        /// </summary>
        public bool DeepWater { get; set; } = true;

        /// <summary>
        /// On the mod's own land, a new world's spawn is moved from the map's middle, wherever the land there happens to
        /// stand, to the nearest low, gentle, dry ground about as warm as the game meant the spawn to be (see
        /// <see cref="Terrain.SpawnFinder"/>). Only a new world's first start moves it; worlds whose settings were locked
        /// before this existed keep their spawn.
        /// </summary>
        public bool LowSpawn { get; set; } = true;

        /// <summary>
        /// River beds are scoured deeper in bends, as in real meandering rivers: the deepest point of a pool on the
        /// outside of a tight bend lies up to about 1.9 times as deep as in a straight reach (see
        /// <see cref="Core.RiverHydraulics.BendDepthFactor"/>). Only the bed is cut deeper; the water stays at its level.
        /// Worlds whose settings were locked before this existed keep their even beds.
        /// </summary>
        public bool BendPools { get; set; } = true;

        /// <summary>
        /// Rivers stay whole: where a river's course runs between two reaches of the same water, the land between them is
        /// cut through at the water's level instead of being left as it is (see <see cref="RiverTile.CutLandOnLakeCourse"/>),
        /// and with <see cref="StitchTiles"/>, a river that still ends on dry land after its tile is stitched to its
        /// neighbours is led on to the nearest river in reach (see <see cref="TileStitcher.MendReach"/>). Worlds whose
        /// settings were locked before this existed keep their rivers' gaps.
        /// </summary>
        public bool WholeRivers { get; set; } = true;

        /// <summary>
        /// On the mod's own land, rivers are sized by their whole basin: drainage flowing into a tile's planning grid
        /// from the land around it (routed on the wide layer, see <see cref="Landscape.UpstreamInflow"/>) is added where it
        /// enters, so a river grows as it crosses tiles instead of starting small again in each. Worlds whose settings
        /// were locked before this existed size rivers by their tile alone.
        /// </summary>
        public bool WholeBasins { get; set; } = true;

        /// <summary>
        /// On the mod's own land with regions fitted together, all river tiles take the direction of their rivers from one
        /// map of the way to the sea (see <see cref="Landscape.SharedDrainage"/>), so two large rivers no longer run into
        /// each other where tiles used to disagree about it, and a river enters a tile at the level it reached upstream (see
        /// <see cref="InflowLevels"/>). Worlds whose settings were locked before this existed keep each tile's own ways.
        /// </summary>
        public bool SharedFlow { get; set; } = true;

        /// <summary>
        /// With <see cref="SharedFlow"/>, a tile's large rivers also come to and go on from those its neighbours planned (see
        /// <see cref="Planner.SharedCourses"/>), so that two tiles no longer lead the same river down different valleys and
        /// break it off where they meet. Worlds whose settings were locked before version 84 keep their rivers.
        /// </summary>
        public bool SharedCourses { get; set; } = true;

        /// <summary>
        /// With <see cref="PlateRock"/>, the rock under the mod's own land is laid by the plates (see
        /// <see cref="Landscape.RockLayers"/>) instead of the game's random strata: granite in the cores of ranges, folded
        /// beds on their flanks, sandstone and shale in rifts and on coastal plains, old shields inland; and ores are
        /// commoner where that geology suits them (see <see cref="Landscape.OreGround"/>). Laid as chunks are filled, so the
        /// built land stays the same (no land cache letter). Worlds whose settings were locked before this existed keep the
        /// game's strata and ores.
        /// </summary>
        public bool PlateStrata { get; set; } = true;

        /// <summary>
        /// Rivers are at least as deep as looks right for their width (see <see cref="Core.RiverHydraulics.FullDepth"/>):
        /// 2 blocks from about 5.5 wide, 3 from about 15. Only the bed is cut deeper; courses, widths and water levels stay.
        /// Worlds locked before this existed keep real-world depths, 1 block nearly everywhere.
        /// </summary>
        public bool FullerRivers { get; set; } = true;

        /// <summary>
        /// Multiplies every river's depth (1 is real-world depth, or with <see cref="FullerRivers"/> their fuller depth; see <see cref="Core.RiverHydraulics.ChannelDepth(double, bool, double)"/>).
        /// From the config's RiverDepthScale when the world's settings are locked. Worlds locked before this existed have 1.
        /// </summary>
        public double DepthScale { get; set; } = 1;

        /// <summary>
        /// Rivers draining at least <see cref="RiverTilePlanner.GorgeMinAreaKm2"/> run narrower and deeper where rock walls
        /// squeeze them (up to <see cref="Core.RiverHydraulics.MaxGorgeFactor"/> times their depth), and the walls are kept
        /// steep (see <see cref="Core.ChannelShape.GorgeBankTop"/>). Worlds whose settings were locked before this existed
        /// have no gorges.
        /// </summary>
        public bool GorgePools { get; set; } = true;

        /// <summary>
        /// Bends come at uneven spacing and lean either way, and small streams wander irregularly with quieter stretches,
        /// instead of zigzagging at one steady length. Worlds whose settings were locked before this existed keep their bends.
        /// </summary>
        public bool IrregularBends { get; set; } = true;

        /// <summary>
        /// With <see cref="WholeRivers"/>, only short stretches of land on a course through water are cut (see
        /// <see cref="ShortLandCutPoints"/>), so a course that runs along a shore does not become a long straight channel
        /// beside the water; a loose end led downhill after stitching follows a smoothed path; and a river mouth is traced
        /// to the water beyond the waves' beaches and barriers, swinging gently across the coastal plain, and cut all the
        /// way there. Worlds whose settings
        /// were locked by 0.9.43 (version 50) cut every such stretch.
        /// </summary>
        public bool TidyCourses { get; set; } = true;

        /// <summary>Longest stretch of land on a course through water that is cut with <see cref="TidyCourses"/>, in planned points (96 blocks).</summary>
        public const int ShortLandCutPoints = 12;

        /// <summary>
        /// On the mod's own land, with lakes above sea level, a basin dug deeper than the room above the sea allows keeps
        /// a sloping bed down to its deepest point (see <see cref="Landscape.Lakes.BowlKnee"/>) instead of a flat floor
        /// just above sea level. Changes the built land (land cache letter b). Worlds whose settings were locked before
        /// this existed keep their flat floors.
        /// </summary>
        public bool LakeBowls { get; set; } = true;

        /// <summary>
        /// On the mod's own land, a story location standing in or beside a lake is levelled at least to the lake's
        /// surface, and the lake keeps its water over the ground easing down into it around the location, instead of the
        /// easing ring being dry pits and the location sinking to the lake floor. Worlds whose settings were locked before
        /// this existed keep the old levelling.
        /// </summary>
        public bool StoryShores { get; set; } = true;

        /// <summary>
        /// On the mod's own land, with the sea from the plates, the waves shape the coasts (see
        /// <see cref="Landscape.Shores"/>): low coasts get smooth sandy beaches with dunes where they face open ocean,
        /// high ground facing the waves is cut into sea cliffs with rock platforms, stacks and shingle coves at their foot,
        /// shallow seas before low coasts get barrier islands with lagoons behind them and bars and spits across bay
        /// mouths, and big rivers end in estuaries. Worlds whose settings were locked before this existed keep coasts
        /// where the land simply meets the sea.
        /// </summary>
        public bool WaveCoasts { get; set; } = true;

        /// <summary>
        /// On the mod's own land, with the sea from the plates, volcanoes stand where the plates feed them (see
        /// <see cref="Landscape.Volcanoes"/>): steep stratovolcanoes with summit craters along island arcs and a few km
        /// inland of the ranges where an oceanic plate sinks under a continent, broad shield volcanoes over hotspots in
        /// the ocean, calderas with crater lakes in arcs and over the rare plumes under continents, and fields of small
        /// cinder cones in arcs and rifts, each young, worn or old, built of andesite or basalt. How many is
        /// <see cref="VolcanoAmount"/>. Worlds whose settings were locked before this existed have none.
        /// </summary>
        public bool Volcanoes { get; set; } = true;

        /// <summary>
        /// With <see cref="Volcanoes"/>, the geologic activity high enough for the game's cave lava and hot springs (88
        /// and more) is kept to the middle of each volcano, about half its radius out; around it the heat stays just below
        /// that. The game lays lava floors in every cave reaching the bottom of the world where the activity is that high,
        /// and lights each lava block as the chunk is made, which held up chunk generation for seconds over the wide hot
        /// ground earlier volcanoes had. Worlds whose settings were locked by 0.9.45 (version 51) keep the wide hot ground.
        /// </summary>
        public bool VolcanoLavaCore { get; set; } = true;

        /// <summary>
        /// With <see cref="VolcanoLavaCore"/>, the cave lava and hot springs are kept to each volcano's vent, about 100 to
        /// 220 blocks from its centre however wide the volcano is (<see cref="Landscape.Volcanoes.VentHeatAt"/>). A large
        /// shield's middle is kilometres across, and relighting the lava under it took 10 to 15 s per chunk column in game.
        /// Worlds whose settings were locked by 0.9.46 (version 52) keep lava under the whole middle.
        /// </summary>
        public bool VolcanoVentLava { get; set; } = true;

        /// <summary>How many volcanoes stand on the land, 1 by default, 0 for none, up to 3 (see <see cref="Volcanoes"/>).</summary>
        public double VolcanoAmount { get; set; } = 1;

        /// <summary>
        /// On the mod's own land with ice-age glaciers (<see cref="Fjords"/>), the smaller landforms the glaciers left (see
        /// <see cref="Landscape.GlacialLandforms"/> and <see cref="Landscape.GlacialDeposits"/>): cirques with tarns at the
        /// heads of glacial valleys, side valleys hanging above the troughs with waterfalls, moraines along where the ice
        /// ended (damming lakes where they cross a valley), and drumlins and eskers on ground the ice flowed over. Worlds
        /// whose settings were locked before this existed have none.
        /// </summary>
        public bool GlacialLandforms { get; set; } = true;

        /// <summary>
        /// With <see cref="GlacialLandforms"/>, side valleys hang only as high as the ridges around them stand. Before
        /// 0.9.49 whole small basins on gentle land were raised above the ground around them, into plateaus with straight,
        /// blocky edges. Changes the built land (land cache letter h). Worlds locked before keep them.
        /// </summary>
        public bool ConfinedHangs { get; set; } = true;

        /// <summary>
        /// With <see cref="RaisedLakes"/>, lakes and closed basins shallow out towards the edge of the land that drains
        /// into them, so their shores are rounded with bays and headlands. Before 0.9.62 lakes on flat land ended at
        /// that edge, with straight shores at 45 degrees, sharp corners and walls between neighbouring lakes. Changes the
        /// built land (land cache letter u). Worlds locked before keep them.
        /// </summary>
        public bool RoundLakes { get; set; } = true;

        /// <summary>
        /// With <see cref="RaisedLakes"/> and <see cref="PlateCoasts"/>, lakes near the coast stand no higher than the land
        /// the sea leaves between them and the open water (see <see cref="Landscape.CoastalRims"/>). Before 0.9.67 they were
        /// levelled behind ridges that lay under the ocean map's shallow sea, so some stood as a wall of water along the
        /// coast and on top of sandbars. Changes the built land (land cache letter v). Worlds locked before keep them.
        /// </summary>
        public bool CoastalRims { get; set; } = true;

        /// <summary>
        /// With <see cref="RaisedLakes"/>, land beside a lake stands no lower than its water. Before 0.9.68 flat ground a
        /// little under a lake's level stayed dry in some squares of the 64-block land grid and was flooded in others,
        /// which left square patches of land and straight shores. Changes the built land (land cache letter k). Worlds
        /// locked before keep them.
        /// </summary>
        public bool LevelShores { get; set; } = true;

        /// <summary>
        /// With <see cref="PlateCoasts"/>, hill country stands between the plains far inland (see
        /// <see cref="Landscape.Continents.UplandRateAt"/>). Before 0.9.63 a world on a large continent was plains for tens
        /// of kilometres. Changes the built land (land cache letter p). Worlds locked before keep their plains.
        /// </summary>
        public bool InlandUplands { get; set; } = true;

        /// <summary>
        /// With <see cref="Fjords"/>, the ice-age glaciers leave cold lowland standing: the snow line stays on the hills
        /// however cold it is, and glaciers cut below sea level only near the open sea (see
        /// <see cref="Landscape.Glaciers.SpareLowland"/>). Before 0.9.50 land at about 4 °C or colder was worn down to a
        /// flat, drowned plain far inland. Changes the built land (land cache letter i). Worlds locked before keep theirs.
        /// </summary>
        public bool SpareLowland { get; set; } = true;

        /// <summary>
        /// On the mod's own land, dry land (by the game's own rain and temperature map, see <see cref="Landscape.Aridity"/>)
        /// wears into the landforms of dry country: its streams carry less water, so plateaus and escarpments stand;
        /// flat-lying rock is stepped into mesas, buttes and canyon walls of cliffs and benches, laid in bands of
        /// sandstone, claystone and shale (<see cref="Landscape.Mesas"/>); valleys are narrow and steep; sand seas carry
        /// dunes (<see cref="Landscape.Dunes"/>); fans at range fronts are steeper and merge; and with
        /// <see cref="RaisedLakes"/>, basins close (<see cref="Landscape.Basins"/>): their rivers end in salt lakes or on
        /// dry playas instead of reaching the sea. Changes the built land (land cache letter a). Worlds whose settings
        /// were locked before this existed have none of it.
        /// </summary>
        public bool AridLandforms { get; set; } = true;

        /// <summary>
        /// On the mod's own land with rock from the plates (<see cref="PlateRock"/>), long one-sided steps stand in the land
        /// (see <see cref="Landscape.Scarps"/>): fault scarps along rifts and the feet of ranges, cuestas on flat-lying rock,
        /// and escarpments facing the coast from some kilometres inland, with rivers leaving through gaps in them. Changes
        /// the built land (land cache letter f). Worlds whose settings were locked before this existed have none.
        /// </summary>
        public bool Escarpments { get; set; } = true;

        /// <summary>
        /// On the mod's own land with rock from the plates (<see cref="PlateRock"/>), limestone country has its own
        /// landforms (see <see cref="Landscape.Karst"/>): sinkholes, streams that vanish into swallow holes and come back up
        /// at springs, and in warm wet climates towers and cones; its rock is laid as limestone. Laid over the built land,
        /// which stays the same (no land cache letter). Worlds whose settings were locked before this existed have none.
        /// </summary>
        public bool KarstLandforms { get; set; } = true;

        /// <summary>
        /// On the mod's own land with shaped valleys (<see cref="ValleyFloors"/>), the block-scale ridges stand on slopes
        /// only: on flat ground they closed off shallow hollows that filled with standing water. Laid over the built land,
        /// which stays the same (no land cache letter). Worlds whose settings were locked before this existed keep them.
        /// </summary>
        public bool CalmFlats { get; set; } = true;

        /// <summary>
        /// In limestone country (<see cref="KarstLandforms"/>), the river plan leads each vanishing stream down its own valley
        /// to its swallow hole, and a hole that only a larger river passes takes that river, so fewer holes stand as dry
        /// hollows. Changes only the river plan.
        /// Worlds whose settings were locked before this existed keep their rivers.
        /// </summary>
        public bool WideSwallows { get; set; } = true;

        /// <summary>
        /// On coasts shaped by the waves (<see cref="WaveCoasts"/>), the game's own trees and shrubs stay off the open beach
        /// and barrier islands (see <see cref="Gen.BeachTreeSystem"/>). Worlds whose settings were locked before this
        /// existed keep growing them there.
        /// </summary>
        public bool BareBeaches { get; set; } = true;

        /// <summary>
        /// Rivers make landforms of their own (see <see cref="RiverForms"/>): gorges below waterfalls where they fall quickly,
        /// braided reaches over gravel bars on steep wide valley floors, and oxbow lakes beside lowland bends. Changes only
        /// the river plan, not the built land (no land cache letter). Worlds whose settings were locked before this existed
        /// have none.
        /// </summary>
        public bool RiverLandforms { get; set; } = true;

        /// <summary>
        /// With <see cref="RiverLandforms"/>, waterfalls over cliffs in the land have a plunge pool at their foot (see
        /// <see cref="Planner.PlungePools"/>). Worlds whose settings were locked before 0.9.64 have an ordinary bed there.
        /// </summary>
        public bool PlungePools { get; set; } = true;

        /// <summary>
        /// The mod's own land is laid out over hundreds of kilometres first, so rivers and ridges carry on where its
        /// 61-km regions join; and mountain ranges bend at several sizes over rock of varied strength (see
        /// <see cref="Landscape.LandscapeWorld.Regional"/>). Worlds whose settings were locked before 0.9.66 keep regions
        /// that were each made on their own.
        /// </summary>
        public bool RegionalLand { get; set; } = true;

        /// <summary>
        /// With <see cref="TallLand"/>, high ranges keep the shapes of their peaks instead of ending in flat tops just
        /// under the top of the world (see <see cref="Landscape.Relief.Fit"/>). Worlds whose settings were locked before
        /// 0.9.66 keep the flat tops.
        /// </summary>
        public bool KeenPeaks { get; set; } = true;

        /// <summary>
        /// With <see cref="TallLand"/>, plains far inland stand lower, so they are not colder than their climate, and high
        /// ranges climb over all the room up to the top of the world (see <see cref="Landscape.Relief.Fit"/>), with
        /// gullies cut into their flanks and saddles into their crests (<see cref="Landscape.Gullies"/>). Worlds whose
        /// settings were locked before 0.9.73 keep their heights.
        /// </summary>
        public bool GentleHeights { get; set; } = true;

        /// <summary>
        /// With <see cref="GentleHeights"/>, a mountain range stands wherever two plates push together, as high deep inside
        /// a continent as near its coast (see <see cref="Landscape.Plates.BoldRatesAt"/>), and only the land between the
        /// ranges stays low. Worlds whose settings were locked before 0.9.75 keep their low inland ranges.
        /// </summary>
        public bool BoldRanges { get; set; } = true;

        /// <summary>
        /// The gullies of <see cref="GentleHeights"/> run on smoothly over the whole land (see
        /// <see cref="Landscape.Gullies"/>). Worlds whose settings were locked before 0.9.78 keep the straight steps they
        /// have every 260 blocks, or new chunks would not meet the old ones.
        /// </summary>
        public bool SeamlessGullies { get; set; } = true;

        /// <summary>
        /// The gullies of <see cref="GentleHeights"/> are cut no deeper than the stream, lake or sea they drain to (see
        /// <see cref="Landscape.ValleyNetwork.WaterBelow"/>), and the ground's roughness grows with its height above that
        /// water. Worlds whose settings were locked before 0.9.79 keep the
        /// straight-edged blocks of uncut ground they have beside some valleys, or new chunks would not meet the old ones.
        /// </summary>
        public bool GulliesEndAtWater { get; set; } = true;

        /// <summary>
        /// On dry land of the mod's own, the rock's steps and the dunes fade out towards a river's valley and a closed
        /// basin's floor. Before, they ended where the valley's sides do, which left sheer walls of rock and sand along the
        /// rivers of hot, dry country.
        /// </summary>
        public bool SeamlessDryLand { get; set; } = true;

        /// <summary>
        /// On the mod's own land with <see cref="PlateStrata"/>, dry land is stepped into mesas only where its rock lies in
        /// beds (see <see cref="Landscape.RockLayers.BedsAt"/>), and the steps' layers leave granite and other old rock
        /// uncovered. Worlds whose settings were locked before version 83 keep steps and their layers on any rock.
        /// </summary>
        public bool StepsOnBeds { get; set; } = true;

        /// <summary>
        /// On the mod's own land with <see cref="Sediment"/>, rivers leave their material on the land they built (see
        /// <see cref="Landscape.Alluvium"/>): gravel of the rock upstream on alluvial fans, and deep soil, clay beds and
        /// muddy gravel on floodplains. The clays are those the game and other mods place in soil. False keeps the
        /// game's soil there, as in worlds locked before version 78.
        /// </summary>
        public bool RiverSoils { get; set; } = true;

        /// <summary>
        /// On the mod's own land, cold lowlands are frozen under a layer that thaws in summer (see
        /// <see cref="Landscape.FrozenGround"/>): frozen soil with wedges of ice, polygons on the surface, and pingos.
        /// False leaves them out, as in worlds locked before version 78.
        /// </summary>
        public bool Permafrost { get; set; } = true;

        /// <summary>
        /// On the mod's own land, the sea stands at <see cref="LowSeaLevel"/> however high the world is, instead of
        /// at 43% of its height, so the rest of the height is room for mountains. Worlds whose settings were locked before
        /// version 79 keep the game's sea level, or new chunks would not meet the old ones.
        /// </summary>
        public bool LowSea { get; set; } = true;

        /// <summary>
        /// Sea level, in blocks, with <see cref="LowSea"/>: the game's own in a world 256 high, which everything underground
        /// is made for. Much lower, the Resonance Archive, which always fills blocks 1 to 102, would stand out of low ground.
        /// </summary>
        public const int LowSeaLevel = 110;

        /// <summary>This world's sea level, from the one the game gives a world of its height.</summary>
        public int SeaLevelFrom(int gameLevel)
        {
            return OwnTerrain && LowSea ? Math.Min(gameLevel, LowSeaLevel) : gameLevel;
        }

        /// <summary>
        /// On the mod's own land, the level ground of a story location stands low enough for its buildings to fit under the
        /// top of the world (see <see cref="Terrain.StoryGround.CeilingAt"/>). Worlds whose settings were locked before
        /// version 79 keep the ground as it was.
        /// </summary>
        public bool StoryHeadroom { get; set; } = true;

        /// <summary>
        /// On the mod's own land, plains have the temperature and rain the world's settings ask for, whatever their height
        /// above the sea (see <see cref="Landscape.PlainsClimate"/>). Worlds whose settings were locked before version 81
        /// keep their colder, wetter plains, so new chunks there match the old ones.
        /// </summary>
        public bool PlainsClimate { get; set; } = true;

        /// <summary>
        /// Rivers in a closed basin with a salt lake run on over its dry floor into the lake (see
        /// <see cref="PlanningGrid.OpenLakeFloors"/>). Worlds whose settings were locked before version 81 keep rivers that
        /// end where the floor begins.
        /// </summary>
        public bool RiversReachSaltLakes { get; set; } = true;

        /// <summary>
        /// On the mod's own land with shaped valleys (<see cref="ValleyFloors"/>), flat wet ground is waterlogged (see
        /// <see cref="Landscape.Wetlands"/>): swamps, marshes and fens on river floors, bogs with peat on cool flat land,
        /// salt marshes and mangroves on sheltered coasts. Laid over the built land, which stays the same (no land cache
        /// letter); rivers are planned as without them. Worlds whose settings were locked before this existed have none.
        /// </summary>
        public bool WetGround { get; set; } = true;

        /// <summary>
        /// Rivers leave the sea as it is: where a river's course runs out over salt water, no river water, bed or banks
        /// are laid in the sea, so a mouth opens straight into it instead of running on between two thin strips of land.
        /// Worlds whose settings were locked before this existed keep those strips.
        /// </summary>
        public bool OpenSeaMouths { get; set; } = true;

        /// <summary>
        /// Rivers open into the ponds and lakes they run through or beside at sea level: the channel is cut through the
        /// water as before, but no banks (<see cref="PondBanks"/>) are built in the water beside it and no part of a pond is
        /// filled into a shore along it (<see cref="BankedPonds"/> keeps doing that only for ponds above sea level, whose
        /// water would otherwise stand above the cut bank). Small ponds that crowd the river are still filled whole. So the
        /// river meets the water instead of running past it between thin strips of land. Worlds whose settings were
        /// locked before this existed keep those strips.
        /// </summary>
        public bool OpenIntoWater { get; set; } = true;

        /// <summary>
        /// Rivers flow through the ponds and lakes on low ground instead of skimming their edges: the routing grid searches
        /// low cells on a finer grid for water (it otherwise sees the land only at each cell's centre, so most ponds were
        /// invisible to it), routes rivers through the water it finds, and meanders ease out near water so the course
        /// runs into it. Worlds whose settings were locked before this existed keep their courses.
        /// </summary>
        public bool FlowThroughLakes { get; set; } = true;

        /// <summary>
        /// Rivers leave a lake's water as it is where they run on across its shallows to the real shore (see
        /// <see cref="ReachShore"/> and <see cref="MarshFlow"/>): no banks are laid in the lake beside the channel there.
        /// <see cref="OpenIntoWater"/> covers this and all other standing water; this alone is what worlds locked with
        /// settings version 32 have. Worlds whose settings were locked before that keep those strips.
        /// </summary>
        public bool OpenLakeMouths { get; set; } = true;

        /// <summary>
        /// On the mod's own land, valleys get floors and side slopes shaped by distance to their streams, the land's grid
        /// lines are bent so valleys and ridges do not run dead straight, and block-scale roughness stays off valley
        /// floors. Worlds whose settings were locked before this existed keep the earlier land.
        /// </summary>
        public bool ValleyFloors { get; set; } = true;

        /// <summary>
        /// Ponds beside rivers are filled whole or not at all: a pond is filled when any part of it comes within a few
        /// blocks of a flowing river, with the soil, sand or gravel of its own shore, and stones and plants standing in
        /// it go with the water. Where a river steps down two or more blocks, falling water hangs over the step as a
        /// waterfall. Worlds whose settings were locked before this existed keep the earlier fill and bare steps.
        /// </summary>
        public bool WholePonds { get; set; } = true;

        /// <summary>
        /// A river that reaches a pond or lake runs into it and out of it at its outlet, and the water body stays as it
        /// is: no land is filled in around the river's course through it, and a pond the river crosses is never filled.
        /// Worlds whose settings were locked before this existed keep rivers flowing through small lakes on a strip of
        /// filled land.
        /// </summary>
        public bool RiversJoinLakes { get; set; } = true;

        /// <summary>
        /// A river's course stops being cut where it reaches a lake or the sea: nothing is cut into the floor under
        /// water, and stretches of land shorter than <see cref="ShoreRunPoints"/> planned points between two stretches
        /// of water are left standing, so a course that weaves along a shore no longer goes in and out of the water.
        /// Worlds whose settings were locked before this existed keep their channels.
        /// </summary>
        public bool EndAtShore { get; set; } = true;

        /// <summary>
        /// Lowland rivers meander as widely as real ones (Leopold and Wolman's amplitude where the valley falls less
        /// than 1 in 1000, fading back to the narrow swing at 1 in 100), and streams under 5 blocks wide wander on a
        /// short wavelength of their own. Worlds whose settings were locked before this existed keep their courses.
        /// </summary>
        public bool SlopeMeanders { get; set; } = true;

        /// <summary>
        /// A meander's swing toward the inside of a bend in the river's course stops short of the bend's centre, so wide
        /// lowland swings no longer fold into elbows where the course turns, and small streams wander a little more.
        /// Worlds whose settings were locked before this existed keep their courses.
        /// </summary>
        public bool MeanderWithinBends { get; set; } = true;

        /// <summary>
        /// Small streams wander on a carrier wave about 45 blocks long with a swing of 3.5 to 7 blocks, as far as small
        /// real streams, instead of on plain noise, which barely moved them. Worlds whose settings were locked before
        /// this existed keep their courses.
        /// </summary>
        public bool StreamWander { get; set; } = true;

        /// <summary>
        /// Where a course reaches a lake or the sea, real land on its first and last few planned points in the water is
        /// still cut, at the lake's level, because the plan's predicted ground can put a flat shore tens of blocks off and
        /// leave the river stopping short of the water. Worlds whose settings were locked before this existed keep their
        /// channels.
        /// </summary>
        public bool ReachShore { get; set; } = true;

        /// <summary>
        /// Where the bands of two neighbouring tiles' plans meet on the diagonal of a corner square, a river leaving one
        /// band is joined to the other neighbour's matching river instead of ending at the diagonal. Worlds whose
        /// settings were locked before this existed keep their rivers.
        /// </summary>
        public bool JoinCorners { get; set; } = true;

        /// <summary>
        /// A river's course counts as reaching a lake or the sea only where at least <see cref="MinLakeRunPoints"/>
        /// planned points in a row lie under water. Shorter wet stretches (marsh pools and ponds on flat land near the
        /// water level, where the predicted ground is least sure) are run through as a flowing river instead of ending
        /// it. Worlds whose settings were locked before this existed keep their channels.
        /// </summary>
        public bool MarshFlow { get; set; } = true;

        /// <summary>
        /// Fewest planned points in a row under water (8 blocks each at the default spacing, so 48 blocks) that count as
        /// a lake or the sea on a river's course. Not in a source: wider than the marsh pools seen beside lowland streams
        /// (10 to 40 blocks), narrower than the lakes rivers were seen weaving along.
        /// </summary>
        public const int MinLakeRunPoints = 6;

        /// <summary>
        /// Longest stretch of land, in planned points (8 blocks each at the default spacing, so 320 blocks), that counts as
        /// a spit between two stretches of the same water. Not in a source: longer than the weaving seen along lake
        /// shores (50 to 150 blocks), shorter than a real stretch of river between two lakes.
        /// </summary>
        public const int ShoreRunPoints = 40;

        /// <summary>Distance between planned points along a river, in blocks.</summary>
        public int SampleSpacing { get; set; } = 8;

        public static WorldRiverSettings FromConfig(RiversConfig config)
        {
            var settings = new WorldRiverSettings
            {
                OwnTerrain = config.OwnTerrain,
                CarveRivers = config.CarveRivers,
                MinDrainageKm2 = config.RiverMinDrainageKm2,
                WidthScale = config.RiverWidthScale,
                ErosionStrength = config.ErosionStrength,
                MaxCutDepth = config.ErosionMaxCutDepth,
                Deltas = config.RiverDeltas,
                VolcanoAmount = config.VolcanoAmount,
                DepthScale = config.RiverDepthScale,
            };

            if (settings.OwnTerrain && !config.OwnLandPondFixes)
            {
                // Without the fixes for the game's ponds and lakes beside rivers, to see whether the land still needs them.
                settings.FillPonds = false;
                settings.PondBanks = false;
                settings.BankedLakes = false;
                settings.BankedPonds = false;
            }

            return settings;
        }

        /// <summary>Clamps values to safe ranges and keeps the tile layout whole numbers of cells and chunks.</summary>
        public void Validate()
        {
            MinDrainageKm2 = Math.Clamp(MinDrainageKm2, 0.05, 1000);
            WidthScale = Math.Clamp(WidthScale, 0.1, 10);
            LandPace = Math.Clamp(LandPace, 1, 8);
            WidePace = Math.Clamp(WidePace, 1, 8);
            CellSize = Math.Clamp(CellSize, 16, 256) / 16 * 16;
            TileSize = Math.Max(2048, TileSize / 2048 * 2048);
            Halo = Math.Clamp(Halo, 0, TileSize) / CellSize * CellSize;
            SampleSpacing = Math.Clamp(SampleSpacing, 2, 32);
            ErosionStrength = Math.Clamp(ErosionStrength, 0, 5);
            MaxCutDepth = Math.Clamp(MaxCutDepth, 0, 200);
            DeltaMinAreaKm2 = Math.Clamp(DeltaMinAreaKm2, 1, 100000);
            VolcanoAmount = Math.Clamp(VolcanoAmount, 0, 3);
            DepthScale = Math.Clamp(DepthScale, 0.5, 4);
        }

        /// <summary>
        /// Brings settings stored by an older version of the mod up to date: every behaviour added since they were
        /// locked keeps the value those worlds were built with, so new chunks still meet old ones.
        /// </summary>
        public static void Migrate(WorldRiverSettings settings)
        {
            if (settings.Version < 2)
            {
                // Locked before erosion existed: chunks already generated there were not eroded.
                settings.ErosionStrength = 0;
            }

            if (settings.Version < 3)
            {
                // Locked before deltas existed: river mouths already generated there have none.
                settings.Deltas = false;
            }

            if (settings.Version < 4)
            {
                // Locked before lakes drained: rivers there end in lakes.
                settings.LakesDrain = false;
            }

            if (settings.Version < 5)
            {
                // Locked before channels followed the land: rivers there keep their earlier course.
                settings.FollowLand = false;
            }

            if (settings.Version < 6)
            {
                // Locked before tiles were stitched: rivers there keep each tile's own plan at the edges.
                settings.StitchTiles = false;
            }

            if (settings.Version < 27)
            {
                // Locked before the faster land simulation: land there keeps being built step by step as before.
                settings.LandPace = 1;
            }

            if (settings.Version < 28)
            {
                // Locked before coasts came from the ocean map: coasts there keep following the simulation.
                settings.OceanCoasts = false;
            }

            if (settings.Version < 29)
            {
                // Locked before coasts wandered: coasts there keep tracing the ocean map.
                settings.WavyCoasts = false;
            }

            if (settings.Version < 84)
            {
                // Locked before tiles took over their neighbours' large rivers: rivers there stay where they were planned.
                settings.SharedCourses = false;
            }

            if (settings.Version < 83)
            {
                // Locked before mesas kept off granite: new chunks there must meet the old ones.
                settings.StepsOnBeds = false;
            }

            if (settings.Version < 81)
            {
                // Locked before plains had the map's own climate and rivers reached salt lakes: new chunks there must meet
                // the old ones.
                settings.PlainsClimate = false;
                settings.RiversReachSaltLakes = false;
            }

            if (settings.Version < 80)
            {
                // Locked before the steps and dunes of dry land faded towards valleys: new chunks there must meet the old ones.
                settings.SeamlessDryLand = false;
            }

            if (settings.Version < 79)
            {
                // Locked before the sea stood lower: new chunks there must meet the old ones.
                settings.LowSea = false;
                settings.StoryHeadroom = false;
            }

            if (settings.Version < 78)
            {
                // Locked before rivers left their gravel, soil and clay, and before cold lowlands were frozen.
                settings.RiverSoils = false;
                settings.Permafrost = false;
            }

            if (settings.Version < 77)
            {
                // Locked before gullies ended at the water below them: new chunks there must meet the old ones.
                settings.GulliesEndAtWater = false;
            }

            if (settings.Version < 76)
            {
                // Locked before gullies ran on without steps: new chunks there must meet the old ones.
                settings.SeamlessGullies = false;
            }

            if (settings.Version < 75)
            {
                // Locked before ranges stood deep inland: the land there stays as it was built.
                settings.BoldRanges = false;
            }

            if (settings.Version < 74)
            {
                // Locked before inland ground stood lower: the land there stays as it was built.
                settings.GentleHeights = false;
            }

            if (settings.Version < 73)
            {
                // Locked before riverside trees stood in order from the water: new chunks there keep the old mix.
                settings.TreesByWater = false;
            }

            if (settings.Version < 72)
            {
                // Locked before the plates laid the rock: new chunks there go on with the game's strata and ores.
                settings.PlateStrata = false;
            }

            if (settings.Version < 71)
            {
                // Locked before tiles shared the way to the sea: rivers there keep the courses they were planned with.
                settings.SharedFlow = false;
            }

            if (settings.Version < 70)
            {
                // Locked before the flats beside lakes were filled: the land there stays as it was built.
                settings.LevelShores = false;
            }

            if (settings.Version < 69)
            {
                // Locked before lakes were levelled behind the real coast: the land there stays as it was built.
                settings.CoastalRims = false;
            }

            if (settings.Version < 68)
            {
                // Locked before the land of neighbouring regions was fitted together: land there stays as it was built.
                settings.RegionalLand = false;
                settings.KeenPeaks = false;
            }

            if (settings.Version < 67)
            {
                // Locked before falls had pools: river beds there keep their depth and width.
                settings.PlungePools = false;
            }

            if (settings.Version < 66)
            {
                // Locked before uplands stood inland: the land there stays as it was built.
                settings.InlandUplands = false;
            }

            if (settings.Version < 65)
            {
                // Locked before lakes were rounded: the land there stays as it was built.
                settings.RoundLakes = false;
            }

            if (settings.Version < 64)
            {
                // Locked before flat ground lost its ridges, large rivers vanished in swallow holes and beaches were kept
                // clear of trees: land, rivers and new chunks there match the old ones.
                settings.CalmFlats = false;
                settings.WideSwallows = false;
                settings.BareBeaches = false;
            }

            if (settings.Version < 63)
            {
                // Locked before rivers were made fuller: rivers there keep their depth, so no step forms in their beds.
                settings.FullerRivers = false;
            }

            if (settings.Version < 62)
            {
                // Locked before riversides and coasts had plants of their own: new chunks there match the old ones.
                settings.RiversideForest = false;
                settings.CoastPlants = false;
            }

            if (settings.Version < 61)
            {
                // Locked before wetlands: flat wet ground there stays plain land.
                settings.WetGround = false;
            }

            if (settings.Version < 60)
            {
                // Locked before rivers made gorges, braids and oxbows: courses and water levels there stay as they were.
                settings.RiverLandforms = false;
            }

            if (settings.Version < 59)
            {
                // Locked before rain followed the land: rain there stays the game's.
                settings.LandRain = false;
            }

            if (settings.Version < 58)
            {
                // Locked before limestone country: land and streams there have none of it.
                settings.KarstLandforms = false;
            }

            if (settings.Version < 57)
            {
                // Locked before rivers knew lakes over the ocean map: planned rivers stay where they are.
                settings.WholeLakes = false;
            }

            if (settings.Version < 56)
            {
                // Locked before glaciers spared the cold lowland: it stays as they wore it.
                settings.SpareLowland = false;
            }

            if (settings.Version < 55)
            {
                // Locked before hanging valleys were kept inside their ridges: raised basins stay as they are.
                settings.ConfinedHangs = false;
            }

            if (settings.Version < 54)
            {
                // Locked before fault scarps, cuestas and escarpments: land there has none.
                settings.Escarpments = false;
            }

            if (settings.Version < 53)
            {
                // Locked before cave lava was kept to the volcanoes' vents: lava under their whole middles.
                settings.VolcanoVentLava = false;
            }

            if (settings.Version < 52)
            {
                // Locked before volcano heat was kept to their middles: lava and hot springs over their wide hot ground.
                settings.VolcanoLavaCore = false;
            }

            if (settings.Version < 51)
            {
                // Locked before bends were made irregular and courses beside shores tidied (0.9.43 and older).
                settings.IrregularBends = false;
                settings.TidyCourses = false;
            }

            if (settings.Version < 50)
            {
                // Locked before rivers were kept whole: gaps by lakes and loose ends at tile edges stay.
                settings.WholeRivers = false;
                settings.WholeBasins = false;
                settings.GorgePools = false;
            }

            if (settings.Version < 49)
            {
                // Locked before dry land had its own landforms: land there is shaped as if moist everywhere.
                settings.AridLandforms = false;
            }

            if (settings.Version < 47)
            {
                // Locked before lake bowls and story-location shores (46 is 0.9.35's): flat lake floors, old levelling.
                settings.LakeBowls = false;
                settings.StoryShores = false;
            }

            if (settings.Version < 46 || settings.Version == 47)
            {
                // Locked before cirques, hanging valleys, moraines, drumlins and eskers (before 46), or by the 0.9.36 build
                // that left them out (47): land there has none. 46 was 0.9.35's, which had them.
                settings.GlacialLandforms = false;
            }

            if (settings.Version < 45)
            {
                // Locked before pools in bends: river beds there keep their even depth.
                settings.BendPools = false;
            }

            if (settings.Version < 44)
            {
                // Locked before volcanoes stood on own land: land there has none.
                settings.Volcanoes = false;
            }

            if (settings.Version < 43)
            {
                // Locked before deeper water: rivers, lakes and seas there keep their shallower beds, and the spawn stays.
                settings.DeepWater = false;
                settings.LowSpawn = false;
            }

            if (settings.Version < 42)
            {
                // Locked before the wide windows took longer steps: land there keeps being built as before.
                settings.WidePace = 1;
            }

            if (settings.Version < 40)
            {
                // Locked before the waves shaped coasts: coasts there stay where the land simply meets the sea.
                settings.WaveCoasts = false;
            }

            if (settings.Version < 41)
            {
                // Locked before own land kept lakes above sea level: every hollow there silted up, and rivers knew no such lakes.
                settings.RaisedLakes = false;
            }

            if (settings.Version < 39)
            {
                // Locked before rivers laid down sediment: land there has no fans, fills or terraces.
                settings.Sediment = false;
            }

            if (settings.Version < 38)
            {
                // Locked before higher ground was stretched: land there keeps its lower heights.
                settings.TallLand = false;
            }

            if (settings.Version < 37)
            {
                // Locked before glaciers shaped the land: land there has none.
                settings.Fjords = false;
            }

            if (settings.Version < 36)
            {
                // Locked before the plates set the rock's hardness: land there keeps the hardness from noise.
                settings.PlateRock = false;
            }

            if (settings.Version < 35)
            {
                // Locked before the plates made the coasts: the sea there keeps coming from the game's ocean map.
                settings.PlateCoasts = false;
            }

            if (settings.Version < 34)
            {
                // Locked before rivers were routed through the ponds and lakes on low ground: courses there keep theirs.
                settings.FlowThroughLakes = false;
            }

            if (settings.Version < 33)
            {
                // Locked before rivers opened into ponds and lakes: banks there keep running through the water.
                settings.OpenIntoWater = false;
            }

            if (settings.Version < 32)
            {
                // Locked before river mouths were left open to lakes: banks there keep running out into the lake.
                settings.OpenLakeMouths = false;
            }

            if (settings.Version < 31)
            {
                // Locked before valleys had floors: land there keeps its earlier shape.
                settings.ValleyFloors = false;
            }

            if (settings.Version < 30)
            {
                // Locked before river mouths were left open to the sea: banks there keep running out into it.
                settings.OpenSeaMouths = false;
            }

            if (settings.Version < 26)
            {
                // Locked before ponds and raised lakes were banked off along rivers.
                settings.BankedPonds = false;
            }

            if (settings.Version < 25)
            {
                // Locked before hill streams needed a hollow to start in.
                settings.HollowHeads = false;
                settings.BankedLakes = false;
            }

            if (settings.Version < 23)
            {
                // Locked before short wet stretches were run through as flowing river.
                settings.MarshFlow = false;
            }

            if (settings.Version < 22)
            {
                // Locked before rivers were joined across tile corners.
                settings.JoinCorners = false;
            }

            if (settings.Version < 21)
            {
                // Locked before rivers were cut on to the real shore.
                settings.ReachShore = false;
            }

            if (settings.Version < 20)
            {
                // Locked before small streams wandered on a carrier wave.
                settings.StreamWander = false;
            }

            if (settings.Version < 19)
            {
                // Locked before meanders kept within the course's bends.
                settings.MeanderWithinBends = false;
            }

            if (settings.Version < 18)
            {
                // Locked before meanders followed the valley slope.
                settings.SlopeMeanders = false;
            }

            if (settings.Version < 17)
            {
                // Locked before rivers stopped at the shore.
                settings.EndAtShore = false;
            }

            if (settings.Version < 16)
            {
                // Locked before rivers joined lakes instead of crossing them on filled land.
                settings.RiversJoinLakes = false;
            }

            if (settings.Version < 15)
            {
                // Locked before whole-pond filling and waterfalls.
                settings.WholePonds = false;
            }

            if (settings.Version < 14)
            {
                // Locked before streams started on steep ground.
                settings.HillStreams = false;
            }

            if (settings.Version < 13)
            {
                // Locked before rivers flowed through small lakes.
                settings.SmallLakesFlow = false;
            }

            if (settings.Version < 12)
            {
                // Locked before raised ponds were filled and the fill edge wandered.
                settings.FillRaisedPonds = false;
            }

            if (settings.Version < 11)
            {
                // Locked before ponds beside rivers were filled in.
                settings.FillPonds = false;
            }

            if (settings.Version < 10)
            {
                // Locked before own rivers alongside a neighbour's were cut.
                settings.TrimAlongside = false;
                settings.SeawardDeltas = false;
            }

            if (settings.Version < 9)
            {
                // Locked before bends were eased and deltas moved to the first large lake.
                settings.LimitBends = false;
                settings.DeltasIntoFirstLake = false;
            }

            if (settings.Version < 8)
            {
                // Locked before ponds got banks: ponds there stay open to the river.
                settings.PondBanks = false;
            }

            if (settings.Version < 7)
            {
                // Locked when deltas needed 100 km² of drainage: mouths already generated there have none below that.
                settings.DeltaMinAreaKm2 = 100;
            }

            settings.Validate();
        }

        /// <summary>The own land these settings ask for.</summary>
        /// <param name="plateSea">Whether the world's sea comes from its plates.</param>
        /// <param name="landRain">Whether its rain follows the land.</param>
        /// <param name="geologicActivity">The world's own setting for geologic activity, which scales the volcanoes.</param>
        public Landscape.LandOptions LandOptions(bool plateSea, bool landRain, double geologicActivity)
        {
            return new Landscape.LandOptions
            {
                Pace = LandPace,
                WidePace = WidePace,
                OceanCoasts = OceanCoasts,
                PlateSea = plateSea,
                LandRain = landRain,
                Uplands = InlandUplands,
                ValleyFloors = ValleyFloors,
                PlateRock = PlateRock,
                Fjords = Fjords,
                SpareLowland = Fjords && SpareLowland,
                GlacialForms = Fjords && GlacialLandforms,
                ConfinedHangs = Fjords && GlacialLandforms && ConfinedHangs,
                TallLand = TallLand,
                KeenPeaks = KeenPeaks,
                GentleHeights = GentleHeights,
                BoldRanges = TallLand && GentleHeights && BoldRanges,
                PlainsClimate = PlainsClimate,
                SeamlessGullies = SeamlessGullies,
                GulliesEndAtWater = GulliesEndAtWater,
                SeamlessDryLand = ValleyFloors && SeamlessDryLand,
                StepsOnBeds = PlateRock && PlateStrata && StepsOnBeds,
                RiverSoils = Sediment && ValleyFloors && RiverSoils,
                Permafrost = ValleyFloors && Permafrost,
                Sediment = Sediment,
                Lakes = RaisedLakes,
                DeepWater = DeepWater,
                LakeBowls = LakeBowls,
                RoundLakes = RoundLakes,
                CoastalRims = CoastalRims,
                LevelShores = LevelShores,
                AridForms = AridLandforms,
                Scarps = PlateRock && Escarpments,
                Limestone = PlateRock && KarstLandforms,
                PlateStrata = PlateRock && PlateStrata,
                Wetlands = ValleyFloors && WetGround,
                RidgelessFlats = CalmFlats,
                Regional = RegionalLand,
                WaveCoasts = WaveCoasts,
                WavyCoasts = WavyCoasts,
                VolcanoAmount = Volcanoes && PlateCoasts ? Landscape.Volcanoes.AmountFor(VolcanoAmount, geologicActivity) : 0,
            };
        }

        public override string ToString()
        {
            return $"{(OwnTerrain ? "own terrain, " : string.Empty)}rivers {(CarveRivers ? "on" : "off")}, from {MinDrainageKm2:0.##} km² of drainage{(HillStreams ? " (less on steep ground)" : string.Empty)}, width x{WidthScale:0.##}, tiles {TileSize} blocks with {Halo}-block margin, {CellSize}-block routing cells, erosion x{ErosionStrength:0.##} (cuts up to {MaxCutDepth} blocks), deltas {(Deltas ? $"from {DeltaMinAreaKm2:0.##} km²" : "off")}, lakes {(LakesDrain ? "drain to the sea" : "end rivers")}, channels {(FollowLand ? "follow low ground" : "keep the planned course")}, tiles {(StitchTiles ? "stitched at their edges" : "planned on their own")}, ponds beside rivers {(FillPonds ? (FillRaisedPonds ? (SmallLakesFlow ? "filled in, raised ones too, rivers flow through small lakes" : "filled in, raised ones too") : "filled in at sea level") : PondBanks ? "banked off" : "open")}, bends {(LimitBends ? "at least 2 widths" : "not limited")}, deltas {(DeltasIntoFirstLake ? "into the first large lake or sea" : "at the last land")}, hill streams {(HillStreams ? (HollowHeads ? "on, from hollows" : "on") : "off")}, ponds {(WholePonds ? "filled whole near rivers, with waterfalls" : "filled by band")}, rivers {(RiversJoinLakes ? "join lakes and leave at their outlets" : "cross small lakes on filled land")}{(EndAtShore ? ", end at the shore" : string.Empty)}, meanders {(SlopeMeanders ? "wide on lowland, small streams wander" : "narrow")}{(MeanderWithinBends ? " within the course's bends" : string.Empty)}{(StreamWander ? ", small streams wander as far as real ones" : string.Empty)}{(EndAtShore && ReachShore ? ", rivers cut on to the real shore" : string.Empty)}{(StitchTiles && JoinCorners ? ", rivers joined across tile corners" : string.Empty)}{(EndAtShore && MarshFlow ? ", rivers run on through marsh pools" : string.Empty)}{(OwnTerrain && BankedLakes ? ", lakes banked off beside rivers" : string.Empty)}{(BankedPonds ? ", pond edges on banks filled" : string.Empty)}{(OwnTerrain && LandPace > 1 ? $", land simulated {LandPace} times faster" : string.Empty)}{(OwnTerrain && WidePace > 1 ? $", wide land {WidePace} times faster" : string.Empty)}{(OwnTerrain && OceanCoasts ? ", coasts from the ocean map" : string.Empty)}{(OwnTerrain && PlateCoasts ? ", continents and coasts from the plates" : string.Empty)}{(OwnTerrain && PlateCoasts && LandRain ? ", rain that follows the land" : string.Empty)}{(OwnTerrain && PlateCoasts && InlandUplands ? ", hill country inland" : string.Empty)}{(OwnTerrain && PlateRock ? (PlateStrata ? ", rock and ores from the plates" : ", rock hardness from the plates") : string.Empty)}{(OwnTerrain && Fjords ? ", ice-age glaciers and fjords" : string.Empty)}{(OwnTerrain && Fjords && GlacialLandforms ? ", cirques, hanging valleys, moraines, drumlins and eskers" : string.Empty)}{(OwnTerrain && AridLandforms ? (RaisedLakes ? ", dry landforms (mesas, canyons, dunes, closed basins)" : ", dry landforms (mesas, canyons, dunes)") : string.Empty)}{(OwnTerrain && ValleyFloors && AridLandforms && SeamlessDryLand ? ", no walls of rock and sand beside dry valleys" : string.Empty)}{(OwnTerrain && PlateRock && PlateStrata && AridLandforms && StepsOnBeds ? ", mesas on bedded rock only" : string.Empty)}{(OwnTerrain && PlateRock && Escarpments ? ", fault scarps, cuestas and escarpments" : string.Empty)}{(OwnTerrain && PlateRock && KarstLandforms ? ", limestone country (sinkholes, towers, sinking streams)" : string.Empty)}{(OwnTerrain && ValleyFloors && WetGround ? ", wetlands (swamps, marshes, fens, bogs, salt marshes, mangroves)" : string.Empty)}{(OwnTerrain && Sediment && ValleyFloors && RiverSoils ? ", gravel fans, floodplains of soil and clay" : string.Empty)}{(OwnTerrain && ValleyFloors && Permafrost ? ", permafrost in cold lowlands" : string.Empty)}{(OwnTerrain && ValleyFloors && CalmFlats ? ", flat ground without ridges" : string.Empty)}{(OwnTerrain && PlateRock && KarstLandforms && WideSwallows ? ", streams led to their swallow holes" : string.Empty)}{(OwnTerrain && PlateCoasts && WaveCoasts && BareBeaches ? ", beaches clear of trees" : string.Empty)}{(OwnTerrain && TallLand ? (GentleHeights ? (BoldRanges ? ", tall land over low plains, ranges inland too" : ", tall land over low plains") : KeenPeaks ? ", tall land with peaks" : ", tall land") : string.Empty)}{(OwnTerrain && RegionalLand ? ", regions fitted together" : string.Empty)}{(OwnTerrain && Sediment ? ", river sediment (fans, floodplains, terraces)" : string.Empty)}{(OwnTerrain && RaisedLakes ? (WholeLakes ? ", lakes above sea level (kept whole over the ocean map)" : ", lakes above sea level") : string.Empty)}{(DeepWater ? ", deep water (full river channels, deeper lakes and seas)" : string.Empty)}{(OwnTerrain && LowSpawn ? ", spawn on low ground" : string.Empty)}{(OwnTerrain && LowSea ? ", a low sea under taller mountains" : string.Empty)}{(BendPools ? ", pools in bends" : string.Empty)}{(WholeRivers ? ", rivers kept whole by lakes and tile edges" : string.Empty)}{(OwnTerrain && WholeBasins ? ", rivers sized by their whole basin" : string.Empty)}{(OwnTerrain && RegionalLand && WholeBasins && SharedFlow ? (StitchTiles && SharedCourses ? ", one way to the sea for all tiles, large rivers carried on from tile to tile" : ", one way to the sea for all tiles") : string.Empty)}{(FullerRivers ? ", rivers at least as deep as suits their width" : string.Empty)}{(DepthScale != 1 ? $", rivers x{DepthScale:0.##} deep" : string.Empty)}{(GorgePools ? ", deep narrow reaches in gorges" : string.Empty)}{(RiverLandforms ? ", gorges, braided reaches and oxbow lakes" : string.Empty)}{(RiverLandforms && PlungePools ? ", plunge pools under waterfalls" : string.Empty)}{(IrregularBends ? ", irregular bends" : string.Empty)}{(CarveRivers && RiversideForest ? (TreesByWater ? ", riverside forest in order from the water" : ", riverside forest") : string.Empty)}{(OwnTerrain && PlateCoasts && WaveCoasts && CoastPlants ? ", coast plants" : string.Empty)}{(OwnTerrain && PlainsClimate ? ", plains as warm and dry as the world is set to" : string.Empty)}{(OwnTerrain && AridLandforms && RiversReachSaltLakes ? ", rivers run into salt lakes" : string.Empty)}{(WholeRivers && TidyCourses ? ", only short shore crossings cut" : string.Empty)}{(OwnTerrain && RaisedLakes && LakeBowls ? ", sloping lake beds" : string.Empty)}{(OwnTerrain && RaisedLakes && RoundLakes ? ", rounded lake shores" : string.Empty)}{(OwnTerrain && RaisedLakes && PlateCoasts && CoastalRims ? ", lakes held back from the sea by dry land" : string.Empty)}{(OwnTerrain && StoryShores ? ", lakes kept beside story locations" : string.Empty)}{(OwnTerrain && PlateCoasts && WaveCoasts ? ", coasts shaped by waves (beaches, cliffs, barriers, estuaries)" : string.Empty)}{(OwnTerrain && PlateCoasts && Volcanoes && VolcanoAmount > 0 ? $", volcanoes x{VolcanoAmount:0.##}{(VolcanoLavaCore ? (VolcanoVentLava ? " (cave lava only under their vents)" : " (cave lava only under their middles)") : string.Empty)}" : string.Empty)}{(OwnTerrain && WavyCoasts ? ", wavy coasts" : string.Empty)}{(OpenSeaMouths ? ", mouths open into the sea" : string.Empty)}{(FlowThroughLakes ? ", rivers routed through lakes on low ground" : string.Empty)}{(OpenIntoWater ? ", rivers open into ponds and lakes" : EndAtShore && ReachShore && MarshFlow && OpenLakeMouths ? ", mouths open into lakes" : string.Empty)}{(OwnTerrain && ValleyFloors ? ", valleys with floors" : string.Empty)}";
        }
    }
}
