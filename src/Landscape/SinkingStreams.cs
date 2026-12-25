using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Finds, among the streams of one tile of simulated land, those that vanish underground on limestone (see
    /// <see cref="Karst"/>): each falls into a swallow hole on its own bed, the valley below stays dry for some hundreds
    /// of blocks, and the water comes back up at a spring farther down the same valley. Only whole small streams are
    /// taken, whose basin lies within the tile's grid, so no river from beyond it is ever swallowed; and only away from
    /// the strip where tiles blend, so the tile alone decides and its answer is the same whichever chunk asks.
    /// </summary>
    /// <remarks>
    /// Streams sinking at swallow holes at the end of blind valleys, the dry valleys below them, and the springs their
    /// water returns at: Ford and Williams (2007), "Karst Hydrogeology and Geomorphology", ch. 5 and 9. Distances and
    /// sizes are scaled to game distances and tuned on previews, not taken from the source.
    /// </remarks>
    public static class SinkingStreams
    {
        /// <summary>Smallest basin, in km², of a stream that is swallowed: smaller ones may carry no river at all.</summary>
        public const double MinAreaKm2 = 0.9;

        /// <summary>Largest basin, in km², of a stream that is swallowed: larger rivers cut down faster than their beds leak.</summary>
        public const double MaxAreaKm2 = 5;

        /// <summary>Side, in cells, of the squares that hold at most one swallow hole each.</summary>
        public const int SiteCells = 24;

        /// <summary>Share of those squares with a fitting stream that get one.</summary>
        public const double SiteShare = 0.7;

        /// <summary>Shortest dry valley between a swallow hole and its spring, in cells.</summary>
        public const int MinDryCells = 6;

        /// <summary>Longest dry valley, in cells.</summary>
        public const int MaxDryCells = 22;

        /// <summary>Basin, in km², of a side stream that ends the dry valley: the spring rises above where it comes in.</summary>
        public const double SideStreamKm2 = 0.25;

        /// <summary>Steepest bed, as rise over run, a stream is swallowed on.</summary>
        public const double SteepestBed = 0.07;

        /// <summary>One stream that vanishes, by the grid's cells.</summary>
        public readonly struct Course
        {
            public Course(int hole, int above, int below, int spring, double areaKm2, IReadOnlyList<int> valley)
            {
                Valley = valley;
                Hole = hole;
                Above = above;
                Below = below;
                Spring = spring;
                AreaKm2 = areaKm2;
            }

            /// <summary>Cell of the swallow hole.</summary>
            public int Hole { get; }

            /// <summary>Cell the stream comes from, a little above the hole.</summary>
            public int Above { get; }

            /// <summary>Cell of the dry valley a little below the hole.</summary>
            public int Below { get; }

            /// <summary>Cell the water comes back up at.</summary>
            public int Spring { get; }

            /// <summary>Basin of the stream at the hole, in km².</summary>
            public double AreaKm2 { get; }

            /// <summary>The cells of the stream's valley in order, from where its basin reaches <see cref="SideStreamKm2"/> down through the hole to the spring.</summary>
            public IReadOnlyList<int> Valley { get; }
        }

        /// <param name="n">Cells per side.</param>
        /// <param name="cellBlocks">Side of a cell, in blocks.</param>
        /// <param name="heights">Heights in simulated blocks above sea level.</param>
        /// <param name="filled">Lake surfaces, or null for none.</param>
        /// <param name="outlet">Cells water leaves by: the sea and closed basins.</param>
        /// <param name="from">First cell, each way, the tile decides alone.</param>
        /// <param name="to">Cell after the last.</param>
        /// <param name="limestone">How much of the rock at a cell is limestone, 0 to 1.</param>
        /// <param name="allowed">Whether a swallow hole may open at a cell.</param>
        /// <param name="seed">Seed of this tile's picks.</param>
        public static List<Course> Find(int n, int cellBlocks, float[] heights, float[] filled, bool[] outlet, int from, int to, Func<int, double> limestone, Func<int, bool> allowed, int seed)
        {
            FlowRouting.Route(n, n, heights, outlet, true, null, out float[] routed, out int[] receivers, out int[] order);
            float[] lakes = filled ?? routed;
            var own = new double[n * n];
            Array.Fill(own, (double)cellBlocks * cellBlocks / 1e6);
            double[] area = FlowRouting.Accumulate(receivers, order, own);

            // Basins that reach the grid's edge may be larger than they look.
            var open = new bool[n * n];
            var mainDonor = new int[n * n];
            Array.Fill(mainDonor, FlowRouting.NoReceiver);
            for (int k = order.Length - 1; k >= 0; k--)
            {
                int i = order[k];
                int x = i % n;
                int z = i / n;
                open[i] |= x == 0 || z == 0 || x == n - 1 || z == n - 1;
                int r = receivers[i];
                if (r == FlowRouting.NoReceiver)
                {
                    continue;
                }

                open[r] |= open[i];
                if (mainDonor[r] == FlowRouting.NoReceiver || area[i] > area[mainDonor[r]])
                {
                    mainDonor[r] = i;
                }
            }

            bool Dry(int i)
            {
                return !outlet[i] && lakes[i] <= heights[i] + LandscapeWorld.LakeDepth;
            }

            var taken = new bool[n * n];
            var courses = new List<Course>();
            for (int sz = from; sz < to; sz += SiteCells)
            {
                for (int sx = from; sx < to; sx += SiteCells)
                {
                    if (ValueNoise.Hash(seed + 1, sx, sz) >= SiteShare)
                    {
                        continue;
                    }

                    Course? best = null;
                    double bestPick = -1;
                    for (int z = sz; z < Math.Min(to, sz + SiteCells); z++)
                    {
                        for (int x = sx; x < Math.Min(to, sx + SiteCells); x++)
                        {
                            int i = z * n + x;
                            double pick = ValueNoise.Hash(seed + 2, x, z);
                            if (pick <= bestPick || area[i] < MinAreaKm2 || area[i] > MaxAreaKm2 || open[i] || !Dry(i) || limestone(i) < 0.5)
                            {
                                continue;
                            }

                            Course? course = Follow(i, pick);
                            if (course.HasValue && allowed(i))
                            {
                                best = course;
                                bestPick = pick;
                            }
                        }
                    }

                    if (best.HasValue)
                    {
                        courses.Add(best.Value);
                        for (int i = best.Value.Above; i != best.Value.Spring; i = receivers[i])
                        {
                            taken[i] = true;
                        }

                        taken[best.Value.Spring] = true;
                    }
                }
            }

            return courses;

            List<int> Valley(int hole, int spring)
            {
                var cells = new List<int>();
                for (int i = hole; i != FlowRouting.NoReceiver && area[i] >= SideStreamKm2; i = mainDonor[i])
                {
                    cells.Add(i);
                }

                cells.Reverse();
                for (int i = hole; i != spring;)
                {
                    i = receivers[i];
                    cells.Add(i);
                }

                return cells;
            }

            // The course of a stream swallowed at a cell, or none where its valley does not suit.
            Course? Follow(int hole, double pick)
            {
                int above = hole;
                for (int k = 0; k < 3; k++)
                {
                    above = mainDonor[above];
                    if (above == FlowRouting.NoReceiver || !Dry(above) || taken[above])
                    {
                        return null;
                    }
                }

                int wanted = MinDryCells + (int)(ValueNoise.Hash(seed + 3, hole % n, hole / n) * (MaxDryCells - MinDryCells + 1));
                int below = hole;
                int spring = hole;
                int cells = 0;
                while (cells < wanted)
                {
                    int next = receivers[spring];
                    if (next == FlowRouting.NoReceiver || !Dry(next) || taken[next] || limestone(next) < 0.3
                        || next % n < from || next / n < from || next % n >= to || next / n >= to
                        || area[next] - area[spring] >= SideStreamKm2)
                    {
                        break;
                    }

                    spring = next;
                    cells++;
                    if (cells == 2)
                    {
                        below = next;
                    }
                }

                if (cells < MinDryCells || taken[hole])
                {
                    return null;
                }

                double slope = Math.Max(heights[above] - heights[hole], heights[hole] - heights[below]) / (2.0 * cellBlocks);
                return slope > SteepestBed ? null : new Course(hole, above, below, spring, area[hole], Valley(hole, spring));
            }
        }
    }
}
