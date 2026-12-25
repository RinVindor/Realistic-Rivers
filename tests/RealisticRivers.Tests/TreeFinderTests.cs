using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Small made-up forests on flat ground at height 10, in a window of 3 x 3 chunk columns.</summary>
    public class TreeFinderTests
    {
        private const int Side = 3;
        private const int Ground = 10;
        private const int Oak = 0;
        private const int OakLeaves = 1;
        private const int Maple = 2;
        private const int CrimsonLeaves = 3;

        private static readonly TreePart[] Parts =
        {
            new("oak", true, string.Empty), new("oak", false, "oak"), new("maple", true, string.Empty), new("maple", false, "crimsonkingmaple"),
        };

        private readonly SortedDictionary<(int Z, int X, int Y), int> blocks = new();
        private readonly Dictionary<(int X, int Z), int> ground = new();
        private readonly HashSet<(int X, int Z)> wet = new();

        private void Trunk(int x, int z, int height, int part = Oak, int from = Ground + 1)
        {
            for (int y = from; y < from + height; y++)
            {
                blocks[(z, x, y)] = part;
            }
        }

        private void Crown(int x, int z, int y, int reach, int part = OakLeaves)
        {
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    blocks.TryAdd((z + dz, x + dx, y), part);
                }
            }
        }

        private List<FoundTree> Find(out int loose)
        {
            var window = new TreeColumn[Side * Side];
            for (int i = 0; i < window.Length; i++)
            {
                window[i] = new TreeColumn();
                for (int spot = 0; spot < TreeColumn.Size * TreeColumn.Size; spot++)
                {
                    (int, int) at = (i % Side * TreeColumn.Size + spot % TreeColumn.Size, i / Side * TreeColumn.Size + spot / TreeColumn.Size);
                    window[i].Ground[spot] = (short)ground.GetValueOrDefault(at, Ground);
                    window[i].WaterTop[spot] = (short)(wet.Contains(at) ? Ground + 2 : -1);
                }
            }

            foreach (((int z, int x, int y), int part) in blocks)
            {
                TreeColumn column = window[z / TreeColumn.Size * Side + x / TreeColumn.Size];
                column.Blocks.Add(TreeColumn.Pack(x % TreeColumn.Size, y, z % TreeColumn.Size, part));
                if (Parts[part].Trunk && y == ground.GetValueOrDefault((x, z), Ground) + 1)
                {
                    column.Feet.Add(new TreeFoot(TreeColumn.Pack(x % TreeColumn.Size, y, z % TreeColumn.Size, 0), x));
                }
            }

            var finder = new TreeFinder(Parts);
            List<FoundTree> found = finder.Find(window, Side, 1000, 2000);
            loose = finder.LooseTrunkBlocks;
            return found.OrderBy(tree => tree.X).ToList();
        }

        [Fact]
        public void PackedBlocksComeBackWhole()
        {
            Assert.Equal((31, 1023, 7, 1023), TreeColumn.Unpack(TreeColumn.Pack(31, 1023, 7, 1023)));
        }

        [Fact]
        public void ATreeIsMeasuredFromTheGroundToItsTopLeaf()
        {
            Trunk(40, 50, 6);
            Crown(40, 50, 17, 1);
            Assert.Equal(new FoundTree(1040, 2050, Ground, 7, (float)(2 * System.Math.Sqrt(9 / System.Math.PI)), 1, 0, "oak", "oak", 40), Assert.Single(Find(out int loose)));
            Assert.Equal(0, loose);
        }

        [Fact]
        public void TreesWithJoinedCrownsAreToldApart()
        {
            Trunk(40, 50, 6);
            Crown(40, 50, 16, 3);
            Trunk(45, 50, 12);
            Crown(45, 50, 23, 3);
            Crown(45, 50, 16, 3);
            Assert.Equal(new[] { 6, 13 }, Find(out _).Select(tree => tree.Height));
        }

        [Fact]
        public void AThickTrunkSunkIntoTheSoilIsOneTreeMeasuredFromTheSurface()
        {
            foreach ((int x, int z) in new[] { (40, 50), (41, 50), (40, 51), (41, 51) })
            {
                ground[(x, z)] = Ground - 2;
                Trunk(x, z, 20, from: Ground - 1);
            }

            FoundTree tree = Assert.Single(Find(out _));
            Assert.Equal((Ground, 18, 4), (tree.Ground, tree.Height, tree.TrunkBlocks));
        }

        [Fact]
        public void ABranchReachingASlopeIsNoTreeOfItsOwn()
        {
            Trunk(40, 50, 8);
            for (int x = 41; x <= 44; x++)
            {
                Trunk(x, 50, 1, from: 15);
            }

            ground[(44, 50)] = 14;
            Assert.Equal(1040, Assert.Single(Find(out _)).X);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void StiltRootsAreOneTree(bool inWater)
        {
            foreach ((int x, int z) in new[] { (38, 50), (42, 50), (40, 48), (40, 52) })
            {
                Trunk(x, z, 2);
                Trunk((x + 40) / 2, (z + 50) / 2, 1, from: Ground + 3);
                if (inWater)
                {
                    wet.Add((x, z));
                }
            }

            Trunk(40, 50, 5, from: Ground + 4);
            Crown(40, 50, 19, 2);
            FoundTree tree = Assert.Single(Find(out _));
            Assert.Equal((9, inWater ? 2 : 0), (tree.Height, tree.WaterDepth));
        }

        [Fact]
        public void LeavesTellKindsOfTheSameWoodApart()
        {
            Trunk(40, 50, 6, Maple);
            Crown(40, 50, 17, 2, CrimsonLeaves);
            FoundTree tree = Assert.Single(Find(out _));
            Assert.Equal(("maple", "crimsonkingmaple"), (tree.Wood, tree.Leaves));
        }

        [Fact]
        public void OnlyTreesOfTheInnerColumnsAreListed()
        {
            Trunk(20, 50, 6);
            Trunk(40, 50, 6);
            Trunk(50, 50, 3, from: Ground + 9);
            Assert.Single(Find(out int loose));
            Assert.Equal(3, loose);
        }
    }
}
