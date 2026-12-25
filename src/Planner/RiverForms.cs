namespace RealisticRivers.Planner
{
    /// <summary>
    /// Adds to a finished tile plan the landforms rivers make along their course: gorges with waterfalls at their heads
    /// (<see cref="RiverGorges"/>), plunge pools under other waterfalls (<see cref="PlungePools"/>), braided reaches (<see cref="BraidedReaches"/>) and oxbow lakes
    /// (<see cref="OxbowLakes"/>). It runs after a tile is stitched to its neighbours and touches only what lies well inside
    /// the tile, so the rivers still meet at the edges and no tile needs to know what its neighbours were given.
    /// </summary>
    public static class RiverForms
    {
        /// <summary>
        /// Blocks from the tile's edge within which nothing is changed. Not in a source: more than the strip past a shared
        /// edge that a neighbouring tile copies (<see cref="TileStitcher"/>) and the reach of a river's banks together.
        /// </summary>
        public const int EdgeMargin = 128;

        /// <summary>The tile's plan with its river landforms, or the same tile where it gets none.</summary>
        public static RiverTile Add(RiverTile tile, IGround ground, WorldRiverSettings world, int seed)
        {
            var draft = new RiverFormDraft(tile, ground, world, seed);
            RiverGorges.Cut(draft);
            if (world.PlungePools)
            {
                PlungePools.Scour(draft);
            }

            BraidedReaches.Split(draft);
            OxbowLakes.Place(draft);
            return draft.Finish();
        }
    }
}
