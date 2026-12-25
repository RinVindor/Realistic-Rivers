using System;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Ice-age glaciers on own land: the snow line, glacial carving and the fjords it leaves.</summary>
    public class GlacierTests
    {
        private const int Width = 60;
        private const int Depth = 30;
        private const double Cell = 384;

        /// <summary>A coastal range: sea along the west edge, land rising east of it, run as a wide window is.</summary>
        private static LandscapeSimulation CoastalRange(float? iceLine)
        {
            var sim = new LandscapeSimulation(Width, Depth, Cell);
            if (iceLine != null)
            {
                sim.IceLine = Enumerable.Repeat(iceLine.Value, Width * Depth).ToArray();
            }

            for (int z = 0; z < Depth; z++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = z * Width + x;
                    sim.IsSea[i] = x < 2;
                    sim.Uplift[i] = 0.65f;
                    sim.Heights[i] = sim.IsSea[i] ? LandscapeWorld.SeaFloor : (float)(2 + 20 * ValueNoise.Sample(9, x * Cell, z * Cell, 1500));
                    if (!sim.IsSea[i] && (z == 0 || z == Depth - 1 || x == Width - 1))
                    {
                        sim.Pinned[i] = true;
                        sim.Heights[i] = 60;
                    }
                }
            }

            sim.Run(400, LandscapeWorld.Incision, LandscapeWorld.WideDiffusion, 0.05, LandscapeWorld.SeaFloor);
            return sim;
        }

        [Fact]
        public void TheSnowLineFallsWhereItIsColder()
        {
            var warm = new Glaciers((x, z) => 20);
            var mild = new Glaciers((x, z) => 8);
            var cold = new Glaciers((x, z) => -10);
            Assert.True(warm.IceLineAt(0, 0) > mild.IceLineAt(0, 0));
            Assert.True(mild.IceLineAt(0, 0) > cold.IceLineAt(0, 0));
            Assert.Equal(Glaciers.LowestIceLine, cold.IceLineAt(0, 0));
            Assert.Equal(Glaciers.NoIce, new Glaciers((x, z) => 90).IceLineAt(0, 0));

            // A taller world spreads the same cooling over more blocks: the line sits lower in the simulation's blocks.
            Assert.True(new Glaciers((x, z) => 8, 1.5).IceLineAt(0, 0) < mild.IceLineAt(0, 0));
        }

        [Fact]
        public void TheSnowLineStaysOffTheLowlandWhenItIsSpared()
        {
            var cold = new Glaciers((x, z) => -10, 1.5, true, true);
            Assert.Equal(Glaciers.SparedLowlandLine, cold.IceLineAt(0, 0));

            // Where it is warm enough for the line to lie higher, nothing changes.
            Assert.Equal(new Glaciers((x, z) => 15, 1.5, true).IceLineAt(0, 0), new Glaciers((x, z) => 15, 1.5, true, true).IceLineAt(0, 0));
        }

        [Fact]
        public void GlaciersCutBelowSeaLevelOnlyNearTheSea()
        {
            Assert.Equal(LandscapeWorld.SeaFloor, Glaciers.LowestBedAt(0));
            Assert.Equal(LandscapeWorld.SeaFloor, Glaciers.LowestBedAt(Glaciers.FjordReach));
            Assert.Equal(0, Glaciers.LowestBedAt(Glaciers.FjordEnd));
            float last = LandscapeWorld.SeaFloor;
            for (double d = 0; d <= Continents.InlandCap; d += 250)
            {
                Assert.True(Glaciers.LowestBedAt(d) >= last);
                last = Glaciers.LowestBedAt(d);
            }

            Assert.True(last > 0);
        }

        [Fact]
        public void ColdLandInsideAContinentIsNotWornFlat()
        {
            // The seed and climate of a world whose cold interior came out as a drowned plain.
            const int seed = 19403645;
            LandscapeWorld World(bool spare)
            {
                var plates = new Plates(seed, 1);
                var continents = new Continents(plates, seed, 0.6, 1, null, true);
                bool[] Sea(double originX, double originZ, int step, int size)
                {
                    var sea = new bool[size * size];
                    for (int i = 0; i < sea.Length; i++)
                    {
                        sea[i] = continents.SeaValueAt(originX + i % size * step, originZ + i / size * step) > Continents.OpenSeaValue;
                    }

                    return sea;
                }

                return new LandscapeWorld(seed, 1, Sea, new LandOptions { Pace = 6, WidePace = 6, OceanCoasts = true, ValleyFloors = true }, continents, glaciers: new Glaciers((x, z) => 0, 1.5, true, spare));
            }

            double Drowned(LandscapeWorld world)
            {
                int low = 0;
                for (int i = 0; i < 40 * 40; i++)
                {
                    low += world.WideAt(507904 + i % 40 * 640, 488000 + i / 40 * 640) < 2 ? 1 : 0;
                }

                return low / 1600.0;
            }

            double before = Drowned(World(false));
            double after = Drowned(World(true));
            Assert.True(before > 0.3, $"without sparing, {before:0.00} of the land is drowned or flat");
            Assert.True(after < 0.2, $"with sparing, {after:0.00} of the land is drowned or flat");
        }

        [Fact]
        public void TheClimateIsReadSmoothlyBetweenItsPoints()
        {
            var glaciers = new Glaciers((x, z) => x / Glaciers.ClimateCell);
            Assert.Equal(0.5, glaciers.SeaLevelTemperatureAt(Glaciers.ClimateCell / 2.0, 77), 6);
            Assert.Equal(3.25, glaciers.SeaLevelTemperatureAt(3.25 * Glaciers.ClimateCell, -5000), 6);
        }

        [Fact]
        public void StreamsNeverCutBelowSeaLevelButGlaciersDo()
        {
            LandscapeSimulation rivers = CoastalRange(null);
            LandscapeSimulation glaciers = CoastalRange(5);
            float LowestLand(LandscapeSimulation sim) => Enumerable.Range(0, Width * Depth).Where(i => !sim.IsSea[i]).Min(i => sim.Heights[i]);
            Assert.True(LowestLand(rivers) >= -0.01f, $"streams cut to {LowestLand(rivers)}");
            Assert.True(LowestLand(glaciers) < -LandscapeWorld.FjordDepth * 3, $"glaciers cut only to {LowestLand(glaciers)}");
            Assert.Contains(glaciers.Ice, t => t > 0);
            Assert.All(rivers.Ice, t => Assert.Equal(0, t));
        }

        [Fact]
        public void LandBelowSeaLevelIsOnlyTheGlaciersTroughs()
        {
            // The drowned land is narrow arms, not the whole coast: most land next to the sea stays above it.
            LandscapeSimulation sim = CoastalRange(5);
            int shore = 0;
            int drowned = 0;
            for (int z = 1; z < Depth - 1; z++)
            {
                int i = z * Width + 2;
                shore++;
                drowned += sim.Heights[i] < -LandscapeWorld.FjordDepth ? 1 : 0;
            }

            Assert.InRange(drowned, 1, shore / 2);
        }

        [Fact]
        public void NoGlaciersWhereItIsTooWarm()
        {
            LandscapeSimulation rivers = CoastalRange(null);
            LandscapeSimulation warm = CoastalRange(Glaciers.NoIce);
            Assert.Equal(rivers.Heights, warm.Heights);
        }

        [Fact]
        public void WorldsWithGlaciersMakeFjordsOnlyWhereItIsCold()
        {
            static bool[] SeaWest(double originX, double originZ, int step, int size)
            {
                var sea = new bool[size * size];
                for (int z = 0; z < size; z++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        sea[z * size + x] = originX + x * step < 0;
                    }
                }

                return sea;
            }

            var cold = new LandscapeWorld(4242, 1, SeaWest, new LandOptions { Pace = 3, OceanCoasts = true, ValleyFloors = true }, glaciers: new Glaciers((x, z) => 2));
            var warm = new LandscapeWorld(4242, 1, SeaWest, new LandOptions { Pace = 3, OceanCoasts = true, ValleyFloors = true }, glaciers: new Glaciers((x, z) => 40));
            int coldFjords = 0;
            int warmFjords = 0;
            for (int z = 0; z < 60; z++)
            {
                for (int x = 0; x < 30; x++)
                {
                    double bx = 32 + x * 128.0;
                    double bz = 1000 + z * 128.0;
                    (double ground, _, _, double share) = cold.ShapedWithFjords(bx, bz);
                    coldFjords += ground < -LandscapeWorld.FjordDepth && share > 0.25 ? 1 : 0;
                    (ground, _, _, share) = warm.ShapedWithFjords(bx, bz);
                    warmFjords += ground < -LandscapeWorld.FjordDepth && share > 0.25 ? 1 : 0;
                }
            }

            Assert.True(coldFjords > 0, "a cold coast should have fjords");
            Assert.Equal(0, warmFjords);
        }
    }
}
