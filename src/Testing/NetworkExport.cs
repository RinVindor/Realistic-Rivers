using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RealisticRivers.Core;
using RealisticRivers.Planner;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// Writes every planned river line of one tile to a CSV, with the line each one flows into, so the network can be
    /// measured as a whole (branching and length ratios, drainage density) against real river networks.
    /// </summary>
    public static class NetworkExport
    {
        /// <summary>Distance, in blocks, within which a line's last point counts as lying on the line it joins.</summary>
        private const double JoinReach = 6;

        private const int BucketSize = 16;

        /// <summary>Writes network_&lt;name&gt;.csv to a folder and returns a one-line summary.</summary>
        public static string Write(RiverTile tile, string folder, string name)
        {
            var buckets = new Dictionary<long, List<int>>();
            for (int p = 0; p < tile.PointCount; p++)
            {
                long key = Key((int)Math.Floor(tile.X[p] / BucketSize), (int)Math.Floor(tile.Z[p] / BucketSize));
                if (!buckets.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    buckets[key] = list;
                }

                list.Add(p);
            }

            var chainOf = new int[tile.PointCount];
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                for (int p = tile.ChainStart[chain]; p < tile.ChainEnd(chain); p++)
                {
                    chainOf[p] = chain;
                }
            }

            var csv = new StringBuilder("tileX,tileZ,chain,parent,distributary,point,x,z,halfWidth,areaKm2,waterY,groundY,inTile,cellAreaKm2,cellWetAreaKm2\n");
            int joined = 0;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                int start = tile.ChainStart[chain];
                int end = tile.ChainEnd(chain);
                int parent = Parent(tile, buckets, chainOf, chain, tile.ChainIsDistributary[chain] ? start : end - 1);
                joined += parent >= 0 ? 1 : 0;
                for (int p = start; p < end; p++)
                {
                    bool inTile = tile.Contains((int)Math.Floor(tile.X[p]), (int)Math.Floor(tile.Z[p]));
                    (double cellArea, double cellWet) = RiverCell(tile.Grid, tile.X[p], tile.Z[p]);
                    csv.Append(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6:0.#},{7:0.#},{8:0.##},{9:0.####},{10},{11},{12},{13:0.####},{14:0.####}\n", tile.TileX, tile.TileZ, chain, parent, tile.ChainIsDistributary[chain] ? 1 : 0, p - start, tile.X[p], tile.Z[p], tile.HalfWidth[p], tile.AreaKm2[p], tile.WaterY[p], tile.GroundY[p], inTile ? 1 : 0, cellArea, cellWet));
                }
            }

            string path = Path.Combine(folder, "network_" + name + ".csv");
            File.WriteAllText(path, csv.ToString());
            return $"Network of tile {tile.TileX},{tile.TileZ}: {tile.ChainCount} river lines ({joined} join another line), {tile.PointCount} points. File: {path} (parent = the line this one flows into, or for a delta branch the line it leaves; -1 = none; inTile = point inside the tile rather than its margin).";
        }

        /// <summary>The other line whose points lie nearest to a point of this line within <see cref="JoinReach"/>, or -1.</summary>
        private static int Parent(RiverTile tile, Dictionary<long, List<int>> buckets, int[] chainOf, int chain, int point)
        {
            int bx = (int)Math.Floor(tile.X[point] / BucketSize);
            int bz = (int)Math.Floor(tile.Z[point] / BucketSize);
            int best = -1;
            double bestDistance = JoinReach * JoinReach;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!buckets.TryGetValue(Key(bx + dx, bz + dz), out List<int> list))
                    {
                        continue;
                    }

                    foreach (int other in list)
                    {
                        if (chainOf[other] == chain)
                        {
                            continue;
                        }

                        double ox = tile.X[other] - tile.X[point];
                        double oz = tile.Z[other] - tile.Z[point];
                        double distance = ox * ox + oz * oz;
                        if (distance <= bestDistance)
                        {
                            bestDistance = distance;
                            best = chainOf[other];
                        }
                    }
                }
            }

            return best;
        }

        private static long Key(int x, int z)
        {
            return CellKey.Of(x, z);
        }

        /// <summary>
        /// Plain and rain-weighted drainage of the routing cell that carries the river near a point: the cell with the
        /// most drainage among the point's cell and its eight neighbours (meanders move points off the routed cells).
        /// </summary>
        private static (double Area, double Wet) RiverCell(PlanningGrid grid, double x, double z)
        {
            double area = 0;
            double wet = 0;
            if (grid?.DrainageKm2 == null || grid.WetDrainageKm2 == null)
            {
                return (area, wet);
            }

            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cell = grid.CellAt(x + dx * grid.CellSize, z + dz * grid.CellSize);
                    if (cell >= 0 && grid.DrainageKm2[cell] > area)
                    {
                        area = grid.DrainageKm2[cell];
                        wet = grid.WetDrainageKm2[cell];
                    }
                }
            }

            return (area, wet);
        }
    }
}
