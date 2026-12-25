using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Gorges, braided reaches and oxbow lakes along planned rivers.</summary>
    public class RiverFormTests
    {
        private const int Sea = 110;
        private const int TileSize = 4096;
        private const int Middle = 2048;
        private const int Spacing = 8;

        /// <summary>A valley floor following a river that runs east along <see cref="Middle"/>, at a height given by x.</summary>
        private sealed class ValleyFloor : IGround
        {
            private readonly Func<int, int> floor;
            private readonly int halfWidth;

            public ValleyFloor(Func<int, int> floor, int halfWidth = 400)
            {
                this.floor = floor;
                this.halfWidth = halfWidth;
            }

            public int SeaLevel => Sea;

            public int MapSizeX => TileSize;

            public int MapSizeZ => TileSize;

            public bool Erodible => false;

            public GroundColumn At(int x, int z)
            {
                return new GroundColumn(floor(x) + (Math.Abs(z - Middle) > halfWidth ? 20 : 0), false, 128);
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
            }

            public bool StaysWet(int groundY, int rain)
            {
                return groundY < Sea - 1;
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
                layers.Fill(1f);
            }
        }

        /// <summary>A river from edge to edge of the tile, its water a block under the floor.</summary>
        private static RiverTile River(ValleyFloor ground, double areaKm2)
        {
            var builder = new RiverTileBuilder { SeaLevel = Sea };
            builder.ChainStart.Add(0);
            builder.ChainIsDistributary.Add(false);
            double width = RiverHydraulics.Width(RiverHydraulics.Discharge(areaKm2));
            for (int x = 0; x < TileSize; x += Spacing)
            {
                int height = ground.At(x, Middle).Height;
                builder.Points.Add(new RiverPoint
                {
                    X = x,
                    Z = Middle + 20 * Math.Sin(x / 60.0),
                    HalfWidth = (float)(width / 2),
                    Depth = 2,
                    WaterY = height - 1,
                    GroundY = height,
                    LakeY = WaterProfile.NoLake,
                    AreaKm2 = (float)areaKm2,
                });
            }

            var grid = new PlanningGrid(0, 0, 64, TileSize / 64, TileSize / 64);
            return new RiverTile(0, 0, TileSize, grid, builder);
        }

        private static WorldRiverSettings World()
        {
            var world = new WorldRiverSettings { TileSize = TileSize, Halo = 1024, CellSize = 64 };
            world.Validate();
            return world;
        }

        /// <summary>The first seed's tile that gets a landform of a kind.</summary>
        private static (RiverTile Tile, RiverTile Before, int Seed) With(RiverFormKind kind, ValleyFloor ground, double areaKm2)
        {
            RiverTile before = River(ground, areaKm2);
            for (int seed = 0; seed < 40; seed++)
            {
                RiverTile tile = RiverForms.Add(before, ground, World(), seed);
                if (tile.Forms.Any(f => f.Kind == kind))
                {
                    return (tile, before, seed);
                }
            }

            throw new InvalidOperationException($"no {kind} in 40 seeds");
        }

        private static ValleyFloor Steps() => new ValleyFloor(x => 170 - Math.Clamp((x - 1800) / 20, 0, 24));

        private static ValleyFloor Slope() => new ValleyFloor(x => 180 - x / 80);

        private static ValleyFloor Plain() => new ValleyFloor(_ => 130);

        private static IEnumerable<int> Points(RiverTile tile, int chain)
        {
            return Enumerable.Range(tile.ChainStart[chain], tile.ChainEnd(chain) - tile.ChainStart[chain]);
        }

        [Fact]
        public void WaterfallsOverCliffsHavePlungePools()
        {
            // Too small a river to cut a gorge, over a cliff of 24 blocks.
            var cliff = new ValleyFloor(x => x < Middle ? 170 : 146);
            RiverTile before = River(cliff, 0.8);
            RiverTile tile = RiverForms.Add(before, cliff, World(), 7);
            RiverForm falls = Assert.Single(tile.Forms, f => f.Kind == RiverFormKind.Falls);
            Assert.Equal(24, falls.Size);
            int foot = Points(tile, 0).First(p => tile.X[p] >= Middle);
            Assert.Equal(6, tile.Depth[foot]);
            Assert.True(tile.HalfWidth[foot] > before.HalfWidth[foot]);
            Assert.All(Points(tile, 0), p => Assert.Equal(before.WaterY[p], tile.WaterY[p]));
            Assert.Equal(before.Depth[foot - 1], tile.Depth[foot - 1]);
            Assert.Equal(before.Depth[foot + 2], tile.Depth[foot + 2]);

            WorldRiverSettings old = World();
            old.Version = 66;
            WorldRiverSettings.Migrate(old);
            Assert.DoesNotContain(RiverForms.Add(before, cliff, old, 7).Forms, f => f.Kind == RiverFormKind.Falls);
        }

        [Fact]
        public void WorldsLockedEarlierHaveNoRiverLandforms()
        {
            var old = new WorldRiverSettings { Version = 59 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.RiverLandforms);
            var fresh = new WorldRiverSettings();
            WorldRiverSettings.Migrate(fresh);
            Assert.True(fresh.RiverLandforms);
        }

        [Fact]
        public void AGorgeGathersTheFallAtItsHeadAndLeavesTheRestAlone()
        {
            (RiverTile tile, RiverTile before, _) = With(RiverFormKind.Gorge, Steps(), 40);
            RiverForm gorge = tile.Forms.Single(f => f.Kind == RiverFormKind.Gorge);
            List<int> points = Points(tile, 0).ToList();
            int biggest = points.Skip(1).Max(p => tile.WaterY[p - 1] - tile.WaterY[p]);
            Assert.True(biggest >= 8, $"the largest fall is {biggest} blocks");
            Assert.All(points.Skip(1), p => Assert.True(tile.WaterY[p] <= tile.WaterY[p - 1], "water rises downstream"));
            Assert.All(points, p => Assert.True(tile.WaterY[p] <= before.WaterY[p], "water stands above its plan"));
            Assert.Equal(before.WaterY[0], tile.WaterY[0]);
            Assert.Equal(before.WaterY[points[^1]], tile.WaterY[points[^1]]);
            Assert.Contains(points, p => tile.Gorge[p] && tile.GroundY[p] - tile.WaterY[p] >= 10);
            Assert.InRange(gorge.X, 900, 2400);
        }

        [Fact]
        public void NoWaterStandsOpenAtAGorgesFalls()
        {
            ValleyFloor ground = Steps();
            (RiverTile tile, _, int seed) = With(RiverFormKind.Gorge, ground, 40);
            RiverForm gorge = tile.Forms.Single(f => f.Kind == RiverFormKind.Gorge);
            AssertHeld(tile, ground, seed, (int)gorge.X, (int)gorge.Z, 60);
        }

        [Fact]
        public void ASteepWideValleyFloorBraids()
        {
            ValleyFloor ground = Slope();
            (RiverTile tile, _, int seed) = With(RiverFormKind.Braid, ground, 40);
            List<int> side = Enumerable.Range(0, tile.ChainCount).Where(c => tile.ChainForms[c] == ChainForm.SideChannel).ToList();
            Assert.True(side.Count >= 2);
            foreach (int chain in side)
            {
                int first = tile.ChainStart[chain];
                int last = tile.ChainEnd(chain) - 1;
                Assert.True(Points(tile, 0).Min(p => Math.Abs(tile.X[p] - tile.X[first]) + Math.Abs(tile.Z[p] - tile.Z[first])) < 1, "a side channel starts away from its river");
                Assert.True(Points(tile, 0).Min(p => Math.Abs(tile.X[p] - tile.X[last]) + Math.Abs(tile.Z[p] - tile.Z[last])) < 1, "a side channel ends away from its river");
                Assert.All(Points(tile, chain).Skip(1), p => Assert.True(tile.WaterY[p] <= tile.WaterY[p - 1]));
            }

            RiverForm braid = tile.Forms.First(f => f.Kind == RiverFormKind.Braid);
            AssertHeld(tile, ground, seed, (int)braid.X, (int)braid.Z, 100);
            Assert.Contains(Columns(tile, ground, seed, (int)braid.X, (int)braid.Z, 60).Values, c => c.GravelBar);
        }

        [Fact]
        public void ANarrowValleyDoesNotBraid()
        {
            var ground = new ValleyFloor(x => 180 - x / 80, 16);
            RiverTile river = River(ground, 40);
            Assert.All(Enumerable.Range(0, 20), seed => Assert.DoesNotContain(RiverForms.Add(river, ground, World(), seed).Forms, f => f.Kind == RiverFormKind.Braid));
        }

        [Fact]
        public void OxbowsHoldStillWaterClearOfTheRiver()
        {
            ValleyFloor ground = Plain();
            (RiverTile tile, _, int seed) = With(RiverFormKind.Oxbow, ground, 40);
            foreach (int chain in Enumerable.Range(0, tile.ChainCount).Where(c => tile.ChainForms[c] == ChainForm.Oxbow))
            {
                double gap = Points(tile, chain).Min(p => Points(tile, 0).Min(q =>
                    Math.Sqrt(Math.Pow(tile.X[p] - tile.X[q], 2) + Math.Pow(tile.Z[p] - tile.Z[q], 2)) - tile.HalfWidth[p] - tile.HalfWidth[q]));
                Assert.True(gap >= 3, $"only {gap:0.0} blocks of land between an oxbow and its river");
            }

            RiverForm oxbow = tile.Forms.First(f => f.Kind == RiverFormKind.Oxbow);
            ColumnOutcome water = Columns(tile, ground, seed, (int)oxbow.X, (int)oxbow.Z, 1)[((int)oxbow.X, (int)oxbow.Z)];
            Assert.Equal(WaterKind.Still, water.Water);
            Assert.True(water.WaterTop - water.SolidTop >= 2);
            AssertHeld(tile, ground, seed, (int)oxbow.X, (int)oxbow.Z, 80);
        }

        [Fact]
        public void OnlySteepRiversHaveGorgesAndOnlyLowlandOnesOxbows()
        {
            RiverTile plain = With(RiverFormKind.Oxbow, Plain(), 40).Tile;
            Assert.All(plain.Forms, f => Assert.Equal(RiverFormKind.Oxbow, f.Kind));
            ValleyFloor slope = Slope();
            RiverTile river = River(slope, 40);
            Assert.All(Enumerable.Range(0, 20), seed => Assert.DoesNotContain(RiverForms.Add(river, slope, World(), seed).Forms, f => f.Kind == RiverFormKind.Oxbow));
        }

        [Fact]
        public void NothingChangesNearTheTilesEdges()
        {
            foreach ((RiverFormKind kind, ValleyFloor ground) in new[] { (RiverFormKind.Braid, Slope()), (RiverFormKind.Oxbow, Plain()) })
            {
                (RiverTile tile, RiverTile before, _) = With(kind, ground, 40);
                for (int p = 0; p < before.PointCount; p++)
                {
                    if (before.X[p] < RiverForms.EdgeMargin || before.X[p] >= TileSize - RiverForms.EdgeMargin)
                    {
                        Assert.Equal(before.Point(p), tile.Point(p));
                    }
                }

                for (int p = before.PointCount; p < tile.PointCount; p++)
                {
                    Assert.InRange(tile.X[p], RiverForms.EdgeMargin - 64, TileSize - RiverForms.EdgeMargin + 64);
                }
            }
        }

        [Fact]
        public void TheSamePlanComesOutEveryTime()
        {
            ValleyFloor ground = Slope();
            (RiverTile tile, RiverTile before, int seed) = With(RiverFormKind.Braid, ground, 40);
            RiverTile again = RiverForms.Add(before, ground, World(), seed);
            Assert.Equal(tile.X, again.X);
            Assert.Equal(tile.WaterY, again.WaterY);
            Assert.Equal(tile.Forms, again.Forms);
        }

        private static Dictionary<(int X, int Z), ColumnOutcome> Columns(RiverTile tile, IGround ground, int seed, int x, int z, int reach)
        {
            var rules = new ColumnRules { SeaLevel = Sea, TopY = 254, Seed = seed, Waterfalls = true, HillStreams = true, HeldLips = true };
            var columns = new Dictionary<(int X, int Z), ColumnOutcome>();
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int height = ground.At(x + dx, z + dz).Height;
                    var read = new ColumnRead { X = x + dx, Z = z + dz, GroundY = height, RainY = height, FreezesAt = _ => false };
                    columns[(x + dx, z + dz)] = ColumnOutcome.At(tile, read, rules);
                }
            }

            return columns;
        }

        /// <summary>Checks that water is held in on every side: by ground at its level, other water, or a fall hanging from its lip.</summary>
        private static void AssertHeld(RiverTile tile, IGround ground, int seed, int x, int z, int reach)
        {
            Dictionary<(int X, int Z), ColumnOutcome> columns = Columns(tile, ground, seed, x, z, reach);
            foreach (((int cx, int cz), ColumnOutcome column) in columns)
            {
                foreach ((int dx, int dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    if (column.WaterTop >= 0 && columns.TryGetValue((cx + dx, cz + dz), out ColumnOutcome beside))
                    {
                        int held = Math.Max(beside.SolidTop, Math.Max(beside.WaterTop + ColumnOutcome.FallStep - 1, beside.FallTo));
                        Assert.True(held >= column.WaterTop, $"water at {column.WaterTop} in {cx},{cz} stands open towards {cx + dx},{cz + dz} (ground {beside.SolidTop}, water {beside.WaterTop}, fall to {beside.FallTo})");
                    }
                }
            }
        }
    }
}
