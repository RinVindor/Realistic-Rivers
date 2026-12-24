using System;
using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// What a tree block is made of: the tree's wood, whether it is trunk or foliage, and the kind of leaves, which can
    /// differ between trees of the same wood (empty for trunk).
    /// </summary>
    public readonly record struct TreePart(string Wood, bool Trunk, string Leaves);

    /// <summary>
    /// A trunk block standing right on the ground: its place (<see cref="TreeColumn.Pack"/> with part 0) and a number
    /// the caller keeps its own notes under.
    /// </summary>
    public readonly record struct TreeFoot(int Place, int Note);

    /// <summary>
    /// A tree: the trunk block at its foot, the ground it rises from, its height above that ground, how wide its crown
    /// is (as a circle of the same area), how many trunk blocks it stands on, how deep it stands in water, the
    /// leaves it has most of (empty for none), and the caller's note of its foot.
    /// </summary>
    public readonly record struct FoundTree(int X, int Z, int Ground, int Height, float CrownWidth, int TrunkBlocks, int WaterDepth, string Wood, string Leaves, int Note);

    /// <summary>The tree blocks of one chunk column, with the ground and water they stand in.</summary>
    public sealed class TreeColumn
    {
        public const int Size = 32;

        /// <summary>Most different tree parts a survey can tell apart.</summary>
        public const int MaxParts = 1 << PartBits;

        private const int SideBits = 5;
        private const int HeightBits = 12;
        private const int PartBits = 10;

        /// <summary>Tree blocks, packed; the blocks of one block column follow each other.</summary>
        public List<int> Blocks { get; } = new();

        public List<TreeFoot> Feet { get; } = new();

        /// <summary>Top ground block of each block column (z * <see cref="Size"/> + x).</summary>
        public short[] Ground { get; } = new short[Size * Size];

        /// <summary>Top water block of each block column, or -1 where it is dry.</summary>
        public short[] WaterTop { get; } = new short[Size * Size];

        public static int Pack(int localX, int y, int localZ, int part)
        {
            return (part << (2 * SideBits + HeightBits)) | (y << (2 * SideBits)) | (localZ << SideBits) | localX;
        }

        public static (int X, int Y, int Z, int Part) Unpack(int block)
        {
            const int side = Size - 1;
            return (block & side, (block >> (2 * SideBits)) & ((1 << HeightBits) - 1), (block >> SideBits) & side, (int)((uint)block >> (2 * SideBits + HeightBits)));
        }
    }

    /// <summary>
    /// Tells the trees of a forest apart from their blocks alone. A tree starts at a trunk block on the ground; trunk
    /// and then foliage spread from there to the blocks they touch, and where crowns grow into each other each block goes
    /// to the tree it is fewest steps from.
    /// </summary>
    public sealed class TreeFinder
    {
        /// <summary>Foliage farther than this many steps from its trunk or branch is not followed.</summary>
        private const int MaxFoliageSteps = 8;

        /// <summary>Feet beside each other differing no more than this in height are one thick trunk.</summary>
        private const int ThickTrunkStep = 3;

        /// <summary>Stilt roots this far apart or less, and joined above, are one tree.</summary>
        private const int StiltSpread = 4;

        /// <summary>A foot left with no more trunk than this where it meets another tree's trunk is a root of that tree.</summary>
        private const int RootBlocks = 3;

        private readonly IReadOnlyList<TreePart> parts;
        private readonly bool[,] sameTree = new bool[TreeColumn.MaxParts, TreeColumn.MaxParts];
        private int comparedParts;

        // One cell per block of the window, holding the block's index + 1; only the cells used are cleared again.
        private int[] cells = Array.Empty<int>();
        private readonly List<int> blockCells = new();
        private readonly List<int> blockParts = new();

        /// <param name="parts">The parts the packed blocks name by index; may grow between searches.</param>
        public TreeFinder(IReadOnlyList<TreePart> parts)
        {
            this.parts = parts;
        }

        /// <summary>Trunk blocks of the last search's inner columns that belong to no tree standing on the ground.</summary>
        public int LooseTrunkBlocks { get; private set; }

        /// <summary>
        /// Finds the trees standing on the inner columns of a square of chunk columns. The ring of columns around them
        /// is only looked at for the crowns and neighbours that reach over the edge.
        /// </summary>
        /// <param name="window">Row by row, side * side columns; null where nothing is known.</param>
        /// <param name="side">Columns along one side of the window, the outer ring included.</param>
        /// <param name="originX">Block x of the window's first column.</param>
        /// <param name="originZ">Block z of the window's first column.</param>
        public List<FoundTree> Find(TreeColumn[] window, int side, int originX, int originZ)
        {
            var found = new List<FoundTree>();
            LooseTrunkBlocks = 0;
            CompareParts();
            int lowest = int.MaxValue;
            int highest = -1;
            foreach (TreeColumn column in window)
            {
                foreach (int block in column?.Blocks ?? new List<int>())
                {
                    int y = TreeColumn.Unpack(block).Y;
                    lowest = Math.Min(lowest, y);
                    highest = Math.Max(highest, y);
                }
            }

            if (highest < 0)
            {
                return found;
            }

            // An empty block on every side saves testing for the window's edge.
            int width = side * TreeColumn.Size + 2;
            int layer = width * width;
            int needed = layer * (highest - lowest + 3);
            if (cells.Length < needed)
            {
                cells = new int[needed];
            }

            var feet = new List<Foot>();
            blockCells.Clear();
            blockParts.Clear();
            for (int i = 0; i < window.Length; i++)
            {
                if (window[i] == null)
                {
                    continue;
                }

                int cornerX = i % side * TreeColumn.Size;
                int cornerZ = i / side * TreeColumn.Size;
                foreach (int block in window[i].Blocks)
                {
                    (int x, int y, int z, int part) = TreeColumn.Unpack(block);
                    int cell = (y - lowest + 1) * layer + (cornerZ + z + 1) * width + cornerX + x + 1;
                    blockCells.Add(cell);
                    blockParts.Add(part);
                    cells[cell] = blockCells.Count;
                }

                foreach (TreeFoot foot in window[i].Feet)
                {
                    (int x, int y, int z, _) = TreeColumn.Unpack(foot.Place);
                    int cell = (y - lowest + 1) * layer + (cornerZ + z + 1) * width + cornerX + x + 1;
                    feet.Add(new Foot(cornerX + x, y, cornerZ + z, cells[cell] - 1, foot.Note));
                }
            }

            int[] around = Neighbours(width, layer);
            int[] owners = ShareOut(feet, around, layer, window, side);
            Measure(found, feet, owners, window, side, width, layer, lowest, originX, originZ);
            foreach (int cell in blockCells)
            {
                cells[cell] = 0;
            }

            return found;
        }

        private readonly record struct Foot(int X, int Y, int Z, int Block, int Note);

        private static int[] Neighbours(int width, int layer)
        {
            var around = new List<int>();
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx != 0 || dy != 0 || dz != 0)
                        {
                            around.Add(dy * layer + dz * width + dx);
                        }
                    }
                }
            }

            return around.ToArray();
        }

        /// <summary>Foliage goes with trunks of its wood; some kinds only differ in the leaves (crimson king maple on maple).</summary>
        private void CompareParts()
        {
            for (; comparedParts < parts.Count; comparedParts++)
            {
                for (int other = 0; other <= comparedParts; other++)
                {
                    bool same = parts[other].Wood.EndsWith(parts[comparedParts].Wood, StringComparison.Ordinal) || parts[comparedParts].Wood.EndsWith(parts[other].Wood, StringComparison.Ordinal);
                    sameTree[comparedParts, other] = sameTree[other, comparedParts] = same;
                }
            }
        }

        /// <summary>The foot each block belongs to (one foot stands for all of its tree), or -1.</summary>
        private int[] ShareOut(List<Foot> feet, int[] around, int layer, TreeColumn[] window, int side)
        {
            var owners = new int[blockCells.Count];
            Array.Fill(owners, -1);
            var groups = new int[feet.Count];
            var footAt = new Dictionary<(int X, int Z), int>();
            for (int f = 0; f < feet.Count; f++)
            {
                groups[f] = f;
                footAt[(feet[f].X, feet[f].Z)] = f;
            }

            for (int f = 0; f < feet.Count; f++)
            {
                foreach ((int dx, int dz) in new[] { (1, 0), (0, 1), (1, 1), (-1, 1) })
                {
                    if (footAt.TryGetValue((feet[f].X + dx, feet[f].Z + dz), out int beside)
                        && Math.Abs(feet[f].Y - feet[beside].Y) <= ThickTrunkStep
                        && blockParts[feet[f].Block] == blockParts[feet[beside].Block])
                    {
                        Join(groups, f, beside);
                    }
                }
            }

            // A trunk that goes on upwards starts a tree; a lone block on the ground may be the tip of a branch
            // reaching a slope, and only starts one when no trunk leads to it.
            var queue = new Queue<int>();
            for (int f = 0; f < feet.Count; f++)
            {
                if (GoesOnUpwards(feet[f].Block, layer, around))
                {
                    owners[feet[f].Block] = f;
                    queue.Enqueue(feet[f].Block);
                }
            }

            SpreadTrunks(queue, owners, groups, feet, around, window, side);
            for (int f = 0; f < feet.Count; f++)
            {
                if (owners[feet[f].Block] < 0)
                {
                    owners[feet[f].Block] = f;
                    queue.Enqueue(feet[f].Block);
                }
            }

            SpreadTrunks(queue, owners, groups, feet, around, window, side);
            JoinRoots(owners, groups, feet, around);
            SpreadFoliage(owners, around);
            for (int i = 0; i < owners.Length; i++)
            {
                owners[i] = owners[i] < 0 ? -1 : Root(groups, owners[i]);
            }

            return owners;
        }

        private bool GoesOnUpwards(int block, int layer, int[] around)
        {
            foreach (int step in around)
            {
                int next = step > layer / 2 ? cells[blockCells[block] + step] - 1 : -1;
                if (next >= 0 && blockParts[next] == blockParts[block])
                {
                    return true;
                }
            }

            return false;
        }

        private void SpreadTrunks(Queue<int> queue, int[] owners, int[] groups, List<Foot> feet, int[] around, TreeColumn[] window, int side)
        {
            while (queue.Count > 0)
            {
                int block = queue.Dequeue();
                foreach (int step in around)
                {
                    int next = cells[blockCells[block] + step] - 1;
                    if (next < 0 || blockParts[next] != blockParts[block])
                    {
                        continue;
                    }

                    if (owners[next] < 0)
                    {
                        owners[next] = owners[block];
                        queue.Enqueue(next);
                    }
                    else if (owners[next] != owners[block] && AreStilts(feet[owners[next]], feet[owners[block]], window, side))
                    {
                        Join(groups, owners[next], owners[block]);
                    }
                }
            }
        }

        /// <summary>
        /// Stilt roots on dry ground: the roots beside them share out the trunk above, which leaves some with next to
        /// nothing of their own.
        /// </summary>
        private void JoinRoots(int[] owners, int[] groups, List<Foot> feet, int[] around)
        {
            var trunk = new int[feet.Count];
            foreach (int owner in owners)
            {
                if (owner >= 0)
                {
                    trunk[Root(groups, owner)]++;
                }
            }

            for (int block = 0; block < owners.Length; block++)
            {
                if (owners[block] < 0)
                {
                    continue;
                }

                foreach (int step in around)
                {
                    int next = cells[blockCells[block] + step] - 1;
                    if (next < 0 || owners[next] < 0 || blockParts[next] != blockParts[block] || !AreClose(feet[owners[next]], feet[owners[block]]))
                    {
                        continue;
                    }

                    int one = Root(groups, owners[block]);
                    int other = Root(groups, owners[next]);
                    if (one != other && Math.Min(trunk[one], trunk[other]) <= RootBlocks)
                    {
                        int both = trunk[one] + trunk[other];
                        Join(groups, one, other);
                        trunk[Root(groups, one)] = both;
                    }
                }
            }
        }

        private static bool AreClose(Foot one, Foot other)
        {
            return Math.Abs(one.X - other.X) <= StiltSpread && Math.Abs(one.Z - other.Z) <= StiltSpread;
        }

        private static bool AreStilts(Foot one, Foot other, TreeColumn[] window, int side)
        {
            return AreClose(one, other)
                && WaterTopAround(one, window, side) >= one.Y && WaterTopAround(other, window, side) >= other.Y;
        }

        private void SpreadFoliage(int[] owners, int[] around)
        {
            var queue = new Queue<(int Block, int Steps)>();
            for (int i = 0; i < owners.Length; i++)
            {
                if (owners[i] >= 0)
                {
                    queue.Enqueue((i, 0));
                }
            }

            while (queue.Count > 0)
            {
                (int block, int steps) = queue.Dequeue();
                if (steps == MaxFoliageSteps)
                {
                    continue;
                }

                foreach (int step in around)
                {
                    int next = cells[blockCells[block] + step] - 1;
                    if (next >= 0 && owners[next] < 0 && sameTree[blockParts[next], blockParts[block]])
                    {
                        // A stretch of branch reached through leaves carries its own leaves in turn.
                        owners[next] = owners[block];
                        queue.Enqueue((next, parts[blockParts[next]].Trunk ? 0 : steps + 1));
                    }
                }
            }
        }

        private void Measure(List<FoundTree> found, List<Foot> feet, int[] owners, TreeColumn[] window, int side, int width, int layer, int lowest, int originX, int originZ)
        {
            var tops = new int[feet.Count];
            var spots = new int[feet.Count];
            var lastSpot = new int[feet.Count];
            var foliage = new Dictionary<(int Tree, string Leaves), int>();
            for (int i = 0; i < owners.Length; i++)
            {
                int spot = blockCells[i] % layer;
                int x = spot % width - 1;
                int z = spot / width - 1;
                if (owners[i] < 0)
                {
                    LooseTrunkBlocks += parts[blockParts[i]].Trunk && IsInner(x, z, side) ? 1 : 0;
                    continue;
                }

                TreePart part = parts[blockParts[i]];
                if (!part.Trunk)
                {
                    foliage[(owners[i], part.Leaves)] = foliage.GetValueOrDefault((owners[i], part.Leaves)) + 1;
                }

                tops[owners[i]] = Math.Max(tops[owners[i]], blockCells[i] / layer - 1 + lowest);
                if (lastSpot[owners[i]] != spot)
                {
                    lastSpot[owners[i]] = spot;
                    spots[owners[i]]++;
                }
            }

            var leaves = new string[feet.Count];
            foreach (((int tree, string kind), int count) in foliage)
            {
                if (leaves[tree] == null || count > foliage[(tree, leaves[tree])])
                {
                    leaves[tree] = kind;
                }
            }

            var trees = new Dictionary<int, List<Foot>>();
            foreach (Foot foot in feet)
            {
                int tree = owners[foot.Block];
                if (!trees.TryGetValue(tree, out List<Foot> standsOn))
                {
                    trees[tree] = standsOn = new List<Foot>();
                }

                // A branch tip that touches the ground belongs to a tree but is no part of its foot.
                if (foot.Block == feet[tree].Block || Math.Max(Math.Abs(foot.X - feet[tree].X), Math.Abs(foot.Z - feet[tree].Z)) <= StiltSpread)
                {
                    standsOn.Add(foot);
                }
            }

            foreach ((int tree, List<Foot> standsOn) in trees)
            {
                Foot middle = Middle(standsOn);
                if (!IsInner(middle.X, middle.Z, side))
                {
                    continue;
                }

                int ground = GroundAround(middle, standsOn, window, side);
                int water = Math.Max(0, WaterTopAround(middle, window, side) - ground);
                float crown = (float)(2 * Math.Sqrt(spots[tree] / Math.PI));
                found.Add(new FoundTree(originX + middle.X, originZ + middle.Z, ground, tops[tree] - ground, crown, standsOn.Count, water, parts[blockParts[middle.Block]].Wood, leaves[tree] ?? string.Empty, middle.Note));
            }
        }

        private static Foot Middle(List<Foot> feet)
        {
            double middleX = 0;
            double middleZ = 0;
            foreach (Foot foot in feet)
            {
                middleX += (double)foot.X / feet.Count;
                middleZ += (double)foot.Z / feet.Count;
            }

            Foot nearest = feet[0];
            double least = double.MaxValue;
            foreach (Foot foot in feet)
            {
                double away = (foot.X - middleX) * (foot.X - middleX) + (foot.Z - middleZ) * (foot.Z - middleZ);
                if (away < least)
                {
                    least = away;
                    nearest = foot;
                }
            }

            return nearest;
        }

        /// <summary>
        /// The ground a tree rises from: under its foot, or the lowest ground right around it where that is higher,
        /// because large trees are sunk a block or two into the soil.
        /// </summary>
        private static int GroundAround(Foot foot, List<Foot> standsOn, TreeColumn[] window, int side)
        {
            int around = int.MaxValue;
            foreach (Foot part in standsOn)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = part.X + dx;
                        int z = part.Z + dz;
                        if (!standsOn.Exists(other => other.X == x && other.Z == z) && ColumnAt(window, side, x, z) is TreeColumn column)
                        {
                            around = Math.Min(around, column.Ground[IndexIn(x, z)]);
                        }
                    }
                }
            }

            return around == int.MaxValue ? foot.Y - 1 : Math.Max(foot.Y - 1, around);
        }

        /// <summary>Highest water top on a foot's block column and the eight around it, or -1: a trunk takes the place of the water it stands in.</summary>
        private static int WaterTopAround(Foot foot, TreeColumn[] window, int side)
        {
            int top = -1;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (ColumnAt(window, side, foot.X + dx, foot.Z + dz) is TreeColumn column)
                    {
                        top = Math.Max(top, column.WaterTop[IndexIn(foot.X + dx, foot.Z + dz)]);
                    }
                }
            }

            return top;
        }

        private static TreeColumn ColumnAt(TreeColumn[] window, int side, int x, int z)
        {
            int blocks = side * TreeColumn.Size;
            return x >= 0 && z >= 0 && x < blocks && z < blocks ? window[z / TreeColumn.Size * side + x / TreeColumn.Size] : null;
        }

        private static int IndexIn(int x, int z) => z % TreeColumn.Size * TreeColumn.Size + x % TreeColumn.Size;

        private static bool IsInner(int x, int z, int side)
        {
            int last = (side - 1) * TreeColumn.Size;
            return x >= TreeColumn.Size && z >= TreeColumn.Size && x < last && z < last;
        }

        private static int Root(int[] groups, int foot)
        {
            while (groups[foot] != foot)
            {
                groups[foot] = groups[groups[foot]];
                foot = groups[foot];
            }

            return foot;
        }

        private static void Join(int[] groups, int one, int other)
        {
            int first = Root(groups, one);
            int second = Root(groups, other);
            groups[Math.Max(first, second)] = Math.Min(first, second);
        }
    }
}
