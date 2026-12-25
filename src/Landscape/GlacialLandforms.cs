using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// The smaller landforms the ice-age glaciers left on a simulated tile, on top of the U-shaped troughs and fjords
    /// <see cref="LandscapeSimulation.IceLine"/> carves: cirques at the heads of glaciers, hanging valleys where side
    /// valleys meet a deeper trough, and moraines along the ice's edge where it melted away.
    /// <list type="bullet">
    /// <item>A cirque is the armchair-shaped hollow a glacier digs where it begins: a steep, curved headwall under the
    /// ridges and a floor dug below the rock lip at its mouth, which holds a small lake (a tarn) once the ice is gone.
    /// Neighbouring cirques leave sharp ridges between them.</item>
    /// <item>A main glacier is far thicker than the side glaciers and streams joining it, and cuts its bed deeper. Their
    /// ice surfaces met level, so their beds did not: once the ice melted, the side valleys were left hanging above the
    /// trough's floor and their streams fall into it as waterfalls.</item>
    /// <item>A glacier pushes and drops the rock it carries at its edges. Where it ended (in the melting zone, below the
    /// snow line) that left a ridge of rubble across the valley floor (a terminal moraine), often damming a lake behind
    /// it, and ridges along the valley sides where the ice's edge stood (lateral moraines).</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// Cirques: Evans (2006), "Glacial cirques", in Encyclopedia of Quaternary Science; Barr and Spagnolo (2015),
    /// "Glacial cirques as palaeoenvironmental indicators", Earth-Science Reviews 151, 48-78 (most are 0.5 to 1.5 km
    /// across, floors overdeepened behind a lip). Hanging valleys from the thicker main glacier's deeper erosion:
    /// MacGregor et al. (2000), Geology 28(11), 1031-1034; Amundson and Iverson (2006), JGR 111, F01020 (steps grow
    /// with the difference in ice flux). Moraines: Benn and Evans, "Glaciers and Glaciation", 2nd ed. (2010), ch. 11.
    /// Sizes and chances are tuned on offline previews, not taken from the sources.
    /// </remarks>
    public static class GlacialLandforms
    {
        /// <summary>What a tile corner is part of, as kept in the tile's form layer.</summary>
        public enum Form
        {
            None = 0,
            Cirque = 1,
            HangingValley = 2,
            Moraine = 3,
        }

        /// <summary>Radius of a cirque, in blocks: most real cirques are 0.5 to 1.5 km across.</summary>
        public const double CirqueRadius = 420;

        /// <summary>Least and most depth, in simulated blocks, of a cirque's floor below its lip (the tarn's depth).</summary>
        public const double TarnDepthMin = 1;

        /// <summary>Greatest depth of a tarn below its lip, in simulated blocks.</summary>
        public const double TarnDepthMax = 2.5;

        /// <summary>
        /// Deepest a cirque is dug into the ground, in simulated blocks: high up the land is stretched taller (see
        /// <see cref="Relief"/>), so a few simulated blocks are tens of blocks in the world there.
        /// </summary>
        public const double MaxCirqueCut = 7;

        /// <summary>Chance that a glacier's head has a cirque.</summary>
        public const double CirqueChance = 0.85;

        /// <summary>Cells upstream from a glacier's head to the middle of its cirque.</summary>
        public const int CirqueBack = 2;

        /// <summary>A side valley hangs only where it carries at most this share of the ice of the trough it joins.</summary>
        public const double SideShare = 0.4;

        /// <summary>Share of the difference in ice thickness between trough and side valley that the side valley's floor is left above the trough's.</summary>
        public const double HangShare = 0.55;

        /// <summary>Highest step, in simulated blocks, a hanging valley is left above the trough.</summary>
        public const double MaxHang = 6;

        /// <summary>Lowest step, in simulated blocks, worth making.</summary>
        public const double MinHang = 1.5;

        /// <summary>Drainage area, in km², a side stream without its own glacier needs to be left hanging.</summary>
        public const double SideStreamKm2 = 0.3;

        /// <summary>Least fall of a hanging valley's floor towards its lip, in simulated blocks per block.</summary>
        public const double HangGrade = 0.006;

        /// <summary>Most cells a hanging valley's raised floor may take.</summary>
        public const int MaxHangCells = 1500;

        /// <summary>
        /// With <c>confined</c> hanging valleys, how far a raised floor may stand above ground beside it that it does not
        /// drain to, in simulated blocks: more, and its edge would show as a wall.
        /// </summary>
        public const double MaxRimStep = 0.75;

        /// <summary>With <c>confined</c> hanging valleys, cells from the lip within which the floor may drop off to the trough.</summary>
        public const int LipCells = 3;

        /// <summary>Ice thickness, in blocks, from which a cell counts as under the glacier for its moraines.</summary>
        public const float MoraineIce = 2;

        /// <summary>Height of a moraine, in simulated blocks, as a share of the thickest ice beside it.</summary>
        public const double MoraineShare = 0.25;

        /// <summary>Least and most height of a moraine ridge, in simulated blocks.</summary>
        public const double MoraineMin = 1.2;

        /// <summary>Greatest height of a moraine ridge, in simulated blocks.</summary>
        public const double MoraineMax = 4.5;

        /// <summary>Wavelength, in blocks, of the noise that breaks moraine ridges into stretches with gaps.</summary>
        public const double MoraineBreaks = 900;

        /// <summary>
        /// Shapes cirques, hanging valleys and moraines into a tile's settled heights, in place, and returns the form each
        /// corner became part of (as <see cref="Form"/> values). Only cells from <paramref name="ownedMin"/> to
        /// <paramref name="ownedMax"/> along both axes change (the part of the tile no neighbour blends into), so every
        /// landform, and any lake it holds, is whole in one tile.
        /// </summary>
        /// <param name="n">Cells per side.</param>
        /// <param name="originX">Block x of cell 0.</param>
        /// <param name="originZ">Block z of cell 0.</param>
        /// <param name="cellBlocks">Side of a cell, in blocks.</param>
        /// <param name="heights">Heights in simulated blocks above sea level.</param>
        /// <param name="outlet">Cells water leaves by (the sea, fjords, pinned edges); never changed.</param>
        /// <param name="iceLine">The ice age's equilibrium line at each cell (see <see cref="LandscapeSimulation.IceLine"/>).</param>
        /// <param name="ice">Thickness of the ice-age ice over each cell, in blocks (see <see cref="LandscapeSimulation.Ice"/>).</param>
        /// <param name="seed">World seed.</param>
        /// <param name="keepClear">Cells no landform may reach (beside scarps, see <see cref="Scarps.Raise"/>), or null for none.</param>
        /// <param name="confined">
        /// Side valleys hang only as high as the ridges around them stand, so their raised floors stay inside the valley.
        /// False gives the land of worlds made before 0.9.49, where on gentle land whole small basins were raised above
        /// the ground around them into plateaus with straight edges.
        /// </param>
        public static float[] Shape(int n, double originX, double originZ, int cellBlocks, float[] heights, bool[] outlet, float[] iceLine, float[] ice, int seed, int ownedMin, int ownedMax, bool[] keepClear = null, bool confined = false)
        {
            int count = n * n;
            var forms = new float[count];
            if (iceLine == null || ice == null)
            {
                return forms;
            }

            long firstX = (long)Math.Round(originX / cellBlocks);
            long firstZ = (long)Math.Round(originZ / cellBlocks);
            bool Owned(int cell)
            {
                int x = cell % n;
                int z = cell / n;
                return x >= ownedMin && z >= ownedMin && x < ownedMax && z < ownedMax && (keepClear == null || !keepClear[cell]);
            }

            double Hash(int salt, int cell) => ValueNoise.Hash(seed + salt, (int)(firstX + cell % n), (int)(firstZ + cell / n));

            Routing routing = Route(n, cellBlocks, heights, outlet, iceLine);
            HangValleys(n, cellBlocks, heights, outlet, routing, forms, Owned, Hash, confined);

            routing = Route(n, cellBlocks, heights, outlet, iceLine);
            DigCirques(n, cellBlocks, heights, outlet, routing, forms, Owned, Hash);

            routing = Route(n, cellBlocks, heights, outlet, iceLine);
            LayMoraines(n, originX, originZ, cellBlocks, heights, outlet, iceLine, ice, routing, forms, Owned, seed);
            return forms;
        }

        /// <summary>Water routes on the tile's heights, each cell's donors, drainage area and the ice flux (as the simulation routes it).</summary>
        private sealed class Routing
        {
            public int[] Receivers;
            public int[] Order;
            public int[] DonorStart;
            public int[] Donors;
            public double[] AreaKm2;
            public float[] IceFlux;
        }

        private static Routing Route(int n, int cellBlocks, float[] heights, bool[] outlet, float[] iceLine)
        {
            int count = n * n;
            FlowRouting.Route(n, n, heights, outlet, false, null, out _, out int[] receivers, out int[] order);
            double cellKm2 = (double)cellBlocks * cellBlocks / 1e6;
            var own = new double[count];
            Array.Fill(own, cellKm2);
            double[] area = FlowRouting.Accumulate(receivers, order, own);

            // Ice routed down the valleys as the simulation routes it: gained above the equilibrium line, lost below.
            var flux = new float[count];
            for (int k = count - 1; k >= 0; k--)
            {
                int cell = order[k];
                if (outlet[cell])
                {
                    flux[cell] = 0;
                    continue;
                }

                double balance = Math.Clamp((heights[cell] - iceLine[cell]) / LandscapeSimulation.BalanceRange, -LandscapeSimulation.MostMelt, LandscapeSimulation.MostGain);
                float ice = (float)Math.Max(0, flux[cell] + balance * cellKm2);
                flux[cell] = ice;
                int receiver = receivers[cell];
                if (ice > 0 && receiver != FlowRouting.NoReceiver && !outlet[receiver])
                {
                    flux[receiver] += ice;
                }
            }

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
            var at = (int[])donorStart.Clone();
            for (int i = 0; i < count; i++)
            {
                if (receivers[i] != FlowRouting.NoReceiver)
                {
                    donors[at[receivers[i]]++] = i;
                }
            }

            return new Routing { Receivers = receivers, Order = order, DonorStart = donorStart, Donors = donors, AreaKm2 = area, IceFlux = flux };
        }

        private static double Thickness(double flux)
        {
            return flux <= 0 ? 0 : LandscapeSimulation.IceThickness * Math.Pow(flux, LandscapeSimulation.ThicknessExponent);
        }

        private static double Distance(int n, int a, int b)
        {
            int dx = a % n - b % n;
            int dz = a / n - b / n;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// Leaves side valleys hanging above the glacial troughs they join: each side valley's floor is raised to stand
        /// a step above the trough at the mouth, falling gently from upstream to that lip, and the ground draining into
        /// it is raised with it wherever it lay lower, so no hollow is left behind the lip. With <paramref name="confined"/>
        /// the step is lowered until the raised floor stays inside the ridges around the valley, and a valley whose ridges
        /// are too low for even the least step is left as it is.
        /// </summary>
        private static void HangValleys(int n, int cellBlocks, float[] heights, bool[] outlet, Routing routing, float[] forms, Func<int, bool> owned, Func<int, int, double> hash, bool confined)
        {
            int count = n * n;
            float glacier = (float)LandscapeSimulation.GlacierKm2;
            var raised = new Dictionary<int, float>();
            var queue = new Queue<int>();
            for (int c = 0; c < count; c++)
            {
                int r = routing.Receivers[c];
                if (r == FlowRouting.NoReceiver || outlet[c] || outlet[r] || !owned(c) || routing.IceFlux[r] < glacier * 2)
                {
                    continue;
                }

                // The trough must carry far more ice than the side valley, and the side valley must be a valley: its own
                // glacier, or a stream big enough to have cut one.
                double side = routing.IceFlux[c];
                if (side > SideShare * routing.IceFlux[r] || (side < glacier && routing.AreaKm2[c] < SideStreamKm2))
                {
                    continue;
                }

                // The side valley must be a side valley, not the trough itself: another donor carries the trough's ice.
                bool trunk = false;
                for (int k = routing.DonorStart[r]; k < routing.DonorStart[r + 1]; k++)
                {
                    int d = routing.Donors[k];
                    trunk |= d != c && routing.IceFlux[d] > routing.IceFlux[c];
                }

                if (!trunk || hash(1411, c) > 0.75)
                {
                    continue;
                }

                double step = Math.Min(MaxHang, HangShare * (Thickness(routing.IceFlux[r]) - Thickness(side)));
                bool fits = false;
                while (!fits && step >= MinHang)
                {
                    float lip = (float)(heights[r] + step);
                    if (heights[c] >= lip - MinHang / 2)
                    {
                        break;
                    }

                    // The raised floor, worked out in full before anything changes, so a valley that would run out of the
                    // owned part of the tile, or grow too big, is left as it is.
                    fits = RaiseFloor(n, cellBlocks, c, lip, heights, outlet, routing, owned, raised, queue);
                    if (!confined)
                    {
                        break;
                    }

                    fits = fits && StaysInside(n, c, r, heights, raised);
                    step *= 0.85;
                }

                if (!fits)
                {
                    continue;
                }

                foreach (KeyValuePair<int, float> cell in raised)
                {
                    heights[cell.Key] = Math.Max(heights[cell.Key], cell.Value);
                    forms[cell.Key] = (float)Form.HangingValley;
                }
            }
        }

        /// <summary>
        /// Works out a hanging valley's raised floor from its lip upstream, without changing the land: every cell draining
        /// to the lip that lies below a floor rising gently away from it.
        /// </summary>
        /// <returns>False where the floor would run out of the owned part of the tile or grow too big.</returns>
        private static bool RaiseFloor(int n, int cellBlocks, int mouth, float lip, float[] heights, bool[] outlet, Routing routing, Func<int, bool> owned, Dictionary<int, float> raised, Queue<int> queue)
        {
            raised.Clear();
            queue.Clear();
            raised[mouth] = lip;
            queue.Enqueue(mouth);
            while (queue.Count > 0)
            {
                int v = queue.Dequeue();
                float level = raised[v];
                for (int k = routing.DonorStart[v]; k < routing.DonorStart[v + 1]; k++)
                {
                    int u = routing.Donors[k];
                    float need = (float)(level + HangGrade * cellBlocks * Distance(n, u, v));
                    if (outlet[u] || heights[u] >= need || raised.ContainsKey(u))
                    {
                        continue;
                    }

                    if (!owned(u) || raised.Count >= MaxHangCells)
                    {
                        return false;
                    }

                    raised[u] = need;
                    queue.Enqueue(u);
                }
            }

            return true;
        }

        /// <summary>
        /// Whether a floor raised by more than <see cref="MaxRimStep"/> nowhere stands more than that above the ground beside
        /// it, except at its lip.
        /// </summary>
        private static bool StaysInside(int n, int mouth, int trough, float[] heights, Dictionary<int, float> raised)
        {
            foreach (KeyValuePair<int, float> cell in raised)
            {
                int x = cell.Key % n;
                int z = cell.Key / n;
                if (Math.Max(Math.Abs(x - mouth % n), Math.Abs(z - mouth / n)) <= LipCells || cell.Value <= heights[cell.Key] + MaxRimStep)
                {
                    continue;
                }

                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        // Owned cells keep clear of the tile's edge, so every neighbour exists.
                        int beside = (z + dz) * n + x + dx;
                        if (beside != trough && !raised.ContainsKey(beside) && cell.Value > heights[beside] + MaxRimStep)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Digs a cirque at the head of each glacier: a bowl centred a little up the valley from where the ice first
        /// gathered into a glacier, its floor below the ground at that point (the lip), rising ever more steeply into a
        /// headwall. Only ground draining to the lip is dug, so the ridges around the cirque stand, and the hollow behind
        /// the lip fills with a tarn.
        /// </summary>
        private static void DigCirques(int n, int cellBlocks, float[] heights, bool[] outlet, Routing routing, float[] forms, Func<int, bool> owned, Func<int, int, double> hash)
        {
            int count = n * n;
            float glacier = (float)LandscapeSimulation.GlacierKm2;
            double radius = CirqueRadius / cellBlocks;
            int reach = (int)Math.Ceiling(radius) + 1;
            var bowl = new List<(int Cell, float Height)>();
            var inCatchment = new bool[count];
            var catchment = new List<int>();
            var stack = new Stack<int>();
            var taken = new bool[count];

            // Heads, highest first: where a cirque would overlap one already dug, the higher one wins.
            var heads = new List<int>();
            for (int c = 0; c < count; c++)
            {
                if (routing.IceFlux[c] < glacier || outlet[c] || !owned(c))
                {
                    continue;
                }

                bool head = true;
                for (int k = routing.DonorStart[c]; k < routing.DonorStart[c + 1] && head; k++)
                {
                    head = routing.IceFlux[routing.Donors[k]] < glacier;
                }

                if (head)
                {
                    heads.Add(c);
                }
            }

            heads.Sort((a, b) => heights[b].CompareTo(heights[a]));
            foreach (int lip in heads)
            {
                if (taken[lip] || hash(1421, lip) > CirqueChance)
                {
                    continue;
                }

                // The middle of the bowl: up the valley from the lip along its biggest branch.
                int centre = lip;
                for (int s = 0; s < CirqueBack; s++)
                {
                    int best = -1;
                    for (int k = routing.DonorStart[centre]; k < routing.DonorStart[centre + 1]; k++)
                    {
                        int d = routing.Donors[k];
                        if (best < 0 || routing.AreaKm2[d] > routing.AreaKm2[best])
                        {
                            best = d;
                        }
                    }

                    if (best < 0)
                    {
                        break;
                    }

                    centre = best;
                }

                // Ground draining to the lip, near the bowl.
                catchment.Clear();
                stack.Clear();
                stack.Push(lip);
                inCatchment[lip] = true;
                bool fits = true;
                float highest = heights[lip];
                while (stack.Count > 0)
                {
                    int v = stack.Pop();
                    catchment.Add(v);
                    for (int k = routing.DonorStart[v]; k < routing.DonorStart[v + 1]; k++)
                    {
                        int u = routing.Donors[k];
                        if (inCatchment[u] || Distance(n, u, centre) > radius)
                        {
                            continue;
                        }

                        inCatchment[u] = true;
                        fits &= owned(u) && !outlet[u] && !taken[u];
                        highest = Math.Max(highest, heights[u]);
                        stack.Push(u);
                    }
                }

                double jitter = hash(1422, lip);
                float floor = (float)(heights[lip] - (TarnDepthMin + (TarnDepthMax - TarnDepthMin) * jitter));
                bowl.Clear();
                if (fits && floor >= Lakes.MinLevel && highest > heights[lip] + TarnDepthMax)
                {
                    // Flat in the middle, ever steeper outwards: the headwall meets the ground around at the bowl's edge.
                    double rise = (highest - floor) * 1.15;
                    foreach (int cell in catchment)
                    {
                        if (cell == lip)
                        {
                            continue;
                        }

                        double t = Distance(n, cell, centre) / radius;
                        double cut = Math.Min(MaxCirqueCut, heights[cell] - (floor + rise * t * t * t));
                        if (cut > 0)
                        {
                            bowl.Add((cell, (float)(heights[cell] - cut)));
                        }
                    }
                }

                foreach (int cell in catchment)
                {
                    inCatchment[cell] = false;
                }

                if (bowl.Count < 3)
                {
                    continue;
                }

                foreach ((int cell, float height) in bowl)
                {
                    heights[cell] = height;
                    forms[cell] = (float)Form.Cirque;
                }

                // No other cirque within a bowl's width of this one.
                int lx = lip % n;
                int lz = lip / n;
                for (int dz = -2 * reach; dz <= 2 * reach; dz++)
                {
                    for (int dx = -2 * reach; dx <= 2 * reach; dx++)
                    {
                        int x = lx + dx;
                        int z = lz + dz;
                        if (x >= 0 && z >= 0 && x < n && z < n && dx * dx + dz * dz <= 4 * reach * reach)
                        {
                            taken[z * n + x] = true;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Lays moraine ridges along the edge of the ice where it lay below the snow line (where glaciers melt and drop
        /// their load): across valley floors at the glacier's end, damming a lake where the floor behind is lower, and
        /// along the valley sides. The ridges stand on the ground just outside the ice, higher beside thicker ice, and are
        /// broken by gaps here and there.
        /// </summary>
        private static void LayMoraines(int n, double originX, double originZ, int cellBlocks, float[] heights, bool[] outlet, float[] iceLine, float[] ice, Routing routing, float[] forms, Func<int, bool> owned, int seed)
        {
            int count = n * n;
            var add = new float[count];
            for (int c = 0; c < count; c++)
            {
                if (outlet[c] || !owned(c) || ice[c] >= 0.5f || heights[c] >= iceLine[c] || heights[c] < Lakes.MinLevel)
                {
                    continue;
                }

                // The thickest ice beside the cell, on ground below the snow line (the melting zone).
                float thickest = 0;
                int x = c % n;
                int z = c / n;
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
                        if (!outlet[k] && heights[k] < iceLine[k] && ice[k] >= MoraineIce)
                        {
                            thickest = Math.Max(thickest, ice[k]);
                        }
                    }
                }

                if (thickest <= 0)
                {
                    continue;
                }

                double bx = originX + x * cellBlocks;
                double bz = originZ + z * cellBlocks;
                double breaks = ValueNoise.Sample(seed + 1431, bx, bz, MoraineBreaks);
                if (breaks < 0.3)
                {
                    continue;
                }

                double height = Math.Clamp(MoraineShare * thickest, MoraineMin, MoraineMax) * Math.Min(1, (breaks - 0.3) / 0.15);
                add[c] = Math.Max(add[c], (float)height);

                // The ridge's outer flank, on the ground beyond.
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
                        if (!outlet[k] && owned(k) && ice[k] < 0.5f)
                        {
                            add[k] = Math.Max(add[k], (float)(0.4 * height));
                        }
                    }
                }
            }

            for (int c = 0; c < count; c++)
            {
                // A cirque's bowl stays dug (its lip is never a moraine).
                if (add[c] > 0 && forms[c] != (float)Form.Cirque)
                {
                    heights[c] += add[c];
                    if (add[c] >= MoraineMin * 0.5)
                    {
                        forms[c] = (float)Form.Moraine;
                    }
                }
            }
        }
    }
}
