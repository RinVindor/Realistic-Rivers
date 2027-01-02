using System;
using System.Threading;
using RealisticRivers.Planner;
using RealisticRivers.Vanilla;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// The ground of worlds that use the mod's own terrain: heights from the simulated land (<see cref="SimulatedLand"/>),
    /// with the sea and rain of the game's region maps, read through <see cref="OceanWarp"/> where coasts wander. The
    /// terrain filler (<see cref="OwnTerrainSystem"/>) builds its chunks from the same <see cref="Land"/>. Own land has
    /// its valleys already, so it is not eroded.
    /// </summary>
    public sealed class OwnLandGround : IGround, IUpstreamGround, IShoreGround, IDrainedGround, ISinkingGround, IDisposable
    {
        private readonly TerrainSampler sampler;
        private readonly ThreadLocal<WorldgenNoiseSet> noiseSets;
        private readonly int threads;
        private readonly Lazy<Landscape.SharedDrainage> drainage;
        private readonly bool wholeLakes;

        /// <param name="sampler">The game's region maps, for the sea and rain.</param>
        /// <param name="land">The simulated land; disposed with this ground.</param>
        /// <param name="wavyCoasts">Ocean values read at noise-shifted positions (see <see cref="WorldRiverSettings.WavyCoasts"/>).</param>
        /// <param name="threads">Threads that build land side by side in <see cref="Prepare"/>.</param>
        /// <param name="wholeLakes">Land above the sea is never salt, so lakes on it are seen whole (see <see cref="WorldRiverSettings.WholeLakes"/>).</param>
        public OwnLandGround(TerrainSampler sampler, SimulatedLand land, bool wavyCoasts, int threads, bool wholeLakes)
        {
            this.sampler = sampler;
            Land = land;
            WavyCoasts = wavyCoasts;
            this.threads = threads;
            this.wholeLakes = wholeLakes;
            drainage = new Lazy<Landscape.SharedDrainage>(() =>
            {
                Landscape.Rainfall rainfall = sampler.Settings.LandRain;
                return new Landscape.SharedDrainage(land.World.RegionAt, land.World.WideAt, rainfall == null ? null : (x, z) => PlanningGrid.RainWeight(rainfall.RainAt(x, z)), RiverTilePlanner.MinOceanKm2, land.World.Store);
            });
            noiseSets = new ThreadLocal<WorldgenNoiseSet>(() => new WorldgenNoiseSet(sampler.Settings), false);
        }

        /// <summary>The simulated land behind this ground.</summary>
        public SimulatedLand Land { get; }

        /// <summary>Whether coasts wander (ocean values read through <see cref="OceanWarp"/>).</summary>
        public bool WavyCoasts { get; }

        public int SeaLevel => sampler.Settings.SeaLevel;

        public int MapSizeX => sampler.Settings.MapSizeX;

        public int MapSizeZ => sampler.Settings.MapSizeZ;

        public bool Erodible => false;

        public GroundColumn At(int x, int z)
        {
            (float oceanBlocks, int rain) = sampler.SeaAndRain(noiseSets.Value, x, z, WavyCoasts);
            // Planned without the waves' shores: they change the ground only by a few blocks near the water line, and
            // reading them would build the shore of every coast in a tile while it is planned. Rivers are carved into
            // the shores as the chunks are made, and do not lay water where they meet the sea there.
            SimulatedLand.Built column = Land.Read(x, z, oceanBlocks, shores: false);
            return GroundColumn.OnOwnLand(column.Ground, column.LakeTop, oceanBlocks, column.SeaWater, column.Closed, rain, SeaLevel, wholeLakes);
        }

        /// <summary>Everything the land says about a column, as the planner reads it (without the waves' shores).</summary>
        public SimulatedLand.Built Read(int x, int z)
        {
            (float oceanBlocks, _) = sampler.SeaAndRain(noiseSets.Value, x, z, WavyCoasts);
            return Land.Read(x, z, oceanBlocks, shores: false);
        }

        /// <summary>Everything the land says about a column, with its shores and limestone landforms, as chunks are filled.</summary>
        public SimulatedLand.Built ReadWhole(int x, int z)
        {
            (float oceanBlocks, _) = sampler.SeaAndRain(noiseSets.Value, x, z, WavyCoasts);
            return Land.Read(x, z, oceanBlocks);
        }

        public int ShoreHeight(int x, int z)
        {
            return ShoreAt(x, z).Ground;
        }

        /// <summary>A column's ground with its shore, in blocks, and the coastal landform it is part of (see <see cref="SimulatedLand.ShoreAt"/>).</summary>
        public (int Ground, Landscape.Shores.Feature Feature) ShoreAt(int x, int z)
        {
            (float oceanBlocks, _) = sampler.SeaAndRain(noiseSets.Value, x, z, WavyCoasts);
            return Land.ShoreAt(x, z, oceanBlocks);
        }

        /// <summary>The wetland a column is part of, before rivers, ponds and structures (see <see cref="Landscape.Wetlands"/>).</summary>
        public Landscape.Wetlands.Kind WetlandAt(int x, int z)
        {
            (float oceanBlocks, _) = sampler.SeaAndRain(noiseSets.Value, x, z, WavyCoasts);
            return Land.Read(x, z, oceanBlocks).Wetland.Kind;
        }

        /// <summary>What rivers and frost made of a column's ground, before rivers are cut into it (see <see cref="SimulatedLand.LayersAt"/>).</summary>
        public SimulatedLand.Layers LayersAt(int x, int z)
        {
            (float oceanBlocks, _) = sampler.SeaAndRain(noiseSets.Value, x, z, WavyCoasts);
            return Land.LayersAt(x, z, Land.Read(x, z, oceanBlocks));
        }

        public void Prepare(int minX, int minZ, int maxX, int maxZ)
        {
            Land.World.Prepare(minX, minZ, maxX, maxZ, threads);
        }

        public Landscape.SharedDrainage.Crossings FindCrossings(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel, bool courses)
        {
            return drainage.Value.Find(originX, originZ, endX, endZ, threads, cancel, courses);
        }

        public double GroundY(double simulatedHeight)
        {
            return SeaLevel + Land.Fit(simulatedHeight);
        }

        public System.Collections.Generic.List<Landscape.UpstreamInflow.Entry> FindInflow(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel)
        {
            // The wide layer is smooth at its own cell size and the same whichever tile asks.
            Landscape.LandscapeWorld world = Land.World;
            Landscape.Rainfall rainfall = sampler.Settings.LandRain;
            System.Func<double, double, double> rainWeight = rainfall == null ? null : (x, z) => PlanningGrid.RainWeight(rainfall.RainAt(x, z));
            return Landscape.UpstreamInflow.Find(world.WideAt, Landscape.LandscapeWorld.WideCell, originX, originZ, endX, endZ, threads, cancel, rainWeight);
        }

        public System.Collections.Generic.List<SunkenStream> SunkenStreams(int minX, int minZ, int maxX, int maxZ)
        {
            var result = new System.Collections.Generic.List<SunkenStream>();
            if (Land.Karst != null)
            {
                foreach (Landscape.Karst.Swallow swallow in Land.Karst.SwallowsWithin(minX, minZ, maxX, maxZ))
                {
                    result.Add(new SunkenStream(swallow.X, swallow.Z, swallow.SpringX, swallow.SpringZ, swallow.AreaKm2, swallow.Valley));
                }
            }

            return result;
        }

        public bool Leaks(int x, int z)
        {
            return Land.Karst != null && Land.Karst.LimestoneAt(x, z) > Landscape.Karst.RockShare;
        }

        public bool StaysWet(int groundY, int rain)
        {
            // The game's soil pass runs on own land too.
            return DryShore.StaysWet(groundY, rain, SeaLevel);
        }

        public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
        {
            throw new NotSupportedException("The mod's own land is not eroded.");
        }

        public void Dispose()
        {
            noiseSets.Dispose();
            Land.Dispose();
        }
    }
}
