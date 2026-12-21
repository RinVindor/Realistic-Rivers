using System;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Dry land: how dry a climate is, stepped rock layers, dunes and closed basins.</summary>
    public class AridLandTests
    {
        [Fact]
        public void DrynessGrowsWithLessRainAndMoreHeat()
        {
            Assert.Equal(0, Aridity.Dryness(255, 15), 3);
            Assert.Equal(1, Aridity.Dryness(0, 15), 3);
            double previous = -1;
            for (int rain = 255; rain >= 0; rain -= 5)
            {
                double d = Aridity.Dryness(rain, 15);
                Assert.InRange(d, previous - 1e-9, 1);
                previous = d;
            }

            Assert.True(Aridity.Dryness(60, 30) > Aridity.Dryness(60, 5));
            Assert.Equal(1f, Aridity.RunoffShare(0), 3);
            Assert.True(Aridity.RunoffShare(1) < Aridity.RunoffShare(0.5));
        }

        [Fact]
        public void TerraceNeverFallsAsTheLandRises()
        {
            var mesas = new Mesas(4242, 1.5);
            foreach ((double x, double z) in new[] { (0.0, 0.0), (12345.0, -6789.0), (530000.0, 440000.0) })
            {
                double previous = double.NegativeInfinity;
                for (double h = 0; h < 120; h += 0.05)
                {
                    double t = mesas.Terrace(h, x, z);
                    Assert.True(t >= previous - 1e-9, $"terrace fell at {h}: {t} < {previous}");
                    previous = t;
                }
            }

            // A step's curve runs from 0 to 1 over the layer.
            Assert.Equal(0, Mesas.Step(0, 0.6), 6);
            Assert.Equal(1, Mesas.Step(1, 0.6), 6);
        }

        [Fact]
        public void DunesStayWithinTheirHeight()
        {
            var dunes = new Dunes(777, 1.5);
            double highest = 0;
            for (int i = 0; i < 4000; i++)
            {
                double x = 500000 + 37.3 * i;
                double z = 430000 + 11.9 * i;
                Dunes.Column full = dunes.At(x, z, 1);
                Assert.InRange(full.Raise, 0, Dunes.MaxHeight * 1.5 + 1e-6);
                highest = Math.Max(highest, full.Raise);
                Assert.True(dunes.At(x, z, 0.05).Raise <= full.Raise + 1e-9);
            }

            Assert.True(highest > 3, "a full sand sea has dunes");
        }

        [Fact]
        public void ClosedBasinsHoldTheirWaterAndSpareOutlets()
        {
            // A dry valley falling north to an outlet row, its sides rising to both edges.
            const int n = 256;
            var heights = new float[n * n];
            var outlet = new bool[n * n];
            var dryness = new float[n * n];
            var runoff = new float[n * n];
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    heights[i] = (float)(2 + 0.08 * z + 0.12 * Math.Abs(x - n / 2) + 0.4 * ValueNoise.Sample(9, x, z, 16));
                    outlet[i] = z == 0;
                    dryness[i] = 1;
                    runoff[i] = Aridity.RunoffShare(1);
                }
            }

            float[] before = (float[])heights.Clone();
            int found = 0;
            for (int seed = 1; seed <= 6 && found == 0; seed++)
            {
                heights = (float[])before.Clone();
                float[] parts = Basins.Close(n, 0, 0, 64, heights, outlet, dryness, runoff, seed, 16, 240, out float[] levels, out float[] floors);
                FlowRouting.Route(n, n, heights, outlet, false, null, out float[] filled, out _, out _);
                for (int i = 0; i < n * n; i++)
                {
                    if (outlet[i])
                    {
                        Assert.Equal(before[i], heights[i]);
                    }

                    if (parts[i] >= (float)Basins.Part.Playa)
                    {
                        found++;
                        // Water poured there stays: the basin's sill stands above its floor.
                        Assert.True(filled[i] > heights[i] + 0.5f, $"cell {i} drains: filled {filled[i]}, ground {heights[i]}");
                        Assert.True(floors[i] > 0);
                    }

                    if (!float.IsNegativeInfinity(levels[i]))
                    {
                        Assert.True(levels[i] <= filled[i] + 1e-3f, "a salt lake never stands above its basin's sill");
                    }
                }
            }

            Assert.True(found > 0, "a dry valley gets a closed basin");
        }
    }
}
