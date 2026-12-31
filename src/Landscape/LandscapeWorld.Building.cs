using System;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <content>Simulating the land: the coarse region layer, the wide windows and the detailed tiles.</content>
    public sealed partial class LandscapeWorld
    {
        /// <summary>A wide window's simulation as it starts: sea, uplift, rock, ice line, starting heights and pinned edges.</summary>
        private LandscapeSimulation WindowStart(int n, double originX, double originZ, int cell)
        {
            var sim = new LandscapeSimulation(n, n, cell);
            bool[] sea = seaMask(originX, originZ, cell, n);
            sim.IceLine = Glaciers == null ? null : new float[n * n];

            // The coarse layer only has to agree with itself; its windows work the lowland beds and dry land out, which
            // over its hundreds of kilometres would take longer than the simulation.
            bool region = cell == RegionCell;
            sim.LowestBed = region ? null : LowestBeds(n, originX, originZ, cell);
            sim.Runoff = Aridity == null || region ? null : new float[n * n];

            // Every corner's start is its own, so rows are set up side by side.
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    double bx = originX + x * cell;
                    double bz = originZ + z * cell;
                    sim.IsSea[i] = sea[i];
                    sim.Uplift[i] = (float)(UpliftPerStep * UpliftRateAt(bx, bz));
                    sim.Erodibility[i] = Erodibility(bx, bz, false);
                    if (sim.IceLine != null)
                    {
                        sim.IceLine[i] = Glaciers.IceLineAt(bx, bz);
                    }

                    if (sim.Runoff != null)
                    {
                        sim.Runoff[i] = Aridity.RunoffAt(bx, bz);
                    }

                    double rough = ValueNoise.Sample(seed + 5, bx, bz, cell * 4) + 0.5 * ValueNoise.Sample(seed + 8, bx, bz, cell * 1.7);
                    // Inland, where the land rises slowly, the start is lower too: the little wear there would leave it standing.
                    sim.Heights[i] = sim.IsSea[i] ? SeaFloor : (float)(2 + 40 * rough * (continents?.UpliftShareAt(bx, bz) ?? 1));
                    if (!sim.IsSea[i] && (x == 0 || z == 0 || x == n - 1 || z == n - 1))
                    {
                        // Water leaves the window at its edges as if a lowland lay beyond; the halo keeps that out of the owned area.
                        sim.Pinned[i] = true;
                        sim.Heights[i] = 5;
                    }

                    if (Regional && !region && !sim.IsSea[i])
                    {
                        float regional = (float)Math.Max(1, RegionAt(bx, bz));
                        sim.Heights[i] = sim.Pinned[i] ? regional : regional + sim.Heights[i] - 2;
                    }
                }
            });

            return sim;
        }

        /// <summary>
        /// The lowest beds glaciers may cut on a grid's corners (see <see cref="Landscape.Glaciers.LowestBedAt"/>), or null
        /// where they may cut to the sea floor everywhere.
        /// </summary>
        private float[] LowestBeds(int n, double originX, double originZ, int cell)
        {
            if (Glaciers == null || !Glaciers.SpareLowland || continents == null)
            {
                return null;
            }

            var beds = new float[n * n];
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    beds[z * n + x] = Landscape.Glaciers.LowestBedAt(continents.InlandDistanceAt(originX + x * cell, originZ + z * cell));
                }
            });

            return beds;
        }

        /// <summary>
        /// Shifts the coarse layer's squares by half their side, so the middle of the usual world of 1,024,000 blocks,
        /// where players start, lies well inside one of them.
        /// </summary>
        private const double RegionShift = RegionCell * RegionCore / 2.0;

        /// <summary>
        /// The ground height the coarse layer gives a block position: what neighbouring windows both start from and stand
        /// on at their edges, so they agree about the rivers and ridges that cross from one into the other.
        /// </summary>
        public double RegionAt(double x, double z)
        {
            return BlendAll(x + RegionShift, z + RegionShift, RegionCell, RegionCore, RegionBlend, RegionGridAt, (gx, gz) => Ready(regions, gx, gz), false).Ground;
        }

        private Grid RegionGridAt(int rx, int rz)
        {
            return regions.TryGetValue(CellKey.Of(rx, rz), out Retried<Grid> entry) ? entry.Value : MakeRegion(rx, rz);
        }

        /// <summary>Apart from <see cref="RegionGridAt"/>, for the same reason as <see cref="MakeWindow"/>.</summary>
        private Grid MakeRegion(int rx, int rz)
        {
            return Get(regions, rx, rz, RegionCapacity, () => BackgroundWork.Low(() => BuildRegion(rx, rz)));
        }

        /// <summary>One square of the coarse layer: the wide layer's simulation on far larger cells.</summary>
        private Grid BuildRegion(int rx, int rz)
        {
            int n = RegionCore + 2 * RegionHalo;
            double originX = ((double)rx * RegionCore - RegionHalo) * RegionCell;
            double originZ = ((double)rz * RegionCore - RegionHalo) * RegionCell;
            LandscapeSimulation sim = WindowStart(n, originX - RegionShift, originZ - RegionShift, RegionCell);
            Run(sim, WideSteps, WideDiffusion, 0.05, widePace);
            return new Grid(n, originX, originZ, sim.Heights, null, seed);
        }

        private Grid BuildWindow(int wx, int wz)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int n = WideCore + 2 * WideHalo;
            double originX = ((double)wx * WideCore - WideHalo) * WideCell;
            double originZ = ((double)wz * WideCore - WideHalo) * WideCell;
            LandscapeSimulation sim = WindowStart(n, originX, originZ, WideCell);
            float[] uplift = (float[])sim.Uplift.Clone();
            Run(sim, Regional ? RegionalSteps : WideSteps, WideDiffusion, 0.05, widePace);
            float[] fjords = null;
            if (Glaciers != null)
            {
                fjords = new float[n * n];
                for (int i = 0; i < fjords.Length; i++)
                {
                    fjords[i] = !sim.IsSea[i] && sim.Heights[i] < -FjordDepth ? 1 : 0;
                }
            }

            float[] alluvium = null;
            if (Sediment)
            {
                // Rivers grade to the sea's surface in fjords as at the sea.
                var water = new bool[n * n];
                for (int i = 0; i < water.Length; i++)
                {
                    water[i] = sim.IsSea[i] || (fjords != null && fjords[i] > 0);
                }

                alluvium = Landscape.Sediment.Deposit(n, n, WideCell, sim.Heights, uplift, water, sim.Pinned, Incision, Aridity == null ? null : DrynessGrid(n, originX, originZ, WideCell));
            }

            Interlocked.Increment(ref windowsBuilt);
            Interlocked.Add(ref windowMilliseconds, clock.ElapsedMilliseconds);
            return new Grid(n, originX, originZ, sim.Heights, null, seed, fjords, alluvium);
        }

        private Grid BuildTile(int tx, int tz)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int n = TileCore + 2 * TileHalo;
            double originX = ((double)tx * TileCore - TileHalo) * TileCell;
            double originZ = ((double)tz * TileCore - TileHalo) * TileCell;
            var wide = new float[n * n];
            var fjord = new bool[n * n];
            float[] alluvium = Sediment ? new float[n * n] : null;
            var sim = new LandscapeSimulation(n, n, TileCell);
            bool[] sea = seaMask(originX, originZ, TileCell, n);
            sim.IceLine = Glaciers == null ? null : new float[n * n];
            sim.LowestBed = LowestBeds(n, originX, originZ, TileCell);
            float[] dryness = Aridity == null ? null : DrynessGrid(n, originX, originZ, TileCell);
            if (dryness != null)
            {
                sim.Runoff = new float[n * n];
                for (int i = 0; i < dryness.Length; i++)
                {
                    sim.Runoff[i] = Landscape.Aridity.RunoffShare(dryness[i]);
                }
            }

            // Each corner reads only its own place, so rows are read side by side (here and below).
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    double bx = originX + x * TileCell;
                    double bz = originZ + z * TileCell;
                    wide[i] = (float)WideAt(bx, bz);
                    if (alluvium != null && !sea[i])
                    {
                        alluvium[i] = (float)WideAlluviumAt(bx, bz);
                    }
                    // The wide layer's glaciers carved this below sea level: the tile keeps the fjord's floor as the wide
                    // layer made it, and streams run into it as into the sea.
                    double fjordShare = Glaciers == null || sea[i] ? 0 : WideFjordAt(bx, bz);
                    fjord[i] = wide[i] < 0 && fjordShare > 0;
                    sim.IsSea[i] = sea[i];
                    sim.Uplift[i] = (float)(UpliftPerStep * UpliftRateAt(bx, bz));
                    sim.Erodibility[i] = Erodibility(bx, bz, true);
                    if (sim.IceLine != null)
                    {
                        sim.IceLine[i] = Glaciers.IceLineAt(bx, bz);
                    }
                    if (DryLand && !sea[i] && !fjord[i])
                    {
                        wide[i] = Math.Max(wide[i], DryLandFloor);
                    }
                }
            });

            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    double bx = originX + x * TileCell;
                    double bz = originZ + z * TileCell;

                    // Rough the start more on steep wide-layer slopes, so faces break into gullies instead of staying smooth planes.
                    double gx = wide[z * n + Math.Min(n - 1, x + 1)] - wide[z * n + Math.Max(0, x - 1)];
                    double gz = wide[Math.Min(n - 1, z + 1) * n + x] - wide[Math.Max(0, z - 1) * n + x];
                    double slope = Math.Sqrt(gx * gx + gz * gz) * WideCell / (2.0 * TileCell);
                    double rough = 25 * (0.3 + Math.Min(3, slope / 10));
                    double noise = ValueNoise.Sample(seed + 6, bx, bz, 512) - 0.5 + 0.5 * (ValueNoise.Sample(seed + 7, bx, bz, 192) - 0.5);
                    sim.Heights[i] = sim.IsSea[i] ? SeaFloor : (float)(wide[i] + rough * noise);
                    if (fjord[i])
                    {
                        sim.Pinned[i] = true;
                        sim.Heights[i] = wide[i];
                    }
                    else if (!sim.IsSea[i] && (x == 0 || z == 0 || x == n - 1 || z == n - 1))
                    {
                        sim.Pinned[i] = true;
                        sim.Heights[i] = wide[i];
                    }
                }
            });

            Run(sim, TileSteps, TileDiffusion, 0.05, pace);
            float[] ice = sim.Ice;

            // The tile's own glaciers carve too: valleys they filled with ice may end below sea level (see below).
            bool[] iced = Glaciers == null ? null : new bool[n * n];
            for (int i = 0; iced != null && i < n * n; i++)
            {
                iced[i] = sim.Ice[i] > 0;
            }

            // Keep the wide layer's shape and take only the finer detail from the tile run, so tiles agree with each other.
            float[] coarse = BoxBlur(sim.Heights, n, DetailCells);
            for (int i = 0; i < n * n; i++)
            {
                if (!sim.IsSea[i] && !fjord[i])
                {
                    // Sediment lies smooth: fans and filled valley floors keep little of the hills' detail.
                    float detail = sim.Heights[i] - coarse[i];
                    if (alluvium != null && alluvium[i] > 0)
                    {
                        detail *= (float)(1 - SedimentSmoothing * Math.Min(1, alluvium[i] / SmoothDepth));
                    }

                    sim.Heights[i] = wide[i] + detail;
                }
            }

            // Scarps rise before the settling steps, so the tile's streams cut down through them.
            bool[] scarped = null;
            if (Scarps != null)
            {
                var water = new bool[n * n];
                var outlet = new bool[n * n];
                for (int i = 0; i < water.Length; i++)
                {
                    water[i] = sim.IsSea[i] || fjord[i];
                    outlet[i] = sim.IsSea[i] || sim.Pinned[i];
                }

                scarped = Scarps.Raise(n, originX, originZ, TileCell, sim.Heights, outlet, water, sim.Erodibility);
            }

            Array.Clear(sim.Uplift);
            float[] iceLine = sim.IceLine;
            sim.IceLine = null;

            // Fjords are held through the settling steps, or they would silt up like lakes to their lowest rim.
            float[] fjords = Glaciers == null ? null : Drown(sim, n, fjord, iced);
            Run(sim, SettleSteps, TileDiffusion, 0.3, pace);
            for (int i = 0; fjords != null && i < n * n; i++)
            {
                if (!sim.IsSea[i])
                {
                    sim.Heights[i] = fjords[i] > 0 ? Math.Max(sim.Heights[i], SeaFloor) : Math.Max(sim.Heights[i], 0);
                }
            }

            float[] filled = sim.Filled;
            float[] forms = null;
            float[] basins = null;
            float[] basinFloors = null;
            if (GlacialForms)
            {
                // Cirques, hanging valleys and moraines, only where no neighbouring tile blends in, so each is whole.
                var outlet = new bool[n * n];
                for (int i = 0; i < outlet.Length; i++)
                {
                    outlet[i] = sim.IsSea[i] || sim.Pinned[i];
                }

                int margin = TileBlend / 2;
                forms = GlacialLandforms.Shape(n, originX, originZ, TileCell, sim.Heights, outlet, iceLine, ice, seed, TileHalo + margin, TileHalo + TileCore - margin, scarped, ConfinedHangs);
                FlowRouting.Route(n, n, sim.Heights, outlet, false, null, out filled, out _, out _);
            }

            if (Lakes)
            {
                // Basins dug behind sills hold lakes; only where no neighbouring tile blends in, so each lake is whole.
                var outlet = new bool[n * n];
                for (int i = 0; i < outlet.Length; i++)
                {
                    outlet[i] = sim.IsSea[i] || sim.Pinned[i];
                }

                float[] left = seaCut == null ? null : LeftBySea(n, originX, originZ, sim);
                if (left != null)
                {
                    CoastalRims.Open(n, sim.Heights, left, outlet);
                }

                int margin = TileBlend / 2;
                Landscape.Lakes.Dig(n, originX, originZ, TileCell, sim.Heights, outlet, Glaciers != null ? ice : null, seed, TileHalo + margin, TileHalo + TileCore - margin, DeepLakes ? Landscape.Lakes.DeepGain : 1, LakeBowls, dryness, scarped, RoundLakes);
                float[] levels = null;
                if (ClosedBasins)
                {
                    // Dry land's closed basins: their water (if any) stands below the sill, so it never flows out.
                    basins = Landscape.Basins.Close(n, originX, originZ, TileCell, sim.Heights, outlet, dryness, sim.Runoff, seed, TileHalo + margin, TileHalo + TileCore - margin, out levels, out basinFloors, scarped, RoundLakes);
                }

                float[] rims = left == null ? sim.Heights : CoastalRims.Open(n, sim.Heights, left, outlet);
                FlowRouting.Route(n, n, rims, outlet, false, null, out filled, out _, out _);
                for (int i = 0; left != null && i < filled.Length; i++)
                {
                    filled[i] = Math.Max(filled[i], sim.Heights[i]);
                }

                if (basins != null)
                {
                    for (int i = 0; i < filled.Length; i++)
                    {
                        if (basins[i] > 0)
                        {
                            filled[i] = Math.Max(sim.Heights[i], levels[i]);
                        }
                    }
                }

                for (int i = 0; scarped != null && i < filled.Length; i++)
                {
                    // A hollow the land kept beside a scarp's face is silted up to its rim: drawn together at the face,
                    // its water would stand as a wall.
                    if (scarped[i] && !sim.IsSea[i] && !sim.Pinned[i])
                    {
                        sim.Heights[i] = Math.Max(sim.Heights[i], filled[i]);
                    }
                }

                if (LakeBowls)
                {
                    Landscape.Lakes.Bowl(n, sim.Heights, filled, LakeDepth);
                }

                if (LevelShores)
                {
                    Landscape.Lakes.FillFlats(n, sim.Heights, filled, LakeDepth);
                }
            }

            Interlocked.Increment(ref tilesBuilt);
            Interlocked.Add(ref tileMilliseconds, clock.ElapsedMilliseconds);
            return new Grid(n, originX, originZ, sim.Heights, filled, seed, fjords, alluvium, GlacialForms ? ice : null, forms, basins, dryness, basinFloors, LevelShores);
        }

        /// <summary>What the sea leaves of a tile's ground at each corner (see <see cref="CoastalRims.SeaCut"/>), read where the land of the corner ends up.</summary>
        private float[] LeftBySea(int n, double originX, double originZ, LandscapeSimulation sim)
        {
            var left = new float[n * n];
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    (double blockX, double blockZ) = BlockFor(originX + (double)x * TileCell, originZ + (double)z * TileCell);
                    left[i] = sim.IsSea[i] || sim.Pinned[i] ? sim.Heights[i] : seaCut(blockX, blockZ, sim.Heights[i]);
                }
            });

            return left;
        }

        /// <summary>How dry the land is at each corner of a square grid (see <see cref="Landscape.Aridity"/>), or null without <see cref="Aridity"/>.</summary>
        private float[] DrynessGrid(int n, double originX, double originZ, int cell)
        {
            if (Aridity == null)
            {
                return null;
            }

            var result = new float[n * n];
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    result[z * n + x] = (float)Aridity.DrynessAt(originX + (double)x * cell, originZ + (double)z * cell);
                }
            });

            return result;
        }

        /// <summary>
        /// Floods a tile's glacial valleys: land below sea level that the wide layer made fjord, or that lay under the
        /// tile's ice and ended below sea level, and that the sea reaches through such land, is fjord. All other land
        /// is to be kept at or above sea level, as the dry land of every own-terrain world is read anyway (land the
        /// tile's detail left a little below sea level beside a fjord would otherwise read as part of it). Fjord corners
        /// are pinned: their floor is held as it is.
        /// </summary>
        /// <returns>1 at fjord corners, else 0.</returns>
        private static float[] Drown(LandscapeSimulation sim, int n, bool[] fjord, bool[] iced)
        {
            var result = new float[n * n];
            var queue = new System.Collections.Generic.Queue<int>();
            bool Candidate(int i) => !sim.IsSea[i] && (fjord[i] || (iced[i] && sim.Heights[i] < -FjordDepth && (sim.LowestBed == null || sim.LowestBed[i] < -FjordDepth)));
            for (int i = 0; i < n * n; i++)
            {
                if (sim.IsSea[i] || (fjord[i] && sim.Heights[i] < 0))
                {
                    queue.Enqueue(i);
                    result[i] = sim.IsSea[i] ? 0 : 1;
                }
            }

            var seen = new bool[n * n];
            foreach (int i in queue)
            {
                seen[i] = true;
            }

            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % n;
                int z = i / n;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0);
                    int nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= n || nz >= n)
                    {
                        continue;
                    }

                    int k = nz * n + nx;
                    if (!seen[k] && Candidate(k))
                    {
                        seen[k] = true;
                        result[k] = 1;
                        queue.Enqueue(k);
                    }
                }
            }

            for (int i = 0; i < n * n; i++)
            {
                if (result[i] > 0)
                {
                    sim.Pinned[i] = true;
                    sim.Heights[i] = Math.Max(sim.Heights[i], SeaFloor);
                }
            }

            return result;
        }

        /// <summary>Runs a simulation for the given number of original steps, at this world's pace.</summary>
        private static void Run(LandscapeSimulation sim, int steps, double diffusion, double silting, int pace)
        {
            if (pace > 1)
            {
                for (int i = 0; i < sim.Uplift.Length; i++)
                {
                    sim.Uplift[i] *= pace;
                }

                silting = 1 - Math.Pow(1 - silting, pace);
            }

            sim.Run((steps + pace - 1) / pace, Incision * pace, diffusion * pace, silting, SeaFloor);
        }

        /// <summary>How fast the land rises at a block position, 1 where the plates' relative rate is 1.</summary>
        private double UpliftRateAt(double x, double z)
        {
            if (boldRanges && continents != null)
            {
                (double interior, double belts) = plates.BoldRatesAt(x, z);
                return Math.Max(0, interior * continents.UpliftShareAt(x, z) + belts * continents.RangeShareAt(x, z) + continents.UplandRateAt(x, z));
            }

            double rate = plates.UpliftAt(x, z);
            return continents == null ? rate : rate * continents.UpliftShareAt(x, z) + continents.UplandRateAt(x, z);
        }

        /// <summary>The rock's erodibility at a block position; <paramref name="fine"/> on grids fine enough to resolve fold bands.</summary>
        private float Erodibility(double x, double z, bool fine)
        {
            if (Bedrock != null)
            {
                return Bedrock.ErodibilityAt(x, z, fine);
            }

            return (float)(0.6 + 0.8 * ValueNoise.Sample(seed + 77, x, z, 6000));
        }

        private static float[] BoxBlur(float[] values, int n, int radius)
        {
            var across = new float[values.Length];
            var result = new float[values.Length];
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    double sum = 0;
                    for (int d = -radius; d <= radius; d++)
                    {
                        sum += values[z * n + Math.Clamp(x + d, 0, n - 1)];
                    }

                    across[z * n + x] = (float)(sum / (2 * radius + 1));
                }
            }

            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    double sum = 0;
                    for (int d = -radius; d <= radius; d++)
                    {
                        sum += across[Math.Clamp(z + d, 0, n - 1) * n + x];
                    }

                    result[z * n + x] = (float)(sum / (2 * radius + 1));
                }
            }

            return result;
        }
    }
}
