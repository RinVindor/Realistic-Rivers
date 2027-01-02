using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The rock the plates lay under the mod's own land, and the ores that go with it.</summary>
    public class RockLayersTests
    {
        private const int SeaLevel = 110;
        private const int Ground = 150;

        private static RockLayers Make(int seed)
        {
            var plates = new Plates(seed, 1, true);
            var continents = new Continents(plates, seed, 0.6, 1, null);
            return new RockLayers(seed, new Bedrock(plates, continents, seed, true), continents, 1);
        }

        private static RockLayers.Rock[] Column(RockLayers layers, int x, int z, int ground = Ground)
        {
            var rocks = new RockLayers.Rock[ground + 1];
            layers.Fill(layers.SquareAt(x, z), x, z, SeaLevel, rocks);
            return rocks;
        }

        /// <summary>The rock of a world and its geology at places spread over 150 km each way, looked up once for all tests.</summary>
        private static readonly Lazy<(RockLayers Layers, (int X, int Z, RockLayers.Geology Geology)[] Places)> World = new Lazy<(RockLayers Layers, (int X, int Z, RockLayers.Geology Geology)[] Places)>(() =>
        {
            RockLayers layers = Make(4242);
            var places = new (int X, int Z, RockLayers.Geology Geology)[150 * 150];
            Parallel.For(0, places.Length, i =>
            {
                int x = i % 150 * 997;
                int z = i / 150 * 1013;
                places[i] = (x, z, layers.GeologyAt(x, z));
            });
            return (layers, places);
        });

        /// <summary>Shares of the rock in the 40 blocks under the ground, over up to 400 places of a kind of geology.</summary>
        private static Dictionary<RockLayers.Rock, double> Shares(Func<RockLayers.Geology, bool> wanted)
        {
            (int X, int Z, RockLayers.Geology Geology)[] places = World.Value.Places.Where(p => wanted(p.Geology)).ToArray();
            Assert.True(places.Length > 20, $"only {places.Length} places");
            places = places.Where((_, i) => i % (places.Length / 400 + 1) == 0).ToArray();
            return places.SelectMany(p => Column(World.Value.Layers, p.X, p.Z).Skip(Ground - 39))
                .GroupBy(rock => rock)
                .ToDictionary(g => g.Key, g => g.Count() / (places.Length * 40.0));
        }

        private static double Of(Dictionary<RockLayers.Rock, double> shares, params RockLayers.Rock[] rocks)
        {
            return rocks.Sum(rock => shares.GetValueOrDefault(rock));
        }

        [Fact]
        public void EveryBlockHasRockAndTheSameOneEveryTime()
        {
            RockLayers one = Make(77);
            RockLayers other = Make(77);
            var random = new Random(5);
            for (int i = 0; i < 1000; i++)
            {
                int x = random.Next(-30000, 30000);
                int z = random.Next(-30000, 30000);
                RockLayers.Rock[] rocks = Column(one, x, z, 60 + i % 150);
                Assert.True(Array.IndexOf(rocks, RockLayers.Rock.None) < 0);
                Assert.True(rocks.AsSpan().SequenceEqual(Column(other, x, z, 60 + i % 150)), $"differs at {x}, {z}");
            }
        }

        [Fact]
        public void LandIsSteppedOnBedsAndNotOnGranite()
        {
            RockLayers layers = World.Value.Layers;
            int granite = 0;
            int beds = 0;
            int steppedGranite = 0;
            int steppedBeds = 0;
            foreach ((int x, int z, RockLayers.Geology geology) in World.Value.Places.Where(p => p.Geology.Craton > 0.8))
            {
                RockLayers.Rock[] rocks = Column(layers, x, z);
                double stepped = layers.BedsAt(x, z, Ground - SeaLevel);
                if (rocks.Skip(Ground - 20).All(rock => rock == RockLayers.Rock.Granite))
                {
                    granite++;
                    steppedGranite += stepped > 0.35 ? 1 : 0;
                }
                else if (rocks.Skip(Ground - 39).All(RockLayers.IsBedded))
                {
                    beds++;
                    steppedBeds += stepped > 0.5 ? 1 : 0;
                }
            }

            Assert.True(granite > 50 && beds > 50, $"{granite} places on granite, {beds} on beds");
            Assert.True(steppedGranite < 0.01 * granite, $"{steppedGranite} of {granite} places on granite are stepped");
            Assert.True(steppedBeds > 0.9 * beds, $"only {steppedBeds} of {beds} places on beds are stepped");
        }

        [Fact]
        public void WhereLandIsSteppedRunsOnWithoutABreak()
        {
            RockLayers layers = World.Value.Layers;
            for (int z = 0; z < 20; z++)
            {
                for (int x = 1; x < 6000; x++)
                {
                    double change = Math.Abs(layers.BedsAt(x, z * 2111, 40) - layers.BedsAt(x - 1, z * 2111, 40));
                    Assert.True(change < 0.05, $"jumps by {change} at {x}, {z * 2111}");
                }
            }
        }

        [Fact]
        public void RockGoesOnAcrossChunkBorders()
        {
            // Neighbouring columns differ no more over a chunk border than inside a chunk.
            const int Chunk = 32;
            RockLayers layers = World.Value.Layers;
            var differences = new long[Chunk];
            Parallel.For(0, 6000, i =>
            {
                int x = i % 300 * Chunk * 41;
                int z = i / 300 * Chunk * 237 + 11;
                RockLayers.Rock[] before = Column(layers, x - 1, z);
                for (int step = 0; step < Chunk; step++)
                {
                    RockLayers.Rock[] here = Column(layers, x + step, z);
                    Interlocked.Add(ref differences[step], before.Zip(here).Count(p => p.First != p.Second));
                    before = here;
                }
            });
            Assert.InRange(differences[0], 0, 1.7 * differences.Average());
        }

        [Fact]
        public void SettingsHaveTheirOwnRock()
        {
            Dictionary<RockLayers.Rock, double> core = Shares(g => g.Core > 0.8);
            Dictionary<RockLayers.Rock, double> flank = Shares(g => g.Flank > 0.6 && g.Pluton < 0.1 && g.Arc < 0.1);
            Dictionary<RockLayers.Rock, double> rift = Shares(g => g.Rift > 0.7 && g.Arc < 0.1);
            Dictionary<RockLayers.Rock, double> ocean = Shares(g => g.Oceanic > 0.9 && g.Arc < 0.1);
            Dictionary<RockLayers.Rock, double> shield = Shares(g => g.Craton * g.Shield > 0.8 && g.Arc < 0.1);
            string all = string.Join(" | ", new[] { core, flank, rift, ocean, shield }.Select(s => string.Join(", ", s.OrderByDescending(r => r.Value).Take(6).Select(r => $"{r.Key} {r.Value:0.00}"))));

            Assert.True(Of(core, RockLayers.Rock.Granite, RockLayers.Rock.Phyllite, RockLayers.Rock.Andesite) > 0.6, all);
            Assert.True(Of(core, RockLayers.Rock.Granite) > 2 * Of(flank, RockLayers.Rock.Granite), all);
            Assert.True(Of(flank, RockLayers.Rock.Sandstone, RockLayers.Rock.Limestone, RockLayers.Rock.Conglomerate, RockLayers.Rock.Chert) > 0.25, all);
            Assert.True(Of(flank, RockLayers.Rock.Shale, RockLayers.Rock.Claystone, RockLayers.Rock.Slate, RockLayers.Rock.Phyllite) > 0.25, all);
            Assert.True(Of(rift, RockLayers.Rock.Sandstone, RockLayers.Rock.Conglomerate, RockLayers.Rock.Shale, RockLayers.Rock.Claystone, RockLayers.Rock.Basalt) > 0.7, all);
            Assert.True(Of(ocean, RockLayers.Rock.Basalt) > 0.5, all);
            Assert.True(Of(shield, RockLayers.Rock.Granite, RockLayers.Rock.Andesite, RockLayers.Rock.Slate, RockLayers.Rock.Phyllite, RockLayers.Rock.Basalt, RockLayers.Rock.Peridotite) > 0.55, all);
        }

        [Fact]
        public void EveryKindOfRockIsFound()
        {
            // Players need all of them, and a kind of rock the land never lays would be missing from a whole world.
            RockLayers.Rock[] found = World.Value.Places.AsParallel().SelectMany(p => Column(World.Value.Layers, p.X, p.Z).Distinct()).Distinct().Order().ToArray();
            Assert.Equal(Enum.GetValues<RockLayers.Rock>().Where(rock => rock != RockLayers.Rock.None), found);
        }

        [Fact]
        public void OresBelongToTheirGeologyButAreNeverRuledOut()
        {
            var sums = new Dictionary<string, double>();
            int places = 0;
            double arcCopper = 0;
            double coreGold = 0;
            double coverGold = 0;
            int arcs = 0;
            int cores = 0;
            int covers = 0;
            // Arcs are rare, so one more patch of places lies on an arc.
            IEnumerable<RockLayers.Geology> onArc = Enumerable.Range(0, 400).Select(i => World.Value.Layers.GeologyAt(591200 + (i % 20 - 10) * 200, 416800 + (i / 20 - 10) * 200));
            foreach (RockLayers.Geology g in World.Value.Places.Select(p => p.Geology).Concat(onArc))
            {
                places++;
                foreach (string ore in OreGround.Ores)
                {
                    double factor = OreGround.FactorAt(ore, g);
                    Assert.InRange(factor, OreGround.Poorest, OreGround.Richest);
                    sums[ore] = sums.GetValueOrDefault(ore) + factor;
                }

                if (g.Arc > 0.4)
                {
                    arcs++;
                    arcCopper += OreGround.FactorAt("nativecopper", g);
                }
                else if (g.Core > 0.8)
                {
                    cores++;
                    coreGold += OreGround.FactorAt("gold", g);
                }
                else if (g.Craton * (1 - g.Shield) > 0.8)
                {
                    covers++;
                    coverGold += OreGround.FactorAt("gold", g);
                }
            }

            Assert.True(arcs > 20 && cores > 20 && covers > 20, $"{arcs} arcs, {cores} cores, {covers} covers");
            Assert.True(arcCopper / arcs > 1.8);
            Assert.True(coreGold / cores > 1.8);
            Assert.True(coverGold / covers < 0.8);
            Assert.All(sums, ore => Assert.InRange(ore.Value / places, 0.5, 1.8));
        }

        [Fact]
        public void OresOfOtherModsKeepTheirAmounts()
        {
            Assert.Equal(1, OreGround.FactorAt("someothermodsore", default));
            Assert.Equal(1, OreGround.FactorAt(null, default));
            Assert.Equal(140, OreGround.Adjust(140, 255, 1));
        }

        [Fact]
        public void OreMapsKeepTheirRange()
        {
            Assert.Equal(255, OreGround.Adjust(255, 255, OreGround.Richest));
            Assert.Equal(0, OreGround.Adjust(0, 0, OreGround.Richest));
            Assert.Equal(0, OreGround.Adjust(0, 255, OreGround.Poorest));
            Assert.InRange(OreGround.Adjust(0, 100, OreGround.Richest), 100, 255);
            Assert.InRange(OreGround.Adjust(100, 0, OreGround.Poorest), 20, 40);
        }

        [Fact]
        public void OnlyWorldsMadeWithItHaveThePlatesRock()
        {
            var old = new WorldRiverSettings { Version = 71 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.PlateStrata);
            Assert.False(old.LandOptions(true, true, 1).PlateStrata);
            Assert.True(new WorldRiverSettings().LandOptions(true, true, 1).PlateStrata);
            Assert.False(new WorldRiverSettings { PlateRock = false }.LandOptions(true, true, 1).PlateStrata);
        }
    }
}
