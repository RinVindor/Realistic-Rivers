using System;
using System.Linq;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Vanilla;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// The mod's own land for the terrain filler: the simulated landscape (<see cref="LandscapeWorld"/>) with the sea
    /// taken from the game's ocean map (made from the plates on worlds that use <see cref="Continents"/>), fitted to the world's height, with a little block-scale roughness on top.
    /// </summary>
    public sealed class SimulatedLand : IDisposable, Karst.IKarstGround, Wetlands.IWetlandGround, Alluvium.IAlluvialGround
    {
        /// <summary>Climate map cells kept before starting afresh; about 10 MB.</summary>
        private const int MostClimateCells = 200000;

        /// <summary>Ocean depth, in blocks as the game scales its ocean map, above which the simulation treats a place as open sea.</summary>
        public const double SeaDepthBlocks = 6;

        /// <summary>Share of a fjord (see <see cref="LandscapeWorld.ShapedWithFjords"/>) from which a column below sea level is fjord water.</summary>
        private const double FjordShare = 0.25;

        /// <summary>Deepest sea floor, as a share of the sea level's height above the world's floor.</summary>
        private const double DeepestFloorShare = 0.4;

        /// <summary>Height above a valley floor, in blocks, from which the land has its full block-scale roughness.</summary>
        private const double ReliefForFullDetail = 4;

        /// <summary>Height of the ridge detail on high ground well above valley floors, in blocks.</summary>
        private const double RidgeDetail = 3;

        /// <summary>
        /// Slope, as rise over run, up to which land carries no ridge detail on worlds with <see cref="calmFlats"/>: on
        /// flatter ground the ridges close off shallow hollows, which the game fills with standing water.
        /// </summary>
        private const double RidgelessSlope = 0.04;

        /// <summary>Slope from which land carries the full ridge detail: from about there water finds its way down between the ridges.</summary>
        private const double FullRidgeSlope = 0.12;

        private readonly int seaLevel;
        private readonly int mapSizeY;
        private readonly double verticalScale;
        private readonly LandOptions options;
        private readonly float oceanBlocksPerUnit;
        private readonly ThreadLocal<WorldgenNoiseSet> noiseSets;
        private readonly Continents plateOceans;
        private readonly Rainfall landRain;
        private readonly GroundSlope calmFlats;
        private readonly Gullies gullies;
        private readonly bool gulliesEndAtWater;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, int> craterLevels = new System.Collections.Concurrent.ConcurrentDictionary<long, int>();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, double> volcanoFloors = new System.Collections.Concurrent.ConcurrentDictionary<long, double>();

        /// <summary>The game's climate map cells read so far: the glaciers, dry land, karst and wetlands ask for the same ones, and each read makes tens of kilobytes of passing arrays.</summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, int> climateCells = new System.Collections.Concurrent.ConcurrentDictionary<long, int>();

        /// <summary>How far beyond a layered scarp's face, in blocks, its rock is laid in layers.</summary>
        private const double FaceRockMargin = 16;

        /// <summary>No crater lake (see <see cref="CraterLevel"/>).</summary>
        private const int NoLake = int.MinValue;

        /// <summary>Share of the room above sea level up to which volcanoes stand at their full height; higher summits are eased down to fit.</summary>
        private const double VolcanoKneeShare = 0.92;

        /// <param name="settings">The game's world generation settings, read by the river planner.</param>
        /// <param name="options">What the land is made of (see <see cref="Planner.WorldRiverSettings.LandOptions"/>).</param>
        public SimulatedLand(VanillaWorldgenSettings settings, LandOptions options)
        {
            this.options = options;
            Seed = settings.Seed;
            seaLevel = settings.SeaLevel;
            mapSizeY = settings.MapSizeY;
            verticalScale = mapSizeY / 256.0;

            oceanBlocksPerUnit = settings.OceanBlocksPerUnit;
            noiseSets = new ThreadLocal<WorldgenNoiseSet>(() => new WorldgenNoiseSet(settings), false);
            plateOceans = settings.PlateOceans;
            landRain = settings.LandRain;
            var plates = new Plates(settings.Seed, settings.LandformScale, options.Regional);
            Bedrock bedrock = options.PlateRock ? new Bedrock(plates, settings.PlateOceans, settings.Seed, options.Regional) : null;
            RockLayers = options.PlateStrata && bedrock != null ? new RockLayers(settings.Seed, bedrock, settings.PlateOceans, verticalScale) : null;
            Scarps faces = options.Scarps && bedrock != null ? new Scarps(settings.Seed, plates, settings.PlateOceans, bedrock, options.TallLand && options.GentleHeights) : null;
            Glaciers glaciers = options.Fjords ? new Glaciers(SeaLevelTemperature, Relief.Scale(mapSizeY, Gentle), options.TallLand, options.SpareLowland, options.GentleHeights) : null;
            Aridity aridity = options.AridForms ? new Aridity(SeaLevelClimate, bedrock, settings.Seed) : null;
            World = new LandscapeWorld(settings.Seed, settings.LandformScale, SeaMask, options, settings.PlateOceans, bedrock, glaciers, aridity, faces, options.CoastalRims && plateOceans != null ? LeftBySea : null);
            gulliesEndAtWater = options.GulliesEndAtWater;
            if (Gentle && World.Valleys)
            {
                gullies = new Gullies(settings.Seed, mapSizeY - Headroom - seaLevel, (x, z) => World.Shaped(x, z).Ground, Fit, options.BoldRanges, options.SeamlessGullies);
            }

            if (options.RidgelessFlats && World.Valleys)
            {
                calmFlats = new GroundSlope((x, z) => Fit(Math.Max(World.At(x, z).Ground, 0)));
            }

            if (aridity != null)
            {
                Dry = new DryLand(World, settings.Seed, verticalScale, Fit, options.StepsOnBeds ? RockLayers : null);
                StepsOnBeds = options.StepsOnBeds && RockLayers != null;
            }
            if (World.GlacialForms)
            {
                LandscapeWorld world = World;
                Deposits = new GlacialDeposits(settings.Seed, (x, z) => (world.IceAt(x, z), world.Shaped(x, z).Ground), verticalScale);
            }

            Pace = options.Pace;
            if (options.WaveCoasts && plateOceans != null)
            {
                Continents continents = plateOceans;
                Shores = new Shores(settings.Seed, ShoreGrid, (x, z) => continents.SeaValueAt(x, z), options.ValleyFloors ? World.StreamAt : null);
            }

            if (options.VolcanoAmount > 0 && plateOceans != null)
            {
                Volcanoes = new Volcanoes(settings.Seed, plateOceans, verticalScale, options.VolcanoAmount, VolcanoSiteAllowed);
            }

            if (options.Limestone && bedrock != null && World.Valleys)
            {
                Karst = new Karst(settings.Seed, bedrock, aridity, SeaLevelTemperature, verticalScale, this);
            }

            if (options.Wetlands && World.Valleys)
            {
                Wetlands = new Wetlands(settings.Seed, verticalScale, this);
            }

            var lowlands = new LowlandMap(this);
            Alluvium = options.RiverSoils && World.Valleys ? new Alluvium(settings.Seed, lowlands, this) : null;
            FrozenGround = options.Permafrost && World.Valleys ? new FrozenGround(settings.Seed, verticalScale, lowlands, World.StreamAt) : null;
        }

        /// <summary>Whether any wetland may lie in a square of blocks: a quick look before every column is read.</summary>
        public bool MayHoldWetlands(int minX, int minZ, int size)
        {
            if (Wetlands == null)
            {
                return false;
            }

            if (Wetlands.MayTouch(minX, minZ, size))
            {
                return true;
            }

            if (Shores != null)
            {
                foreach ((int dx, int dz) in new[] { (0, 0), (size, 0), (0, size), (size, size), (size / 2, size / 2) })
                {
                    Shores.Setting setting = Shores.SettingAt(minX + dx, minZ + dz);
                    if (setting.Near && setting.Inland < Landscape.Wetlands.MarshInland + size && setting.Inland > -Landscape.Wetlands.MarshSeaward - size)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The swamps, marshes, fens, bogs, salt marshes and mangroves on the land, or null on worlds without them.</summary>
        public Wetlands Wetlands { get; }

        /// <summary>The gravel, soil and clay rivers left on the land they built, or null on worlds without them.</summary>
        public Alluvium Alluvium { get; }

        /// <summary>The frozen ground of cold lowlands, or null on worlds without it.</summary>
        public FrozenGround FrozenGround { get; }

        /// <summary>What rivers and frost made of a column's ground, below its surface.</summary>
        public struct Layers
        {
            /// <summary>Y of the top solid block the layers are counted from.</summary>
            public int Ground;

            public Alluvium.Column River;

            public FrozenGround.Column Frost;
        }

        /// <summary>Whether any <see cref="Layers"/> may lie in a square of blocks: a quick look before every column is read.</summary>
        public bool MayHoldLayers(int minX, int minZ, int size)
        {
            return (Alluvium?.MayTouch(minX, minZ, size) ?? false) || (FrozenGround?.MayTouch(minX, minZ, size) ?? false);
        }

        /// <summary>What rivers and frost made of a column's ground; nothing where another landform holds it.</summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="column">The column as <see cref="Read"/> gives it.</param>
        public Layers LayersAt(int x, int z, in Built column)
        {
            var layers = new Layers { Ground = column.Ground };
            bool taken = column.Shore != Landscape.Shores.Material.None || column.Rock != Landscape.Volcanoes.Rock.None || column.Arid != DryLand.Form.None
                || (column.StrataDepth > 0 && !column.Limestone) || column.SandDepth > 0 || column.Karst != Landscape.Karst.Kind.None
                || column.Wetland.Kind != Landscape.Wetlands.Kind.None || column.LakeTop > column.Ground || column.SeaWater || column.Ground < seaLevel - 1;
            if (!taken)
            {
                layers.River = Alluvium?.At(x, z) ?? default;
                layers.Frost = FrozenGround?.At(x, z) ?? default;
            }

            return layers;
        }

        /// <summary>The land's height above sea level in blocks, without coasts and landforms laid over it, and the climate at sea level, at a block position.</summary>
        public (double Height, double Rain, double Temperature) Site(int x, int z)
        {
            (double rain, double temperature) = SeaLevelClimate(x, z);
            return (((Karst.IKarstGround)this).Look(x, z).Height, rain, temperature);
        }

        /// <summary>Limestone country's landforms (sinkholes, towers, sinking streams), or null on worlds without them.</summary>
        public Karst Karst { get; }

        /// <summary>The rock the plates lay under the land, or null on worlds that keep the game's strata.</summary>
        public RockLayers RockLayers { get; }

        /// <summary>Dry land's landforms (stepped rock, dunes, closed basins' floors), or null on worlds without them.</summary>
        public DryLand Dry { get; }

        /// <summary>Stepped layers take the place of bedded rock only; granite and other old rock under them stays.</summary>
        public bool StepsOnBeds { get; }

        /// <summary>The stepped layers of dry land's flat-lying rock, or null on worlds without dry landforms.</summary>
        public Mesas Mesas => Dry?.Mesas;

        /// <summary>The volcanoes on the land, or null on worlds without them.</summary>
        public Volcanoes Volcanoes { get; }

        /// <summary>The drumlins and eskers the ice left, or null on worlds without them.</summary>
        public GlacialDeposits Deposits { get; }

        /// <summary>
        /// The glacial landform at a column, if any: a cirque, hanging valley or moraine of the tiles, or a drumlin or
        /// esker laid on top (reported as <see cref="GlacialLandforms.Form"/> values above <see cref="GlacialLandforms.Form.Moraine"/>:
        /// 4 drumlin, 5 esker). None on worlds without glacial landforms.
        /// </summary>
        public int GlacialAt(int x, int z)
        {
            if (!World.GlacialForms)
            {
                return 0;
            }

            if (Deposits != null)
            {
                GlacialDeposits.Kind kind = DepositAt(x, z, World.ShapedWithFjords(x, z)).Kind;
                if (kind != GlacialDeposits.Kind.None)
                {
                    return 3 + (int)kind;
                }
            }

            return (int)World.GlacialFormAt(x, z);
        }

        /// <summary>
        /// The drumlin or esker at a column, in world blocks: only on dry land outside lakes and fjords, fading out beside
        /// streams (which have cut through them).
        /// </summary>
        private GlacialDeposits.Column DepositAt(int x, int z, (double Ground, double Lake, double Relief, double Fjord) shaped)
        {
            if (Deposits == null || shaped.Ground < 1 || shaped.Lake > shaped.Ground + 0.01 || shaped.Fjord > FjordShare)
            {
                return default;
            }

            GlacialDeposits.Column column = Deposits.At(x, z);
            if (column.Raise <= 0)
            {
                return column;
            }

            (double distance, double area) = World.Valleys ? World.StreamAt(x, z) : (double.MaxValue, 0);
            if (area > 0)
            {
                // Streams have cut a gap as wide as a few times their channel.
                double gap = 6 + 4 * Math.Sqrt(area);
                double keep = Math.Clamp((distance - gap) / 24, 0, 1);
                column.Raise *= keep * keep * (3 - 2 * keep);
                if (column.Raise < 0.5)
                {
                    column.Kind = GlacialDeposits.Kind.None;
                }
            }

            return column;
        }

        /// <summary>The coasts the waves shape, or null on worlds without them.</summary>
        public Shores Shores { get; }

        /// <summary>World seed the land is made from.</summary>
        public int Seed { get; }

        /// <summary>Simulated time per tile step.</summary>
        public int Pace { get; }

        /// <summary>The simulated landscape.</summary>
        public LandscapeWorld World { get; }

        /// <summary>
        /// Ground height of a column (the top solid block), in blocks.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="oceanBlocks">The game's ocean value at the column, scaled to blocks as the game scales it.</param>
        /// <param name="shores">
        /// Whether what is laid over the planned land is included: the waves' coasts (see <see cref="Shores"/>), and
        /// limestone country's sinkholes and towers (see <see cref="Karst"/>), where the world has them.
        /// </param>
        public int HeightAt(int x, int z, double oceanBlocks, bool shores = true)
        {
            return Column(x, z, oceanBlocks, shores).Ground;
        }

        /// <summary>
        /// Ground height of a column from the wide layer alone, for where the land proper cannot be built; just above the
        /// sea where the wide layer cannot be either.
        /// </summary>
        public int RoughHeight(int x, int z, double oceanBlocks)
        {
            double floor;
            try
            {
                floor = seaLevel + Fit(Math.Max(World.WideAt(x, z), 0)) - oceanBlocks;
            }
            catch (Exception)
            {
                floor = seaLevel + 1 - oceanBlocks;
            }

            return (int)Math.Clamp(Math.Round(floor), seaLevel * DeepestFloorShare, mapSizeY - Headroom);
        }

        /// <summary>
        /// Ground height of a column and the top of any lake water over it (equal to the ground when there is none), in
        /// blocks; whether water over it is the sea's although the ocean map may call it land (a fjord: a valley glaciers
        /// carved below sea level; or a shore the waves shaped: a lagoon, an estuary, a beach's shoreface); and what the
        /// waves laid on top of it.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="oceanBlocks">The game's ocean value at the column, scaled to blocks as the game scales it.</param>
        /// <param name="shores">
        /// Whether what is laid over the planned land is included: the waves' coasts (see <see cref="Shores"/>), and
        /// limestone country's sinkholes and towers (see <see cref="Karst"/>), where the world has them.
        /// </param>
        public (int Ground, int LakeTop, bool SeaWater, Shores.Material Shore) Column(int x, int z, double oceanBlocks, bool shores = true)
        {
            Built built = Build(x, z, oceanBlocks, shores, true);
            return (built.Ground, built.LakeTop, built.SeaWater, built.Shore);
        }

        /// <summary>
        /// Everything the land says about a column (see <see cref="Built"/>): what <see cref="Column"/> gives, the volcanic
        /// rock of its top blocks, if a volcano stands there (see <see cref="Landscape.Volcanoes"/>; loose cinder on young
        /// cinder cones is laid as shingle), and what dry land made of it (salt lakes, layered rock, closed basins).
        /// </summary>
        /// <param name="shores">
        /// Whether what is laid over the planned land is included: the waves' coasts (see <see cref="Shores"/>), and
        /// limestone country's sinkholes and towers (see <see cref="Karst"/>), where the world has them.
        /// </param>
        public Built Read(int x, int z, double oceanBlocks, bool shores = true)
        {
            return Build(x, z, oceanBlocks, shores, true);
        }

        /// <summary>A column's ground (in blocks) and the coastal landform it is part of, if any (see <see cref="Landscape.Shores.Feature"/>).</summary>
        public (int Ground, Shores.Feature Feature) ShoreAt(int x, int z, double oceanBlocks)
        {
            Built built = Build(x, z, oceanBlocks, true, true);
            return (built.Ground, built.Feature);
        }

        /// <summary>A block column of the land (see <see cref="Read"/>).</summary>
        public struct Built
        {
            /// <summary>Y of the top solid block.</summary>
            public int Ground;

            /// <summary>Y of the top water block of a lake above sea level over the column, or <see cref="Ground"/> where there is none.</summary>
            public int LakeTop;

            /// <summary>Whether water over the column is the sea's although the ocean map may call it land (fjords, lagoons, estuaries).</summary>
            public bool SeaWater;

            /// <summary>What the waves (or a dry basin's floor) laid on top.</summary>
            public Shores.Material Shore;

            /// <summary>The coastal landform the column is part of.</summary>
            public Shores.Feature Feature;

            /// <summary>The volcanic rock of the column's top blocks.</summary>
            public Volcanoes.Rock Rock;

            /// <summary>How deep that volcanic rock reaches, in blocks.</summary>
            public int RockDepth;

            /// <summary>Whether the lake over the column is a closed basin's salt lake (salt water, not fresh).</summary>
            public bool SaltLake;

            /// <summary>Whether the column is a closed basin's floor or salt lake, where rivers end (see <see cref="Planner.GroundColumn.Closed"/>).</summary>
            public bool Closed;

            /// <summary>How deep, in blocks, the column's rock is laid in the layers of <see cref="Landscape.Mesas"/> (0 where it is not).</summary>
            public int StrataDepth;

            /// <summary>Whether that depth of rock is limestone (see <see cref="Landscape.Karst"/>) instead of those layers.</summary>
            public bool Limestone;

            /// <summary>The limestone landform the column is part of.</summary>
            public Karst.Kind Karst;

            /// <summary>The wetland the column is part of (see <see cref="Landscape.Wetlands"/>).</summary>
            public Wetlands.Column Wetland;

            /// <summary>How deep, in blocks, a dune's sand reaches from the column's top (0 where no dune stands).</summary>
            public int SandDepth;

            /// <summary>The dry landform the column is part of, for reports and searches.</summary>
            public DryLand.Form Arid;
        }

        private Built Build(int x, int z, double oceanBlocks, bool shores, bool craterLakes)
        {
            (double ground, double lake, double relief, double fjordShare, double lakeNearby, double aboveWater) = World.ShapedWithShores(x, z);
            bool fjord = ground < -LandscapeWorld.FjordDepth && fjordShare > FjordShare;

            // With coasts from the ocean map, the simulated sea floor (and the dip it leaves in the land beside it) is
            // left out: the land meets sea level and the game's ocean value alone makes the coast and the depth. Fjords
            // keep their floor below sea level.
            double fitted = Fit(World.DryLand && !fjord ? Math.Max(ground, 0) : ground);
            double roughness = 0;
            double above = gulliesEndAtWater ? aboveWater : relief;
            fitted -= gullies?.CutAt(x, z, ground, fitted, above) ?? 0;

            // Wetlands lie on smooth ground, so their pools spread instead of filling single holes.
            Wetlands.Column wetland = default;
            if (Wetlands != null && shores && !fjord && ground > 0 && lake <= ground + 0.01)
            {
                wetland = Wetlands.At(x, z);
            }

            if (ground > 1)
            {
                // Block-scale roughness on land, a little more on slopes' scale of hills, none near the water line.
                double bumps = 1.6 * (ValueNoise.Sample(Seed + 611, x, z, 28) - 0.5) + 0.8 * (ValueNoise.Sample(Seed + 612, x, z, 11) - 0.5);
                double share = Math.Min(1, (ground - 1) / 4);
                if (World.Valleys)
                {
                    // Valley floors stay smooth; the roughness, and a little ridge detail, grow with height above the floor.
                    share = Math.Min(share, above / ReliefForFullDetail);
                    double ridges = Math.Min(1, above / (4 * ReliefForFullDetail)) * RidgeShare(x, z);
                    if (ridges > 0)
                    {
                        double ridge = 1 - Math.Abs(2 * ValueNoise.Sample(Seed + 613, x, z, 52) - 1);
                        bumps += RidgeDetail * (ridge - 0.5) * ridges;
                    }
                }

                roughness = bumps * Math.Max(0, share) * (1 - 0.75 * wetland.Share);
                if (ground >= lakeNearby && fitted + roughness < Fit(lakeNearby))
                {
                    // The hollows of dry land beside a lake would lie below its water.
                    roughness = Fit(lakeNearby) - fitted;
                }

                fitted += roughness;
            }

            // Drumlins and eskers stand on the land the ice flowed over.
            if (Deposits != null)
            {
                double deposit = DepositAt(x, z, (ground, lake, relief, fjordShare)).Raise;
                fitted += deposit;
                if (deposit > 0.5)
                {
                    wetland = default;
                }
            }

            if (FrozenGround != null && !fjord && ground > 1 && lake <= ground + 0.01)
            {
                double pingo = FrozenGround.PingoAt(x, z).Raise;
                fitted += pingo;
                if (pingo > 0.5)
                {
                    wetland = default;
                }
            }

            // Dry land: layered rock stepped into cliffs and benches, dunes on the sand seas, closed basins' floors.
            DryLand.Column dry = default;
            if (Dry != null && !fjord && ground > 0.5)
            {
                dry = Dry.At(x, z, ground, lake, relief, fitted, roughness, options.SeamlessDryLand ? aboveWater : double.NaN);
                fitted = dry.Height;
            }

            // The faces of cuestas and escarpments show the layers of rock that hold them up.
            if (Dry != null && dry.StrataDepth == 0 && dry.Sand <= 0 && World.Scarps != null && !fjord && ground > 0.5)
            {
                (Scarps.Scarp scarp, double across, double height) = World.ScarpAt(x, z);
                if (scarp != null && scarp.Kind != Scarps.Kind.Fault && Math.Abs(across) < scarp.FaceHalf + FaceRockMargin)
                {
                    dry.StrataDepth = (int)Math.Ceiling(height * verticalScale) + 4;
                }
            }

            // Near and under the sea the game's ocean map deepens the floor, as in the game's own terrain.
            double floor = seaLevel + fitted - oceanBlocks;
            bool seaWater = fjord;

            // Volcanoes stand on the land (and rise from the sea floor), before the waves shape the coast around them.
            Volcanoes.Column volcano = default;
            if (Volcanoes != null && !fjord)
            {
                volcano = Volcanoes.At(x, z);
                if (volcano.Flatten > 0)
                {
                    floor += volcano.Flatten * (VolcanoFloor(volcano.Volcano) - floor);
                }

                if (volcano.Raise != 0)
                {
                    floor += EaseUnderTop(floor + volcano.Raise) - EaseUnderTop(floor);
                }
            }

            Shores.Material material = dry.Material;
            Shores.Feature feature = Landscape.Shores.Feature.None;
            if (shores && Shores != null && !fjord)
            {
                Shores.Column shore = Shores.At(x, z, floor - seaLevel);
                floor = seaLevel + shore.Ground;
                seaWater = shore.Sea;
                if (shore.Material != Landscape.Shores.Material.None || shore.Feature != Landscape.Shores.Feature.None)
                {
                    material = shore.Material;
                }

                feature = shore.Feature;

                if (Wetlands != null && volcano.Raise == 0 && dry.StrataDepth == 0)
                {
                    // Sheltered coasts: salt marsh or mangrove at the level of the sea, over the calm shore.
                    Wetlands.Column coast = Wetlands.Coast(x, z, shore.Ground, Shores.SettingAt(x, z));
                    if (coast.Kind != Landscape.Wetlands.Kind.None)
                    {
                        wetland = coast;
                        floor = seaLevel + coast.Height;
                        seaWater = seaWater || coast.Height < Landscape.Shores.Water;
                        material = Landscape.Shores.Material.None;
                        feature = coast.Kind == Landscape.Wetlands.Kind.Mangrove ? Landscape.Shores.Feature.Mangrove : Landscape.Shores.Feature.SaltMarsh;
                    }
                }
            }

            // Limestone country: sinkholes, towers and swallow holes, not on volcanoes.
            var karst = new Karst.Column { Pond = Landscape.Karst.NoPond };
            if (Karst != null && !fjord && volcano.Rock == Landscape.Volcanoes.Rock.None && volcano.Raise == 0)
            {
                karst = Karst.At(x, z, shores);
                if (karst.Raise > 0)
                {
                    floor += EaseUnderTop(floor + karst.Raise) - EaseUnderTop(floor);
                }
                else
                {
                    floor += karst.Raise;
                }

                if (Math.Abs(karst.Raise) > 1)
                {
                    material = Landscape.Shores.Material.None;
                    feature = Landscape.Shores.Feature.None;
                }
            }

            int groundY = (int)Math.Clamp(Math.Round(floor), seaLevel * DeepestFloorShare, mapSizeY - Headroom);
            int lakeTop = groundY;
            if (World.Lakes ? lake > ground && lake > 0 && !seaWater : lake > ground + 0.75 && ground > 0)
            {
                lakeTop = Math.Max(groundY, (int)Math.Floor(seaLevel + Fit(lake)));
            }

            if (craterLakes && volcano.InCrater && World.Lakes && !seaWater)
            {
                int level = CraterLevel(volcano.Volcano);
                if (level > groundY)
                {
                    lakeTop = Math.Max(lakeTop, level);
                }
            }

            if (karst.Pond != Landscape.Karst.NoPond && World.Lakes && !seaWater)
            {
                lakeTop = Math.Max(lakeTop, seaLevel + karst.Pond);
            }

            Volcanoes.Rock rock = volcano.Rock;
            if (volcano.Scoria && material == Landscape.Shores.Material.None && lakeTop == groundY && groundY >= seaLevel)
            {
                material = Landscape.Shores.Material.Gravel;
            }

            bool saltLake = dry.Basin == Basins.Part.Lake && lakeTop > groundY;
            bool closed = !seaWater && (dry.Basin == Basins.Part.Playa || dry.Basin == Basins.Part.Lake);
            if (material == Landscape.Shores.Material.Playa && lakeTop > groundY)
            {
                // Under water the floor keeps the ground the land would have.
                material = Landscape.Shores.Material.None;
            }

            // Limestone goes down from the land's own surface, so a tower is limestone to below its foot.
            int strataDepth = rock == Landscape.Volcanoes.Rock.None && groundY >= seaLevel ? dry.StrataDepth : 0;
            bool limestone = strataDepth == 0 && karst.RockDepth > 0;
            if (limestone)
            {
                strataDepth = karst.RockDepth + (int)Math.Ceiling(Math.Max(0, karst.Raise));
            }

            // Nothing else may hold the ground, or have dried it out from below.
            bool coastal = wetland.Kind == Landscape.Wetlands.Kind.SaltMarsh || wetland.Kind == Landscape.Wetlands.Kind.Mangrove;
            if (wetland.Kind != Landscape.Wetlands.Kind.None
                && (rock != Landscape.Volcanoes.Rock.None || volcano.Raise != 0 || Math.Abs(karst.Raise) > 0.5 || dry.Form != DryLand.Form.None || lakeTop > groundY
                    || (!coastal && (limestone || groundY < seaLevel || material != Landscape.Shores.Material.None))))
            {
                wetland = default;
            }

            return new Built
            {
                Wetland = wetland,
                Limestone = limestone,
                Karst = karst.Kind,
                Ground = groundY,
                LakeTop = lakeTop,
                SeaWater = seaWater,
                Shore = material,
                Feature = feature,
                Rock = rock,
                RockDepth = volcano.RockDepth,
                SaltLake = saltLake,
                Closed = closed,
                StrataDepth = strataDepth,
                Arid = saltLake ? DryLand.Form.SaltLake : dry.Form,
                SandDepth = material == Landscape.Shores.Material.Sand && dry.Sand > 0 ? (int)Math.Ceiling(dry.Sand) + 2 : 0,
            };
        }


        /// <inheritdoc/>
        (double Height, bool Wet) Karst.IKarstGround.Look(double x, double z)
        {
            (double ground, double lake, double relief, double fjordShare, _, double aboveWater) = World.ShapedWithShores(x, z);
            bool wet = lake > ground + 0.01 || (ground < -LandscapeWorld.FjordDepth && fjordShare > FjordShare) || World.BasinAt(x, z) != Basins.Part.None;
            double ocean = plateOceans == null ? 0 : OceanDepthAt(x, z);

            double fitted = Fit(World.DryLand ? Math.Max(ground, 0) : ground);
            return (fitted - (gullies?.CutAt(x, z, ground, fitted, gulliesEndAtWater ? aboveWater : relief) ?? 0) - ocean, wet);
        }

        /// <inheritdoc/>
        (double StreamDistance, double StreamAreaKm2, bool Taken, double Ice) Karst.IKarstGround.Survey(double x, double z, double reach)
        {
            (double distance, double area) = World.StreamAt(x, z);
            (Scarps.Scarp scarp, double across, _) = World.ScarpAt(x, z);
            bool taken = scarp != null && Math.Abs(across) < scarp.FaceHalf + reach;
            if (!taken && Volcanoes != null)
            {
                Volcanoes.Column volcano = Volcanoes.At(x, z);
                taken = volcano.Rock != Landscape.Volcanoes.Rock.None || volcano.Raise != 0;
            }

            return (distance, area, taken, World.IceAt(x, z));
        }

        /// <inheritdoc/>
        (double Height, bool Taken) Wetlands.IWetlandGround.Look(double x, double z)
        {
            (double height, bool wet) = ((Karst.IKarstGround)this).Look(x, z);
            return (height, wet || ((Karst.IKarstGround)this).Survey(x, z, FaceRockMargin).Taken);
        }

        /// <inheritdoc/>
        double Wetlands.IWetlandGround.Relief(double x, double z)
        {
            return World.Shaped(x, z).Relief;
        }

        /// <inheritdoc/>
        (double Distance, double AreaKm2) Wetlands.IWetlandGround.Stream(double x, double z)
        {
            return World.StreamAt(x, z);
        }

        /// <inheritdoc/>
        (double Rain, double Temperature) Wetlands.IWetlandGround.Climate(double x, double z)
        {
            return SeaLevelClimate(x, z);
        }

        /// <inheritdoc/>
        double Wetlands.IWetlandGround.ClimateLift(double height)
        {
            return ClimateLift(height);
        }

        /// <inheritdoc/>
        double Alluvium.IAlluvialGround.Sediment(double x, double z)
        {
            return World.SedimentAt(x, z);
        }

        /// <inheritdoc/>
        double Alluvium.IAlluvialGround.Wide(double x, double z)
        {
            return World.WideAt(x, z);
        }

        /// <inheritdoc/>
        double Alluvium.IAlluvialGround.Relief(double x, double z)
        {
            return World.Shaped(x, z).Relief;
        }

        /// <inheritdoc/>
        (double Distance, double AreaKm2) Alluvium.IAlluvialGround.Stream(double x, double z)
        {
            return World.StreamAt(x, z);
        }

        /// <inheritdoc/>
        RockLayers.Rock Alluvium.IAlluvialGround.Rock(double x, double z)
        {
            if (RockLayers == null)
            {
                return RockLayers.Rock.None;
            }

            int top = (int)Math.Clamp(seaLevel + ((Karst.IKarstGround)this).Look(x, z).Height, 1, mapSizeY - 1);
            var rocks = new RockLayers.Rock[top + 1];
            RockLayers.Fill(RockLayers.SquareAt((int)x, (int)z), (int)x, (int)z, seaLevel, rocks);
            return rocks[top];
        }

        /// <inheritdoc/>
        double Wetlands.IWetlandGround.Ice(double x, double z)
        {
            return World.IceAt(x, z);
        }

        /// <inheritdoc/>
        System.Collections.Generic.List<Karst.Swallow> Karst.IKarstGround.SwallowsIn(int tileX, int tileZ, Karst karst)
        {
            bool Allowed(double gridX, double gridZ)
            {
                // Beside a scarp the ground is drawn together, and its stream with it.
                (double x, double z) = World.BlockFor(gridX, gridZ);
                return !((Karst.IKarstGround)this).Survey(x, z, Scarps.ShiftReach).Taken;
            }

            var found = new System.Collections.Generic.List<Karst.Swallow>();
            foreach (SinkingStreams.Course course in World.SinkingIn(tileX, tileZ, karst.LimestoneAt, Allowed, out Func<int, (double X, double Z)> place))
            {
                (double x, double z) = OnStream(place(course.Hole));
                (double springX, double springZ) = OnStream(place(course.Spring));
                (double aboveX, double aboveZ) = place(course.Above);
                (double belowX, double belowZ) = place(course.Below);
                double length = Math.Max(1, Math.Sqrt((belowX - aboveX) * (belowX - aboveX) + (belowZ - aboveZ) * (belowZ - aboveZ)));
                double height = ((Karst.IKarstGround)this).Look(x, z).Height;
                double fall = height - ((Karst.IKarstGround)this).Look(springX, springZ).Height;

                // The farther the valley falls to the spring, the deeper the hole: its water still has to run down to there.
                double depth = Math.Clamp(5 + 3 * ValueNoise.Hash(Seed + 1681, (int)x, (int)z) + fall, 6, 15);

                // The hole's floor stays above the sea, or the ground water would stand in it.
                if (height - depth < 4)
                {
                    continue;
                }

                found.Add(new Karst.Swallow
                {
                    X = x,
                    Z = z,
                    DownX = (belowX - aboveX) / length,
                    DownZ = (belowZ - aboveZ) / length,
                    Radius = Karst.NarrowestSwallow + (Karst.WidestSwallow - Karst.NarrowestSwallow) * ValueNoise.Hash(Seed + 1682, (int)x, (int)z),
                    Depth = depth,
                    SpringX = springX,
                    SpringZ = springZ,
                    AreaKm2 = course.AreaKm2,
                    Valley = course.Valley.Select(cell => OnStream(place(cell))).ToArray(),
                });
            }

            return found;
        }

        /// <summary>The block position on a stream's line nearest a place on the tiles' grid, whose corners lie up to half a cell off it.</summary>
        private (double X, double Z) OnStream((double X, double Z) grid)
        {
            const int Reach = 48;
            const int Step = 6;
            (double x, double z) = World.BlockFor(grid.X, grid.Z);
            double best = double.MaxValue;
            double bestX = x;
            double bestZ = z;
            for (int dz = -Reach; dz <= Reach; dz += Step)
            {
                for (int dx = -Reach; dx <= Reach; dx += Step)
                {
                    (double distance, double area) = World.StreamAt(x + dx, z + dz);
                    double cost = area > 0 ? distance + 0.15 * Math.Sqrt(dx * dx + dz * dz) : double.MaxValue;
                    if (cost < best)
                    {
                        best = cost;
                        bestX = x + dx;
                        bestZ = z + dz;
                    }
                }
            }

            return (bestX, bestZ);
        }

        /// <summary>
        /// A height in world blocks with summits eased under the top of the world: unchanged up to
        /// <see cref="VolcanoKneeShare"/> of the room above sea level, then flattening towards the top. Volcanoes are added
        /// through it, so a cone on high land is squeezed only as much as it must be.
        /// </summary>
        private double EaseUnderTop(double y)
        {
            double room = mapSizeY - Headroom - seaLevel;
            double knee = VolcanoKneeShare * room;
            double h = y - seaLevel;
            if (h <= knee)
            {
                return y;
            }

            return seaLevel + knee + (room - knee) * Math.Tanh((h - knee) / (room - knee));
        }

        /// <summary>
        /// The level a caldera's floor is laid at before its own shape is added, in world blocks: the mean height of the
        /// land it swallowed, without the volcano and the block-scale roughness.
        /// </summary>
        private double VolcanoFloor(Volcanoes.Volcano volcano)
        {
            return volcanoFloors.TryGetValue(volcano.Id, out double known) ? known : volcanoFloors.GetOrAdd(volcano.Id, MeasureFloor(volcano));
        }

        /// <summary>The mean of <see cref="VolcanoFloor"/>, read at 25 points.</summary>
        private double MeasureFloor(Volcanoes.Volcano volcano)
        {
            double sum = 0;
            int count = 0;
            for (int k = 0; k < 25; k++)
            {
                double angle = 2 * Math.PI * (k % 8) / 8 + 0.4 * (k / 8);
                double r = k == 24 ? 0 : volcano.CraterRadius * (0.25 + 0.25 * (k / 8));
                double px = volcano.X + Math.Cos(angle) * r;
                double pz = volcano.Z + Math.Sin(angle) * r;
                (double ground, _, _, _) = World.ShapedWithFjords(px, pz);
                sum += seaLevel + Fit(World.DryLand ? Math.Max(ground, 0) : ground) - plateOceans.OceanValueAt(px, pz) * oceanBlocksPerUnit;
                count++;
            }

            return sum / count;
        }

        /// <summary>
        /// The level of a crater's or caldera's lake, in world blocks, or <see cref="NoLake"/>: part way up from the
        /// lowest ground inside to the lowest point of the rim (the lowest of the highest ground along rays out of it),
        /// so the water never reaches over the rim. Craters near the sea or with too low a rim keep no lake.
        /// </summary>
        private int CraterLevel(Volcanoes.Volcano volcano)
        {
            if (volcano == null)
            {
                return NoLake;
            }

            return craterLevels.TryGetValue(volcano.Id, out int known) ? known : craterLevels.GetOrAdd(volcano.Id, MeasureCraterLevel(volcano));
        }

        /// <summary>The level of <see cref="CraterLevel"/>, read from the crater's floor and rim.</summary>
        private int MeasureCraterLevel(Volcanoes.Volcano volcano)
        {
            const int rays = 32;
            const int steps = 14;
            double rimRadius = volcano.CraterRadius;
            double rimLow = double.MaxValue;
            for (int k = 0; k < rays; k++)
            {
                double angle = 2 * Math.PI * k / rays;
                double rayHigh = double.MinValue;
                for (int s = 0; s <= steps; s++)
                {
                    double r = rimRadius * (0.75 + 0.6 * s / steps);
                    int px = (int)Math.Round(volcano.X + Math.Cos(angle) * r);
                    int pz = (int)Math.Round(volcano.Z + Math.Sin(angle) * r);
                    if (plateOceans.OceanValueAt(px, pz) > 0)
                    {
                        return NoLake;
                    }

                    rayHigh = Math.Max(rayHigh, Build(px, pz, 0, false, false).Ground);
                }

                rimLow = Math.Min(rimLow, rayHigh);
            }

            double floorLow = double.MaxValue;
            for (int k = 0; k < 25; k++)
            {
                double angle = 2 * Math.PI * (k % 8) / 8 + 0.3 * (k / 8);
                double r = k == 24 ? 0 : rimRadius * (0.2 + 0.25 * (k / 8));
                int px = (int)Math.Round(volcano.X + Math.Cos(angle) * r);
                int pz = (int)Math.Round(volcano.Z + Math.Sin(angle) * r);
                floorLow = Math.Min(floorLow, Build(px, pz, 0, false, false).Ground);
            }

            if (rimLow < seaLevel + 3 || rimLow - floorLow < 4)
            {
                return NoLake;
            }

            double level = floorLow + volcano.LakeFill * (rimLow - floorLow);
            return (int)Math.Floor(Math.Min(level, rimLow - 2));
        }

        /// <summary>
        /// Whether a volcano may stand where it was placed: not in a lake or fjord, and not over a big stream, which it
        /// would dam (the river planner would then send the river over its flank); cinder cones on a stream are left out.
        /// </summary>
        private bool VolcanoSiteAllowed(Volcanoes.Volcano volcano)
        {
            (double ground, double lake, _, double fjordShare) = World.ShapedWithFjords(volcano.X, volcano.Z);
            if (lake > ground + 0.5 || ground < -LandscapeWorld.FjordDepth && fjordShare > FjordShare)
            {
                return false;
            }

            // A volcano needs room under the top of the world: on high land it stands lower, and where even half of it
            // would not fit it is left out.
            double baseHeight = Fit(Math.Max(ground, 0)) - plateOceans.OceanValueAt(volcano.X, volcano.Z) * oceanBlocksPerUnit;
            double room = VolcanoKneeShare * (mapSizeY - Headroom - seaLevel) - baseHeight;
            if (!Landscape.Volcanoes.FitUnder(volcano, room))
            {
                return false;
            }

            if (volcano.Kind == Landscape.Volcanoes.Kind.CinderField)
            {
                // Cones under the sea are left out, and so are cones on a stream.
                var kept = new System.Collections.Generic.List<Volcanoes.Cone>();
                foreach (Volcanoes.Cone cone in volcano.Cones)
                {
                    if (plateOceans.OceanValueAt(cone.X, cone.Z) > 0)
                    {
                        continue;
                    }

                    (double distance, double area) = World.StreamAt(cone.X, cone.Z);
                    if (area < 0.5 || distance > cone.Radius + 24)
                    {
                        kept.Add(cone);
                    }
                }

                volcano.Cones = kept.ToArray();
                return kept.Count > 0;
            }

            if (!World.Valleys)
            {
                return true;
            }

            // Hotspot volcanoes are wide enough to build their own drainage; arc and rift volcanoes keep off big streams.
            if (volcano.Radius > Landscape.Volcanoes.SmallReach)
            {
                return true;
            }

            (double streamDistance, double streamArea) = World.StreamAt(volcano.X, volcano.Z);
            double core = volcano.Kind == Landscape.Volcanoes.Kind.Caldera ? 1.1 * volcano.CraterRadius : 0.35 * volcano.Radius;
            return streamArea < 2 || streamDistance > core;
        }

        /// <summary>
        /// The ground without shores on a square of sample points, in blocks relative to sea level (see
        /// <see cref="Landscape.Shores.HeightGrid"/>): the land fitted to the world's height, less the ocean map's depth
        /// read the way the terrain filler reads it, without the block-scale roughness.
        /// </summary>
        private float[] ShoreGrid(double originX, double originZ, int step, int size)
        {
            // The ocean map's cells over the square and the farthest the coasts' shift reaches, in one pass.
            int cell = Continents.OceanCell;
            double reach = options.WavyCoasts ? OceanWarp.MaxShift : 0;
            int startX = (int)Math.Floor((originX - reach) / cell);
            int startZ = (int)Math.Floor((originZ - reach) / cell);
            int cells = (int)Math.Ceiling(((size - 1.0) * step + 2 * reach) / cell) + 3;
            int[] ocean = noiseSets.Value.OceanGen.GenLayer(startX, startZ, cells, cells);
            var result = new float[size * size];
            BackgroundWork.For(0, size, z =>
            {
                for (int x = 0; x < size; x++)
                {
                    double bx = originX + (double)x * step;
                    double bz = originZ + (double)z * step;
                    (double sx, double sz) = options.WavyCoasts ? OceanWarp.Shifted(bx, bz, Seed) : (bx, bz);
                    double fx = Math.Clamp(sx / cell - startX, 0, cells - 1.001);
                    double fz = Math.Clamp(sz / cell - startZ, 0, cells - 1.001);
                    int x0 = (int)fx;
                    int z0 = (int)fz;
                    double tx = fx - x0;
                    double tz = fz - z0;
                    double top = ocean[z0 * cells + x0] * (1 - tx) + ocean[z0 * cells + x0 + 1] * tx;
                    double bottom = ocean[(z0 + 1) * cells + x0] * (1 - tx) + ocean[(z0 + 1) * cells + x0 + 1] * tx;
                    double oceanBlocks = (top * (1 - tz) + bottom * tz) * oceanBlocksPerUnit;
                    (double ground, _, _, double fjordShare) = World.ShapedWithFjords(bx, bz);
                    bool fjord = ground < -LandscapeWorld.FjordDepth && fjordShare > FjordShare;
                    double raise = Volcanoes != null && !fjord ? Volcanoes.At(bx, bz).Raise : 0;
                    result[z * size + x] = (float)(Fit(World.DryLand && !fjord ? Math.Max(ground, 0) : ground) - oceanBlocks + raise);
                }
            });

            return result;
        }

        /// <summary>
        /// The game's mean temperature at sea level at a block position, in °C, from its climate map (for
        /// <see cref="Glaciers"/>; read a few cells around the point so the climate generator's smoothing has room).
        /// </summary>
        public double SeaLevelTemperature(double x, double z)
        {
            return SeaLevelClimate(x, z).Temperature;
        }

        /// <summary>
        /// The game's rain (0 to 255) and mean temperature at sea level (°C) at a block position, from its climate map
        /// (for <see cref="Aridity"/>; read as for <see cref="SeaLevelTemperature"/>). Where rain follows the land
        /// (<see cref="Rainfall"/>), it is the region's rain without the local patches, so dry country is dry as a whole.
        /// </summary>
        public (double Rain, double Temperature) SeaLevelClimate(double x, double z)
        {
            int scale = TerraGenConfig.climateMapScale;
            int cx = (int)Math.Floor(x / scale);
            int cz = (int)Math.Floor(z / scale);
            long key = CellKey.Of(cx, cz);
            if (!climateCells.TryGetValue(key, out int climate))
            {
                if (climateCells.Count > MostClimateCells)
                {
                    climateCells.Clear();
                }

                // The middle of the square read: index 2, 2 of 5 by 5.
                climate = noiseSets.Value.ClimateGen.GenLayer(cx - 2, cz - 2, 5, 5)[12];
                climateCells[key] = climate;
            }

            int temperature = (climate >> 16) & 0xFF;
            double rain = landRain != null ? landRain.RainAt(x, z) : (climate >> 8) & 0xFF;
            return (rain, Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloat(temperature, 0));
        }

        /// <summary>
        /// Blocks of height above the sea the climate map makes up for on land of a height in blocks above the sea (see
        /// <see cref="PlainsClimate"/>); 0 on worlds without it.
        /// </summary>
        public double ClimateLift(double height)
        {
            return options.PlainsClimate ? PlainsClimate.Lift(height, Relief.Scale(mapSizeY, Gentle) * 256 / Relief.PlainsWorldHeight) : 0;
        }

        /// <summary>
        /// <see cref="ClimateLift(double)"/> at a block position. Reads the land itself: the wide layer's cells are 384
        /// blocks across, so valleys beside hills came out as warm as if they stood as high as those. Where the land cannot
        /// be built the wide layer still serves, as for <see cref="RoughHeight"/>.
        /// </summary>
        public double ClimateLift(double x, double z)
        {
            if (!options.PlainsClimate)
            {
                return 0;
            }

            double height;
            try
            {
                height = ((Karst.IKarstGround)this).Look(x, z).Height;
            }
            catch (Exception)
            {
                height = RoughHeight((int)x, (int)z, plateOceans != null ? OceanDepthAt(x, z) : 0) - seaLevel;
            }

            return ClimateLift(height);
        }

        /// <summary>How deep the ocean map lowers the ground at a position, in blocks, read as the terrain filler reads it.</summary>
        private double OceanDepthAt(double x, double z)
        {
            (double sx, double sz) = options.WavyCoasts ? OceanWarp.Shifted(x, z, Seed) : (x, z);
            return plateOceans.OceanValueAt(sx, sz) * oceanBlocksPerUnit;
        }

        /// <summary>What the sea leaves of a simulated height (see <see cref="CoastalRims.SeaCut"/>).</summary>
        private float LeftBySea(double x, double z, float height)
        {
            double depth = OceanDepthAt(x, z);
            if (depth <= 0)
            {
                return height;
            }

            double fitted = Fit(Math.Max(height, 0));
            return fitted > depth ? (float)(height * (fitted - depth) / fitted) : (float)(fitted - depth);
        }

        /// <summary>Whether this world has the gentle heights (see <see cref="Relief.Fit"/>).</summary>
        private bool Gentle => options.TallLand && options.GentleHeights;

        /// <summary>Blocks kept free above the highest peak.</summary>
        private int Headroom => Relief.HeadroomFor(Gentle);

        /// <summary>
        /// Simulated height above sea level in blocks to world blocks above sea level: stretched on worlds with taller
        /// land (see <see cref="Relief"/>), scaled to the world's height, peaks eased under the top.
        /// </summary>
        public double Fit(double height)
        {
            return Relief.Fit(height, options.TallLand, mapSizeY, seaLevel, options.KeenPeaks, options.GentleHeights);
        }

        /// <summary>Share of the ridge detail the ground at a column carries, by its slope: all of it on worlds locked before <see cref="Planner.WorldRiverSettings.CalmFlats"/>.</summary>
        private double RidgeShare(int x, int z)
        {
            if (calmFlats == null)
            {
                return 1;
            }

            double t = Math.Clamp((calmFlats.At(x, z) - RidgelessSlope) / (FullRidgeSlope - RidgelessSlope), 0, 1);
            return t * t * (3 - 2 * t);
        }

        private bool[] SeaMask(double originX, double originZ, int step, int size)
        {
            WorldgenNoiseSet noise = noiseSets.Value;
            int scale = TerraGenConfig.oceanMapScale;
            var sea = new bool[size * size];
            if (step <= 4 * scale && plateOceans == null)
            {
                // Fine grids: one pass of the game's ocean generator over the whole square, then pick the sample points.
                int startX = (int)Math.Floor(originX / scale);
                int startZ = (int)Math.Floor(originZ / scale);
                int cells = (int)Math.Ceiling((double)(size - 1) * step / scale) + 1;
                int[] values = noise.OceanGen.GenLayer(startX, startZ, cells, cells);
                for (int z = 0; z < size; z++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int cx = Math.Min(cells - 1, (int)Math.Floor((originX + (double)x * step) / scale) - startX);
                        int cz = Math.Min(cells - 1, (int)Math.Floor((originZ + (double)z * step) / scale) - startZ);
                        sea[z * size + x] = values[cz * cells + cx] * oceanBlocksPerUnit > SeaDepthBlocks;
                    }
                }

                return sea;
            }

            // Coarse grids, and the plates' sea at any spacing: the generator at each sample point alone, which is far less
            // work than the whole square (the plates' sea has no blur, so a cell alone gives the same value). Each point
            // stands alone, so rows are read side by side, each thread with its own generator.
            BackgroundWork.For(0, size, z =>
            {
                WorldgenNoiseSet rowNoise = noiseSets.Value;
                for (int x = 0; x < size; x++)
                {
                    int cx = (int)Math.Floor((originX + (double)x * step) / scale);
                    int cz = (int)Math.Floor((originZ + (double)z * step) / scale);
                    // The plates' open sea is read without a deep shelf, so deeper water does not move the land.
                    int value = plateOceans != null
                        ? plateOceans.SeaValueAt((double)cx * Continents.OceanCell, (double)cz * Continents.OceanCell)
                        : rowNoise.OceanGen.GenLayer(cx, cz, 1, 1)[0];
                    sea[z * size + x] = value * oceanBlocksPerUnit > SeaDepthBlocks;
                }
            });

            return sea;
        }

        public void Dispose()
        {
            noiseSets.Dispose();
            calmFlats?.Dispose();
        }
    }
}
