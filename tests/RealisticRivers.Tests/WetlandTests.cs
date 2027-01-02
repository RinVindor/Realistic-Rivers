using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Swamps, marshes, fens, bogs, salt marshes and mangroves (<see cref="Wetlands"/>) on hand-made ground.</summary>
    public class WetlandTests
    {
        private const int Seed = 4242;
        private const int Span = 6000;

        /// <summary>Ground with one slope, one climate and, when wanted, a stream along z = 3000.</summary>
        private sealed class PlainLand : Wetlands.IWetlandGround
        {
            public double Height { get; init; } = 5;

            public double Slope { get; init; }

            public double StreamKm2 { get; init; }

            public double Rain { get; init; } = 200;

            public double Temperature { get; init; } = 14;

            public bool Taken { get; init; }

            public double AboveFloor { get; init; }

            public (double Height, bool Taken) Look(double x, double z)
            {
                return (Height + Slope * x, Taken);
            }

            public double Relief(double x, double z)
            {
                return AboveFloor;
            }

            public (double Distance, double AreaKm2) Stream(double x, double z)
            {
                return StreamKm2 > 0 ? (Math.Abs(z - Span / 2), StreamKm2) : (1e6, 0);
            }

            (double Rain, double Temperature) Wetlands.IWetlandGround.Climate(double x, double z)
            {
                return (Rain, Temperature);
            }

            public double Ice(double x, double z)
            {
                return 0;
            }
        }

        private static List<Wetlands.Column> Columns(PlainLand land, int step = 16)
        {
            var wetlands = new Wetlands(Seed, 1, land);
            var columns = new List<Wetlands.Column>();
            for (int z = 0; z < Span; z += step)
            {
                for (int x = 0; x < Span; x += step)
                {
                    columns.Add(wetlands.At(x, z));
                }
            }

            return columns;
        }

        private static double Share(List<Wetlands.Column> columns, params Wetlands.Kind[] kinds)
        {
            return columns.Count(c => kinds.Contains(c.Kind)) / (double)columns.Count;
        }

        private static List<Wetlands.Column> Coast(double temperature, double exposure, double cliff = 0, double height = Wetlands.MarshTop + 0.4, double rain = 160, double inland = 60)
        {
            var wetlands = new Wetlands(Seed, 1, new PlainLand { Temperature = temperature, Rain = rain });
            var columns = new List<Wetlands.Column>();
            for (int z = 0; z < Span; z += 16)
            {
                for (int x = 0; x < Span; x += 16)
                {
                    columns.Add(wetlands.Coast(x, z, height, new Shores.Setting(inland, exposure, cliff, 0)));
                }
            }

            return columns;
        }

        [Fact]
        public void WorldsLockedEarlierHaveNoWetlands()
        {
            var old = new WorldRiverSettings { Version = 60 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.WetGround);
            var fresh = new WorldRiverSettings();
            WorldRiverSettings.Migrate(fresh);
            Assert.True(fresh.WetGround);
        }

        [Fact]
        public void MildValleyFloorsGrowSwampsAndMarshes()
        {
            List<Wetlands.Column> columns = Columns(new PlainLand { StreamKm2 = 20 });
            Assert.True(Share(columns, Wetlands.Kind.Swamp) > 0.03, "few swamps");
            Assert.True(Share(columns, Wetlands.Kind.Marsh) > 0.03, "few marshes");
            Assert.Equal(0, Share(columns, Wetlands.Kind.Bog, Wetlands.Kind.Fen, Wetlands.Kind.SaltMarsh, Wetlands.Kind.Mangrove));
        }

        [Fact]
        public void ColdValleyFloorsGrowFens()
        {
            List<Wetlands.Column> columns = Columns(new PlainLand { StreamKm2 = 20, Temperature = 2 });
            Assert.True(Share(columns, Wetlands.Kind.Fen) > 0.03, "few fens");
            Assert.Equal(0, Share(columns, Wetlands.Kind.Swamp, Wetlands.Kind.Marsh));
        }

        [Fact]
        public void CoolWetPlainsGrowBogsOnPeat()
        {
            List<Wetlands.Column> bogs = Columns(new PlainLand { Height = 40, Temperature = 6 }).Where(c => c.Kind != Wetlands.Kind.None).ToList();
            Assert.True(bogs.Count > 1000, $"only {bogs.Count} bog columns");
            Assert.All(bogs, c => Assert.Equal(Wetlands.Kind.Bog, c.Kind));
            Assert.All(bogs, c => Assert.InRange(c.Peat, 1, 6));
            double pools = bogs.Count(c => c.Surface != Wetlands.Surface.Ground) / (double)bogs.Count;
            Assert.InRange(pools, 0.02, 0.4);
        }

        [Fact]
        public void DrySteepFrozenOrTakenLandHasNone()
        {
            Assert.All(Columns(new PlainLand { StreamKm2 = 20, Rain = 40 }), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
            Assert.All(Columns(new PlainLand { StreamKm2 = 20, Slope = 0.2 }), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
            Assert.All(Columns(new PlainLand { StreamKm2 = 20, Temperature = -12 }), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
            Assert.All(Columns(new PlainLand { StreamKm2 = 20, Taken = true }), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
        }

        [Fact]
        public void TheChannelAndTheValleySidesStayFree()
        {
            // Too high above the sea for wet lowland, so only the river's floor counts.
            var wetlands = new Wetlands(Seed, 1, new PlainLand { StreamKm2 = 20, Height = 30, Temperature = 20 });
            var side = new Wetlands(Seed, 1, new PlainLand { StreamKm2 = 20, Height = 30, Temperature = 20, AboveFloor = 5 });
            for (int x = 0; x < Span; x += 8)
            {
                Assert.Equal(Wetlands.Kind.None, wetlands.At(x, Span / 2).Kind);
                Assert.Equal(Wetlands.Kind.None, side.At(x, Span / 2 + 200).Kind);
            }
        }

        [Fact]
        public void TheSameWhateverTheOrderAsked()
        {
            var land = new PlainLand { StreamKm2 = 20 };
            var forward = new Wetlands(Seed, 1, land);
            var backward = new Wetlands(Seed, 1, land);
            var first = new List<Wetlands.Column>();
            for (int i = 0; i < 4000; i++)
            {
                first.Add(forward.At(i * 37 % Span, i * 91 % Span));
            }

            for (int i = 3999; i >= 0; i--)
            {
                Assert.Equal(first[i], backward.At(i * 37 % Span, i * 91 % Span));
            }
        }

        [Fact]
        public void TheQuickLookNeverMissesOne()
        {
            var wetlands = new Wetlands(Seed, 1, new PlainLand { StreamKm2 = 20 });
            int seen = 0;
            for (int z = 0; z < Span; z += 32)
            {
                for (int x = 0; x < Span; x += 32)
                {
                    bool any = false;
                    for (int k = 0; k < 16; k++)
                    {
                        any |= wetlands.At(x + k % 4 * 8, z + k / 4 * 8).Kind != Wetlands.Kind.None;
                    }

                    seen += any ? 1 : 0;
                    Assert.True(!any || wetlands.MayTouch(x, z, 32), $"missed at {x}, {z}");
                }
            }

            Assert.True(seen > 100);
        }

        [Fact]
        public void NearestFindsTheKindAskedFor()
        {
            var wetlands = new Wetlands(Seed, 1, new PlainLand { StreamKm2 = 20 });
            (double X, double Z)? swamp = wetlands.Nearest(Wetlands.Kind.Swamp, 3000, 3000, 4000);
            Assert.NotNull(swamp);
            Assert.Equal(Wetlands.Kind.Swamp, wetlands.At(swamp.Value.X, swamp.Value.Z).Kind);
            Assert.Null(wetlands.Nearest(Wetlands.Kind.Bog, 3000, 3000, 2000));
        }

        [Fact]
        public void ShelteredCoastsGrowSaltMarshOrMangroveByWarmth()
        {
            List<Wetlands.Column> mild = Coast(12, 0.05);
            List<Wetlands.Column> warm = Coast(26, 0.05);
            Assert.True(Share(mild, Wetlands.Kind.SaltMarsh) > 0.2, "little salt marsh");
            Assert.Equal(0, Share(mild, Wetlands.Kind.Mangrove));
            Assert.True(Share(warm, Wetlands.Kind.Mangrove) > 0.2, "little mangrove");
            Assert.Equal(0, Share(warm, Wetlands.Kind.SaltMarsh));

            // Ground level with the sea's top, cut by creeks.
            Assert.Contains(mild, c => c.Kind == Wetlands.Kind.SaltMarsh && c.Surface == Wetlands.Surface.DeepPool);
            Assert.All(mild.Where(c => c.Share > 0.99 && c.Surface == Wetlands.Surface.Ground), c => Assert.InRange(c.Height, Wetlands.MarshTop - 0.5, Wetlands.MarshTop + 0.01));
        }

        [Fact]
        public void RedMangrovesStandInTheWaterAndBlackOnesBehind()
        {
            List<(string Code, float Size)> Grow(Wetlands.Surface surface, float inland, double temperature) => Enumerable.Range(0, 1000)
                .Select(i => WetlandPlants.MangroveAt(Seed, i * 7, i * 13, new Wetlands.Column { Kind = Wetlands.Kind.Mangrove, Surface = surface, Inland = inland, Temperature = temperature }))
                .ToList();
            double Black(List<(string Code, float Size)> trees) => trees.Count(t => t.Code == WetlandPlants.BlackMangroveCode) / (double)trees.Count;

            List<(string Code, float Size)> warm = Grow(Wetlands.Surface.Ground, 60, 27);
            List<(string Code, float Size)> cool = Grow(Wetlands.Surface.Ground, 60, 20);
            Assert.Equal(0, Black(Grow(Wetlands.Surface.Pool, 60, 27)));
            Assert.InRange(Black(Grow(Wetlands.Surface.Ground, -20, 27)), 0.02, 0.2);
            Assert.InRange(Black(warm), 0.8, 0.98);
            Assert.True(cool.Average(t => t.Size) < 0.8 * warm.Average(t => t.Size), "cool coasts do not grow smaller mangroves");
            Assert.All(warm.Concat(cool), t => Assert.InRange(t.Size, WetlandPlants.SmallestMangrove - 0.001, WetlandPlants.LargestMangrove));
        }

        [Fact]
        public void LargerMangrovesStandFartherApartAndOffTheCreeks()
        {
            int Trees(Wetlands.Surface surface, bool added) => Enumerable.Range(0, 240 * 240)
                .Count(i => WetlandPlants.TreeAt(Seed, i % 240, i / 240, new Wetlands.Column { Kind = Wetlands.Kind.Mangrove, Surface = surface, Share = 1 }, added));

            Assert.InRange(Trees(Wetlands.Surface.Pool, true), 1, (int)(0.65 * Trees(Wetlands.Surface.Pool, false)));
            Assert.Equal(0, Trees(Wetlands.Surface.DeepPool, true));
            Assert.True(Trees(Wetlands.Surface.DeepPool, false) > 0);
        }

        [Fact]
        public void OpenSteepHighOrFrozenCoastsHaveNone()
        {
            Assert.All(Coast(12, 0.5), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
            Assert.All(Coast(12, 0.05, cliff: 0.8), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
            Assert.All(Coast(12, 0.05, height: 4), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
            Assert.All(Coast(-10, 0.05), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
            Assert.All(Coast(12, 0.05, inland: 400), c => Assert.Equal(Wetlands.Kind.None, c.Kind));
        }

        [Fact]
        public void TreesNeverStandSideBySide()
        {
            var swamp = new Wetlands.Column { Kind = Wetlands.Kind.Swamp, Share = 1, Temperature = 16 };
            int trees = 0;
            for (int z = -350; z < 350; z++)
            {
                for (int x = -350; x < 350; x++)
                {
                    if (!WetlandPlants.TreeAt(Seed, x, z, swamp))
                    {
                        continue;
                    }

                    trees++;
                    Assert.False(WetlandPlants.TreeAt(Seed, x + 1, z, swamp) || WetlandPlants.TreeAt(Seed, x, z + 1, swamp));
                }
            }

            Assert.InRange(trees, 7000, 10000);
        }

        [Theory]
        [InlineData(12, 0.25, 0.5)]
        [InlineData(18, 0.25, 0.5)]
        [InlineData(26, 0, 0)]
        [InlineData(-1, 0, 0)]
        public void WillowsAreAShareOfASwampsTrees(double temperature, double least, double most)
        {
            int willows = 0;
            for (int i = 0; i < 40000; i++)
            {
                willows += WetlandPlants.WillowAt(Seed, 3 * (i % 200), 3 * (i / 200), temperature) ? 1 : 0;
            }

            Assert.InRange(willows / 40000.0, least, most);
        }

        [Fact]
        public void PlantsFitTheirWetland()
        {
            WetlandPlants.Plant[] In(Wetlands.Kind kind, Wetlands.Surface surface, double temperature)
            {
                var column = new Wetlands.Column { Kind = kind, Surface = surface, Share = 1, Temperature = temperature };
                return Enumerable.Range(0, 40000).Select(i => WetlandPlants.At(Seed, i % 200, i / 200, column)).Distinct().ToArray();
            }

            Assert.Contains(WetlandPlants.Plant.Papyrus, In(Wetlands.Kind.Marsh, Wetlands.Surface.Pool, 28));
            Assert.DoesNotContain(WetlandPlants.Plant.Papyrus, In(Wetlands.Kind.Marsh, Wetlands.Surface.Pool, 12));
            Assert.Contains(WetlandPlants.Plant.Heather, In(Wetlands.Kind.Bog, Wetlands.Surface.Ground, 5));
            Assert.Equal(new[] { WetlandPlants.Plant.None }, In(Wetlands.Kind.SaltMarsh, Wetlands.Surface.Pool, 12));
            Assert.All(In(Wetlands.Kind.Marsh, Wetlands.Surface.DeepPool, 12), p => Assert.True(p is WetlandPlants.Plant.None or WetlandPlants.Plant.Lily));
        }
    }
}
