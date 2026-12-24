namespace RealisticRivers.Gen
{
    /// <summary>A column on a bare gravel bar of a braided reach.</summary>
    internal struct BarColumn
    {
        /// <summary>Index of the column in its chunk.</summary>
        public int Column;

        /// <summary>Top solid block of the bar.</summary>
        public int Top;

        /// <summary>Gravel of the rock under it.</summary>
        public int Gravel;
    }
}
