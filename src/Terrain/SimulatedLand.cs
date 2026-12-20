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

        /// <param name="settings">The game's world generation settings, read by the river planner.</param>
        /// <param name="pace">Simulated time per tile step (see <see cref="Planner.WorldRiverSettings.LandPace"/>).</param>
        /// <param name="oceanCoasts">Coasts and sea depth from the ocean map alone (see <see cref="Planner.WorldRiverSettings.OceanCoasts"/>).</param>
        /// <param name="valleyFloors">Valleys shaped with floors (see <see cref="Planner.WorldRiverSettings.ValleyFloors"/>).</param>
        /// <param name="plateRock">Rock hardness from the plates (see <see cref="Planner.WorldRiverSettings.PlateRock"/>).</param>
        /// <param name="fjords">Ice-age glaciers and fjords (see <see cref="Planner.WorldRiverSettings.Fjords"/>).</param>
        /// <param name="tallLand">Higher ground stretched taller (see <see cref="Planner.WorldRiverSettings.TallLand"/>).</param>
        /// <param name="sediment">Rivers lay down sediment (see <see cref="Planner.WorldRiverSettings.Sediment"/>).</param>
        public SimulatedLand(VanillaWorldgenSettings settings, int pace, bool oceanCoasts, bool valleyFloors = false, bool plateRock = false, bool fjords = false, bool tallLand = false, bool sediment = false)
        {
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
            World = new LandscapeWorld(settings.Seed, settings.LandformScale, SeaMask, pace, oceanCoasts, valleyFloors, settings.PlateOceans, bedrock, glaciers, sediment);
            Pace = pace;
        }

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
        public int HeightAt(int x, int z, double oceanBlocks)
        {
            return Column(x, z, oceanBlocks).Ground;
        }

        /// <summary>
        /// Ground height of a column and the top of any lake water over it (equal to the ground when there is none), in
        /// blocks, and whether the column lies in a fjord: sea water over a valley glaciers carved below sea level, which
        /// the ocean map calls land.
        /// </summary>
        public (int Ground, int LakeTop, bool Fjord) Column(int x, int z, double oceanBlocks)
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

            // Near and under the sea the game's ocean map deepens the floor, as in the game's own terrain.
            double floor = seaLevel + fitted - oceanBlocks;
            int groundY = (int)Math.Clamp(Math.Round(floor), seaLevel * DeepestFloorShare, mapSizeY - Headroom);
            int lakeTop = groundY;
            if (lake > ground + 0.75 && ground > 0)
            {
                lakeTop = Math.Max(groundY, (int)Math.Floor(seaLevel + Fit(lake)));
            }

            return (groundY, lakeTop, fjord);
        }

        /// <summary>
        /// The game's mean temperature at sea level at a block position, in °C, from its climate map (for
        /// <see cref="Glaciers"/>; read a few cells around the point so the climate generator's smoothing has room).
        /// </summary>
        private double SeaLevelTemperature(double x, double z)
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
            // work than the whole square (the plates' sea has no blur, so a cell alone gives the same value).
            for (int z = 0; z < size; z++)
            {
                for (int x = 0; x < size; x++)
                {
                    int cx = (int)Math.Floor((originX + (double)x * step) / scale);
                    int cz = (int)Math.Floor((originZ + (double)z * step) / scale);
                    sea[z * size + x] = noise.OceanGen.GenLayer(cx, cz, 1, 1)[0] * oceanBlocksPerUnit > SeaDepthBlocks;
                }
            }

            return sea;
        }

        public void Dispose()
        {
            noiseSets.Dispose();
        }
    }
}
