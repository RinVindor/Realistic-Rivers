using System;
using System.Collections.Concurrent;
using System.Linq;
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
    public sealed partial class LandscapeWorld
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
        private readonly bool boldRanges;
        private readonly Continents continents;
        private readonly SeaMask seaMask;
        private readonly CoastalRims.SeaCut seaCut;
        private readonly ConcurrentDictionary<long, Retried<Grid>> windows = new ConcurrentDictionary<long, Retried<Grid>>();
        private readonly ConcurrentDictionary<long, Retried<Grid>> tiles = new ConcurrentDictionary<long, Retried<Grid>>();
        private readonly ConcurrentDictionary<long, Retried<Grid>> regions = new ConcurrentDictionary<long, Retried<Grid>>();

        // Kept, because each block column read asks for these several times and would make new ones every time.
        private readonly Func<int, int, Grid> windowAt;
        private readonly Func<int, int, Grid> tileAt;
        private readonly Func<int, int, Grid> regionAt;
        private readonly Func<int, int, bool> windowReady;
        private readonly Func<int, int, bool> tileReady;
        private readonly Func<int, int, bool> regionReady;
        private long gridsLoaded;
        private long windowsBuilt;
        private long tilesBuilt;
        private long windowMilliseconds;
        private long tileMilliseconds;

        /// <param name="seed">World seed.</param>
        /// <param name="landformScale">The world's landform scale setting: plates and ranges grow wider with it.</param>
        /// <param name="seaMask">Where the open sea is; must be safe to call from several threads.</param>
        /// <param name="options">What the land is made of, or null for the oldest worlds' land.</param>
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
        /// <param name="aridity">
        /// How dry the land is (see <see cref="Landscape.Aridity"/>), or null for land shaped as if moist everywhere, as on
        /// worlds made before 0.9.42. On dry land less of the rain reaches the streams, so they wear the land more slowly
        /// and plateaus and escarpments stand; its rivers lay steeper, thicker fans; its valleys are narrow and steep-sided
        /// (canyons rather than floodplains); lakes that fill and spill are rare; and with <see cref="LandOptions.Lakes"/>, its
        /// basins close (see <see cref="Basins"/>): their rivers end in salt lakes or on dry playas.
        /// </param>
        /// <param name="scarps">
        /// Fault scarps, cuestas and escarpments (see <see cref="Landscape.Scarps"/>), raised in the tiles before their
        /// streams settle and drawn into steep faces as positions are read. Null gives the land of worlds made before
        /// 0.9.48: none.
        /// </param>
        /// <param name="seaCut">
        /// What the sea leaves of the ground (see <see cref="CoastalRims"/>), so lakes near the coast are held by land that
        /// stays dry; must be safe to call from several threads. Null levels lakes on the simulated land alone, as on
        /// worlds made before 0.9.67.
        /// </param>
        public LandscapeWorld(int seed, double landformScale, SeaMask seaMask, LandOptions options = null, Continents continents = null, Bedrock bedrock = null, Glaciers glaciers = null, Aridity aridity = null, Scarps scarps = null, CoastalRims.SeaCut seaCut = null)
        {
            options ??= new LandOptions();
            this.seed = seed;
            this.seaMask = seaMask;
            this.seaCut = seaCut;
            this.continents = continents;
            Bedrock = bedrock;
            Glaciers = glaciers;
            Aridity = aridity;
            Scarps = scarps;
            pace = Math.Max(1, options.Pace);
            widePace = Math.Max(1, options.WidePace);
            DryLand = options.OceanCoasts;
            Valleys = options.ValleyFloors;
            Sediment = options.Sediment;
            GlacialForms = glaciers != null && options.GlacialForms;
            ConfinedHangs = options.ConfinedHangs;
            Lakes = options.Lakes;
            DeepLakes = Lakes && options.DeepWater;
            LakeBowls = Lakes && options.LakeBowls;
            RoundLakes = Lakes && options.RoundLakes;
            LevelShores = Lakes && options.LevelShores;
            Regional = options.Regional;
            boldRanges = options.BoldRanges;
            plates = new Plates(seed, landformScale, options.Regional);
            windowAt = WindowAt;
            tileAt = TileAt;
            regionAt = RegionGridAt;
            windowReady = (gx, gz) => Ready(windows, gx, gz);
            tileReady = (gx, gz) => Ready(tiles, gx, gz);
            regionReady = (gx, gz) => Ready(regions, gx, gz);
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

        /// <summary>Whether land beside lakes stands no lower than their water (see <see cref="LandOptions.LevelShores"/>).</summary>
        public bool LevelShores { get; }

        /// <summary>How dry the land is, or null where it is shaped as if moist everywhere (see the constructor).</summary>
        public Aridity Aridity { get; }

        /// <summary>Whether dry land's basins close (see <see cref="Basins"/>): needs <see cref="Aridity"/> and <see cref="Lakes"/>.</summary>
        public bool ClosedBasins => Aridity != null && Lakes;

        /// <summary>Whether rivers lay down sediment (see the constructor).</summary>
        public bool Sediment { get; }

        /// <summary>Whether lake basins are dug deeper (see the constructor).</summary>
        public bool DeepLakes { get; }

        /// <summary>Whether deep basins keep a sloping bed (see <see cref="LandOptions.LakeBowls"/>).</summary>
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
            (double ground, double lake, double relief, double fjord, _, _) = ShapedWithShores(x, z);
            return (ground, lake, relief, fjord);
        }

        /// <summary>
        /// <see cref="ShapedWithFjords"/>, and the level of the lake whose shore may be near (with
        /// <see cref="LevelShores"/>), in blocks above sea level, or negative infinity where there is none, and the
        /// ground's height above the water it drains to (see <see cref="ValleyNetwork.WaterBelow"/>).
        /// </summary>
        public (double Ground, double Lake, double Relief, double Fjord, double Shore, double AboveWater) ShapedWithShores(double x, double z)
        {
            (x, z) = Warped(x, z);
            return BlendAll(x, z, TileCell, TileCore, TileBlend, tileAt, tileReady, true);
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

        /// <summary>
        /// Share of the sand that streams' floods leave at a block position (see <see cref="ValleyNetwork.SandLeft"/>), and
        /// how far out of the valleys it lies (see <see cref="ValleyNetwork.OutOfValley"/>), blended across tiles as their
        /// heights are; both 1 where valleys are not shaped.
        /// </summary>
        public (double SandLeft, double OutOfValley) ValleyEdgeAt(double x, double z)
        {
            if (!Valleys)
            {
                return (1, 1);
            }

            (x, z) = Warped(x, z);
            double span = (double)TileCell * TileCore;
            double half = TileCell * TileBlend / 2.0;
            int gx = (int)Math.Floor(x / span);
            int gz = (int)Math.Floor(z / span);
            double sand = 0;
            double outside = 0;
            double total = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                double wz = Weight(z - (gz + dz) * span, span, half);
                for (int dx = -1; dx <= 1; dx++)
                {
                    double weight = wz <= 0 ? 0 : wz * Weight(x - (gx + dx) * span, span, half);
                    if (weight > 0)
                    {
                        Grid g = TileAt(gx + dx, gz + dz);
                        double lx = (x - g.OriginX) / TileCell;
                        double lz = (z - g.OriginZ) / TileCell;
                        sand += weight * g.Valleys.SandLeft(lx, lz);
                        outside += weight * g.Valleys.OutOfValley(lx, lz);
                        total += weight;
                    }
                }
            }

            return (sand / total, outside / total);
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
            return BlendAll(x, z, WideCell, WideCore, WideBlend, windowAt, windowReady, false).Ground;
        }

        private (double Ground, double Lake, double Relief, double Fjord, double Shore, double AboveWater) BlendAll(double x, double z, int cell, int core, int blend, Func<int, int, Grid> grid, Func<int, int, bool> ready, bool smooth)
        {
            double relief = 0;
            double aboveWater = 0;
            double fjord = 0;
            double span = (double)cell * core;
            double half = cell * blend / 2.0;
            int gx = (int)Math.Floor(x / span);
            int gz = (int)Math.Floor(z / span);
            double ground = 0;
            double lake = 0;
            double shore = 0;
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
                    double near = double.NegativeInfinity;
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

                        if (LevelShores)
                        {
                            // Between corners that stand at a lake's level or higher the land does not dip below it: the
                            // smooth curve and the valleys do, and the water would end at the cell's edge there.
                            near = g.LakeLevelNearby(lx, lz);
                            if (near > h && g.Linear(g.Heights, lx, lz) >= near)
                            {
                                h = near;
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
                    shore += wx * wz * near;
                    if (smooth && g.Fjords != null)
                    {
                        fjord += wx * wz * g.Linear(g.Fjords, lx, lz);
                    }

                    relief += wx * wz * r;
                    aboveWater += wx * wz * (smooth && Valleys ? Math.Max(0, h - g.Valleys.WaterBelow(lx, lz)) : ValleyNetwork.OpenRelief);
                    total += wx * wz;
                }
            }

            return (ground / total, lake / total, relief / total, fjord / total, shore / total, aboveWater / total);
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

            BuildTogether(needed.Slice(0, count).ToArray(), grid);
        }

        /// <summary>Apart from <see cref="PrepareTogether"/>, for the same reason as <see cref="MakeWindow"/>.</summary>
        private static void BuildTogether(int[] cells, Func<int, int, Grid> grid)
        {
            BackgroundWork.For(0, cells.Length / 2, k => grid(cells[2 * k], cells[2 * k + 1]));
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
                    return new Grid(size, originX, originZ, stored[0], filled, seed, fjords, alluvium, iceLayer, formLayer, basinParts, window ? null : DrynessGrid(size, originX, originZ, cell), basinFloors, LevelShores);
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
                    // The oldest go first: taken in the dictionary's own order, two grids in use at once could push each other out over and over.
                    foreach ((long old, _) in cache.ToArray().OrderBy(kept => kept.Value.Since))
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

        /// <summary>Somewhere built grids are kept between sessions; both calls may come from several threads at once.</summary>
        public interface IGridStore
        {
            /// <summary>The arrays saved under a key, each of the given length, or null if there are none (or they are unreadable).</summary>
            float[][] Load(string key, int length);

            /// <summary>Saves arrays under a key; failures are the store's to report, never the caller's.</summary>
            void Save(string key, float[][] arrays);
        }
    }
}
