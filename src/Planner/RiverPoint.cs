namespace RealisticRivers.Planner
{
    /// <summary>
    /// One planned point on a river's centre line, with everything the plan knows there. Points are collected and
    /// copied as whole values while a tile is planned and stitched; <see cref="RiverTile"/> then keeps each field in an
    /// array of its own for fast reads.
    /// </summary>
    public struct RiverPoint
    {
        /// <summary>Block x of the centre line.</summary>
        public double X;

        /// <summary>Block z of the centre line.</summary>
        public double Z;

        /// <summary>Half the channel's width, in blocks.</summary>
        public float HalfWidth;

        /// <summary>Channel depth, in whole blocks.</summary>
        public int Depth;

        /// <summary>Water surface y (the top water block).</summary>
        public int WaterY;

        /// <summary>Ground height on the centre line before the channel is cut.</summary>
        public int GroundY;

        /// <summary>
        /// Top water block of the lake above sea level the point lies in, or <see cref="Core.WaterProfile.NoLake"/> where
        /// it lies in none (or the world's rivers do not know such lakes).
        /// </summary>
        public int LakeY;

        /// <summary>Drainage area upstream of the point, in km².</summary>
        public float AreaKm2;

        /// <summary>Water surface slope.</summary>
        public float Slope;

        /// <summary>Mean flow speed, in m/s.</summary>
        public float Velocity;

        /// <summary>How far the meander moved the point sideways from the smoothed line, in blocks.</summary>
        public float Shift;

        /// <summary>True where the river runs squeezed between rock walls (see <c>RiverTilePlanner.SqueezeThroughGorges</c>): its walls are kept steep.</summary>
        public bool Gorge;

        /// <summary>Half the width of the gravel bed the river winds about on where it is braided (see <see cref="BraidedReaches"/>), in blocks; 0 elsewhere.</summary>
        public float Belt;

        /// <summary>Block x of the middle of that bed beside this point.</summary>
        public double BeltX;

        /// <summary>Block z of the middle of that bed beside this point.</summary>
        public double BeltZ;
    }
}
