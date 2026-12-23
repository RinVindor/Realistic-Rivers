using System;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Cirques, hanging valleys and moraines on a tile, and drumlins and eskers laid on top.</summary>
    public class GlacialLandformTests
    {
        private const int N = 96;
        private const int Cell = 64;

        /// <summary>
        /// A glaciated range on a hand-made tile: a main valley falling west along the middle row from high ground in the
        /// east under a ridge near the east edge, side valleys running into it from north and south, and the snow line part way down, so ice gathers in
        /// the east and melts away before the west edge (the outlet).
        /// </summary>
        private static (float[] Heights, bool[] Outlet, float[] IceLine, float[] Ice) Range()
        {
            var heights = new float[N * N];
            var outlet = new bool[N * N];
            var iceLine = new float[N * N];
            var ice = new float[N * N];
            for (int z = 0; z < N; z++)
            {
                for (int x = 0; x < N; x++)
                {
                    int i = z * N + x;
                    double across = Math.Abs(z - N / 2.0);

                    // Main trough: floor rising east; sides rising steeply away from it, cut by side valleys every 16 cells.
                    double floor = 5 + 0.55 * Math.Min(x, 76) + (x > 76 ? 1.5 * (x - 76) : 0) - (x > 82 ? 3.5 * (x - 82) : 0);
                    double side = 0.04 * Math.Min(across, 26) * Math.Min(across, 26) - 1.2 * Math.Max(0, across - 26);
                    double sideValley = Math.Abs(((x + 8) % 16) - 8);
                    double cut = across > 4 ? Math.Max(0, 14 - 2.2 * sideValley) * Math.Min(1, (across - 4) / 6) : 0;
                    heights[i] = (float)(floor + side - cut + 0.3 * ValueNoise.Sample(3, x * Cell, z * Cell, 300));
                    outlet[i] = x == 0;
                    iceLine[i] = 40;
                    double thick = Math.Max(0, 14 - across * 1.5) * Math.Clamp((x - 20) / 10.0, 0, 1);
                    ice[i] = (float)thick;
                }
            }

            return (heights, outlet, iceLine, ice);
        }

        [Fact]
        public void TheIceLeavesCirquesHangingValleysAndMoraines()
        {
            (float[] heights, bool[] outlet, float[] iceLine, float[] ice) = Range();
            float[] before = (float[])heights.Clone();
            float[] forms = GlacialLandforms.Shape(N, 0, 0, Cell, heights, outlet, iceLine, ice, 7, 4, N - 4);

            int Count(GlacialLandforms.Form form) => forms.Count(f => (int)f == (int)form);
            Assert.True(Count(GlacialLandforms.Form.Cirque) > 0, "no cirque");
            Assert.True(Count(GlacialLandforms.Form.HangingValley) > 0, "no hanging valley");
            Assert.True(Count(GlacialLandforms.Form.Moraine) > 0, "no moraine");

            // Cirques are dug, hanging valleys and moraines raised, never past the limits.
            for (int i = 0; i < heights.Length; i++)
            {
                double change = heights[i] - before[i];
                switch ((GlacialLandforms.Form)(int)forms[i])
                {
                    case GlacialLandforms.Form.Cirque:
                        // Dug at most this deep (from ground a hanging valley may have raised first).
                        Assert.InRange(change, -GlacialLandforms.MaxCirqueCut - 1e-3, GlacialLandforms.MaxHang);
                        break;
                    case GlacialLandforms.Form.HangingValley:
                    case GlacialLandforms.Form.Moraine:
                        Assert.True(change >= 0, $"cell {i} lowered by {change}");
                        break;
                }
            }

            // At least one cirque holds a tarn: a hollow below its lip.
            FlowRouting.Route(N, N, heights, outlet, false, null, out float[] filled, out _, out _);
            Assert.Contains(Enumerable.Range(0, N * N), i => (int)forms[i] == (int)GlacialLandforms.Form.Cirque && filled[i] > heights[i] + 0.5);

            // Nothing changes outside the owned square.
            for (int z = 0; z < N; z++)
            {
                for (int x = 0; x < N; x++)
                {
                    if (x < 4 || z < 4 || x >= N - 4 || z >= N - 4)
                    {
                        Assert.Equal(before[z * N + x], heights[z * N + x]);
                    }
                }
            }
        }

        [Fact]
        public void SideValleysHangAboveTheTroughTheyJoin()
        {
            (float[] heights, bool[] outlet, float[] iceLine, float[] ice) = Range();
            float[] before = (float[])heights.Clone();
            float[] forms = GlacialLandforms.Shape(N, 0, 0, Cell, heights, outlet, iceLine, ice, 7, 4, N - 4);
            int[] hanging = Enumerable.Range(0, N * N).Where(i => (int)forms[i] == (int)GlacialLandforms.Form.HangingValley).ToArray();
            Assert.NotEmpty(hanging);

            // The biggest raise is a real step, and no hollow is left behind any raised floor.
            Assert.True(hanging.Max(i => heights[i] - before[i]) >= GlacialLandforms.MinHang);
            FlowRouting.Route(N, N, heights, outlet, false, null, out float[] filled, out _, out _);
            Assert.All(hanging, i => Assert.True(filled[i] <= heights[i] + 0.05f, $"hollow of {filled[i] - heights[i]} at a hanging valley cell"));
        }

        [Fact]
        public void ConfinedValleysHangButNeverStandAboveTheirRidges()
        {
            (float[] heights, bool[] outlet, float[] iceLine, float[] ice) = Range();
            float[] before = (float[])heights.Clone();
            float[] forms = GlacialLandforms.Shape(N, 0, 0, Cell, heights, outlet, iceLine, ice, 7, 4, N - 4, confined: true);
            Assert.Contains(forms, f => (int)f == (int)GlacialLandforms.Form.HangingValley);
            (int free, int walls) = Walls(before, heights, forms);
            Assert.True(walls <= free / 4, $"{walls} of {free} raised cells stand as walls");

            // The same ice over gentle ground: the old way raises basins into plateaus, the confined way leaves them.
            for (int i = 0; i < before.Length; i++)
            {
                before[i] = 60 + (before[i] - 40) * 0.15f;
            }

            float[] old = (float[])before.Clone();
            forms = GlacialLandforms.Shape(N, 0, 0, Cell, old, outlet, iceLine, ice, 7, 4, N - 4);
            Assert.True(Walls(before, old, forms).Walls > 0, "the old way no longer makes plateaus here");
            float[] confined = (float[])before.Clone();
            forms = GlacialLandforms.Shape(N, 0, 0, Cell, confined, outlet, iceLine, ice, 7, 4, N - 4, confined: true);
            Assert.Equal(0, Walls(before, confined, forms).Walls);
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirHangingValleys()
        {
            var old = new RealisticRivers.Planner.WorldRiverSettings { Version = 54 };
            RealisticRivers.Planner.WorldRiverSettings.Migrate(old);
            Assert.False(old.ConfinedHangs);
            Assert.True(old.Escarpments);
            Assert.True(new RealisticRivers.Planner.WorldRiverSettings().ConfinedHangs);
        }

        /// <summary>Raised hanging valley cells, and how many of them stand 2 blocks or more above a cell beside them that they stood level with or below.</summary>
        private static (int Raised, int Walls) Walls(float[] before, float[] after, float[] forms)
        {
            int raised = 0;
            int walls = 0;
            for (int i = N + 1; i < N * (N - 1) - 1; i++)
            {
                if ((int)forms[i] != (int)GlacialLandforms.Form.HangingValley || after[i] < before[i] + 1)
                {
                    continue;
                }

                raised++;
                walls += new[] { i - 1, i + 1, i - N, i + N }.Any(k => after[i] > after[k] + 2 && before[i] <= before[k]) ? 1 : 0;
            }

            return (raised, walls);
        }

        [Fact]
        public void NoIceNoLandforms()
        {
            (float[] heights, bool[] outlet, float[] _, float[] _) = Range();
            float[] before = (float[])heights.Clone();
            float[] warm = Enumerable.Repeat(Glaciers.NoIce, N * N).ToArray();
            float[] forms = GlacialLandforms.Shape(N, 0, 0, Cell, heights, outlet, warm, new float[N * N], 7, 4, N - 4);
            Assert.All(forms, f => Assert.Equal(0, f));
            Assert.Equal(before, heights);
        }

        /// <summary>Ice 8 blocks thick west of x = 3000, none east of it, on ground falling gently east: the ice flowed east.</summary>
        private static GlacialDeposits Sheet()
        {
            return new GlacialDeposits(11, (x, z) => (x < 3000 ? 8 : 0, 30 - 0.004 * x));
        }

        [Fact]
        public void DrumlinsLieAlongTheIceFlow()
        {
            GlacialDeposits deposits = Sheet();
            Assert.Equal(1, deposits.FlowAt(1000, 1000).Value.X, 3);

            // Each drumlin column run along the flow (x) is longer than across it (z).
            int along = 0;
            int across = 0;
            int found = 0;
            for (int z = 0; z < 6000 && found < 40; z += 37)
            {
                for (int x = 0; x < 2800 && found < 40; x += 41)
                {
                    if (deposits.At(x, z).Kind != GlacialDeposits.Kind.Drumlin)
                    {
                        continue;
                    }

                    found++;
                    along += Run(deposits, x, z, 1, 0);
                    across += Run(deposits, x, z, 0, 1);
                }
            }

            Assert.True(found > 10, $"only {found} drumlin columns found");
            Assert.True(along > 1.5 * across, $"along {along}, across {across}");
        }

        [Fact]
        public void EskersEndWhereTheIceEnded()
        {
            GlacialDeposits deposits = Sheet();
            int eskers = 0;
            for (int z = 0; z < 12000; z += 8)
            {
                for (int x = 0; x < 6000; x += 8)
                {
                    GlacialDeposits.Column column = deposits.At(x, z);
                    if (column.Kind == GlacialDeposits.Kind.Esker)
                    {
                        eskers++;
                        Assert.True(x < 3000 + GlacialDeposits.EskerStep + 20, $"esker at x {x}, past the ice");
                        Assert.InRange(column.Raise, 0, 5);
                    }
                }
            }

            Assert.True(eskers > 0, "no esker");
        }

        private static int Run(GlacialDeposits deposits, int x, int z, int dx, int dz)
        {
            int run = 0;
            for (int s = -400; s <= 400; s += 8)
            {
                run += deposits.At(x + dx * s, z + dz * s).Kind == GlacialDeposits.Kind.Drumlin ? 1 : 0;
            }

            return run;
        }
    }
}
