using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// The large rivers that the neighbours of a tile have planned, on the tile's own grid. Near the edges a tile takes its
    /// neighbours' rivers (see <see cref="TileStitcher"/>), so its own must come to them and go on from them.
    /// </summary>
    public sealed class NeighbourRivers
    {
        private NeighbourRivers(int count)
        {
            Beds = new float[count];
            Array.Fill(Beds, float.NaN);
            Next = new int[count];
            Array.Fill(Next, FlowRouting.NoReceiver);
            Theirs = new bool[count];
            Comes = new bool[count];
            Leaves = new bool[count];
        }

        /// <summary>Height of a neighbour's large river in each cell, which never rises downstream; NaN where there is none.</summary>
        public float[] Beds { get; }

        /// <summary>The cell the neighbour's river runs on to from each cell.</summary>
        public int[] Next { get; }

        /// <summary>Cells where the neighbour's rivers are used instead of the tile's own.</summary>
        public bool[] Theirs { get; }

        /// <summary>Cells where a large river comes into the grid.</summary>
        public bool[] Comes { get; }

        /// <summary>Cells where a large river leaves the grid.</summary>
        public bool[] Leaves { get; }

        public bool RiverIn(int cell)
        {
            return !float.IsNaN(Beds[cell]);
        }

        /// <summary>Lays the neighbours' rivers on a tile's grid. Null neighbours are skipped.</summary>
        public static NeighbourRivers Of(PlanningGrid grid, RiverTile[] neighbours, int tileX, int tileZ, int tileSize)
        {
            var rivers = new NeighbourRivers(grid.Width * grid.Height);
            foreach (RiverTile neighbour in neighbours)
            {
                if (neighbour != null)
                {
                    rivers.MarkTheirs(grid, neighbour, tileX, tileZ, tileSize);
                }
            }

            // Farther into the tile a neighbour's plan is only a hint, so it gives way to one that is used.
            foreach (bool used in new[] { false, true })
            {
                foreach (RiverTile neighbour in neighbours)
                {
                    if (neighbour != null)
                    {
                        rivers.AddRivers(grid, neighbour, used);
                    }
                }
            }

            return rivers;
        }

        private void MarkTheirs(PlanningGrid grid, RiverTile neighbour, int tileX, int tileZ, int tileSize)
        {
            double band = TileStitcher.Band;
            for (int cell = 0; cell < Theirs.Length; cell++)
            {
                (int x, int z) = grid.SamplePoint(cell % grid.Width, cell / grid.Width);

                // The side beyond which the neighbour lies, and no corner of the grid, where no neighbour leads.
                double outX = Math.Max(tileX * (double)tileSize - x, x - (tileX + 1.0) * tileSize);
                double outZ = Math.Max(tileZ * (double)tileSize - z, z - (tileZ + 1.0) * tileSize);
                bool side = neighbour.TileX != tileX
                    ? outZ < 0 && (neighbour.TileX < tileX ? x < tileX * (double)tileSize + band : x > (tileX + 1.0) * tileSize - band)
                    : outX < 0 && (neighbour.TileZ < tileZ ? z < tileZ * (double)tileSize + band : z > (tileZ + 1.0) * tileSize - band);
                Theirs[cell] |= side;
            }
        }

        private void AddRivers(PlanningGrid grid, RiverTile neighbour, bool used)
        {
            PlanningGrid other = neighbour.Grid;
            int shiftX = (other.OriginX - grid.OriginX) / grid.CellSize;
            int shiftZ = (other.OriginZ - grid.OriginZ) / grid.CellSize;
            var cells = new List<int>();
            for (int cell = 0; cell < other.Receivers.Length; cell++)
            {
                if (other.DrainageKm2[cell] >= Landscape.SharedDrainage.SharedCourseKm2)
                {
                    cells.Add(cell);
                }
            }

            // Basins grow downstream, so each cell comes before the one it runs on to.
            cells.Sort((a, b) => other.DrainageKm2[a].CompareTo(other.DrainageKm2[b]));
            var beds = new Dictionary<int, float>();
            foreach (int cell in cells)
            {
                float bed = Math.Min(other.Heights[cell], beds.GetValueOrDefault(cell, float.MaxValue));
                beds[cell] = bed;
                int next = other.Receivers[cell];
                if (next != FlowRouting.NoReceiver)
                {
                    beds[next] = Math.Min(bed, beds.GetValueOrDefault(next, float.MaxValue));
                }
            }

            foreach (int cell in cells)
            {
                int here = Here(cell);
                int next = other.Receivers[cell];
                int nextHere = next == FlowRouting.NoReceiver ? -1 : Here(next);
                if (here >= 0 && Theirs[here] == used)
                {
                    Beds[here] = RiverIn(here) ? Math.Min(Beds[here], beds[cell]) : beds[cell];
                    Next[here] = nextHere < 0 ? FlowRouting.NoReceiver : nextHere;
                    Leaves[here] |= next != FlowRouting.NoReceiver && nextHere < 0;
                }
                else if (here < 0 && nextHere >= 0 && Theirs[nextHere] == used)
                {
                    Comes[nextHere] = true;
                }
            }

            int Here(int cell)
            {
                int x = cell % other.Width + shiftX;
                int z = cell / other.Width + shiftZ;
                return x >= 0 && z >= 0 && x < grid.Width && z < grid.Height ? z * grid.Width + x : -1;
            }
        }
    }
}
