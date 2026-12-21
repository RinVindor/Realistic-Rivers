using System;
using System.Linq;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Volcanoes on own land: placed by the plates, shaped at block scale, fitted under the top of the world.</summary>
    public class VolcanoTests
    {
        private const double Centre = 512000;

        private static Volcanoes Make(int seed, double amount = 1)
        {
            var continents = new Continents(new Plates(seed, 1), seed, 0.6, 1, null, true);
            return new Volcanoes(seed, continents, 1.5, amount);
        }

        [Fact]
        public void VolcanoesStandWhereThePlatesFeedThem()
        {
            foreach (int seed in new[] { 4242, 777 })
            {
                var continents = new Continents(new Plates(seed, 1), seed, 0.6, 1, null, true);
                var volcanoes = new Volcanoes(seed, continents, 1.5);
                var list = volcanoes.Near(Centre, Centre, 60000);
                Assert.True(list.Count >= 5, $"seed {seed}: only {list.Count} volcanoes within 60 km");
                Assert.All(list, v => Assert.NotEqual(Continents.VolcanicSetting.None, v.Setting));
                Assert.All(list, v => Assert.True(continents.VolcanismAt(v.X, v.Z).Setting == v.Setting || v.Radius > Volcanoes.SmallReach));

                // Land volcanoes stand on land; arcs and rifts give andesite or basalt as their kind of volcanism does.
                Assert.All(list.Where(v => v.Setting == Continents.VolcanicSetting.ContinentalArc || v.Setting == Continents.VolcanicSetting.Rift || v.Setting == Continents.VolcanicSetting.LandHotspot), v => Assert.True(continents.ElevationAt(v.X, v.Z) >= 0.05));
                Assert.All(list.Where(v => v.Setting == Continents.VolcanicSetting.ContinentalArc || v.Setting == Continents.VolcanicSetting.IslandArc), v => Assert.Equal(Volcanoes.Rock.Andesite, v.Rock));
                Assert.All(list.Where(v => v.Setting == Continents.VolcanicSetting.OceanHotspot || v.Setting == Continents.VolcanicSetting.Rift), v => Assert.Equal(Volcanoes.Rock.Basalt, v.Rock));
            }
        }

        [Fact]
        public void TheSameSeedGivesTheSameVolcanoes()
        {
            Volcanoes a = Make(4242);
            Volcanoes b = Make(4242);
            var first = a.Near(Centre, Centre, 40000);
            var second = b.Near(Centre, Centre, 40000);
            Assert.Equal(first.Select(v => (v.X, v.Z, v.Kind, v.Height)), second.Select(v => (v.X, v.Z, v.Kind, v.Height)));
            foreach (Volcanoes.Volcano v in first.Take(5))
            {
                for (int k = 0; k < 20; k++)
                {
                    double x = v.X + (k - 10) * 37.3;
                    double z = v.Z + (k % 7 - 3) * 51.1;
                    Assert.Equal(a.At(x, z).Raise, b.At(x, z).Raise);
                }
            }
        }

        [Fact]
        public void AmountSetsHowMany()
        {
            Assert.Empty(Make(4242, 0).Near(Centre, Centre, 60000));
            Assert.Equal(0, Make(4242, 0).At(Centre, Centre).Raise);
            int one = Make(4242, 1).Near(Centre, Centre, 60000).Count;
            int two = Make(4242, 2).Near(Centre, Centre, 60000).Count;
            Assert.True(two > one, $"amount 2 gave {two}, amount 1 gave {one}");
        }

        [Fact]
        public void ShapesRiseToTheirSummitsAndFallToNothingAtTheirFoot()
        {
            Volcanoes volcanoes = Make(777);
            var list = volcanoes.Near(Centre, Centre, 80000);
            Volcanoes.Volcano strato = list.First(v => v.Kind == Volcanoes.Kind.Stratovolcano && v.Age == Volcanoes.Age.Young);
            Volcanoes.Column summit = volcanoes.At(strato.X + strato.CraterRadius, strato.Z);
            Volcanoes.Column middle = volcanoes.At(strato.X, strato.Z);
            Volcanoes.Column flank = volcanoes.At(strato.X + 0.5 * strato.Radius, strato.Z);
            Assert.InRange(summit.Raise, 0.6 * strato.Height, strato.Height);
            Assert.True(middle.Raise < summit.Raise - 0.5 * strato.CraterDepth, "the summit crater is hollow");
            Assert.InRange(flank.Raise, 0.02 * strato.Height, 0.3 * strato.Height);
            Assert.Equal(Volcanoes.Rock.Andesite == strato.Rock ? Volcanoes.Rock.Andesite : Volcanoes.Rock.Basalt, flank.Rock);
            Assert.Equal(0, volcanoes.At(strato.X + strato.Radius + 3000, strato.Z).Raise, 6);

            // A caldera's floor lies level (the land under it is flattened) below its rim.
            Volcanoes.Volcano caldera = list.FirstOrDefault(v => v.Kind == Volcanoes.Kind.Caldera);
            if (caldera != null)
            {
                Volcanoes.Column floor = volcanoes.At(caldera.X, caldera.Z);
                Volcanoes.Column rim = volcanoes.At(caldera.X + caldera.CraterRadius * 1.12, caldera.Z);
                Assert.Equal(1, floor.Flatten, 3);
                Assert.True(floor.Raise < 0.2 * caldera.Height);
                Assert.True(rim.Raise > floor.Raise + 0.4 * caldera.Height);
            }

            // Cinder cones keep their own steepness: height about half their radius, a crater at the top.
            Volcanoes.Volcano field = list.First(v => v.Kind == Volcanoes.Kind.CinderField);
            Volcanoes.Cone cone = field.Cones[0];
            Assert.InRange(cone.Height / cone.Radius, 0.4, 0.56);
            Assert.True(volcanoes.At(cone.X, cone.Z).Raise > 0);
            Assert.Equal(cone.Age == Volcanoes.Age.Young, volcanoes.At(cone.X + 0.5 * cone.Radius, cone.Z).Scoria);
        }

        [Fact]
        public void VolcanoesShrinkToFitUnderTheTop()
        {
            Volcanoes.Volcano strato = Make(777).Near(Centre, Centre, 80000).First(v => v.Kind == Volcanoes.Kind.Stratovolcano);
            double height = strato.Height;
            Assert.True(Volcanoes.FitUnder(strato, height + 10));
            Assert.Equal(height, strato.Height);
            Assert.True(Volcanoes.FitUnder(strato, 0.7 * height));
            Assert.Equal(0.7 * height, strato.Height, 6);
            Assert.False(Volcanoes.FitUnder(strato, 0.2 * height));
        }

        [Fact]
        public void GeologicActivityScalesHowManyAroundRare()
        {
            Assert.Equal(1, Volcanoes.AmountFor(1, 0.05), 6);
            Assert.Equal(0, Volcanoes.AmountFor(1, 0));
            Assert.Equal(Math.Sqrt(2), Volcanoes.AmountFor(1, 0.1), 6);
            Assert.Equal(2, Volcanoes.AmountFor(1, 0.2), 6);
            Assert.Equal(Volcanoes.MaxAmount, Volcanoes.AmountFor(3, 0.4), 6);
        }

        [Fact]
        public void LavaHeatStaysUnderTheVolcanosMiddle()
        {
            Volcanoes volcanoes = Make(777);
            Volcanoes.Volcano young = volcanoes.Near(Centre, Centre, 80000).First(v => v.Age == Volcanoes.Age.Young && v.Kind != Volcanoes.Kind.CinderField);
            Assert.Equal(1, volcanoes.CoreHeatAt(young.X, young.Z), 6);
            Assert.True(volcanoes.CoreHeatAt(young.X + 0.7 * young.Radius, young.Z) <= volcanoes.HeatAt(young.X + 0.7 * young.Radius, young.Z));

            // The game lays cave lava from geologic activity 88 (of the layer's 230 at full heat): around the volcano that
            // ground is now a small part of what the wide heat made.
            int wide = 0;
            int core = 0;
            double reach = 1.4 * young.Radius;
            for (double dz = -reach; dz <= reach; dz += reach / 20)
            {
                for (double dx = -reach; dx <= reach; dx += reach / 20)
                {
                    wide += 230 * volcanoes.HeatAt(young.X + dx, young.Z + dz) >= 88 ? 1 : 0;
                    core += 230 * volcanoes.CoreHeatAt(young.X + dx, young.Z + dz) >= 88 ? 1 : 0;
                }
            }

            Assert.True(core > 0);
            Assert.True(core * 3 < wide, $"lava ground {core} of {wide} points");
        }

        [Fact]
        public void VentLavaStaysWithinAFewHundredBlocksEvenUnderABigShield()
        {
            // Seed and spot from a world in game: a young shield 4 km across whose middle put cave lava under 2.4 km.
            const int seed = 1034325523;
            var continents = new Continents(new Plates(seed, 1), seed, 0.6, 1, null, true);
            var volcanoes = new Volcanoes(seed, continents, 1.5);
            Volcanoes.Volcano shield = volcanoes.Near(506700, 531130, 3000).First();
            Assert.True(shield.Radius > 2000, $"radius {shield.Radius}");
            Assert.True(230 * volcanoes.CoreHeatAt(506700, 531130) >= 88);
            Assert.True(230 * volcanoes.VentHeatAt(506700, 531130) < 88);

            Assert.Equal(volcanoes.CoreHeatAt(shield.X, shield.Z), volcanoes.VentHeatAt(shield.X, shield.Z), 6);
            for (double r = 0; r < 2 * shield.Radius; r += 25)
            {
                Assert.True(volcanoes.VentHeatAt(shield.X + r, shield.Z) <= volcanoes.CoreHeatAt(shield.X + r, shield.Z) + 1e-9);
                if (r >= Volcanoes.VentEdge)
                {
                    Assert.True(230 * volcanoes.VentHeatAt(shield.X + r, shield.Z) < 88, $"lava at {r} blocks");
                }
            }
        }

        [Fact]
        public void VolcanoesAreHotAndTheLandFarFromThemIsNot()
        {
            Volcanoes volcanoes = Make(777);
            var list = volcanoes.Near(Centre, Centre, 80000);
            Volcanoes.Volcano young = list.First(v => v.Age == Volcanoes.Age.Young && v.Kind != Volcanoes.Kind.CinderField);
            Assert.Equal(1, volcanoes.HeatAt(young.X, young.Z), 6);
            Assert.True(volcanoes.HeatAt(young.X + 0.5 * young.Radius, young.Z) > 0.9);
            Assert.Equal(0, volcanoes.HeatAt(young.X + 1.5 * young.Radius, young.Z), 6);
            Volcanoes.Volcano old = list.FirstOrDefault(v => v.Age == Volcanoes.Age.Old);
            if (old != null)
            {
                Assert.True(volcanoes.HeatAt(old.X, old.Z) < 0.6);
            }

            // Far from any volcano: no heat.
            Assert.Equal(0, volcanoes.HeatAt(300000, 300000) * (volcanoes.Near(300000, 300000, 8000).Count == 0 ? 1 : 0));
        }

        [Fact]
        public void ConcaveFlanksAreSteepestAtTheTop()
        {
            double top = Volcanoes.Concave(0) - Volcanoes.Concave(0.05);
            double middle = Volcanoes.Concave(0.5) - Volcanoes.Concave(0.55);
            double foot = Volcanoes.Concave(0.9) - Volcanoes.Concave(0.95);
            Assert.Equal(1, Volcanoes.Concave(0), 6);
            Assert.Equal(0, Volcanoes.Concave(1), 6);
            Assert.True(top > middle && middle > foot && foot > 0);
        }
    }
}
