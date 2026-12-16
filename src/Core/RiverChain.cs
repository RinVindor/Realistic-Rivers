using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// One unbranched stretch of river on a routing grid: from a source, or from where it was the smaller branch at a
    /// junction, down to where it joins a larger river or reaches an outlet.
    /// </summary>
    public sealed class RiverChain
    {
        /// <summary>Grid cells from upstream to downstream. The last cell is where the chain ends: a cell of its parent chain, or an outlet.</summary>
        public List<int> Cells { get; } = new List<int>();

        /// <summary>Index of the chain this one flows into, or -1 when it ends at an outlet.</summary>
        public int Parent { get; set; } = -1;

        /// <summary>True when the last cell is sea or lake water (not the grid edge or another river).</summary>
        public bool EndsInWater { get; set; }
    }
}
