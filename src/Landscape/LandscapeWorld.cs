using System;
using System.Collections.Concurrent;
using System.Threading;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// The whole world's simulated land, built on demand in two layers and cached. The wide layer grows ranges and
    /// valleys over about 98 km windows of 384-block cells; the tile layer redoes each 16 km tile at 64-block cells,
    /// keeping the wide layer's shape and adding the finer valleys and spurs. Windows and tiles sit on fixed grids and
    /// overlap their neighbours, and heights blend across the overlap, so the land is the same whichever chunk is made
    /// first. Heights are blocks above sea level (negative under the sea), before fitting to the world's height.
    /// </summary>
    /// <remarks>
    /// The detail step (fine layer keeps the coarse layer's shape and adds only what is finer than about 1 km) is a
    /// form of the "terrain amplification" approach, e.g. Guérin et al. (2016), "Sparse representation of terrains for
    /// procedural modeling", Computer Graphics Forum 35(2). All numbers here are tuned on offline previews, not taken
    /// from a source.
    /// </remarks>
    public sealed class LandscapeWorld
    {
        /// <summary>Side of a wide-layer cell, in blocks.</summary>
        public const int WideCell = 384;

        /// <summary>Wide-layer cells each window owns along a side; neighbouring windows own the next ones.</summary>
        public const int WideCore = 160;

        /// <summary>Extra wide-layer cells simulated around a window's own area, so its edges do not shape the land it owns.</summary>
        public const int WideHalo = 48;

        /// <summary>Wide-layer cells over which neighbouring windows' heights blend, centred on the boundary between them.</summary>
        public const int WideBlend = 24;

        /// <summary>
        /// Side of a cell of the coarse layer under the wide one, in blocks (see <see cref="Regional"/>). Cells half this
        /// size made neighbouring windows agree no better and took five times as long.
        /// </summary>
        public const int RegionCell = 4096;

        /// <summary>Coarse cells each square of the coarse layer owns along a side (262,144 blocks).</summary>
        public const int RegionCore = 64;

        /// <summary>Extra coarse cells simulated around a square's own area.</summary>
        public const int RegionHalo = 16;

        /// <summary>Coarse cells over which neighbouring squares' heights blend.</summary>
        public const int RegionBlend = 8;

        /// <summary>Steps a wide window runs from the coarse layer's land, which is already near its balance.</summary>
        public const int RegionalSteps = 200;

        /// <summary>Side of a tile-layer cell, in blocks.</summary>
        public const int TileCell = 64;

        /// <summary>Tile-layer cells each tile owns along a side (16,384 blocks).</summary>
        public const int TileCore = 256;

        /// <summary>Extra tile-layer cells simulated around a tile's own area.</summary>
        public const int TileHalo = 32;

        /// <summary>Tile-layer cells over which neighbouring tiles' heights blend, centred on the boundary between them.</summary>
        public const int TileBlend = 32;

        /// <summary>Steps the wide layer runs: enough for rising and wearing to roughly balance.</summary>
        public const int WideSteps = 600;

        /// <summary>Steps the tile layer runs to grow its finer valleys.</summary>
        public const int TileSteps = 400;

        /// <summary>Steps without uplift after the tile's detail is laid on the wide layer, letting streams cut through the small hollows that leaves.</summary>
        public const int SettleSteps = 30;

        /// <summary>Uplift per step, in blocks, where the plates' relative rate is 1.</summary>
        public const double UpliftPerStep = 0.65;

        /// <summary>Stream power rate (see <see cref="LandscapeSimulation.Run"/>).</summary>
        public const double Incision = 0.36;

        /// <summary>Hillslope creep in the wide layer, blocks² per step: wide cells stand for whole hillsides.</summary>
        public const double WideDiffusion = 2400;

        /// <summary>Hillslope creep in the tile layer, blocks² per step.</summary>
        public const double TileDiffusion = 150;

        /// <summary>Height sea cells are held at, in blocks below sea level.</summary>
        public const float SeaFloor = -20;

        /// <summary>Tile-layer cells: detail finer than this many cells (about 1 km) comes from the tile layer, the rest from the wide layer.</summary>
        public const int DetailCells = 16;

        /// <summary>Lowest start height, in blocks above sea level, of tile land under the wide layer's sea (see <c>dryLand</c>).</summary>
        public const float DryLandFloor = 1;

        /// <summary>Farthest the tile land is read away from a position when valleys are shaped, in blocks.</summary>
        public const double WarpBlocks = 110;

        /// <summary>
        /// Length scale of that shift, in blocks. The shift changes by at most about 4 x amplitude / wavelength per block
        /// (0.37 here, 0.4 for the finer shift; under 1 together), so the land is bent but never folded over.
        /// </summary>
        public const double WarpWavelength = 1200;

        /// <summary>A finer shift on top, in blocks, so bends come at several sizes.</summary>
        public const double FineWarpBlocks = 30;

        /// <summary>Length scale of the finer shift, in blocks.</summary>
        public const double FineWarpWavelength = 300;

        /// <summary>
        /// Depth below sea level, in blocks, from which wide-layer land carved by glaciers is taken as a fjord: sea that
        /// reaches inland along the drowned valley (see <see cref="ShapedWithFjords"/>).
        /// </summary>
        public const float FjordDepth = 1;

        /// <summary>
        /// Share of the tile layer's detail taken away on thick sediment (see <see cref="Sediment"/>): fans and
        /// floodplains are smooth, not dissected like the hills around them.
        /// </summary>
        public const double SedimentSmoothing = 0.85;

        /// <summary>Sediment thickness, in blocks, from which the tile detail on it is smoothed the full <see cref="SedimentSmoothing"/>.</summary>
        public const double SmoothDepth = 4;

        /// <summary>Wide windows and tiles kept in memory.</summary>
        private const int WindowCapacity = 12;

        private const int TileCapacity = 48;

        /// <summary>Squares of the coarse layer kept in memory: those around one place.</summary>
        private const int RegionCapacity = 9;

        private readonly int seed;
        private readonly int pace;
        private readonly int widePace;
        private readonly Plates plates;
        private readonly Continents continents;
        private readonly SeaMask seaMask;
        private readonly ConcurrentDictionary<long, Retried<Grid>> windows = new ConcurrentDictionary<long, Retried<Grid>>();
        private readonly ConcurrentDictionary<long, Retried<Grid>> tiles = new ConcurrentDictionary<long, Retried<Grid>>();
        private readonly ConcurrentDictionary<long, Retried<Grid>> regions = new ConcurrentDictionary<long, Retried<Grid>>();
        private long gridsLoaded;
        private long windowsBuilt;
        private long tilesBuilt;
        private long windowMilliseconds;
        private long tileMilliseconds;

        /// <param name="seed">World seed.</param>
        /// <param name="landformScale">The world's landform scale setting: plates and ranges grow wider with it.</param>
        /// <param name="seaMask">Where the open sea is; must be safe to call from several threads.</param>
        /// <param name="dryLand">
        /// Tiles keep land the tile's own (finer) sea map calls land at least <see cref="DryLandFloor"/> above sea level,
        /// where the wide layer's coarser sea map put sea there: without this, such places stay below sea level and come
        /// out as shallow water with straight edges. False gives the land of worlds made before 0.9.8.
        /// </param>
        /// <param name="pace">
        /// Simulated time per tile step, as a multiple of the original step: tiles run this many times fewer steps, each
        /// this many times longer. The implicit stream power update is stable at any step length and has the same balance
        /// of rising and wearing, and tiles only add detail finer than about 1 km to the wide layer, so the land stays
        /// within a few blocks of the step-by-step result. The wide layer has its own pace (<paramref name="widePace"/>):
        /// its larger valleys are still growing when it stops, so longer steps there leave them a little shallower. 1
        /// gives the land of worlds made before 0.9.8.
        /// </param>
        /// <param name="valleys">
        /// Tile land gets valley floors and side slopes shaped by distance to its streams (see <see cref="ValleyNetwork"/>).
        /// False gives the land of worlds made before 0.9.14.
        /// </param>
        /// <param name="continents">
        /// The sea from the plates, on worlds that use it (see <see cref="Continents"/>): the land then rises at its
        /// rate, slower deep inside continents (<see cref="Continents.UpliftShareAt"/>). Null gives the plates' rate everywhere, as on worlds made before 0.9.21.
        /// </param>
        /// <param name="bedrock">
        /// How hard the rock is, from the plates (see <see cref="Landscape.Bedrock"/>), so streams cut deep into soft rock
        /// and leave hard rock standing. Null gives the rock of worlds made before 0.9.22: hardness from plain noise.
        /// </param>
        /// <param name="glaciers">
        /// Where the ice-age glaciers were (see <see cref="Landscape.Glaciers"/>): they carve U-shaped valleys in cold
        /// mountains, and below sea level where they reach the sea, which floods those valleys as fjords. Null gives the
        /// land of worlds made before 0.9.23: no glaciers.
        /// </param>
        /// <param name="sediment">
        /// Rivers lay down the sediment they carry out of the mountains (see <see cref="Landscape.Sediment"/>): alluvial
        /// fans where streams leave their ranges, valley floors filled flat with alluvium in the lowlands, and terraces
        /// where rivers have cut back down into their fill. False gives the land of worlds made before 0.9.25.
        /// </param>
        /// <param name="lakes">
        /// Tiles keep lakes above sea level (see <see cref="Landscape.Lakes"/>): basins behind sills in the valleys, many
        /// and deep where the ice-age glaciers were, a few in lake districts elsewhere, and a lake's surface is level to
        /// its shores. False gives the land of worlds made before 0.9.27: every hollow silted up.
        /// </param>
        /// <param name="widePace">
        /// As <paramref name="pace"/>, for the wide windows: they run this many times fewer, longer steps. Their ranges,
        /// valleys and rivers stay where they were, and the land stays within a few blocks of the step-by-step result
        /// (offline previews over 60 km: 1.5 to 2.5 blocks apart on average, the middle of the land and the peaks a
        /// block or two higher, as the larger valleys are still a little shallower when the run stops); a window builds
        /// in about a quarter of the time at 6. 1 gives the land of worlds made before 0.9.28.
        /// </param>
        /// <param name="deepLakes">
        /// With <paramref name="lakes"/>, basins are dug deeper (see <see cref="Landscape.Lakes.DeepGain"/>), so lakes stand
        /// deep in their middles instead of a few blocks.
        /// </param>
        /// <param name="glacialForms">
        /// With <paramref name="glaciers"/>, tiles get the smaller landforms the glaciers left (see
        /// <see cref="GlacialLandforms"/>): cirques with tarns, hanging valleys and moraines; and they keep the ice's
        /// thickness (<see cref="IceAt"/>) for the drumlins and eskers laid on top (see <see cref="GlacialDeposits"/>).
        /// False gives the land of worlds made before 0.9.35.
        /// </param>
        /// <param name="lakeBowls">
        /// With <paramref name="lakes"/>, basins too deep for the room above the sea keep a sloping bed (see
        /// <see cref="Landscape.Lakes.BowlKnee"/>) instead of a flat floor just above sea level.
        /// </param>
        /// <param name="aridity">
        /// How dry the land is (see <see cref="Landscape.Aridity"/>), or null for land shaped as if moist everywhere, as on
        /// worlds made before 0.9.42. On dry land less of the rain reaches the streams, so they wear the land more slowly
        /// and plateaus and escarpments stand; its rivers lay steeper, thicker fans; its valleys are narrow and steep-sided
        /// (canyons rather than floodplains); lakes that fill and spill are rare; and with <paramref name="lakes"/>, its
        /// basins close (see <see cref="Basins"/>): their rivers end in salt lakes or on dry playas.
        /// </param>
        /// <param name="scarps">
        /// Fault scarps, cuestas and escarpments (see <see cref="Landscape.Scarps"/>), raised in the tiles before their
        /// streams settle and drawn into steep faces as positions are read. Null gives the land of worlds made before
        /// 0.9.48: none.
        /// </param>
        /// <param name="confinedHangs">
        /// With <paramref name="glacialForms"/>, hanging valleys stay inside the ridges around them (see
        /// <see cref="GlacialLandforms.Shape"/>). False gives the land of worlds made before 0.9.49.
        /// </param>
        /// <param name="roundLakes">
        /// With <paramref name="lakes"/>, lakes and closed basins shallow out towards the edge of the land that drains into
        /// them (see <see cref="Landscape.Lakes.Edge"/>). False gives the land of worlds made before 0.9.62.
        /// </param>
        /// <param name="regional">
        /// Wide windows start from, and stand at their edges on, a coarse layer simulated over hundreds of kilometres, and
        /// the plates' boundaries bend at several sizes (see <see cref="Plates"/>). False gives the land of worlds made
        /// before 0.9.66, whose windows each started from nothing, so rivers and ridges did not match across their joins.
        /// </param>
        public LandscapeWorld(int seed, double landformScale, SeaMask seaMask, int pace = 1, bool dryLand = false, bool valleys = false, Continents continents = null, Bedrock bedrock = null, Glaciers glaciers = null, bool sediment = false, bool lakes = false, int widePace = 1, bool deepLakes = false, bool lakeBowls = false, bool glacialForms = false, Aridity aridity = null, Scarps scarps = null, bool confinedHangs = false, bool roundLakes = false, bool regional = false)
        {
            Regional = regional;
            ConfinedHangs = confinedHangs;
            RoundLakes = lakes && roundLakes;
            Scarps = scarps;
            Aridity = aridity;
            GlacialForms = glaciers != null && glacialForms;
            Lakes = lakes;
            DeepLakes = lakes && deepLakes;
            LakeBowls = lakes && lakeBowls;
            this.widePace = Math.Max(1, widePace);
            Sediment = sediment;
            Glaciers = glaciers;
            this.continents = continents;
            Bedrock = bedrock;
            this.seed = seed;
            Valleys = valleys;
            this.pace = Math.Max(1, pace);
            DryLand = dryLand;
            plates = new Plates(seed, landformScale, regional);
            this.seaMask = seaMask;
        }

        /// <summary>
        /// Marks open sea on a square of sample points: point (x, z) is at block (originX + x * step, originZ + z * step);
        /// the result is indexed z * size + x.
        /// </summary>
        public delegate bool[] SeaMask(double originX, double originZ, int step, int size);

        /// <summary>
        /// Keeps built windows and tiles between sessions, or null to keep them only in memory. A stored grid must be
        /// exactly the one a build would give, so the store is only ever handed grids of this world's land.
        /// </summary>
        public IGridStore Store { get; set; }

        /// <summary>Windows and tiles read back from <see cref="Store"/> instead of being built.</summary>
        public long GridsLoaded => Interlocked.Read(ref gridsLoaded);

        /// <summary>How hard the rock is, or null where it comes from plain noise (see the constructor).</summary>
        public Bedrock Bedrock { get; }

        /// <summary>Where the ice-age glaciers were, or null where the land has none (see the constructor).</summary>
        public Glaciers Glaciers { get; }

        /// <summary>Whether tiles get cirques, hanging valleys and moraines and keep the ice's thickness (see the constructor).</summary>
        public bool GlacialForms { get; }

        /// <summary>The land's fault scarps, cuestas and escarpments, or null where it has none (see the constructor).</summary>
        public Scarps Scarps { get; }

        /// <summary>Whether hanging valleys stay inside the ridges around them (see the constructor).</summary>
        public bool ConfinedHangs { get; }

        /// <summary>Whether windows start from one coarse layer of the whole region (see the constructor).</summary>
        public bool Regional { get; }

        /// <summary>Whether lakes shallow out towards open edges (see the constructor).</summary>
        public bool RoundLakes { get; }

        /// <summary>How dry the land is, or null where it is shaped as if moist everywhere (see the constructor).</summary>
        public Aridity Aridity { get; }

        /// <summary>Whether dry land's basins close (see <see cref="Basins"/>): needs <see cref="Aridity"/> and <see cref="Lakes"/>.</summary>
        public bool ClosedBasins => Aridity != null && Lakes;

        /// <summary>Whether rivers lay down sediment (see the constructor).</summary>
        public bool Sediment { get; }

        /// <summary>Whether lake basins are dug deeper (see the constructor).</summary>
        public bool DeepLakes { get; }

        /// <summary>Whether deep basins keep a sloping bed (see the constructor's lakeBowls).</summary>
        public bool LakeBowls { get; }

        /// <summary>Whether tiles keep lakes above sea level (see the constructor).</summary>
        public bool Lakes { get; }

        /// <summary>
        /// Least depth, in simulated blocks, of the filled level over a tile corner for the corner to hold a lake; shallower
        /// filled ground is a flat the streams run across.
        /// </summary>
        public const double LakeDepth = 0.75;

        /// <summary>Whether tile land gets shaped valley floors (see the constructor).</summary>
        public bool Valleys { get; }

        /// <summary>Whether tile land under the wide layer's sea is raised above sea level (see the constructor).</summary>
        public bool DryLand { get; }

        /// <summary>Wide windows built so far.</summary>
        public long WindowsBuilt => Interlocked.Read(ref windowsBuilt);

        /// <summary>Tiles built so far.</summary>
        public long TilesBuilt => Interlocked.Read(ref tilesBuilt);

        /// <summary>Mean time to build one wide window, in milliseconds, or 0.</summary>
        public long MeanWindowMilliseconds => WindowsBuilt == 0 ? 0 : Interlocked.Read(ref windowMilliseconds) / WindowsBuilt;

        /// <summary>Mean time to build one tile, in milliseconds, or 0.</summary>
        public long MeanTileMilliseconds => TilesBuilt == 0 ? 0 : Interlocked.Read(ref tileMilliseconds) / TilesBuilt;

        /// <summary>Milliseconds every wide window and tile built this session took, summed.</summary>
        public long BuildMilliseconds => Interlocked.Read(ref windowMilliseconds) + Interlocked.Read(ref tileMilliseconds);

        /// <summary>
        /// Ground height and lake surface at a block position, in blocks above sea level; the lake surface equals the
        /// ground where there is no lake.
        /// </summary>
        public (double Ground, double Lake) At(double x, double z)
        {
            (double ground, double lake, _) = Shaped(x, z);
            return (ground, lake);
        }

        /// <summary>
        /// Ground height, lake surface and relief at a block position: relief is the ground's height above the floor of
        /// the valley that shaped it, in blocks, or <see cref="ValleyNetwork.OpenRelief"/> away from any valley or when
        /// valleys are not shaped.
        /// </summary>
        public (double Ground, double Lake, double Relief) Shaped(double x, double z)
        {
            (double ground, double lake, double relief, _) = ShapedWithFjords(x, z);
            return (ground, lake, relief);
        }

        /// <summary>
        /// <see cref="Shaped"/>, and how surely the place lies in a fjord, 0 to 1: a valley the ice-age glaciers carved
        /// below sea level, which the sea fills although the ocean map calls it land. Always 0 without
        /// <see cref="Glaciers"/>; read the fjord where the ground is also below sea level.
        /// </summary>
        public (double Ground, double Lake, double Relief, double Fjord) ShapedWithFjords(double x, double z)
        {
            (x, z) = Warped(x, z);
            return BlendAll(x, z, TileCell, TileCore, TileBlend, TileAt, (gx, gz) => Ready(tiles, gx, gz), true);
        }

        /// <summary>
        /// The position tile land is read at for a block position: with valleys, gently shifted by noise, which bends the
        /// grid's valleys and ridges that would otherwise run straight along its rows and diagonals for many cells; then,
        /// beside a scarp, drawn towards its face (see <see cref="Landscape.Scarps.Shift"/>); the same everywhere, so
        /// tiles still agree.
        /// </summary>
        private (double X, double Z) Warped(double x, double z)
        {
            (x, z) = Bent(x, z);
            return Scarps == null ? (x, z) : Scarps.Shift(x, z);
        }

        /// <summary>A position shifted by the noise that bends valleys, ridges and scarps' lines (see <see cref="Warped"/>).</summary>
        private (double X, double Z) Bent(double x, double z)
        {
            if (!Valleys)
            {
                return (x, z);
            }

            double shiftX = WarpBlocks * 2 * (ValueNoise.Sample(seed + 941, x, z, WarpWavelength) - 0.5)
                + FineWarpBlocks * 2 * (ValueNoise.Sample(seed + 943, x, z, FineWarpWavelength) - 0.5);
            double shiftZ = WarpBlocks * 2 * (ValueNoise.Sample(seed + 942, x, z, WarpWavelength) - 0.5)
                + FineWarpBlocks * 2 * (ValueNoise.Sample(seed + 944, x, z, FineWarpWavelength) - 0.5);
            return (x + shiftX, z + shiftZ);
        }

        /// <summary>
        /// The scarp whose face a block position is nearest (see <see cref="Landscape.Scarps.At"/>), or none where none is
        /// near or the land has no scarps.
        /// </summary>
        public (Scarps.Scarp Scarp, double Across, double Height) ScarpAt(double x, double z)
        {
            if (Scarps == null)
            {
                return (null, 0, 0);
            }

            (x, z) = Bent(x, z);
            return Scarps.At(x, z);
        }

        /// <summary>
        /// The block position at a place along and across a scarp's line (see <see cref="Landscape.Scarps.Scarp.At"/>),
        /// where the land stands: the line is bent like the rest of the land.
        /// </summary>
        public (double X, double Z) OnScarp(Scarps.Scarp scarp, double along, double across)
        {
            (double lineX, double lineZ) = scarp.At(along, across);
            double x = lineX;
            double z = lineZ;

            // The shift changes slowly from block to block, so stepping back by what is left over closes in on the place.
            for (int round = 0; round < 12; round++)
            {
                (double bentX, double bentZ) = Bent(x, z);
                x += lineX - bentX;
                z += lineZ - bentZ;
            }

            return (x, z);
        }

        /// <summary>
        /// The block position whose land is read at a place on the tiles' grid (see <see cref="Warped"/>), away from
        /// scarps, whose own drawing together is left out.
        /// </summary>
        public (double X, double Z) BlockFor(double gridX, double gridZ)
        {
            double x = gridX;
            double z = gridZ;
            for (int round = 0; round < 12; round++)
            {
                (double bentX, double bentZ) = Bent(x, z);
                x += gridX - bentX;
                z += gridZ - bentZ;
            }

            return (x, z);
        }

        /// <summary>
        /// A tile's streams that vanish underground (see <see cref="SinkingStreams"/>), with the grid positions of their
        /// cells through <paramref name="place"/>.
        /// </summary>
        /// <param name="limestone">How much of the rock at a position is limestone, 0 to 1.</param>
        /// <param name="allowed">Whether a swallow hole may open at a position.</param>
        /// <param name="place">Turns a cell of a course into its position on the tiles' grid.</param>
        public System.Collections.Generic.List<SinkingStreams.Course> SinkingIn(int tileX, int tileZ, Func<double, double, double> limestone, Func<double, double, bool> allowed, out Func<int, (double X, double Z)> place)
        {
            Grid g = TileAt(tileX, tileZ);
            (double X, double Z) At(int cell)
            {
                return (g.OriginX + cell % g.Size * TileCell, g.OriginZ + cell / g.Size * TileCell);
            }

            place = At;
            var outlet = new bool[g.Heights.Length];
            for (int i = 0; i < outlet.Length; i++)
            {
                outlet[i] = g.Heights[i] <= SeaFloor + 0.01f || (g.Fjords != null && g.Fjords[i] > 0) || (g.Basins != null && g.Basins[i] >= (float)Landscape.Basins.Part.Playa);
            }

            int margin = TileBlend / 2 + 2;
            int salt = unchecked(seed + 1671 + tileX * 7919 + tileZ * 104729);
            return SinkingStreams.Find(g.Size, TileCell, g.Heights, g.Filled, outlet, TileHalo + margin, TileHalo + TileCore - margin,
                i => limestone(At(i).X, At(i).Z), i => allowed(At(i).X, At(i).Z), salt);
        }

        /// <summary>
        /// The stream nearest a block position among those whose shaped valleys reach it (see
        /// <see cref="ValleyNetwork.Nearest"/>): distance from its line in blocks and its drainage area in km², or
        /// (<see cref="double.MaxValue"/>, 0) where none does or valleys are not shaped. Read from every tile that
        /// shares the position, so it does not jump at tile edges.
        /// </summary>
        public (double Distance, double AreaKm2) StreamAt(double x, double z)
        {
            if (!Valleys)
            {
                return (double.MaxValue, 0);
            }

            (x, z) = Warped(x, z);
            double span = (double)TileCell * TileCore;
            double half = TileCell * TileBlend / 2.0;
            int gx = (int)Math.Floor(x / span);
            int gz = (int)Math.Floor(z / span);
            double best = double.MaxValue;
            double area = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                if (Weight(z - (gz + dz) * span, span, half) <= 0)
                {
                    continue;
                }

                for (int dx = -1; dx <= 1; dx++)
                {
                    if (Weight(x - (gx + dx) * span, span, half) <= 0)
                    {
                        continue;
                    }

                    Grid g = TileAt(gx + dx, gz + dz);
                    (double distance, double a) = g.Valleys.Nearest((x - g.OriginX) / TileCell, (z - g.OriginZ) / TileCell);
                    if (distance < best)
                    {
                        best = distance;
                        area = a;
                    }
                }
            }

            return (best, area);
        }

        /// <summary>
        /// Builds, side by side on up to <paramref name="threads"/> threads, every wide window and tile the land in a
        /// block rectangle depends on, so a caller about to read the whole rectangle waits for one round of builds
        /// instead of meeting them one after another. The land is the same either way.
        /// </summary>
        public void Prepare(double minX, double minZ, double maxX, double maxZ, int threads)
        {
            var tileKeys = new System.Collections.Generic.List<(int X, int Z)>();
            Covering(minX, minZ, maxX, maxZ, TileCell, TileCore, TileBlend, tileKeys);

            // Every tile reads the wide layer over its whole simulated square, halo included.
            var windowKeys = new System.Collections.Generic.List<(int X, int Z)>();
            foreach ((int tx, int tz) in tileKeys)
            {
                if (Ready(tiles, tx, tz))
                {
                    continue;
                }

                double originX = ((double)tx * TileCore - TileHalo) * TileCell;
                double originZ = ((double)tz * TileCore - TileHalo) * TileCell;
                double size = (TileCore + 2 * TileHalo - 1) * (double)TileCell;
                Covering(originX, originZ, originX + size, originZ + size, WideCell, WideCore, WideBlend, windowKeys);
            }

            BackgroundWork.ForEach(windowKeys, threads, key => WindowAt(key.X, key.Z));
            BackgroundWork.ForEach(tileKeys, threads, key => TileAt(key.X, key.Z));
        }

        /// <summary>Adds the grids (not already listed) whose share is above 0 anywhere in a block rectangle.</summary>
        private static void Covering(double minX, double minZ, double maxX, double maxZ, int cell, int core, int blend, System.Collections.Generic.List<(int X, int Z)> keys)
        {
            double span = (double)cell * core;
            double half = cell * blend / 2.0;
            int fromX = (int)Math.Floor((minX - half) / span);
            int toX = (int)Math.Floor((maxX + half) / span);
            int fromZ = (int)Math.Floor((minZ - half) / span);
            int toZ = (int)Math.Floor((maxZ + half) / span);
            for (int gz = fromZ; gz <= toZ; gz++)
            {
                for (int gx = fromX; gx <= toX; gx++)
                {
                    if (!keys.Contains((gx, gz)))
                    {
                        keys.Add((gx, gz));
                    }
                }
            }
        }

        /// <summary>
        /// How surely a block position lies in a fjord by the wide layer, 0 to 1: a valley its glaciers carved more than
        /// <see cref="FjordDepth"/> blocks below sea level. Tiles keep such places as fjord.
        /// </summary>
        private double WideFjordAt(double x, double z)
        {
            return Glaciers == null ? 0 : WideLayerAt(x, z, g => g.Fjords);
        }

        /// <summary>
        /// Thickness of the sediment rivers laid at a block position, in simulated blocks (0 without <see cref="Sediment"/>):
        /// how much higher an alluvial fan or a filled valley floor stands than the ground under it.
        /// </summary>
        public double SedimentAt(double x, double z)
        {
            return WideAlluviumAt(x, z);
        }

        /// <summary>
        /// Thickness of the ice-age ice over a block position, in simulated blocks, as the tiles' glaciers left it (0
        /// without <see cref="GlacialForms"/>, and where there was no ice).
        /// </summary>
        public double IceAt(double x, double z)
        {
            if (!GlacialForms)
            {
                return 0;
            }

            (x, z) = Warped(x, z);
            return TileLayerAt(x, z, g => g.Ice, false);
        }

        /// <summary>The glacial landform a block position is part of (see <see cref="GlacialLandforms.Form"/>; none without <see cref="GlacialForms"/>).</summary>
        public GlacialLandforms.Form GlacialFormAt(double x, double z)
        {
            if (!GlacialForms)
            {
                return GlacialLandforms.Form.None;
            }

            (x, z) = Warped(x, z);
            return (GlacialLandforms.Form)(int)Math.Round(TileLayerAt(x, z, g => g.Forms, true));
        }

        /// <summary>
        /// The part of a closed basin a block position lies in (see <see cref="Basins.Part"/>; none without
        /// <see cref="ClosedBasins"/>): its sloping sides, its dry floor, or its salt lake.
        /// </summary>
        public Basins.Part BasinAt(double x, double z)
        {
            return BasinWithFloorAt(x, z).Part;
        }

        /// <summary>
        /// <see cref="BasinAt"/>, and the level of the basin's flat floor in simulated blocks (0 outside basins): ground
        /// at or below it is the basin's floor, which the cells' parts show only to the nearest cell.
        /// </summary>
        public (Basins.Part Part, double Floor) BasinWithFloorAt(double x, double z)
        {
            if (!ClosedBasins)
            {
                return (Basins.Part.None, 0);
            }

            (x, z) = Warped(x, z);
            var part = (Basins.Part)(int)Math.Round(TileLayerAt(x, z, g => g.Basins, true));
            return part == Basins.Part.None ? (part, 0) : (part, TileLayerAt(x, z, g => g.BasinFloors, true));
        }

        /// <summary>
        /// A value the tiles keep at their corners at a (warped) block position: blended across tiles as their heights
        /// are, or with <paramref name="nearest"/> the nearest corner's value of the tile with the most weight there.
        /// </summary>
        private double TileLayerAt(double x, double z, Func<Grid, float[]> layer, bool nearest)
        {
            double span = (double)TileCell * TileCore;
            double half = TileCell * TileBlend / 2.0;
            int gx = (int)Math.Floor(x / span);
            int gz = (int)Math.Floor(z / span);
            double share = 0;
            double total = 0;
            double heaviest = 0;
            double pick = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                double wz = Weight(z - (gz + dz) * span, span, half);
                if (wz <= 0)
                {
                    continue;
                }

                for (int dx = -1; dx <= 1; dx++)
                {
                    double wx = Weight(x - (gx + dx) * span, span, half);
                    if (wx <= 0)
                    {
                        continue;
                    }

                    Grid g = TileAt(gx + dx, gz + dz);
                    float[] values = layer(g);
                    double lx = (x - g.OriginX) / TileCell;
                    double lz = (z - g.OriginZ) / TileCell;
                    if (values != null)
                    {
                        if (nearest)
                        {
                            if (wx * wz > heaviest)
                            {
                                heaviest = wx * wz;
                                int cx = Math.Clamp((int)Math.Round(lx), 0, g.Size - 1);
                                int cz = Math.Clamp((int)Math.Round(lz), 0, g.Size - 1);
                                pick = values[cz * g.Size + cx];
                            }
                        }
                        else
                        {
                            share += wx * wz * g.Linear(values, lx, lz);
                        }
                    }

                    total += wx * wz;
                }
            }

            if (nearest)
            {
                return pick;
            }

            return total > 0 ? share / total : 0;
        }

        /// <summary>Thickness of the sediment the wide layer laid at a block position, in blocks (0 without <see cref="Sediment"/>).</summary>
        private double WideAlluviumAt(double x, double z)
        {
            return Sediment ? WideLayerAt(x, z, g => g.Alluvium) : 0;
        }

        /// <summary>A value the wide windows keep at their corners, blended across windows as their heights are (0 where a window has none).</summary>
        private double WideLayerAt(double x, double z, Func<Grid, float[]> layer)
        {
            double span = (double)WideCell * WideCore;
            double half = WideCell * WideBlend / 2.0;
            int gx = (int)Math.Floor(x / span);
            int gz = (int)Math.Floor(z / span);
            double share = 0;
            double total = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                double wz = Weight(z - (gz + dz) * span, span, half);
                if (wz <= 0)
                {
                    continue;
                }

                for (int dx = -1; dx <= 1; dx++)
                {
                    double wx = Weight(x - (gx + dx) * span, span, half);
                    if (wx <= 0)
                    {
                        continue;
                    }

                    Grid g = WindowAt(gx + dx, gz + dz);
                    float[] values = layer(g);
                    if (values != null)
                    {
                        share += wx * wz * g.Linear(values, (x - g.OriginX) / WideCell, (z - g.OriginZ) / WideCell);
                    }

                    total += wx * wz;
                }
            }

            return total > 0 ? share / total : 0;
        }

        /// <summary>The wide layer's ground height at a block position, in blocks above sea level.</summary>
        public double WideAt(double x, double z)
        {
            return BlendAll(x, z, WideCell, WideCore, WideBlend, WindowAt, (gx, gz) => Ready(windows, gx, gz), false).Ground;
        }

        private (double Ground, double Lake, double Relief, double Fjord) BlendAll(double x, double z, int cell, int core, int blend, Func<int, int, Grid> grid, Func<int, int, bool> ready, bool smooth)
        {
            double relief = 0;
            double fjord = 0;
            double span = (double)cell * core;
            double half = cell * blend / 2.0;
            int gx = (int)Math.Floor(x / span);
            int gz = (int)Math.Floor(z / span);
            double ground = 0;
            double lake = 0;
            double total = 0;
            PrepareTogether(x, z, gx, gz, span, half, grid, ready);
            for (int dz = -1; dz <= 1; dz++)
            {
                double wz = Weight(z - (gz + dz) * span, span, half);
                if (wz <= 0)
                {
                    continue;
                }

                for (int dx = -1; dx <= 1; dx++)
                {
                    double wx = Weight(x - (gx + dx) * span, span, half);
                    if (wx <= 0)
                    {
                        continue;
                    }

                    Grid g = grid(gx + dx, gz + dz);
                    double lx = (x - g.OriginX) / cell;
                    double lz = (z - g.OriginZ) / cell;
                    double h = smooth ? g.Smooth(g.Heights, lx, lz) : g.Linear(g.Heights, lx, lz);
                    double r = ValleyNetwork.OpenRelief;
                    double f = g.Filled == null ? h : Math.Max(h, g.Linear(g.Filled, lx, lz));
                    if (smooth && Lakes)
                    {
                        // A lake's surface is its own level right to its shores, wherever the ground lies under it next
                        // to a corner that holds the lake (filled levels read between corners would tilt it up its shores).
                        double level = g.LakeLevel(lx, lz);
                        if (Valleys)
                        {
                            // Under a lake the floor keeps its own shape: valleys are shaped to streams' levels, and the
                            // streams entering a lake end at its surface, which would raise the floor near them to it.
                            double raw = h;
                            (h, r) = g.Valleys.Shape(lx, lz, h);
                            if (level > raw)
                            {
                                h = Math.Min(h, raw);
                            }
                        }

                        f = level > h ? level : h;
                    }
                    else if (smooth && Valleys)
                    {
                        // Lakes are where the unshaped ground lies under the filled level; a valley floor cut below the
                        // straight line between two corners' filled levels is not a lake.
                        bool lakeHere = f > h + LakeDepth;
                        (h, r) = g.Valleys.Shape(lx, lz, h);
                        f = lakeHere ? Math.Max(h, f) : h;
                    }

                    ground += wx * wz * h;
                    lake += wx * wz * f;
                    if (smooth && g.Fjords != null)
                    {
                        fjord += wx * wz * g.Linear(g.Fjords, lx, lz);
                    }

                    relief += wx * wz * r;
                    total += wx * wz;
                }
            }

            return (ground / total, lake / total, relief / total, fjord / total);
        }

        /// <summary>
        /// Near a corner a column needs up to four grids; build any that are missing side by side instead of one after
        /// another, so the first chunks near a corner wait for one build instead of four.
        /// </summary>
        private static void PrepareTogether(double x, double z, int gx, int gz, double span, double half, Func<int, int, Grid> grid, Func<int, int, bool> ready)
        {
            Span<int> needed = stackalloc int[8];
            int count = 0;
            int missing = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (Weight(z - (gz + dz) * span, span, half) > 0 && Weight(x - (gx + dx) * span, span, half) > 0 && count < 8)
                    {
                        needed[count++] = gx + dx;
                        needed[count++] = gz + dz;
                        missing += ready(gx + dx, gz + dz) ? 0 : 1;
                    }
                }
            }

            if (missing < 2)
            {
                return;
            }

            int[] cells = needed.Slice(0, count).ToArray();
            BackgroundWork.For(0, count / 2, k => grid(cells[2 * k], cells[2 * k + 1]));
        }

        /// <summary>A grid's share at an offset from the start of the area it owns: 1 inside, easing to 0 across the blend band at each end.</summary>
        private static double Weight(double offset, double span, double half)
        {
            double fromStart = (offset + half) / (2 * half);
            double fromEnd = (span + half - offset) / (2 * half);
            double t = Math.Min(fromStart, fromEnd);
            if (t <= 0)
            {
                return 0;
            }

            t = Math.Min(1, t);
            return t * t * (3 - 2 * t);
        }

        private static bool Ready(ConcurrentDictionary<long, Retried<Grid>> cache, int gx, int gz)
        {
            return cache.TryGetValue(CellKey.Of(gx, gz), out Retried<Grid> entry) && entry.IsReady;
        }

        private Grid WindowAt(int wx, int wz)
        {
            return windows.TryGetValue(CellKey.Of(wx, wz), out Retried<Grid> entry) ? entry.Value : MakeWindow(wx, wz);
        }

        /// <summary>Apart from <see cref="WindowAt"/>, which runs millions of times and makes nothing when the window is there.</summary>
        private Grid MakeWindow(int wx, int wz)
        {
            return Get(windows, wx, wz, WindowCapacity, () => LoadOrBuild("w", wx, wz, WideCore + 2 * WideHalo, () => BuildWindow(wx, wz)));
        }

        private Grid TileAt(int tx, int tz)
        {
            return tiles.TryGetValue(CellKey.Of(tx, tz), out Retried<Grid> entry) ? entry.Value : MakeTile(tx, tz);
        }

        /// <summary>Apart from <see cref="TileAt"/>, for the same reason as <see cref="MakeWindow"/>.</summary>
        private Grid MakeTile(int tx, int tz)
        {
            return Get(tiles, tx, tz, TileCapacity, () => LoadOrBuild("t", tx, tz, TileCore + 2 * TileHalo, () => BuildTile(tx, tz)));
        }

        private Grid LoadOrBuild(string kind, int gx, int gz, int size, Func<Grid> build)
        {
            IGridStore store = Store;
            string key = $"{kind}{gx}_{gz}";
            if (store != null)
            {
                float[][] stored = store.Load(key, size * size);
                bool window = kind == "w";
                int glacial = !window && GlacialForms ? 2 : 0;
                int basinLayer = !window && ClosedBasins ? 2 : 0;
                if (stored != null && stored.Length >= (Sediment ? 2 : 1) + glacial + basinLayer && stored.Length <= (window ? 2 : 3) + (Sediment ? 1 : 0) + glacial + basinLayer)
                {
                    Interlocked.Increment(ref gridsLoaded);
                    int core = window ? WideCore : TileCore;
                    int halo = window ? WideHalo : TileHalo;
                    int cell = window ? WideCell : TileCell;

                    // A window keeps its heights and, with glaciers, its fjords; a tile its heights, lake surfaces and fjords.
                    // With sediment, the sediment's thickness comes next in both; with glacial landforms a tile's ice and
                    // forms come next, and with closed basins a tile's basin parts last of all.
                    float[] basinParts = null;
                    float[] basinFloors = null;
                    if (basinLayer > 0)
                    {
                        basinParts = stored[stored.Length - 2];
                        basinFloors = stored[stored.Length - 1];
                        Array.Resize(ref stored, stored.Length - 2);
                    }

                    float[] iceLayer = null;
                    float[] formLayer = null;
                    if (glacial > 0)
                    {
                        iceLayer = stored[stored.Length - 2];
                        formLayer = stored[stored.Length - 1];
                        Array.Resize(ref stored, stored.Length - 2);
                    }

                    float[] alluvium = null;
                    if (Sediment)
                    {
                        alluvium = stored[stored.Length - 1];
                        Array.Resize(ref stored, stored.Length - 1);
                    }

                    float[] filled = !window && stored.Length >= 2 ? stored[1] : null;
                    float[] fjords = window ? (stored.Length == 2 ? stored[1] : null) : (stored.Length == 3 ? stored[2] : null);
                    double originX = ((double)gx * core - halo) * cell;
                    double originZ = ((double)gz * core - halo) * cell;
                    return new Grid(size, originX, originZ, stored[0], filled, seed, fjords, alluvium, iceLayer, formLayer, basinParts, window ? null : DrynessGrid(size, originX, originZ, cell), basinFloors);
                }
            }

            // Builds run for seconds on several threads at once; below normal priority (their parallel parts too, see
            // BackgroundWork) they leave the server's own threads and a game client on the same computer room to keep up.
            Grid grid = BackgroundWork.Low(build);

            var arrays = new System.Collections.Generic.List<float[]> { grid.Heights };
            if (grid.Filled != null)
            {
                arrays.Add(grid.Filled);
            }

            if (grid.Fjords != null)
            {
                arrays.Add(grid.Fjords);
            }

            if (Sediment)
            {
                arrays.Add(grid.Alluvium ?? new float[size * size]);
            }

            if (kind == "t" && GlacialForms)
            {
                arrays.Add(grid.Ice ?? new float[size * size]);
                arrays.Add(grid.Forms ?? new float[size * size]);
            }

            if (kind == "t" && ClosedBasins)
            {
                arrays.Add(grid.Basins ?? new float[size * size]);
                arrays.Add(grid.BasinFloors ?? new float[size * size]);
            }

            store?.Save(key, arrays.ToArray());
            return grid;
        }

        private static Grid Get(ConcurrentDictionary<long, Retried<Grid>> cache, int gx, int gz, int capacity, Func<Grid> build)
        {
            long key = CellKey.Of(gx, gz);
            if (!cache.TryGetValue(key, out Retried<Grid> entry))
            {
                if (cache.Count >= capacity)
                {
                    // Chunks are made near the players, so old far-away grids are rarely needed again; rebuilding one gives the same land.
                    foreach (long old in cache.Keys)
                    {
                        if (cache.Count < capacity)
                        {
                            break;
                        }

                        if (old != key && cache.TryGetValue(old, out Retried<Grid> stale) && (stale.IsReady || stale.HasFailed))
                        {
                            cache.TryRemove(old, out _);
                        }
                    }
                }

                entry = cache.GetOrAdd(key, new Retried<Grid>(build));
            }

            return entry.Value;
        }

        /// <summary>A wide window's simulation as it starts: sea, uplift, rock, ice line, starting heights and pinned edges.</summary>
        private LandscapeSimulation WindowStart(int n, double originX, double originZ, int cell)
        {
            var sim = new LandscapeSimulation(n, n, cell);
            bool[] sea = seaMask(originX, originZ, cell, n);
            sim.IceLine = Glaciers == null ? null : new float[n * n];

            // The coarse layer only has to agree with itself; its windows work the lowland beds and dry land out, which
            // over its hundreds of kilometres would take longer than the simulation.
            bool region = cell == RegionCell;
            sim.LowestBed = region ? null : LowestBeds(n, originX, originZ, cell);
            sim.Runoff = Aridity == null || region ? null : new float[n * n];

            // Every corner's start is its own, so rows are set up side by side.
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    double bx = originX + x * cell;
                    double bz = originZ + z * cell;
                    sim.IsSea[i] = sea[i];
                    sim.Uplift[i] = (float)(UpliftPerStep * UpliftRateAt(bx, bz));
                    sim.Erodibility[i] = Erodibility(bx, bz, false);
                    if (sim.IceLine != null)
                    {
                        sim.IceLine[i] = Glaciers.IceLineAt(bx, bz);
                    }

                    if (sim.Runoff != null)
                    {
                        sim.Runoff[i] = Aridity.RunoffAt(bx, bz);
                    }

                    double rough = ValueNoise.Sample(seed + 5, bx, bz, cell * 4) + 0.5 * ValueNoise.Sample(seed + 8, bx, bz, cell * 1.7);
                    // Inland, where the land rises slowly, the start is lower too: the little wear there would leave it standing.
                    sim.Heights[i] = sim.IsSea[i] ? SeaFloor : (float)(2 + 40 * rough * (continents?.UpliftShareAt(bx, bz) ?? 1));
                    if (!sim.IsSea[i] && (x == 0 || z == 0 || x == n - 1 || z == n - 1))
                    {
                        // Water leaves the window at its edges as if a lowland lay beyond; the halo keeps that out of the owned area.
                        sim.Pinned[i] = true;
                        sim.Heights[i] = 5;
                    }

                    if (Regional && !region && !sim.IsSea[i])
                    {
                        float regional = (float)Math.Max(1, RegionAt(bx, bz));
                        sim.Heights[i] = sim.Pinned[i] ? regional : regional + sim.Heights[i] - 2;
                    }
                }
            });

            return sim;
        }

        /// <summary>
        /// The lowest beds glaciers may cut on a grid's corners (see <see cref="Landscape.Glaciers.LowestBedAt"/>), or null
        /// where they may cut to the sea floor everywhere.
        /// </summary>
        private float[] LowestBeds(int n, double originX, double originZ, int cell)
        {
            if (Glaciers == null || !Glaciers.SpareLowland || continents == null)
            {
                return null;
            }

            var beds = new float[n * n];
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    beds[z * n + x] = Landscape.Glaciers.LowestBedAt(continents.InlandDistanceAt(originX + x * cell, originZ + z * cell));
                }
            });

            return beds;
        }

        /// <summary>
        /// Shifts the coarse layer's squares by half their side, so the middle of the usual world of 1,024,000 blocks,
        /// where players start, lies well inside one of them.
        /// </summary>
        private const double RegionShift = RegionCell * RegionCore / 2.0;

        /// <summary>
        /// The ground height the coarse layer gives a block position: what neighbouring windows both start from and stand
        /// on at their edges, so they agree about the rivers and ridges that cross from one into the other.
        /// </summary>
        private double RegionAt(double x, double z)
        {
            return BlendAll(x + RegionShift, z + RegionShift, RegionCell, RegionCore, RegionBlend, RegionGridAt, (gx, gz) => Ready(regions, gx, gz), false).Ground;
        }

        private Grid RegionGridAt(int rx, int rz)
        {
            return regions.TryGetValue(CellKey.Of(rx, rz), out Retried<Grid> entry) ? entry.Value : MakeRegion(rx, rz);
        }

        /// <summary>Apart from <see cref="RegionGridAt"/>, for the same reason as <see cref="MakeWindow"/>.</summary>
        private Grid MakeRegion(int rx, int rz)
        {
            return Get(regions, rx, rz, RegionCapacity, () => BackgroundWork.Low(() => BuildRegion(rx, rz)));
        }

        /// <summary>One square of the coarse layer: the wide layer's simulation on far larger cells.</summary>
        private Grid BuildRegion(int rx, int rz)
        {
            int n = RegionCore + 2 * RegionHalo;
            double originX = ((double)rx * RegionCore - RegionHalo) * RegionCell;
            double originZ = ((double)rz * RegionCore - RegionHalo) * RegionCell;
            LandscapeSimulation sim = WindowStart(n, originX - RegionShift, originZ - RegionShift, RegionCell);
            Run(sim, WideSteps, WideDiffusion, 0.05, widePace);
            return new Grid(n, originX, originZ, sim.Heights, null, seed);
        }

        private Grid BuildWindow(int wx, int wz)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int n = WideCore + 2 * WideHalo;
            double originX = ((double)wx * WideCore - WideHalo) * WideCell;
            double originZ = ((double)wz * WideCore - WideHalo) * WideCell;
            LandscapeSimulation sim = WindowStart(n, originX, originZ, WideCell);
            float[] uplift = (float[])sim.Uplift.Clone();
            Run(sim, Regional ? RegionalSteps : WideSteps, WideDiffusion, 0.05, widePace);
            float[] fjords = null;
            if (Glaciers != null)
            {
                fjords = new float[n * n];
                for (int i = 0; i < fjords.Length; i++)
                {
                    fjords[i] = !sim.IsSea[i] && sim.Heights[i] < -FjordDepth ? 1 : 0;
                }
            }

            float[] alluvium = null;
            if (Sediment)
            {
                // Rivers grade to the sea's surface in fjords as at the sea.
                var water = new bool[n * n];
                for (int i = 0; i < water.Length; i++)
                {
                    water[i] = sim.IsSea[i] || (fjords != null && fjords[i] > 0);
                }

                alluvium = Landscape.Sediment.Deposit(n, n, WideCell, sim.Heights, uplift, water, sim.Pinned, Incision, Aridity == null ? null : DrynessGrid(n, originX, originZ, WideCell));
            }

            Interlocked.Increment(ref windowsBuilt);
            Interlocked.Add(ref windowMilliseconds, clock.ElapsedMilliseconds);
            return new Grid(n, originX, originZ, sim.Heights, null, seed, fjords, alluvium);
        }

        private Grid BuildTile(int tx, int tz)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int n = TileCore + 2 * TileHalo;
            double originX = ((double)tx * TileCore - TileHalo) * TileCell;
            double originZ = ((double)tz * TileCore - TileHalo) * TileCell;
            var wide = new float[n * n];
            var fjord = new bool[n * n];
            float[] alluvium = Sediment ? new float[n * n] : null;
            var sim = new LandscapeSimulation(n, n, TileCell);
            bool[] sea = seaMask(originX, originZ, TileCell, n);
            sim.IceLine = Glaciers == null ? null : new float[n * n];
            sim.LowestBed = LowestBeds(n, originX, originZ, TileCell);
            float[] dryness = Aridity == null ? null : DrynessGrid(n, originX, originZ, TileCell);
            if (dryness != null)
            {
                sim.Runoff = new float[n * n];
                for (int i = 0; i < dryness.Length; i++)
                {
                    sim.Runoff[i] = Landscape.Aridity.RunoffShare(dryness[i]);
                }
            }

            // Each corner reads only its own place, so rows are read side by side (here and below).
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    double bx = originX + x * TileCell;
                    double bz = originZ + z * TileCell;
                    wide[i] = (float)WideAt(bx, bz);
                    if (alluvium != null && !sea[i])
                    {
                        alluvium[i] = (float)WideAlluviumAt(bx, bz);
                    }
                    // The wide layer's glaciers carved this below sea level: the tile keeps the fjord's floor as the wide
                    // layer made it, and streams run into it as into the sea.
                    double fjordShare = Glaciers == null || sea[i] ? 0 : WideFjordAt(bx, bz);
                    fjord[i] = wide[i] < 0 && fjordShare > 0;
                    sim.IsSea[i] = sea[i];
                    sim.Uplift[i] = (float)(UpliftPerStep * UpliftRateAt(bx, bz));
                    sim.Erodibility[i] = Erodibility(bx, bz, true);
                    if (sim.IceLine != null)
                    {
                        sim.IceLine[i] = Glaciers.IceLineAt(bx, bz);
                    }
                    if (DryLand && !sea[i] && !fjord[i])
                    {
                        wide[i] = Math.Max(wide[i], DryLandFloor);
                    }
                }
            });

            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    double bx = originX + x * TileCell;
                    double bz = originZ + z * TileCell;

                    // Rough the start more on steep wide-layer slopes, so faces break into gullies instead of staying smooth planes.
                    double gx = wide[z * n + Math.Min(n - 1, x + 1)] - wide[z * n + Math.Max(0, x - 1)];
                    double gz = wide[Math.Min(n - 1, z + 1) * n + x] - wide[Math.Max(0, z - 1) * n + x];
                    double slope = Math.Sqrt(gx * gx + gz * gz) * WideCell / (2.0 * TileCell);
                    double rough = 25 * (0.3 + Math.Min(3, slope / 10));
                    double noise = ValueNoise.Sample(seed + 6, bx, bz, 512) - 0.5 + 0.5 * (ValueNoise.Sample(seed + 7, bx, bz, 192) - 0.5);
                    sim.Heights[i] = sim.IsSea[i] ? SeaFloor : (float)(wide[i] + rough * noise);
                    if (fjord[i])
                    {
                        sim.Pinned[i] = true;
                        sim.Heights[i] = wide[i];
                    }
                    else if (!sim.IsSea[i] && (x == 0 || z == 0 || x == n - 1 || z == n - 1))
                    {
                        sim.Pinned[i] = true;
                        sim.Heights[i] = wide[i];
                    }
                }
            });

            Run(sim, TileSteps, TileDiffusion, 0.05, pace);
            float[] ice = sim.Ice;

            // The tile's own glaciers carve too: valleys they filled with ice may end below sea level (see below).
            bool[] iced = Glaciers == null ? null : new bool[n * n];
            for (int i = 0; iced != null && i < n * n; i++)
            {
                iced[i] = sim.Ice[i] > 0;
            }

            // Keep the wide layer's shape and take only the finer detail from the tile run, so tiles agree with each other.
            float[] coarse = BoxBlur(sim.Heights, n, DetailCells);
            for (int i = 0; i < n * n; i++)
            {
                if (!sim.IsSea[i] && !fjord[i])
                {
                    // Sediment lies smooth: fans and filled valley floors keep little of the hills' detail.
                    float detail = sim.Heights[i] - coarse[i];
                    if (alluvium != null && alluvium[i] > 0)
                    {
                        detail *= (float)(1 - SedimentSmoothing * Math.Min(1, alluvium[i] / SmoothDepth));
                    }

                    sim.Heights[i] = wide[i] + detail;
                }
            }

            // Scarps rise before the settling steps, so the tile's streams cut down through them.
            bool[] scarped = null;
            if (Scarps != null)
            {
                var water = new bool[n * n];
                var outlet = new bool[n * n];
                for (int i = 0; i < water.Length; i++)
                {
                    water[i] = sim.IsSea[i] || fjord[i];
                    outlet[i] = sim.IsSea[i] || sim.Pinned[i];
                }

                scarped = Scarps.Raise(n, originX, originZ, TileCell, sim.Heights, outlet, water, sim.Erodibility);
            }

            Array.Clear(sim.Uplift);
            float[] iceLine = sim.IceLine;
            sim.IceLine = null;

            // Fjords are held through the settling steps, or they would silt up like lakes to their lowest rim.
            float[] fjords = Glaciers == null ? null : Drown(sim, n, fjord, iced);
            Run(sim, SettleSteps, TileDiffusion, 0.3, pace);
            for (int i = 0; fjords != null && i < n * n; i++)
            {
                if (!sim.IsSea[i])
                {
                    sim.Heights[i] = fjords[i] > 0 ? Math.Max(sim.Heights[i], SeaFloor) : Math.Max(sim.Heights[i], 0);
                }
            }

            float[] filled = sim.Filled;
            float[] forms = null;
            float[] basins = null;
            float[] basinFloors = null;
            if (GlacialForms)
            {
                // Cirques, hanging valleys and moraines, only where no neighbouring tile blends in, so each is whole.
                var outlet = new bool[n * n];
                for (int i = 0; i < outlet.Length; i++)
                {
                    outlet[i] = sim.IsSea[i] || sim.Pinned[i];
                }

                int margin = TileBlend / 2;
                forms = GlacialLandforms.Shape(n, originX, originZ, TileCell, sim.Heights, outlet, iceLine, ice, seed, TileHalo + margin, TileHalo + TileCore - margin, scarped, ConfinedHangs);
                FlowRouting.Route(n, n, sim.Heights, outlet, false, null, out filled, out _, out _);
            }

            if (Lakes)
            {
                // Basins dug behind sills hold lakes; only where no neighbouring tile blends in, so each lake is whole.
                var outlet = new bool[n * n];
                for (int i = 0; i < outlet.Length; i++)
                {
                    outlet[i] = sim.IsSea[i] || sim.Pinned[i];
                }

                int margin = TileBlend / 2;
                Landscape.Lakes.Dig(n, originX, originZ, TileCell, sim.Heights, outlet, Glaciers != null ? ice : null, seed, TileHalo + margin, TileHalo + TileCore - margin, DeepLakes ? Landscape.Lakes.DeepGain : 1, LakeBowls, dryness, scarped, RoundLakes);
                float[] levels = null;
                if (ClosedBasins)
                {
                    // Dry land's closed basins: their water (if any) stands below the sill, so it never flows out.
                    basins = Landscape.Basins.Close(n, originX, originZ, TileCell, sim.Heights, outlet, dryness, sim.Runoff, seed, TileHalo + margin, TileHalo + TileCore - margin, out levels, out basinFloors, scarped, RoundLakes);
                }

                FlowRouting.Route(n, n, sim.Heights, outlet, false, null, out filled, out _, out _);
                if (basins != null)
                {
                    for (int i = 0; i < filled.Length; i++)
                    {
                        if (basins[i] > 0)
                        {
                            filled[i] = Math.Max(sim.Heights[i], levels[i]);
                        }
                    }
                }

                for (int i = 0; scarped != null && i < filled.Length; i++)
                {
                    // A hollow the land kept beside a scarp's face is silted up to its rim: drawn together at the face,
                    // its water would stand as a wall.
                    if (scarped[i] && !sim.IsSea[i] && !sim.Pinned[i])
                    {
                        sim.Heights[i] = Math.Max(sim.Heights[i], filled[i]);
                    }
                }

                if (LakeBowls)
                {
                    Landscape.Lakes.Bowl(n, sim.Heights, filled, LakeDepth);
                }
            }

            Interlocked.Increment(ref tilesBuilt);
            Interlocked.Add(ref tileMilliseconds, clock.ElapsedMilliseconds);
            return new Grid(n, originX, originZ, sim.Heights, filled, seed, fjords, alluvium, GlacialForms ? ice : null, forms, basins, dryness, basinFloors);
        }

        /// <summary>How dry the land is at each corner of a square grid (see <see cref="Landscape.Aridity"/>), or null without <see cref="Aridity"/>.</summary>
        private float[] DrynessGrid(int n, double originX, double originZ, int cell)
        {
            if (Aridity == null)
            {
                return null;
            }

            var result = new float[n * n];
            BackgroundWork.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    result[z * n + x] = (float)Aridity.DrynessAt(originX + (double)x * cell, originZ + (double)z * cell);
                }
            });

            return result;
        }

        /// <summary>
        /// Floods a tile's glacial valleys: land below sea level that the wide layer made fjord, or that lay under the
        /// tile's ice and ended below sea level, and that the sea reaches through such land, is fjord. All other land
        /// is to be kept at or above sea level, as the dry land of every own-terrain world is read anyway (land the
        /// tile's detail left a little below sea level beside a fjord would otherwise read as part of it). Fjord corners
        /// are pinned: their floor is held as it is.
        /// </summary>
        /// <returns>1 at fjord corners, else 0.</returns>
        private static float[] Drown(LandscapeSimulation sim, int n, bool[] fjord, bool[] iced)
        {
            var result = new float[n * n];
            var queue = new System.Collections.Generic.Queue<int>();
            bool Candidate(int i) => !sim.IsSea[i] && (fjord[i] || (iced[i] && sim.Heights[i] < -FjordDepth && (sim.LowestBed == null || sim.LowestBed[i] < -FjordDepth)));
            for (int i = 0; i < n * n; i++)
            {
                if (sim.IsSea[i] || (fjord[i] && sim.Heights[i] < 0))
                {
                    queue.Enqueue(i);
                    result[i] = sim.IsSea[i] ? 0 : 1;
                }
            }

            var seen = new bool[n * n];
            foreach (int i in queue)
            {
                seen[i] = true;
            }

            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % n;
                int z = i / n;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0);
                    int nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= n || nz >= n)
                    {
                        continue;
                    }

                    int k = nz * n + nx;
                    if (!seen[k] && Candidate(k))
                    {
                        seen[k] = true;
                        result[k] = 1;
                        queue.Enqueue(k);
                    }
                }
            }

            for (int i = 0; i < n * n; i++)
            {
                if (result[i] > 0)
                {
                    sim.Pinned[i] = true;
                    sim.Heights[i] = Math.Max(sim.Heights[i], SeaFloor);
                }
            }

            return result;
        }

        /// <summary>Runs a simulation for the given number of original steps, at this world's pace.</summary>
        private static void Run(LandscapeSimulation sim, int steps, double diffusion, double silting, int pace)
        {
            if (pace > 1)
            {
                for (int i = 0; i < sim.Uplift.Length; i++)
                {
                    sim.Uplift[i] *= pace;
                }

                silting = 1 - Math.Pow(1 - silting, pace);
            }

            sim.Run((steps + pace - 1) / pace, Incision * pace, diffusion * pace, silting, SeaFloor);
        }

        /// <summary>How fast the land rises at a block position, 1 where the plates' relative rate is 1.</summary>
        private double UpliftRateAt(double x, double z)
        {
            double rate = plates.UpliftAt(x, z);
            return continents == null ? rate : rate * continents.UpliftShareAt(x, z) + continents.UplandRateAt(x, z);
        }

        /// <summary>The rock's erodibility at a block position; <paramref name="fine"/> on grids fine enough to resolve fold bands.</summary>
        private float Erodibility(double x, double z, bool fine)
        {
            if (Bedrock != null)
            {
                return Bedrock.ErodibilityAt(x, z, fine);
            }

            return (float)(0.6 + 0.8 * ValueNoise.Sample(seed + 77, x, z, 6000));
        }

        private static float[] BoxBlur(float[] values, int n, int radius)
        {
            var across = new float[values.Length];
            var result = new float[values.Length];
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    double sum = 0;
                    for (int d = -radius; d <= radius; d++)
                    {
                        sum += values[z * n + Math.Clamp(x + d, 0, n - 1)];
                    }

                    across[z * n + x] = (float)(sum / (2 * radius + 1));
                }
            }

            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    double sum = 0;
                    for (int d = -radius; d <= radius; d++)
                    {
                        sum += across[Math.Clamp(z + d, 0, n - 1) * n + x];
                    }

                    result[z * n + x] = (float)(sum / (2 * radius + 1));
                }
            }

            return result;
        }

        /// <summary>Somewhere built grids are kept between sessions; both calls may come from several threads at once.</summary>
        public interface IGridStore
        {
            /// <summary>The arrays saved under a key, each of the given length, or null if there are none (or they are unreadable).</summary>
            float[][] Load(string key, int length);

            /// <summary>Saves arrays under a key; failures are the store's to report, never the caller's.</summary>
            void Save(string key, float[][] arrays);
        }

        /// <summary>One simulated square: heights (and lake surfaces) at cell corners, read with smooth interpolation.</summary>
        private sealed class Grid
        {
            private readonly Retried<ValleyNetwork> valleys;

            public Grid(int size, double originX, double originZ, float[] heights, float[] filled, int seed, float[] fjords = null, float[] alluvium = null, float[] ice = null, float[] forms = null, float[] basins = null, float[] dryness = null, float[] basinFloors = null)
            {
                Basins = basins;
                BasinFloors = basinFloors;
                bool[] sinks = null;
                if (basins != null)
                {
                    sinks = new bool[basins.Length];
                    for (int i = 0; i < basins.Length; i++)
                    {
                        sinks[i] = basins[i] >= (float)Landscape.Basins.Part.Playa;
                    }
                }

                Ice = ice;
                Forms = forms;
                Fjords = fjords;
                Alluvium = alluvium;
                Size = size;
                OriginX = originX;
                OriginZ = originZ;
                Heights = heights;
                Filled = filled;
                valleys = new Retried<ValleyNetwork>(() => ValleyNetwork.Build(size, TileCell, heights, filled, SeaFloor, (x, z) => Smooth(heights, x, z), originX, originZ, seed, alluvium, dryness, sinks));
            }

            /// <summary>The square's streams, traced on first use (tiles only: wide windows are never shaped).</summary>
            public ValleyNetwork Valleys => valleys.Value;

            public int Size { get; }

            public double OriginX { get; }

            public double OriginZ { get; }

            public float[] Heights { get; }

            public float[] Filled { get; }

            /// <summary>
            /// The highest lake level among the corners of the cell holding a point (corners whose filled level stands at
            /// least <see cref="LakeDepth"/> over their ground), or negative infinity where none holds a lake.
            /// </summary>
            public double LakeLevel(double x, double z)
            {
                if (Filled == null)
                {
                    return double.NegativeInfinity;
                }

                x = Math.Clamp(x, 0, Size - 1.0001);
                z = Math.Clamp(z, 0, Size - 1.0001);
                int x0 = (int)x;
                int z0 = (int)z;
                double level = double.NegativeInfinity;
                for (int dz = 0; dz <= 1; dz++)
                {
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        int i = (z0 + dz) * Size + x0 + dx;
                        if (Filled[i] > Heights[i] + LakeDepth)
                        {
                            level = Math.Max(level, Filled[i]);
                        }
                    }
                }

                return level;
            }

            /// <summary>With glacial landforms (tiles only): the ice-age ice's thickness at each corner, in simulated blocks.</summary>
            public float[] Ice { get; }

            /// <summary>With glacial landforms (tiles only): the <see cref="GlacialLandforms.Form"/> each corner is part of.</summary>
            public float[] Forms { get; }

            /// <summary>With closed basins (tiles only): the <see cref="Landscape.Basins.Part"/> each corner is.</summary>
            public float[] Basins { get; }

            /// <summary>With closed basins (tiles only): the level of the flat floor of the basin each corner lies in.</summary>
            public float[] BasinFloors { get; }

            /// <summary>With glaciers: 1 at corners that are fjord (see <see cref="ShapedWithFjords"/>), else 0.</summary>
            public float[] Fjords { get; }

            /// <summary>With sediment: thickness of the sediment rivers laid at each corner, in blocks (tiles keep the wide layer's).</summary>
            public float[] Alluvium { get; }

            public double Linear(float[] values, double x, double z)
            {
                x = Math.Clamp(x, 0, Size - 1.0001);
                z = Math.Clamp(z, 0, Size - 1.0001);
                int x0 = (int)x;
                int z0 = (int)z;
                double fx = x - x0;
                double fz = z - z0;
                double top = values[z0 * Size + x0] * (1 - fx) + values[z0 * Size + x0 + 1] * fx;
                double bottom = values[(z0 + 1) * Size + x0] * (1 - fx) + values[(z0 + 1) * Size + x0 + 1] * fx;
                return top * (1 - fz) + bottom * fz;
            }

            /// <summary>Catmull-Rom interpolation: no visible creases along the cell lines, unlike straight lines between corners.</summary>
            public double Smooth(float[] values, double x, double z)
            {
                x = Math.Clamp(x, 1, Size - 2.0001);
                z = Math.Clamp(z, 1, Size - 2.0001);
                int x0 = (int)x;
                int z0 = (int)z;
                double fx = x - x0;
                double fz = z - z0;
                Span<double> rows = stackalloc double[4];
                for (int r = 0; r < 4; r++)
                {
                    int row = (z0 - 1 + r) * Size;
                    rows[r] = CatmullRom(values[row + x0 - 1], values[row + x0], values[row + x0 + 1], values[row + x0 + 2], fx);
                }

                return CatmullRom(rows[0], rows[1], rows[2], rows[3], fz);
            }

            private static double CatmullRom(double a, double b, double c, double d, double t)
            {
                return b + 0.5 * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
            }
        }
    }
}
