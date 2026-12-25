namespace RealisticRivers.Planner
{
    /// <summary>The landforms rivers make beside or along their course (see <see cref="RiverForms"/>).</summary>
    public enum RiverFormKind
    {
        /// <summary>A crescent lake in a bend the river has left.</summary>
        Oxbow,

        /// <summary>A reach split into several shallow channels over a bed of gravel bars.</summary>
        Braid,

        /// <summary>A narrow cut with steep walls below a waterfall.</summary>
        Gorge,

        /// <summary>A waterfall over a cliff in the land, with a plunge pool at its foot.</summary>
        Falls,
    }

    /// <summary>One such landform in a tile, for the commands that find and describe them.</summary>
    public readonly struct RiverForm
    {
        public RiverForm(RiverFormKind kind, double x, double z, double length, double size)
        {
            Kind = kind;
            X = x;
            Z = z;
            Length = length;
            Size = size;
        }

        public RiverFormKind Kind { get; }

        /// <summary>A spot at the landform: the middle of an oxbow's far side or of a braided reach, the head of a gorge, or the lip of a waterfall.</summary>
        public double X { get; }

        public double Z { get; }

        /// <summary>Length along the water, in blocks.</summary>
        public double Length { get; }

        /// <summary>Width of an oxbow's water or of a braided bed, or the height of a waterfall or of the falls at a gorge's head, in blocks.</summary>
        public double Size { get; }
    }
}
