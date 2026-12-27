using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// The water level large rivers bring into a tile's grid. Water never rises on its way down, so a river that crossed
    /// low ground before it reached the grid enters it that low, even where the ground at the edge stands higher. Without
    /// this the tile it comes from, which saw the low ground, and this one lay the same river at different levels, and it
    /// stops at a step up where they meet.
    /// </summary>
    public static class InflowLevels
    {
        /// <summary>Samples along each side of a wide-layer cell.</summary>
        private const int SamplesPerSide = 6;

        /// <summary>
        /// Share of a cell's samples that must lie at or under a level for it to count as the valley a river follows
        /// there: a pit or pond beside the river is smaller. Not in a source: with 0.1 single ponds pulled rivers down to
        /// sea level on a test world, and 0.5 missed the valley itself.
        /// </summary>
        private const double ValleyShare = 0.25;

        /// <summary>
        /// The ground under each line as the water levels should see it: lowered, where a river enters the grid, to the
        /// lowest ground it crossed upstream. Lines no such river enters keep their own array.
        /// </summary>
        public static int[][] Apply(IGround ground, PlanningGrid grid, List<Landscape.UpstreamInflow.Entry> inflow, List<RiverChain> chains, List<List<PathPoint>> lines, int[][] groundY)
        {
            var result = (int[][])groundY.Clone();
            if (inflow == null)
            {
                return result;
            }

            foreach (Landscape.UpstreamInflow.Entry entry in inflow)
            {
                int cell = entry.Course == null || entry.Course.Count == 0 ? -1 : grid.InflowCell(entry.X, entry.Z);
                int river = cell < 0 ? -1 : RiverThrough(chains, cell);
                if (river < 0 || lines[river] == null || lines[river].Count < 2)
                {
                    continue;
                }

                (int at, _, _) = Polyline.Nearest(lines[river], grid.AnchorX[cell] + 0.5, grid.AnchorZ[cell] + 0.5);
                if (result[river] == groundY[river])
                {
                    result[river] = (int[])groundY[river].Clone();
                }

                result[river][at] = Math.Min(result[river][at], LowestValley(ground, entry.Course));
            }

            return result;
        }

        /// <summary>The river a cell belongs to, or -1: the cell a tributary joins at is its parent's.</summary>
        private static int RiverThrough(List<RiverChain> chains, int cell)
        {
            return chains.FindIndex(chain =>
            {
                int at = chain.Cells.IndexOf(cell);
                return at >= 0 && (at < chain.Cells.Count - 1 || chain.Parent < 0);
            });
        }

        /// <summary>
        /// Y of the lowest valley floor along a river's way, never below sea level. A floor counts where two cells in a row
        /// are that low, so a hollow the river only passes by does not.
        /// </summary>
        public static int LowestValley(IGround ground, IReadOnlyList<(double X, double Z)> course)
        {
            const int Step = Landscape.LandscapeWorld.WideCell / SamplesPerSide;
            const int First = (Step - Landscape.LandscapeWorld.WideCell) / 2;
            var samples = new int[SamplesPerSide * SamplesPerSide];
            int lowest = int.MaxValue;
            int before = int.MinValue;
            foreach ((double middleX, double middleZ) in course)
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    int x = Math.Clamp((int)middleX + First + i % SamplesPerSide * Step, 0, ground.MapSizeX - 1);
                    int z = Math.Clamp((int)middleZ + First + i / SamplesPerSide * Step, 0, ground.MapSizeZ - 1);
                    samples[i] = ground.At(x, z).LakeTop;
                }

                Array.Sort(samples);
                int floor = samples[(int)(samples.Length * ValleyShare)];
                lowest = Math.Min(lowest, before == int.MinValue ? floor : Math.Max(floor, before));
                before = floor;
            }

            return Math.Max(lowest, ground.SeaLevel);
        }
    }
}
