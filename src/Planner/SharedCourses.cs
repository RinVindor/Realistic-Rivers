using System;
using System.Collections.Generic;
using RealisticRivers.Core;
using RealisticRivers.Landscape;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Lays the large rivers of a tile onto its routing grid, cell by cell, before the rest of the land is routed, so that
    /// they come to and go on from the rivers of the neighbours that lead (see <see cref="NeighbourRivers"/>). Each tile,
    /// seeing other land around it, could take the same large river down another valley than its neighbour did: the river
    /// then broke off where the two tiles meet and went on beside it as a stream. Which rivers there are, and where they
    /// come in and leave, is taken from the shared way to the sea (see <see cref="SharedDrainage.Course"/>).
    /// </summary>
    public sealed class SharedCourses
    {
        /// <summary>
        /// Farthest a river may keep from its shared course along x and z, in blocks: a river follows the land's own valleys,
        /// which the shared map is too coarse to see.
        /// </summary>
        private const double Reach = 10 * LandscapeWorld.WideCell;

        /// <summary>Farthest a river may come in or leave from where its shared course does, in blocks: half the shared cell it runs through and the cell beside it.</summary>
        private const double EndReach = 1.5 * LandscapeWorld.WideCell;

        /// <summary>Height given to land out of a river's reach, in blocks: above any world.</summary>
        private const float Wall = 100000;

        /// <summary>Height added to the land where a neighbour's rivers are used but has none, in blocks: crossed only where there is no other way.</summary>
        private const float Bank = 1000;

        /// <summary>How much higher than its best way out, or than the ground it came through, a river may be led to keep to its neighbours' rivers, in blocks.</summary>
        private const float MostRise = 3;

        /// <summary>Share of the usual cost to follow a neighbour's river.</summary>
        private const float GuideCost = 0.05f;

        private readonly PlanningGrid grid;
        private readonly float[] surface;
        private readonly float[] steps;
        private readonly bool[] lakes;
        private readonly float lakeRise;
        private readonly NeighbourRivers guides;
        private readonly Dictionary<(double X, double Z), int> starts = new Dictionary<(double X, double Z), int>();

        /// <param name="surface">Height of each cell, lakes and seas at their surface.</param>
        /// <param name="steps">Cost of crossing each cell (see <see cref="SeawardRouting.Land"/>).</param>
        /// <param name="lakes">Cells under a lake above sea level.</param>
        /// <param name="lakeRise">See <see cref="SeawardRouting.Land"/>.</param>
        /// <param name="guides">The neighbours' rivers.</param>
        public SharedCourses(PlanningGrid grid, float[] surface, float[] steps, bool[] lakes, float lakeRise, NeighbourRivers guides)
        {
            this.grid = grid;
            this.surface = surface;
            this.steps = steps;
            this.lakes = lakes;
            this.lakeRise = lakeRise;
            this.guides = guides;
            Next = new int[surface.Length];
            Array.Fill(Next, FlowRouting.NoReceiver);
            Beds = (float[])surface.Clone();
            Costs = new float[surface.Length];
        }

        /// <summary>The cell the river runs on to from each cell of a course; <see cref="FlowRouting.NoReceiver"/> elsewhere.</summary>
        public int[] Next { get; }

        /// <summary>The cells of all courses, each after the cell it runs on to.</summary>
        public List<int> Cells { get; } = new List<int>();

        /// <summary>Height of each cell, lowered on the courses to the lowest ground the river crossed before, as water never rises.</summary>
        public float[] Beds { get; }

        /// <summary>Cost of the way to the sea from each cell of a course.</summary>
        public float[] Costs { get; }

        /// <summary>The cell the river that enters the grid at a block position starts in, or -1 where no course enters there.</summary>
        public int StartOf(double x, double z)
        {
            return starts.TryGetValue((x, z), out int cell) ? cell : -1;
        }

        /// <summary>Lays all courses that meet a neighbour's river. Courses come main stems first.</summary>
        /// <param name="ends">Cells where water leaves the grid or ends in it; those where a neighbour's river leaves it are added.</param>
        /// <param name="levels">Lowest level water stands at in each of them.</param>
        /// <param name="endCosts">Cost of the way on to the sea from each of them.</param>
        public void Lay(IReadOnlyList<SharedDrainage.Course> courses, bool[] ends, float[] levels, float[] endCosts)
        {
            foreach (SharedDrainage.Course course in courses)
            {
                if (!course.Joins)
                {
                    OpenWherePlanned(course, ends, levels, endCosts);
                }

                LayOne(course, ends, levels, endCosts);
            }

            for (int i = Cells.Count - 1; i >= 0; i--)
            {
                int next = Next[Cells[i]];
                if (Next[next] != FlowRouting.NoReceiver)
                {
                    Beds[next] = Math.Min(Beds[next], Beds[Cells[i]]);
                }
            }
        }

        /// <summary>Lets a river leave where the neighbour's leaves, which need not be right where the shared map has it.</summary>
        private void OpenWherePlanned(SharedDrainage.Course course, bool[] ends, float[] levels, float[] endCosts)
        {
            (double mouthX, double mouthZ) = course.Points[0];
            int nearest = -1;
            double nearestDistance = double.MaxValue;
            for (int cell = 0; cell < ends.Length; cell++)
            {
                if (ends[cell] && Distance(cell, mouthX, mouthZ) < nearestDistance)
                {
                    nearest = cell;
                    nearestDistance = Distance(cell, mouthX, mouthZ);
                }
            }

            if (nearest < 0 || nearestDistance > EndReach)
            {
                return;
            }

            for (int cell = 0; cell < ends.Length; cell++)
            {
                if (guides.Leaves[cell] && !ends[cell] && Distance(cell, mouthX, mouthZ) <= Reach)
                {
                    ends[cell] = true;
                    levels[cell] = surface[cell];
                    endCosts[cell] = endCosts[nearest];
                }
            }
        }

        private void LayOne(SharedDrainage.Course course, bool[] ends, float[] endLevels, float[] endCosts)
        {
            // Only the box around the course is routed.
            (int fromX, int fromZ, int toX, int toZ) = CellsAround(course.Points);
            int width = toX - fromX;
            int height = toZ - fromZ;
            if (width < 2 || height < 2)
            {
                return;
            }

            int count = width * height;
            var open = new float[count];
            Array.Fill(open, Wall);
            foreach ((double X, double Z) point in course.Points)
            {
                (int x0, int z0, int x1, int z1) = CellsAround(new[] { point });
                for (int z = z0; z < z1; z++)
                {
                    Array.Copy(surface, z * grid.Width + x0, open, (z - fromZ) * width + x0 - fromX, x1 - x0);
                }
            }

            var walled = (float[])open.Clone();
            var outlets = new bool[count];
            var levels = new float[count];
            var costs = new float[count];
            var stepCosts = new float[count];
            var guidedCosts = new float[count];
            var wet = new bool[count];
            (double mouthX, double mouthZ) = course.Points[0];
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                int cell = ToGrid(i);
                stepCosts[i] = guidedCosts[i] = steps[cell];
                wet[i] = lakes[cell];
                if (walled[i] >= Wall)
                {
                    continue;
                }

                if (guides.RiverIn(cell))
                {
                    walled[i] = Math.Min(walled[i], guides.Beds[cell]);
                    guidedCosts[i] *= GuideCost;
                }
                else if (guides.Theirs[cell])
                {
                    walled[i] += Bank;
                }

                // A branch ends on its river; a main stem where its water leaves.
                bool end = course.Joins
                    ? Next[cell] != FlowRouting.NoReceiver
                    : ends[cell] && (grid.Outlets[cell] || Distance(cell, mouthX, mouthZ) <= EndReach || (guides.Leaves[cell] && Distance(cell, mouthX, mouthZ) <= Reach));
                if (end || (course.Joins && grid.Outlets[cell]))
                {
                    outlets[i] = any = true;
                    levels[i] = course.Joins ? surface[cell] : endLevels[cell];
                    costs[i] = course.Joins ? Costs[cell] : endCosts[cell];
                }
            }

            int start = any ? StartIn(course, walled, fromX, fromZ, width) : -1;
            if (start < 0)
            {
                return;
            }

            SeawardRouting routing = RouteIn(walled, guidedCosts);
            if (routing.Levels[start] > RouteIn(open, stepCosts).Levels[start] + MostRise)
            {
                // The neighbours have no way for it, or only one over higher land.
                return;
            }

            var path = new List<int>();
            bool guided = false;
            float lowest = float.MaxValue;
            for (int i = start; !outlets[i]; i = routing.Receivers[i])
            {
                int cell = ToGrid(i);
                if (Next[cell] != FlowRouting.NoReceiver)
                {
                    break;
                }

                if (routing.Receivers[i] == FlowRouting.NoReceiver || walled[i] >= Wall)
                {
                    return;
                }

                if (guides.Next[ToGrid(routing.Receivers[i])] == cell)
                {
                    // Up a neighbour's river: there the water runs the other way.
                    return;
                }

                if (guides.Theirs[cell] && guides.RiverIn(cell) && guides.Beds[cell] > lowest + MostRise)
                {
                    // The river comes through lower ground than its neighbour knew of, and would have to run uphill.
                    return;
                }

                if (!guides.Theirs[cell])
                {
                    lowest = Math.Min(lowest, surface[cell]);
                }

                guided |= guides.RiverIn(cell);
                path.Add(i);
            }

            // A river no neighbour has is left to the grid's own routing.
            if (!guided)
            {
                return;
            }

            if (course.Entered)
            {
                starts[course.Entry] = ToGrid(start);
            }

            for (int k = path.Count - 1; k >= 0; k--)
            {
                int cell = ToGrid(path[k]);
                int next = ToGrid(routing.Receivers[path[k]]);
                double length = cell % grid.Width != next % grid.Width && cell / grid.Width != next / grid.Width ? Math.Sqrt(2) : 1;
                float onward = Next[next] != FlowRouting.NoReceiver ? Costs[next] : endCosts[next];
                Next[cell] = next;
                Costs[cell] = onward + (float)(steps[cell] * length + Math.Max(0, surface[next] - surface[cell]) * SharedDrainage.ClimbCost);
                Cells.Add(cell);
            }

            SeawardRouting RouteIn(float[] heights, float[] crossing)
            {
                return SeawardRouting.Route(new SeawardRouting.Land(width, heights, crossing, (float)SharedDrainage.ClimbCost, wet, lakeRise), outlets, levels, costs);
            }

            int ToGrid(int i)
            {
                return (fromZ + i / width) * grid.Width + fromX + i % width;
            }
        }

        /// <summary>
        /// The cell a course starts in, in the box it is routed in: where it comes from outside, the nearest in which a
        /// neighbour's river does too, or else the lowest near its upper end and one in from the grid's edge. -1 where
        /// there is none.
        /// </summary>
        private int StartIn(SharedDrainage.Course course, float[] walled, int fromX, int fromZ, int width)
        {
            (double topX, double topZ) = course.Entered ? course.Entry : course.Points[course.Points.Count - 1];
            int best = -1;
            int planned = -1;
            double plannedDistance = Reach;
            for (int i = 0; i < walled.Length; i++)
            {
                int x = fromX + i % width;
                int z = fromZ + i / width;
                int cell = z * grid.Width + x;
                double distance = Distance(cell, topX, topZ);
                int edge = Math.Min(Math.Min(x, grid.Width - 1 - x), Math.Min(z, grid.Height - 1 - z));
                if (course.Entered && guides.Comes[cell] && walled[i] < Wall && distance < plannedDistance)
                {
                    planned = i;
                    plannedDistance = distance;
                }

                if ((course.Entered ? edge == 1 : edge >= 1) && walled[i] < Wall && distance <= EndReach && (best < 0 || walled[i] < walled[best]))
                {
                    best = i;
                }
            }

            return planned >= 0 ? planned : best;
        }

        /// <summary>Distance of a cell from a block position, the larger of those along x and z.</summary>
        private double Distance(int cell, double x, double z)
        {
            (int cellX, int cellZ) = grid.SamplePoint(cell % grid.Width, cell / grid.Width);
            return Math.Max(Math.Abs(cellX - x), Math.Abs(cellZ - z));
        }

        /// <summary>The cells within <see cref="Reach"/> of some of the points along x and z: first (inclusive) to last (exclusive).</summary>
        private (int FromX, int FromZ, int ToX, int ToZ) CellsAround(IReadOnlyList<(double X, double Z)> points)
        {
            double minX = double.MaxValue;
            double minZ = double.MaxValue;
            double maxX = double.MinValue;
            double maxZ = double.MinValue;
            foreach ((double x, double z) in points)
            {
                minX = Math.Min(minX, x);
                minZ = Math.Min(minZ, z);
                maxX = Math.Max(maxX, x);
                maxZ = Math.Max(maxZ, z);
            }

            return (
                Math.Clamp((int)Math.Floor((minX - Reach - grid.OriginX) / grid.CellSize), 0, grid.Width),
                Math.Clamp((int)Math.Floor((minZ - Reach - grid.OriginZ) / grid.CellSize), 0, grid.Height),
                Math.Clamp((int)Math.Ceiling((maxX + Reach - grid.OriginX) / grid.CellSize), 0, grid.Width),
                Math.Clamp((int)Math.Ceiling((maxZ + Reach - grid.OriginZ) / grid.CellSize), 0, grid.Height));
        }
    }
}
