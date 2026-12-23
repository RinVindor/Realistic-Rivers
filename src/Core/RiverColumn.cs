namespace RealisticRivers.Core
{
    /// <summary>Where a block column lies relative to the nearest planned river.</summary>
    public struct RiverColumn
    {
        /// <summary>False when no river channel or bank reaches this column.</summary>
        public bool Found;

        /// <summary>Distance from the river's centre line, in blocks.</summary>
        public double Distance;

        public double HalfWidth;

        /// <summary>Top water block of the river here.</summary>
        public int WaterY;

        /// <summary>Channel depth on the centre line, in blocks.</summary>
        public int Depth;

        /// <summary>Index of the planned point the column is nearest to, in its tile.</summary>
        public int Point;

        /// <summary>
        /// True where the river runs through an existing lake or the sea: the plan's ground at both ends of the
        /// nearest stretch is under water, so the river is already there and nothing is carved.
        /// </summary>
        public bool InLake;

        /// <summary>
        /// True where a river that has reached a lake or the sea is not cut: across the water nothing is cut into the
        /// floor, and a short strip of land between two stretches of the same water (a spit the course weaves over)
        /// is left standing, so the river ends at the shore and leaves only where the water's outlet is.
        /// </summary>
        public bool JoinsWater;

        /// <summary>
        /// True on a stretch through a lake close to where the course enters or leaves the water: where the real ground
        /// there is land, the channel is still cut, at the lake's level, so the river reaches the water.
        /// </summary>
        public bool NearShore;

        /// <summary>
        /// True where the river's own course lies under a lake above sea level with its water more than a block below the
        /// lake's surface: the plan put it through the lake's floor instead of across the lake.
        /// </summary>
        public bool UnderLake;

        /// <summary>True where the river runs through a gorge: the walls beside the channel are kept steep, not cut back to a walkable bank.</summary>
        public bool Gorge;

        /// <summary>True where the water is an oxbow lake's: still, in a bend the river has left.</summary>
        public bool Oxbow;

        /// <summary>Whether a braided reach's gravel bed or its bank reaches this column (see <see cref="BeltEdge"/>).</summary>
        public bool NearBelt;

        /// <summary>Distance beyond the edge of the nearest braided reach's gravel bed, in blocks: 0 or less on the bed.</summary>
        public double BeltEdge;

        /// <summary>Top water block of the river whose gravel bed <see cref="BeltEdge"/> is measured from.</summary>
        public int BeltWaterY;

        /// <summary>Downstream direction of the nearest stretch of river (a unit vector; zero when unknown).</summary>
        public double FlowX;

        /// <summary>Downstream direction of the nearest stretch of river (a unit vector; zero when unknown).</summary>
        public double FlowZ;

        public bool InChannel => Found && Distance <= HalfWidth;

        /// <summary>Distance beyond the channel edge; 0 or less inside the channel.</summary>
        public double DistanceFromEdge => Distance - HalfWidth;
    }
}
