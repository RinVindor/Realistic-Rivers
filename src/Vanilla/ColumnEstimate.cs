namespace RealisticRivers.Vanilla
{
    /// <summary>What the planner predicts vanilla terrain generation puts in one block column.</summary>
    public struct ColumnEstimate
    {
        /// <summary>Y of the highest solid block GenTerra places (the terrain height map before soil and features).</summary>
        public int SurfaceY;

        /// <summary>True where GenTerra fills the column with salt water (open ocean).</summary>
        public bool SaltWater;

        /// <summary>Vanilla climate map rainfall, 0 to 255.</summary>
        public int Rain;

        /// <summary>Index into the landform list with the largest weight here.</summary>
        public int LandformIndex;
    }
}
