using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Rain that follows the land. The world's prevailing wind (<see cref="Dunes.PrevailingWind"/>) takes up moisture over
    /// the sea and carries it inland, losing it as it goes: slowly over flat land, quickly where a range makes it climb.
    /// So coasts the wind blows onto are wet, the windward sides of ranges are the wettest, the land behind them lies in
    /// a dry rain shadow, and it grows drier with distance from the sea.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A simple moisture budget along the wind, in the spirit of the linear model of orographic precipitation of Smith and
    /// Barstad (2004), Journal of the Atmospheric Sciences 61(12), 1377-1391 (rain grows with the moisture in the air and
    /// how fast the land lifts it; sinking air is dry), with part of the rain on land returning to the air (moisture
    /// recycling: Eltahir and Bras 1996, Reviews of Geophysics 34(3), 367-378). Distances and strengths are scaled down to
    /// game distances and tuned on maps, not taken from the sources.
    /// </para>
    /// <para>
    /// How high the land stands is read from the plates' uplift (<see cref="Plates.UpliftAt"/>), which decides where the
    /// ranges are, never from the finished land: the finished land is itself shaped by how dry it is
    /// (<see cref="Aridity"/>), so reading it here would go round in a circle. A pure function of position and seed; safe to
    /// call from several threads.
    /// </para>
    /// </remarks>
    public sealed class Rainfall
    {
        /// <summary>Spacing of the points rain and ground are worked out at, in blocks; read smoothly between them.</summary>
        public const int Cell = 1024;

        /// <summary>How far upwind the air is followed, in cells (about 49 km): by then its earlier history has worn off.</summary>
        public const int Fetch = 48;

        /// <summary>Distance over open sea, in blocks, in which dry air makes up about two thirds of its missing moisture.</summary>
        public const double SeaRecharge = 6000;

        /// <summary>Distance over flat land, in blocks, in which moist air loses about two thirds of what it can lose there.</summary>
        public const double LandDrying = 30000;

        /// <summary>
        /// Moisture the air settles at far inland, on a world with plenty of sea, as a share of sea air's: rain that falls on
        /// land partly evaporates and falls again.
        /// </summary>
        public const double InlandMoisture = 0.36;

        /// <summary>The same on a world that is all land, whose air has no sea to draw on.</summary>
        public const double AllLandMoisture = 0.5;

        /// <summary>Land share up to which <see cref="InlandMoisture"/> holds; above it the moisture rises to <see cref="AllLandMoisture"/>.</summary>
        public const double PlentyOfSea = 0.7;

        /// <summary>How much moisture climbing takes out of the air, per unit of height climbed (a high coastal range is about 1 high).</summary>
        public const double ClimbLoss = 2.4;

        /// <summary>How much more rain falls where the land rises along the wind, per unit of height per <see cref="SlopeRun"/>.</summary>
        public const double ClimbRain = 2.0;

        /// <summary>How much rain fails where the air sinks behind high ground, per unit of height per <see cref="SlopeRun"/>.</summary>
        public const double SinkDrying = 2.2;

        /// <summary>Uplift up to which land is lowland that the air crosses without climbing.</summary>
        public const double LowlandUplift = 0.3;

        /// <summary>Distance along the wind, in blocks, the land's rise is measured over.</summary>
        public const double SlopeRun = 3 * Cell;

        /// <summary>
        /// How wet sea air over flat ground is, before rain levels off towards the wettest the game knows: rain of w comes
        /// out as 1 - e^-w of the game's 0 to 255, so this gives about three quarters of it.
        /// </summary>
        public const double SeaAirRain = 1.55;

        /// <summary>
        /// How much wetter or drier than usual whole regions are, either way, as a share: storms keep to tracks, so some
        /// country far from any range or sea gets more of them than the rest.
        /// </summary>
        public const double StormShare = 0.9;

        /// <summary>Length scale, in blocks, of the storm tracks' pattern.</summary>
        public const double StormWavelength = 26000;

        /// <summary>Angle, in radians, between the three winds that are averaged, so ranges cast soft shadows, not streaks.</summary>
        public const double WindSpread = 0.4;

        /// <summary>Share of the game's own rain noise that is kept on top, for patches of wetter and drier ground.</summary>
        public const double LocalShare = 0.25;

        /// <summary>Rain, 0 to 255, from which a coast counts as wet (see <see cref="IsWetCoast"/>).</summary>
        public const double WetCoastRain = 170;

        /// <summary>Farthest a wet coast reaches inland, in blocks.</summary>
        public const double CoastReach = 4000;

        /// <summary>Rain, 0 to 255, up to which land behind high ground counts as a rain shadow (see <see cref="IsRainShadow"/>).</summary>
        public const double ShadowRain = 80;

        /// <summary>How many times wetter than the shadow the land across the high ground must be.</summary>
        public const double ShadowContrast = 1.6;

        /// <summary>How far upwind the wetter side of the high ground is looked for, in blocks.</summary>
        public const double ShadowReach = 9000;

        private const int ChunkSide = 16;

        private readonly Plates plates;
        private readonly Continents continents;
        private readonly int seed;
        private readonly double rainScale;
        private readonly bool boldRanges;
        private readonly double inlandMoisture;
        private readonly (double X, double Z)[] winds;
        private readonly double seaStep;
        private readonly double landStep;
        private readonly ConcurrentDictionary<long, Retried<Ground[]>> grounds = new ConcurrentDictionary<long, Retried<Ground[]>>();
        private readonly ConcurrentDictionary<long, Retried<float[]>> rains = new ConcurrentDictionary<long, Retried<float[]>>();

        /// <summary><see cref="BuildGround"/> and <see cref="BuildRain"/>, made once: naming the method makes a new object each time.</summary>
        private readonly Func<int, int, Ground> buildGround;

        private readonly Func<int, int, float> buildRain;

        /// <param name="plates">The world's plates, for where the ranges stand.</param>
        /// <param name="continents">The land and sea made from them.</param>
        /// <param name="seed">World seed: sets the prevailing wind.</param>
        /// <param name="landcover">Share of the world that is land, 0 to 1 (the game's landcover world setting).</param>
        /// <param name="rainScale">The game's precipitation world setting, 1 by default.</param>
        /// <param name="boldRanges">Whether ranges stand inland too (see <see cref="LandOptions.BoldRanges"/>).</param>
        public Rainfall(Plates plates, Continents continents, int seed, double landcover, double rainScale = 1, bool boldRanges = false)
        {
            this.plates = plates ?? throw new ArgumentNullException(nameof(plates));
            this.continents = continents ?? throw new ArgumentNullException(nameof(continents));
            this.seed = seed;
            this.rainScale = Math.Max(0, rainScale);
            this.boldRanges = boldRanges;
            buildGround = BuildGround;
            buildRain = BuildRain;
            double dryWorld = Math.Clamp((landcover - PlentyOfSea) / (1 - PlentyOfSea), 0, 1);
            inlandMoisture = InlandMoisture + (AllLandMoisture - InlandMoisture) * dryWorld;
            seaStep = 1 - Math.Exp(-Cell / SeaRecharge);
            landStep = 1 - Math.Exp(-Cell / LandDrying);
            Wind = Dunes.PrevailingWind(seed);
            double angle = Math.Atan2(Wind.Z, Wind.X);
            winds = new (double X, double Z)[3];
            for (int i = 0; i < winds.Length; i++)
            {
                double turned = angle + (i - 1) * WindSpread;
                winds[i] = (Math.Cos(turned), Math.Sin(turned));
            }
        }

        /// <summary>Direction the prevailing wind blows towards, as a unit vector (x, z): the same wind that shapes the dunes.</summary>
        public (double X, double Z) Wind { get; }

        /// <summary>
        /// The region's rain at a block position, 0 to 255 as the game's climate map holds it: what the land and the wind
        /// make of it, without the local patches of <see cref="LocalRain"/>.
        /// </summary>
        public double RainAt(double x, double z)
        {
            double fx = x / Cell;
            double fz = z / Cell;
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            double top = RainPoint(x0, z0) * (1 - tx) + RainPoint(x0 + 1, z0) * tx;
            double bottom = RainPoint(x0, z0 + 1) * (1 - tx) + RainPoint(x0 + 1, z0 + 1) * tx;
            return top * (1 - tz) + bottom * tz;
        }

        /// <summary>
        /// The rain the game's climate map gets at a block position, 0 to 255: <see cref="RainAt"/> with a share of the
        /// game's own rain there (noise that changes every few hundred blocks) laid over it.
        /// </summary>
        public int LocalRain(double x, double z, int gameRain)
        {
            double patch = LocalShare * (gameRain - 127.5 * Math.Min(1, rainScale));
            return (int)Math.Round(Math.Clamp(RainAt(x, z) + patch, 0, 255));
        }

        /// <summary>Whether a position lies on a wet coast: land near the open sea with plenty of rain.</summary>
        public bool IsWetCoast(double x, double z)
        {
            return continents.SeaValueAt(x, z) == 0 && continents.InlandDistanceAt(x, z) <= CoastReach && RainAt(x, z) >= WetCoastRain;
        }

        /// <summary>Whether a position lies in a rain shadow: dry land with much wetter land close by upwind.</summary>
        public bool IsRainShadow(double x, double z)
        {
            double rain = RainAt(x, z);
            if (rain > ShadowRain || continents.SeaValueAt(x, z) > 0)
            {
                return false;
            }

            for (double back = Cell; back <= ShadowReach; back += Cell)
            {
                double upwindX = x - back * Wind.X;
                double upwindZ = z - back * Wind.Z;
                if (continents.SeaValueAt(upwindX, upwindZ) == 0 && RainAt(upwindX, upwindZ) >= ShadowContrast * rain)
                {
                    return true;
                }
            }

            return false;
        }

        private float RainPoint(int cellX, int cellZ)
        {
            return Lookup(rains, cellX, cellZ, buildRain);
        }

        private Ground GroundPoint(int cellX, int cellZ)
        {
            return Lookup(grounds, cellX, cellZ, buildGround);
        }

        /// <summary>One point of a lattice kept in squares of <see cref="ChunkSide"/> points, each square built once when first read.</summary>
        private static T Lookup<T>(ConcurrentDictionary<long, Retried<T[]>> squares, int cellX, int cellZ, Func<int, int, T> build)
        {
            int squareX = cellX >> 4;
            int squareZ = cellZ >> 4;
            long key = CellKey.Of(squareX, squareZ);
            if (!squares.TryGetValue(key, out Retried<T[]> square))
            {
                square = squares.GetOrAdd(key, NewSquare(squareX, squareZ, build));
            }

            return square.Value[(cellZ - squareZ * ChunkSide) * ChunkSide + (cellX - squareX * ChunkSide)];
        }

        /// <summary>Apart from <see cref="Lookup"/>, which runs millions of times and makes nothing when the square is there.</summary>
        private static Retried<T[]> NewSquare<T>(int squareX, int squareZ, Func<int, int, T> build)
        {
            return new Retried<T[]>(() =>
            {
                var points = new T[ChunkSide * ChunkSide];
                for (int i = 0; i < points.Length; i++)
                {
                    points[i] = build(squareX * ChunkSide + i % ChunkSide, squareZ * ChunkSide + i / ChunkSide);
                }

                return points;
            });
        }

        private Ground BuildGround(int cellX, int cellZ)
        {
            double x = (double)cellX * Cell;
            double z = (double)cellZ * Cell;
            double land = 1 - Math.Clamp((double)continents.SeaValueAt(x, z) / Continents.OpenSeaValue, 0, 1);

            // Inland the ranges rise more slowly but also wear down less, so they stand lower than on the coast by about the
            // square root of that share (measured on simulated land). Air crosses lowland without being lifted much.
            if (land > 0 && boldRanges)
            {
                (double interior, double belts) = plates.BoldRatesAt(x, z);
                double rise = interior * Math.Sqrt(continents.UpliftShareAt(x, z)) + belts * Math.Sqrt(continents.RangeShareAt(x, z));
                return new Ground((float)(land * Math.Max(0, rise - LowlandUplift) / (1 - LowlandUplift)), (float)land);
            }

            double range = land <= 0 ? 0 : Math.Max(0, plates.UpliftAt(x, z) - LowlandUplift) / (1 - LowlandUplift);
            double height = range <= 0 ? 0 : land * range * Math.Sqrt(continents.UpliftShareAt(x, z));
            return new Ground((float)height, (float)land);
        }

        private float BuildRain(int cellX, int cellZ)
        {
            double sum = 0;
            foreach ((double windX, double windZ) in winds)
            {
                sum += RainUnder(cellX, cellZ, windX, windZ);
            }

            double storms = 1 + 2 * StormShare * (ValueNoise.Sample(seed + 1601, (double)cellX * Cell, (double)cellZ * Cell, StormWavelength) - 0.5);
            return (float)Math.Clamp(255 * rainScale * (1 - Math.Exp(-storms * sum / winds.Length)), 0, 255);
        }

        /// <summary>How wet a lattice point is under one wind (see <see cref="SeaAirRain"/>): the air followed from far upwind to the point, then what falls there.</summary>
        private double RainUnder(int cellX, int cellZ, double windX, double windZ)
        {
            double moisture = inlandMoisture;
            double before = Read(cellX - Fetch * windX, cellZ - Fetch * windZ).Height;
            for (int step = Fetch - 1; step >= 0; step--)
            {
                Ground here = Read(cellX - step * windX, cellZ - step * windZ);

                // Air drier than the ground can keep it takes moisture up again, over land too.
                moisture += here.Land * (inlandMoisture - moisture) * landStep + (1 - here.Land) * (1 - moisture) * seaStep;
                moisture *= Math.Exp(-ClimbLoss * Math.Max(0, here.Height - before));
                before = here.Height;
            }

            // Drops drift on while they fall, so the slope is measured mostly over the land just upwind.
            double run = SlopeRun / Cell;
            double rise = Read(cellX + windX, cellZ + windZ).Height - Read(cellX - (run - 1) * windX, cellZ - (run - 1) * windZ).Height;
            double lift = rise > 0 ? 1 + ClimbRain * rise : Math.Exp(SinkDrying * rise);
            return SeaAirRain * moisture * lift;
        }

        private Ground Read(double fx, double fz)
        {
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            Ground a = GroundPoint(x0, z0);
            Ground b = GroundPoint(x0 + 1, z0);
            Ground c = GroundPoint(x0, z0 + 1);
            Ground d = GroundPoint(x0 + 1, z0 + 1);
            double height = (a.Height * (1 - tx) + b.Height * tx) * (1 - tz) + (c.Height * (1 - tx) + d.Height * tx) * tz;
            double land = (a.Land * (1 - tx) + b.Land * tx) * (1 - tz) + (c.Land * (1 - tx) + d.Land * tx) * tz;
            return new Ground((float)height, (float)land);
        }

        /// <summary>What the air passes over at a lattice point.</summary>
        private readonly struct Ground
        {
            public Ground(float height, float land)
            {
                Height = height;
                Land = land;
            }

            /// <summary>How high the land stands above the lowland: 0 at sea and on lowland, about 1 on a high coastal range.</summary>
            public float Height { get; }

            /// <summary>1 on land, 0 on open sea, between in shallows along the shore.</summary>
            public float Land { get; }
        }
    }
}
