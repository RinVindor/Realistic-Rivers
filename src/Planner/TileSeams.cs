using System;
using System.Collections.Generic;
using System.Text;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Checks how well the planned rivers of neighbouring tiles meet: every place where a river crosses a tile edge in
    /// one tile's plan should have the same river crossing at the same place, with the same size and water level, in
    /// the neighbour's plan. Each tile is planned on its own, so they can disagree.
    /// </summary>
    public static class TileSeams
    {
        /// <summary>A river crossing one tile edge in one tile's plan.</summary>
        public struct Crossing
        {
            /// <summary>Position along the edge, in blocks (world X for a north or south edge, world Z for east or west).</summary>
            public double Along;
            public double HalfWidth;
            public int WaterY;
            public double AreaKm2;
        }

        /// <summary>Crossings matched further apart than this, in blocks, count as missing.</summary>
        public const double MatchReach = 512;

        /// <summary>
        /// Rivers crossing a tile edge in a plan. <paramref name="alongX"/> true means the edge runs along X at
        /// world Z = <paramref name="edge"/>; false, along Z at world X = <paramref name="edge"/>. Only crossings
        /// between <paramref name="from"/> and <paramref name="to"/> along the edge are listed.
        /// </summary>
        public static List<Crossing> Crossings(RiverTile tile, bool alongX, int edge, int from, int to, double minWidth)
        {
            var result = new List<Crossing>();
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                int end = tile.ChainEnd(chain);
                for (int point = tile.ChainStart[chain]; point < end - 1; point++)
                {
                    double across0 = alongX ? tile.Z[point] : tile.X[point];
                    double across1 = alongX ? tile.Z[point + 1] : tile.X[point + 1];
                    if ((across0 < edge) == (across1 < edge))
                    {
                        continue;
                    }

                    double t = (edge - across0) / (across1 - across0);
                    double along0 = alongX ? tile.X[point] : tile.Z[point];
                    double along1 = alongX ? tile.X[point + 1] : tile.Z[point + 1];
                    double along = along0 + (along1 - along0) * t;
                    double halfWidth = tile.HalfWidth[point] + (tile.HalfWidth[point + 1] - tile.HalfWidth[point]) * t;
                    if (along < from || along >= to || halfWidth * 2 < minWidth || tile.InWater(point))
                    {
                        continue;
                    }

                    result.Add(new Crossing
                    {
                        Along = along,
                        HalfWidth = halfWidth,
                        WaterY = t < 0.5 ? tile.WaterY[point] : tile.WaterY[point + 1],
                        AreaKm2 = tile.AreaKm2[point],
                    });
                }
            }

            return result;
        }

        /// <summary>
        /// Compares the four edges of a tile with its neighbours' plans and describes the result in a few lines.
        /// Plans up to five tiles; blocks the calling thread.
        /// </summary>
        public static string Describe(TileCache tiles, int tileX, int tileZ, double minWidth)
        {
            RiverTile tile = tiles.Get(tileX, tileZ);
            int size = tile.Size;
            var stats = new SeamStats();
            (int Dx, int Dz)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
            foreach ((int dx, int dz) in sides)
            {
                int neighbourX = tileX + dx;
                int neighbourZ = tileZ + dz;
                if (neighbourX < 0 || neighbourZ < 0)
                {
                    continue;
                }

                RiverTile neighbour = tiles.Get(neighbourX, neighbourZ);
                bool alongX = dz != 0;
                int edge = alongX ? (dz > 0 ? tile.OriginZ + size : tile.OriginZ) : (dx > 0 ? tile.OriginX + size : tile.OriginX);
                int from = alongX ? tile.OriginX : tile.OriginZ;
                List<Crossing> ours = Crossings(tile, alongX, edge, from, from + size, minWidth);
                List<Crossing> theirs = Crossings(neighbour, alongX, edge, from, from + size, minWidth / 2);
                stats.Add(ours, theirs);
            }

            var summary = new StringBuilder();
            summary.Append($"Tile edges of tile {tileX},{tileZ} (rivers at least {minWidth:0.#} blocks wide): {stats.Total} crossings; ");
            if (stats.Total == 0)
            {
                summary.Append("none to compare.");
                return summary.ToString();
            }

            summary.Append($"{stats.Exact} meet the neighbour's river within its own width, {stats.Near} within {MatchReach:0} blocks, {stats.Total - stats.Exact - stats.Near} have no river across the edge. ");
            int matched = stats.Exact + stats.Near;
            if (matched > 0)
            {
                summary.Append($"Where they meet: mean offset {stats.OffsetSum / matched:0} blocks, mean width change {100 * stats.WidthChangeSum / matched:0}%, water level differs by {stats.LevelSum / (double)matched:0.#} blocks on average.");
            }

            return summary.ToString();
        }

        private sealed class SeamStats
        {
            public int Total;
            public int Exact;
            public int Near;
            public double OffsetSum;
            public double WidthChangeSum;
            public long LevelSum;

            public void Add(List<Crossing> ours, List<Crossing> theirs)
            {
                foreach (Crossing crossing in ours)
                {
                    Total++;
                    int best = -1;
                    double bestOffset = double.MaxValue;
                    for (int i = 0; i < theirs.Count; i++)
                    {
                        double offset = Math.Abs(theirs[i].Along - crossing.Along);
                        if (offset < bestOffset)
                        {
                            bestOffset = offset;
                            best = i;
                        }
                    }

                    if (best < 0 || bestOffset > MatchReach)
                    {
                        continue;
                    }

                    if (bestOffset <= Math.Max(crossing.HalfWidth, theirs[best].HalfWidth))
                    {
                        Exact++;
                    }
                    else
                    {
                        Near++;
                    }

                    OffsetSum += bestOffset;
                    WidthChangeSum += Math.Abs(theirs[best].HalfWidth - crossing.HalfWidth) / Math.Max(0.5, crossing.HalfWidth);
                    LevelSum += Math.Abs(theirs[best].WaterY - crossing.WaterY);
                }
            }
        }
    }
}
