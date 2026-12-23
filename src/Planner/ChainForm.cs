namespace RealisticRivers.Planner
{
    /// <summary>What a planned line of points is.</summary>
    public enum ChainForm : byte
    {
        /// <summary>A river's own course, or a delta branch.</summary>
        Course,

        /// <summary>One of the smaller channels of a braided reach, which leaves its river and joins it again.</summary>
        SideChannel,

        /// <summary>An oxbow lake: still water in a bend the river has left.</summary>
        Oxbow,
    }
}
