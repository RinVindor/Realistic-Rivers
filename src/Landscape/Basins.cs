using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Closed (endorheic) basins of dry land on a simulated tile. Where little rain falls, a basin's streams bring in
    /// less water than its floor loses to evaporation, so the water never rises to the basin's rim and never flows out:
    /// the rivers end inside. What stands on the floor depends on the balance of what flows in against what evaporates.
    /// Fed well enough, a salty terminal lake stands in the middle of a flat floor, its surface below the rim (as the
    /// Great Salt Lake or the Dead Sea do); in drier land the water dries up between rare floods and leaves a dead-flat
    /// playa of clay and salt (as on the Bonneville Salt Flats or Racetrack Playa). The basins are dug into the valleys
    /// behind a sill, as <see cref="Lakes"/> digs its basins, and their floors are filled flat with the fine sediment
    /// the floods bring.
    /// </summary>
    /// <remarks>
    /// A closed lake's area settles where evaporation from it balances inflow (the lake-area / catchment-area ratio
    /// following the aridity: Mason et al. (1994), "The response of lake levels and areas to climatic change", Climatic
    /// Change 27, 161-197); playas and salt lakes on the floors of dry closed basins: Shaw and Thomas (1997), "Pans,
    /// playas and salt lakes", in Thomas (ed.), Arid Zone Geomorphology, 2nd ed., ch. 13; basin-and-range closed basins:
    /// the Great Basin of the western United States. Depths, sizes and shares are tuned for game use, not taken from the
    /// sources.
    /// </remarks>
    public static class Basins
    {
        /// <summary>What part of a closed basin a cell is (stored per cell as a number).</summary>
        public enum Part
        {
            None = 0,

            /// <summary>Inside a closed basin, on the ground sloping down to its floor.</summary>
            Slope = 1,

            /// <summary>On the flat dry floor: a playa (and the salt flat around a salt lake).</summary>
            Playa = 2,

            /// <summary>Under a salt lake.</summary>
            Lake = 3,
        }

        /// <summary>Cells per side of the squares that each hold at most one closed basin: 3 km at 64-block cells.</summary>
        public const int BlockCells = 48;

        /// <summary>Dryness from which basins close (see <see cref="Aridity"/>).</summary>
        public const double MinDryness = 0.45;

        /// <summary>Chance that a square on fully dry land holds a closed basin.</summary>
        public const double Chance = 0.8;

        /// <summary>Drainage area, in km², a valley needs at the sill for a basin behind it.</summary>
        public const double MinAreaKm2 = 2;

        /// <summary>Shallowest and deepest a basin is dug below its sill, in simulated blocks.</summary>
        public const float MinDepth = 3.5f;

        /// <summary>Deepest a basin is dug below its sill, in simulated blocks.</summary>
        public const float MaxDepth = 8;

        /// <summary>Most cells one basin takes (about 37 km² at 64-block cells).</summary>
        public const int MaxCells = 9000;

        /// <summary>Fewest cells a basin needs, and fewest of them on its flat floor.</summary>
        public const int MinCells = 40;

        /// <summary>Fewest flat floor cells.</summary>
        public const int MinFloorCells = 12;

        /// <summary>Share of the basin's depth, below the sill, at which its floor is filled flat.</summary>
        public const float FloorShare = 0.55f;

        /// <summary>
        /// Area of salt lake, as a share of its catchment's runoff-weighted area (see <see cref="Aridity.RunoffShare"/>),
        /// on land just dry enough for basins to close; the share falls with the square of the remaining moisture.
        /// </summary>
        public const double BalanceShare = 0.35;

        /// <summary>Fewest cells of water that make a salt lake; less leaves a dry playa.</summary>
        public const int MinLakeCells = 10;

        /// <summary>How far a salt lake's floor dips below the flat floor at its middle, in simulated blocks.</summary>
        public const float LakeDish = 2.2f;

        /// <summary>How far a playa dips at its middle, in simulated blocks (barely: it is flat to the eye).</summary>
        public const float PlayaDish = 0.3f;

        /// <summary>Lowest floor, in simulated blocks above sea level.</summary>
        public const float MinFloor = 1f;

        /// <summary>Depth of water, in simulated blocks, from which a cell holds the lake (as <see cref="LandscapeWorld.LakeDepth"/>).</summary>
        public const float LakeDepth = 0.75f;

        /// <summary>Height, in simulated blocks, that ground beside lower land outside a basin keeps over its sill.</summary>
        private const float RimHeight = 0.3f;

        /// <summary>Cells along the valley over which a basin deepens from its sill.</summary>
        private const int SillRamp = 4;

        /// <summary>Most closed basins in one tile.</summary>
        private const int SitesPerSquare = 3;

        /// <summary>
        /// Digs closed basins into a tile's heights, in place, only where every cell of a basin lies inside
        /// <paramref name="ownedMin"/> to <paramref name="ownedMax"/> along both axes, so each basin is whole in one tile.
        /// </summary>
        /// <param name="n">Cells per side.</param>
        /// <param name="originX">Block x of cell 0.</param>
        /// <param name="originZ">Block z of cell 0.</param>
        /// <param name="cellBlocks">Side of a cell, in blocks.</param>
        /// <param name="heights">Heights in simulated blocks above sea level; lowered (and floors filled flat) where basins are dug.</param>
        /// <param name="outlet">Cells water leaves by (the sea, fjords, pinned edges); never dug.</param>
        /// <param name="dryness">How dry the land is at each cell, 0 to 1.</param>
        /// <param name="runoff">Share of the rain that reaches the streams at each cell.</param>
        /// <param name="seed">World seed.</param>
        /// <param name="ownedMin">First owned cell along each axis.</param>
        /// <param name="ownedMax">End of the owned cells along each axis.</param>
        /// <param name="levels">
        /// The salt lake's surface over each cell of a basin that holds one (negative infinity elsewhere, and in basins
        /// with a dry playa): the water stands there, below the basin's sill.
        /// </param>
        /// <param name="floors">The level of the flat floor of the basin each cell lies in, in simulated blocks (0 outside basins).</param>
        /// <param name="keepClear">Cells no basin may reach (beside scarps, see <see cref="Scarps.Raise"/>), or null for none.</param>
        /// <param name="round">Basins shallow out towards open edges, as lakes do (see <see cref="Lakes.Edge"/>).</param>
        /// <returns>The <see cref="Part"/> of a closed basin each cell is, as a number (0 outside basins).</returns>
        public static float[] Close(int n, double originX, double originZ, int cellBlocks, float[] heights, bool[] outlet, float[] dryness, float[] runoff, int seed, int ownedMin, int ownedMax, out float[] levels, out float[] floors, bool[] keepClear = null, bool round = false)
        {
            int count = n * n;
            var parts = new float[count];
            levels = new float[count];
            floors = new float[count];
            Array.Fill(levels, float.NegativeInfinity);
            FlowRouting.Route(n, n, heights, outlet, false, null, out float[] filled, out int[] receivers, out int[] order);
            double cellKm2 = (double)cellBlocks * cellBlocks / 1e6;
            var own = new double[count];
            var wet = new double[count];
            for (int i = 0; i < count; i++)
            {
                own[i] = cellKm2;
                wet[i] = cellKm2 * runoff[i];
            }

            double[] area = FlowRouting.Accumulate(receivers, order, own);
            double[] wetArea = FlowRouting.Accumulate(receivers, order, wet);
            (int[] donorStart, int[] donors) = Lakes.Donors(count, receivers);

            // Lakes already dug (and any hollow the land kept) are left as they are.
            var taken = new bool[count];
            for (int i = 0; i < count; i++)
            {
                taken[i] = outlet[i] || (keepClear != null && keepClear[i]) || filled[i] > heights[i] + LakeDepth;
            }

            long firstX = (long)Math.Round(originX / cellBlocks);
            long firstZ = (long)Math.Round(originZ / cellBlocks);
            var inBasin = new int[count];
            Array.Fill(inBasin, -1);
            var distance = new int[count];
            var basin = new List<int>();
            var queue = new Queue<int>();
            int basinId = 0;
            long blockMinX = Lakes.FloorDiv(firstX + ownedMin + BlockCells - 1, BlockCells);
            long blockMinZ = Lakes.FloorDiv(firstZ + ownedMin + BlockCells - 1, BlockCells);
            long blockMaxX = Lakes.FloorDiv(firstX + ownedMax, BlockCells);
            long blockMaxZ = Lakes.FloorDiv(firstZ + ownedMax, BlockCells);
            for (long bz = blockMinZ; bz < blockMaxZ; bz++)
            {
                for (long bx = blockMinX; bx < blockMaxX; bx++)
                {
                    int x0 = (int)(bx * BlockCells - firstX);
                    int z0 = (int)(bz * BlockCells - firstZ);
                    double dry = dryness[(z0 + BlockCells / 2) * n + x0 + BlockCells / 2];
                    if (dry < MinDryness)
                    {
                        continue;
                    }

                    double chance = Chance * Smooth((dry - MinDryness) / 0.25);
                    if (ValueNoise.Hash(seed + 1601, (int)bx, (int)bz) >= chance)
                    {
                        continue;
                    }

                    double jitter = ValueNoise.Hash(seed + 1603, (int)bx, (int)bz);
                    foreach (int site in Sites(n, x0, z0, heights, taken, receivers, area, dryness, seed, firstX, firstZ))
                    {
                        float depth = (float)(MinDepth + (MaxDepth - MinDepth) * jitter);
                        bool done = false;
                        for (int attempt = 0; attempt < 3 && !done; attempt++)
                        {
                            Lakes.Outcome outcome = TryClose(n, site, depth, cellKm2, heights, taken, receivers, donorStart, donors, inBasin, distance, basin, queue, ownedMin, ownedMax, basinId++, wetArea[site], dryness[site], parts, levels, floors, round ? new Lakes.Edge(seed, firstX, firstZ) : null);
                            done = outcome == Lakes.Outcome.Dug;
                            if (outcome != Lakes.Outcome.TooBig)
                            {
                                break;
                            }

                            depth /= 2;
                            if (depth < 2)
                            {
                                break;
                            }
                        }

                        if (done)
                        {
                            break;
                        }
                    }
                }
            }

            return parts;
        }

        /// <summary>The best sills for a basin in one square, best first: gentle valleys draining at least <see cref="MinAreaKm2"/>.</summary>
        private static List<int> Sites(int n, int x0, int z0, float[] heights, bool[] taken, int[] receivers, double[] area, float[] dryness, int seed, long firstX, long firstZ)
        {
            var scored = new List<(double Score, int Cell)>();
            for (int z = z0; z < z0 + BlockCells; z++)
            {
                for (int x = x0; x < x0 + BlockCells; x++)
                {
                    int cell = z * n + x;
                    int receiver = receivers[cell];
                    if (taken[cell] || receiver == FlowRouting.NoReceiver || area[cell] < MinAreaKm2 || heights[cell] < MinFloor + MinDepth || dryness[cell] < MinDryness)
                    {
                        continue;
                    }

                    double drop = Math.Max(0, heights[cell] - heights[receiver]);
                    double noise = 0.5 + 0.5 * ValueNoise.Hash(seed + 1605, (int)(firstX + x), (int)(firstZ + z));
                    scored.Add((noise * Math.Sqrt(area[cell]) / (0.3 + drop), cell));
                }
            }

            scored.Sort((a, b) => b.Score.CompareTo(a.Score));
            var result = new List<int>();
            for (int k = 0; k < scored.Count && result.Count < SitesPerSquare; k++)
            {
                result.Add(scored[k].Cell);
            }

            return result;
        }

        private static Lakes.Outcome TryClose(int n, int site, float depth, double cellKm2, float[] heights, bool[] taken, int[] receivers, int[] donorStart, int[] donors, int[] inBasin, int[] distance, List<int> basin, Queue<int> queue, int ownedMin, int ownedMax, int id, double inflowKm2, double dryness, float[] parts, float[] levels, float[] floors, Lakes.Edge edge)
        {
            float level = heights[site];
            basin.Clear();
            queue.Clear();
            queue.Enqueue(site);
            inBasin[site] = id;
            distance[site] = 0;
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                int x = cell % n;
                int z = cell / n;
                if (x < ownedMin || z < ownedMin || x >= ownedMax || z >= ownedMax || parts[cell] != 0)
                {
                    return Lakes.Outcome.Refused;
                }

                if (basin.Count >= MaxCells)
                {
                    return Lakes.Outcome.TooBig;
                }

                basin.Add(cell);
                for (int k = donorStart[cell]; k < donorStart[cell + 1]; k++)
                {
                    int donor = donors[k];
                    if (!taken[donor] && heights[donor] < level + depth && inBasin[donor] != id)
                    {
                        inBasin[donor] = id;
                        distance[donor] = distance[cell] + 1;
                        queue.Enqueue(donor);
                    }
                }
            }

            if (basin.Count < MinCells)
            {
                return Lakes.Outcome.Refused;
            }

            // Dug as a lake basin is, deepest along the valley's lowest ground, then the floor filled flat.
            float floorLevel = Math.Max(MinFloor, level - FloorShare * depth);
            if (floorLevel > level - 1)
            {
                return Lakes.Outcome.Refused;
            }

            var lowered = new float[basin.Count];
            var floor = new bool[basin.Count];
            float[] share = edge?.Shallows(n, basin, heights, level + depth, inBasin, id);
            int floorCells = 0;
            for (int b = 0; b < basin.Count; b++)
            {
                int cell = basin[b];
                double ramp = Smooth((distance[cell] - 1.0) / SillRamp);
                double cut = ramp * Math.Clamp(depth - (heights[cell] - level), 0, depth) * (share == null ? 1 : share[b]);
                lowered[b] = heights[cell] - (float)cut;
                if (Lakes.LeaksAt(n, cell, level, heights, inBasin, id))
                {
                    lowered[b] = Math.Min(heights[cell], Math.Max(lowered[b], level + RimHeight));
                    continue;
                }

                if (lowered[b] <= floorLevel)
                {
                    lowered[b] = floorLevel;
                    floor[b] = true;
                    floorCells++;
                }
            }

            if (floorCells < MinFloorCells)
            {
                return Lakes.Outcome.Refused;
            }

            // Inflow against evaporation: the lake's area where they balance. A basin that would fill to its sill is not
            // closed; it is left to the ordinary lakes.
            double wetness = Math.Clamp((1 - dryness) / (1 - MinDryness), 0, 1);
            double lakeKm2 = inflowKm2 * BalanceShare * wetness * wetness;
            int lakeCells = (int)(lakeKm2 / cellKm2);
            if (lakeCells >= 0.8 * basin.Count)
            {
                return Lakes.Outcome.Refused;
            }

            bool lake = lakeCells >= MinLakeCells;

            // The floor dips a little towards its middle (the cell farthest from its edge): a salt lake's bed a few
            // blocks, a playa's barely.
            float[] fromEdge = EdgeDistance(n, basin, floor, inBasin, id);
            float farthest = 1;
            for (int b = 0; b < basin.Count; b++)
            {
                farthest = Math.Max(farthest, fromEdge[b]);
            }

            float dish = lake ? LakeDish : PlayaDish;
            var floorHeights = new List<float>();
            for (int b = 0; b < basin.Count; b++)
            {
                if (floor[b])
                {
                    double t = Math.Min(1, fromEdge[b] / farthest);
                    lowered[b] = Math.Max(MinFloor - 0.5f, floorLevel - dish * (float)(t * (2 - t)));
                    floorHeights.Add(lowered[b]);
                }
            }

            float water = float.NegativeInfinity;
            if (lake)
            {
                floorHeights.Sort();
                int k = Math.Min(lakeCells, floorHeights.Count) - 1;
                water = Math.Min(floorHeights[k] + LakeDepth + 0.01f, level - 2 * RimHeight);
                if (water < floorLevel - dish + LakeDepth)
                {
                    water = float.NegativeInfinity;
                }
            }

            for (int b = 0; b < basin.Count; b++)
            {
                int cell = basin[b];
                heights[cell] = floor[b] ? lowered[b] : Math.Min(heights[cell], lowered[b]);
                taken[cell] = true;
                bool wetHere = water > heights[cell] + LakeDepth;
                parts[cell] = (float)(wetHere ? Part.Lake : floor[b] ? Part.Playa : Part.Slope);
                levels[cell] = water;
                floors[cell] = floorLevel;
            }

            return Lakes.Outcome.Dug;
        }

        /// <summary>Steps, in cells, from each floor cell of a basin to the nearest cell off its floor (0 off the floor).</summary>
        private static float[] EdgeDistance(int n, List<int> basin, bool[] floor, int[] inBasin, int id)
        {
            var index = new Dictionary<int, int>(basin.Count);
            for (int b = 0; b < basin.Count; b++)
            {
                index[basin[b]] = b;
            }

            var result = new float[basin.Count];
            var queue = new Queue<int>();
            for (int b = 0; b < basin.Count; b++)
            {
                result[b] = floor[b] ? float.MaxValue : 0;
                if (!floor[b])
                {
                    queue.Enqueue(b);
                }
            }

            // Floor cells next to ground outside the basin are at its edge too.
            for (int b = 0; b < basin.Count; b++)
            {
                if (!floor[b])
                {
                    continue;
                }

                int x = basin[b] % n;
                int z = basin[b] / n;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
                    int nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= n || nz >= n || inBasin[nz * n + nx] != id)
                    {
                        result[b] = 1;
                        queue.Enqueue(b);
                        break;
                    }
                }
            }

            while (queue.Count > 0)
            {
                int b = queue.Dequeue();
                int x = basin[b] % n;
                int z = basin[b] / n;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
                    int nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= n || nz >= n)
                    {
                        continue;
                    }

                    if (index.TryGetValue(nz * n + nx, out int other) && result[other] > result[b] + 1)
                    {
                        result[other] = result[b] + 1;
                        queue.Enqueue(other);
                    }
                }
            }

            return result;
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
