using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Lakes above sea level on a simulated tile. The simulation's streams wear every hollow down to its outlet and its
    /// lakes silt up, so on its own the land has no lakes; real land keeps them where something holds the water back.
    /// Here a basin is dug into a valley upstream of a sill, the floor lowered most along the valley's lowest ground and
    /// less up its sides, so the water fills the valley to the sill's level and its shore follows the valley's own
    /// contours. In valleys the ice-age glaciers filled, and for about a kilometre below where they ended, lakes are
    /// common and deep: glaciers scoured their beds below the rock bars and moraines that now hold back trough, ribbon and
    /// moraine-dammed lakes. Elsewhere lakes are fewer and shallow, gathered into lake districts by slow noise, as the
    /// lakes held back by landslides, alluvial fans and young faults are.
    /// </summary>
    /// <remarks>
    /// Overdeepened glacial troughs ending at a bar or a terminal moraine, and the long, narrow lakes in them: Cook and
    /// Swift (2012), "Subglacial basins: their origin and importance in glacial systems and landscapes", Earth-Science
    /// Reviews 115(4), 332-372. That most of the world's natural lakes lie in once-glaciated land: Verpoorter et al.
    /// (2014), Geophysical Research Letters 41(18), 6396-6402. Depths, sizes and chances are tuned on offline previews,
    /// not taken from the sources.
    /// </remarks>
    public static class Lakes
    {
        /// <summary>Cells per side of the squares that each hold at most one lake: 1 km at 64-block cells.</summary>
        public const int BlockCells = 16;

        /// <summary>Drainage area, in km², a valley needs at the sill to hold a lake.</summary>
        public const double MinAreaKm2 = 0.8;

        /// <summary>Chance that a square in or just below the ice-age glaciers' valleys holds a lake.</summary>
        public const double GlacialChance = 0.7;

        /// <summary>Chance that a square holds a lake at the heart of a lake district, away from the glaciers.</summary>
        public const double DistrictChance = 0.35;

        /// <summary>Wavelength, in blocks, of the noise that gathers lakes away from the glaciers into districts.</summary>
        public const double DistrictWavelength = 24000;

        /// <summary>Ice thickness, in blocks, from which a valley counts as glacial (see <see cref="Dig"/>'s ice).</summary>
        public const float GlacialIce = 2;

        /// <summary>Share of the ice's thickness kept for each cell further downstream: glacial lakes reach a few cells past the ice's end (moraines).</summary>
        public const float IceReach = 0.85f;

        /// <summary>
        /// How much deeper a basin is dug in worlds with deep lakes, for the same reach up the valley: the floor along the
        /// valley's lowest ground sits this many times the basin's depth below the sill instead of once, so the water's
        /// middle is deep and only its edges shallow. The shore moves out only a little (the water reaches ground up to
        /// gain / (1 + gain) of the depth above the sill instead of half). Tuned on offline counts.
        /// </summary>
        public const float DeepGain = 1.5f;

        /// <summary>Most cells one lake's basin takes.</summary>
        public const int MaxCells = 3000;

        /// <summary>Cells along the valley over which a basin deepens from its sill, so the sill itself stays a bar of undug ground.</summary>
        public const int SillRamp = 3;

        /// <summary>Lowest lake surface, in simulated blocks above sea level.</summary>
        public const float MinLevel = 1.5f;

        /// <summary>Lowest lake floor, in simulated blocks above sea level: lakes are fresh water standing above the sea, never reaching below it.</summary>
        public const float MinFloor = 0.5f;

        /// <summary>
        /// With bowls (see <see cref="Dig"/>), the share of the room between a lake's level and <see cref="MinFloor"/>
        /// down to which a basin keeps the depths it was dug to; deeper than that, depths are drawn together so the
        /// deepest point just reaches the lowest floor and the bed slopes on down to it instead of lying flat.
        /// </summary>
        public const float BowlKnee = 0.5f;

        /// <summary>Least depth, in simulated blocks beyond a lake's own least depth, that a bowl keeps under a lake's shore cells (see <see cref="Bowl"/>).</summary>
        public const float BowlShoreDepth = 0.25f;

        /// <summary>Height, in simulated blocks, that ground beside lower land outside a basin keeps over the lake, so the water does not run out there.</summary>
        private const float RimHeight = 0.3f;

        /// <summary>Water levels closer than this, in simulated blocks, are one lake's.</summary>
        private const float SameLevel = 0.01f;

        /// <summary>Sills tried in each square, best first, until one holds a lake.</summary>
        private const int SitesPerSquare = 3;

        /// <summary>Times a basin too big for <see cref="MaxCells"/> is tried again at half the depth.</summary>
        private const int Retries = 2;

        /// <summary>
        /// Digs lake basins into a tile's heights, in place, and returns how many it dug. Lakes are only dug where every
        /// cell of the basin lies inside <paramref name="ownedMin"/> to <paramref name="ownedMax"/> along both axes (the
        /// part of the tile no neighbour blends into), so each lake is whole in one tile. The basins are chosen from world
        /// positions, so a tile gives the same lakes however often it is built.
        /// </summary>
        /// <param name="n">Cells per side.</param>
        /// <param name="originX">Block x of cell 0.</param>
        /// <param name="originZ">Block z of cell 0.</param>
        /// <param name="cellBlocks">Side of a cell, in blocks.</param>
        /// <param name="heights">Heights in simulated blocks above sea level; lowered where basins are dug.</param>
        /// <param name="outlet">Cells water leaves by (the sea, fjords, pinned edges); never dug, and a basin never drains into one.</param>
        /// <param name="ice">Thickness of the ice-age ice over each cell, in blocks, or null where there were no glaciers.</param>
        /// <param name="seed">World seed.</param>
        /// <param name="gain">How many times deeper than its reach a basin is dug: 1, or <see cref="DeepGain"/>.</param>
        /// <param name="bowls">
        /// Basins dug deeper than <see cref="MinFloor"/> allows keep a sloping bed (see <see cref="BowlKnee"/>) instead of
        /// a flat floor at <see cref="MinFloor"/>. False gives the lakes of worlds made before 0.9.36.
        /// </param>
        /// <param name="dryness">
        /// How dry the land is at each cell (see <see cref="Aridity"/>), or null for moist land everywhere: lakes that fill
        /// to their sill and spill are rare on dry land (its basins hold salt lakes and playas instead, see
        /// <see cref="Basins"/>), so the chance of one falls with the square of the dryness.
        /// </param>
        /// <param name="keepClear">Cells no lake may reach (beside scarps, see <see cref="Scarps.Raise"/>), or null for none.</param>
        /// <param name="round">
        /// Basins shallow out towards the edge of the land that drains into them (see <see cref="Shallows"/>) instead of
        /// ending at it. False gives the lakes of worlds made before 0.9.62, with straight shores on flat land.
        /// </param>
        public static int Dig(int n, double originX, double originZ, int cellBlocks, float[] heights, bool[] outlet, float[] ice, int seed, int ownedMin, int ownedMax, float gain = 1, bool bowls = false, float[] dryness = null, bool[] keepClear = null, bool round = false)
        {
            int count = n * n;
            FlowRouting.Route(n, n, heights, outlet, false, null, out float[] filled, out int[] receivers, out int[] order);
            double cellKm2 = (double)cellBlocks * cellBlocks / 1e6;
            var own = new double[count];
            Array.Fill(own, cellKm2);
            double[] area = FlowRouting.Accumulate(receivers, order, own);

            (int[] donorStart, int[] donors) = Donors(count, receivers);

            // The ice over each cell or, fading, over the valley just upstream: lakes held back by moraines lie past the ice's end.
            float[] iceNear = null;
            if (ice != null)
            {
                iceNear = new float[count];
                for (int k = count - 1; k >= 0; k--)
                {
                    int cell = order[k];
                    iceNear[cell] = Math.Max(iceNear[cell], ice[cell]);
                    int receiver = receivers[cell];
                    if (receiver != FlowRouting.NoReceiver)
                    {
                        iceNear[receiver] = Math.Max(iceNear[receiver], iceNear[cell] * IceReach);
                    }
                }
            }

            long firstX = (long)Math.Round(originX / cellBlocks);
            long firstZ = (long)Math.Round(originZ / cellBlocks);
            bool[] claimed = keepClear == null ? new bool[count] : (bool[])keepClear.Clone();
            var inBasin = new int[count];
            Array.Fill(inBasin, -1);
            var distance = new int[count];
            var basin = new List<int>();
            var queue = new Queue<int>();
            int dug = 0;
            int lakeId = 0;

            // Squares on the world's grid of BlockCells, those wholly inside the owned part of the tile.
            long blockMinX = FloorDiv(firstX + ownedMin + BlockCells - 1, BlockCells);
            long blockMinZ = FloorDiv(firstZ + ownedMin + BlockCells - 1, BlockCells);
            long blockMaxX = FloorDiv(firstX + ownedMax, BlockCells);
            long blockMaxZ = FloorDiv(firstZ + ownedMax, BlockCells);
            for (long bz = blockMinZ; bz < blockMaxZ; bz++)
            {
                for (long bx = blockMinX; bx < blockMaxX; bx++)
                {
                    int x0 = (int)(bx * BlockCells - firstX);
                    int z0 = (int)(bz * BlockCells - firstZ);
                    double blockX = originX + (x0 + BlockCells / 2.0) * cellBlocks;
                    double blockZ = originZ + (z0 + BlockCells / 2.0) * cellBlocks;
                    List<(int Cell, bool Glacial)> sites = Sites(n, x0, z0, heights, outlet, receivers, area, seed, firstX, firstZ, iceNear);
                    if (sites.Count == 0)
                    {
                        continue;
                    }

                    bool glacial = sites[0].Glacial;
                    double chance = glacial ? GlacialChance : DistrictChance * Smooth((ValueNoise.Sample(seed + 1301, blockX, blockZ, DistrictWavelength) - 0.45) / 0.35);
                    if (dryness != null)
                    {
                        double dry = dryness[(z0 + BlockCells / 2) * n + x0 + BlockCells / 2];
                        chance *= (1 - dry) * (1 - dry);
                    }

                    if (ValueNoise.Hash(seed + 1302, (int)bx, (int)bz) >= chance)
                    {
                        continue;
                    }

                    double jitter = ValueNoise.Hash(seed + 1303, (int)bx, (int)bz);
                    foreach ((int site, bool iced) in sites)
                    {
                        float depth = iced
                            ? (float)(5 + 0.45 * Math.Min(iceNear[site], 24) + 4 * jitter)
                            : (float)(2.5 + 3.5 * jitter);
                        Outcome outcome = Outcome.Refused;
                        for (int attempt = 0; attempt <= Retries; attempt++)
                        {
                            outcome = TryDig(n, site, depth, gain, bowls, heights, outlet, receivers, donorStart, donors, claimed, inBasin, distance, basin, queue, ownedMin, ownedMax, lakeId++, round ? new Edge(seed, firstX, firstZ) : null);
                            if (outcome != Outcome.TooBig)
                            {
                                break;
                            }

                            depth /= 2;
                        }

                        if (outcome == Outcome.Dug)
                        {
                            dug++;
                            break;
                        }
                    }
                }
            }

            return dug;
        }

        /// <summary>
        /// The best sills for a lake in one square, best first (at most <see cref="SitesPerSquare"/>): cells on valleys
        /// draining at least <see cref="MinAreaKm2"/>, with the lake's surface at least <see cref="MinLevel"/> above sea
        /// level, where the stream runs gently (a gentle reach upstream floods a long way), the ice-age glaciers' valleys
        /// first, with a little noise so the choice is not always the biggest valley.
        /// </summary>
        private static List<(int Cell, bool Glacial)> Sites(int n, int x0, int z0, float[] heights, bool[] outlet, int[] receivers, double[] area, int seed, long firstX, long firstZ, float[] iceNear)
        {
            var scored = new List<(double Score, int Cell, bool Glacial)>();
            for (int z = z0; z < z0 + BlockCells; z++)
            {
                for (int x = x0; x < x0 + BlockCells; x++)
                {
                    int cell = z * n + x;
                    int receiver = receivers[cell];
                    if (outlet[cell] || receiver == FlowRouting.NoReceiver || area[cell] < MinAreaKm2 || heights[cell] < MinLevel)
                    {
                        continue;
                    }

                    double drop = Math.Max(0, heights[cell] - heights[receiver]);
                    double noise = 0.5 + 0.5 * ValueNoise.Hash(seed + 1304, (int)(firstX + x), (int)(firstZ + z));
                    bool iced = iceNear != null && iceNear[cell] >= GlacialIce;
                    scored.Add((noise * Math.Sqrt(area[cell]) / (0.3 + drop) * (iced ? 4 : 1), cell, iced));
                }
            }

            scored.Sort((a, b) => b.Score.CompareTo(a.Score));
            var result = new List<(int Cell, bool Glacial)>();
            for (int k = 0; k < scored.Count && result.Count < SitesPerSquare; k++)
            {
                result.Add((scored[k].Cell, scored[k].Glacial));
            }

            return result;
        }

        internal enum Outcome
        {
            Dug,
            TooBig,
            Refused,
        }

        private static Outcome TryDig(int n, int site, float depth, float gain, bool bowls, float[] heights, bool[] outlet, int[] receivers, int[] donorStart, int[] donors, bool[] claimed, int[] inBasin, int[] distance, List<int> basin, Queue<int> queue, int ownedMin, int ownedMax, int lakeId, Edge edge)
        {
            float level = heights[site];
            basin.Clear();
            queue.Clear();
            queue.Enqueue(site);
            inBasin[site] = lakeId;
            distance[site] = 0;
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                int x = cell % n;
                int z = cell / n;
                if (x < ownedMin || z < ownedMin || x >= ownedMax || z >= ownedMax || claimed[cell])
                {
                    return Outcome.Refused;
                }

                if (basin.Count >= MaxCells)
                {
                    return Outcome.TooBig;
                }

                basin.Add(cell);
                for (int k = donorStart[cell]; k < donorStart[cell + 1]; k++)
                {
                    int donor = donors[k];
                    if (!outlet[donor] && heights[donor] < level + depth && inBasin[donor] != lakeId)
                    {
                        inBasin[donor] = lakeId;
                        distance[donor] = distance[cell] + 1;
                        queue.Enqueue(donor);
                    }
                }
            }

            if (basin.Count < 4)
            {
                return Outcome.Refused;
            }

            float[] share = edge?.Shallows(n, basin, heights, level + depth, inBasin, lakeId);
            var lowered = new float[basin.Count];
            float lowest = float.MaxValue;
            for (int b = 0; b < basin.Count; b++)
            {
                int cell = basin[b];
                double ramp = Smooth((distance[cell] - 1.0) / SillRamp);
                double cut = ramp * gain * Math.Clamp(depth - (heights[cell] - level), 0, depth) * (share == null ? 1 : share[b]);
                lowered[b] = heights[cell] - (float)cut;
                lowest = Math.Min(lowest, lowered[b]);
            }

            if (bowls && lowest < MinFloor)
            {
                // Too deep for the room above the sea: keep the shallows as dug and draw the deeper depths together, so
                // the bed still falls to one deepest point instead of lying flat wherever it would reach below the floor.
                float room = level - MinFloor;
                float knee = room * BowlKnee;
                float squeeze = (room - knee) / (level - lowest - knee);
                for (int b = 0; b < basin.Count; b++)
                {
                    float below = level - lowered[b];
                    if (below > knee)
                    {
                        lowered[b] = level - (knee + (below - knee) * squeeze);
                    }
                }
            }

            int deep = 0;
            for (int b = 0; b < basin.Count; b++)
            {
                int cell = basin[b];
                lowered[b] = Math.Max(MinFloor, lowered[b]);
                if (LeaksAt(n, cell, level, heights, inBasin, lakeId))
                {
                    // Lowered only as far as just above the lake, so the shore is not a step but the water stays in.
                    lowered[b] = Math.Min(heights[cell], Math.Max(lowered[b], level + RimHeight));
                    continue;
                }

                if (lowered[b] < level - 0.75f)
                {
                    deep++;
                }
            }

            if (deep < 3)
            {
                return Outcome.Refused;
            }

            for (int b = 0; b < basin.Count; b++)
            {
                int cell = basin[b];
                claimed[cell] = true;
                if (lowered[b] != 0)
                {
                    heights[cell] = Math.Min(heights[cell], lowered[b]);
                }
            }

            return Outcome.Dug;
        }

        /// <summary>
        /// Where a basin ends on open ground. The land draining into a sill ends at divides that, on flat land, run
        /// straight along the grid's rows and diagonals; a basin dug right up to them becomes a lake with straight shores
        /// and sharp corners. So each cell is dug by how much of the land around it belongs to the basin, which rounds
        /// corners off, with noise that gives the shore its bays and headlands. Where the ground itself rises out of the
        /// basin it counts as part of it, so the shore follows the land's contours there as before.
        /// </summary>
        internal sealed class Edge
        {
            /// <summary>Least and most cells around a cell that are looked at.</summary>
            private const double LeastReach = 1.5;

            private const double MostReach = 6;

            /// <summary>That reach as a share of the radius of a round basin of the same size.</summary>
            private const double ReachShare = 0.6;

            /// <summary>Share of the surrounding land (1/2 on a straight edge) at which digging starts, and the span to the full depth.</summary>
            private const double StartShare = 0.5;

            private const double ShareSpan = 0.45;

            /// <summary>How far the noise moves that share up and down together.</summary>
            private const double Wander = 0.9;

            /// <summary>Wavelengths of that noise, in cells: bays and headlands, and smaller turns on them.</summary>
            private const double BayCells = 9;

            private const double TurnCells = 4;

            private readonly int seed;
            private readonly long firstX;
            private readonly long firstZ;

            /// <param name="seed">World seed.</param>
            /// <param name="firstX">World cell x of the grid's first cell, so the noise is the same whichever tile asks.</param>
            /// <param name="firstZ">World cell z of the grid's first cell.</param>
            public Edge(int seed, long firstX, long firstZ)
            {
                this.seed = seed;
                this.firstX = firstX;
                this.firstZ = firstZ;
            }

            /// <summary>Share of the full depth each cell of a basin is dug to.</summary>
            /// <param name="rim">Height from which ground outside the basin holds its shore by itself.</param>
            public float[] Shallows(int n, List<int> basin, float[] heights, float rim, int[] inBasin, int id)
            {
                double reach = Math.Clamp(ReachShare * Math.Sqrt(basin.Count / Math.PI), LeastReach, MostReach);
                int cells = (int)Math.Ceiling(reach);
                var share = new float[basin.Count];
                for (int b = 0; b < basin.Count; b++)
                {
                    int x = basin[b] % n;
                    int z = basin[b] / n;
                    double held = 0;
                    double total = 0;
                    for (int dz = -cells; dz <= cells; dz++)
                    {
                        for (int dx = -cells; dx <= cells; dx++)
                        {
                            double weight = 1 - (dx * dx + dz * dz) / ((reach + 0.5) * (reach + 0.5));
                            if (weight <= 0 || x + dx < 0 || z + dz < 0 || x + dx >= n || z + dz >= n)
                            {
                                continue;
                            }

                            int near = (z + dz) * n + x + dx;
                            total += weight;
                            held += inBasin[near] == id || heights[near] >= rim ? weight : 0;
                        }
                    }

                    double noise = 0.65 * ValueNoise.Sample(seed + 1305, firstX + x, firstZ + z, BayCells) + 0.35 * ValueNoise.Sample(seed + 1306, firstX + x, firstZ + z, TurnCells);
                    double open = 1 - held / total;

                    // Well inside the basin, or between banks that hold the water, the noise has no say.
                    share[b] = (float)Smooth((held / total + Wander * (noise - 0.5) * Math.Min(1, 4 * open) - StartShare) / ShareSpan);
                }

                return share;
            }
        }

        /// <summary>
        /// Shapes every lake on a grid as a bowl: each lake's bed may lie no lower than a parabola falling from its shore to
        /// its middle (the cell farthest from the shore), where it reaches <see cref="MinFloor"/>; ground already above
        /// that stays. Lakes whose ground the land's settling left flat (it is held at sea level where erosion would cut
        /// lower) then slope down to one deepest point, as a real lake bed does, instead of lying flat 20 to 30 blocks
        /// under the surface. Every lake cell stays at least <see cref="BowlShoreDepth"/> under the surface, so the shores
        /// do not move, and no ground rises above the water, so the lakes' levels and outlets stay as they were.
        /// </summary>
        /// <param name="n">Cells per side.</param>
        /// <param name="heights">Heights in simulated blocks above sea level; raised where a lake's bed lies below its bowl.</param>
        /// <param name="filled">Water levels (each cell's ground or the level of the lake over it).</param>
        /// <param name="lakeDepth">Least depth of water that makes a cell a lake.</param>
        /// <returns>Number of cells raised.</returns>
        public static int Bowl(int n, float[] heights, float[] filled, double lakeDepth)
        {
            int count = n * n;
            var distance = new float[count];
            var lake = new bool[count];
            for (int i = 0; i < count; i++)
            {
                lake[i] = filled[i] > heights[i] + lakeDepth;
                distance[i] = lake[i] ? float.MaxValue : 0;
            }

            // Distance from the shore in cells (a two-pass chamfer); the grid's edge is not a shore.
            const float Side = 1f;
            const float Diagonal = 1.4142135f;
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    if (!lake[i])
                    {
                        continue;
                    }

                    float d = distance[i];
                    if (x > 0)
                    {
                        d = Math.Min(d, distance[i - 1] + Side);
                    }

                    if (z > 0)
                    {
                        d = Math.Min(d, distance[i - n] + Side);
                    }

                    if (x > 0 && z > 0)
                    {
                        d = Math.Min(d, distance[i - n - 1] + Diagonal);
                    }

                    if (x < n - 1 && z > 0)
                    {
                        d = Math.Min(d, distance[i - n + 1] + Diagonal);
                    }

                    distance[i] = d;
                }
            }

            for (int z = n - 1; z >= 0; z--)
            {
                for (int x = n - 1; x >= 0; x--)
                {
                    int i = z * n + x;
                    if (!lake[i])
                    {
                        continue;
                    }

                    float d = distance[i];
                    if (x < n - 1)
                    {
                        d = Math.Min(d, distance[i + 1] + Side);
                    }

                    if (z < n - 1)
                    {
                        d = Math.Min(d, distance[i + n] + Side);
                    }

                    if (x < n - 1 && z < n - 1)
                    {
                        d = Math.Min(d, distance[i + n + 1] + Diagonal);
                    }

                    if (x > 0 && z < n - 1)
                    {
                        d = Math.Min(d, distance[i + n - 1] + Diagonal);
                    }

                    distance[i] = d;
                }
            }

            // Each lake (cells joined side by side at one level) and the farthest any of its cells lies from the shore.
            var lakeOf = new int[count];
            Array.Fill(lakeOf, -1);
            var farthest = new List<float>();
            var queue = new Queue<int>();
            for (int start = 0; start < count; start++)
            {
                if (!lake[start] || lakeOf[start] >= 0)
                {
                    continue;
                }

                int id = farthest.Count;
                float most = 0;
                lakeOf[start] = id;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue();
                    most = Math.Max(most, distance[i] == float.MaxValue ? 0 : distance[i]);
                    int x = i % n;
                    int z = i / n;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
                        int nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= n || nz >= n)
                        {
                            continue;
                        }

                        int j = nz * n + nx;
                        if (lake[j] && lakeOf[j] < 0 && Math.Abs(filled[j] - filled[i]) < SameLevel)
                        {
                            lakeOf[j] = id;
                            queue.Enqueue(j);
                        }
                    }
                }

                farthest.Add(most);
            }

            int raised = 0;
            float shoreDepth = (float)lakeDepth + BowlShoreDepth;
            for (int i = 0; i < count; i++)
            {
                if (!lake[i] || distance[i] == float.MaxValue)
                {
                    continue;
                }

                float level = filled[i];
                float room = level - MinFloor;
                double t = Math.Min(1, distance[i] / Math.Max(1f, farthest[lakeOf[i]]));
                float bed = level - Math.Max(shoreDepth, room * (float)(t * (2 - t)));
                if (bed > heights[i] && bed < level - (float)lakeDepth)
                {
                    heights[i] = bed;
                    raised++;
                }
            }

            return raised;
        }

        /// <summary>
        /// Fills the flats around lakes up to the lakes' level, in place, and returns how many cells it raised. Ground a
        /// little under a lake's level, but too shallow to count as lake, stayed as dry land lying lower than the water
        /// beside it, so the water ended along the grid's lines and left square patches of land. Silted up to the water's
        /// level, that ground slopes up out of the lake and the shore runs where it meets the water. The levels and the
        /// outlets stay as they were.
        /// </summary>
        /// <param name="n">Cells per side.</param>
        /// <param name="heights">Heights in simulated blocks; raised on the flats that join a lake.</param>
        /// <param name="filled">Water levels (each cell's ground or the level of the water over it).</param>
        /// <param name="lakeDepth">Least depth of water that makes a cell a lake.</param>
        public static int FillFlats(int n, float[] heights, float[] filled, double lakeDepth)
        {
            var queue = new Queue<int>();
            for (int i = 0; i < heights.Length; i++)
            {
                if (filled[i] > heights[i] + lakeDepth)
                {
                    queue.Enqueue(i);
                }
            }

            int raised = 0;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % n;
                int z = i / n;
                for (int nz = Math.Max(0, z - 1); nz <= Math.Min(n - 1, z + 1); nz++)
                {
                    for (int nx = Math.Max(0, x - 1); nx <= Math.Min(n - 1, x + 1); nx++)
                    {
                        int j = nz * n + nx;
                        if (filled[j] > heights[j] && filled[j] <= heights[j] + lakeDepth && Math.Abs(filled[j] - filled[i]) < SameLevel)
                        {
                            heights[j] = filled[j];
                            raised++;
                            queue.Enqueue(j);
                        }
                    }
                }
            }

            return raised;
        }

        /// <summary>Each cell's donors (the cells draining into it), as one list with an offset per cell: cell c's are donors[start[c]] to donors[start[c + 1] - 1].</summary>
        internal static (int[] Start, int[] Donors) Donors(int count, int[] receivers)
        {
            var donorStart = new int[count + 1];
            for (int i = 0; i < count; i++)
            {
                if (receivers[i] != FlowRouting.NoReceiver)
                {
                    donorStart[receivers[i] + 1]++;
                }
            }

            for (int i = 0; i < count; i++)
            {
                donorStart[i + 1] += donorStart[i];
            }

            var donors = new int[donorStart[count]];
            var fillAt = (int[])donorStart.Clone();
            for (int i = 0; i < count; i++)
            {
                if (receivers[i] != FlowRouting.NoReceiver)
                {
                    donors[fillAt[receivers[i]]++] = i;
                }
            }

            return (donorStart, donors);
        }

        /// <summary>Whether a basin cell touches ground outside the basin lower than the lake's level, where the water would run out around the sill.</summary>
        internal static bool LeaksAt(int n, int cell, float level, float[] heights, int[] inBasin, int lakeId)
        {
            int x = cell % n;
            int z = cell / n;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    int nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= n || nz >= n)
                    {
                        continue;
                    }

                    int k = nz * n + nx;
                    if (inBasin[k] != lakeId && heights[k] < level)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        internal static long FloorDiv(long a, long b)
        {
            return a >= 0 ? a / b : (a - b + 1) / b;
        }
    }
}
