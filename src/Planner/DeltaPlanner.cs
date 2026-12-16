using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Splits large, slow rivers into a delta where they reach the sea or a big lake: from an apex a little way inland
    /// the main channel carries on, and smaller distributaries fan out on either side to the shore.
    /// Sources: Syvitski and Saito (2007), "Morphodynamics of deltas under the influence of humans", Global and
    /// Planetary Change 57: deltas form where rivers bring sediment onto low, gently sloping coasts; Edmonds and
    /// Slingerland (2007), "Mechanics of river mouth bar formation", JGR 112: distributaries split where mouth bars
    /// form; Coffey and Shaw (2017), "Congruent bifurcation angles in river delta and tributary channel networks",
    /// Geophysical Research Letters 44: delta channels split at about 70 degrees, so each branch leaves about 35
    /// degrees (0.6 rad) off the main channel. Numbers marked below as not in the source are chosen for the game.
    /// </summary>
    public static class DeltaPlanner
    {
        /// <summary>
        /// Smallest rain-weighted drainage area, in km², that builds a delta: about a 13-block river. Orton and Reading
        /// (1993), "Variability of deltaic processes in terms of sediment supply, with particular emphasis on grain
        /// size", Sedimentology 40, describe deltas on rivers of every size, down to small fan deltas, wherever a river
        /// brings sediment onto a low coast. The exact cut-off is not in the source: a scan of 125 tiles on five seeds
        /// (0.8.1) found only one river mouth over 100 km² (the old value), because coasts in a world with much ocean
        /// split the land into many small basins, while 25 to 100 km² mouths came about ten per seed.
        /// </summary>
        public const double MinAreaKm2 = 25;

        /// <summary>Drainage area, in km², from which a delta gets a second pair of distributaries. Not in the source.</summary>
        public const double LargeAreaKm2 = 250;

        /// <summary>
        /// Shortest stretch of water, in blocks along the river, that counts as the lake or sea a delta builds into.
        /// Not in the source; shorter stretches are ponds the river crosses, which trap little of its sediment.
        /// </summary>
        public const double ReceivingWaterBlocks = 512;

        /// <summary>Shortest distance, in blocks, from the apex to the water for a delta to have room to spread.</summary>
        public const double MinApexDistance = 192;

        /// <summary>Longest stretch of water, in blocks along the river, that counts as a pond the apex can lie beyond. Not in the source.</summary>
        public const double PondBlocks = 128;

        /// <summary>Points in a row in water that end a distributary when ponds are crossed (96 blocks at the default spacing, more than a routing cell across). Not in the source.</summary>
        private const int BranchWaterPoints = 12;

        /// <summary>Smallest drainage area, in km², whose mouth the report measures the apex of even without a delta.</summary>
        private const double ReportAreaKm2 = 5;

        /// <summary>Highest ground at the apex above the water, in blocks, for the coast to count as low. Not in the source.</summary>
        public const int MaxApexRise = 6;

        /// <summary>Apex distance inland, in river widths at the mouth. Not in the source.</summary>
        public const double ApexWidths = 12;

        /// <summary>Exponent linking discharge to drainage area (see <see cref="RiverHydraulics.Discharge"/>).</summary>
        private const double DischargeExponent = 0.69;

        /// <summary>A distributary: its centre line from the apex to the water, sized by its share of the river's discharge.</summary>
        public sealed class Distributary
        {
            public List<PathPoint> Line;

            /// <summary>Index of the apex on the main river's line.</summary>
            public int ApexIndex;
        }

        /// <summary>What happened at one river mouth: where the river meets the water, its size, and whether it got a delta and why not.</summary>
        public sealed class MouthReport
        {
            public double X;
            public double Z;
            public double AreaKm2;

            /// <summary>Ground at the apex above sea level, in blocks; int.MinValue when the apex was never found.</summary>
            public int ApexRise = int.MinValue;

            /// <summary>"delta" (with branches), "small", "steep", "short", "no coast", "no room" (water between apex and
            /// mouth), or "no branches" (none reached water).</summary>
            public string Outcome;

            public int Branches;
        }

        /// <summary>
        /// Plans the delta of a river whose centre line (upstream to downstream) ends in sea or lake water. Returns no
        /// distributaries when the river is too small or the coast too steep. Otherwise the main line's drainage below the
        /// apex is reduced to its own share, so its width shrinks. The optional report says which of these happened.
        /// With intoFirstLake the delta builds where the river first enters a lake or the sea of at least
        /// <see cref="ReceivingWaterBlocks"/> along its course, where a real river drops its sediment, instead of at its
        /// last stretch of land; the apex must then be on land with no water between it and that mouth, and the river
        /// keeps its full size again once it leaves the lake.
        /// With seaward the branches fan out around the direction of the open water seen from the apex instead of the
        /// river's own last heading (which can run along the shore), they cross ponds instead of ending in them, and the
        /// apex may lie beyond a pond (less than <see cref="PondBlocks"/> of water along the river).
        /// </summary>
        public static List<Distributary> Plan(List<PathPoint> line, PlanningGrid grid, int seaLevel, double spacing, double widthScale, int seed, double minAreaKm2 = MinAreaKm2, MouthReport report = null, bool intoFirstLake = false, bool seaward = false)
        {
            var result = new List<Distributary>();
            report ??= new MouthReport();
            int count = line.Count;
            if (count < 4)
            {
                report.Outcome = "short";
                return result;
            }

            int coast = LastLandPoint(line, grid);
            int waterEnd = count - 1;
            if (intoFirstLake)
            {
                (int entry, int end) = FirstReceivingWater(line, grid);
                if (entry > 0)
                {
                    coast = entry - 1;
                    waterEnd = end;
                }
            }

            if (coast < 2)
            {
                report.Outcome = "no coast";
                return result;
            }

            double area = line[coast].AreaKm2;
            report.X = line[coast].X;
            report.Z = line[coast].Z;
            report.AreaKm2 = area;
            if (area < ReportAreaKm2)
            {
                report.Outcome = "small";
                return result;
            }

            double width = Math.Max(1, RiverHydraulics.Width(RiverHydraulics.Discharge(area)) * widthScale);
            double apexDistance = Math.Clamp(ApexWidths * width, 192, 1024);
            int apex = coast;
            double travelled = 0;
            while (apex > 0 && travelled < apexDistance)
            {
                if (intoFirstLake && IsWater(line[apex - 1], grid) && (!seaward || WaterRunUpstream(line, apex - 1, grid) >= PondBlocks))
                {
                    break;
                }

                travelled += Distance(line[apex - 1], line[apex]);
                apex--;
            }

            if (intoFirstLake && travelled < Math.Min(apexDistance, MinApexDistance) && area >= minAreaKm2)
            {
                report.Outcome = "no room";
                return result;
            }

            int apexCell = grid.CellAt(line[apex].X, line[apex].Z);
            if (apexCell >= 0)
            {
                report.ApexRise = (int)Math.Round(grid.Heights[apexCell] - seaLevel);
            }

            if (area < minAreaKm2)
            {
                report.Outcome = "small";
                return result;
            }

            if (apex == 0 || apexCell < 0 || grid.Heights[apexCell] - seaLevel > MaxApexRise)
            {
                report.Outcome = "steep";
                return result;
            }

            // Main direction: from the apex to the shore.
            double mainX = line[coast].X - line[apex].X;
            double mainZ = line[coast].Z - line[apex].Z;
            double mainLength = Math.Sqrt(mainX * mainX + mainZ * mainZ);
            if (mainLength <= 0)
            {
                return result;
            }

            mainX /= mainLength;
            mainZ /= mainLength;
            if (seaward)
            {
                (mainX, mainZ) = Seaward(line[apex], mainX, mainZ, 2 * apexDistance, grid);
            }

            bool large = area >= Math.Max(LargeAreaKm2, 10 * minAreaKm2);
            double mainShare = large ? 0.4 : 0.5;
            (double Angle, double Share)[] branches = large
                ? new[] { (0.55, 0.2), (-0.55, 0.2), (1.0, 0.1), (-1.0, 0.1) }
                : new[] { (0.6, 0.25), (-0.6, 0.25) };

            for (int i = apex + 1; i <= waterEnd; i++)
            {
                line[i] = new PathPoint(line[i].X, line[i].Z, AreaForShare(line[i].AreaKm2, mainShare));
            }

            for (int b = 0; b < branches.Length; b++)
            {
                List<PathPoint> branch = Grow(line[apex], mainX, mainZ, branches[b].Angle, AreaForShare(area, branches[b].Share), apexDistance, spacing, width, grid, seed + 101 * (b + 1), seaward ? BranchWaterPoints : 2);
                if (branch != null)
                {
                    result.Add(new Distributary { Line = branch, ApexIndex = apex });
                }
            }

            report.Branches = result.Count;
            report.Outcome = result.Count > 0 ? "delta" : "no branches";
            return result;
        }

        /// <summary>Drainage area that gives a share of a river's discharge, so width and depth follow the usual formulas.</summary>
        private static double AreaForShare(double areaKm2, double share)
        {
            return areaKm2 * Math.Pow(share, 1 / DischargeExponent);
        }

        /// <summary>
        /// Walks a distributary from the apex: it leaves at an angle to the main channel and turns gradually towards the
        /// shore direction, with a slow seeded wander. Ends two points into the water, or gives up (null) if it has not
        /// reached water within three apex distances.
        /// </summary>
        private static List<PathPoint> Grow(PathPoint start, double mainX, double mainZ, double angle, double areaKm2, double apexDistance, double spacing, double width, PlanningGrid grid, int seed, int waterPoints)
        {
            var points = new List<PathPoint> { start };
            double x = start.X;
            double z = start.Z;
            double mainHeading = Math.Atan2(mainZ, mainX);
            double maxLength = apexDistance * 3;
            int inWater = 0;
            for (double travelled = spacing; travelled <= maxLength; travelled += spacing)
            {
                double turn = angle * Math.Exp(-travelled / apexDistance);
                double wander = (ValueNoise.Sample(seed, travelled / (8 * width), 0, 1) - 0.5) * 0.6;
                double heading = mainHeading + turn + wander;
                x += Math.Cos(heading) * spacing;
                z += Math.Sin(heading) * spacing;
                int cell = grid.CellAt(x, z);
                if (cell < 0)
                {
                    return null;
                }

                points.Add(new PathPoint(x, z, areaKm2));
                inWater = grid.Sea[cell] ? inWater + 1 : 0;
                if (inWater >= waterPoints)
                {
                    // Keep only the first two points of the water that ends it.
                    points.RemoveRange(points.Count - inWater + 2, inWater - 2);
                    return points;
                }
            }

            return null;
        }

        /// <summary>
        /// The first point where the line enters water that lasts at least <see cref="ReceivingWaterBlocks"/> along it
        /// (or runs to its end), and the last point of that water; (-1, -1) when there is none.
        /// </summary>
        private static (int Entry, int End) FirstReceivingWater(List<PathPoint> line, PlanningGrid grid)
        {
            int i = 1;
            while (i < line.Count)
            {
                if (!IsWater(line[i], grid) || IsWater(line[i - 1], grid))
                {
                    i++;
                    continue;
                }

                int end = i;
                double length = 0;
                while (end + 1 < line.Count && IsWater(line[end + 1], grid))
                {
                    length += Distance(line[end], line[end + 1]);
                    end++;
                }

                if (length >= ReceivingWaterBlocks || end == line.Count - 1)
                {
                    return (i, end);
                }

                i = end + 1;
            }

            return (-1, -1);
        }

        /// <summary>Length, in blocks, of the stretch of water along the line that ends at a point, walking upstream.</summary>
        private static double WaterRunUpstream(List<PathPoint> line, int index, PlanningGrid grid)
        {
            double length = 0;
            int i = index;
            while (i > 0 && IsWater(line[i - 1], grid))
            {
                length += Distance(line[i - 1], line[i]);
                i--;
            }

            return i == 0 ? double.MaxValue : length;
        }

        /// <summary>
        /// The direction from a point towards the open water around it: the mean of unit vectors to every water cell
        /// within a radius, so the largest body of water nearby sets it. Falls back to the given direction when no water is in reach,
        /// and never turns more than 90 degrees away from it, so branches still leave in the river's general direction.
        /// </summary>
        private static (double X, double Z) Seaward(PathPoint from, double fallbackX, double fallbackZ, double radius, PlanningGrid grid)
        {
            double sumX = 0;
            double sumZ = 0;
            int reach = (int)Math.Ceiling(radius / grid.CellSize);
            int centreX = (int)Math.Floor((from.X - grid.OriginX) / grid.CellSize);
            int centreZ = (int)Math.Floor((from.Z - grid.OriginZ) / grid.CellSize);
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int cx = centreX + dx;
                    int cz = centreZ + dz;
                    if (cx < 0 || cz < 0 || cx >= grid.Width || cz >= grid.Height || !grid.Sea[cz * grid.Width + cx])
                    {
                        continue;
                    }

                    double vx = grid.OriginX + (cx + 0.5) * grid.CellSize - from.X;
                    double vz = grid.OriginZ + (cz + 0.5) * grid.CellSize - from.Z;
                    double d = Math.Sqrt(vx * vx + vz * vz);
                    if (d < 1 || d > radius)
                    {
                        continue;
                    }

                    sumX += vx / d;
                    sumZ += vz / d;
                }
            }

            double length = Math.Sqrt(sumX * sumX + sumZ * sumZ);
            if (length <= 0)
            {
                return (fallbackX, fallbackZ);
            }

            double x = sumX / length;
            double z = sumZ / length;
            if (x * fallbackX + z * fallbackZ < 0)
            {
                // More than 90 degrees off: turn it back to 90 degrees on the same side.
                double side = Math.Sign(fallbackX * z - fallbackZ * x);
                side = side == 0 ? 1 : side;
                x = -fallbackZ * side;
                z = fallbackX * side;
            }

            return (x, z);
        }

        private static bool IsWater(PathPoint point, PlanningGrid grid)
        {
            int cell = grid.CellAt(point.X, point.Z);
            return cell >= 0 && grid.Sea[cell];
        }

        /// <summary>The last point of the line on land, walking downstream; -1 when the line never leaves the water.</summary>
        private static int LastLandPoint(List<PathPoint> line, PlanningGrid grid)
        {
            int last = -1;
            for (int i = 0; i < line.Count; i++)
            {
                int cell = grid.CellAt(line[i].X, line[i].Z);
                if (cell >= 0 && !grid.Sea[cell])
                {
                    last = i;
                }
            }

            return last;
        }

        private static double Distance(PathPoint a, PathPoint b)
        {
            double dx = b.X - a.X;
            double dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
