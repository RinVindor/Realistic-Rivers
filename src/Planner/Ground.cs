using System;

namespace RealisticRivers.Planner
{
    /// <summary>What the ground is at one block column: its height, whether salt water stands there, and its rain.</summary>
    public readonly struct GroundColumn
    {
        public GroundColumn(int height, bool saltWater, int rain)
            : this(height, saltWater, rain, height)
        {
        }

        /// <param name="lakeTop">Y of the top water block of a lake above sea level over the column, or <paramref name="height"/> where there is none.</param>
        /// <param name="closed">Whether the column is the floor or salt lake of a closed basin, where rivers end (see <see cref="Closed"/>).</param>
        public GroundColumn(int height, bool saltWater, int rain, int lakeTop, bool closed = false)
        {
            Height = height;
            SaltWater = saltWater;
            Rain = rain;
            LakeTop = Math.Max(height, lakeTop);
            Closed = closed;
        }

        /// <summary>
        /// A column of the mod's own land. The ocean map can reach in under land that stands well above the sea, where the
        /// terrain filler lays no sea water and keeps any lake; with <paramref name="wholeLakes"/> such land is not salt and
        /// its lake is known. Without it (worlds locked before 0.9.51) the ocean map alone makes it salt and hides the lake.
        /// </summary>
        /// <param name="oceanBlocks">The ocean map's depth at the column, in blocks.</param>
        /// <param name="seaWater">Whether water over the column is the sea's although the ocean map may call it land.</param>
        public static GroundColumn OnOwnLand(int height, int lakeTop, float oceanBlocks, bool seaWater, bool closed, int rain, int seaLevel, bool wholeLakes)
        {
            bool salt = seaWater || (oceanBlocks > 1f && (!wholeLakes || height < seaLevel));
            bool noLake = height < seaLevel - 1 || (wholeLakes ? seaWater : salt);
            return new GroundColumn(height, salt, rain, noLake ? height : lakeTop, closed && !salt);
        }

        /// <summary>
        /// Whether the column is the floor of a closed basin of dry land, or the salt lake on it: water that reaches it
        /// evaporates there instead of flowing on, so rivers end at it as at the sea (only the mod's own land has these).
        /// </summary>
        public bool Closed { get; }

        /// <summary>Y of the highest solid block, before erosion.</summary>
        public int Height { get; }

        /// <summary>True where the column is open ocean.</summary>
        public bool SaltWater { get; }

        /// <summary>Rain at the column, 0 to 255 as the game's climate map holds it.</summary>
        public int Rain { get; }

        /// <summary>
        /// Y of the top water block of a lake above sea level standing over the column (fresh water the ground itself
        /// holds, not the sea's), or <see cref="Height"/> where there is none. Only the mod's own land has such lakes;
        /// the game's ponds come later and are not known here.
        /// </summary>
        public int LakeTop { get; }

        /// <summary>Whether a lake above sea level stands over the column (see <see cref="LakeTop"/>).</summary>
        public bool InLake => LakeTop > Height;
    }

    /// <summary>
    /// The land rivers are planned on and chunks are filled from (see GLOSSARY.md). A world has one, chosen when its
    /// river settings are locked: the prediction of the game's own terrain, or the mod's own land. Every member may be
    /// called from any thread, and the same column always gives the same answer, whatever order columns are read in.
    /// </summary>
    public interface IGround
    {
        /// <summary>Y of the sea surface.</summary>
        int SeaLevel { get; }

        /// <summary>Width of the world along x, in blocks.</summary>
        int MapSizeX { get; }

        /// <summary>Width of the world along z, in blocks.</summary>
        int MapSizeZ { get; }

        /// <summary>
        /// Whether this ground offers the rock under it (see <see cref="FillErodibility"/>), so the planner cuts valleys
        /// into it before planning rivers. Land that already has its valleys offers none.
        /// </summary>
        bool Erodible { get; }

        /// <summary>The ground at a block column.</summary>
        GroundColumn At(int x, int z);

        /// <summary>
        /// Gets ready for a caller that is about to read every column of a block rectangle, building what it depends on
        /// side by side. Reading without it gives the same answers, only slower.
        /// </summary>
        void Prepare(int minX, int minZ, int maxX, int maxZ);

        /// <summary>
        /// Whether a column whose solid ground ends up at <paramref name="groundY"/> (after erosion) still holds open
        /// water at sea level once the game has laid its soil. The game raises shallow ground below sea level in dry
        /// climates, so not every column under the sea stays wet.
        /// </summary>
        bool StaysWet(int groundY, int rain);

        /// <summary>
        /// How easily a river cuts the rock at each erosion layer under a column (see
        /// <see cref="Core.StreamPowerErosion.Layers"/>), relative to granite. Only called when <see cref="Erodible"/>.
        /// </summary>
        void FillErodibility(int x, int z, int surfaceY, Span<float> layers);
    }

    /// <summary>
    /// Ground that knows the wider land around a planned rectangle, so rivers entering it can be sized by their whole
    /// basin (see <see cref="WorldRiverSettings.WholeBasins"/>).
    /// </summary>
    public interface IUpstreamGround
    {
        /// <summary>
        /// Where drainage from the land outside a block rectangle flows into it, and how much (see
        /// <see cref="Landscape.UpstreamInflow"/>).
        /// </summary>
        System.Collections.Generic.List<Landscape.UpstreamInflow.Entry> FindInflow(int originX, int originZ, int endX, int endZ, int threads, System.Threading.CancellationToken cancel);
    }

    /// <summary>
    /// Ground that knows which way water flows over the wider land, so the rivers of every tile run the same way (see
    /// <see cref="WorldRiverSettings.SharedFlow"/>).
    /// </summary>
    public interface IDrainedGround
    {
        /// <summary>Where water from the land around flows into a block rectangle, and where the rectangle's own leaves it.</summary>
        /// <param name="courses">Whether to follow the large rivers through it too (see <see cref="Landscape.SharedDrainage.Crossings.Courses"/>).</param>
        Landscape.SharedDrainage.Crossings FindCrossings(int originX, int originZ, int endX, int endZ, int threads, System.Threading.CancellationToken cancel, bool courses);

        /// <summary>Y of the ground where the simulated land stands the given number of blocks above sea level.</summary>
        double GroundY(double simulatedHeight);
    }

    /// <summary>A stream that vanishes into a swallow hole and comes back up at a spring, in block positions.</summary>
    public readonly struct SunkenStream
    {
        public SunkenStream(double x, double z, double springX, double springZ, double areaKm2, System.Collections.Generic.IReadOnlyList<(double X, double Z)> valley = null)
        {
            Valley = valley;
            X = x;
            Z = z;
            SpringX = springX;
            SpringZ = springZ;
            AreaKm2 = areaKm2;
        }

        /// <summary>Middle of the swallow hole.</summary>
        public double X { get; }

        public double Z { get; }

        /// <summary>Where the water comes back up, farther down the same valley.</summary>
        public double SpringX { get; }

        public double SpringZ { get; }

        /// <summary>Basin of the stream at the hole, in km².</summary>
        public double AreaKm2 { get; }

        /// <summary>The stream's valley as points in order, from its upper end down through the hole to the spring, or null where it is not known.</summary>
        public System.Collections.Generic.IReadOnlyList<(double X, double Z)> Valley { get; }
    }

    /// <summary>Ground some of whose streams vanish underground for a stretch (see <see cref="Landscape.Karst"/>).</summary>
    public interface ISinkingGround
    {
        /// <summary>The streams whose swallow hole lies in a block rectangle.</summary>
        System.Collections.Generic.List<SunkenStream> SunkenStreams(int minX, int minZ, int maxX, int maxZ);

        /// <summary>Whether rain at a block position sinks into the rock, so no small stream starts there.</summary>
        bool Leaks(int x, int z);
    }

    /// <summary>Ground whose coasts the waves reshape after planning (beaches, barriers), and which can say where they lie.</summary>
    public interface IShoreGround
    {
        /// <summary>Top solid block of a column with the waves' shore laid on it.</summary>
        int ShoreHeight(int x, int z);
    }
}
