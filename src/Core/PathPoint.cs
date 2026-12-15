namespace RealisticRivers.Core
{
    /// <summary>A point on a river's centre line in block coordinates, with the drainage area there.</summary>
    public struct PathPoint
    {
        public double X;
        public double Z;
        public double AreaKm2;

        public PathPoint(double x, double z, double areaKm2)
        {
            X = x;
            Z = z;
            AreaKm2 = areaKm2;
        }
    }
}
