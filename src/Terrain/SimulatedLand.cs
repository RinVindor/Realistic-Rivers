using System;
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
    public sealed class SimulatedLand : IDisposable
    {
        /// <summary>Ocean depth, in blocks as the game scales its ocean map, above which the simulation treats a place as open sea.</summary>
        public const double SeaDepthBlocks = 6;

        /// <summary>Share of a fjord (see <see cref="LandscapeWorld.ShapedWithFjords"/>) from which a column below sea level is fjord water.</summary>
        private const double FjordShare = 0.25;

        /// <summary>Blocks kept free between the highest peak and the top of the world.</summary>
        private const int Headroom = 16;

        /// <summary>Share of the room above sea level that land keeps its simulated height in; higher land is eased down to fit.</summary>
        private const double KneeShare = 0.6;

        /// <summary>Deepest sea floor, as a share of the sea level's height above the world's floor.</summary>
        private const double DeepestFloorShare = 0.4;

        /// <summary>Height above a valley floor, in blocks, from which the land has its full block-scale roughness.</summary>
        private const double ReliefForFullDetail = 4;

        /// <summary>Height of the ridge detail on high ground well above valley floors, in blocks.</summary>
        private const double RidgeDetail = 3;

        private readonly int seaLevel;
        private readonly int mapSizeY;
        private readonly double verticalScale;
        private readonly bool tallLand;
        private readonly float oceanBlocksPerUnit;
        private readonly ThreadLocal<WorldgenNoiseSet> noiseSets;
        private readonly Continents plateOceans;
        private readonly bool wavyCoasts;

        /// <param name="settings">The game's world generation settings, read by the river planner.</param>
        /// <param name="pace">Simulated time per tile step (see <see cref="Planner.WorldRiverSettings.LandPace"/>).</param>
        /// <param name="oceanCoasts">Coasts and sea depth from the ocean map alone (see <see cref="Planner.WorldRiverSettings.OceanCoasts"/>).</param>
        /// <param name="valleyFloors">Valleys shaped with floors (see <see cref="Planner.WorldRiverSettings.ValleyFloors"/>).</param>
        /// <param name="plateRock">Rock hardness from the plates (see <see cref="Planner.WorldRiverSettings.PlateRock"/>).</param>
        /// <param name="fjords">Ice-age glaciers and fjords (see <see cref="Planner.WorldRiverSettings.Fjords"/>).</param>
        /// <param name="tallLand">Higher ground stretched taller (see <see cref="Planner.WorldRiverSettings.TallLand"/>).</param>
        /// <param name="sediment">Rivers lay down sediment (see <see cref="Planner.WorldRiverSettings.Sediment"/>).</param>
        /// <param name="waveCoasts">
        /// Coasts shaped by the waves (see <see cref="Planner.WorldRiverSettings.WaveCoasts"/>); only on worlds whose sea
        /// comes from the plates.
        /// </param>
        /// <param name="wavyCoasts">The ocean map is read through <see cref="OceanWarp"/> (see <see cref="Planner.WorldRiverSettings.WavyCoasts"/>).</param>
        /// <param name="lakes">Lakes above sea level (see <see cref="Planner.WorldRiverSettings.RaisedLakes"/>).</param>
        /// <param name="widePace">Simulated time per wide window step (see <see cref="Planner.WorldRiverSettings.WidePace"/>).</param>
        /// <param name="deepWater">Lakes are dug deeper (see <see cref="Planner.WorldRiverSettings.DeepWater"/>; the sea's depth comes from <see cref="Continents"/>).</param>
        /// <param name="glacialForms">
        /// With <paramref name="fjords"/>, the smaller landforms the glaciers left: cirques, hanging valleys and moraines in
        /// the tiles, drumlins and eskers laid on top (see <see cref="Planner.WorldRiverSettings.GlacialLandforms"/>).
        /// </param>
        public SimulatedLand(VanillaWorldgenSettings settings, int pace, bool oceanCoasts, bool valleyFloors = false, bool plateRock = false, bool fjords = false, bool tallLand = false, bool sediment = false, bool waveCoasts = false, bool wavyCoasts = false, bool lakes = false, int widePace = 1, bool deepWater = false, bool glacialForms = false)
        {
            this.wavyCoasts = wavyCoasts;
            this.tallLand = tallLand;
            Seed = settings.Seed;
            seaLevel = settings.SeaLevel;
            mapSizeY = settings.MapSizeY;
            verticalScale = mapSizeY / 256.0;

            // The game scales its ocean value to blocks of depth by world height this way (integer division included).
            oceanBlocksPerUnit = mapSizeY / 256 * 0.33333f;
            noiseSets = new ThreadLocal<WorldgenNoiseSet>(() => new WorldgenNoiseSet(settings), false);
            plateOceans = settings.PlateOceans;
            Bedrock bedrock = plateRock ? new Bedrock(new Plates(settings.Seed, settings.LandformScale), settings.PlateOceans, settings.Seed) : null;
            Glaciers glaciers = fjords ? new Glaciers(SeaLevelTemperature, verticalScale, tallLand) : null;
            World = new LandscapeWorld(settings.Seed, settings.LandformScale, SeaMask, pace, oceanCoasts, valleyFloors, settings.PlateOceans, bedrock, glaciers, sediment, lakes, widePace, deepWater, glacialForms);
            if (World.GlacialForms)
            {
                LandscapeWorld world = World;
                Deposits = new GlacialDeposits(settings.Seed, (x, z) => (world.IceAt(x, z), world.Shaped(x, z).Ground), verticalScale);
            }

            Pace = pace;
            if (waveCoasts && plateOceans != null)
            {
                Continents continents = plateOceans;
                Shores = new Shores(settings.Seed, ShoreGrid, (x, z) => continents.SeaValueAt(x, z), valleyFloors ? World.StreamAt : null);
            }
        }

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
        /// <param name="shores">Whether the waves shape the coast (see <see cref="Shores"/>), where the world has them.</param>
        public int HeightAt(int x, int z, double oceanBlocks, bool shores = true)
        {
            return Column(x, z, oceanBlocks, shores).Ground;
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
        /// <param name="shores">Whether the waves shape the coast (see <see cref="Shores"/>), where the world has them.</param>
        public (int Ground, int LakeTop, bool SeaWater, Shores.Material Shore) Column(int x, int z, double oceanBlocks, bool shores = true)
        {
            (int ground, int lakeTop, bool seaWater, Shores.Material shore, _) = Build(x, z, oceanBlocks, shores);
            return (ground, lakeTop, seaWater, shore);
        }

        /// <summary>A column's ground (in blocks) and the coastal landform it is part of, if any (see <see cref="Landscape.Shores.Feature"/>).</summary>
        public (int Ground, Shores.Feature Feature) ShoreAt(int x, int z, double oceanBlocks)
        {
            (int ground, _, _, _, Shores.Feature feature) = Build(x, z, oceanBlocks, true);
            return (ground, feature);
        }

        private (int Ground, int LakeTop, bool SeaWater, Shores.Material Shore, Shores.Feature Feature) Build(int x, int z, double oceanBlocks, bool shores)
        {
            (double ground, double lake, double relief, double fjordShare) = World.ShapedWithFjords(x, z);
            bool fjord = ground < -LandscapeWorld.FjordDepth && fjordShare > FjordShare;

            // With coasts from the ocean map, the simulated sea floor (and the dip it leaves in the land beside it) is
            // left out: the land meets sea level and the game's ocean value alone makes the coast and the depth. Fjords
            // keep their floor below sea level.
            double fitted = Fit(World.DryLand && !fjord ? Math.Max(ground, 0) : ground);
            if (ground > 1)
            {
                // Block-scale roughness on land, a little more on slopes' scale of hills, none near the water line.
                double bumps = 1.6 * (ValueNoise.Sample(Seed + 611, x, z, 28) - 0.5) + 0.8 * (ValueNoise.Sample(Seed + 612, x, z, 11) - 0.5);
                double share = Math.Min(1, (ground - 1) / 4);
                if (World.Valleys)
                {
                    // Valley floors stay smooth; the roughness, and a little ridge detail, grow with height above the floor.
                    share = Math.Min(share, relief / ReliefForFullDetail);
                    double ridge = 1 - Math.Abs(2 * ValueNoise.Sample(Seed + 613, x, z, 52) - 1);
                    bumps += RidgeDetail * (ridge - 0.5) * Math.Min(1, relief / (4 * ReliefForFullDetail));
                }

                fitted += bumps * Math.Max(0, share);
            }

            // Drumlins and eskers stand on the land the ice flowed over.
            if (Deposits != null)
            {
                fitted += DepositAt(x, z, (ground, lake, relief, fjordShare)).Raise;
            }

            // Near and under the sea the game's ocean map deepens the floor, as in the game's own terrain.
            double floor = seaLevel + fitted - oceanBlocks;
            bool seaWater = fjord;
            Shores.Material material = Landscape.Shores.Material.None;
            Shores.Feature feature = Landscape.Shores.Feature.None;
            if (shores && Shores != null && !fjord)
            {
                Shores.Column shore = Shores.At(x, z, floor - seaLevel);
                floor = seaLevel + shore.Ground;
                seaWater = shore.Sea;
                material = shore.Material;
                feature = shore.Feature;
            }

            int groundY = (int)Math.Clamp(Math.Round(floor), seaLevel * DeepestFloorShare, mapSizeY - Headroom);
            int lakeTop = groundY;
            if (World.Lakes ? lake > ground && lake > 0 && !seaWater : lake > ground + 0.75 && ground > 0)
            {
                lakeTop = Math.Max(groundY, (int)Math.Floor(seaLevel + Fit(lake)));
            }

            return (groundY, lakeTop, seaWater, material, feature);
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
            double reach = wavyCoasts ? OceanWarp.MaxShift : 0;
            int startX = (int)Math.Floor((originX - reach) / cell);
            int startZ = (int)Math.Floor((originZ - reach) / cell);
            int cells = (int)Math.Ceiling(((size - 1.0) * step + 2 * reach) / cell) + 3;
            int[] ocean = noiseSets.Value.OceanGen.GenLayer(startX, startZ, cells, cells);
            var result = new float[size * size];
            System.Threading.Tasks.Parallel.For(0, size, z =>
            {
                for (int x = 0; x < size; x++)
                {
                    double bx = originX + (double)x * step;
                    double bz = originZ + (double)z * step;
                    (double sx, double sz) = wavyCoasts ? OceanWarp.Shifted(bx, bz, Seed) : (bx, bz);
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
                    result[z * size + x] = (float)(Fit(World.DryLand && !fjord ? Math.Max(ground, 0) : ground) - oceanBlocks);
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
            int scale = TerraGenConfig.climateMapScale;
            int cx = (int)Math.Floor(x / scale);
            int cz = (int)Math.Floor(z / scale);
            int[] values = noiseSets.Value.ClimateGen.GenLayer(cx - 2, cz - 2, 5, 5);
            int temperature = (values[12] >> 16) & 0xFF;
            return Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloat(temperature, 0);
        }

        /// <summary>
        /// Simulated height above sea level in blocks to world blocks above sea level: stretched on worlds with taller
        /// land (see <see cref="Relief"/>), scaled to the world's height, peaks eased under the top.
        /// </summary>
        private double Fit(double height)
        {
            double h = (tallLand ? Relief.Stretch(height) : height) * verticalScale;
            double room = mapSizeY - Headroom - seaLevel;
            double knee = KneeShare * room;
            if (h <= knee)
            {
                return h;
            }

            return knee + (room - knee) * Math.Tanh((h - knee) / (room - knee));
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
            System.Threading.Tasks.Parallel.For(0, size, z =>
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
        }
    }
}
