using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;

namespace RealisticRivers.Vanilla
{
    /// <summary>
    /// One thread's copy of every generator vanilla terrain and rock strata are built from, created with the same
    /// seeds and parameters as vanilla <c>GenMaps.initWorldGen</c>, <c>GenTerra.initWorldGen</c> and
    /// <c>GenRockStrataNew.initWorldGen</c> (1.22.7 and 1.23.0-pre4). Several of vanilla's generators keep random state
    /// in the object, so each planner thread needs its own set; never share one between threads.
    /// </summary>
    public sealed class WorldgenNoiseSet
    {
        public VanillaWorldgenSettings Settings { get; }

        public MapLayerBase ClimateGen { get; }
        public MapLayerBase UpheavalGen { get; }
        public MapLayerBase OceanGen { get; }
        public LandformPicker Landforms { get; }
        public ProvincePicker Provinces { get; }
        public MapLayerCustomPerlin[] StrataNoises { get; }

        public NewNormalizedSimplexFractalNoise TerrainNoise { get; }
        public SimplexNoise TerrainDistortX { get; }
        public SimplexNoise TerrainDistortZ { get; }
        public NormalizedSimplexNoise GeoUpheavalNoise { get; }
        public SimplexNoise RockDistortX { get; }
        public SimplexNoise RockDistortZ { get; }

        public int TerrainOctaves { get; }

        public WorldgenNoiseSet(VanillaWorldgenSettings settings)
        {
            Settings = settings;
            long mapSeed = settings.Seed;

            NoiseClimate climateNoise = CreateClimateNoise(settings, mapSeed);
            ClimateGen = GenMaps.GetClimateMapGen(mapSeed + 1, climateNoise);
            if (settings.LandRain != null)
            {
                ClimateGen = new LandRainLayer(mapSeed + 1, ClimateGen, settings.LandRain);
            }

            UpheavalGen = GenMaps.GetGeoUpheavelMapGen(mapSeed + 873, TerraGenConfig.geoUpheavelMapScale);
            OceanGen = settings.PlateOceans != null
                ? new PlateOceanLayer(mapSeed + 1873, settings.PlateOceans)
                : GenMaps.GetOceanMapGen(mapSeed + 1873, settings.Landcover, TerraGenConfig.oceanMapScale, settings.OceanScaleMul, settings.RequireLandAt, settings.IsPre120World);

            // GenMaps.GetLandformMapGen(seed + 4) builds MapLayerLandforms(seed + 12); GetGeologicProvinceMapGen(seed + 3)
            // builds MapLayerGeoProvince(seed + 5).
            Landforms = new LandformPicker(mapSeed + 4 + 12, climateNoise, settings);
            Provinces = new ProvincePicker(mapSeed + 3 + 5, settings);

            float noiseScale = settings.NoiseScale;
            TerrainOctaves = TerraGenConfig.GetTerrainOctaveCount(settings.MapSizeY);
            TerrainNoise = NewNormalizedSimplexFractalNoise.FromDefaultOctaves(TerrainOctaves, 0.00030618621784789723 / noiseScale, 0.9, settings.Seed);
            TerrainDistortX = new SimplexNoise(new[] { 55.0, 40.0, 30.0, 10.0 }, ScaledFrequencies(new[] { 0.2, 0.4, 0.8, 1.5384615384615383 }, noiseScale), unchecked(settings.Seed + 9876));
            TerrainDistortZ = new SimplexNoise(new[] { 55.0, 40.0, 30.0, 10.0 }, ScaledFrequencies(new[] { 0.2, 0.4, 0.8, 1.5384615384615383 }, noiseScale), unchecked(settings.Seed + 9876 + 2));
            GeoUpheavalNoise = new NormalizedSimplexNoise(
                new[] { 55.0, 40.0, 30.0, 15.0, 7.0, 4.0 },
                ScaledFrequencies(new[] { 186.0 / 1023.0, 0.4, 48.0 / 55.0, 1.6783216783216783, 2.6666666666666665, 4.8 }, noiseScale),
                unchecked(settings.Seed + 9876 + 1));

            RockDistortX = new SimplexNoise(new[] { 14.0, 9.0, 6.0, 3.0 }, new[] { 0.01, 0.02, 0.04, 0.08 }, settings.SeaLevel + 9876);
            RockDistortZ = new SimplexNoise(new[] { 14.0, 9.0, 6.0, 3.0 }, new[] { 0.01, 0.02, 0.04, 0.08 }, settings.SeaLevel + 9877);

            RockStratum[] strata = settings.Strata.Variants;
            StrataNoises = new MapLayerCustomPerlin[strata.Length];
            for (int i = 0; i < strata.Length; i++)
            {
                double[] amplitudes = (double[])strata[i].Amplitudes.Clone();
                double[] frequencies = (double[])strata[i].Frequencies.Clone();
                double[] thresholds = (double[])strata[i].Thresholds.Clone();
                for (int octave = 0; octave < frequencies.Length; octave++)
                {
                    frequencies[octave] /= TerraGenConfig.rockStrataOctaveScale;
                    amplitudes[octave] *= settings.MapSizeY;
                    thresholds[octave] *= settings.MapSizeY;
                }

                StrataNoises[i] = new MapLayerCustomPerlin(unchecked(settings.Seed + 23423 + i), amplitudes, frequencies, thresholds);
            }
        }

        private static double[] ScaledFrequencies(double[] frequencies, float horizontalScale)
        {
            for (int i = 0; i < frequencies.Length; i++)
            {
                frequencies[i] /= horizontalScale;
            }

            return frequencies;
        }

        private static NoiseClimate CreateClimateNoise(VanillaWorldgenSettings settings, long mapSeed)
        {
            NoiseClimate climateNoise;
            if (settings.WorldClimate == "realistic")
            {
                int spawnMinTemp = 6;
                int spawnMaxTemp = 14;
                switch (settings.StartingClimate)
                {
                    case "hot":
                        spawnMinTemp = 28;
                        spawnMaxTemp = 32;
                        break;
                    case "warm":
                        spawnMinTemp = 19;
                        spawnMaxTemp = 23;
                        break;
                    case "cool":
                        spawnMinTemp = -5;
                        spawnMaxTemp = 1;
                        break;
                    case "icy":
                        spawnMinTemp = -15;
                        spawnMaxTemp = -10;
                        break;
                }

                double climateMapSizeZ = (double)settings.MapSizeZ / TerraGenConfig.climateMapScale / TerraGenConfig.climateMapSubScale;
                climateNoise = new NoiseClimateRealistic(mapSeed, climateMapSizeZ, settings.PolarEquatorDistance, spawnMinTemp, spawnMaxTemp)
                {
                    GeologicActivityStrength = settings.GeologicActivity,
                };
            }
            else
            {
                climateNoise = new NoiseClimatePatchy(mapSeed);
            }

            climateNoise.rainMul = settings.RainMul;
            climateNoise.tempMul = settings.TemperatureMul;
            return climateNoise;
        }
    }
}
