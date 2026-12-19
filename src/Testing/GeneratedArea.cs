namespace RealisticRivers.Testing
{
    /// <summary>What a river test run read from each column of the generated land, row by row from its origin.</summary>
    internal sealed class GeneratedArea
    {
        /// <summary>Flow value of still water, or of a column with no water.</summary>
        public const sbyte Still = -1;

        public GeneratedArea(int originX, int originZ, int side)
        {
            OriginX = originX;
            OriginZ = originZ;
            Side = side;
            Generated = new bool[side * side];
            Water = new bool[side * side];
            WaterY = new int[side * side];
            Bed = new byte[side * side];
            Ice = new bool[side * side];
            Flow = new sbyte[side * side];
            Rapid = new bool[side * side];
            GroundY = new int[side * side];
            SurfaceY = new int[side * side];
            GroundBlock = new int[side * side];
            Salt = new bool[side * side];
            AboveBlock = new int[side * side];
        }

        public int OriginX { get; }
        public int OriginZ { get; }
        public int Side { get; }
        public bool[] Generated { get; }
        /// <summary>Water shows at the rain height (not hidden under trees or plants).</summary>
        public bool[] Water { get; }

        /// <summary>Top solid block kind, as read by the test run: gravel, sand or rock.</summary>
        public byte[] Bed { get; }

        /// <summary>The top of the water is ice.</summary>
        public bool[] Ice { get; }

        /// <summary>Flow direction of the water just under the surface (index into the compass directions), -1 still or none.</summary>
        public sbyte[] Flow { get; }

        /// <summary>The water just under the surface is rapid water.</summary>
        public bool[] Rapid { get; }

        /// <summary>Highest water block, or -1.</summary>
        public int[] WaterY { get; }
        public int[] GroundY { get; }
        public int[] SurfaceY { get; }

        /// <summary>The water just under the surface is salt water (the sea).</summary>
        public bool[] Salt { get; }

        /// <summary>Solid block id at the terrain height, kept for dry columns to name what fills a dry channel.</summary>
        public int[] GroundBlock { get; }

        /// <summary>Solid block id one above the terrain height, kept for dry columns.</summary>
        public int[] AboveBlock { get; }
    }
}
